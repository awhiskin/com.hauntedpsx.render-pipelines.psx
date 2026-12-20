using HauntedPSX.RenderPipelines.PSX.Runtime;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using HauntedPSX.RenderPipelines.PSX.Lighting;
using HauntedPSX.RenderPipelines.PSX.Lighting.Editor;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Tests
{
    public class VertexProbeTests
    {
        static float4[] Block(float rgb, float sun = 1)
        {
            var values = new float4[64];
            for (int i = 0; i < values.Length; i++) values[i] = new float4(rgb, rgb, rgb, sun);
            return values;
        }

        static Vector4 Read(VertexProbeGrid grid, float x, float y = 1, float z = 1)
        {
            Assert.IsTrue(grid.Sample(new Vector3(x, y, z), out var value, out _));
            return value;
        }

        [Test]
        public void UniformBlocksReuseOneRoundedHalfColourWithinTwoPercent()
        {
            var values = Block(0.5f);
            values[21].z = 0.539f;
            var pack = new VertexProbePacking();
            pack.AddBlock(values);
            pack.AddBlock(values);
            var grid = pack.Finish(Vector3.zero, new Vector3Int(8, 4, 4), 1);
            Assert.AreEqual(0, grid.DetailedBlocks);
            Assert.AreEqual(12, grid.Bytes);
            Assert.AreEqual(0.539f, Read(grid, 1).z, 0.02f);
            Assert.AreEqual(0.5f, Read(grid, 6).z, 0.02f);
        }

        [Test]
        public void ColourAndSunKeepDetailAndBlendAcrossBlocks()
        {
            var pack = new VertexProbePacking();
            pack.AddBlock(Block(0));
            var values = Block(1);
            values[21].x = 1.05f;
            pack.AddBlock(values);
            values = Block(1);
            values[21].w = 0.99f;
            pack.AddBlock(values);
            var grid = pack.Finish(Vector3.zero, new Vector3Int(12, 4, 4), 1);
            Assert.AreEqual(2, grid.DetailedBlocks);
            Assert.AreEqual(0.5f, Read(grid, 3.5f).x);
            Assert.AreEqual(1.05f, Read(grid, 5).x, 0.001f);
            Assert.AreEqual(0.99f, Read(grid, 9).w, 0.001f);
            Assert.AreEqual(1 - 0.01f / 8, Read(grid, 8.5f, 1.5f, 1.5f).w, 0.0001f);
        }

        [Test]
        public void InvalidCornersAreExcludedAndVolumeEdgesFade()
        {
            var values = Block(0, -1);
            values[21] = new float4(1, 0, 0, 0);
            var pack = new VertexProbePacking();
            pack.AddBlock(values);
            var grid = pack.Finish(Vector3.zero, new Vector3Int(4, 4, 4), 1);
            Assert.AreEqual(1, Read(grid, 1.5f).x);
            Assert.IsFalse(grid.Sample(new Vector3(2, 1, 1), out _, out _));
            Assert.IsFalse(grid.Sample(Vector3.left, out _, out _));
            Assert.IsTrue(grid.Sample(new Vector3(0.5f, 1, 1), out _, out float weight));
            Assert.AreEqual(0.5f, weight);
        }

        [Test]
        public void LitDecalSamplesAboveSurfaceAndClearsProbeWhenReusedOutsideGrid()
        {
            var root = new GameObject("Decal");
            var data = ScriptableObject.CreateInstance<VertexLightingData>();
            try
            {
                var baker = root.AddComponent<VertexLightBaker>();
                baker.bakeProbes = true;
                baker.lightingData = data;
                baker.bakedSun = root.AddComponent<Light>();
                baker.bakedSun.type = LightType.Directional;
                var pack = new VertexProbePacking();
                pack.AddBlock(Block(0.25f, 0.5f));
                data.probes = pack.Finish(Vector3.zero, new Vector3Int(4, 4, 4), 2);

                var decal = root.AddComponent<PSXDecalProjector>();
                decal.lit = true;
                root.transform.position = new Vector3(2, 0, 2);
                decal.SetupPropertyBlock(1);
                var block = decal.GetPropertyBlock();
                var key = PSXRenderPipeline.ProbeLightKey(baker.bakedSun);
                Assert.AreEqual(new Vector4(0.25f, 0.25f, 0.25f, 0.5f), block.GetVector("_VertexProbeLighting"));
                Assert.AreEqual(new Vector4(0.5f, key.x, key.y, 0), block.GetVector("_VertexProbeParams"));

                root.transform.position = Vector3.left * 20;
                decal.SetupPropertyBlock(1);
                Assert.AreEqual(Vector4.zero, block.GetVector("_VertexProbeParams"));
                Assert.AreEqual(Vector4.zero, block.GetVector("_VertexProbeLighting"));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(data);
            }
        }

    }
}
