using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public enum DecalBlendMode
    {
        Blend,
        Additive,
        Multiply
    }

    [ExecuteAlways]
    [AddComponentMenu("HauntedPS1/PSX Decal Projector")]
    public class PSXDecalProjector : MonoBehaviour
    {
        static readonly int s_SrcBlendID = Shader.PropertyToID("_SrcBlend");
        static readonly int s_DstBlendID = Shader.PropertyToID("_DstBlend");
        const string k_MultiplyKeyword = "_DECAL_MULTIPLY";
        const string k_DitherKeyword = "_DECAL_DITHER";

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
        public Texture2D decalTexture;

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

        [Tooltip("Pixels with alpha below this are discarded.")]
        [Range(0f, 1f)]
        public float alphaCutoff = 0.01f;

        [Tooltip("Alpha values at or above this become fully opaque. Lower to push semi-transparent areas toward solid.")]
        [Range(0.01f, 1f)]
        public float alphaRemap = 1f;

        [Tooltip("Use PSX-style dithered screendoor transparency instead of smooth alpha blending.")]
        public bool ditherTransparency;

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
                Shader shader = Shader.Find("PSX/PSXDecal");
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
                    m_Material.SetFloat(s_SrcBlendID, (float)BlendMode.SrcAlpha);
                    m_Material.SetFloat(s_DstBlendID, (float)BlendMode.One);
                    m_Material.DisableKeyword(k_MultiplyKeyword);
                    break;
                case DecalBlendMode.Multiply:
                    m_Material.SetFloat(s_SrcBlendID, (float)BlendMode.DstColor);
                    m_Material.SetFloat(s_DstBlendID, (float)BlendMode.Zero);
                    m_Material.EnableKeyword(k_MultiplyKeyword);
                    break;
                default:
                    m_Material.SetFloat(s_SrcBlendID, (float)BlendMode.SrcAlpha);
                    m_Material.SetFloat(s_DstBlendID, (float)BlendMode.OneMinusSrcAlpha);
                    m_Material.DisableKeyword(k_MultiplyKeyword);
                    break;
            }

            if (ditherTransparency)
                m_Material.EnableKeyword(k_DitherKeyword);
            else
                m_Material.DisableKeyword(k_DitherKeyword);
        }

        public void SetupPropertyBlock(float distanceFade)
        {
            if (m_Material == null || m_PropertyBlock == null) return;

            ApplyBlendMode();
            m_PropertyBlock.SetMatrix(PSXShaderIDs._PSXDecalWorldToDecal, GetWorldToDecalMatrix());
            m_PropertyBlock.SetTexture(PSXShaderIDs._PSXDecalTexture, decalTexture != null ? decalTexture : Texture2D.whiteTexture);
            m_PropertyBlock.SetColor(PSXShaderIDs._PSXDecalColor, color);
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalNormalFadeAngle, angleFade);
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalAlphaCutoff, alphaCutoff);
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalEdgeFadeWidth, edgeFadeWidth);
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalOpacity, opacity * distanceFade);
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalAlphaRemap, alphaRemap);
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
