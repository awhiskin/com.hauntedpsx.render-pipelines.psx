using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public partial class PSXRenderPipeline
    {
        static readonly int EnvironmentCube = Shader.PropertyToID("_PSXEnvironmentCube");
        static readonly int EnvironmentParams = Shader.PropertyToID("_PSXEnvironmentParams");

        static void PushEnvironmentParameters(CommandBuffer cmd)
        {
            var settings = VolumeManager.instance.stack.GetComponent<EnvironmentVolume>();
            var cube = settings?.cubemap.value;
            bool available = cube != null && settings.strength.value > 0f;
            // Always replace both globals, including on cameras without a volume.
            cmd.SetGlobalTexture(EnvironmentCube, available ? cube : CoreUtils.blackCubeTexture);
            cmd.SetGlobalVector(EnvironmentParams, available
                ? new Vector4(1f, settings.strength.value, 0f, 0f)
                : Vector4.zero);
        }
    }
}
