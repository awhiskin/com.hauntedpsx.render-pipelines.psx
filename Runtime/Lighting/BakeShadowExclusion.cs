using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting
{
    /// <summary>Selected faces receive baked lighting but do not block the baker's rays.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(MeshRenderer))]
    [AddComponentMenu("Rendering/HPSXRP/Bake Shadow Exclusion")]
    public sealed class BakeShadowExclusion : MonoBehaviour
    {
        public enum Selection { AtlasRegion, UV3Mask }

        [Tooltip("Select by the original texture coordinates, or mark all three corners of a face with UV3.x >= 0.5. Re-bake after changes.")]
        public Selection selection;

        [Tooltip("All three UV0 corners must lie in this rectangle, including its edges. Uses mesh coordinates before texture tiling and offset.")]
        public Rect atlasRegion;

        public bool Contains(Vector2 uv) => selection == Selection.UV3Mask
            ? uv.x >= .5f
            : atlasRegion.width > 0 && atlasRegion.height > 0 &&
              uv.x >= atlasRegion.xMin && uv.x <= atlasRegion.xMax &&
              uv.y >= atlasRegion.yMin && uv.y <= atlasRegion.yMax;
    }
}
