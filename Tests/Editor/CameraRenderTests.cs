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
