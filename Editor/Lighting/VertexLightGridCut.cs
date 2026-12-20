using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>
    /// Cuts a mesh along world-aligned planes every <c>step</c> metres on X, Y and Z, giving the vertex light bake
    /// points to light across big flat faces. Faces meeting at an edge are cut at the same points, so the copy has no
    /// cracks. Keeps normals, tangents and the first UV set; drops vertex colours (the bake writes its own).
    /// </summary>
    public static class VertexLightGridCut
    {
        /// <summary>Points within this distance (m) of a plane count as on it: no sliver pieces at existing edges.</summary>
        const float Epsilon = 1e-4f;

        struct Vertex : IEquatable<Vertex>
        {
            public Vector3 local, world, normal;
            public Vector4 tangent;
            public Vector2 uv;

            public bool Equals(Vertex o) => local == o.local && normal == o.normal && tangent == o.tangent && uv == o.uv;
            public override int GetHashCode() => local.GetHashCode() ^ (normal.GetHashCode() * 397) ^ (uv.GetHashCode() * 17);
        }

        /// <summary>
        /// A copy of <paramref name="source"/> (in its own local space) cut along the world grid of
        /// <paramref name="step"/> metres that <paramref name="toWorld"/> places it on.
        /// </summary>
        public static Mesh Cut(Mesh source, Matrix4x4 toWorld, float step)
        {
            var positions = source.vertices;
            var normals = source.normals;
            var tangents = source.tangents;
            var uvs = source.uv;
            bool hasNormals = normals.Length == positions.Length, hasTangents = tangents.Length == positions.Length, hasUvs = uvs.Length == positions.Length;

            var vertices = new List<Vertex>();
            var index = new Dictionary<Vertex, int>();
            var submeshes = new List<int>[source.subMeshCount];
            var poly = new List<Vertex>(8);
            var pieces = new List<List<Vertex>>();
            var next = new List<List<Vertex>>();

            for (int sub = 0; sub < source.subMeshCount; sub++)
            {
                var output = submeshes[sub] = new List<int>();
                if (source.GetTopology(sub) != MeshTopology.Triangles) continue;
                var tris = source.GetTriangles(sub);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    pieces.Clear();
                    var tri = new List<Vertex>(3);
                    for (int c = 0; c < 3; c++)
                    {
                        int i = tris[t + c];
                        tri.Add(new Vertex
                        {
                            local = positions[i], world = toWorld.MultiplyPoint3x4(positions[i]),
                            normal = hasNormals ? normals[i] : Vector3.zero, tangent = hasTangents ? tangents[i] : Vector4.zero,
                            uv = hasUvs ? uvs[i] : Vector2.zero,
                        });
                    }
                    pieces.Add(tri);

                    for (int axis = 0; axis < 3; axis++)
                    {
                        float min = Mathf.Min(tri[0].world[axis], Mathf.Min(tri[1].world[axis], tri[2].world[axis]));
                        float max = Mathf.Max(tri[0].world[axis], Mathf.Max(tri[1].world[axis], tri[2].world[axis]));
                        for (long k = (long)Math.Floor(min / step) + 1; k * step < max - Epsilon; k++)
                        {
                            float plane = k * step;
                            if (plane <= min + Epsilon) continue;
                            next.Clear();
                            foreach (var p in pieces)
                            {
                                var below = new List<Vertex>(p.Count + 1);
                                var above = new List<Vertex>(p.Count + 1);
                                Split(p, axis, plane, below, above);
                                if (below.Count >= 3) next.Add(below);
                                if (above.Count >= 3) next.Add(above);
                            }
                            (pieces, next) = (next, pieces);
                        }
                    }

                    foreach (var p in pieces)
                    {
                        for (int i = 1; i + 1 < p.Count; i++)
                        {
                            // Fan out from the first corner; skip slivers left by corners that sit on a plane.
                            var area = Vector3.Cross(p[i].world - p[0].world, p[i + 1].world - p[0].world).sqrMagnitude;
                            if (area < 1e-12f) continue;
                            output.Add(Index(p[0], vertices, index));
                            output.Add(Index(p[i], vertices, index));
                            output.Add(Index(p[i + 1], vertices, index));
                        }
                    }
                }
            }

            var mesh = new Mesh { name = source.name + " (grid cut)", indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            var outPositions = new Vector3[vertices.Count];
            var outNormals = hasNormals ? new Vector3[vertices.Count] : null;
            var outTangents = hasTangents ? new Vector4[vertices.Count] : null;
            var outUvs = hasUvs ? new Vector2[vertices.Count] : null;
            for (int i = 0; i < vertices.Count; i++)
            {
                outPositions[i] = vertices[i].local;
                if (hasNormals) outNormals[i] = vertices[i].normal.normalized;
                if (hasTangents) outTangents[i] = vertices[i].tangent;
                if (hasUvs) outUvs[i] = vertices[i].uv;
            }
            mesh.vertices = outPositions;
            if (hasNormals) mesh.normals = outNormals;
            if (hasTangents) mesh.tangents = outTangents;
            if (hasUvs) mesh.uv = outUvs;
            mesh.subMeshCount = submeshes.Length;
            for (int sub = 0; sub < submeshes.Length; sub++)
                mesh.SetTriangles(submeshes[sub], sub, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        static int Index(Vertex v, List<Vertex> vertices, Dictionary<Vertex, int> index)
        {
            if (index.TryGetValue(v, out int i)) return i;
            i = vertices.Count;
            vertices.Add(v);
            index.Add(v, i);
            return i;
        }

        /// <summary>Splits a convex polygon at <paramref name="plane"/> on <paramref name="axis"/>, keeping its winding.</summary>
        static void Split(List<Vertex> poly, int axis, float plane, List<Vertex> below, List<Vertex> above)
        {
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i];
                var q = poly[(i + 1) % poly.Count];
                int sp = Side(p.world[axis] - plane), sq = Side(q.world[axis] - plane);
                if (sp <= 0) below.Add(p);
                if (sp >= 0) above.Add(p);
                if (sp * sq < 0)
                {
                    var x = Crossing(p, q, axis, plane);
                    below.Add(x);
                    above.Add(x);
                }
            }
        }

        static int Side(float d) => d < -Epsilon ? -1 : d > Epsilon ? 1 : 0;

        /// <summary>
        /// Where edge p-q meets the plane. Works from the edge's ends in a fixed order, so the face on the other side
        /// of the edge (which walks it the other way) gets exactly the same point.
        /// </summary>
        static Vertex Crossing(Vertex p, Vertex q, int axis, float plane)
        {
            if (Before(q.local, p.local)) (p, q) = (q, p);
            float t = (plane - p.world[axis]) / (q.world[axis] - p.world[axis]);
            var x = new Vertex
            {
                local = Vector3.LerpUnclamped(p.local, q.local, t), world = Vector3.LerpUnclamped(p.world, q.world, t),
                normal = Vector3.LerpUnclamped(p.normal, q.normal, t), tangent = Vector4.LerpUnclamped(p.tangent, q.tangent, t),
                uv = Vector2.LerpUnclamped(p.uv, q.uv, t),
            };
            x.world[axis] = plane;
            return x;
        }

        static bool Before(Vector3 a, Vector3 b) => a.x != b.x ? a.x < b.x : a.y != b.y ? a.y < b.y : a.z < b.z;
    }
}
