using UnityEditor;
using UnityEditor.SceneManagement;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using HauntedPSX.RenderPipelines.PSX.Lighting.Editor;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Tests
{
    public class VertexLightingMathTests
    {
        [Test]
        public void PointAttenuationIsInverseSquareNearTheLightAndZeroAtItsRange()
        {
            Assert.AreEqual(1f / 4f, VertexLightingMath.PointAttenuation(4f, 1000f), 1e-4f);
            Assert.AreEqual(0f, VertexLightingMath.PointAttenuation(100f, 10f), 1e-6f);
            Assert.Less(VertexLightingMath.PointAttenuation(81f, 10f), 1f / 81f);
        }

        [Test]
        public void SpotAttenuationIsFullInsideTheInnerAngleAndZeroOutsideTheOuter()
        {
            var fwd = Vector3.forward;
            Assert.AreEqual(1f, VertexLightingMath.SpotAttenuation(fwd, fwd, 60f, 30f), 1e-4f);
            var outside = Quaternion.Euler(0f, 40f, 0f) * fwd;
            Assert.AreEqual(0f, VertexLightingMath.SpotAttenuation(fwd, outside, 60f, 30f), 1e-4f);
            var between = Quaternion.Euler(0f, 22f, 0f) * fwd;
            float a = VertexLightingMath.SpotAttenuation(fwd, between, 60f, 30f);
            Assert.Greater(a, 0f);
            Assert.Less(a, 1f);
        }

        [Test]
        public void EncodeStoresLightingOverOverbrightInSrgb()
        {
            Assert.AreEqual(1f, VertexLightingMath.Encode(new Color(2f, 2f, 2f), 2f).r, 1e-4f);
            Assert.AreEqual(0f, VertexLightingMath.Encode(Color.black, 2f).g, 1e-6f);
            Assert.AreEqual(1f, VertexLightingMath.Encode(new Color(9f, 0f, 0f), 2f).r, 1e-6f, "clamped");
            var half = VertexLightingMath.Encode(new Color(1f, 1f, 1f), 2f).b;
            Assert.AreEqual(Mathf.LinearToGammaSpace(0.5f), half, 1e-4f);
            // HPSXRP reads it back as SRGBToLinear(c) * multiplier.
            Assert.AreEqual(1f, Mathf.GammaToLinearSpace(half) * 2f, 1e-3f);
        }

        [Test]
        public void LightColourScalesLinearColourByIntensityWithLinearIntensity()
        {
            var white = VertexLightingMath.LightColour(Color.white, 2f, linearIntensity: true);
            Assert.AreEqual(2f, white.r, 1e-4f, "not 2^2.2");
            var grey = VertexLightingMath.LightColour(new Color(0.5f, 0.5f, 0.5f), 2f, linearIntensity: true);
            Assert.AreEqual(Mathf.GammaToLinearSpace(0.5f) * 2f, grey.g, 1e-4f);
            var gamma = VertexLightingMath.LightColour(Color.white, 2f, linearIntensity: false);
            Assert.AreEqual(Mathf.GammaToLinearSpace(2f), gamma.b, 1e-3f);
        }
    }

    public class VertexLightingSkyTests
    {
        /// <summary>A strip of six 8x8 faces, white on <paramref name="lit"/> and black elsewhere.</summary>
        static Color[] Strip(int lit, bool across)
        {
            const int n = 8;
            int w = across ? n * 6 : n, h = across ? n : n * 6;
            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int face = across ? x / n : 5 - y / n; // stacked faces run top to bottom; rows count from the bottom
                pixels[y * w + x] = face == lit ? Color.white : Color.black;
            }
            return pixels;
        }

        [Test]
        public void ReadsAHorizontalStrip()
        {
            var table = VertexLightingSky.FromCubeStrip(Strip(2, true), 48, 8, Quaternion.identity);
            Assert.AreEqual(1f, VertexLightingSky.Lookup(table, Vector3.up).r, 1e-4f);
            Assert.AreEqual(0f, VertexLightingSky.Lookup(table, Vector3.down).r, 1e-4f);
            Assert.AreEqual(0f, VertexLightingSky.Lookup(table, Vector3.right).r, 1e-4f);
        }

        [Test]
        public void ReadsAVerticalStrip()
        {
            var table = VertexLightingSky.FromCubeStrip(Strip(4, false), 8, 48, Quaternion.identity);
            Assert.AreEqual(1f, VertexLightingSky.Lookup(table, Vector3.forward).r, 1e-4f);
            Assert.AreEqual(0f, VertexLightingSky.Lookup(table, Vector3.back).r, 1e-4f);
            Assert.AreEqual(0f, VertexLightingSky.Lookup(table, Vector3.up).r, 1e-4f);
        }

        [Test]
        public void RotationTurnsTheSky()
        {
            var table = VertexLightingSky.FromCubeStrip(Strip(2, true), 48, 8, Quaternion.Euler(180f, 0f, 0f));
            Assert.AreEqual(1f, VertexLightingSky.Lookup(table, Vector3.down).r, 1e-4f);
            Assert.AreEqual(0f, VertexLightingSky.Lookup(table, Vector3.up).r, 1e-4f);
        }

        [Test]
        public void RejectsImagesThatAreNotStrips()
        {
            Assert.IsNull(VertexLightingSky.FromCubeStrip(new Color[64 * 48], 64, 48, Quaternion.identity));
        }
    }

    /// <summary>A box over a ground plane, lit straight from above with flat grey ambient.</summary>
    public class VertexLightBakeTests
    {
        GameObject _root, _light;
        AmbientMode _ambientMode;
        Color _ambient;
        VertexLightBaker _baker;
        MeshRenderer _ground, _box;

        [SetUp]
        public void SetUp()
        {
            _ambientMode = RenderSettings.ambientMode;
            _ambient = RenderSettings.ambientLight;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f);

            _root = new GameObject("VertexLightBakeTest");
            _baker = _root.AddComponent<VertexLightBaker>();
            _baker.skyRays = 64;
            _baker.bounces = 0;
            _baker.skySource = VertexLightBaker.SkySource.UnityAmbient; // the flat grey above, not the open scene's sky

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane); // 10 m square, 11x11 vertices, at y = 0
            ground.transform.SetParent(_root.transform, false);
            _ground = ground.GetComponent<MeshRenderer>();

            var box = GameObject.CreatePrimitive(PrimitiveType.Cube); // 4 m box over the middle, from y = 1 to 5
            box.transform.SetParent(_root.transform, false);
            box.transform.localPosition = new Vector3(0f, 3f, 0f);
            box.transform.localScale = Vector3.one * 4f;
            _box = box.GetComponent<MeshRenderer>();

            _light = new GameObject("Sun");
            var l = _light.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = Color.white;
            l.intensity = 1f;
            l.shadows = LightShadows.Hard;
            l.lightmapBakeType = LightmapBakeType.Mixed;
            _light.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // shining straight down
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_light);
            RenderSettings.ambientMode = _ambientMode;
            RenderSettings.ambientLight = _ambient;
        }

        VertexLightBake.Result Bake(params Terrain[] terrains) =>
            VertexLightBake.Compute(_baker, null, new List<Light> { _light.GetComponent<Light>() }, terrains);

        VertexLightBake.Result Bake(bool preview) =>
            VertexLightBake.Compute(_baker, null, new List<Light> { _light.GetComponent<Light>() }, new Terrain[0], preview);

        static Color[] LightingOf(VertexLightBake.Result result, MeshRenderer r) =>
            result.meshes.Find(m => m.renderer == r).lighting;

        static int ClosestVertex(MeshRenderer r, Vector3 world, Vector3 normal)
        {
            var mesh = r.GetComponent<MeshFilter>().sharedMesh;
            var v = mesh.vertices;
            var n = mesh.normals;
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < v.Length; i++)
            {
                if (Vector3.Dot(r.transform.TransformDirection(n[i]), normal) < 0.9f) continue;
                float d = (r.transform.TransformPoint(v[i]) - world).sqrMagnitude;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        [Test]
        public void LiveSunLeavesOutItsOwnLightButKeepsWhatItBounces()
        {
            _baker.bounces = 1;
            _baker.receiveLocalLights = false;
            var whole = Bake();
            _baker.liveSun = true;
            var soft = Bake();
            int corner = ClosestVertex(_ground, new Vector3(5f, 0f, 5f), Vector3.up), under = ClosestVertex(_box, new Vector3(0f, 1f, 0f), Vector3.down);
            Assert.AreEqual(LightingOf(whole, _ground)[corner].r - 1f, LightingOf(soft, _ground)[corner].r, 0.02f, "a sun of 1 is left out");
            Assert.AreEqual(LightingOf(whole, _box)[under].r, LightingOf(soft, _box)[under].r, 0.01f, "what it bounces stays");
            Assert.Greater(LightingOf(soft, _box)[under].r, 0.02f);
        }

        [Test]
        public void OpenGroundGetsSunAndSkyWhileTheBoxCastsAShadow()
        {
            var lighting = LightingOf(Bake(), _ground);
            var corner = lighting[ClosestVertex(_ground, new Vector3(5f, 0f, 5f), Vector3.up)];
            // Sun of 1 straight down, plus most of the grey sky (some of it blocked by the box). The sky colour is
            // sRGB 0.5, about 0.21 in linear light.
            float sky = new Color(0.5f, 0.5f, 0.5f).linear.r;
            Assert.Greater(corner.r, 1f + 0.8f * sky);
            Assert.LessOrEqual(corner.r, 1f + sky + 1e-3f);
            var under = lighting[ClosestVertex(_ground, Vector3.zero, Vector3.up)];
            Assert.Less(under.r, 0.5f, "no sun, and the box hides most of the sky");
            Assert.Less(under.r, corner.r * 0.4f);
        }

        [Test]
        public void LightmapCapturesTheBoxShadowBetweenFourSunlitCorners()
        {
            // A two-triangle receiver cannot show this shadow by interpolating vertex lighting.
            Object.DestroyImmediate(_ground.gameObject);
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.transform.SetParent(_root.transform, false);
            quad.transform.rotation = Quaternion.Euler(90, 0, 0);
            quad.transform.localScale = Vector3.one * 10;
            _ground = quad.GetComponent<MeshRenderer>();
            _baker.bakeLightmaps = true;
            _baker.skyIntensity = 0;
            var result = Bake();
            try
            {
                var map = result.meshes.Find(m => m.renderer == _ground);
                var collider = quad.GetComponent<MeshCollider>();
                collider.sharedMesh = map.source;
                Physics.SyncTransforms();
                float LightAt(float x)
                {
                    Assert.IsTrue(collider.Raycast(new Ray(new Vector3(x, 1, 0), Vector3.down), out var hit, 2));
                    Vector2 uv = hit.textureCoord2;
                    return map.lighting[(int)(uv.y * map.lightmapSize) * map.lightmapSize + (int)(uv.x * map.lightmapSize)].r;
                }
                Assert.Less(LightAt(0), 0.01f);
                Assert.Greater(LightAt(4), 0.99f);
            }
            finally
            {
                foreach (var mesh in result.meshes) Object.DestroyImmediate(mesh.source);
            }
        }

        [Test]
        public void SmoothCutMatchesFilteredLightAcrossRotatedChartsAndLeavesInteriorAlone()
        {
            // One physical edge runs vertically on the dark chart, horizontally on the bright one.
            const int size = 16;
            var vertices = new[] { Vector3.zero, Vector3.up, Vector3.left, Vector3.up, Vector3.zero, Vector3.right, Vector3.back };
            var normals = new Vector3[vertices.Length];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.forward;
            var uv = new[] { new Vector2(.3f, .2f), new Vector2(.3f, .8f), Vector2.zero,
                             new Vector2(.9f, .6f), new Vector2(.6f, .6f), Vector2.right, Vector2.one };
            var pixels = new Color[size * size];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = i % size < size / 2 ? Color.black : new Color(3, 1, .5f);
            var original = (Color[])pixels.Clone();
            var points = new int[pixels.Length];
            var sampleNormals = new List<Vector3> { Vector3.back, Vector3.forward, Vector3.right };
            int Stitch(params int[] indices) => LightmapStitching.Apply(vertices, normals, indices, uv, size, pixels,
                points, sampleNormals, 1);

            Assert.AreEqual(0, Stitch(0, 1, 2, 3, 4, 5), "deep shadow beside a sunlit chart");
            CollectionAssert.AreEqual(original, pixels);

            for (int i = 0; i < pixels.Length; i++)
                if (i % size < size / 2) pixels[i] = new Color(1.5f, .75f, .25f);
            original = (Color[])pixels.Clone();
            for (int i = 0; i < points.Length; i++) points[i] = i % size < size / 2 ? 0 : 1;
            Assert.AreEqual(0, Stitch(0, 1, 2, 3, 4, 5), "padding borrowed from a perpendicular wall");
            System.Array.Clear(points, 0, points.Length);
            normals[3] = Vector3.right;
            Assert.AreEqual(0, Stitch(0, 1, 2, 3, 4, 5), "hard at one end");
            normals[3] = Vector3.forward;
            Assert.AreEqual(0, Stitch(0, 1, 2, 4, 3, 5), "same winding");
            Assert.AreEqual(0, Stitch(0, 1, 2, 3, 4, 5, 0, 1, 6), "non-manifold");
            CollectionAssert.AreEqual(original, pixels);
            Assert.AreEqual(1, Stitch(0, 1, 2, 3, 4, 5));
            Assert.AreEqual(original[8 * size + 2], pixels[8 * size + 2]);
            Assert.AreEqual(original[5 * size + 12], pixels[5 * size + 12]);
            var map = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            try
            {
                map.SetPixels(pixels);
                map.Apply();
                // GetPixelBilinear reads the first texel centre at zero. The GPU places it half a texel in.
                Vector2 half = Vector2.one * (.5f / size);
                for (int i = 0; i <= 20; i++)
                {
                    var a = Vector2.Lerp(uv[0], uv[1], i / 20f) - half;
                    var b = Vector2.Lerp(uv[4], uv[3], i / 20f) - half;
                    var left = map.GetPixelBilinear(a.x, a.y);
                    var right = map.GetPixelBilinear(b.x, b.y);
                    Assert.Less(((Vector4)(left - right)).magnitude, .1f);
                    Assert.That(left.r, Is.InRange(1.6f, 2.9f), "share the correction and preserve HDR");
                }
            }
            finally { Object.DestroyImmediate(map); }
        }

        [Test]
        public void LightmapsKeepWithinTheirTexelBudget()
        {
            // A 100 m floor: at 8 samples per metre it would need a 1024² map alone.
            _ground.transform.localScale = new Vector3(10f, 1f, 10f);
            _baker.bakeLightmaps = true;
            _baker.texelsPerMetre = 8f;
            _baker.skyRays = 1;
            _baker.bounces = 0;

            void Check(VertexLightBake.Result result, System.Action<VertexLightBake.Result> assert)
            {
                try { assert(result); }
                finally { foreach (var mesh in result.meshes) Object.DestroyImmediate(mesh.source); }
            }

            _baker.lightmapBudget = 0f;
            Check(Bake(), r => Assert.AreEqual(8f, r.lightmapDensity, 1e-4f, "no budget: the density as set"));

            _baker.lightmapBudget = 0.05f;
            Check(Bake(), r =>
            {
                Assert.LessOrEqual(r.lightmapTexels, 50000, "within the budget");
                Assert.Greater(r.lightmapTexels, 40000, "using most of it");
                Assert.Less(r.lightmapDensity, 8f);
                foreach (var m in r.meshes)
                    if (m.lightmapSize > 0) Assert.AreEqual(0, m.lightmapSize % 4, "sides in steps of 4, not powers of two");
            });
        }

        [Test]
        public void SoftShadowsAreFullWhereTheWholeSunIsSeenOrHidden()
        {
            // A sun 10 degrees across: points well clear of the box's shadow edge settle on their first five probes.
            _light.GetComponent<Light>().shadowAngle = 10f;
            _baker.shadowRays = 16;
            var lighting = LightingOf(Bake(), _ground);
            float sky = new Color(0.5f, 0.5f, 0.5f).linear.r;
            var corner = lighting[ClosestVertex(_ground, new Vector3(5f, 0f, 5f), Vector3.up)];
            var under = lighting[ClosestVertex(_ground, Vector3.zero, Vector3.up)];
            Assert.Greater(corner.r, 1f + 0.8f * sky, "all of the sun in the open");
            Assert.Less(under.r, 0.5f, "none of it under the middle of the box");
        }

        [Test]
        public void ProbesSeparateSunFromSkyAndRespectBounceCount()
        {
            _baker.bakeProbes = true;
            _baker.probeBounds = new Bounds(new Vector3(0, 3.5f, 0), new Vector3(12, 8, 12));
            _baker.probeSpacing = 1;
            var result = Bake();
            Assert.AreEqual(_light.GetComponent<Light>(), result.probeSun);
            var grid = result.probes;
            Assert.IsTrue(grid.Sample(Vector3.up * 0.5f, out var under, out _));
            Assert.IsTrue(grid.Sample(new Vector3(4, 0.5f, 0), out var open, out _));
            Assert.AreEqual(0, under.w);
            Assert.AreEqual(1, open.w);
            Assert.Less(under.x, open.x);
            Assert.Less(open.x, 0.25f, "Direct sunlight must not also enter the ambient tint.");
            Assert.IsFalse(grid.Sample(Vector3.up * 2.5f, out _, out _), "Inside the box");
            _baker.bounces = 1;
            Assert.IsTrue(Bake().probes.Sample(new Vector3(4, 0.5f, 0), out var bounced, out _));
            Assert.Greater(bounced.x, open.x);
        }

        [Test]
        public void ProbePassCanBeCancelledAndPreviewUsesFewerRays()
        {
            _baker.bakeProbes = true;
            _baker.probeBounds = new Bounds(Vector3.up * 4, Vector3.one * 12);
            Assert.IsNull(VertexLightBake.Compute(_baker, (stage, _) => stage == "Dynamic probes",
                new[] { _light.GetComponent<Light>() }, new Terrain[0]));
            var preview = Bake(true);
            Assert.IsTrue(preview.probes.IsBaked);
            Assert.Less(preview.rays, Bake(false).rays);
        }

        [Test]
        public void ColourStreamMatchesItsMesh()
        {
            var source = _ground.GetComponent<MeshFilter>().sharedMesh;
            var colours = new Color32[source.vertexCount];
            for (int i = 0; i < colours.Length; i++) colours[i] = new Color32((byte)i, 7, 9, 255);
            var stream = VertexLightBakeAssets.ColourStream(source, colours);
            try
            {
                Assert.AreEqual(source.vertexCount, stream.vertexCount);
                Assert.AreEqual(colours, stream.colors32);
                Assert.AreEqual(0, stream.GetIndexCount(0), "no triangles of its own: the renderer draws the source's");
            }
            finally
            {
                Object.DestroyImmediate(stream);
            }
        }

        [Test]
        public void TerrainIsLitWithTheBoxShadowOnIt()
        {
            // 40 m of flat terrain centred under the box.
            var data = new TerrainData { heightmapResolution = 33, size = new Vector3(40f, 10f, 40f) };
            var go = Terrain.CreateTerrainGameObject(data);
            var parent = new GameObject("TerrainParent");
            try
            {
                // Parented away from the origin, as in the arena scene, to check world positions are used.
                parent.transform.position = new Vector3(30f, 7f, -12f);
                go.transform.SetParent(parent.transform, false);
                go.transform.position = new Vector3(-20f, -0.5f, -20f); // half a metre under the plane
                _ground.gameObject.SetActive(false);                      // so the terrain is the ground
                _baker.terrainSampleSpacing = 2f;
                var result = Bake(go.GetComponent<Terrain>());
                Assert.AreEqual(1, result.terrains.Count);
                var t = result.terrains[0];
                Assert.AreEqual(20, t.size);
                Assert.AreEqual(t.size * t.size, t.lighting.Length);
                // Sample (x, z) sits at ((x + 0.5) * 2 - 20, (z + 0.5) * 2 - 20): (9, 9) is at (-1, -1), under the box;
                // (1, 1) is at (-17, -17), in the open.
                var under = t.lighting[9 * t.size + 9];
                var open = t.lighting[1 * t.size + 1];
                Assert.Greater(open.r, 1f, "sun on open terrain");
                Assert.Less(under.r, open.r * 0.4f, "shadow of the box");
            }
            finally
            {
                Object.DestroyImmediate(parent);
                Object.DestroyImmediate(data);
            }
        }

        [Test]
        public void GridCutSplitsEachBoxFaceAtTheGridLinesWithoutCracks()
        {
            // A 4 m box centred on the origin: a 2 m grid cuts each face once each way, through its middle.
            var source = _box.GetComponent<MeshFilter>().sharedMesh;
            var cut = VertexLightGridCut.Cut(source, Matrix4x4.Scale(Vector3.one * 4f), 2f);
            try
            {
                Assert.AreEqual(6 * 9, cut.vertexCount, "3x3 points per face");
                float Area(Mesh m)
                {
                    var v = m.vertices;
                    var t = m.triangles;
                    float a = 0f;
                    for (int i = 0; i < t.Length; i += 3)
                        a += Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).magnitude * 0.5f;
                    return a;
                }
                Assert.AreEqual(Area(source), Area(cut), 1e-4f, "same surface (in the mesh's own units)");
                Assert.AreEqual(24 * 2, cut.triangles.Length / 3, "two triangles per 2 m square");
            }
            finally
            {
                Object.DestroyImmediate(cut);
            }
        }

        [Test]
        public void SmoothingOnlyBlendsPointsOnTheSameSurface()
        {
            var up = new Unity.Mathematics.float3(0f, 1f, 0f);
            var positions = new Unity.Mathematics.float3[]
            {
                new(0f, 0f, 0f), new(1f, 0f, 0f), // same floor
                new(0.5f, 0.5f, 0f),              // a floor just above: parallel, not the same plane
                new(0.5f, 0f, 0.5f),              // a wall at the same spot, facing sideways
                new(10f, 0f, 0f),                 // same floor, out of range
            };
            var normals = new[] { up, up, up, new Unity.Mathematics.float3(1f, 0f, 0f), up };
            var include = new[] { true, true, true, true, true };
            var values = new Unity.Mathematics.float3[] { new(0f), new(1f), new(5f), new(7f), new(9f) };
            VertexLightSmoothing.Find(positions, normals, include, 2f).Apply(values);
            // 1 m apart in a 2 m radius: each counts the other at (1 - 1/4)² = 0.5625 against its own 1.
            Assert.AreEqual(0.5625f / 1.5625f, values[0].x, 1e-4f, "the two floor points blend");
            Assert.AreEqual(1f / 1.5625f, values[1].x, 1e-4f);
            Assert.AreEqual(5f, values[2].x, 1e-4f, "parallel surface untouched");
            Assert.AreEqual(7f, values[3].x, 1e-4f, "wall untouched");
            Assert.AreEqual(9f, values[4].x, 1e-4f, "out of range untouched");
        }

        [Test]
        public void SmoothingADenseSurfaceSamplesEvenlyWithinItsBudget()
        {
            // Lightmap texels: a 25 m floor at 8 per metre, 40,000 points, hundreds within 2.5 m of each.
            const int side = 200;
            var up = new Unity.Mathematics.float3(0f, 1f, 0f);
            var positions = new Unity.Mathematics.float3[side * side];
            var normals = new Unity.Mathematics.float3[side * side];
            var include = new bool[side * side];
            var values = new Unity.Mathematics.float3[side * side];
            var random = new Unity.Mathematics.Random(7);
            for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                int i = z * side + x;
                positions[i] = new Unity.Mathematics.float3(x * 0.125f, 0f, z * 0.125f);
                normals[i] = up;
                include[i] = true;
                // x: a ramp, which an even spread of neighbours leaves as it is; y: noise to even out.
                values[i] = new Unity.Mathematics.float3(positions[i].x, random.NextFloat(), 0f);
            }
            var smoothing = VertexLightSmoothing.Find(positions, normals, include, 2.5f);
            Assert.LessOrEqual(smoothing.LinkCount, side * side * 65, "at most 64 neighbours apiece");
            var before = (Unity.Mathematics.float3[])values.Clone();
            smoothing.Apply(values);
            // ~64 of the ~1,200 points in range: each point's average lands a little off centre, at random.
            // Neighbours bunched to one side would put it a metre or more off, and all the same way.
            float drift = 0f, worst = 0f, noise = 0f, noiseSq = 0f;
            int tested = 0;
            for (int z = 30; z < side - 30; z += 13)
            for (int x = 30; x < side - 30; x += 11)
            {
                int i = z * side + x;
                float off = values[i].x - before[i].x;
                drift += off;
                worst = Unity.Mathematics.math.max(worst, Unity.Mathematics.math.abs(off));
                tested++;
                noise += values[i].y;
                noiseSq += values[i].y * values[i].y;
            }
            Assert.AreEqual(0f, drift / tested, 0.1f, "no pull to one side on average");
            Assert.Less(worst, 1f, "every point's neighbours spread round it");
            float mean = noise / tested;
            Assert.AreEqual(0.5f, mean, 0.03f, "noise averages to its mean");
            Assert.Less(Unity.Mathematics.math.sqrt(noiseSq / tested - mean * mean), 0.1f, "under a third of the noise's own 0.29 spread");
        }

        [Test]
        public void MeshesMeetingEdgeToEdgeShareTheirLightingAtTheSeam()
        {
            // Two 10 m planes side by side: the vertices along x = 5 sit at the same spots in both.
            var second = GameObject.CreatePrimitive(PrimitiveType.Plane);
            second.transform.SetParent(_root.transform, false);
            second.transform.localPosition = new Vector3(10f, 0f, 0f);
            var other = second.GetComponent<MeshRenderer>();
            _baker.indirectSmoothing = 0f; // seams only
            var result = Bake();
            var a = LightingOf(result, _ground);
            var b = LightingOf(result, other);
            int compared = 0;
            for (float z = -5f; z <= 5f; z += 1f)
            {
                int ia = ClosestVertex(_ground, new Vector3(5f, 0f, z), Vector3.up);
                int ib = ClosestVertex(other, new Vector3(5f, 0f, z), Vector3.up);
                Assert.AreEqual(a[ia].r, b[ib].r, 1e-5f, $"seam at z = {z}");
                compared++;
            }
            Assert.AreEqual(11, compared);
        }

        [Test]
        public void BounceLightsTheUndersideOfTheBox()
        {
            int bottom = ClosestVertex(_box, new Vector3(2f, 1f, 2f), Vector3.down);
            float without = LightingOf(Bake(), _box)[bottom].r;
            _baker.bounces = 2;
            float with = LightingOf(Bake(), _box)[bottom].r;
            Assert.Greater(with, without + 0.05f, "sunlit ground reflects up onto the box");
        }
    }
    public class LightmapAssetTests
    {
        /// <summary>Vertices whose UV2 on the GPU differs from the mesh's own.</summary>
        static int StaleGpuUv2(Mesh mesh)
        {
            mesh.vertexBufferTarget |= GraphicsBuffer.Target.Raw;
            int stream = mesh.GetVertexAttributeStream(VertexAttribute.TexCoord1);
            int offset = mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord1);
            int stride = mesh.GetVertexBufferStride(stream);
            bool half = mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord1) == VertexAttributeFormat.Float16;
            using var buffer = mesh.GetVertexBuffer(stream);
            var bytes = new byte[buffer.count * buffer.stride];
            buffer.GetData(bytes);
            var uv = new List<Vector2>();
            mesh.GetUVs(1, uv);
            int stale = 0;
            for (int i = 0; i < mesh.vertexCount; i++)
            {
                int at = i * stride + offset;
                var gpu = half
                    ? new Vector2(Mathf.HalfToFloat(System.BitConverter.ToUInt16(bytes, at)), Mathf.HalfToFloat(System.BitConverter.ToUInt16(bytes, at + 2)))
                    : new Vector2(System.BitConverter.ToSingle(bytes, at), System.BitConverter.ToSingle(bytes, at + 4));
                if ((gpu - uv[i]).sqrMagnitude > 1e-6f) stale++;
            }
            return stale;
        }

        [Test]
        public void JoinedMeshesKeepTheirShapeAndLightAndComeApartAgain()
        {
            var folder = "Assets/LightmapTest_" + System.Guid.NewGuid().ToString("N");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
            var material = new Material(Shader.Find("PSX/PSXLit"));
            try
            {
                var baker = new GameObject("Map").AddComponent<VertexLightBaker>();
                baker.bakeLightmaps = true;
                baker.skySource = VertexLightBaker.SkySource.UnityAmbient;
                baker.bounces = 0;
                baker.skyRays = 16;
                var places = new[] { (new Vector3(1, 0, 1), new Vector3(2, 1, 1)), (new Vector3(4, 0, 2), new Vector3(-1, 3, 1)), (new Vector3(2, 2, 6), new Vector3(1, 1, 5)), (new Vector3(300, 0, 0), Vector3.one) };
                foreach (var (at, size) in places)
                {
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.transform.SetParent(baker.transform);
                    cube.transform.SetPositionAndRotation(at, Quaternion.Euler(10, 40, 0));
                    cube.transform.localScale = size;
                    cube.GetComponent<MeshRenderer>().sharedMaterial = material;
                }
                Assert.IsTrue(EditorSceneManager.SaveScene(scene, folder + "/Test.unity"));
                VertexLightBakeAssets.Bake(baker);

                // Each corner's place, normal and light, and which way round its triangle goes.
                List<(Vector3 at, Vector3 normal, float light)> Corners()
                {
                    var found = new List<(Vector3, Vector3, float)>();
                    foreach (var proxy in baker.GetComponentsInChildren<VertexLitProxy>())
                    {
                        var mesh = proxy.GetComponent<MeshFilter>().sharedMesh;
                        var place = proxy.transform.localToWorldMatrix;
                        var (v, n, uv, t) = (mesh.vertices, mesh.normals, mesh.uv2, mesh.triangles);
                        for (int i = 0; i < t.Length; i++)
                        {
                            int f = i / 3 * 3;
                            Vector3 a = place.MultiplyPoint3x4(v[t[f]]), b = place.MultiplyPoint3x4(v[t[f + 1]]), c = place.MultiplyPoint3x4(v[t[f + 2]]);
                            var normal = place.inverse.transpose.MultiplyVector(n[t[i]]).normalized;
                            // Unity turns a mirrored object's triangles round by itself.
                            float side = Mathf.Sign(Vector3.Dot(Vector3.Cross(b - a, c - a), normal)) * Mathf.Sign(place.determinant);
                            Assert.AreEqual(1f, side, "faces outwards");
                            found.Add((place.MultiplyPoint3x4(v[t[i]]), normal, proxy.Lightmap.GetPixelBilinear(uv[t[i]].x, uv[t[i]].y).r));
                        }
                    }
                    return found;
                }
                var before = Corners();
                Assert.AreEqual(2, LightmapMerge.Merge(baker, 100f), "three near each other and one far away");
                var after = Corners();
                Assert.AreEqual(before.Count, after.Count);
                foreach (var one in before)
                    Assert.IsTrue(after.Exists(o => (o.at - one.at).sqrMagnitude < 1e-6f && Vector3.Dot(o.normal, one.normal) > 0.999f && Mathf.Abs(o.light - one.light) < 0.003f), $"{one}");

                VertexLightBakeAssets.Bake(baker);
                Assert.AreEqual(4, baker.GetComponentsInChildren<VertexLitProxy>().Length, "baking again starts from the meshes themselves");
                LightmapMerge.Merge(baker, 100f);
                VertexLightBakeAssets.Clear(scene);
                Assert.IsFalse(baker.transform.Find("Merged"));
                foreach (var r in baker.GetComponentsInChildren<MeshRenderer>()) Assert.IsTrue(r.enabled, "drawn by itself again");
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Object.DestroyImmediate(material);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void RebakeAtANewLightmapSizeUpdatesTheMeshTheGpuDraws()
        {
            var folder = "Assets/LightmapTest_" + System.Guid.NewGuid().ToString("N");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
            var material = new Material(Shader.Find("PSX/PSXLit"));
            try
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.localScale = Vector3.one * 20f; // 2,400 m²: its map grows with the density
                cube.GetComponent<MeshRenderer>().sharedMaterial = material;
                var baker = cube.AddComponent<VertexLightBaker>();
                baker.bakeLightmaps = true;
                baker.skySource = VertexLightBaker.SkySource.UnityAmbient;
                baker.bounces = 0;
                baker.skyRays = 1;
                Assert.IsTrue(EditorSceneManager.SaveScene(scene, folder + "/Test.unity"));

                baker.texelsPerMetre = 1f;
                VertexLightBakeAssets.Bake(baker);
                var first = CheckBinding(cube, true);
                int firstSize = first.Lightmap.width;
                var mesh = first.GetComponent<MeshFilter>().sharedMesh;
                // As drawing it would, this puts the first layout on the GPU before the rebake.
                Assert.AreEqual(0, StaleGpuUv2(mesh));
                baker.texelsPerMetre = 4f;
                VertexLightBakeAssets.Bake(baker);
                var second = CheckBinding(cube, true);
                Assert.AreNotEqual(firstSize, second.Lightmap.width, "the map changed size");
                Assert.AreEqual(mesh, second.GetComponent<MeshFilter>().sharedMesh, "same mesh asset");
                Assert.AreEqual(0, StaleGpuUv2(mesh), "the GPU draws the new UV2 layout");
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Object.DestroyImmediate(material);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void RebakeBindsImportedTextureAndKeepsSavedMeshAndLightmapReferences()
        {
            var folder = "Assets/LightmapTest_" + System.Guid.NewGuid().ToString("N");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
            var material = new Material(Shader.Find("PSX/PSXLit"));
            try
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.GetComponent<MeshRenderer>().sharedMaterial = material;
                var baker = cube.AddComponent<VertexLightBaker>();
                baker.bakeLightmaps = true;
                baker.skySource = VertexLightBaker.SkySource.UnityAmbient;
                baker.bounces = 0;
                Assert.IsTrue(EditorSceneManager.SaveScene(scene, folder + "/Test.unity"));

                baker.receiveLocalLights = false;
                VertexLightBakeAssets.Bake(baker, true);
                var first = CheckBinding(cube, false);
                var mesh = first.GetComponent<MeshFilter>().sharedMesh;
                var texture = first.Lightmap;
                baker.receiveLocalLights = true;
                VertexLightBakeAssets.Bake(baker);
                var second = CheckBinding(cube, true);
                Assert.AreEqual(mesh, second.GetComponent<MeshFilter>().sharedMesh);
                Assert.AreEqual(texture, second.Lightmap);
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Object.DestroyImmediate(material);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        static VertexLitProxy CheckBinding(GameObject cube, bool localLights)
        {
            var proxy = cube.GetComponentInChildren<VertexLitProxy>();
            Assert.IsTrue(proxy && proxy.Lightmap && proxy.GetComponent<MeshFilter>().sharedMesh);
            var block = new MaterialPropertyBlock();
            proxy.GetComponent<MeshRenderer>().GetPropertyBlock(block);
            Assert.AreEqual(1f, block.GetFloat("_UseSceneLightmap"));
            Assert.AreEqual(localLights, block.GetFloat("_ReceiveBakeLights") > 0.5f);
            Assert.AreEqual(proxy.Lightmap, block.GetTexture("_SceneLightmap"));
            return proxy;
        }
    }
}
