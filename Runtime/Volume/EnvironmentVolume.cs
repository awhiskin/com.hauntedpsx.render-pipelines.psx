using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    [Serializable, VolumeComponentMenu("HauntedPS1/EnvironmentVolume")]
    public sealed class EnvironmentVolume : VolumeComponent
    {
        [Tooltip("Shared by scene reflections and distant water. Leave empty to disable.")]
        public NoInterpCubemapParameter cubemap = new NoInterpCubemapParameter(null);

        [Tooltip("Linear multiplier for reflected RGB. Zero disables scene reflections.")]
        public MinFloatParameter strength = new MinFloatParameter(1f, 0f);
    }
}
