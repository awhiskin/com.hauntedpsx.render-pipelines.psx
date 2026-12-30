using UnityEngine.Scripting.APIUpdating;
using System.Collections.Generic;
using HauntedPSX.RenderPipelines.PSX.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HauntedPSX.RenderPipelines.PSX.Lighting
{
    /// <summary>
    /// Bakes lighting into vertex colours or UV2 lightmaps for the meshes under this object.
    /// Light comes from the scene's Baked and Mixed lights (ray-traced shadows), the sky (the skybox the
    /// scene's HPSXRP sky volume draws, blocked by whatever is around) and light bounced off nearby surfaces. Terrain in the scene
    /// is lit the same way, into a texture its PSX/PSXTerrain material reads. Press Bake (or Preview Bake, for a quick
    /// rough version while laying out) in the inspector. In play this provides the scene's baked probes.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [MovedFrom(true, "World", "Assembly-CSharp", null)]
    [AddComponentMenu("Rendering/HPSXRP/Vertex Light Baker")]
    public class VertexLightBaker : MonoBehaviour
    {
        public enum SkySource
        {
            [Tooltip("The skybox the scene's HPSXRP sky volume draws.")]
            SkyVolume,
            [Tooltip("Unity's Lighting > Environment ambient settings.")]
            UnityAmbient,
        }

        [Header("Mesh output")]
        [Tooltip("Bake a bilinear lightmap for each mesh on a UV2 copy. Off uses vertex colours. Bake again after switching.")]
        public bool bakeLightmaps;
        [Tooltip("Match filtered lighting across UV2 cuts on smooth mesh edges. Only affects new lightmap bakes.")]
        public bool stitchLightmapSeams = true;
        [Tooltip("Most lightmap samples per metre, up to 1024 × 1024 per renderer. The budget can lower it. Preview halves this density.")]
        [Range(1, 8)] public float texelsPerMetre = 4f;
        [Tooltip("Most lightmap texels in the scene, in millions; 0: no limit. Bake time and memory follow it. When the meshes would need more at Texels Per Metre, the bake picks the highest density that fits (the log says which). Preview uses a quarter.")]
        [Min(0f)] public float lightmapBudget = 2f;

        [Header("Sky")]
        [Tooltip("Where sky light comes from. Sky Volume uses the skybox texture of the scene's HPSXRP sky volume, so shade matches the sky drawn behind everything; Unity Ambient uses Lighting > Environment.")]
        public SkySource skySource = SkySource.SkyVolume;
        [Tooltip("Optional: a sky to light with instead of the sky volume's, as a PNG or JPG strip of six cube faces (+X, -X, +Y, -Y, +Z, -Z).")]
        public Texture skyTextureOverride;

        [Header("Quality")]
        [Tooltip("Rays per surface sample for sky light. More gives smoother ambient shading and a slower bake.")]
        [Min(1)] public int skyRays = 64;
        [Tooltip("Rays per surface sample for each bounce. Bounced light is soft, so it needs fewer rays than the sky.")]
        [Min(1)] public int bounceRays = 16;
        [Tooltip("Shadow rays per surface sample for each light with a Baked Shadow Angle (sun) or Baked Shadow Radius (point/spot) above 0. More gives smoother soft-shadow edges. Lights with no shadow size use one ray. Points clearly in full light or full shadow stop after five.")]
        [Min(1)] public int shadowRays = 8;
        [Tooltip("Times light bounces off surfaces. 0 gives direct light and sky only.")]
        [Range(0, 4)] public int bounces = 2;

        [Header("Look")]
        [Tooltip("Scales the light from the sky (the scene's ambient lighting).")]
        [Min(0f)] public float skyIntensity = 1f;
        [Tooltip("Scales the light surfaces reflect onto their surroundings.")]
        [Min(0f)] public float bounceIntensity = 1f;
        [Tooltip("The brightest light a sample can hold, as a multiple of white. Baking sets the volume's Vertex Color Lighting Multiplier to this.")]
        [Min(1f)] public float overbright = 2f;

        [Tooltip("Add realtime point and spot lights over the bake. Bake again to apply this setting.")]
        public bool receiveLocalLights = true;

        [Tooltip("Leave the probe sun's own light out of meshes and terrain, for a Sun Shadows component to add with live shadows. Its bounced light stays. Terrain's soft light is then smoothed too, as there are no shadow edges in it.")]
        public bool liveSun;

        [Header("Rays")]
        [Tooltip("How far (m) rays start off the surface, so a surface doesn't shadow itself.")]
        [Min(0.001f)] public float rayBias = 0.05f;
        [Tooltip("How far (m) a sky ray travels before it counts as reaching the sky.")]
        [Min(1f)] public float maxRayDistance = 500f;
        [Tooltip("Spacing (m) of the points lit on terrain: the detail of its baked lighting. Halving it takes about four times as long.")]
        [Min(1f)] public float terrainSampleSpacing = 4f;

        [Header("Dynamic probes")]
        [Tooltip("Bake an ambient tint and sun visibility for moving objects. Uniform 4×4×4 blocks share one value within 0.02 linear RGB.")]
        public bool bakeProbes;
        [Tooltip("Fit the box round every mesh in the bake, and use the finest spacing the probe budget allows. Turn it off to set both by hand.")]
        public bool fitProbes = true;
        [Tooltip("World-space box for probe receivers. Allow an extra cell on each side for the edge fade.")]
        public Bounds probeBounds = new Bounds(new Vector3(0, 31.25f, 0), new Vector3(126, 62, 126));
        [Min(0.25f)] public float probeSpacing = 2f;
        [Tooltip("Optional Mixed directional light. If empty, use the scene's only Mixed directional light.")]
        public Light probeSun;

        [HideInInspector] public VertexLightingData lightingData;
        [HideInInspector] public Light bakedSun;

        [Header("Smoothing")]
        [Tooltip("Sky and bounce light on meshes are averaged with nearby points (within this many metres) on the same surface: close, facing the same way and in the same plane. This evens out the random spread of their rays; corners and parallel surfaces don't blend. Direct light and shadows aren't smoothed. Points at the same spot facing the same way (seams between meshes) always share one value. Raise it to clean up blotchy walls and floors, lower it if dark corners spread. 0 only welds seams. Terrain isn't smoothed, except with Live Sun.")]
        [Min(0f)] public float indirectSmoothing = 2.5f;

        [Header("ProBuilder")]
        [Tooltip("In vertex mode ProBuilder meshes are lit on a copy cut along a world-aligned grid this many metres apart (on X, Y and Z), so big flat faces get points to light. The copy is drawn by a child object in place of the ProBuilder mesh until the bake is cleared or the mesh is edited. 0 lights them as they are.")]
        [Min(0f)] public float proBuilderGridSize = 2f;

        static readonly Dictionary<Scene, VertexLightBaker> Active = new Dictionary<Scene, VertexLightBaker>();

        public static VertexLightBaker ForScene(Scene scene) => Active.TryGetValue(scene, out var baker) ? baker : null;

        void OnEnable()
        {
            Active[gameObject.scene] = this;
            PSXDecalSystem.SampleVertexProbe = SampleDecalProbe;
        }

        void OnDisable()
        {
            if (ForScene(gameObject.scene) == this) Active.Remove(gameObject.scene);
            if (Active.Count == 0) PSXDecalSystem.SampleVertexProbe = null;
        }

        static (Vector4, Vector4) SampleDecalProbe(PSXDecalProjector decal)
        {
            var baker = ForScene(decal.gameObject.scene);
            if (!baker || !baker.bakeProbes || !baker.lightingData) return default;

            // Projectors sit on the surface. Sample half a probe cell out into free space.
            var grid = baker.lightingData.probes;
            if (grid == null) return default;
            var point = decal.transform.position + decal.transform.up * (0.5f * grid.Spacing);
            if (!grid.Sample(point, out var light, out float blend)) return default;

            var key = baker.bakedSun ? PSXRenderPipeline.ProbeLightKey(baker.bakedSun) : new Vector2(-1, -1);
            return (light, new Vector4(blend, key.x, key.y, 0));
        }

        void OnDrawGizmosSelected()
        {
            if (!bakeProbes) return;
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(probeBounds.center, probeBounds.size);
        }
    }
}
