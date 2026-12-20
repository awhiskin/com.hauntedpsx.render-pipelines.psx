using Unity.Mathematics;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>
    /// The ray sampling maths for <see cref="VertexLightBake"/>'s Burst jobs, in Unity.Mathematics types.
    /// <see cref="VertexLightingMath"/> and <see cref="VertexLightingSky"/> wrap these for Vector3 callers, so there is
    /// one copy of each.
    /// </summary>
    public static class VertexLightingKernels
    {
        /// <summary>Sample <paramref name="i"/> of <paramref name="n"/> from the Hammersley set: evenly spread points in [0,1)².</summary>
        public static float2 Hammersley(int i, int n)
        {
            uint bits = (uint)i;
            bits = (bits << 16) | (bits >> 16);
            bits = ((bits & 0x55555555u) << 1) | ((bits & 0xAAAAAAAAu) >> 1);
            bits = ((bits & 0x33333333u) << 2) | ((bits & 0xCCCCCCCCu) >> 2);
            bits = ((bits & 0x0F0F0F0Fu) << 4) | ((bits & 0xF0F0F0F0u) >> 4);
            bits = ((bits & 0x00FF00FFu) << 8) | ((bits & 0xFF00FF00u) >> 8);
            return new float2((i + 0.5f) / n, bits * 2.3283064365386963e-10f);
        }

        /// <summary>Two repeatable pseudo-random numbers in [0,1) for <paramref name="seed"/>.</summary>
        public static float2 Hash2(int seed)
        {
            uint a = Pcg((uint)seed);
            uint b = Pcg(a);
            return new float2((a >> 8) * (1f / 16777216f), (b >> 8) * (1f / 16777216f));
        }

        static uint Pcg(uint v)
        {
            uint state = v * 747796405u + 2891336453u;
            uint word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
            return (word >> 22) ^ word;
        }

        /// <summary>Shifts a sample by <paramref name="offset"/>, wrapping into [0,1)², so each point gets its own copy of the set.</summary>
        public static float2 Shift(float2 sample, float2 offset) => math.frac(sample + offset);

        /// <summary>A direction around +Z with cosine-weighted spread, from a sample in [0,1)².</summary>
        public static float3 CosineHemisphere(float2 s)
        {
            float r = math.sqrt(s.x);
            float phi = 2f * math.PI * s.y;
            return new float3(r * math.cos(phi), r * math.sin(phi), math.sqrt(math.max(0f, 1f - s.x)));
        }

        /// <summary>Two unit vectors at right angles to unit <paramref name="n"/> and each other (Duff et al. 2017).</summary>
        public static void Frame(float3 n, out float3 t, out float3 b)
        {
            float sign = n.z >= 0f ? 1f : -1f;
            float a = -1f / (sign + n.z);
            float c = n.x * n.y * a;
            t = new float3(1f + sign * n.x * n.x * a, sign * c, -sign * n.x);
            b = new float3(c, sign + n.y * n.y * a, -n.y);
        }

        /// <summary>Turns <paramref name="local"/> (about +Z) to point about unit <paramref name="n"/>.</summary>
        public static float3 AroundNormal(float3 local, float3 n)
        {
            Frame(n, out var t, out var b);
            return t * local.x + b * local.y + n * local.z;
        }

        /// <summary>
        /// A direction in a cone of half-angle <paramref name="halfAngle"/> (radians) around unit <paramref name="axis"/>,
        /// spread evenly over it as the sample covers [0,1)²: s.x = 0 is the axis, s.x = 1 the rim.
        /// </summary>
        public static float3 ConeDirection(float3 axis, float halfAngle, float2 s)
        {
            float cosT = 1f - s.x * (1f - math.cos(halfAngle));
            float sinT = math.sqrt(math.max(0f, 1f - cosT * cosT));
            float phi = 2f * math.PI * s.y;
            return AroundNormal(new float3(sinT * math.cos(phi), sinT * math.sin(phi), cosT), axis);
        }

        /// <summary>A point on a disc of radius 1 facing unit <paramref name="axis"/>, as an offset from its centre: s.x = 0 is the centre, s.x = 1 the rim.</summary>
        public static float3 DiscOffset(float3 axis, float2 s)
        {
            float r = math.sqrt(s.x);
            float phi = 2f * math.PI * s.y;
            return AroundNormal(new float3(r * math.cos(phi), r * math.sin(phi), 0f), axis);
        }

        /// <summary>The cell of <see cref="VertexLightingSky"/>'s table a unit direction falls in.</summary>
        public static int SkyCell(float3 d)
        {
            const int width = VertexLightingSky.Width, height = VertexLightingSky.Height;
            float theta = math.acos(math.clamp(d.y, -1f, 1f));
            float phi = math.atan2(d.z, d.x);
            int y = math.clamp((int)(theta / math.PI * height), 0, height - 1);
            int x = math.clamp((int)((phi / (2f * math.PI) + 0.5f) * width), 0, width - 1);
            return y * width + x;
        }
    }
}
