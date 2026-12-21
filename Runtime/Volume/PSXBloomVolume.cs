using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    [Serializable, VolumeComponentMenu("HauntedPS1/PSX Bloom")]
    public sealed class PSXBloomVolume : VolumeComponent
    {
        public BoolParameter isEnabled = new BoolParameter(false);
        public ClampedFloatParameter intensity = new ClampedFloatParameter(0.35f, 0f, 2f);
        [Tooltip("Brightness in the LDR scene buffer where highlights begin to glow.")]
        public ClampedFloatParameter threshold = new ClampedFloatParameter(0.72f, 0f, 1f);
        public ClampedFloatParameter softKnee = new ClampedFloatParameter(0.15f, 0f, 0.5f);
        public ClampedFloatParameter radius = new ClampedFloatParameter(0.65f, 0f, 1f);
        [Tooltip("Mix in a lightly blurred scene before drawing the HUD.")]
        public ClampedFloatParameter softFocus = new ClampedFloatParameter(0f, 0f, 1f);
        [Tooltip("Spread colour from midtones over a wider area, independently of highlight intensity.")]
        public ClampedFloatParameter diffuseGlow = new ClampedFloatParameter(0f, 0f, 1f);
        [Tooltip("Use screen blending for highlights to retain detail near white.")]
        public BoolParameter protectHighlights = new BoolParameter(false);
        [Tooltip("Reduce diffuse spill on pixels that were dark before bloom.")]
        public ClampedFloatParameter shadowPreservation = new ClampedFloatParameter(0f, 0f, 1f);
        [Tooltip("Extra HDR glow from participating materials. Zero skips the emission pass.")]
        public ClampedFloatParameter emissionStrength = new ClampedFloatParameter(0f, 0f, 2f);
        [Tooltip("Only submit these camera-visible layers for HDR emission. Include layers whose materials or property blocks can start glowing at runtime.")]
        public LayerMaskParameter emissionLayers = new LayerMaskParameter(-1);
        public ColorParameter tint = new ColorParameter(Color.white, false, false, true);
        [Tooltip("Divide the reference height by this value to set the glow buffer height. Larger values give a wider, softer glow.")]
        public ClampedIntParameter downsample = new ClampedIntParameter(4, 2, 8);
        public ClampedIntParameter iterations = new ClampedIntParameter(4, 1, 6);
        [Tooltip("Keep glow size consistent across resolutions. Set to the screen height used for tuning, or 0 for the original pixel-based sizing.")]
        public ClampedIntParameter referenceHeight = new ClampedIntParameter(1080, 0, 4320);
    }
}
