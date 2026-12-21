using HauntedPSX.RenderPipelines.PSX.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Tests
{
    public class CameraCompositionTests
    {
        [TestCase(false, false, BlendMode.Zero)]
        [TestCase(false, true, BlendMode.Zero)]
        [TestCase(true, false, BlendMode.Zero)]
        [TestCase(true, true, BlendMode.Zero)]
        [TestCase(true, false, BlendMode.OneMinusSrcAlpha)]
        [TestCase(true, true, BlendMode.OneMinusSrcAlpha)]
        [TestCase(true, false, BlendMode.One)]
        [TestCase(true, true, BlendMode.One)]
        public void SecondCameraPreservesWorldOutsideItsCoverage(bool overlay, bool filtered, BlendMode destination)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null ||
                !(GraphicsSettings.currentRenderPipeline is PSXRenderPipelineAsset))
                Assert.Ignore("Requires a graphics device and an active HPSXRP asset.");

            var root = new GameObject("Camera composition");
            var target = new RenderTexture(320, 240, 24);
            var frame = new Texture2D(320, 240, TextureFormat.RGB24, false);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var red = new Material(Shader.Find("PSX/PSXLit"));
            var green = new Material(red);
            var previous = RenderTexture.active;
            bool asyncCompilation = ShaderUtil.allowAsyncCompilation;

            Camera MakeCamera(int layer, Material material, float z, float x, float width)
            {
                var go = new GameObject("View");
                go.transform.SetParent(root.transform, false);
                var camera = go.AddComponent<Camera>();
                camera.enabled = false;
                camera.cullingMask = 1 << layer;
                camera.targetTexture = target;
                camera.fieldOfView = 60;

                var panel = GameObject.CreatePrimitive(PrimitiveType.Quad);
                panel.layer = layer;
                panel.transform.SetParent(root.transform, false);
                panel.transform.localPosition = new Vector3(x, 0, z);
                panel.transform.localScale = new Vector3(width, 20, 1);
                panel.GetComponent<Renderer>().sharedMaterial = material;
                return camera;
            }

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                root.transform.position = Vector3.up * 900;
                profile.Add<QualityOverrideVolume>(true).isPSXQualityEnabled.value = true;
                var settings = profile.Add<CameraVolume>(true);
                settings.aspectMode.value = CameraVolume.CameraAspectMode.Native;
                // The split path also exercises colour-only targets. The overlay needs its own depth.
                settings.isDepthBufferEnabled.value = overlay;
                profile.Add<PS2OutputVolume>(true).isEnabled.value = filtered;
                profile.Add<FogVolume>(true).isEnabled.value = false;
                profile.Add<PSXBloomVolume>(true).isEnabled.value = false;
                if (destination != BlendMode.Zero)
                {
                    var history = profile.Add<AccumulationMotionBlurVolume>(true);
                    history.weight.value = .5f;
                    history.applyToUIOverlay.value = filtered; // Exercise both history paths.
                }
                foreach (int layer in new[] { 26, 27 })
                {
                    var obj = new GameObject("Test volume") { layer = layer };
                    obj.transform.SetParent(root.transform, false);
                    var volume = obj.AddComponent<Volume>();
                    volume.isGlobal = true;
                    volume.priority = 10000;
                    volume.sharedProfile = profile;
                }

                red.SetColor("_MainColor", Color.red);
                // Unrelated texture alpha must not punch holes in an opaque weapon.
                green.SetColor("_MainColor", new Color(0, 1, 0, destination == BlendMode.Zero ? 0 : .5f));
                if (destination != BlendMode.Zero)
                {
                    green.renderQueue = (int)RenderQueue.Transparent;
                    green.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    green.SetFloat("_DstBlend", (float)destination);
                    green.SetFloat("_ZWrite", 0);
                }
                var world = MakeCamera(26, red, 2, 0, 30);
                // The weapon panel lies behind the wall in world space. It needs fresh depth.
                var second = MakeCamera(27, green, 5, overlay ? 2 : 0, overlay ? 3 : 30);
                if (overlay)
                    second.clearFlags = CameraClearFlags.Depth;
                else
                {
                    world.rect = new Rect(0, 0, .5f, 1);
                    second.rect = new Rect(.5f, 0, .5f, 1);
                }
                // Disabled cameras release their histories between manual renders.
                if (destination != BlendMode.Zero) second.enabled = true;
                world.Render();
                second.Render();
                RenderTexture.active = target;
                frame.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                var left = frame.GetPixel(50, 120);
                var right = frame.GetPixel(240, 120);
                Assert.Greater(left.r - left.g, .3f, "World was overwritten");
                if (destination == BlendMode.Zero)
                    Assert.Greater(right.g - right.r, .3f, "Second view missing");
                else
                {
                    // Half-alpha green over red retains half the red. Additive retains all of it.
                    Assert.Greater(right.g, .15f, "Transparent weapon missing");
                    float retained = destination == BlendMode.One ? 1f : .5f;
                    Assert.AreEqual(retained, right.r / left.r, .1f, "Incorrect world coverage");

                    // Fade out the emitter. Covered glass should fade with history, but
                    // additive muzzle light must disappear on the first unlit frame.
                    green.SetColor("_MainColor", new Color(0, 1, 0, 0));
                    RenderTexture.active = previous;
                    world.Render();
                    second.Render();
                    RenderTexture.active = target;
                    frame.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    var trail = frame.GetPixel(240, 120);
                    if (destination == BlendMode.One)
                        Assert.AreEqual(left.g, trail.g, .03f, "Additive weapon flash lingered");
                    else
                        Assert.AreEqual(.5f, trail.g / right.g, .1f, "History applied coverage twice");
                    Assert.AreEqual((1f + retained) * .5f, trail.r / left.r, .1f, "History obscured the world");
                }
            }
            finally
            {
                RenderTexture.active = previous;
                ShaderUtil.allowAsyncCompilation = asyncCompilation;
                foreach (var obj in new Object[] { root, target, frame, red, green, profile })
                    Object.DestroyImmediate(obj);
            }
        }
    }
}
