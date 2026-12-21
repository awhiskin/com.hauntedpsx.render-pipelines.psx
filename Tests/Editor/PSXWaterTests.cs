using HauntedPSX.RenderPipelines.PSX.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Tests
{
    public class PSXWaterTests
    {
        [Test]
        public void FlightSegmentsAndBlastsRespectTheWaterFootprintAndCover()
        {
            var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            var cover = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var origin = new Vector3(0, 500, 0);
                plane.transform.position = origin;
                Object.DestroyImmediate(plane.GetComponent<Collider>());
                var pool = plane.AddComponent<PSXWater>();
                var start = origin + new Vector3(-12, 2, 0);
                var end = origin + new Vector3(12, -2, 0);
                Assert.IsTrue(PSXWater.TryFindEntry(start, end, out var entry));
                Assert.AreEqual(origin, entry);
                Assert.IsFalse(PSXWater.TryFindEntry(end, start, out _), "Exiting water is not an entry");
                Assert.IsFalse(PSXWater.TryFindEntry(start, start + Vector3.down * 4, out _), "Outside the pool");
                PSXWater.TraceSplash(start, end, .2f);
                Assert.Greater(pool.TrailCount, 0, "Both endpoints can be outside the water");
                Assert.AreEqual(0, pool.trails[0].x, .001f);
                int count = pool.TrailCount;
                PSXWater.TraceSplash(start, origin, .2f);
                PSXWater.TraceSplash(origin, end, .2f);
                PSXWater.TraceSplash(start, start + Vector3.forward, .2f);
                PSXWater.TraceSplash(start + Vector3.forward * 8, end + Vector3.forward * 8, .2f);
                Assert.AreEqual(count * 2, pool.TrailCount, "Do not double-count a shared endpoint");
                PSXWater.TraceSplash(end, start, .2f);
                Assert.AreEqual(count * 3, pool.TrailCount);

                cover.layer = 28;
                cover.transform.position = origin + Vector3.up;
                Physics.SyncTransforms();
                Assert.Zero(PSXWater.BlastSplash(origin + Vector3.up * 2, 3, 1 << cover.layer));
                PSXWater.BlastSplash(origin + Vector3.up * 4, 3);
                PSXWater.BlastSplash(origin + Vector3.right * 9, 3);
                Assert.Zero(pool.ImpactCount, "Covered and distant blasts must not splash");
                Assert.AreEqual(2f / 3f, PSXWater.BlastSplash(origin + Vector3.down, 3, 1 << cover.layer), .001f);
                PSXWater.BlastSplash(origin + Vector3.right * 6, 3);
                Assert.AreEqual(2, pool.ImpactCount);
                Assert.AreEqual(5, pool.impacts[1].x, .001f, "Blast reaches the pool edge");
            }
            finally
            {
                Object.DestroyImmediate(plane);
                Object.DestroyImmediate(cover);
            }
        }

        [Test]
        public void BlastCrestInterceptsALevelTraceThenSettles()
        {
            var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            var material = new Material(Shader.Find("HauntedPSX/Classic Water"));
            try
            {
                plane.GetComponent<Renderer>().sharedMaterial = material;
                var pool = plane.AddComponent<PSXWater>();
                var origin = plane.transform.position = Vector3.up * 500;
                // Keep the background swell below the trace for every phase.
                pool.swellHeight = .001f;
                pool.impactHeight = .18f;
                var start = origin + Vector3.up * .04f;
                var end = start + Vector3.right * 4;
                Assert.IsFalse(PSXWater.TryFindEntry(start, end, out _));
                Assert.Greater(PSXWater.BlastSplash(origin, 3), 0);
                pool.AdvanceSplashes(.25f);
                Assert.IsFalse(PSXWater.IsSubmerged(start));
                Assert.IsFalse(PSXWater.IsSubmerged(end));
                Assert.IsTrue(PSXWater.TryFindEntry(start, end, out var entry),
                    "A rising crest between dry endpoints must intercept a level shot");
                Assert.That(entry.y, Is.EqualTo(start.y).Within(.002f));
                Assert.IsTrue(PSXWater.IsSubmerged(entry - Vector3.up * .01f));
                int trails = pool.TrailCount;
                PSXWater.TraceSplash(start, end, .1f);
                Assert.Greater(pool.TrailCount, trails);
                pool.AdvanceSplashes(10);
                Assert.IsFalse(PSXWater.TryFindEntry(start, end, out _));
            }
            finally
            {
                Object.DestroyImmediate(plane);
                Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void EntryUsesSweptContactAndRearmsOnlyAfterLeavingWater()
        {
            var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            var prop = new GameObject();
            try
            {
                var pool = plane.AddComponent<PSXWater>();
                var probe = prop.AddComponent<PSXWaterInteractor>();
                probe.surface = pool;
                probe.minimumSpeed = 1;
                probe.rearmHeight = 0.2f;
                bool Move(float x, float y, float dt = 0.1f)
                {
                    prop.transform.position = plane.transform.position + new Vector3(x, y, 0);
                    return probe.Sample(dt);
                }

                Assert.IsFalse(Move(0, -1), "Spawning submerged is silent");
                Assert.IsFalse(Move(-8, 1));
                Assert.IsTrue(Move(10, -1), "Both endpoints are outside the pool");
                Assert.AreEqual(1, pool.impacts[0].x, 0.001f);
                Assert.IsFalse(Move(0, 0.1f));
                Assert.IsFalse(Move(0, -0.1f), "Contact jitter");
                Assert.IsFalse(Move(0, 1));
                Assert.IsFalse(Move(0, -1, 3), "Slow immersion");
                Assert.IsFalse(Move(9, 1));
                Assert.IsFalse(Move(9, -1), "Missed the finite surface");
                Assert.AreEqual(1, pool.ImpactCount);
                Assert.IsFalse(Move(0, 1));
                Assert.IsTrue(Move(0, -1));
                Assert.AreEqual(2, pool.ImpactCount);
                pool.AdvanceSplashes(10);
                Assert.AreEqual(0, pool.ImpactCount);

                // Horizontal movement must have its own budget and preserve the path after a turn.
                probe.interactionDepth = 2;
                Assert.IsFalse(Move(1, -1));
                int beforeTurn = pool.TrailCount;
                Assert.Greater(beforeTurn, 0);
                prop.transform.position = new Vector3(1, -1, 1);
                probe.Sample(0.1f);
                Assert.Greater(pool.TrailCount, beforeTurn);
                Assert.AreEqual(new Vector4(0, 0, 1, 0), pool.trails[0]);
                Assert.AreEqual(new Vector4(1, 0, 1, 1), pool.trails[2 * beforeTurn]);
                Assert.AreEqual(0, pool.ImpactCount);
                pool.AdvanceSplashes(10);
                probe.Sample(0.1f);
                Assert.AreEqual(0, pool.TrailCount, "Stationary props should settle");
                Move(1, -3);
                Move(2, -3);
                Assert.AreEqual(0, pool.TrailCount, "Deep movement should leave no surface wake");
                Move(2, -1);
                Move(2, 1);
                Assert.AreEqual(1, pool.ImpactCount, "A clean exit sheds spray");

                // A walker can cross dry ground, respawn or lose its pool between steps.
                // Keep the automatic lookup outside any water in the open editor scene.
                float origin = 0;
                foreach (var other in PSXWater.Active)
                    if (other != pool) origin = Mathf.Max(origin, other.Target.bounds.max.x + 10);
                plane.transform.position = Vector3.right * origin;
                probe.findSurface = true;
                pool.AdvanceSplashes(10);
                Move(12, 1);
                Assert.IsNull(probe.surface);
                Assert.IsFalse(Move(0, -1), "Entering the footprint underwater starts a new contact");
                Assert.AreSame(pool, probe.surface);
                Move(1, -1);
                Assert.Greater(pool.TrailCount, 0);
                Move(1, 1);
                probe.ResetContact();
                Assert.IsFalse(Move(2, -1), "Teleport must not splash");
                Move(2, 1);
                Assert.IsTrue(Move(2, -1));
                pool.enabled = false;
                Move(2, 1);
                Assert.IsNull(probe.surface);
            }
            finally
            {
                Object.DestroyImmediate(prop);
                Object.DestroyImmediate(plane);
            }
        }

        // A missing importer or changed subasset ID silently switches water to procedural ripples.
        [TestCase("Calm")]
        [TestCase("Flowing")]
        [TestCase("Coastal")]
        [TestCase("Stagnant")]
        public void PresetResolvesRepeatableNormalSequence(string preset)
        {
            const string folder = "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/Water/";
            var material = AssetDatabase.LoadAssetAtPath<Material>(folder + preset + ".mat");
            Assert.IsNotNull(material);
            Assert.That(material.FindPass("PSXWater"), Is.GreaterThanOrEqualTo(0));
            Assert.IsNotNull(material.GetTexture("_ContactMasks"));
            Assert.That(material.FindPass("PSXWaterTrail"), Is.GreaterThanOrEqualTo(0));
            var sequence = material.GetTexture("_Sequence") as Texture2DArray;
            Assert.IsNotNull(sequence);
            Assert.That(sequence.depth, Is.GreaterThan(1));
            Assert.IsFalse(sequence.isDataSRGB);
            Assert.AreEqual(TextureWrapMode.Repeat, sequence.wrapMode);
            Assert.That(sequence.mipmapCount, Is.GreaterThan(1));
        }

        [Test]
        public void WaterRequiresBasicCopiesAndSingleSampleDepth()
        {
            var depth = new RenderTexture(16, 16, 24, RenderTextureFormat.Depth);
            try
            {
                Assert.IsTrue(PSXRenderPipeline.SupportsWaterCopies(CopyTextureSupport.Basic, depth));
                Assert.IsFalse(PSXRenderPipeline.SupportsWaterCopies(CopyTextureSupport.None, depth));
                Assert.IsFalse(PSXRenderPipeline.SupportsWaterCopies(CopyTextureSupport.RTToTexture, depth));
                Assert.IsFalse(PSXRenderPipeline.SupportsWaterCopies(CopyTextureSupport.Basic, null));
                depth.antiAliasing = 4;
                Assert.IsFalse(PSXRenderPipeline.SupportsWaterCopies(CopyTextureSupport.Basic, depth));
            }
            finally { Object.DestroyImmediate(depth); }
        }

        [Test]
        public void OrthographicWaterAbsorbsWithDepthAndKeepsParallelViewRays()
        {
            if (!(GraphicsSettings.currentRenderPipeline is PSXRenderPipelineAsset) ||
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Requires HPSXRP and a graphics device.");

            var root = new GameObject("Top-down water") { layer = 26 };
            var target = new RenderTexture(96, 96, 24);
            var pixels = new Texture2D(96, 96, TextureFormat.RGB24, false);
            var water = new Material(Shader.Find("HauntedPSX/Planar Water"));
            var floor = new Material(Shader.Find("PSX/PSXLit"));
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var previous = RenderTexture.active;
            bool asyncCompilation = ShaderUtil.allowAsyncCompilation;
            GameObject Plane(Material material)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Plane);
                go.layer = root.layer;
                go.transform.SetParent(root.transform, false);
                go.GetComponent<Renderer>().sharedMaterial = material;
                return go;
            }

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                root.transform.position = Vector3.up * 900;
                var volume = root.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                volume.sharedProfile = profile;
                profile.Add<QualityOverrideVolume>(true).isPSXQualityEnabled.value = true;
                profile.Add<CameraVolume>(true).aspectMode.value = CameraVolume.CameraAspectMode.Native;
                profile.Add<FogVolume>(true).isEnabled.value = false;
                profile.Add<EnvironmentVolume>(true).strength.value = 0;
                var camera = new GameObject().AddComponent<Camera>();
                camera.enabled = false;
                camera.transform.SetParent(root.transform, false);
                camera.transform.localPosition = Vector3.up;
                camera.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                camera.orthographic = true;
                camera.orthographicSize = 5;
                camera.farClipPlane = 100;
                camera.cullingMask = 1 << root.layer;
                camera.targetTexture = target;

                floor.SetColor("_MainColor", Color.blue);
                var bottom = Plane(floor);
                bottom.transform.localPosition = Vector3.down * 4;
                water.SetFloat("_Depth", .5f);
                water.SetFloat("_Waves", 0);
                water.SetFloat("_Reflectance", 0);
                water.SetColor("_Tint", Color.green);
                water.SetColor("_Fallback", Color.red);
                Plane(water).AddComponent<PSXWater>().reflection = PSXWater.Resolution.Environment;
                Color Sample()
                {
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 96, 96), 0, 0);
                    RenderTexture.active = previous;
                    return pixels.GetPixel(48, 48);
                }

                var center = Sample();
                var edge = pixels.GetPixel(4, 4);
                Assert.Greater(center.g - center.b, .5f, "Submerged floor should be obscured by deep water");
                Assert.AreEqual(center.r, edge.r, .05f, "Parallel rays should not pick up grazing reflection");

                bottom.transform.localPosition = Vector3.down * .05f;
                var shallow = Sample();
                if ((SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
                    Assert.Greater(shallow.g - shallow.b, .5f, "No-copy fallback must retain the deep tint");
                else
                    Assert.Greater(shallow.b - shallow.g, .5f, "The shallow floor should show through");
            }
            finally
            {
                RenderTexture.active = previous;
                ShaderUtil.allowAsyncCompilation = asyncCompilation;
                foreach (var obj in new Object[] { root, target, pixels, water, floor, profile })
                    Object.DestroyImmediate(obj);
            }
        }

        [Test]
        public void MirrorKeepsOffCentreWaterlineAndRejectsSubmergedGeometry()
        {
            var source = new GameObject().AddComponent<Camera>();
            var mirror = new GameObject().AddComponent<Camera>();
            try
            {
                source.transform.position = new Vector3(0, 6, -10);
                source.transform.LookAt(Vector3.up * 2);
                source.rect = new Rect(0.5f, 0, 0.5f, 1);
                source.projectionMatrix = Matrix4x4.Frustum(-0.1f, 0.2f, -0.1f, 0.1f, 0.2f, 100);
                PSXRenderPipeline.ConfigureMirror(source, mirror, 2);

                var planes = GeometryUtility.CalculateFrustumPlanes(mirror);
                Assert.IsTrue(GeometryUtility.TestPlanesAABB(planes, new Bounds(Vector3.up * 3, Vector3.one)));
                Assert.IsFalse(GeometryUtility.TestPlanesAABB(planes, new Bounds(Vector3.up, Vector3.one)));
                var point = new Vector3(1, 2, 3);
                Assert.That(Vector2.Distance(source.WorldToViewportPoint(point), mirror.WorldToViewportPoint(point)),
                    Is.LessThan(0.0001f));
                Assert.AreEqual(6, source.transform.position.y);
            }
            finally
            {
                Object.DestroyImmediate(source.gameObject);
                Object.DestroyImmediate(mirror.gameObject);
            }
        }
    }
}
