using System.Threading;
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>
    /// Ray tracing for <see cref="VertexLightBake"/>: world-space triangles in a bounding volume hierarchy. Every
    /// triangle blocks rays from both sides, and a hit reports which triangle, where on it, and whether the ray met its
    /// front. Add triangles, <see cref="Build"/>, then trace through <see cref="data"/> (Burst jobs) or the methods
    /// here (tests). Holds native memory: dispose it.
    /// </summary>
    public sealed class VertexLightTracer : IDisposable
    {
        public struct Hit
        {
            public float distance;
            public int triangle;   // the index AddTriangle returned
            public float u, v;     // barycentric weights of the triangle's second and third corners
            public bool front;     // the ray met the side its winding faces (Unity: clockwise seen from the front)
        }

        public struct Node
        {
            public float3 min, max;
            public int start, count; // leaf: triangles [start, start + count); inner: count == 0, children at start and start + 1
        }

        internal struct Cutout
        {
            public float2 uv, ab, ac;
            public int offset, width, height;
            public byte threshold;
        }

        /// <summary>The built hierarchy, for jobs: copy it into a job field and trace from Execute.</summary>
        public struct Data
        {
            [ReadOnly] public NativeArray<Node> nodes;
            [ReadOnly] internal NativeArray<int> cutoutIndex;
            [ReadOnly] internal NativeArray<Cutout> cutouts;
            [ReadOnly] internal NativeArray<byte> alpha;
            [ReadOnly] public NativeArray<float3> a, e1, e2; // per stored triangle: first corner and the two edges from it
            [ReadOnly] public NativeArray<int> id;          // stored triangle -> the index AddTriangle returned

            /// <summary>True if anything lies along the ray before <paramref name="maxDistance"/>.</summary>
            public bool Occluded(float3 origin, float3 direction, float maxDistance) =>
                Trace(origin, direction, maxDistance, true, out _);

            /// <summary>The nearest triangle along the ray before <paramref name="maxDistance"/>, if any.</summary>
            public bool Intersect(float3 origin, float3 direction, float maxDistance, out Hit hit) =>
                Trace(origin, direction, maxDistance, false, out hit);

            bool Trace(float3 o, float3 d, float maxDistance, bool any, out Hit hit)
            {
                hit = default;
                if (!id.IsCreated || id.Length == 0) return false;
                // No zero components: 1/0 would make 0 * infinity = NaN in the box test for rays along a box face.
                var safe = math.select(d, new float3(1e-20f), math.abs(d) < 1e-20f);
                var inv = 1f / safe;
                float best = maxDistance;
                bool found = false;
                var stack = new FixedList512Bytes<int>(); // room for 127: far deeper than a median-split tree gets
                stack.Add(0);
                while (stack.Length > 0)
                {
                    int ni = stack[stack.Length - 1];
                    stack.RemoveAt(stack.Length - 1);
                    var node = nodes[ni];
                    if (!HitsBox(o, inv, node.min, node.max, best)) continue;
                    if (node.count == 0)
                    {
                        stack.Add(node.start);
                        stack.Add(node.start + 1);
                        continue;
                    }
                    for (int i = node.start; i < node.start + node.count; i++)
                    {
                        // Möller–Trumbore, both sides.
                        var edge1 = e1[i];
                        var edge2 = e2[i];
                        var p = math.cross(d, edge2);
                        float det = math.dot(edge1, p);
                        if (det > -1e-12f && det < 1e-12f) continue;
                        float invDet = 1f / det;
                        var s = o - a[i];
                        float u = math.dot(s, p) * invDet;
                        if (u < 0f || u > 1f) continue;
                        var q = math.cross(s, edge1);
                        float v = math.dot(d, q) * invDet;
                        if (v < 0f || u + v > 1f) continue;
                        float t = math.dot(edge2, q) * invDet;
                        if (t <= 1e-5f || t >= best) continue;
                        // Opaque triangles need no UVs. Transparent hits must
                        // leave the distance unchanged so a farther hit can win.
                        int slot = id[i] < cutoutIndex.Length ? cutoutIndex[id[i]] : 0;
                        if (slot != 0)
                        {
                            var cut = cutouts[slot - 1];
                            var uv = math.frac(cut.uv + u * cut.ab + v * cut.ac);
                            int x = math.min((int)(uv.x * cut.width), cut.width - 1);
                            int y = math.min((int)(uv.y * cut.height), cut.height - 1);
                            if (alpha[cut.offset + y * cut.width + x] < cut.threshold) continue;
                        }
                        found = true;
                        best = t;
                        // Unity's front face normal is cross(e1, e2); the ray meets the front when it runs against it.
                        hit = new Hit { distance = t, triangle = id[i], u = u, v = v, front = math.dot(d, math.cross(edge1, edge2)) < 0f };
                        if (any) return true;
                    }
                }
                return found;
            }

            static bool HitsBox(float3 o, float3 inv, float3 min, float3 max, float maxDistance)
            {
                var t1 = (min - o) * inv;
                var t2 = (max - o) * inv;
                float tmin = math.cmax(math.min(t1, t2));
                float tmax = math.cmin(math.max(t1, t2));
                return tmax >= math.max(tmin, 0f) && tmin <= maxDistance;
            }
        }

        const int LeafSize = 4;

        readonly List<float3> _corners = new List<float3>();
        Data _data;
        readonly List<int> _cutoutIndex = new List<int>();
        readonly List<Cutout> _cutouts = new List<Cutout>();
        readonly List<byte> _alpha = new List<byte>();
        readonly Dictionary<Texture, int> _offsets = new Dictionary<Texture, int>();

        // Read once per atlas, including textures imported with Read/Write off.
        internal Cutout Atlas(Texture texture, float threshold)
        {
            if (!_offsets.TryGetValue(texture, out int offset))
            {
                offset = _alpha.Count;
                var previous = RenderTexture.active;
                var rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
                Texture2D pixels = null;
                try
                {
                    Graphics.Blit(texture, rt);
                    RenderTexture.active = rt;
                    pixels = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                    pixels.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                    foreach (var pixel in pixels.GetPixels32()) _alpha.Add(pixel.a);
                    _offsets.Add(texture, offset);
                }
                finally
                {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(rt);
                    if (pixels) UnityEngine.Object.DestroyImmediate(pixels);
                }
            }
            return new Cutout { offset = offset, width = texture.width, height = texture.height,
                threshold = (byte)Mathf.CeilToInt(255 * Mathf.Clamp01(threshold)) };
        }

        internal void MaskLastTriangle(Cutout cut, Vector2 a, Vector2 b, Vector2 c)
        {
            cut.uv = a;
            cut.ab = b - a;
            cut.ac = c - a;
            _cutouts.Add(cut);
            while (_cutoutIndex.Count < TriangleCount - 1) _cutoutIndex.Add(0);
            _cutoutIndex.Add(_cutouts.Count);
        }

        public int TriangleCount => _corners.Count / 3;

        /// <summary>The built hierarchy (after <see cref="Build"/>).</summary>
        public Data data => _data;

        /// <summary>Adds a triangle (front by Unity's winding) and returns its index. Call before <see cref="Build"/>.</summary>
        public int AddTriangle(Vector3 p0, Vector3 p1, Vector3 p2)
        {
            _corners.Add(p0);
            _corners.Add(p1);
            _corners.Add(p2);
            return _corners.Count / 3 - 1;
        }

        /// <summary>Builds the hierarchy: split at the median centroid along the widest axis until leaves are small.</summary>
        public void Build(CancellationToken token = default)
        {
            Dispose();
            int n = TriangleCount;
            var order = new int[n];
            var centroid = new float3[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
                centroid[i] = (_corners[i * 3] + _corners[i * 3 + 1] + _corners[i * 3 + 2]) / 3f;
            }
            var nodes = new Node[Mathf.Max(1, 2 * n)];
            int nodeCount = 1;
            var work = new Stack<int>();
            nodes[0] = new Node { start = 0, count = n };
            work.Push(0);
            while (work.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                int ni = work.Pop();
                int start = nodes[ni].start, count = nodes[ni].count;
                Bounds(order, start, count, out nodes[ni].min, out nodes[ni].max);
                if (count <= LeafSize) continue;

                // Widest axis of the centroids.
                var cmin = new float3(float.PositiveInfinity);
                var cmax = new float3(float.NegativeInfinity);
                for (int i = start; i < start + count; i++)
                {
                    cmin = math.min(cmin, centroid[order[i]]);
                    cmax = math.max(cmax, centroid[order[i]]);
                }
                var extent = cmax - cmin;
                int axis = extent.x >= extent.y && extent.x >= extent.z ? 0 : extent.y >= extent.z ? 1 : 2;
                if (extent[axis] <= 0f) continue; // all centroids together: keep as one (large) leaf

                int half = count / 2;
                SelectMedian(order, centroid, axis, start, start + count - 1, start + half);
                int left = nodeCount;
                nodes[left] = new Node { start = start, count = half };
                nodes[left + 1] = new Node { start = start + half, count = count - half };
                nodeCount += 2;
                nodes[ni].start = left;
                nodes[ni].count = 0;
                work.Push(left);
                work.Push(left + 1);
            }

            // Leaves refer to positions in the final order, which becomes the storage order.
            _data.nodes = new NativeArray<Node>(nodeCount, Allocator.Persistent);
            NativeArray<Node>.Copy(nodes, _data.nodes, nodeCount);
            var a = new float3[n];
            var e1 = new float3[n];
            var e2 = new float3[n];
            for (int i = 0; i < n; i++)
            {
                int t = order[i];
                var p0 = _corners[t * 3];
                a[i] = p0;
                e1[i] = _corners[t * 3 + 1] - p0;
                e2[i] = _corners[t * 3 + 2] - p0;
            }
            _data.a = new NativeArray<float3>(a, Allocator.Persistent);
            _data.e1 = new NativeArray<float3>(e1, Allocator.Persistent);
            _data.e2 = new NativeArray<float3>(e2, Allocator.Persistent);
            _data.id = new NativeArray<int>(order, Allocator.Persistent);
            _data.cutoutIndex = new NativeArray<int>(_cutoutIndex.ToArray(), Allocator.Persistent);
            _data.cutouts = new NativeArray<Cutout>(_cutouts.ToArray(), Allocator.Persistent);
            _data.alpha = new NativeArray<byte>(_alpha.ToArray(), Allocator.Persistent);
        }

        /// <summary>
        /// Reorders order[lo..hi] so the element at <paramref name="k"/> is the one a sort by centroid along
        /// <paramref name="axis"/> would put there, with none larger before it and none smaller after (quickselect).
        /// </summary>
        static void SelectMedian(int[] order, float3[] centroid, int axis, int lo, int hi, int k)
        {
            while (hi > lo)
            {
                // Median of three as the pivot, to stay fast on already-ordered input such as a terrain grid.
                int mid = lo + (hi - lo) / 2;
                float a = centroid[order[lo]][axis], b = centroid[order[mid]][axis], c = centroid[order[hi]][axis];
                float pivot = math.max(math.min(a, b), math.min(math.max(a, b), c));
                int i = lo, j = hi;
                while (i <= j)
                {
                    while (centroid[order[i]][axis] < pivot) i++;
                    while (centroid[order[j]][axis] > pivot) j--;
                    if (i <= j)
                    {
                        (order[i], order[j]) = (order[j], order[i]);
                        i++;
                        j--;
                    }
                }
                if (k <= j) hi = j;
                else if (k >= i) lo = i;
                else return;
            }
        }

        void Bounds(int[] order, int start, int count, out float3 min, out float3 max)
        {
            min = new float3(float.PositiveInfinity);
            max = new float3(float.NegativeInfinity);
            for (int i = start; i < start + count; i++)
            {
                int t = order[i] * 3;
                for (int k = 0; k < 3; k++)
                {
                    min = math.min(min, _corners[t + k]);
                    max = math.max(max, _corners[t + k]);
                }
            }
        }

        /// <summary>True if anything lies along the ray before <paramref name="maxDistance"/>.</summary>
        public bool Occluded(Vector3 origin, Vector3 direction, float maxDistance) => _data.Occluded(origin, direction, maxDistance);

        /// <summary>The nearest triangle along the ray before <paramref name="maxDistance"/>, if any.</summary>
        public bool Intersect(Vector3 origin, Vector3 direction, float maxDistance, out Hit hit) => _data.Intersect(origin, direction, maxDistance, out hit);

        public void Dispose()
        {
            if (_data.cutoutIndex.IsCreated) _data.cutoutIndex.Dispose();
            if (_data.cutouts.IsCreated) _data.cutouts.Dispose();
            if (_data.alpha.IsCreated) _data.alpha.Dispose();
            if (_data.nodes.IsCreated) _data.nodes.Dispose();
            if (_data.a.IsCreated) _data.a.Dispose();
            if (_data.e1.IsCreated) _data.e1.Dispose();
            if (_data.e2.IsCreated) _data.e2.Dispose();
            if (_data.id.IsCreated) _data.id.Dispose();
            _data = default;
        }
    }
}
