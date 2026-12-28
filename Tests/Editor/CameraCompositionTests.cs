using HauntedPSX.RenderPipelines.PSX.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Tests
{
    public class CameraCompositionTests
    {
        [Test]
        public void SceneReflectionIsOptInAndClearsBetweenCameras()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null ||
                !(GraphicsSettings.currentRenderPipeline is PSXRenderPipelineAsset))
                Assert.Ignore("Requires a graphics device and an active HPSXRP asset.");

            var panel = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var target = new RenderTexture(128, 128, 24);
            var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var common = ScriptableObject.CreateInstance<VolumeProfile>();
            var material = new Material(Shader.Find("PSX/PSXLit"));
            var assigned = new Cubemap(1, TextureFormat.RGBA32, false);
            var mask = new Texture2D(1, 1, TextureFormat.RGB24, false, true);
            var scene = new Cubemap(1, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            bool asyncCompilation = ShaderUtil.allowAsyncCompilation;

            Camera MakeCamera(int mask)
            {
                var camera = new GameObject("Reflection view").AddComponent<Camera>();
                camera.transform.SetParent(panel.transform, false);
                camera.transform.localPosition = Vector3.back * .5f;
                camera.enabled = false;
                camera.cullingMask = mask;
                camera.targetTexture = target;
                return camera;
            }

            Color Sample(Camera camera)
            {
                camera.Render();
                RenderTexture.active = target;
                pixel.ReadPixels(new Rect(64, 64, 1, 1), 0, 0);
                RenderTexture.active = previous;
                return pixel.GetPixel(0, 0);
            }

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                panel.layer = 26;
                panel.transform.position = Vector3.up * 900;
                panel.GetComponent<Renderer>().sharedMaterial = material;
                var quality = panel.AddComponent<Volume>();
                quality.isGlobal = true;
                quality.priority = 10000;
                common.Add<QualityOverrideVolume>(true).isPSXQualityEnabled.value = true;
                common.Add<CameraVolume>(true).aspectMode.value = CameraVolume.CameraAspectMode.Native;
                common.Add<FogVolume>(true).isEnabled.value = false;
                quality.sharedProfile = common;
                var obj = new GameObject("Scene environment") { layer = 27 };
                obj.transform.SetParent(panel.transform, false);
                var volume = obj.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                volume.sharedProfile = profile;
                var environment = profile.Add<EnvironmentVolume>(true);
                for (int face = 0; face < 6; ++face)
                {
                    assigned.SetPixel((CubemapFace)face, 0, 0, Color.red);
                    // Scene RGB is independent of alpha.
                    scene.SetPixel((CubemapFace)face, 0, 0, new Color(0, 1, 0, 0));
                }
                assigned.Apply();
                scene.Apply();
                environment.cubemap.value = scene;
                environment.strength.value = .5f;
                var first = MakeCamera((1 << 26) | (1 << 27));
                var second = MakeCamera(1 << 26);
                material.SetFloat("_Reflection", 1);
                material.EnableKeyword("_REFLECTION_ON");
                material.SetColor("_MainColor", Color.black);
                material.SetTexture("_ReflectionCubemap", assigned);
                var local = Sample(first);
                Assert.Greater(local.r - local.g, .3f);
                material.SetFloat("_UseSceneEnvironment", 1);
                var shared = Sample(first);
                Assert.Greater(shared.g - shared.r, .3f);
                Assert.AreEqual(new Vector4(1, .5f, 0, 0), Shader.GetGlobalVector("_PSXEnvironmentParams"));
                Assert.AreSame(scene, Shader.GetGlobalTexture("_PSXEnvironmentCube"));

                // A midtone catches darkening from Multiply and Subtractive as well as brightening.
                material.SetColor("_MainColor", Color.gray);
                material.DisableKeyword("_REFLECTION_ON");
                var original = Sample(first);
                material.EnableKeyword("_REFLECTION_ON");
                foreach (bool blackMask in new[] { true, false })
                {
                    material.SetTexture("_GlossMask", blackMask ? Texture2D.blackTexture : Texture2D.whiteTexture);
                    material.SetFloat("_ReflectionStrength", blackMask ? 1 : 0);
                    for (int mode = 0; mode <= 3; ++mode)
                    {
                        material.SetFloat("_ReflectionBlendMode", mode);
                        Assert.AreEqual(original, Sample(first), $"Mode {mode} changed base, black mask = {blackMask}");
                    }
                }

                // Serialized mode 3 must replace blue at full weight and ignore the red channel.
                material.SetColor("_MainColor", Color.blue);
                material.SetFloat("_ReflectionStrength", 1);
                material.SetFloat("_ReflectionBlendMode", 3);
                mask.SetPixel(0, 0, Color.red);
                mask.Apply();
                material.SetTexture("_GlossMask", mask);
                var matte = Sample(first);
                Assert.Greater(matte.b - matte.g, .3f);
                mask.SetPixel(0, 0, Color.green);
                mask.Apply();
                var mirror = Sample(first);
                Assert.Greater(mirror.g - mirror.b, .3f);
                material.SetFloat("_ReflectionStrength", .5f);
                var mixed = Sample(first);
                Assert.Greater(mixed.b, mirror.b);
                Assert.Greater(mixed.g, matte.g);
                material.SetFloat("_ReflectionStrength", 1);
                material.SetFloat("_ReflectionBlendMode", 2); // A black sample would erase the base.
                Assert.AreEqual(matte, Sample(second));
                Assert.AreEqual(Vector4.zero, Shader.GetGlobalVector("_PSXEnvironmentParams"));
                Assert.AreNotSame(scene, Shader.GetGlobalTexture("_PSXEnvironmentCube"));
                // The same camera must also pick up runtime changes, including a null override.
                material.SetFloat("_ReflectionBlendMode", 3);
                Assert.AreEqual(mirror, Sample(first));
                // Full shade changes nothing until the material asks for it.
                material.SetVector("_VertexProbeParams", new Vector4(1, 0, 0, 1));
                Assert.AreEqual(mirror, Sample(first));
                material.SetFloat("_ReflectionShade", 1);
                Assert.Less(Sample(first).g, .05f);
                material.SetVector("_VertexProbeParams", Vector4.zero);
                Assert.AreEqual(mirror, Sample(first));
                material.SetFloat("_ReflectionShade", 0);
                environment.strength.value = 0;
                Assert.AreEqual(matte, Sample(first));
                Assert.AreEqual(Vector4.zero, Shader.GetGlobalVector("_PSXEnvironmentParams"));
                environment.strength.value = 1;
                environment.cubemap.value = assigned;
                Assert.AreEqual(local, Sample(first));
                environment.cubemap.value = null;
                Assert.AreEqual(matte, Sample(first));
                Assert.AreEqual(Vector4.zero, Shader.GetGlobalVector("_PSXEnvironmentParams"));
                material.SetFloat("_UseSceneEnvironment", 0);
                Assert.AreEqual(local, Sample(first));
                Assert.AreSame(assigned, material.GetTexture("_ReflectionCubemap"));
            }
            finally
            {
                RenderTexture.active = previous;
                ShaderUtil.allowAsyncCompilation = asyncCompilation;
                foreach (var obj in new Object[] { panel, target, pixel, material, profile, common, assigned, scene, mask })
                    Object.DestroyImmediate(obj);
            }
        }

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
