using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    /// <summary>Optional camera-local replacement for the blended accumulation volume.
    /// Return null to suppress accumulation and release history on this render.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public abstract class PSXCameraAccumulation : MonoBehaviour
    {
        public abstract AccumulationMotionBlurVolume EvaluateAccumulation();
    }
}
