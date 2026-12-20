using UnityEngine.Scripting.APIUpdating;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting
{
    /// <summary>Holds a scene's packed probes, render meshes and lighting textures. Written by the vertex light bake.</summary>
    [MovedFrom(true, "World", "Assembly-CSharp", null)]
    public class VertexLightingData : ScriptableObject
    {
        [HideInInspector] public VertexProbeGrid probes;
    }
}
