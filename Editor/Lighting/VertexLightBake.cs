using System;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>
    /// Works out the lighting at every vertex of the meshes under a <see cref="VertexLightBaker"/>:
    /// <list type="number">
    /// <item>Direct light from each Baked or Mixed light, with shadow rays (several, spread over the light's baked
    /// shadow angle or radius, for soft edges; a few probes first, and the rest only where they disagree).</item>
    /// <item>Sky light: cosine-spread rays over the hemisphere; those that get away pick up the sky's light in their
    /// direction (see <see cref="VertexLightingSky"/>).</item>
    /// <item>Bounces: more such rays pick up the light found at what they hit in the pass before, times that
    /// surface's colour (its texture's average). Bounce light is soft, so these use fewer rays.</item>
    /// </list>
    /// Terrain in the scene is lit too, at points spaced over it, and casts shadows and bounces light. Rays are traced
    /// by <see cref="VertexLightTracer"/> in Burst jobs on all cores. Results are linear lighting;
    /// <see cref="VertexLightBakeAssets"/> writes them out.
    /// </summary>
    public static partial class VertexLightBake
    {
        internal static T[] FindAll<T>(FindObjectsInactive inactive = FindObjectsInactive.Exclude) where T : Object
        {
#if UNITY_6000_4_OR_NEWER
            return Object.FindObjectsByType<T>(inactive);
#else
            return Object.FindObjectsByType<T>(inactive, FindObjectsSortMode.None);
#endif
        }

        public sealed class MeshLighting
        {
            public MeshRenderer renderer;
            public Mesh source;
            public Color[] lighting; // linear, one per vertex or one per lightmap texel
            public int lightmapSize; // zero for vertex colours
            public bool cut;         // source is a grid-cut copy of a ProBuilder mesh made for this bake (not an asset yet)
        }

        public sealed class TerrainLighting
        {
            public Terrain terrain;
            public int size;         // samples per side, at texel centres: sample (x, z) sits at uv ((x + 0.5) / size, (z + 0.5) / size)
            public Color[] lighting; // linear, row by row from the terrain's -z edge
        }

        public sealed class Result
        {
            public readonly List<MeshLighting> meshes = new List<MeshLighting>();
            public readonly List<TerrainLighting> terrains = new List<TerrainLighting>();
            public VertexProbeGrid probes;
            public Light probeSun;
            public int vertices;     // all lit points, terrain included
            public long rays;
            public double seconds;
            public int stitchedEdges;
            public double stitchSeconds;
            public string skySource;
            public bool preview;
            public bool burst;       // the ray jobs ran Burst-compiled, not as plain C#
            public string timings;   // seconds per stage
            public float lightmapDensity; // samples per metre the lightmaps were made at; zero for vertex colours
            public long lightmapTexels;   // all mesh lightmaps together
        }

        /// <summary>The baker's settings for one bake: as set, or cut down for a quick preview.</summary>
        public struct Settings
        {
            public int skyRays, bounceRays, shadowRays, bounces;
            public float skyIntensity, bounceIntensity, rayBias, maxRayDistance, terrainSampleSpacing;
            public float texelsPerMetre; // zero for vertex colours; the budget may lower it before the meshes are read
            public bool stitchLightmapSeams;
            public float lightmapBudget; // most lightmap texels; zero: no limit
            public float proBuilderGrid; // 0: ProBuilder meshes aren't cut
            public float smoothing;      // radius (m) sky and bounce light are averaged over; 0: only seams are welded

            public static Settings Of(VertexLightBaker b, bool preview)
            {
                var s = new Settings
                {
                    skyRays = Mathf.Max(1, b.skyRays), bounceRays = Mathf.Max(1, b.bounceRays), shadowRays = Mathf.Max(1, b.shadowRays),
                    bounces = Mathf.Clamp(b.bounces, 0, 4), skyIntensity = b.skyIntensity, bounceIntensity = b.bounceIntensity,
                    rayBias = b.rayBias, maxRayDistance = b.maxRayDistance, terrainSampleSpacing = Mathf.Max(0.1f, b.terrainSampleSpacing),
                    texelsPerMetre = b.bakeLightmaps ? Mathf.Clamp(b.texelsPerMetre, 1f, 8f) : 0f,
                    stitchLightmapSeams = b.bakeLightmaps && b.stitchLightmapSeams,
                    lightmapBudget = Mathf.Max(0f, b.lightmapBudget) * 1e6f,
                    proBuilderGrid = b.proBuilderGridSize > 0f ? Mathf.Max(0.25f, b.proBuilderGridSize) : 0f,
                    smoothing = Mathf.Max(0f, b.indirectSmoothing),
                };
                if (preview)
                {
                    // About a tenth of the work: a quarter of the rays, hard shadows, one bounce, a quarter of the terrain points.
                    s.skyRays = Mathf.Min(s.skyRays, Mathf.Max(8, s.skyRays / 4));
                    s.bounceRays = Mathf.Min(s.bounceRays, Mathf.Max(4, s.bounceRays / 4));
                    s.shadowRays = 1;
                    s.bounces = Mathf.Min(s.bounces, 1);
                    s.terrainSampleSpacing *= 2f;
                    s.proBuilderGrid *= 2f;
                    s.texelsPerMetre *= 0.5f;
                    s.lightmapBudget *= 0.25f;
                }
                return s;
            }
        }

        /// <summary>Reports a stage and how far through it the bake is; return true to cancel.</summary>
        public delegate bool Progress(string stage, float fraction);

        /// <summary>Points per job between progress reports.</summary>
        const int BatchPoints = 8192;

        /// <summary>Shadow rays per point and light above which a few probes go first (see <see cref="ShadowJob"/>).</summary>
        const int ShadowProbes = 5;

        sealed class Surface
        {
            public MeshRenderer renderer;   // a mesh, or null for terrain
            public Mesh source;
            public bool cut;                // source is a grid-cut copy made for this bake
            public LightmapLayout map;
            public Terrain terrain;
            public int layer;
            public int offset, count;       // range in the flat point arrays
            public int firstTriangle, triangleCount; // its range of tracer triangles
            public int[] triangles;         // all receiver triangles in world winding
            public int[] casterOffsets;     // optional tracer triangle -> first receiver index
            public Color[] triangleAlbedo;  // mesh: linear

            public Vector3 origin, size;    // terrain: grid of gridSize² points over its area
            public int gridSize;
            public Color[] sampleAlbedo;    // terrain, linear, one per point
        }

        public struct TerrainGrid
        {
            public float3 origin, size;
            public int gridSize, offset;
        }

        sealed class Context : IDisposable
        {
            public Settings settings;
            public Progress progress;
            public bool interactive;
            public CancellationToken token;

            // Unity scene reads, scheduling and disposal stay on the editor thread. Only
            // numerical work on captured data may be handed to a background thread.
            public Task Work(Action action)
            {
                token.ThrowIfCancellationRequested();
                if (interactive) return Task.Run(action, token);
                action();
                return Task.CompletedTask;
            }

            public async Task Finish(JobHandle handle)
            {
                // Cancellation must never dispose a buffer while a job still owns it.
                if (interactive)
                {
                    JobHandle.ScheduleBatchedJobs();
                    while (!handle.IsCompleted) await Task.Delay(5);
                }
                handle.Complete();
                token.ThrowIfCancellationRequested();
            }

            public bool Stop(string stage, float fraction)
            {
                token.ThrowIfCancellationRequested();
                return cancelled |= progress != null && progress(stage, fraction);
            }

            public readonly VertexLightTracer tracer = new VertexLightTracer();
            public readonly List<Surface> surfaces = new List<Surface>();
            public readonly Dictionary<Texture, Color> textureAverages = new Dictionary<Texture, Color>();
            public readonly List<Vector3> positionList = new List<Vector3>();
            public readonly List<Vector3> normalList = new List<Vector3>();

            // For the jobs: per point, per tracer triangle, per terrain.
            public NativeArray<float3> positions, normals, pointAlbedo;
            public NativeArray<float3> direct, sky, bounce, previous;
            public NativeArray<int3> triangleVertices;   // mesh triangles: the points at their corners
            public NativeArray<float3> triangleAlbedo;   // mesh triangles: their colour
            public NativeArray<int> triangleTerrain;     // index into terrains, or -1 for a mesh triangle
            public NativeArray<TerrainGrid> terrains;
            public NativeArray<float3> skyTable;
            public NativeArray<LightmapTriangle> mappedTriangles;
            public NativeArray<int> texelPoints;
            public readonly List<Mesh> copies = new List<Mesh>();

            public VertexLightSmoothing weld, smooth; // mesh points at the same spot; and within the smoothing radius
            public readonly Dictionary<MeshRenderer, float> areas = new Dictionary<MeshRenderer, float>(); // world m², lightmaps only

            public string skySource;
            public long rays;
            public bool cancelled;
            public readonly System.Text.StringBuilder timings = new System.Text.StringBuilder();
            readonly Stopwatch _stage = Stopwatch.StartNew();

            /// <summary>Notes the time since the last call against <paramref name="name"/>.</summary>
            public void Lap(string name)
            {
                if (timings.Length > 0) timings.Append(", ");
                timings.Append(name).Append(' ').Append(_stage.Elapsed.TotalSeconds.ToString("F1")).Append('s');
                _stage.Restart();
            }

            public void Dispose()
            {
                foreach (var copy in copies) Object.DestroyImmediate(copy);
                if (mappedTriangles.IsCreated) mappedTriangles.Dispose();
                if (texelPoints.IsCreated) texelPoints.Dispose();
                tracer.Dispose();
                foreach (var a in new[] { positions, normals, pointAlbedo, direct, sky, bounce, previous, triangleAlbedo, skyTable })
                    if (a.IsCreated) a.Dispose();
                if (triangleVertices.IsCreated) triangleVertices.Dispose();
                if (triangleTerrain.IsCreated) triangleTerrain.Dispose();
                if (terrains.IsCreated) terrains.Dispose();
            }
        }

        /// <summary>
        /// Lights every mesh under <paramref name="baker"/>, and terrains. <paramref name="lights"/> defaults to the
        /// enabled Baked and Mixed lights in its scene, <paramref name="terrains"/> to the enabled terrains in its scene.
        /// <paramref name="preview"/> cuts the work to about a tenth for a quick look. Returns null if cancelled.
        /// </summary>
        public static Result Compute(VertexLightBaker baker, Progress progress = null, IList<Light> lights = null, IList<Terrain> terrains = null, bool preview = false)
            => ComputeCore(baker, progress, lights, terrains, preview, false, default).GetAwaiter().GetResult();

        internal static async Task<Result> ComputeCore(VertexLightBaker baker, Progress progress, IList<Light> lights,
            IList<Terrain> terrains, bool preview, bool interactive, CancellationToken token)
        {
            var clock = Stopwatch.StartNew();
            using var ctx = new Context { settings = Settings.Of(baker, preview), progress = progress,
                interactive = interactive, token = token };
            var slice = Stopwatch.StartNew();
            if (ctx.Stop("Reading scene geometry", 0)) return null;

            var renderers = new List<MeshRenderer>();
            foreach (var r in baker.GetComponentsInChildren<MeshRenderer>())
            {
                // A ProBuilder mesh drawn by its baked copy has its own renderer off; light the mesh, not the copy.
                if (r.TryGetComponent<VertexLitProxy>(out _)) continue;
                if (r.enabled || (r.TryGetComponent<VertexLitMesh>(out var lit) && (lit.proxy != null || lit.merged))) renderers.Add(r);
            }
            if (ctx.settings.texelsPerMetre > 0f) FitLightmapBudget(ctx, renderers);
            foreach (var r in renderers)
            {
                await AddMesh(ctx, r);
                if (interactive && slice.ElapsedMilliseconds >= 12)
                {
                    await Task.Yield();
                    token.ThrowIfCancellationRequested();
                    slice.Restart();
                }
            }
            if (terrains == null)
            {
                terrains = new List<Terrain>();
                foreach (var t in FindAll<Terrain>())
                    if (t.enabled && t.gameObject.scene == baker.gameObject.scene) terrains.Add(t);
            }
            foreach (var t in terrains)
                if (t != null && t.terrainData != null) await AddTerrain(ctx, t);
            ctx.Lap("scene");

            if (ctx.Stop("Building ray tracing structure", 0)) return null;
            await ctx.Work(() => ctx.tracer.Build(token));
            ctx.Lap("tracer build");
            if (ctx.Stop("Integrating sky and preparing surface samples", 0)) return null;
            var integrateSky = VertexLightingSky.Capture(baker, out ctx.skySource, token);
            await ctx.Work(() => Flatten(ctx, integrateSky()));
            if (ctx.Stop("Finding smoothing neighbours", 0)) return null;
            await FindNeighbours(ctx);
            ctx.Lap("prepare");

            lights ??= SceneLights(baker.gameObject.scene);
            var liveSun = baker.liveSun ? ProbeSun(baker, lights) : null;
            float3[] sunlight = null;
            for (int i = 0; i < lights.Count && !ctx.cancelled; i++)
            {
                var before = lights[i] == liveSun ? ctx.direct.ToArray() : null;
                await DirectLight(ctx, lights[i], i);
                if (before == null) continue;
                sunlight = ctx.direct.ToArray();
                for (int k = 0; k < sunlight.Length; k++) sunlight[k] -= before[k];
            }
            if (ctx.cancelled) return null;
            await ctx.Work(() => Smooth(ctx.direct, ctx.weld)); // seams only: sunlight and shadow edges stay sharp
            if (sunlight != null) await ctx.Work(() => ctx.weld.Apply(sunlight)); // it's taken off again at the end
            ctx.Lap("shadows");

            if (!ctx.cancelled) await SkyLight(ctx);
            ctx.Lap("sky");
            // Gathering reflected light at a probe counts as the final bounce.
            VertexProbeGrid probes = null;
            Light probeSun = null;
            for (int pass = 1; pass < ctx.settings.bounces && !ctx.cancelled; pass++)
            {
                await Bounce(ctx, pass);
                ctx.Lap($"bounce {pass}");
            }
            token.ThrowIfCancellationRequested();
            if (!ctx.cancelled && baker.bakeProbes)
            {
                probeSun = ProbeSun(baker, lights);
                probes = await BakeProbes(ctx, baker, renderers, probeSun, preview);
                ctx.Lap("probes");
            }
            if (ctx.settings.bounces > 0 && !ctx.cancelled)
            {
                int pass = ctx.settings.bounces;
                await Bounce(ctx, pass);
                ctx.Lap($"bounce {pass}");
            }

            if (sunlight != null && !ctx.cancelled) await ctx.Work(() => LeaveOut(ctx, sunlight));
            if (ctx.Stop("Preparing baked textures and streams", 0)) return null;

            var result = new Result
            {
                probes = probes, probeSun = probeSun,
                vertices = ctx.positions.Length, rays = ctx.rays, skySource = ctx.skySource, preview = preview,
                burst = RunsBurst(), timings = ctx.timings.ToString(), lightmapDensity = ctx.settings.texelsPerMetre,
            };
            await ctx.Work(() => CollectLighting(ctx, result));
            token.ThrowIfCancellationRequested();
            ctx.copies.Clear(); // ownership passes to the result
            result.seconds = clock.Elapsed.TotalSeconds;
            return result;
        }

        /// <summary>Takes the sun's own light off again. Everything has already reflected it. The ground's soft light is then blurred over some 8 m.</summary>
        static void LeaveOut(Context ctx, float3[] sunlight)
        {
            const int reach = 4;
            foreach (var s in ctx.surfaces)
            {
                for (int i = s.offset; i < s.offset + s.count; i++) ctx.previous[i] = math.max(0, ctx.previous[i] - sunlight[i]);
                if (!ReferenceEquals(s.renderer, null)) continue;
                int n = s.gridSize;
                var from = new float3[s.count];
                var open = new float[s.count]; // hardly any of what's under a floor, or it would darken the ground outside
                for (int i = 0; i < s.count; i++)
                {
                    from[i] = ctx.previous[s.offset + i];
                    open[i] = math.csum(ctx.sky[s.offset + i]) > 0.02f ? 1f : 0.02f;
                }
                for (int turn = 0; turn < 2; turn++)
                {
                    var read = from;
                    var to = new float3[s.count];
                    int step = turn == 0 ? 1 : n;
                    Parallel.For(0, n, y =>
                    {
                        for (int x = 0; x < n; x++)
                        {
                            int i = y * n + x, along = turn == 0 ? x : y;
                            float3 sum = 0;
                            float all = 0;
                            for (int k = math.max(-reach, -along); k <= math.min(reach, n - 1 - along); k++)
                            {
                                float w = math.exp(-k * k / 5f) * open[i + k * step];
                                sum += read[i + k * step] * w;
                                all += w;
                            }
                            to[i] = sum / all;
                        }
                    });
                    from = to;
                }
                for (int i = 0; i < s.count; i++) ctx.previous[s.offset + i] = from[i];
            }
        }

        static void CollectLighting(Context ctx, Result result)
        {
            foreach (var s in ctx.surfaces)
            {
                var lighting = new Color[s.count];
                for (int i = 0; i < s.count; i++)
                {
                    var c = ctx.previous[s.offset + i];
                    lighting[i] = new Color(c.x, c.y, c.z, 1f);
                }
                if (s.map != null)
                {
                    var map = s.map;
                    result.lightmapTexels += (long)map.size * map.size;
                    lighting = map.Expand(lighting);
                    if (ctx.settings.stitchLightmapSeams)
                    {
                        long start = Stopwatch.GetTimestamp();
                        result.stitchedEdges += LightmapStitching.Apply(map.vertices, map.normals, s.triangles,
                            map.uv, map.size, lighting, map.points, ctx.normalList, s.offset);
                        result.stitchSeconds += (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
                    }
                }
                if (!ReferenceEquals(s.renderer, null))
                    result.meshes.Add(new MeshLighting { renderer = s.renderer, source = s.source, lighting = lighting, lightmapSize = s.map?.size ?? 0, cut = s.cut });
                else
                    result.terrains.Add(new TerrainLighting { terrain = s.terrain, size = s.gridSize, lighting = lighting });
            }
        }

        /// <summary>The enabled Baked and Mixed lights in <paramref name="scene"/>.</summary>
        public static List<Light> SceneLights(UnityEngine.SceneManagement.Scene scene)
        {
            var list = new List<Light>();
            foreach (var l in FindAll<Light>())
                if (l.enabled && l.gameObject.scene == scene && l.lightmapBakeType != LightmapBakeType.Realtime && l.intensity > 0f &&
                    (l.type == LightType.Directional || l.type == LightType.Point || l.type == LightType.Spot))
                    list.Add(l);
            return list;
        }

        // ---------------------------------------------------------------- scene setup

        static Vector3[] ReadVertices(Mesh.MeshData raw, bool normals)
        {
            if (normals && !raw.HasVertexAttribute(VertexAttribute.Normal)) return Array.Empty<Vector3>();
            using var buffer = new NativeArray<Vector3>(raw.vertexCount, Allocator.Temp);
            if (normals) raw.GetNormals(buffer);
            else raw.GetVertices(buffer);
            return buffer.ToArray();
        }

        static bool[] ExcludedCorners(MeshRenderer renderer, Mesh.MeshData raw)
        {
            if (!renderer.TryGetComponent<BakeShadowExclusion>(out var exclusion) || !exclusion.enabled) return null;
            bool useMask = exclusion.selection == BakeShadowExclusion.Selection.UV3Mask;
            if (!raw.HasVertexAttribute(useMask ? VertexAttribute.TexCoord2 : VertexAttribute.TexCoord0))
            {
                Debug.LogWarning($"[Vertex Lighting] No {(useMask ? "UV3" : "UV0")} on '{renderer.name}'. Ignoring shadow exclusion.", renderer);
                return null;
            }
            using var uv = new NativeArray<Vector2>(raw.vertexCount, Allocator.Temp);
            raw.GetUVs(useMask ? 2 : 0, uv);
            var excluded = new bool[raw.vertexCount];
            for (int i = 0; i < excluded.Length; i++) excluded[i] = exclusion.Contains(uv[i]);
            return excluded;
        }

        static async Task AddMesh(Context ctx, MeshRenderer renderer)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            var mesh = SourceMesh(renderer);
            if (mesh == null) return;
            // ProBuilder meshes are lit on a copy cut along the world grid; the bake draws it in their place.
            bool mapped = ctx.settings.texelsPerMetre > 0;
            // ProBuilder is optional. Avoid a package or assembly dependency for imported meshes.
            bool cut = !mapped && ctx.settings.proBuilderGrid > 0f && filter.sharedMesh != null &&
                       renderer.GetComponent("ProBuilderMesh") != null;
            if (cut) mesh = VertexLightGridCut.Cut(filter.sharedMesh, renderer.transform.localToWorldMatrix, ctx.settings.proBuilderGrid);

            if (mapped) mesh = Object.Instantiate(mesh);
            if (mapped || cut) ctx.copies.Add(mesh);
            int mapSize = mapped ? Unwrap(mesh, LightmapSize(ctx.areas.TryGetValue(renderer, out float area) ? area
                : WorldArea(mesh, renderer.transform.localToWorldMatrix), ctx.settings.texelsPerMetre)) : 0;

            using var snapshot = UnityEditor.MeshUtility.AcquireReadOnlyMeshData(mesh);
            var raw = snapshot[0];
            var vertices = ReadVertices(raw, false);
            var normals = ReadVertices(raw, true);
            if (vertices.Length != mesh.vertexCount || vertices.Length == 0)
            {
                Debug.LogWarning($"[Vertex Lighting] Can't read the vertices of '{mesh.name}' on '{renderer.name}'; skipped. Turn on Read/Write in its import settings.", renderer);
                return;
            }
            if (normals.Length != vertices.Length)
            {
                Debug.LogWarning($"[Vertex Lighting] '{mesh.name}' on '{renderer.name}' has no normals; skipped.", renderer);
                return;
            }

            var toWorld = renderer.transform.localToWorldMatrix;
            var normalToWorld = toWorld.inverse.transpose;
            bool mirrored = toWorld.determinant < 0f;

            var s = new Surface
            {
                renderer = renderer, source = mesh, cut = cut, layer = renderer.gameObject.layer,
                offset = ctx.positionList.Count, count = vertices.Length, firstTriangle = ctx.tracer.TriangleCount,
            };
            var world = new Vector3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                world[i] = toWorld.MultiplyPoint3x4(vertices[i]);
                var nw = normalToWorld.MultiplyVector(normals[i]);
                normals[i] = nw.sqrMagnitude > 1e-12f ? nw.normalized : Vector3.up;
                if (!mapped)
                {
                    ctx.positionList.Add(world[i]);
                    ctx.normalList.Add(normals[i]);
                }
            }

            var triangles = new List<int>();
            var albedo = new List<Color>();
            var materials = renderer.sharedMaterials;
            var excluded = ExcludedCorners(renderer, raw);
            var casterOffsets = excluded == null ? null : new List<int>();
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                using var idx = new NativeArray<int>(raw.GetSubMesh(sub).indexCount, Allocator.Temp);
                raw.GetIndices(idx, sub);
                var material = materials.Length > 0 ? materials[Mathf.Min(sub, materials.Length - 1)] : null;
                var a = MaterialAlbedo(ctx, material);
                // Explicit opt-in for UV0 atlases. Exclusions still take priority.
                float threshold = material && material.HasProperty("_BakeCutoff") ? material.GetFloat("_BakeCutoff") : 0;
                var atlas = threshold > 0 && material.HasProperty("_MainTex") &&
                    raw.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0) ? material.GetTexture("_MainTex") : null;
                using var coords = atlas ? new NativeArray<Vector2>(raw.vertexCount, Allocator.Temp) : default;
                var cutout = atlas ? ctx.tracer.Atlas(atlas, threshold) : default;
                if (atlas) raw.GetUVs(0, coords);
                for (int t = 0; t + 2 < idx.Length; t += 3)
                {
                    // A mirrored transform turns the winding inside out; swap two corners so faces still point out.
                    int i0 = idx[t], i1 = mirrored ? idx[t + 2] : idx[t + 1], i2 = mirrored ? idx[t + 1] : idx[t + 2];
                    triangles.Add(i0);
                    triangles.Add(i1);
                    triangles.Add(i2);
                    // Rasterize every receiver into UV2. Only casters go into the
                    // ray hierarchy, including its hit-to-bounce lookup below.
                    if (excluded != null && excluded[i0] && excluded[i1] && excluded[i2]) continue;
                    casterOffsets?.Add(triangles.Count - 3);
                    albedo.Add(a);
                    ctx.tracer.AddTriangle(world[i0], world[i1], world[i2]);
                    if (atlas) ctx.tracer.MaskLastTriangle(cutout, coords[i0], coords[i1], coords[i2]);
                }
            }
            s.triangles = triangles.ToArray();
            s.casterOffsets = casterOffsets?.ToArray();
            s.triangleAlbedo = albedo.ToArray();
            s.triangleCount = s.triangleAlbedo.Length;
            if (mapped)
            {
                var uv = new Vector2[raw.vertexCount];
                using (var channel = new NativeArray<Vector2>(uv.Length, Allocator.Temp))
                {
                    raw.GetUVs(1, channel);
                    channel.CopyTo(uv);
                }
                s.map = new LightmapLayout(mapSize, uv);
                if (ctx.settings.stitchLightmapSeams)
                {
                    s.map.vertices = vertices;
                    s.map.normals = normals;
                }
                if (ctx.interactive && mapSize >= 256)
                    await ctx.Work(() => s.map.Rasterize(ctx, s, world, normals));
                else
                    s.map.Rasterize(ctx, s, world, normals);
                s.count = ctx.positionList.Count - s.offset;
            }
            ctx.surfaces.Add(s);
        }

        static async Task AddTerrain(Context ctx, Terrain terrain)
        {
            var data = terrain.terrainData;
            var size = data.size;
            int grid = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(size.x, size.z) / ctx.settings.terrainSampleSpacing), 2, 2048);
            var origin = terrain.transform.position; // world corner (GetPosition() gives it relative to the parent)
            var s = new Surface
            {
                terrain = terrain, layer = terrain.gameObject.layer, offset = ctx.positionList.Count, count = grid * grid,
                origin = origin, size = size, gridSize = grid, firstTriangle = ctx.tracer.TriangleCount,
            };

            // Colour of each ground texture, weighted by the splat map at each point.
            var layers = data.terrainLayers;
            var layerAlbedo = new Color[layers.Length];
            for (int l = 0; l < layers.Length; l++)
                layerAlbedo[l] = layers[l] != null && layers[l].diffuseTexture != null
                    ? TextureAverage(ctx, layers[l].diffuseTexture) * new Color(layers[l].diffuseRemapMax.x, layers[l].diffuseRemapMax.y, layers[l].diffuseRemapMax.z).linear
                    : new Color(0.5f, 0.5f, 0.5f);
            int res = data.alphamapResolution;
            var splat = layers.Length > 0 ? data.GetAlphamaps(0, 0, res, res) : null;

            // The ground's shape for rays: two triangles per heightmap cell, facing up, split from (x, z + 1) to (x + 1, z).
            int hr = data.heightmapResolution;
            var heights = data.GetHeights(0, 0, hr, hr); // [z, x], 0..1 of size.y
            Vector3 Corner(int x, int z) => origin + new Vector3(x / (float)(hr - 1) * size.x, heights[z, x] * size.y, z / (float)(hr - 1) * size.z);

            s.sampleAlbedo = new Color[grid * grid];
            for (int z = 0; z < grid; z++)
            for (int x = 0; x < grid; x++)
            {
                if (ctx.interactive && (z * grid + x) % 32768 == 0)
                {
                    if (ctx.Stop("Reading terrain", z / (float)grid)) return;
                    await Task.Yield();
                    ctx.token.ThrowIfCancellationRequested();
                }
                float u = (x + 0.5f) / grid, v = (z + 0.5f) / grid; // texel centres of the terrain's lighting texture
                // Height on those same triangles, not Unity's smoothed height: a point even a little under the traced
                // surface has every ray blocked by the ground and bakes black.
                float height = TriangulatedHeight(heights, hr, u, v) * size.y;
                ctx.positionList.Add(origin + new Vector3(u * size.x, height, v * size.z));
                ctx.normalList.Add(data.GetInterpolatedNormal(u, v).normalized);
                var a = new Color(0.5f, 0.5f, 0.5f, 1f);
                if (splat != null)
                {
                    a = Color.black;
                    int sx = Mathf.Clamp(Mathf.RoundToInt(u * (res - 1)), 0, res - 1);
                    int sz = Mathf.Clamp(Mathf.RoundToInt(v * (res - 1)), 0, res - 1);
                    for (int l = 0; l < layers.Length; l++)
                        a += layerAlbedo[l] * splat[sz, sx, l];
                }
                s.sampleAlbedo[z * grid + x] = a;
            }

            await ctx.Work(() =>
            {
                for (int z = 0; z < hr - 1; z++)
                for (int x = 0; x < hr - 1; x++)
                {
                    Vector3 p00 = Corner(x, z), p10 = Corner(x + 1, z), p01 = Corner(x, z + 1), p11 = Corner(x + 1, z + 1);
                    ctx.tracer.AddTriangle(p00, p01, p10);
                    ctx.tracer.AddTriangle(p10, p01, p11);
                }
            });
            s.triangleCount = ctx.tracer.TriangleCount - s.firstTriangle;

            ctx.surfaces.Add(s);
        }

        /// <summary>
        /// Height (0..1) at (<paramref name="u"/>, <paramref name="v"/>) on the triangles AddTerrain gives the tracer:
        /// each heightmap cell split along its diagonal from (x, z + 1) to (x + 1, z).
        /// </summary>
        static float TriangulatedHeight(float[,] heights, int resolution, float u, float v)
        {
            float fx = Mathf.Clamp(u * (resolution - 1), 0f, resolution - 1), fz = Mathf.Clamp(v * (resolution - 1), 0f, resolution - 1);
            int x = Mathf.Min((int)fx, resolution - 2), z = Mathf.Min((int)fz, resolution - 2);
            float a = fx - x, b = fz - z;
            float h00 = heights[z, x], h10 = heights[z, x + 1], h01 = heights[z + 1, x], h11 = heights[z + 1, x + 1];
            return a + b <= 1f
                ? h00 + a * (h10 - h00) + b * (h01 - h00)
                : h11 + (1f - a) * (h01 - h11) + (1f - b) * (h10 - h11);
        }

        /// <summary>Copies the scene's points, triangles, terrains and sky into the native arrays the jobs read.</summary>
        static void Flatten(Context ctx, Color[] skyTable)
        {
            int n = ctx.positionList.Count;
            ctx.positions = new NativeArray<float3>(n, Allocator.Persistent);
            ctx.normals = new NativeArray<float3>(n, Allocator.Persistent);
            ctx.pointAlbedo = new NativeArray<float3>(n, Allocator.Persistent);
            for (int i = 0; i < n; i++)
            {
                ctx.positions[i] = ctx.positionList[i];
                ctx.normals[i] = ctx.normalList[i];
            }
            ctx.direct = new NativeArray<float3>(n, Allocator.Persistent);
            ctx.sky = new NativeArray<float3>(n, Allocator.Persistent);
            ctx.bounce = new NativeArray<float3>(n, Allocator.Persistent);
            ctx.previous = new NativeArray<float3>(n, Allocator.Persistent);

            int triangleCount = ctx.tracer.TriangleCount;
            ctx.triangleVertices = new NativeArray<int3>(triangleCount, Allocator.Persistent);
            ctx.triangleAlbedo = new NativeArray<float3>(triangleCount, Allocator.Persistent);
            ctx.triangleTerrain = new NativeArray<int>(triangleCount, Allocator.Persistent);
            var grids = new List<TerrainGrid>();
            var mapped = new List<LightmapTriangle>();
            var texels = new List<int>();
            foreach (var s in ctx.surfaces)
            {
                if (!ReferenceEquals(s.renderer, null))
                {
                    int start = texels.Count;
                    if (s.map != null)
                        foreach (int point in s.map.points) texels.Add(point < 0 ? -1 : s.offset + point);
                    for (int t = 0; t < s.triangleCount; t++)
                    {
                        int k = s.firstTriangle + t;
                        int first = s.casterOffsets == null ? t * 3 : s.casterOffsets[t];
                        int a = s.triangles[first], b = s.triangles[first + 1], d = s.triangles[first + 2];
                        if (s.map == null)
                            ctx.triangleVertices[k] = s.offset + new int3(a, b, d);
                        else
                        {
                            // Negative first index selects a UV lookup instead of three vertex samples.
                            ctx.triangleVertices[k] = new int3(~mapped.Count, 0, 0);
                            mapped.Add(new LightmapTriangle(s.map, start, a, b, d));
                        }
                        var c = s.triangleAlbedo[t];
                        ctx.triangleAlbedo[k] = new float3(c.r, c.g, c.b);
                        ctx.triangleTerrain[k] = -1;
                    }
                }
                else
                {
                    for (int t = 0; t < s.triangleCount; t++)
                        ctx.triangleTerrain[s.firstTriangle + t] = grids.Count;
                    for (int i = 0; i < s.count; i++)
                    {
                        var c = s.sampleAlbedo[i];
                        ctx.pointAlbedo[s.offset + i] = new float3(c.r, c.g, c.b);
                    }
                    grids.Add(new TerrainGrid { origin = s.origin, size = s.size, gridSize = s.gridSize, offset = s.offset });
                }
            }
            ctx.mappedTriangles = new NativeArray<LightmapTriangle>(mapped.ToArray(), Allocator.Persistent);
            ctx.texelPoints = new NativeArray<int>(texels.ToArray(), Allocator.Persistent);
            ctx.terrains = new NativeArray<TerrainGrid>(grids.ToArray(), Allocator.Persistent);

            ctx.skyTable = new NativeArray<float3>(skyTable.Length, Allocator.Persistent);
            for (int i = 0; i < skyTable.Length; i++)
                ctx.skyTable[i] = new float3(skyTable[i].r, skyTable[i].g, skyTable[i].b);
        }

        /// <summary>A material's colour, linear: its main texture's average (ignoring cut-out texels) times its tint.</summary>
        static Color MaterialAlbedo(Context ctx, Material m)
        {
            if (m == null) return new Color(0.5f, 0.5f, 0.5f);
            Texture tex = null;
            if (m.HasProperty("_MainTex")) tex = m.GetTexture("_MainTex");
            else if (m.HasProperty("_BaseMap")) tex = m.GetTexture("_BaseMap");
            var tint = Color.white;
            if (m.HasProperty("_MainColor")) tint = m.GetColor("_MainColor");
            else if (m.HasProperty("_BaseColor")) tint = m.GetColor("_BaseColor");
            else if (m.HasProperty("_Color")) tint = m.GetColor("_Color");
            var a = (tex != null ? TextureAverage(ctx, tex) : Color.white) * tint.linear;
            a.a = 1f;
            return a;
        }

        static Color TextureAverage(Context ctx, Texture tex)
        {
            if (ctx.textureAverages.TryGetValue(tex, out var cached)) return cached;
            const int size = 64;
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var active = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var read = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            read.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            read.Apply();
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(rt);
            var pixels = read.GetPixels();
            Object.DestroyImmediate(read);

            // The project renders in gamma space, so texels are sRGB: linearise before averaging.
            var sum = Color.black;
            float count = 0f;
            foreach (var p in pixels)
            {
                if (p.a < 0.5f) continue;
                sum += new Color(p.r, p.g, p.b).linear;
                count++;
            }
            var avg = count > 0f ? sum / count : new Color(0.5f, 0.5f, 0.5f);
            avg.a = 1f;
            ctx.textureAverages[tex] = avg;
            return avg;
        }

        // ---------------------------------------------------------------- lighting passes

        static Color LightColour(Light light)
        {
            var temperature = light.useColorTemperature && GraphicsSettings.lightsUseColorTemperature
                ? Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature)
                : Color.white;
            return VertexLightingMath.LightColour(light.color * temperature, light.intensity, GraphicsSettings.lightsUseLinearIntensity);
        }

        static async Task DirectLight(Context ctx, Light light, int lightIndex)
        {
            var settings = ctx.settings;
            var colour = LightColour(light);
            bool directional = light.type == LightType.Directional;
            var forward = light.transform.forward;
            var toLight = -forward;
            var lightPos = light.transform.position;
            float rangeSqr = light.range * light.range;
            float shadowSize = directional ? light.shadowAngle * 0.5f * Mathf.Deg2Rad : light.shapeRadius;
            int samples = light.shadows == LightShadows.None ? 0 : shadowSize > 0f ? settings.shadowRays : 1;

            var points = new List<int>();
            var amounts = new List<float3>();
            int mask = light.cullingMask;
            float range = light.range, outer = light.spotAngle, inner = light.innerSpotAngle;
            bool spot = light.type == LightType.Spot;
            string stage = $"Shadows from {light.name}";
            if (ctx.Stop(stage, 0)) return;
            await ctx.Work(() =>
            {
                foreach (var s in ctx.surfaces)
                {
                    if ((mask & (1 << s.layer)) == 0) continue;
                    for (int g = s.offset; g < s.offset + s.count; g++)
                    {
                        Vector3 p = ctx.positions[g];
                        Vector3 n = ctx.normals[g];
                        float ndl, atten = 1f;
                        if (directional)
                            ndl = Vector3.Dot(n, toLight);
                        else
                        {
                            var d = lightPos - p;
                            float dsq = d.sqrMagnitude;
                            if (dsq >= rangeSqr) continue;
                            var dir = d / Mathf.Sqrt(Mathf.Max(dsq, 1e-8f));
                            ndl = Vector3.Dot(n, dir);
                            atten = VertexLightingMath.PointAttenuation(dsq, range);
                            if (spot)
                                atten *= VertexLightingMath.SpotAttenuation(forward, -dir, outer, inner);
                        }
                        if (ndl <= 0f || atten <= 0f) continue;
                        var amount = colour * (ndl * atten);
                        var a = new float3(amount.r, amount.g, amount.b);
                        if (samples == 0) ctx.direct[g] += a;
                        else
                        {
                            points.Add(g);
                            amounts.Add(a);
                        }
                    }
                }
            });
            if (samples == 0 || points.Count == 0) return;

            using var pointArray = new NativeArray<int>(points.ToArray(), Allocator.Persistent);
            using var visibility = new NativeArray<float>(points.Count, Allocator.Persistent);
            using var rays = new NativeArray<int>(points.Count, Allocator.Persistent);
            var job = new ShadowJob
            {
                tracer = ctx.tracer.data, positions = ctx.positions, normals = ctx.normals, points = pointArray,
                directional = directional, toLight = toLight, lightPos = lightPos, shadowSize = shadowSize,
                samples = samples, lightIndex = lightIndex, bias = settings.rayBias, maxDistance = settings.maxRayDistance,
            };
            await RunBatches(ctx, points.Count, stage, (start, length) =>
            {
                var j = job;
                j.start = start;
                j.visibility = visibility.GetSubArray(start, length);
                j.rays = rays.GetSubArray(start, length);
                return j.Schedule(length, 32);
            });
            if (ctx.cancelled) return;
            for (int i = 0; i < points.Count; i++)
            {
                ctx.direct[points[i]] += amounts[i] * visibility[i];
                ctx.rays += rays[i];
            }
        }

        /// <summary>Finds which mesh points share lighting: those at the same spot (seams), and those within the smoothing radius.</summary>
        static async Task FindNeighbours(Context ctx)
        {
            int n = ctx.positions.Length;
            var meshPoint = new bool[n];
            foreach (var s in ctx.surfaces)
                if (!ReferenceEquals(s.renderer, null))
                    for (int i = 0; i < s.count; i++) meshPoint[s.offset + i] = true;
            using var include = new NativeArray<bool>(meshPoint, Allocator.Persistent);
            bool smoothing = ctx.settings.smoothing > VertexLightSmoothing.WeldDistance;
            // Both searches only read the points, so they run side by side.
            using var weld = VertexLightSmoothing.Search.Schedule(ctx.positions, ctx.normals, include, VertexLightSmoothing.WeldDistance);
            using var smooth = smoothing ? VertexLightSmoothing.Search.Schedule(ctx.positions, ctx.normals, include, ctx.settings.smoothing) : null;
            await ctx.Finish(smoothing ? JobHandle.CombineDependencies(weld.Handle, smooth.Handle) : weld.Handle);
            ctx.weld = weld.Result();
            ctx.smooth = smoothing ? smooth.Result() : ctx.weld;
        }

        static void Smooth(NativeArray<float3> values, VertexLightSmoothing neighbours)
        {
            var a = values.ToArray();
            neighbours.Apply(a);
            values.CopyFrom(a);
        }

        /// <summary>Sky light at every point; then the lighting so far is direct plus sky.</summary>
        static async Task SkyLight(Context ctx)
        {
            var s = ctx.settings;
            int n = ctx.positions.Length;
            var job = new SkyJob
            {
                tracer = ctx.tracer.data, positions = ctx.positions, normals = ctx.normals, skyTable = ctx.skyTable,
                rays = s.skyRays, bias = s.rayBias, maxDistance = s.maxRayDistance, scale = s.skyIntensity,
            };
            var sky = ctx.sky;
            await RunBatches(ctx, n, "Sky light", (start, length) =>
            {
                var j = job;
                j.start = start;
                j.result = sky.GetSubArray(start, length);
                return j.Schedule(length, 32);
            });
            if (ctx.cancelled) return;
            ctx.rays += (long)n * s.skyRays;
            await ctx.Work(() =>
            {
                Smooth(ctx.sky, ctx.smooth);
                for (int g = 0; g < n; g++)
                    ctx.previous[g] = ctx.direct[g] + ctx.sky[g];
            });
        }

        /// <summary>One bounce: light from the last pass reflected off what each point's rays hit. Then the lighting is direct plus sky plus that.</summary>
        static async Task Bounce(Context ctx, int pass)
        {
            var s = ctx.settings;
            int n = ctx.positions.Length;
            var job = new BounceJob
            {
                tracer = ctx.tracer.data, positions = ctx.positions, normals = ctx.normals, surfaces = Reflected(ctx),
                rays = s.bounceRays, pass = pass, bias = s.rayBias, maxDistance = s.maxRayDistance, scale = s.bounceIntensity,
            };
            var bounce = ctx.bounce;
            await RunBatches(ctx, n, $"Bounce {pass}", (start, length) =>
            {
                var j = job;
                j.start = start;
                j.result = bounce.GetSubArray(start, length);
                return j.Schedule(length, 32);
            });
            if (ctx.cancelled) return;
            ctx.rays += (long)n * s.bounceRays;
            await ctx.Work(() =>
            {
                Smooth(ctx.bounce, ctx.smooth);
                for (int g = 0; g < n; g++)
                    ctx.previous[g] = ctx.direct[g] + ctx.sky[g] + ctx.bounce[g];
            });
        }

        /// <summary>Runs a job over points 0..<paramref name="count"/> a batch at a time, reporting progress between batches.</summary>
        static async Task RunBatches(Context ctx, int count, string stage, Func<int, int, JobHandle> schedule)
        {
            int batch = ctx.interactive ? BatchPoints * 4 : BatchPoints;
            for (int start = 0; start < count; start += batch)
            {
                if (ctx.Stop(stage, start / (float)count)) return;
                await ctx.Finish(schedule(start, Mathf.Min(batch, count - start)));
            }
        }

        // ---------------------------------------------------------------- jobs

        /// <summary>Whether jobs here actually run Burst-compiled (Burst can be off, or fail and fall back to plain C#).</summary>
        public static bool RunsBurst()
        {
            using var flag = new NativeArray<int>(1, Allocator.TempJob);
            new BurstProbe { flag = flag }.Schedule().Complete();
            return flag[0] == 1;
        }

        [BurstCompile]
        struct BurstProbe : IJob
        {
            public NativeArray<int> flag;

            public void Execute()
            {
                bool burst = true;
                MarkManaged(ref burst);
                flag[0] = burst ? 1 : 0;
            }

            [BurstDiscard] static void MarkManaged(ref bool burst) => burst = false; // Burst strips this call
        }

        /// <summary>
        /// How much of a light each point sees. With more than <see cref="ShadowProbes"/> samples, five probes go first
        /// (the middle and four points round the rim of the light's shadow angle or radius); if they all agree the
        /// point is fully lit or fully shadowed, and only points on a shadow's soft edge cast the full set.
        /// </summary>
        [BurstCompile]
        struct ShadowJob : IJobParallelFor
        {
            public VertexLightTracer.Data tracer;
            [ReadOnly] public NativeArray<float3> positions, normals;
            [ReadOnly] public NativeArray<int> points;
            public int start;
            public bool directional;
            public float3 toLight, lightPos;
            public float shadowSize, bias, maxDistance;
            public int samples, lightIndex;
            public NativeArray<float> visibility; // this batch's slice
            public NativeArray<int> rays;         // this batch's slice

            public void Execute(int index)
            {
                int g = points[start + index];
                var origin = positions[g] + normals[g] * bias;
                if (samples == 1)
                {
                    visibility[index] = Visible(origin, float2.zero) ? 1f : 0f;
                    rays[index] = 1;
                    return;
                }

                int cast = 0;
                if (samples > ShadowProbes)
                {
                    int seen = 0;
                    for (int k = 0; k < ShadowProbes; k++)
                    {
                        var probe = k == 0 ? float2.zero : new float2(1f, (k - 1) * 0.25f);
                        if (Visible(origin, probe)) seen++;
                    }
                    cast = ShadowProbes;
                    if (seen == 0 || seen == ShadowProbes)
                    {
                        visibility[index] = seen == 0 ? 0f : 1f;
                        rays[index] = cast;
                        return;
                    }
                }

                var seed = VertexLightingKernels.Hash2(g * 31 + lightIndex);
                int visible = 0;
                for (int k = 0; k < samples; k++)
                    if (Visible(origin, VertexLightingKernels.Shift(VertexLightingKernels.Hammersley(k, samples), seed)))
                        visible++;
                visibility[index] = visible / (float)samples;
                rays[index] = cast + samples;
            }

            /// <summary>Whether the light is unblocked toward sample <paramref name="s"/> of its shadow angle or radius (s.x = 0 its middle, 1 its rim).</summary>
            bool Visible(float3 origin, float2 s)
            {
                if (directional)
                {
                    var direction = shadowSize > 0f ? VertexLightingKernels.ConeDirection(toLight, shadowSize, s) : toLight;
                    return !tracer.Occluded(origin, direction, maxDistance);
                }
                var toward = lightPos - origin;
                var target = shadowSize > 0f ? lightPos + VertexLightingKernels.DiscOffset(math.normalizesafe(toward, new float3(0f, 1f, 0f)), s) * shadowSize : lightPos;
                var d = target - origin;
                float len = math.length(d);
                if (len < 1e-6f) return true;
                return !tracer.Occluded(origin, d / len, math.max(0f, len - 0.01f));
            }
        }

        /// <summary>Sky light at each point: cosine-spread rays, each that gets away adding the sky in its direction.</summary>
        [BurstCompile]
        struct SkyJob : IJobParallelFor
        {
            public VertexLightTracer.Data tracer;
            [ReadOnly] public NativeArray<float3> positions, normals, skyTable;
            public int start, rays;
            public float bias, maxDistance, scale;
            public NativeArray<float3> result; // this batch's slice

            public void Execute(int index)
            {
                int g = start + index;
                var normal = normals[g];
                var origin = positions[g] + normal * bias;
                var seed = VertexLightingKernels.Hash2(g);
                var sum = float3.zero;
                for (int k = 0; k < rays; k++)
                {
                    var sample = VertexLightingKernels.Shift(VertexLightingKernels.Hammersley(k, rays), seed);
                    var direction = VertexLightingKernels.AroundNormal(VertexLightingKernels.CosineHemisphere(sample), normal);
                    if (!tracer.Occluded(origin, direction, maxDistance))
                        sum += skyTable[VertexLightingKernels.SkyCell(direction)];
                }
                result[index] = sum * (scale / rays);
            }
        }

        /// <summary>Bounce light at each point: cosine-spread rays, each that hits the front of something adding the light leaving it.</summary>
        [BurstCompile]
        struct BounceJob : IJobParallelFor
        {
            public VertexLightTracer.Data tracer;
            [ReadOnly] public NativeArray<float3> positions, normals;
            public SurfaceLight surfaces;
            public int start, rays, pass;
            public float bias, maxDistance, scale;
            public NativeArray<float3> result; // this batch's slice

            public void Execute(int index)
            {
                int g = start + index;
                var normal = normals[g];
                var origin = positions[g] + normal * bias;
                var seed = VertexLightingKernels.Hash2(g * 8 + pass);
                var sum = float3.zero;
                for (int k = 0; k < rays; k++)
                {
                    var sample = VertexLightingKernels.Shift(VertexLightingKernels.Hammersley(k, rays), seed);
                    var direction = VertexLightingKernels.AroundNormal(VertexLightingKernels.CosineHemisphere(sample), normal);
                    if (tracer.Intersect(origin, direction, maxDistance, out var hit) && hit.front)
                        sum += surfaces.Leaving(hit, origin + direction * hit.distance);
                }
                result[index] = sum * (scale / rays);
            }
        }

        static SurfaceLight Reflected(Context ctx) => new SurfaceLight
        {
            mappedTriangles = ctx.mappedTriangles, texelPoints = ctx.texelPoints,
            previous = ctx.previous, pointAlbedo = ctx.pointAlbedo, triangleVertices = ctx.triangleVertices,
            triangleAlbedo = ctx.triangleAlbedo, triangleTerrain = ctx.triangleTerrain, terrains = ctx.terrains,
        };

        struct SurfaceLight
        {
            [ReadOnly] public NativeArray<float3> previous, pointAlbedo, triangleAlbedo;
            [ReadOnly] public NativeArray<LightmapTriangle> mappedTriangles;
            [ReadOnly] public NativeArray<int> texelPoints;
            [ReadOnly] public NativeArray<int3> triangleVertices;
            [ReadOnly] public NativeArray<int> triangleTerrain;
            [ReadOnly] public NativeArray<TerrainGrid> terrains;

            /// <summary>Light reflected from a hit: the last pass's lighting there times the surface colour.</summary>
            public float3 Leaving(in VertexLightTracer.Hit hit, float3 point)
            {
                int terrain = triangleTerrain[hit.triangle];
                if (terrain >= 0)
                {
                    var t = terrains[terrain];
                    int size = t.gridSize;
                    float fx = (point.x - t.origin.x) / t.size.x * size - 0.5f;
                    float fz = (point.z - t.origin.z) / t.size.z * size - 0.5f;
                    int x0 = math.clamp((int)math.floor(fx), 0, size - 2), z0 = math.clamp((int)math.floor(fz), 0, size - 2);
                    float tx = math.saturate(fx - x0), tz = math.saturate(fz - z0);
                    int i00 = t.offset + z0 * size + x0, i10 = i00 + 1, i01 = i00 + size, i11 = i01 + 1;
                    var bottom = math.lerp(previous[i00] * pointAlbedo[i00], previous[i10] * pointAlbedo[i10], tx);
                    var top = math.lerp(previous[i01] * pointAlbedo[i01], previous[i11] * pointAlbedo[i11], tx);
                    return math.lerp(bottom, top, tz);
                }
                var v = triangleVertices[hit.triangle];
                if (v.x < 0)
                {
                    var tri = mappedTriangles[~v.x];
                    return tri.Sample(hit.u, hit.v, texelPoints, previous) * triangleAlbedo[hit.triangle];
                }
                float w0 = 1f - hit.u - hit.v;
                var light = previous[v.x] * w0 + previous[v.y] * hit.u + previous[v.z] * hit.v;
                return light * triangleAlbedo[hit.triangle];
            }
        }
    }
}
