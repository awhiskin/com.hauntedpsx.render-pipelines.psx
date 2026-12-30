using UnityEngine.Scripting.APIUpdating;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting
{
    /// <summary>
    /// Marks a renderer lit by <see cref="VertexLightBaker"/>: its baked vertex colours are in the renderer's
    /// additional vertex stream, over <see cref="sourceMesh"/>. A mesh needing a UV2 unwrap or a ProBuilder grid cut is
    /// drawn by <see cref="proxy"/>, a child holding the lit copy, with this renderer switched off. (Older bakes
    /// swapped the MeshFilter's mesh for a coloured copy; clearing or re-baking puts the source back.)
    /// </summary>
    [DisallowMultipleComponent]
    [MovedFrom(true, "World", "Assembly-CSharp", null)]
    public class VertexLitMesh : MonoBehaviour
    {
        [Tooltip("The mesh before baking.")]
        public Mesh sourceMesh;

        [Tooltip("Child drawing the lightmapped or grid-cut copy in place of this renderer.")]
        public GameObject proxy;

        [Tooltip("Drawn as part of a larger mesh, joined with others after the bake. Changing this mesh shows only after the next one.")]
        public bool merged;

        [Tooltip("Fingerprint of the mesh the proxy was cut from: when the mesh no longer matches, the proxy is dropped.")]
        public int sourceHash;
    }
}
