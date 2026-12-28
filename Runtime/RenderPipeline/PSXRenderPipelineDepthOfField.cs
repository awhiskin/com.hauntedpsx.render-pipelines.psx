using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public partial class PSXRenderPipeline
    {
        Material depthOfFieldMaterial;
        static readonly int DofScene = Shader.PropertyToID("_PSXDofScene");
        static readonly int DofDepth = Shader.PropertyToID("_PSXDofDepth");
        static readonly int DofNear = Shader.PropertyToID("_PSXDofNear");
        static readonly int DofBehind = Shader.PropertyToID("_PSXDofBehind");
        static readonly int DofFar = Shader.PropertyToID("_PSXDofFar");
        static readonly int DofScratch = Shader.PropertyToID("_PSXDofScratch");
        static readonly int DofSource = Shader.PropertyToID("_PSXDofSource");
        static readonly int DofSize = Shader.PropertyToID("_PSXDofSize");
        static readonly int DofLens = Shader.PropertyToID("_PSXDofLens");
        static readonly int DofHeldLens = Shader.PropertyToID("_PSXDofHeldLens");
        static readonly int DofNearRange = Shader.PropertyToID("_PSXDofNearRange");
        static readonly int DofFarRange = Shader.PropertyToID("_PSXDofFarRange");
        static readonly int DofBands = Shader.PropertyToID("_PSXDofBands");
        static readonly int DofHeldSoft = Shader.PropertyToID("_PSXDofHeldSoft");
        static readonly int DofRadius = Shader.PropertyToID("_PSXDofRadius");

        void DrawDepthOfField(CommandBuffer cmd, Camera camera, RTHandle color, RTHandle depth, int width, int height)
        {
            var settings = VolumeManager.instance.stack.GetComponent<PSXDepthOfFieldVolume>();
            if (!depthOfFieldMaterial || !settings || !settings.isEnabled.value || depth == null || !depth.rt ||
                camera.orthographic || PSXCamera.IsOverlay(camera))
                return;
            bool near = settings.nearStrength.value > 0f && settings.nearRadius.value > 0f;
            bool far = settings.farStrength.value > 0f && settings.farRadius.value > 0f;
            if (!near && !far) return;

            cmd.BeginSample("PSX Depth Of Field");
            CopySceneColor(cmd, color, DofScene, width, height);
            int w = (width + 1) / 2, h = (height + 1) / 2;
            cmd.SetGlobalVector(DofSize, new Vector4(width, height, w, h));
            cmd.SetGlobalVector(DofLens, new Vector4(camera.nearClipPlane, camera.farClipPlane, 0f, 0f));
            bool held = PSXFirstPersonLayers.For(camera) != 0;
            camera.TryGetComponent<PSXFirstPersonLayers>(out var option);
            cmd.SetGlobalVector(DofHeldLens, held ? new Vector4(option.Near, option.Far, PSXFirstPersonLayers.Slice, 0f) : Vector4.zero);
            cmd.SetGlobalVector(DofNearRange, Range(settings.nearSharp.value, settings.nearBlurred.value, near ? settings.nearStrength.value : 0f));
            cmd.SetGlobalVector(DofFarRange, Range(settings.farSharp.value, settings.farBlurred.value, far ? settings.farStrength.value : 0f));
            cmd.SetGlobalFloat(DofBands, settings.bands.value);

            // Detach depth before sampling it.
            cmd.SetRenderTarget(color.rt);
            cmd.SetGlobalTexture(DofDepth, depth.rt, RenderTextureSubElement.Depth);

            float soft = settings.heldRadius.value * 0.01f * height;
            if (held && soft > 0.2f) // or it's too small to show
            {
                cmd.SetGlobalVector(DofHeldSoft, new Vector4(soft * width / (height * camera.aspect), soft, 0f, 0f));
                SetViewport(cmd, color);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, depthOfFieldMaterial, 0, 6);
                cmd.CopyTexture(color.rt, 0, 0, 0, 0, width, height, DofScene, 0, 0, 0, 0);
            }

            // Colour is weighted by how blurred each pixel is, so sharp objects never smear into the blur around them.
            var format = SystemInfo.IsFormatSupported(GraphicsFormat.R16G16B16A16_SFloat, GraphicsFormatUsage.Render)
                ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
            var desc = new RenderTextureDescriptor(w, h, format, 0) { sRGB = false };
            cmd.GetTemporaryRT(DofScratch, desc, FilterMode.Bilinear);
            if (near)
            {
                Spread(DofNear, 0, settings.nearRadius.value);
                // What a blurred edge should show through it, guessed from the scene beside it.
                Spread(DofBehind, 1, settings.nearRadius.value);
            }
            else
            {
                cmd.SetGlobalTexture(DofNear, Texture2D.blackTexture);
                cmd.SetGlobalTexture(DofBehind, Texture2D.blackTexture);
            }
            if (far) Spread(DofFar, 2, settings.farRadius.value);
            else cmd.SetGlobalTexture(DofFar, Texture2D.blackTexture);

            cmd.SetRenderTarget(color.rt);
            SetViewport(cmd, color);
            cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, depthOfFieldMaterial, 0, 5);

            cmd.SetGlobalTexture(DofDepth, Texture2D.blackTexture);
            BindRasterTarget(cmd, color, depth);
            if (near)
            {
                cmd.ReleaseTemporaryRT(DofNear);
                cmd.ReleaseTemporaryRT(DofBehind);
            }
            if (far) cmd.ReleaseTemporaryRT(DofFar);
            cmd.ReleaseTemporaryRT(DofScratch);
            cmd.ReleaseTemporaryRT(DofScene);
            cmd.EndSample("PSX Depth Of Field");

            // Distance to blur as distance * x + y, up to a strength of z.
            static Vector4 Range(float sharp, float blurred, float strength)
            {
                float span = blurred - sharp;
                float scale = 1f / (Mathf.Abs(span) < 0.001f ? 0.001f * (span < 0f ? -1f : 1f) : span);
                return new Vector4(scale, -sharp * scale, strength, 0f);
            }

            // Pick out one layer at half size, scatter it over a disc, then fill the gaps between samples.
            void Spread(int target, int pick, float percent)
            {
                cmd.GetTemporaryRT(target, desc, FilterMode.Bilinear);
                cmd.SetRenderTarget(target);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, depthOfFieldMaterial, 0, pick);
                float radius = percent * 0.01f;
                cmd.SetGlobalVector(DofRadius, new Vector4(radius / camera.aspect, radius, 0f, 0f));
                cmd.SetGlobalTexture(DofSource, target);
                cmd.SetRenderTarget(DofScratch);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, depthOfFieldMaterial, 0, 3);
                cmd.SetGlobalTexture(DofSource, DofScratch);
                cmd.SetRenderTarget(target);
                cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, depthOfFieldMaterial, 0, 4);
            }
        }
    }
}
