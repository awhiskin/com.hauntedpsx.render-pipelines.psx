using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    [Serializable, VolumeComponentMenu("HauntedPS1/PSX Colour Grading")]
    public sealed class PSXColorGradingVolume : VolumeComponent
    {
        public BoolParameter isEnabled = new BoolParameter(false);
        [Tooltip("Exposure adjustment in stops, applied in linear light.")]
        public ClampedFloatParameter exposure = new ClampedFloatParameter(0f, -4f, 4f);
        [Tooltip("Percentage change in midtone contrast.")]
        public ClampedFloatParameter contrast = new ClampedFloatParameter(0f, -100f, 100f);
        [Tooltip("Percentage change in saturation.")]
        public ClampedFloatParameter saturation = new ClampedFloatParameter(0f, -100f, 100f);
        [Tooltip("Cool to warm colour balance.")]
        public ClampedFloatParameter temperature = new ClampedFloatParameter(0f, -100f, 100f);
        [Tooltip("Green to magenta colour balance.")]
        public ClampedFloatParameter tint = new ClampedFloatParameter(0f, -100f, 100f);
        public Vector3Parameter lift = new Vector3Parameter(Vector3.zero);
        public Vector3Parameter gamma = new Vector3Parameter(Vector3.one);
        public Vector3Parameter gain = new Vector3Parameter(Vector3.one);
        [Tooltip("Horizontal RGB lookup strip, e.g. 1024 × 32. Import as linear data, uncompressed, without mipmaps.")]
        public TextureParameter lut = new TextureParameter(null);
        public ClampedFloatParameter lutStrength = new ClampedFloatParameter(1f, 0f, 1f);
    }
}
