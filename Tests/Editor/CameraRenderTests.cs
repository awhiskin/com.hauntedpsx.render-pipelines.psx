using HauntedPSX.RenderPipelines.PSX.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Tests
{
    public class CameraRenderTests
    {
        [Test]
        public void PlayerDefaultsRegisterEveryActivePipelineVolume()
        {
            // Editor discovery can mask an omitted type until the first standalone build.
            var defaults = PSXRenderPipeline.CreateVolumeDefaults();
            try
            {
                foreach (var type in TypeCache.GetTypesDerivedFrom<VolumeComponent>())
                {
                    if (type.Assembly != typeof(PSXRenderPipeline).Assembly || type.IsAbstract ||
                        type.IsDefined(typeof(System.ObsoleteAttribute), false)) continue;
                    Assert.IsTrue(defaults.Has(type), $"Player volume stack would omit {type.Name}");
                }
            }
            finally
            {
                foreach (var component in defaults.components) Object.DestroyImmediate(component);
                Object.DestroyImmediate(defaults);
            }
        }

        [Test]
        public void SplitViewsCoverOddSizedTextureWithoutOverlap()
        {
            var go = new GameObject("Shared output", typeof(Camera));
            var target = new RenderTexture(321, 181, 0);
            try
            {
                var camera = go.GetComponent<Camera>();
                camera.enabled = false;
                camera.targetTexture = target;
                camera.rect = new Rect(0, 0, .5f, 1);
                var left = PSXRenderPipeline.OutputViewport(camera);
                camera.rect = new Rect(.5f, 0, .5f, 1);
                var right = PSXRenderPipeline.OutputViewport(camera);
                Assert.AreEqual(0, left.xMin);
                Assert.AreEqual(right.xMin, left.xMax);
                Assert.AreEqual(target.width, right.xMax);
                Assert.LessOrEqual(Mathf.Abs(left.width - right.width), 1);
                Assert.AreEqual(target.height, right.height);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void OpaqueMsaaRespectsCameraOptInAndDepthOwnership()
        {
            var go = new GameObject("Water view", typeof(Camera));
            var camera = go.GetComponent<Camera>();
            var settings = ScriptableObject.CreateInstance<CameraVolume>();
            try
            {
                camera.enabled = false;
                camera.allowMSAA = true;
                camera.clearFlags = CameraClearFlags.Skybox;
                settings.isDepthBufferEnabled.value = true;
                settings.isClearDepthAfterBackgroundEnabled.value = true;
                Assert.IsFalse(PSXOpaqueMSAA.Requested(camera, settings));
                go.AddComponent<PSXOpaqueMSAA>();
                Assert.IsTrue(PSXOpaqueMSAA.Requested(camera, settings));
                camera.clearFlags = CameraClearFlags.Depth;
                Assert.IsFalse(PSXOpaqueMSAA.Requested(camera, settings), "Overlay owns a separate depth buffer");
                camera.clearFlags = CameraClearFlags.Skybox;
                settings.isClearDepthAfterBackgroundEnabled.value = false;
                Assert.IsFalse(PSXOpaqueMSAA.Requested(camera, settings), "Background depth must survive");
                settings.isClearDepthAfterBackgroundEnabled.value = true;
                settings.isDepthBufferEnabled.value = false;
                Assert.IsFalse(PSXOpaqueMSAA.Requested(camera, settings));
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void ChangingCompositionReseedsHistoryEvenWhenVolumeInstanceIsReused()
        {
            var go = new GameObject("History", typeof(Camera));
            var camera = new PSXCamera(go.GetComponent<Camera>());
            var volume = ScriptableObject.CreateInstance<AccumulationMotionBlurVolume>();
            try
            {
                volume.weight.value = .5f;
                volume.applyToUIOverlay.value = true;
                camera.ResolveAccumulation(volume, 64, 64);
                camera.UpdateEndFrame();
                camera.ResolveAccumulation(volume, 64, 64);
                Assert.Greater(camera.GetCameraAccumulationMotionBlurFrameCount(), 0);
                volume.applyToUIOverlay.value = false;
                camera.ResolveAccumulation(volume, 64, 64);
                Assert.Zero(camera.GetCameraAccumulationMotionBlurFrameCount(), "History still contains the HUD");

                camera.UpdateEndFrame();
                go.GetComponent<Camera>().clearFlags = CameraClearFlags.Depth;
                camera.ResolveAccumulation(volume, 64, 64);
                Assert.Zero(camera.GetCameraAccumulationMotionBlurFrameCount(), "Weapon layer retained the world sky");
            }
            finally
            {
                camera.Dispose();
                Object.DestroyImmediate(volume);
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SpotProjectionTracksPoseAndConeWithoutInheritingScale()
        {
            var go = new GameObject("Cookie projector");
            try
            {
                var spot = go.transform;
                spot.SetPositionAndRotation(new Vector3(3, -2, 7), Quaternion.Euler(20, 90, 35));
                spot.localScale = new Vector3(2, 3, 4);
                // A 90 degree cone has unit radius at unit depth. The right rim
                // must project to +1 at any depth, even with a scaled light.
                var projection = PSXRenderPipeline.WorldToSpot(spot, 90);
                var rim = projection.MultiplyPoint3x4(spot.position + 5 * (spot.forward + spot.right));
                Assert.That(rim.x / rim.z, Is.EqualTo(1f).Within(1e-5f));
                Assert.That(rim.y, Is.EqualTo(0f).Within(1e-5f));
                Assert.Less(projection.MultiplyPoint3x4(spot.position - spot.forward).z, 0);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void CookieMasksStayWithPackedLightsAcrossCamerasAndTextureUpdates()
        {
            if (!(GraphicsSettings.currentRenderPipeline is PSXRenderPipelineAsset) ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
                Assert.Ignore("Requires HPSXRP with GPU texture copies.");

            var root = new GameObject("Cookie test") { layer = 26 };
            var target = new RenderTexture(96, 96, 24);
            var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
            var mask = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
            var water = new Material(Shader.Find("HauntedPSX/Planar Water"));
            var cube = new Cubemap(1, TextureFormat.RGBA32, false);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var material = new Material(Shader.Find("PSX/PSXLit"));
            var previous = RenderTexture.active;
            bool asyncCompilation = UnityEditor.ShaderUtil.allowAsyncCompilation;

            Camera View(int layers)
            {
                var camera = new GameObject().AddComponent<Camera>();
                camera.transform.SetParent(root.transform, false);
                camera.enabled = false;
                camera.cullingMask = layers;
                camera.targetTexture = target;
                return camera;
            }

            Color Sample(Camera camera, int y = 48)
            {
                camera.Render();
                RenderTexture.active = target;
                pixel.ReadPixels(new Rect(48, y, 1, 1), 0, 0);
                RenderTexture.active = previous;
                return pixel.GetPixel(0, 0);
            }

            try
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = false;
                root.transform.position = Vector3.up * 900;
                var volume = root.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                volume.sharedProfile = profile;
                profile.Add<QualityOverrideVolume>(true).isPSXQualityEnabled.value = true;
                var lighting = profile.Add<LightingVolume>(true);
                lighting.lightingIsEnabled.value = true;
                lighting.dynamicLightsMaxPerObjectCount.value = 8;

                // All four vertices miss the cone. Only fragment evaluation can light the centre.
                var wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
                wall.layer = 26;
                wall.transform.SetParent(root.transform, false);
                wall.transform.localPosition = Vector3.forward * 3;
                wall.transform.localScale = Vector3.one * 12;
                material.shaderKeywords = new[] { "_LIGHTING_DYNAMIC_ON", "_BRDF_MODE_LAMBERT", "_SHADING_EVALUATION_MODE_PER_VERTEX" };
                wall.GetComponent<Renderer>().sharedMaterial = material;

                // Seven blocked green lights share a tile. The last projector has a mutable red beam.
                for (int i = 0; i < 8; ++i)
                {
                    var spot = new GameObject().AddComponent<Light>();
                    spot.transform.SetParent(root.transform, false);
                    spot.gameObject.layer = i == 7 ? 27 : 26;
                    spot.type = LightType.Spot;
                    spot.spotAngle = 90;
                    spot.intensity = 4;
                    spot.color = i == 7 ? Color.red : Color.green;
                    spot.cookie = i == 7 ? mask : Texture2D.blackTexture;
                }

                var all = View((1 << 26) | (1 << 27));
                var subset = View(1 << 26);
                mask.SetPixel(0, 0, Color.white);
                mask.Apply();
                var lit = Sample(all);
                Assert.Greater(lit.r, .2f);
                Assert.Less(lit.g, .1f);
                Assert.Less(Sample(subset).maxColorComponent, .1f);
                Assert.AreEqual(lit.r, Sample(all).r, .05f);
                mask.SetPixel(0, 0, Color.black);
                mask.Apply();
                Assert.Less(Sample(all).maxColorComponent, .1f);

                // The lower quarter sees the same wall through a flat, fully reflective pool.
                // Check the first draw after each change, before atlas or global state can catch up.
                profile.Add<CameraVolume>(true).aspectMode.value = CameraVolume.CameraAspectMode.Native;
                profile.Add<FogVolume>(true).isEnabled.value = false;
                var pool = GameObject.CreatePrimitive(PrimitiveType.Plane);
                pool.layer = 26;
                pool.transform.SetParent(root.transform, false);
                pool.transform.localPosition = new Vector3(0, -.5f, 3);
                water.SetFloat("_Reflectance", 1);
                water.SetFloat("_Waves", 0);
                pool.GetComponent<Renderer>().sharedMaterial = water;
                var surface = pool.AddComponent<PSXWater>();
                mask.SetPixel(0, 0, Color.white);
                mask.Apply();
                Assert.Greater(Sample(all, 24).r, .2f, "Cookie upload lost the mirror target");
                mask.SetPixel(0, 0, Color.black);
                mask.Apply();
                Assert.Less(Sample(all, 24).maxColorComponent, .1f, "Stale cookie in mirror");

                for (int face = 0; face < 6; face++) cube.SetPixel((CubemapFace)face, 0, 0, Color.green);
                cube.Apply();
                var environment = profile.Add<EnvironmentVolume>(true);
                environment.cubemap.value = cube;
                material.EnableKeyword("_REFLECTION_ON");
                material.SetFloat("_ReflectionBlendMode", 3);
                material.SetFloat("_UseSceneEnvironment", 1);
                Assert.Greater(Sample(all, 24).g, .5f, "Mirror missed the current environment");
                environment.strength.value = 0;
                Assert.Less(Sample(all, 24).g, .1f, "Mirror retained a disabled environment");

                // At 60 degrees the wall meets the pool at row 33.86 of 96.
                // Row 33 is water, but its quarter-resolution filter reaches sky at 34.
                all.fieldOfView = 60;
                pool.transform.localPosition = new Vector3(0, -.51f, 3);
                all.backgroundColor = Color.white;
                profile.Add<SkyVolume>(true).skyMode.value = SkyVolume.SkyMode.BackgroundColor;
                water.SetFloat("_Shore", .001f);
                surface.reflection = PSXWater.Resolution.Quarter;
                Assert.Less(Sample(all, 33).maxColorComponent, .1f, "Clipped sky leaked into the reflected wall");

                // Alternating reflection resolutions used to allocate on every switch.
                var pipeline = (PSXRenderPipeline)RenderPipelineManager.currentPipeline;
                var initial = pipeline.WaterMirrorTexture;
                var resolution = surface.reflection;
                surface.reflection = resolution == PSXWater.Resolution.Full
                    ? PSXWater.Resolution.Half : PSXWater.Resolution.Full;
                all.Render();
                Assert.AreNotSame(initial, pipeline.WaterMirrorTexture);
                surface.reflection = resolution;
                all.Render();
                Assert.AreSame(initial, pipeline.WaterMirrorTexture, "Mirror texture was reallocated");
                // An active sky-only surface must not keep another pool's mirror alive.
                var skyPool = new GameObject("Sky-only water");
                skyPool.transform.SetParent(root.transform, false);
                skyPool.AddComponent<PSXWater>().reflection = PSXWater.Resolution.Environment;
                surface.enabled = false;
                all.Render();
                Assert.IsFalse(initial && initial.IsCreated(), "Disabled water retained its mirror allocation");
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEditor.ShaderUtil.allowAsyncCompilation = asyncCompilation;
                foreach (var obj in new Object[] { root, target, pixel, mask, material, profile, water, cube })
                    Object.DestroyImmediate(obj);
            }
        }

        [Test]
        public void AlternatingCamerasReuseCookieTilesUntilSamplingChanges()
        {
            if ((SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
                Assert.Ignore("Requires GPU texture copies.");

            var first = new Texture2D(2, 2) { filterMode = FilterMode.Point };
            var second = new Texture2D(2, 2);
            using var atlas = new SpotCookieAtlas();
            using var cmd = new CommandBuffer();
            try
            {
                // Add records GPU work only when a tile needs resampling. Camera
                // bindings are recorded separately, so no byte count is assumed.
                bool RecordsUpload(Texture source)
                {
                    cmd.Clear();
                    atlas.BeginCamera();
                    int before = cmd.sizeInBytes;
                    Assert.IsTrue(atlas.Add(cmd, 0, source, Matrix4x4.identity));
                    return cmd.sizeInBytes > before;
                }

                Assert.IsTrue(RecordsUpload(first));
                Assert.IsTrue(RecordsUpload(second));
                Assert.IsFalse(RecordsUpload(first), "A different view evicted a resident mask despite spare tiles");
                first.filterMode = FilterMode.Bilinear;
                Assert.IsTrue(RecordsUpload(first), "Cached point sampling survived a filter change");
                Assert.IsFalse(RecordsUpload(second));
            }
            finally
            {
                Object.DestroyImmediate(first);
                Object.DestroyImmediate(second);
            }
        }

        // ShaderVariables.hlsl declares shorter uniform arrays on GL and mobile backends.
        [TestCase(GraphicsDeviceType.OpenGLCore, false, 32)]
        [TestCase(GraphicsDeviceType.OpenGLES3, false, 32)]
        [TestCase(GraphicsDeviceType.Metal, true, 32)]
        [TestCase(GraphicsDeviceType.Vulkan, true, 32)]
        [TestCase(GraphicsDeviceType.Metal, false, 256)]
        public void LightIndicesFitShaderArrays(GraphicsDeviceType api, bool mobile, int capacity)
        {
            Assert.AreEqual(capacity, PSXRenderPipeline.VisibleLightCapacity(api, mobile));
        }
    }
}
