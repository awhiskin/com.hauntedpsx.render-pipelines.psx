using UnityEngine.Scripting.APIUpdating;
using System;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting
{
    /// <summary>World-space lattice of linear ambient RGB and sun visibility. A negative visibility means solid.</summary>
    [Serializable]
    [MovedFrom(true, "World", "Assembly-CSharp", null)]
    public sealed class VertexProbeGrid
    {
        [SerializeField] Vector3 origin;
        [SerializeField] Vector3Int size;
        [SerializeField] float spacing;
        // A nonnegative index selects one shared constant, a complemented index selects a 4³ block.
        [SerializeField] short[] indices;
        [SerializeField] int[] wideIndices;
        [SerializeField] ushort[] constants, details;

        public const int BlockSize = 64;
        public static Vector3Int Blocks(Vector3Int n) => new Vector3Int((n.x + 3) / 4, (n.y + 3) / 4, (n.z + 3) / 4);
        public int DetailedBlocks => details.Length / (4 * BlockSize);
        public float Spacing => spacing;
        public int Bytes => (constants.Length + details.Length + indices.Length) * 2 + wideIndices.Length * 4;
        public bool IsBaked => spacing > 0 && (indices?.Length > 0 || wideIndices?.Length > 0);

        public VertexProbeGrid(Vector3 origin, Vector3Int size, float spacing, int[] blocks, ushort[] constants, ushort[] details)
        {
            this.origin = origin;
            this.size = size;
            this.spacing = spacing;
            this.constants = constants;
            this.details = details;
            bool wide = constants.Length / 4 > 32768 || DetailedBlocks > 32768;
            indices = wide ? Array.Empty<short>() : Array.ConvertAll(blocks, i => (short)i);
            wideIndices = wide ? blocks : Array.Empty<int>();
        }

        int BlockCode(int x, int y, int z)
        {
            var n = Blocks(size);
            int block = (x >> 2) + n.x * ((y >> 2) + n.y * (z >> 2));
            return indices.Length > 0 ? indices[block] : wideIndices[block];
        }

        Vector4 Read(int code, int x, int y, int z)
        {
            var data = code >= 0 ? constants : details;
            int slot = code >= 0 ? code : (~code) * BlockSize + (x & 3) + 4 * (y & 3) + 16 * (z & 3);
            int i = 4 * slot;
            return new Vector4(Mathf.HalfToFloat(data[i]), Mathf.HalfToFloat(data[i + 1]),
                Mathf.HalfToFloat(data[i + 2]), Mathf.HalfToFloat(data[i + 3]));
        }

        /// <summary>One trilinear lookup, even across block boundaries. Fade to normal lighting over the outer cell.</summary>
        public bool Sample(Vector3 world, out Vector4 light, out float blend)
        {
            light = default;
            blend = 0;
            if (!IsBaked) return false;
            Vector3 p = (world - origin) / spacing;
            Vector3 edge = Vector3.Min(p, (Vector3)size - Vector3.one - p);
            float distance = Mathf.Min(edge.x, Mathf.Min(edge.y, edge.z));
            if (distance <= 0) return false;

            var lo = Vector3Int.FloorToInt(p);
            bool sameBlock = (lo.x & 3) != 3 && (lo.y & 3) != 3 && (lo.z & 3) != 3;
            int code = BlockCode(lo.x, lo.y, lo.z);
            if (sameBlock && code >= 0)
            {
                var v = Read(code, lo.x, lo.y, lo.z);
                if (v.w < 0) return false;
                light = v;
                blend = Mathf.Clamp01(distance);
                return true;
            }

            Vector3 t = p - (Vector3)lo;
            float total = 0;
            for (int z = 0; z <= 1; z++)
            for (int y = 0; y <= 1; y++)
            for (int x = 0; x <= 1; x++)
            {
                float weight = (x == 0 ? 1 - t.x : t.x) * (y == 0 ? 1 - t.y : t.y) * (z == 0 ? 1 - t.z : t.z);
                if (weight <= 0) continue;
                int ix = lo.x + x, iy = lo.y + y, iz = lo.z + z;
                var v = Read(sameBlock ? code : BlockCode(ix, iy, iz), ix, iy, iz);
                if (v.w < 0) continue;
                light += v * weight;
                total += weight;
            }
            if (total <= 0) return false;
            light /= total;
            blend = Mathf.Clamp01(distance);
            return true;
        }
    }
}
