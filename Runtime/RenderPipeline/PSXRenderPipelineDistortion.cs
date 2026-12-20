using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public partial class PSXRenderPipeline
    {
        static readonly int DistortionSource = Shader.PropertyToID("_PSXDistortionSource");
        static readonly int DistortionSize = Shader.PropertyToID("_PSXDistortionSize");
        readonly Plane[] distortionPlanes = new Plane[6];

        void DrawDistortion(ScriptableRenderContext context, Camera camera, RTHandle color, RTHandle depth,
                            int width, int height)
        {
            if (PSXDistortion.Active.Count == 0)
                return;

            GeometryUtility.CalculateFrustumPlanes(camera, distortionPlanes);
            CommandBuffer cmd = null;
            foreach (var effect in PSXDistortion.Active)
            {
                if (!effect.CanDraw(camera, distortionPlanes))
                    continue;

                var material = effect.Target.sharedMaterial;
                int pass = material ? material.FindPass("PSXDistortion") : -1;
                if (pass < 0)
                    continue;

                // All effects sample the same undistorted scene, including world transparents.
                if (cmd == null)
                {
                    cmd = CommandBufferPool.Get("PSX Local Distortion");
                    CopySceneColor(cmd, color, DistortionSource, width, height);
                    cmd.SetGlobalVector(DistortionSize, new Vector4(width, height, 1f / width, 1f / height));
                    cmd.SetRenderTarget(color.rt, depth.rt);
                    SetViewport(cmd, color);
                }
                cmd.DrawRenderer(effect.Target, material, 0, pass);
            }

            if (cmd == null)
                return;

            cmd.ReleaseTemporaryRT(DistortionSource);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
    }
}
