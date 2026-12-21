using System;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    // Preserve the script GUID for existing profiles. Core excludes obsolete
    // components from the volume stack and Add Override menu.
    [Serializable, Obsolete("Framebuffer compression was removed. Remove this override from old profiles.")]
    public sealed class CompressionVolume : VolumeComponent { }
}
