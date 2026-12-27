using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    /// <summary>
    /// Gives a point or spot light another position for objects on <see cref="PSXFirstPersonLayers"/>. Those are drawn as if no wall
    /// were in their way, so a light on one can really be behind a wall. This keeps it there for them, and the light's own transform
    /// says where it is for the world. It stays one light, and takes one place among those that light each object.
    /// </summary>
    [RequireComponent(typeof(Light)), DisallowMultipleComponent]
    [AddComponentMenu("HauntedPS1/PSX Held Light")]
    public sealed class PSXHeldLight : MonoBehaviour
    {
        [Tooltip("Where the light is for held objects, in world space.")]
        public Vector3 position;
    }
}
