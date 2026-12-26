using System.Threading.Tasks;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    public static partial class VertexLightBake
    {
        static Light ProbeSun(VertexLightBaker baker, IList<Light> lights)
        {
            Light sun = null;
            foreach (var l in lights)
            {
                if (l.type != LightType.Directional || l.lightmapBakeType != LightmapBakeType.Mixed) continue;
                if (baker.probeSun != null && l != baker.probeSun) continue;
                if (sun != null)
                {
                    Debug.LogWarning("[Vertex Lighting] Multiple Mixed suns. Assign Probe Sun to choose which one casts shadows on moving objects.", baker);
                    return null;
                }
                sun = l;
            }
            if (sun == null && baker.probeSun != null)
                Debug.LogWarning("[Vertex Lighting] Probe Sun must be an active Mixed directional light in this scene.", baker);
            return sun;
        }

        const float FinestProbes = 1f, ProbeBudget = 2e6f; // metres apart, and how many at most

        /// <summary>A box round every mesh in the bake, with room for people on the roofs and for the fade at its edge, and how far apart probes go in it.</summary>
        public static Bounds FitProbes(IList<MeshRenderer> renderers, out float spacing)
        {
            var area = renderers[0].bounds;
            foreach (var r in renderers) area.Encapsulate(r.bounds);
            area.max += Vector3.up * 3f;
            var size = area.size;
            spacing = Mathf.Max(FinestProbes, Mathf.Pow(size.x * size.y * size.z / ProbeBudget, 1f / 3f));
            area.Expand(new Vector3(4f, 2f, 4f) * spacing);
            return area;
        }

        static async Task<VertexProbeGrid> BakeProbes(Context ctx, VertexLightBaker baker, IList<MeshRenderer> renderers, Light sun, bool preview)
        {
            var s = ctx.settings;
            var area = baker.probeBounds;
            float spacing = Mathf.Max(0.25f, baker.probeSpacing);
            if (baker.fitProbes && renderers.Count > 0) area = FitProbes(renderers, out spacing);
            if (preview) spacing *= 2;
            var origin = area.min;
            var size = Vector3Int.Max(Vector3Int.one * 2, Vector3Int.CeilToInt(area.size / spacing)) + Vector3Int.one;
            var blocks = VertexProbeGrid.Blocks(size);
            int count = checked(blocks.x * blocks.y * blocks.z);
            float angle = sun != null ? sun.shadowAngle * 0.5f * Mathf.Deg2Rad : 0;
            var packed = new VertexProbePacking();
            var block = new float4[VertexProbeGrid.BlockSize];
            int capacity = ctx.interactive ? BatchPoints * 4 : BatchPoints;
            using var values = new NativeArray<float4>(capacity, Allocator.Persistent);
            using var rays = new NativeArray<int>(capacity, Allocator.Persistent);
            var job = new ProbeJob
            {
                tracer = ctx.tracer.data, surfaces = Reflected(ctx), sky = ctx.skyTable,
                origin = origin, spacing = spacing, size = new int3(size.x, size.y, size.z),
                blocks = new int3(blocks.x, blocks.y, blocks.z),
                samples = s.skyRays, skyScale = s.skyIntensity, bounceScale = s.bounces > 0 ? s.bounceIntensity : 0,
                maxDistance = s.maxRayDistance, sunAngle = angle,
                toSun = sun != null ? -sun.transform.forward : Vector3.up,
                shadows = sun == null || sun.shadows == LightShadows.None ? 0 : angle > 0 ? s.shadowRays : 1,
                result = values, rays = rays,
            };
            int batch = capacity / VertexProbeGrid.BlockSize;
            for (int start = 0; start < count; start += batch)
            {
                if (ctx.Stop("Dynamic probes", start / (float)count)) return null;
                job.startBlock = start;
                int length = Mathf.Min(batch, count - start) * block.Length;
                await ctx.Finish(job.Schedule(length, 32));
                for (int i = 0; i < length; i += block.Length)
                {
                    NativeArray<float4>.Copy(values, i, block, 0, block.Length);
                    packed.AddBlock(block);
                }
                for (int i = 0; i < length; i++) ctx.rays += rays[i];
            }
            return packed.Finish(origin, size, spacing);
        }

        [BurstCompile]
        struct ProbeJob : IJobParallelFor
        {
            public VertexLightTracer.Data tracer;
            public SurfaceLight surfaces;
            [ReadOnly] public NativeArray<float3> sky;
            public float3 origin, toSun;
            public int3 size, blocks;
            public int samples, shadows, startBlock;
            public float spacing, maxDistance, skyScale, bounceScale, sunAngle;
            public NativeArray<float4> result;
            public NativeArray<int> rays;

            public void Execute(int i)
            {
                int b = startBlock + i / VertexProbeGrid.BlockSize;
                int3 p = 4 * new int3(b % blocks.x, b / blocks.x % blocks.y, b / (blocks.x * blocks.y))
                    + new int3(i & 3, (i >> 2) & 3, (i >> 4) & 3);
                if (math.any(p >= size))
                {
                    rays[i] = 0;
                    result[i] = new float4(0, 0, 0, -2);
                    return;
                }

                float3 point = origin + spacing * (float3)p;
                // From underground or inside a closed mesh the first upward hit is a back face.
                if (tracer.Intersect(point, new float3(0, 1, 0), maxDistance, out var top) && !top.front)
                {
                    rays[i] = 1;
                    result[i] = new float4(0, 0, 0, -1);
                    return;
                }

                // Use the same directions at neighbouring points so noise doesn't force detailed blocks.
                float3 sum = 0;
                for (int k = 0; k < samples; k++)
                {
                    var uv = VertexLightingKernels.Hammersley(k, samples);
                    float y = 2 * uv.x - 1;
                    float r = math.sqrt(math.max(0, 1 - y * y));
                    math.sincos(2 * math.PI * uv.y, out float sin, out float cos);
                    float3 d = new float3(r * cos, y, r * sin);
                    if (!tracer.Intersect(point, d, maxDistance, out var hit))
                        sum += sky[VertexLightingKernels.SkyCell(d)] * skyScale;
                    else if (hit.front && bounceScale > 0)
                        sum += surfaces.Leaving(hit, point + d * hit.distance) * bounceScale;
                }

                int visible = 0;
                for (int k = 0; k < shadows; k++)
                {
                    var d = shadows == 1 ? toSun : VertexLightingKernels.ConeDirection(toSun, sunAngle, VertexLightingKernels.Hammersley(k, shadows));
                    if (!tracer.Occluded(point, d, maxDistance)) visible++;
                }
                result[i] = new float4(sum / samples, shadows == 0 ? 1 : visible / (float)shadows);
                rays[i] = 1 + samples + shadows;
            }
        }
    }
}
