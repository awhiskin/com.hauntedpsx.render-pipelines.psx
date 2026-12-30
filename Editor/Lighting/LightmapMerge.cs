using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>
    /// Joins a scene's lightmapped copies into a few large meshes with one lightmap between them, so what never moves takes a handful of
    /// draws. Run it after a lightmap bake. Colliders and the meshes themselves stay as they were, and baking or clearing takes the
    /// joined ones away again. Anything that can move or break has to be left out of the bake.
    /// </summary>
    public static class LightmapMerge
    {
        const int Border = 2; // texels round each lightmap that repeat its edge, for filtering
        const int Widest = 4096;

        sealed class Piece
        {
            public VertexLitMesh lit;
            public Mesh mesh;
            public Matrix4x4 place;
            public Texture2D map;
            public RectInt at; // in the shared lightmap, without its border
        }

        /// <summary>Joins copies of one material within squares <paramref name="cell"/> metres wide. Returns how many meshes are left.</summary>
        public static int Merge(VertexLightBaker baker, float cell)
        {
            var scene = baker.gameObject.scene;
            string path = VertexLightBakeAssets.DataPath(scene);
            var data = AssetDatabase.LoadAssetAtPath<VertexLightingData>(path);
            var pieces = new List<Piece>();
            var groups = new Dictionary<(Material, int, ShadowCastingMode, bool, Vector2Int), List<(Piece piece, int sub)>>();
            foreach (var lit in baker.GetComponentsInChildren<VertexLitMesh>())
            {
                if (!lit.proxy || !lit.proxy.TryGetComponent<VertexLitProxy>(out var proxy) || !proxy.Lightmap) continue;
                var renderer = lit.proxy.GetComponent<MeshRenderer>();
                var mesh = lit.proxy.GetComponent<MeshFilter>().sharedMesh;
                if (!renderer.enabled || Enumerable.Range(0, mesh.subMeshCount).Any(i => mesh.GetTopology(i) != MeshTopology.Triangles)) continue;
                var piece = new Piece { lit = lit, mesh = mesh, place = lit.proxy.transform.localToWorldMatrix, map = proxy.Lightmap };
                pieces.Add(piece);
                var middle = renderer.bounds.center;
                var square = new Vector2Int(Mathf.FloorToInt(middle.x / cell), Mathf.FloorToInt(middle.z / cell));
                var materials = renderer.sharedMaterials;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    var key = (materials[Mathf.Min(sub, materials.Length - 1)], renderer.gameObject.layer, renderer.shadowCastingMode, proxy.ReceivesLocalLights, square);
                    if (!groups.TryGetValue(key, out var group)) groups[key] = group = new List<(Piece, int)>();
                    group.Add((piece, sub));
                }
            }
            if (pieces.Count == 0) return 0;

            var shared = Pack(pieces);
            AssetDatabase.AddObjectToAsset(shared, data);
            var holder = new GameObject("Merged") { isStatic = true };
            holder.transform.SetParent(baker.transform);
            holder.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var (key, group) in groups)
            {
                var (material, layer, casting, localLights, square) = key;
                var mesh = Join(group, shared);
                mesh.name = $"{(material ? material.name : "None")} {square.x} {square.y}";
                AssetDatabase.AddObjectToAsset(mesh, data);
                var go = new GameObject(mesh.name) { layer = layer, isStatic = true };
                go.transform.SetParent(holder.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                (r.sharedMaterial, r.shadowCastingMode) = (material, casting);
                go.AddComponent<VertexLitProxy>().SetLightmap(shared, localLights);
            }
            foreach (var p in pieces)
            {
                Object.DestroyImmediate(p.lit.proxy);
                (p.lit.proxy, p.lit.merged) = (null, true);
                Object.DestroyImmediate(p.mesh, true);
                Object.DestroyImmediate(p.map, true);
            }
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            // Saving can lose a texture from a property block.
            foreach (var proxy in holder.GetComponentsInChildren<VertexLitProxy>()) proxy.SetLightmap(proxy.Lightmap);
            Debug.Log($"[Vertex Lighting] Joined {pieces.Count} lightmapped meshes into {groups.Count}, with one {shared.width}x{shared.height} lightmap.");
            return groups.Count;
        }

        // In rows, the tallest first.
        static Texture2D Pack(List<Piece> pieces)
        {
            var order = pieces.OrderByDescending(p => p.map.height).ThenByDescending(p => p.map.width).ToList();
            double texels = order.Sum(p => (double)(p.map.width + 2 * Border) * (p.map.height + 2 * Border));
            int width = Mathf.Max(Mathf.NextPowerOfTwo((int)System.Math.Sqrt(texels)), Mathf.NextPowerOfTwo(order.Max(p => p.map.width) + 2 * Border));
            int x = 0, y = 0, row = 0;
            foreach (var p in order)
            {
                int w = p.map.width + 2 * Border, h = p.map.height + 2 * Border;
                if (x + w > width) (x, y, row) = (0, y + row, 0);
                p.at = new RectInt(x + Border, y + Border, p.map.width, p.map.height);
                (x, row) = (x + w, Mathf.Max(row, h));
            }
            int height = (y + row + 3) / 4 * 4;
            if (width > Widest || height > Widest) throw new System.InvalidOperationException($"The joined lightmap would be {width}x{height}. Lower the lightmap budget.");
            var to = new Color[width * height];
            foreach (var p in order)
            {
                var from = p.map.GetPixels();
                for (int j = -Border; j < p.at.height + Border; j++)
                    for (int i = -Border; i < p.at.width + Border; i++)
                        to[(p.at.y + j) * width + p.at.x + i] = from[Mathf.Clamp(j, 0, p.at.height - 1) * p.at.width + Mathf.Clamp(i, 0, p.at.width - 1)];
            }
            var shared = new Texture2D(width, height, TextureFormat.RGBAHalf, false, true) { name = "Joined (baked lighting)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            shared.SetPixels(to);
            shared.Apply(false, false);
            return shared;
        }

        static Mesh Join(List<(Piece piece, int sub)> group, Texture2D shared)
        {
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            var colours = new List<Color32>();
            var uv = new List<Vector2>();
            var light = new List<Vector2>();
            var triangles = new List<int>();
            bool anyTangents = group.Any(g => g.piece.mesh.HasVertexAttribute(VertexAttribute.Tangent)), anyColours = group.Any(g => g.piece.mesh.HasVertexAttribute(VertexAttribute.Color));
            foreach (var (piece, sub) in group)
            {
                var m = piece.mesh;
                var (p, n, t, c, a, b) = (m.vertices, m.normals, m.tangents, m.colors32, m.uv, m.uv2);
                var turn = piece.place.inverse.transpose; // for normals, however it's stretched
                bool mirrored = piece.place.determinant < 0;
                var scale = new Vector2((float)piece.at.width / shared.width, (float)piece.at.height / shared.height);
                var offset = new Vector2((float)piece.at.x / shared.width, (float)piece.at.y / shared.height);
                var moved = new Dictionary<int, int>(); // only the corners that this material uses
                var corners = m.GetTriangles(sub);
                for (int i = 0; i < corners.Length; i++)
                {
                    int k = corners[mirrored ? i / 3 * 3 + 2 - i % 3 : i];
                    if (!moved.TryGetValue(k, out int to))
                    {
                        moved[k] = to = positions.Count;
                        positions.Add(piece.place.MultiplyPoint3x4(p[k]));
                        normals.Add(turn.MultiplyVector(n[k]).normalized);
                        if (anyTangents)
                        {
                            var along = t.Length > 0 ? (Vector3)t[k] : Vector3.right;
                            along = piece.place.MultiplyVector(along).normalized;
                            tangents.Add(new Vector4(along.x, along.y, along.z, (t.Length > 0 ? t[k].w : 1f) * (mirrored ? -1f : 1f)));
                        }
                        if (anyColours) colours.Add(c.Length > 0 ? c[k] : new Color32(255, 255, 255, 255));
                        uv.Add(a.Length > 0 ? a[k] : Vector2.zero);
                        light.Add(Vector2.Scale(b[k], scale) + offset);
                    }
                    triangles.Add(to);
                }
            }
            var mesh = new Mesh { indexFormat = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            if (anyTangents) mesh.SetTangents(tangents);
            if (anyColours) mesh.SetColors(colours);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, light);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
            return mesh;
        }
    }
}
