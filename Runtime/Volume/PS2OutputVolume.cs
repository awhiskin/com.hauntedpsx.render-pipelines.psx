using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    [Serializable, VolumeComponentMenu("HauntedPS1/PS2 Output")]
    public sealed class PS2OutputVolume : VolumeComponent
    {
        [Tooltip("Filter the final framebuffer, including UI drawn into it.")]
        public BoolParameter isEnabled = new BoolParameter(false);

        [Tooltip("Upscale from sharp point sampling (0) to bilinear (1).")]
        public ClampedFloatParameter upscaleSmoothing = new ClampedFloatParameter(0.65f, 0f, 1f);

        [Tooltip("Blend adjacent source lines to reduce vertical flicker. At full strength the weights are 1:2:1.")]
        public ClampedFloatParameter flickerFilter = new ClampedFloatParameter(0.4f, 0f, 1f);

        [Tooltip("Soften horizontal detail over one source pixel on either side.")]
        public ClampedFloatParameter horizontalSoftness = new ClampedFloatParameter(0.15f, 0f, 1f);

        [Tooltip("Spread colour horizontally while retaining luminance detail.")]
        public ClampedFloatParameter colourBleed = new ClampedFloatParameter(0.2f, 0f, 1f);

        [Tooltip("Alternate even and odd source lines each frame and reconstruct missing lines from the current field.")]
        public BoolParameter interlaced = new BoolParameter(false);
    }
}
