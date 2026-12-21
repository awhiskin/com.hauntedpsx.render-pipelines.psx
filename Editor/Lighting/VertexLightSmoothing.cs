using System;
using System.Threading;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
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

        /// <summary>
        /// Neighbour links kept over all points. A lightmap bake has millions of texels, each with hundreds of others
        /// in range: at 64 apiece the lists alone would take gigabytes. Dense bakes keep fewer per point, down to
        /// <see cref="MinNeighbours"/>, still spread over the whole radius.
        /// </summary>
        const int LinkBudget = 32 << 20;

        const int MinNeighbours = 8;

        readonly int[] _start;   // point i's neighbours are _index[_start[i] .. _start[i] + _count[i]), itself first
        readonly int[] _count;
        readonly int[] _index;
        readonly float[] _weight;

        VertexLightSmoothing(int[] start, int[] count, int[] index, float[] weight)
        {
            _start = start;
            _count = count;
            _index = index;
            _weight = weight;
            foreach (int c in count) LinkCount += c;
        }

        /// <summary>Total neighbour links, each point's link to itself included.</summary>
        public int LinkCount { get; }

        /// <summary>
        /// Finds each point's neighbours within <paramref name="radius"/> (m). Points where
        /// <paramref name="include"/> is false (terrain) keep their own value. Main thread only: it runs jobs.
        /// </summary>
        public static VertexLightSmoothing Find(float3[] positions, float3[] normals, bool[] include, float radius, CancellationToken token = default)
        {
            using var p = new NativeArray<float3>(positions, Allocator.Persistent);
            using var n = new NativeArray<float3>(normals, Allocator.Persistent);
            using var inc = new NativeArray<bool>(include, Allocator.Persistent);
            using var search = Search.Schedule(p, n, inc, radius);
            search.Handle.Complete();
            token.ThrowIfCancellationRequested();
            return search.Result();
        }

        /// <summary>
        /// A neighbour search running as Burst jobs. Its inputs must stay alive and unwritten until
        /// <see cref="Handle"/> completes; dispose it in every case, after the jobs are complete.
        /// </summary>
        public sealed class Search : IDisposable
        {
            NativeArray<Entry> _entries;
            NativeArray<int> _cellPoints, _start, _count, _index;
            NativeArray<float> _weight;
            NativeParallelHashMap<ulong, int2> _cells;

            public JobHandle Handle { get; private set; }

            Search() { }

            /// <summary>Starts a search; the jobs read the arrays given until <see cref="Handle"/> completes.</summary>
            public static Search Schedule(NativeArray<float3> positions, NativeArray<float3> normals, NativeArray<bool> include, float radius, JobHandle dependsOn = default)
            {
                radius = math.max(radius, WeldDistance);
                int n = positions.Length;
                int included = 0;
                foreach (bool b in include) if (b) included++;
                int keep = math.clamp(LinkBudget / math.max(1, included), MinNeighbours, MaxNeighbours);

                var s = new Search
                {
                    _entries = new NativeArray<Entry>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                    _cellPoints = new NativeArray<int>(math.max(1, included), Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                    _cells = new NativeParallelHashMap<ulong, int2>(math.max(1, included), Allocator.Persistent),
                    _start = new NativeArray<int>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                    _count = new NativeArray<int>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                    _index = new NativeArray<int>(n + included * keep, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                    _weight = new NativeArray<float>(n + included * keep, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                };
                var handle = new KeyJob { positions = positions, include = include, inverseRadius = 1f / radius, entries = s._entries }
                    .Schedule(n, 4096, dependsOn);
                handle = new SortJob { entries = s._entries }.Schedule(handle);
                handle = new CellJob
                {
                    entries = s._entries, include = include, keep = keep,
                    cellPoints = s._cellPoints, cells = s._cells, start = s._start,
                }.Schedule(handle);
                s.Handle = new SearchJob
                {
                    positions = positions, normals = normals, include = include, cellPoints = s._cellPoints, cells = s._cells,
                    start = s._start, radius = radius, keep = keep, perCell = keep * 2,
                    planeTolerance = math.max(WeldDistance, radius * 0.1f),
                    count = s._count, index = s._index, weight = s._weight,
                }.Schedule(n, 256, handle);
                return s;
            }

            /// <summary>The neighbours found. Complete <see cref="Handle"/> first.</summary>
            public VertexLightSmoothing Result()
            {
                Handle.Complete();
                return new VertexLightSmoothing(_start.ToArray(), _count.ToArray(), _index.ToArray(), _weight.ToArray());
            }

            public void Dispose()
            {
                Handle.Complete();
                if (_entries.IsCreated) _entries.Dispose();
                if (_cellPoints.IsCreated) _cellPoints.Dispose();
                if (_cells.IsCreated) _cells.Dispose();
                if (_start.IsCreated) _start.Dispose();
                if (_count.IsCreated) _count.Dispose();
                if (_index.IsCreated) _index.Dispose();
                if (_weight.IsCreated) _weight.Dispose();
            }
        }

        /// <summary>A point and its grid cell, packed so that sorting groups each cell's points together.</summary>
        struct Entry : IComparable<Entry>
        {
            public ulong key;
            public int point;

            public int CompareTo(Entry other) => key != other.key ? key.CompareTo(other.key) : point.CompareTo(other.point);
        }

        /// <summary>Excluded points' key, so that they sort last.</summary>
        const ulong Excluded = ulong.MaxValue;

        /// <summary>
        /// A cell's three coordinates in 21 bits each. Coordinates more than a million cells out wrap onto nearer
        /// cells: their points are then candidates for each other, which the distance test still turns away.
        /// Then mixed (splitmix64's finaliser, which loses nothing), so the hash map spreads neighbouring cells apart.
        /// </summary>
        static ulong Pack(int3 c)
        {
            ulong k = ((ulong)(uint)(c.x & 0x1FFFFF) << 42) | ((ulong)(uint)(c.y & 0x1FFFFF) << 21) | (uint)(c.z & 0x1FFFFF);
            k = (k ^ (k >> 30)) * 0xBF58476D1CE4E5B9UL;
            k = (k ^ (k >> 27)) * 0x94D049BB133111EBUL;
            return k ^ (k >> 31);
        }

        /// <summary>
        /// Sorts the points by cell. Collections' own sort job is generic, so for a new element type the editor runs
        /// it as plain C# until Burst has compiled it in the background; this one compiles before its first run.
        /// </summary>
        [BurstCompile(CompileSynchronously = true)]
        struct SortJob : IJob
        {
            public NativeArray<Entry> entries;

            public void Execute() => entries.Sort();
        }

        [BurstCompile(CompileSynchronously = true)]
        struct KeyJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> positions;
            [ReadOnly] public NativeArray<bool> include;
            public float inverseRadius;
            public NativeArray<Entry> entries;

            public void Execute(int i)
            {
                entries[i] = new Entry
                {
                    key = include[i] ? Pack((int3)math.floor(positions[i] * inverseRadius)) : Excluded,
                    point = i,
                };
            }
        }

        /// <summary>Lists the points cell by cell, maps each cell to its run, and gives each point its slots.</summary>
        [BurstCompile(CompileSynchronously = true)]
        struct CellJob : IJob
        {
            [ReadOnly] public NativeArray<Entry> entries;
            [ReadOnly] public NativeArray<bool> include;
            public int keep;
            public NativeArray<int> cellPoints;
            public NativeParallelHashMap<ulong, int2> cells; // key: first point in cellPoints, and how many
            public NativeArray<int> start;

            public void Execute()
            {
                // Excluded points sort to the end, but go by include: a cell's key may equal the marker.
                int run = 0, written = 0;
                for (int k = 0; k < entries.Length; k++)
                {
                    if (!include[entries[k].point]) continue;
                    cellPoints[written++] = entries[k].point;
                    if (k + 1 == entries.Length || entries[k + 1].key != entries[k].key || !include[entries[k + 1].point])
                    {
                        cells.TryAdd(entries[k].key, new int2(run, written - run));
                        run = written;
                    }
                }
                // Slots: one for the point itself, and keep more for an included point.
                int at = 0;
                for (int i = 0; i < start.Length; i++)
                {
                    start[i] = at;
                    at += include[i] ? keep + 1 : 1;
                }
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct SearchJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> positions, normals;
            [ReadOnly] public NativeArray<bool> include;
            [ReadOnly] public NativeArray<int> cellPoints, start;
            [ReadOnly] public NativeParallelHashMap<ulong, int2> cells;
            public float radius, planeTolerance;
            public int keep, perCell;
            public NativeArray<int> count;
            // Each point writes only its own slots.
            [NativeDisableParallelForRestriction] public NativeArray<int> index;
            [NativeDisableParallelForRestriction] public NativeArray<float> weight;

            public void Execute(int i)
            {
                int at = start[i];
                index[at] = i;
                weight[at] = 1f;
                if (!include[i])
                {
                    count[i] = 1;
                    return;
                }

                var p = positions[i];
                var nrm = normals[i];
                float r2 = radius * radius;
                var cell = (int3)math.floor(p / radius);
                // Each point thins with its own phase: one shared stride on a regular texel grid would alias,
                // every point picking from the same rows and its average pulled the same way.
                float phase = (math.hash(new uint2((uint)i, 0x9E3779B9u)) & 0xFFFFFF) / 16777216f;

                // Two passes over the candidates: count those in range, then keep an even spread of them.
                // A crowded cell offers an even spread of its points rather than all of them.
                int found = 0;
                for (int pass = 0; pass < 2; pass++)
                {
                    float stride = math.max(1f, found / (float)keep);
                    float next = phase * stride;
                    int seen = 0, kept = 0;
                    for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (!cells.TryGetValue(Pack(cell + new int3(dx, dy, dz)), out int2 run)) continue;
                        int look = math.min(run.y, perCell);
                        for (int k = 0; k < look; k++)
                        {
                            int j = cellPoints[run.x + math.min(run.y - 1, (int)((k + phase) * run.y / look))];
                            if (j == i) continue;
                            var d = positions[j] - p;
                            float d2 = math.lengthsq(d);
                            if (d2 > r2) continue;
                            if (math.dot(nrm, normals[j]) < NormalCos) continue;
                            if (math.abs(math.dot(nrm, d)) > planeTolerance) continue;
                            if (pass == 0)
                            {
                                found++;
                                continue;
                            }
                            if (seen++ < (int)next || kept == keep) continue;
                            float x = 1f - d2 / r2;
                            kept++;
                            index[at + kept] = j;
                            weight[at + kept] = x * x;
                            next += stride;
                        }
                    }
                    if (found == 0) break;
                    if (pass == 1) count[i] = 1 + kept;
                }
                if (found == 0) count[i] = 1;
            }
        }

        /// <summary>Replaces each value with the weighted average of its neighbours' (itself included).</summary>
        public void Apply(float3[] values)
        {
            var source = (float3[])values.Clone();
            for (int i = 0; i < values.Length; i++)
            {
                float3 sum = 0f;
                float total = 0f;
                for (int k = _start[i], end = _start[i] + _count[i]; k < end; k++)
                {
                    sum += source[_index[k]] * _weight[k];
                    total += _weight[k];
                }
                values[i] = sum / total;
            }
        }
    }
}
