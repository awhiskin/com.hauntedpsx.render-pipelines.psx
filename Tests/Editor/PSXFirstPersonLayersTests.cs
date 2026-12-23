using HauntedPSX.RenderPipelines.PSX.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Tests
{
    public class PSXFirstPersonLayersTests
    {
        [Test]
        public void HeldObjectsDrawOverNearerWallsButKeepTheirOwnDepthOrder([Values] bool msaa)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null ||
                !(GraphicsSettings.currentRenderPipeline is PSXRenderPipelineAsset))
                Assert.Ignore("Requires a graphics device and an active HPSXRP asset.");

            const int world = 26, held = 27;
            var root = new GameObject("First person test") { layer = world };
            root.transform.position = Vector3.up * 900;
            var target = new RenderTexture(64, 64, 24);
            var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var materials = new System.Collections.Generic.List<Material>();
            var previous = RenderTexture.active;
            bool asyncCompilation = ShaderUtil.allowAsyncCompilation;

            void Quad(int layer, float distance, Color colour)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.layer = layer;
                quad.transform.SetParent(root.transform, false);
                quad.transform.localPosition = Vector3.forward * distance;
                quad.transform.localScale = Vector3.one * 10;
                var material = new Material(Shader.Find("PSX/PSXLit"));
                material.SetColor("_MainColor", colour);
                materials.Add(material);
                quad.GetComponent<Renderer>().sharedMaterial = material;
            }

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                var volume = root.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                volume.sharedProfile = profile;
                profile.Add<QualityOverrideVolume>(true).isPSXQualityEnabled.value = true;
                profile.Add<CameraVolume>(true).aspectMode.value = CameraVolume.CameraAspectMode.Native;
                profile.Add<FogVolume>(true).isEnabled.value = false;
                profile.Add<LightingVolume>(true).lightingIsEnabled.value = false;
                profile.Add<PSXDepthOfFieldVolume>(true);
                Quad(world, .5f, Color.red);
                Quad(held, .8f, Color.green);
                Quad(held, 1.2f, Color.blue);

                var camera = new GameObject("View").AddComponent<Camera>();
                camera.transform.SetParent(root.transform, false);
                camera.enabled = false;
                camera.nearClipPlane = .1f;
                camera.cullingMask = 1 << world | 1 << held;
                camera.targetTexture = target;
                camera.allowMSAA = msaa;
                if (msaa) camera.gameObject.AddComponent<PSXOpaqueMSAA>();
                var option = camera.gameObject.AddComponent<PSXFirstPersonLayers>();

                Color Sample()
                {
                    camera.Render();
                    RenderTexture.active = target;
                    pixel.ReadPixels(new Rect(32, 32, 1, 1), 0, 0);
                    RenderTexture.active = previous;
                    return pixel.GetPixel(0, 0);
                }

                var wall = Sample();
                Assert.Greater(wall.r, wall.g + .3f, "Without the option the wall is in front");
                option.layers = 1 << held;
                var gun = Sample();
                Assert.Greater(gun.g, gun.r + .3f, "The held object should cover the wall");
                Assert.Greater(gun.g, gun.b + .3f, "The nearer held object should cover the further one");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asyncCompilation;
                RenderTexture.active = previous;
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pixel);
                foreach (var component in profile.components) Object.DestroyImmediate(component);
                Object.DestroyImmediate(profile);
                foreach (var material in materials) Object.DestroyImmediate(material);
            }
        }
    }
}
