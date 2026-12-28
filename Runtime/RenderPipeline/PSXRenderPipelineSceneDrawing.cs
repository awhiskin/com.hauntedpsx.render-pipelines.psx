using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public partial class PSXRenderPipeline
    {
        static readonly int SceneDepth = Shader.PropertyToID("_PSXSceneDepth");
        static readonly int SceneDepthSize = Shader.PropertyToID("_PSXSceneDepthSize");

        /// <summary>
        /// Draw over the world once all of it is there, and before see-through held objects, depth of field, bloom and grading.
        /// Shaders can load the frame's depth from _PSXSceneDepth. _PSXSceneDepthSize has its width and height, and the share of the
        /// depth range nearest the camera that held objects have. There's no depth to test against. It isn't called for overlay
        /// cameras, or without a depth buffer.
        /// </summary>
        public static event Action<CommandBuffer, Camera> DrawingOverScene;

        static void DrawOverScene(ScriptableRenderContext context, Camera camera, RTHandle color, RTHandle depth, int width, int height)
        {
            if (DrawingOverScene == null || depth == null || !depth.rt || PSXCamera.IsOverlay(camera)) return;
            var cmd = CommandBufferPool.Get("PSX Over Scene");
            // Detach depth before sampling it.
            cmd.SetRenderTarget(color.rt);
            SetViewport(cmd, color);
            cmd.SetGlobalTexture(SceneDepth, depth.rt, RenderTextureSubElement.Depth);
            cmd.SetGlobalVector(SceneDepthSize, new Vector4(width, height, PSXFirstPersonLayers.For(camera) != 0 ? PSXFirstPersonLayers.Slice : 0f, 0f));
            DrawingOverScene(cmd, camera);
            cmd.SetGlobalTexture(SceneDepth, Texture2D.blackTexture);
            BindRasterTarget(cmd, color, depth);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
    }
}
