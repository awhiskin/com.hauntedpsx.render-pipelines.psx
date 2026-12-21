using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    /// <summary>Multisample the world before water, transparents and post-processing.</summary>
    [RequireComponent(typeof(Camera)), DisallowMultipleComponent]
    [AddComponentMenu("HauntedPS1/PSX Opaque MSAA")]
    public sealed class PSXOpaqueMSAA : MonoBehaviour
    {
        internal static bool Requested(Camera camera, CameraVolume settings)
        {
            return camera.cameraType == CameraType.Game && camera.allowMSAA && !PSXCamera.IsOverlay(camera)
                && settings.isDepthBufferEnabled.value && settings.isClearDepthAfterBackgroundEnabled.value
                && camera.TryGetComponent<PSXOpaqueMSAA>(out var option) && option.isActiveAndEnabled;
        }
    }

    public partial class PSXRenderPipeline
    {
        static readonly int OpaqueSamples = Shader.PropertyToID("_PSXOpaqueSamples");

        static bool BeginOpaqueMSAA(CommandBuffer cmd, Camera camera, RTHandle depth, int width, int height)
        {
            if (depth == null || !depth.rt || (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
                return false;

            var settings = VolumeManager.instance.stack.GetComponent<CameraVolume>();
            if (!PSXOpaqueMSAA.Requested(camera, settings ? settings : CameraVolume.@default))
                return false;

            var desc = new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 24)
            {
                msaaSamples = 4, bindMS = false, sRGB = false
            };
            if (SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc) != 4) return false;

            cmd.GetTemporaryRT(OpaqueSamples, desc, FilterMode.Point);
            cmd.SetRenderTarget(OpaqueSamples);
            cmd.SetViewport(new Rect(0, 0, width, height));
            return true;
        }

        static void ResolveOpaqueMSAA(ScriptableRenderContext context, Camera camera, ref CullingResults culling,
            RTHandle color, RTHandle depth, int width, int height)
        {
            // Switching targets resolves colour. Reuse the alpha-tested depth path for a
            // single-sample depth attachment compatible with water, distortion and emission.
            var cmd = CommandBufferPool.Get("PSX Resolve Opaque MSAA");
            BindRasterTarget(cmd, color, depth);
            cmd.ClearRenderTarget(true, false, Color.clear);
            cmd.SetGlobalInt(PSXShaderIDs._PSXDecalPass, 1);
            context.ExecuteCommandBuffer(cmd);
            cmd.Clear();
            DrawMainOpaque(context, camera, ref culling, camera.cullingMask);
            cmd.SetGlobalInt(PSXShaderIDs._PSXDecalPass, 0);
            cmd.CopyTexture(OpaqueSamples, 0, 0, 0, 0, width, height, color.rt, 0, 0, 0, 0);
            BindRasterTarget(cmd, color, depth);
            cmd.ReleaseTemporaryRT(OpaqueSamples);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
    }
}
