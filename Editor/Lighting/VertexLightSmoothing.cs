using System.Threading;
using System.Collections.Generic;
using Unity.Mathematics;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>
    /// Averages baked lighting between nearby points on the same surface. Points that are close, face the same way
    /// and lie in the same plane are neighbours; points round a corner, across a gap or on a parallel surface above
    /// are not, so contact shadows and corners keep their shape.
    /// <list type="bullet">
    /// <item>Welding (a tiny radius): points at the same spot, such as where two meshes or two faces of one meet
    /// edge to edge, get one value, so no seam shows between them.</item>
    /// <item>Smoothing (a radius of metres): evens out the random spread of sky and bounce light from point to point.</item>
    /// </list>
    /// </summary>
    public sealed class VertexLightSmoothing
    {
        /// <summary>Points this close (m) count as the same spot.</summary>
        public const float WeldDistance = 0.001f;

        /// <summary>Neighbours face within about 25° of each other.</summary>
        const float NormalCos = 0.9f;

        /// <summary>At most this many neighbours per point (spread evenly over those found) to bound time on dense meshes.</summary>
        const int MaxNeighbours = 64;

        readonly int[] _start;   // point i's neighbours are _index[_start[i] .. _start[i + 1]), itself first
        readonly int[] _index;
        readonly float[] _weight;

        VertexLightSmoothing(int[] start, int[] index, float[] weight)
        {
            _start = start;
            _index = index;
            _weight = weight;
        }

        /// <summary>
        /// Finds each point's neighbours within <paramref name="radius"/> (m). Points where
        /// <paramref name="include"/> is false (terrain) keep their own value.
        /// </summary>
        public static VertexLightSmoothing Find(float3[] positions, float3[] normals, bool[] include, float radius, CancellationToken token = default)
        {
            radius = math.max(radius, WeldDistance);
            int n = positions.Length;
            float r2 = radius * radius;
            float planeTolerance = math.max(WeldDistance, radius * 0.1f);

            var grid = new Dictionary<int3, List<int>>();
            for (int i = 0; i < n; i++)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                if (!include[i]) continue;
                var key = (int3)math.floor(positions[i] / radius);
                if (!grid.TryGetValue(key, out var list)) grid.Add(key, list = new List<int>());
                list.Add(i);
            }

            var start = new int[n + 1];
            var index = new List<int>(n * 4);
            var weight = new List<float>(n * 4);
            var found = new List<(int j, float w)>();
            for (int i = 0; i < n; i++)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                start[i] = index.Count;
                index.Add(i);
                weight.Add(1f);
                if (!include[i]) continue;

                var p = positions[i];
                var nrm = normals[i];
                var cell = (int3)math.floor(p / radius);
                found.Clear();
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue(cell + new int3(dx, dy, dz), out var list)) continue;
                    foreach (int j in list)
                    {
                        if (j == i) continue;
                        var d = positions[j] - p;
                        float d2 = math.lengthsq(d);
                        if (d2 > r2) continue;
                        if (math.dot(nrm, normals[j]) < NormalCos) continue;
                        if (math.abs(math.dot(nrm, d)) > planeTolerance) continue;
                        float x = 1f - d2 / r2;
                        found.Add((j, x * x));
                    }
                }
                float stride = math.max(1f, found.Count / (float)MaxNeighbours);
                for (float k = 0f; k < found.Count; k += stride)
                {
                    var (j, w) = found[(int)k];
                    index.Add(j);
                    weight.Add(w);
                }
            }
            start[n] = index.Count;
            return new VertexLightSmoothing(start, index.ToArray(), weight.ToArray());
        }

        /// <summary>Replaces each value with the weighted average of its neighbours' (itself included).</summary>
        public void Apply(float3[] values)
        {
            var source = (float3[])values.Clone();
            for (int i = 0; i < values.Length; i++)
            {
                float3 sum = 0f;
                float total = 0f;
                for (int k = _start[i]; k < _start[i + 1]; k++)
                {
                    sum += source[_index[k]] * _weight[k];
                    total += _weight[k];
                }
                values[i] = sum / total;
            }
        }
    }
}
