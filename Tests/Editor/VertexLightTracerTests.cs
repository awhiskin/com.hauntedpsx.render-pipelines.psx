using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using HauntedPSX.RenderPipelines.PSX.Lighting.Editor;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Tests
{
    public class VertexLightTracerTests
    {
        readonly List<VertexLightTracer> _made = new List<VertexLightTracer>();

        [TearDown]
        public void TearDown()
        {
            foreach (var t in _made) t.Dispose();
            _made.Clear();
        }

        VertexLightTracer New()
        {
            var t = new VertexLightTracer();
            _made.Add(t);
            return t;
        }

        /// <summary>A 1 m triangle at y = 0, its front facing up by Unity's winding.</summary>
        VertexLightTracer Floor()
        {
            var t = New();
            t.AddTriangle(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 0f));
            t.Build();
            return t;
        }

        [Test]
        public void BothSidesBlockRaysAndReportFacing()
        {
            var floor = Floor();
            Assert.IsTrue(floor.Intersect(new Vector3(0.2f, 2f, 0.3f), Vector3.down, 10f, out var hit));
            Assert.AreEqual(2f, hit.distance, 1e-4f);
            Assert.IsTrue(hit.front);
            Assert.AreEqual(0, hit.triangle);
            // Corners weighted (1 - u - v, u, v) give the hit point.
            var p = new Vector3(0f, 0f, 0f) * (1f - hit.u - hit.v) + new Vector3(0f, 0f, 1f) * hit.u + new Vector3(1f, 0f, 0f) * hit.v;
            Assert.Less((p - new Vector3(0.2f, 0f, 0.3f)).magnitude, 1e-4f);
            Assert.IsTrue(floor.Intersect(new Vector3(0.2f, -2f, 0.3f), Vector3.up, 10f, out hit));
            Assert.IsFalse(hit.front);
            Assert.IsTrue(floor.Occluded(new Vector3(0.2f, -2f, 0.3f), Vector3.up, 10f));
        }

        [Test]
        public void MissesBesideAndBeyondReach()
        {
            Assert.IsFalse(Floor().Occluded(new Vector3(0.9f, 2f, 0.9f), Vector3.down, 10f), "outside the triangle");
            Assert.IsFalse(Floor().Occluded(new Vector3(0.2f, 2f, 0.3f), Vector3.down, 1.5f), "too short");
            Assert.IsFalse(Floor().Occluded(new Vector3(0.2f, 2f, 0.3f), Vector3.up, 10f), "pointing away");
        }

        [Test]
        public void HierarchyFindsTheSameNearestHitAsTestingEveryTriangle()
        {
            var rng = new System.Random(7);
            float R() => (float)rng.NextDouble();
            var corners = new List<Vector3[]>();
            var all = New();
            for (int i = 0; i < 500; i++)
            {
                var c = new Vector3(R() * 40f - 20f, R() * 40f - 20f, R() * 40f - 20f);
                var tri = new[] { c, c + new Vector3(R() * 4f - 2f, R() * 4f - 2f, R() * 4f - 2f), c + new Vector3(R() * 4f - 2f, R() * 4f - 2f, R() * 4f - 2f) };
                corners.Add(tri);
                all.AddTriangle(tri[0], tri[1], tri[2]);
            }
            all.Build();
            var single = new List<VertexLightTracer>();
            foreach (var tri in corners)
            {
                var t = New();
                t.AddTriangle(tri[0], tri[1], tri[2]);
                t.Build();
                single.Add(t);
            }

            int hits = 0;
            for (int r = 0; r < 1000; r++)
            {
                var o = new Vector3(R() * 60f - 30f, R() * 60f - 30f, R() * 60f - 30f);
                var d = new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f).normalized;
                float best = float.MaxValue;
                int bestTri = -1;
                for (int i = 0; i < single.Count; i++)
                    if (single[i].Intersect(o, d, 100f, out var h) && h.distance < best)
                    {
                        best = h.distance;
                        bestTri = i;
                    }
                bool found = all.Intersect(o, d, 100f, out var hit);
                Assert.AreEqual(bestTri >= 0, found, $"ray {r}");
                Assert.AreEqual(bestTri >= 0, all.Occluded(o, d, 100f), $"ray {r} occluded");
                if (!found) continue;
                hits++;
                Assert.AreEqual(bestTri, hit.triangle, $"ray {r}");
                Assert.AreEqual(best, hit.distance, 1e-3f, $"ray {r}");
            }
            Assert.Greater(hits, 20, "enough rays hit something to mean anything");
        }
    }
}
