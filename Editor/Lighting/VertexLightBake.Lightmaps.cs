using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    public static partial class VertexLightBake
    {
        static float WorldArea(Mesh mesh, Matrix4x4 transform)
        {
            using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
            var vertices = ReadVertices(snapshot[0], false);
            float area = 0;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                using var indices = new NativeArray<int>(snapshot[0].GetSubMesh(sub).indexCount, Allocator.Temp);
                snapshot[0].GetIndices(indices, sub);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    var a = vertices[indices[i]];
                    var ab = transform.MultiplyVector(vertices[indices[i + 1]] - a);
                    var ac = transform.MultiplyVector(vertices[indices[i + 2]] - a);
                    area += Vector3.Cross(ab, ac).magnitude * 0.5f;
                }
            }
            return area;
        }

        /// <summary>The mesh a renderer is lit with: its original, not a baked copy.</summary>
        static Mesh SourceMesh(MeshRenderer renderer)
        {
            if (!renderer.TryGetComponent<MeshFilter>(out var filter)) return null;
            var lit = renderer.GetComponent<VertexLitMesh>();
            return lit != null && lit.sourceMesh != null ? lit.sourceMesh : filter.sharedMesh;
        }

        const int MinLightmapSize = 32, MaxLightmapSize = 1024;

        /// <summary>Lowest density the budget can take a scene to, in samples per metre.</summary>
        const float MinTexelsPerMetre = 0.25f;

        /// <summary>
        /// Sides of a lightmap for <paramref name="area"/> m² at <paramref name="density"/> samples per metre, in steps
        /// of 4. Roughly half the sheet goes to space between charts; small props still need their padding.
        /// </summary>
        static int LightmapSize(float area, float density)
        {
            int side = Mathf.CeilToInt(Mathf.Sqrt(area * 2f) * density / 4f) * 4;
            return Mathf.Clamp(side, MinLightmapSize, MaxLightmapSize);
        }

        /// <summary>
        /// Lowers the lightmap density, for every mesh alike, to the highest that keeps the scene's texels within
        /// its budget. Notes each renderer's area for <see cref="AddMesh"/>.
        /// </summary>
        static void FitLightmapBudget(Context ctx, List<MeshRenderer> renderers)
        {
            var areas = new List<float>();
            foreach (var r in renderers)
            {
                var mesh = SourceMesh(r);
                if (mesh == null) continue;
                float area = WorldArea(mesh, r.transform.localToWorldMatrix);
                ctx.areas[r] = area;
                areas.Add(area);
            }

            long Texels(float density)
            {
                long total = 0;
                foreach (float a in areas)
                {
                    long side = LightmapSize(a, density);
                    total += side * side;
                }
                return total;
            }

            float budget = ctx.settings.lightmapBudget, most = ctx.settings.texelsPerMetre;
            if (budget <= 0f || Texels(most) <= budget) return;
            float lo = MinTexelsPerMetre, hi = most;
            if (Texels(lo) > budget)
            {
                Debug.LogWarning($"[Vertex Lighting] Even {lo} lightmap samples per metre needs {Texels(lo) / 1e6:F1}M texels, over the budget of {budget / 1e6:F1}M: baking at that. Raise the budget, or light some meshes with vertex colours.");
                ctx.settings.texelsPerMetre = lo;
                return;
            }
            for (int step = 0; step < 24; step++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Texels(mid) <= budget) lo = mid;
                else hi = mid;
            }
            ctx.settings.texelsPerMetre = lo;
        }

        // Unwrap only the transient render copy. The collider, UV0 and imported mesh stay untouched.
        static int Unwrap(Mesh mesh, int size)
        {
            UnwrapParam.SetDefaults(out var settings);
            settings.packMargin = 4f / size;
            if (!Unwrapping.GenerateSecondaryUVSet(mesh, settings) || !mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1))
                throw new InvalidOperationException($"Cannot unwrap {mesh.name} for lightmapping.");
            return size;
        }

        // Only trace covered texels. Padding and empty space never enter the ray jobs or smoothing grid.
        sealed class LightmapLayout
        {
            public readonly int size;
            public readonly int[] points;
            public readonly Vector2[] uv;

            public LightmapLayout(int size, Vector2[] uv)
            {
                this.size = size;
                this.uv = uv;
                points = new int[size * size];
                Array.Fill(points, -1);
            }

            static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

            public void Rasterize(Context ctx, Surface s, Vector3[] world, Vector3[] normals)
            {
                for (int t = 0; t < s.triangles.Length; t += 3)
                {
                    int a = s.triangles[t], b = s.triangles[t + 1], c = s.triangles[t + 2];
                    Vector2 p = uv[a] * size, q = uv[b] * size, r = uv[c] * size;
                    var min = Vector2.Max(Vector2.zero, Vector2.Min(p, Vector2.Min(q, r)));
                    var max = Vector2.Min(Vector2.one * size, Vector2.Max(p, Vector2.Max(q, r)));
                    float det = Cross(q - p, r - p);
                    if (Mathf.Abs(det) < 1e-8f) continue;

                    void Add(int pixel, float u, float v)
                    {
                        if (points[pixel] >= 0) return;
                        points[pixel] = ctx.positionList.Count - s.offset;
                        float w = 1 - u - v;
                        ctx.positionList.Add(world[a] * w + world[b] * u + world[c] * v);
                        ctx.normalList.Add((normals[a] * w + normals[b] * u + normals[c] * v).normalized);
                    }

                    bool covered = false;
                    for (int y = (int)min.y; y < max.y; y++)
                    for (int x = (int)min.x; x < max.x; x++)
                    {
                        var d = new Vector2(x + 0.5f, y + 0.5f) - p;
                        float u = Cross(d, r - p) / det, v = Cross(q - p, d) / det;
                        if (u < 0 || v < 0 || u + v > 1) continue;
                        Add(y * size + x, u, v);
                        covered = true;
                    }
                    // Tiny islands can fall between sample centres.
                    if (!covered)
                    {
                        var centre = (p + q + r) / 3;
                        Add(Mathf.Clamp((int)centre.y, 0, size - 1) * size + Mathf.Clamp((int)centre.x, 0, size - 1), 1f / 3, 1f / 3);
                    }
                }
                if (ctx.positionList.Count == s.offset)
                    throw new InvalidOperationException("No lightmap samples on the unwrapped mesh.");
                // Extend chart edges for bilinear filtering, one ring at a time.
                var previous = new int[points.Length];
                for (int ring = 0; ring < 2; ring++)
                {
                    Array.Copy(points, previous, points.Length);
                    for (int i = 0; i < points.Length; i++)
                    {
                        if (previous[i] >= 0) continue;
                        int x = i % size, y = i / size;
                        for (int dy = -1; dy <= 1 && points[i] < 0; dy++)
                        for (int dx = -1; dx <= 1 && points[i] < 0; dx++)
                            if ((uint)(x + dx) < size && (uint)(y + dy) < size)
                                points[i] = previous[i + dx + dy * size];
                    }
                }
            }

            public Color[] Expand(Color[] lighting)
            {
                var pixels = new Color[points.Length];
                for (int i = 0; i < pixels.Length; i++)
                    if (points[i] >= 0) pixels[i] = lighting[points[i]];
                return pixels;
            }
        }

        // Bounce and probe jobs use the same bilinear UV2 lookup as the receiver shader.
        readonly struct LightmapTriangle
        {
            readonly float2 origin, du, dv;
            readonly int start, size;

            public LightmapTriangle(LightmapLayout layout, int start, int a, int b, int c)
            {
                this.start = start;
                size = layout.size;
                origin = (float2)layout.uv[a] * size - 0.5f;
                du = (layout.uv[b] - layout.uv[a]) * size;
                dv = (layout.uv[c] - layout.uv[a]) * size;
            }

            public float3 Sample(float u, float v, NativeArray<int> points, NativeArray<float3> lighting)
            {
                float2 xy = math.clamp(origin + du * u + dv * v, 0, size - 1);
                int2 lo = math.min((int2)xy, size - 2);
                float2 f = xy - lo;
                int i = start + lo.y * size + lo.x;
                return math.lerp(math.lerp(Read(i), Read(i + 1), f.x),
                                 math.lerp(Read(i + size), Read(i + size + 1), f.x), f.y);

                float3 Read(int pixel) => points[pixel] < 0 ? float3.zero : lighting[points[pixel]];
            }
        }
    }
}
