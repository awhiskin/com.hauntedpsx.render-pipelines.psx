using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    [ExecuteAlways]
    [AddComponentMenu("HauntedPS1/PSX Decal Projector")]
    public class PSXDecalProjector : MonoBehaviour
    {
        static readonly int s_WorldToDecalID = Shader.PropertyToID("_PSXDecalWorldToDecal");

        [Tooltip("The decal texture to project.")]
        public Texture2D decalTexture;

        [Tooltip("Tint color multiplied with the decal texture.")]
        public Color color = Color.white;

        [Tooltip("Surfaces more glancing than this angle fade out the decal. 0 = no fade, higher = more aggressive fade.")]
        [Range(0f, 1f)]
        public float normalFadeAngle = 0.3f;

        [Tooltip("Pixels with alpha below this are discarded.")]
        [Range(0f, 1f)]
        public float alphaCutoff = 0.01f;

        Material m_Material;
        Mesh m_CubeMesh;
        MaterialPropertyBlock m_PropertyBlock;

        public Material material => m_Material;
        public Mesh cubeMesh => m_CubeMesh;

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
                if (shader != null)
                {
                    m_Material = CoreUtils.CreateEngineMaterial(shader);
                }
            }

            if (m_PropertyBlock == null)
            {
                m_PropertyBlock = new MaterialPropertyBlock();
            }
        }

        public void SetupPropertyBlock()
        {
            if (m_Material == null || m_PropertyBlock == null) return;

            m_PropertyBlock.SetMatrix(s_WorldToDecalID, transform.worldToLocalMatrix);
            m_PropertyBlock.SetTexture(PSXShaderIDs._PSXDecalTexture, decalTexture != null ? decalTexture : Texture2D.whiteTexture);
            m_PropertyBlock.SetColor(PSXShaderIDs._PSXDecalColor, color);
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalNormalFadeAngle, normalFadeAngle);
            m_PropertyBlock.SetFloat(PSXShaderIDs._PSXDecalAlphaCutoff, alphaCutoff);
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
                0, 2, 1, 0, 3, 2, // front
                1, 6, 5, 1, 2, 6, // right
                5, 7, 4, 5, 6, 7, // back
                4, 3, 0, 4, 7, 3, // left
                3, 6, 2, 3, 7, 6, // top
                4, 1, 5, 4, 0, 1, // bottom
            };

            Mesh mesh = new Mesh();
            mesh.name = "PSXDecalProjectorCube";
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            return mesh;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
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
