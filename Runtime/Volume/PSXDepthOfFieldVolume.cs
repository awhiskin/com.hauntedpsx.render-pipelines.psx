using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    /// <summary>Blurs whatever is nearer or further than a sharp range. The HUD stays sharp.</summary>
    [Serializable, VolumeComponentMenu("HauntedPS1/PSX Depth Of Field")]
    public sealed class PSXDepthOfFieldVolume : VolumeComponent
    {
        public BoolParameter isEnabled = new BoolParameter(false);

        [Header("Near")]
        [Tooltip("How much of the blur shows on near objects. Zero skips it.")]
        public ClampedFloatParameter nearStrength = new ClampedFloatParameter(0f, 0f, 1f);
        [Tooltip("Anything nearer than this is fully blurred, in metres.")]
        public MinFloatParameter nearBlurred = new MinFloatParameter(0.2f, 0f);
        [Tooltip("Sharp from here on, in metres.")]
        public MinFloatParameter nearSharp = new MinFloatParameter(0.5f, 0f);
        [Tooltip("Size of the near blur, as a percentage of the picture's height.")]
        public ClampedFloatParameter nearRadius = new ClampedFloatParameter(1.5f, 0f, 5f);

        [Tooltip("Size of a small blur for the sharp part of objects on PSXFirstPersonLayers, as a percentage of the picture's height. It needs the near or far blur on.")]
        public ClampedFloatParameter heldRadius = new ClampedFloatParameter(0f, 0f, 1f);

        [Header("Far")]
        [Tooltip("How much of the blur shows in the distance. Zero skips it.")]
        public ClampedFloatParameter farStrength = new ClampedFloatParameter(0f, 0f, 1f);
        [Tooltip("Sharp up to here, in metres.")]
        public MinFloatParameter farSharp = new MinFloatParameter(40f, 0f);
        [Tooltip("Anything further than this is fully blurred, in metres.")]
        public MinFloatParameter farBlurred = new MinFloatParameter(120f, 0f);
        [Tooltip("Size of the far blur, as a percentage of the picture's height.")]
        public ClampedFloatParameter farRadius = new ClampedFloatParameter(0.6f, 0f, 5f);

        [Tooltip("Step the blur with distance, like the layered blurs in PS2 games. Zero is smooth.")]
        public ClampedIntParameter bands = new ClampedIntParameter(0, 0, 8);
    }
}
