using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>Consumes batches in x-fastest block order. No uncompressed scene-sized buffer.</summary>
    public sealed class VertexProbePacking
    {
        const float Tolerance = 0.02f; // absolute error per linear RGB channel, relative to white
        readonly Dictionary<ulong, int> shared = new Dictionary<ulong, int>();
        readonly List<ushort> constants = new List<ushort>(), details = new List<ushort>();
        readonly List<int> indices = new List<int>();

        static ushort Half(float v) => Mathf.FloatToHalf(Mathf.Min(v, 65504f));

        static void Append(List<ushort> output, float4 v)
        {
            output.Add(Half(v.x));
            output.Add(Half(v.y));
            output.Add(Half(v.z));
            output.Add(Half(v.w));
        }

        // w = -2 marks padding at the far edge, w = -1 is an actual invalid sample.
        public void AddBlock(float4[] samples)
        {
            float4 lo = samples[0], hi = lo;
            foreach (var v in samples)
            {
                if (v.w == -2) continue;
                lo = math.min(lo, v);
                hi = math.max(hi, v);
            }
            var mid = (lo + hi) * 0.5f;
            // Include rounding in the error check. Sun and validity must agree exactly.
            var rounded = new float3(Mathf.HalfToFloat(Half(mid.x)), Mathf.HalfToFloat(Half(mid.y)), Mathf.HalfToFloat(Half(mid.z)));
            if (lo.w == hi.w && math.cmax(math.max(hi.xyz - rounded, rounded - lo.xyz)) <= Tolerance)
            {
                ulong key = Half(mid.x) | (ulong)Half(mid.y) << 16 | (ulong)Half(mid.z) << 32 | (ulong)Half(mid.w) << 48;
                if (!shared.TryGetValue(key, out int index))
                {
                    index = shared.Count;
                    shared.Add(key, index);
                    Append(constants, mid);
                }
                indices.Add(index);
            }
            else
            {
                indices.Add(~(details.Count / (4 * VertexProbeGrid.BlockSize)));
                foreach (var v in samples) Append(details, v);
            }
        }

        public VertexProbeGrid Finish(Vector3 origin, Vector3Int size, float spacing) =>
            new VertexProbeGrid(origin, size, spacing, indices.ToArray(), constants.ToArray(), details.ToArray());
    }
}
