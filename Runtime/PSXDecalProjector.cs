using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public enum DecalBlendMode
    {
        Blend,
        Additive,
        Multiply,
        Subtractive
    }

    public enum DecalBRDFMode
    {
        Lambert,
        WrappedLighting
    }

    [ExecuteAlways]
    [AddComponentMenu("HauntedPS1/PSX Decal Projector")]
    public class PSXDecalProjector : MonoBehaviour
    {
        static readonly int s_SrcBlendID = Shader.PropertyToID("_SrcBlend");
        static readonly int s_DstBlendID = Shader.PropertyToID("_DstBlend");
        static readonly int s_BlendOpID = Shader.PropertyToID("_BlendOp");
        static readonly int s_VertexProbeLightingID = Shader.PropertyToID("_VertexProbeLighting");
        static readonly int s_ShadowMapID = Shader.PropertyToID("_PSXDecalShadowMap");
        static readonly int s_VertexProbeParamsID = Shader.PropertyToID("_VertexProbeParams");
        const string k_MultiplyKeyword = "_DECAL_MULTIPLY";
        const string k_DitherKeyword = "_DECAL_DITHER";
        const string k_LitKeyword = "_DECAL_LIT";
        const string k_BRDFLambertKeyword = "_BRDF_MODE_LAMBERT";
        const string k_BRDFWrappedKeyword = "_BRDF_MODE_WRAPPED_LIGHTING";

        [Header("Projection Volume")]
        [Min(0f)]
        public float width = 1f;
        [Min(0f)]
        public float height = 1f;
        [Min(0f)]
        public float projectionDepth = 1f;

        [Header("Appearance")]
        public DecalBlendMode blendMode = DecalBlendMode.Blend;

        [Tooltip("The decal texture to project.")]
        public Texture decalTexture;

        [Tooltip("Treat the texture as light-space depth. Red stores projector-local Y + 0.5, with zero for empty texels.")]
        public bool useShadowMap;

        [Tooltip("Minimum caster-to-receiver separation in world units along the light ray.")]
        [Min(0f)] public float shadowBias = 0.01f;

        [Tooltip("Tint color multiplied with the decal texture.")]
        public Color color = Color.white;

        [Tooltip("Overall opacity of the decal.")]
        [Range(0f, 1f)]
        public float opacity = 1f;

        [Header("Fading")]
        [Tooltip("Surfaces more glancing than this angle fade out the decal. 0 = no fade, higher = more aggressive fade.")]
        [Range(0f, 1f)]
        public float angleFade = 0.3f;

        [Tooltip("Width of the soft fade at the edges of the projection volume. 0 = hard clip, 0.5 = fade across entire half.")]
        [Range(0f, 0.5f)]
        public float edgeFadeWidth = 0.1f;

        [Tooltip("Alpha clipping range. Pixels below the min are discarded, pixels above the max are fully visible. Pixels in between are dithered (when Dither Transparency is on) or hard-clipped at the midpoint (when off). Set min = max for a hard cutoff.")]
        [MinMaxSlider(0f, 1f)]
        public Vector2 alphaCutoffRange = new Vector2(0.5f, 0.5f);

        [Tooltip("Use PSX-style dithered screendoor transparency instead of smooth alpha blending.")]
        public bool ditherTransparency;

        [Header("Lighting")]
        [Tooltip("Sample dynamic lights and baked light probes when shading the decal. When off, the decal is fully unlit.")]
        public bool lit;

        [Tooltip("BRDF used by the decal when lit. Match the receiving surfaces for consistency.")]
        public DecalBRDFMode brdfMode = DecalBRDFMode.Lambert;

        [Header("Distance")]
        [Tooltip("Maximum distance from the camera at which the decal is rendered.")]
        [Min(0f)]
        public float drawDistance = 1000f;

        [Tooltip("Fraction of draw distance at which the decal begins fading out. 0 = fade over entire range, 1 = no fade.")]
        [Range(0f, 1f)]
        public float startFade = 0.9f;

        Material m_Material;
        Mesh m_CubeMesh;
        MaterialPropertyBlock m_PropertyBlock;

        public Material material => m_Material;
        public Mesh cubeMesh => m_CubeMesh;

        public Vector3 size => new Vector3(width, projectionDepth, height);

        public Matrix4x4 GetDrawMatrix()
        {
            return Matrix4x4.TRS(transform.position, transform.rotation, size);
        }

        public Matrix4x4 GetWorldToDecalMatrix()
        {
            return GetDrawMatrix().inverse;
        }

        void OnEnable()
        {
            EnsureResources();
            PSXDecalSystem.Register(this);
        }

        void OnDisable()
        {
            PSXDecalSystem.Unregister(this);
        }

        void OnDestroy()
        {
            CoreUtils.Destroy(m_CubeMesh);
            if (m_Material != null)
            {
                CoreUtils.Destroy(m_Material);
                m_Material = null;
            }
        }

        void EnsureResources()
        {
            if (m_CubeMesh == null)
            {
                m_CubeMesh = BuildCubeMesh();
            }

            if (m_Material == null)
            {
                var pipeline = GraphicsSettings.currentRenderPipeline as PSXRenderPipelineAsset;
                Shader shader = pipeline?.renderPipelineResources?.shaders?.decalPS;
                // Older resource assets may predate the serialized shader reference.
                if (!shader) shader = Shader.Find("PSX/PSXDecal");
                if (shader == null)
                {
                    Debug.LogError("PSXDecalProjector: Could not find shader 'PSX/PSXDecal'", this);
                }
                else
                {
                    m_Material = CoreUtils.CreateEngineMaterial(shader);
                }
            }

            if (m_PropertyBlock == null)
            {
                m_PropertyBlock = new MaterialPropertyBlock();
            }
        }

        void ApplyBlendMode()
        {
            if (m_Material == null) return;

            switch (blendMode)
            {
                case DecalBlendMode.Additive:
                    m_Material.SetFloat(s_BlendOpID, (float)BlendOp.Add);
                    m_Material.SetFloat(s_SrcBlendID, (float)BlendMode.SrcAlpha);
                    m_Material.SetFloat(s_DstBlendID, (float)BlendMode.One);
                    m_Material.DisableKeyword(k_MultiplyKeyword);
                    break;
                case DecalBlendMode.Multiply:
                    m_Material.SetFloat(s_BlendOpID, (float)BlendOp.Add);
                    m_Material.SetFloat(s_SrcBlendID, (float)BlendMode.DstColor);
                    m_Material.SetFloat(s_DstBlendID, (float)BlendMode.Zero);
                    m_Material.EnableKeyword(k_MultiplyKeyword);
                    break;
                case DecalBlendMode.Subtractive:
                    // Matches PSXLit's Subtractive: result = dst - src.rgb * src.a
                    m_Material.SetFloat(s_BlendOpID, (float)BlendOp.ReverseSubtract);
                    m_Material.SetFloat(s_SrcBlendID, (float)BlendMode.SrcAlpha);
                    m_Material.SetFloat(s_DstBlendID, (float)BlendMode.One);
                    m_Material.DisableKeyword(k_MultiplyKeyword);
                    break;
                default:
                    m_Material.SetFloat(s_BlendOpID, (float)BlendOp.Add);
                    m_Material.SetFloat(s_SrcBlendID, (float)BlendMode.SrcAlpha);
                    m_Material.SetFloat(s_DstBlendID, (float)BlendMode.OneMinusSrcAlpha);
                    m_Material.DisableKeyword(k_MultiplyKeyword);
                    break;
            }

            if (ditherTransparency)
                m_Material.EnableKeyword(k_DitherKeyword);
            else
                m_Material.DisableKeyword(k_DitherKeyword);

            if (lit)
                m_Material.EnableKeyword(k_LitKeyword);
            else
                m_Material.DisableKeyword(k_LitKeyword);

            if (brdfMode == DecalBRDFMode.WrappedLighting)
            {
                m_Material.EnableKeyword(k_BRDFWrappedKeyword);
                m_Material.DisableKeyword(k_BRDFLambertKeyword);
            }
            else
            {
                m_Material.EnableKeyword(k_BRDFLambertKeyword);
                m_Material.DisableKeyword(k_BRDFWrappedKeyword);
            }
        }

        // Pack the alpha clipping range into the scale/bias/midpoint vector consumed by
        // ComputeAndFetchAlphaClippingParameters. Matches PSXLit's _AlphaClippingScaleBiasMinMax format.
        Vector4 GetAlphaClippingScaleBiasMinMax()
        {
            float min = Mathf.Min(alphaCutoffRange.x, alphaCutoffRange.y);
            float max = Mathf.Max(alphaCutoffRange.x, alphaCutoffRange.y);
            float range = Mathf.Max(0.0001f, max - min);
            float scale = 1f / range;
            float bias = -min * scale;
            float midpoint = (min + max) * 0.5f;
            return new Vector4(scale, bias, midpoint, 0f);
        }

        // Pack a SphericalHarmonicsL2 into Unity's 7-vector unity_SH* convention used by SampleSH9().
        // Cosine convolution is pre-applied and the L2 z^2 term is folded into the L0 constant.
        static void PackSHCoefficients(
            SphericalHarmonicsL2 sh,
            out Vector4 SHAr, out Vector4 SHAg, out Vector4 SHAb,
            out Vector4 SHBr, out Vector4 SHBg, out Vector4 SHBb,
            out Vector4 SHC)
        {
            SHAr = new Vector4(sh[0, 3], sh[0, 1], sh[0, 2], sh[0, 0] - sh[0, 6]);
            SHAg = new Vector4(sh[1, 3], sh[1, 1], sh[1, 2], sh[1, 0] - sh[1, 6]);
            SHAb = new Vector4(sh[2, 3], sh[2, 1], sh[2, 2], sh[2, 0] - sh[2, 6]);

            SHBr = new Vector4(sh[0, 4], sh[0, 5], sh[0, 6] * 3.0f, sh[0, 7]);
            SHBg = new Vector4(sh[1, 4], sh[1, 5], sh[1, 6] * 3.0f, sh[1, 7]);
            SHBb = new Vector4(sh[2, 4], sh[2, 5], sh[2, 6] * 3.0f, sh[2, 7]);

            SHC = new Vector4(sh[0, 8], sh[2, 8], sh[1, 8], 1.0f);
        }

        public void SetupPropertyBlock(float distanceFade)
        {
            if (m_Material == null || m_PropertyBlock == null) return;

            ApplyBlendMode();
            m_PropertyBlock.SetMatrix(PSXShaderIDs._PSXDecalWorldToDecal, GetWorldToDecalMatrix());
            m_PropertyBlock.SetTexture(PSXShaderIDs._PSXDecalTexture, decalTexture != null ? decalTexture : Texture2D.whiteTexture);
            m_PropertyBlock.SetVector(s_ShadowMapID, useShadowMap && decalTexture != null
                ? new Vector4(decalTexture.width, decalTexture.height, Mathf.Max(0f, shadowBias) / Mathf.Max(projectionDepth, 1e-5f),
                    0.2f / Mathf.Max(projectionDepth, 1e-5f))
                : Vector4.zero);
            m_PropertyBlock.SetColor(PSXShaderIDs._PSXDecalColor, color);
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalNormalFadeAngle, angleFade);
            m_PropertyBlock.SetVector(PSXShaderIDs._PSXDecalAlphaClippingScaleBiasMinMax, GetAlphaClippingScaleBiasMinMax());
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalEdgeFadeWidth, edgeFadeWidth);
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalOpacity, opacity * distanceFade);

            if (lit)
            {
                // Always write both values. Pooled decals can move outside the probe grid.
                var probe = PSXDecalSystem.SampleVertexProbe?.Invoke(this) ?? default;
                m_PropertyBlock.SetVector(s_VertexProbeLightingID, probe.lighting);
                m_PropertyBlock.SetVector(s_VertexProbeParamsID, probe.parameters);

                LightProbes.GetInterpolatedProbe(transform.position, null, out SphericalHarmonicsL2 sh);
                PackSHCoefficients(sh,
                    out Vector4 SHAr, out Vector4 SHAg, out Vector4 SHAb,
                    out Vector4 SHBr, out Vector4 SHBg, out Vector4 SHBb,
                    out Vector4 SHC);
                m_PropertyBlock.SetVector(PSXShaderIDs.unity_SHAr, SHAr);
                m_PropertyBlock.SetVector(PSXShaderIDs.unity_SHAg, SHAg);
                m_PropertyBlock.SetVector(PSXShaderIDs.unity_SHAb, SHAb);
                m_PropertyBlock.SetVector(PSXShaderIDs.unity_SHBr, SHBr);
                m_PropertyBlock.SetVector(PSXShaderIDs.unity_SHBg, SHBg);
                m_PropertyBlock.SetVector(PSXShaderIDs.unity_SHBb, SHBb);
                m_PropertyBlock.SetVector(PSXShaderIDs.unity_SHC,  SHC);
            }
        }

        public MaterialPropertyBlock GetPropertyBlock()
        {
            return m_PropertyBlock;
        }

        static Mesh BuildCubeMesh()
        {
            Vector3[] vertices = new Vector3[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3( 0.5f, -0.5f, -0.5f),
                new Vector3( 0.5f,  0.5f, -0.5f), new Vector3(-0.5f,  0.5f, -0.5f),
                new Vector3(-0.5f, -0.5f,  0.5f), new Vector3( 0.5f, -0.5f,  0.5f),
                new Vector3( 0.5f,  0.5f,  0.5f), new Vector3(-0.5f,  0.5f,  0.5f),
            };

            int[] triangles = new int[]
            {
                0, 2, 1, 0, 3, 2,
                1, 6, 5, 1, 2, 6,
                5, 7, 4, 5, 6, 7,
                4, 3, 0, 4, 7, 3,
                3, 6, 2, 3, 7, 6,
                4, 1, 5, 4, 0, 1,
            };

            Mesh mesh = new Mesh();
            mesh.name = "PSXDecalProjectorCube";
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            return mesh;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = GetDrawMatrix();
            Gizmos.color = new Color(0.5f, 1f, 0.5f, 0.3f);
            Gizmos.DrawWireCube(Vector3.zero, Vector3.one);
        }
    }

    public static class PSXDecalSystem
    {
        // Optional scene lighting provider. RGB = ambient, A = sun visibility.
        // Parameters match PSXLit (blend weight, two-part sun key, unused).
        public static System.Func<PSXDecalProjector, (Vector4 lighting, Vector4 parameters)> SampleVertexProbe;

        static readonly System.Collections.Generic.List<PSXDecalProjector> s_Decals = new System.Collections.Generic.List<PSXDecalProjector>();

        public static System.Collections.Generic.IReadOnlyList<PSXDecalProjector> decals => s_Decals;

        public static void Register(PSXDecalProjector decal)
        {
            if (!s_Decals.Contains(decal))
                s_Decals.Add(decal);
        }

        public static void Unregister(PSXDecalProjector decal)
        {
            s_Decals.Remove(decal);
        }
    }
}
