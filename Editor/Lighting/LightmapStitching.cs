using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

[assembly: InternalsVisibleTo("com.hauntedpsx.render-pipelines.psx.Lighting.Tests")]

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    // Work on a single renderer's final linear map, padding included. Each row is the difference
    // between the two bilinear lookups at the same point on a cut. Only those texels can change.
    internal static class LightmapStitching
    {
        struct Edge
        {
            public int a, b, c, d, count;
        }

        internal static int Apply(Vector3[] vertices, Vector3[] normals, int[] triangles,
                                  Vector2[] uv, int size, Color[] pixels, int[] points,
                                  List<Vector3> sampleNormals, int offset)
        {
            // UV splits duplicate positions exactly. Never weld nearby surfaces by distance.
            var positions = new Dictionary<Vector3, int>(vertices.Length);
            var ids = new int[vertices.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                if (!positions.TryGetValue(vertices[i], out ids[i]))
                    positions.Add(vertices[i], ids[i] = i);
            }
            if (positions.Count == vertices.Length) return 0;

            var edges = new Dictionary<(int, int), Edge>();
            for (int i = 0; i < triangles.Length; i += 3)
            for (int j = 0; j < 3; j++)
            {
                int a = triangles[i + j], b = triangles[i + (j + 1) % 3];
                int x = ids[a], y = ids[b];
                if (x == y) continue;
                var key = x < y ? (x, y) : (y, x);
                edges.TryGetValue(key, out var edge);
                if (edge.count++ == 0) { edge.a = a; edge.b = b; }
                else { edge.c = b; edge.d = a; }
                edges[key] = edge;
            }

            var terms = new List<(int index, float weight)>();
            var rows = new List<(int first, int end, float scale)>();
            int seams = 0;
            foreach (var edge in edges.Values)
            {
                int a = edge.a, b = edge.b, c = edge.c, d = edge.d;
                // Require exactly two opposite half-edges and matching shading at both ends.
                if (edge.count != 2 || ids[a] != ids[c] || (uv[a] == uv[c] && uv[b] == uv[d])) continue;
                if (Vector3.Dot(normals[a], normals[c]) < .9998f || Vector3.Dot(normals[b], normals[d]) < .9998f) continue;
                float length = Mathf.Max(Vector2.Distance(uv[a], uv[b]), Vector2.Distance(uv[c], uv[d]));
                int steps = Mathf.Max(2, Mathf.CeilToInt(3 * size * length));
                int initial = rows.Count;
                for (int i = 0; i <= steps; i++)
                {
                    float t = i / (float)steps;
                    int first = terms.Count;
                    AddSample(Vector2.Lerp(uv[a], uv[b], t), 1, first);
                    AddSample(Vector2.Lerp(uv[c], uv[d], t), -1, first);
                    Vector3 normal = Vector3.Lerp(normals[a], normals[b], t).normalized;
                    float norm = 0;
                    float low = float.MaxValue, high = 0;
                    for (int k = first; k < terms.Count; k++)
                    {
                        var term = terms[k];
                        // A sub-texel strip can borrow padding from a different face. A smooth
                        // edge alone does not guarantee the contributing texels face the same way.
                        int point = points[term.index];
                        if (point < 0 || Vector3.Dot(normal, sampleNormals[offset + point]) < .5f)
                        {
                            norm = 0;
                            break;
                        }
                        norm += term.weight * term.weight;
                        // A footprint spanning deep shade and full light can transfer sunlight
                        // under a ledge. Keep the bake intact at these high-contrast samples.
                        float light = pixels[term.index].maxColorComponent;
                        low = Mathf.Min(low, light);
                        high = Mathf.Max(high, light);
                    }
                    if (high > 2.5f * low) continue;
                    // Dampen nearly coincident footprints so small differences cannot cause large corrections.
                    if (norm > 1e-5f) rows.Add((first, terms.Count, .55f / (norm + .04f)));
                }
                if (rows.Count > initial) seams++;
            }

            var weights = terms.ToArray();
            // Relax one constraint at a time. Alternate direction to avoid favouring an end
            // of an edge, and stop early for flat areas. Preserve HDR and the original alpha.
            for (int pass = 0; pass < 32; pass++)
            {
                float worst = 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[(pass & 1) == 0 ? i : rows.Count - 1 - i];
                    Color reference = pixels[weights[row.first].index];
                    float r = 0, g = 0, b = 0;
                    for (int k = row.first; k < row.end; k++)
                    {
                        var term = weights[k];
                        Color sample = pixels[term.index];
                        r += (sample.r - reference.r) * term.weight;
                        g += (sample.g - reference.g) * term.weight;
                        b += (sample.b - reference.b) * term.weight;
                    }
                    float peak = Mathf.Max(Mathf.Abs(r), Mathf.Max(Mathf.Abs(g), Mathf.Abs(b)));
                    if (peak <= 1e-5f) continue;
                    worst = Mathf.Max(worst, peak);
                    for (int k = row.first; k < row.end; k++)
                    {
                        var term = weights[k];
                        ref Color c = ref pixels[term.index];
                        float step = term.weight * row.scale;
                        c.r = Mathf.Max(0, c.r - r * step);
                        c.g = Mathf.Max(0, c.g - g * step);
                        c.b = Mathf.Max(0, c.b - b * step);
                    }
                }
                if (worst < 1e-4f) break;
            }
            return seams;

            void AddSample(Vector2 coord, float sign, int first)
            {
                float x = Mathf.Clamp(coord.x * size - .5f, 0, size - 1);
                float y = Mathf.Clamp(coord.y * size - .5f, 0, size - 1);
                int left = Mathf.Min((int)x, size - 2), bottom = Mathf.Min((int)y, size - 2);
                float u = x - left, v = y - bottom;
                int p = left + size * bottom;
                Add(p, (1 - u) * (1 - v));
                Add(p + 1, u * (1 - v));
                Add(p + size, (1 - u) * v);
                Add(p + size + 1, u * v);

                void Add(int index, float weight)
                {
                    if (weight == 0) return;
                    // Merge shared texels before computing the squared length of the row.
                    for (int k = first; k < terms.Count; k++)
                        if (terms[k].index == index)
                        {
                            terms[k] = (index, terms[k].weight + sign * weight);
                            return;
                        }
                    terms.Add((index, sign * weight));
                }
            }
        }
    }
}
