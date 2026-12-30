using System;
using System.Collections.Generic;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Editor
{
    /// <summary>Bake a curtain facing local +Z with the origin at pool level below the lip.</summary>
    public static class PSXWaterfall
    {
        /// <summary>Use the woodland stream spray density per metre of lip.</summary>
        public static Mesh Build(float width, float height, float reach) =>
            Build(width, height, reach, Mathf.CeilToInt(width * 24), Mathf.CeilToInt(width * 12));

        // Keep the original parameter name for recipes using named arguments.
        public static Mesh Build(float width, float height, float reach, int drops = 96, int mist = 24)
        {
            if (float.IsInfinity(width) || float.IsInfinity(height) || float.IsInfinity(reach) ||
                !(width > 0 && height > 0 && reach >= 0) || drops < 0 || mist < 0 || (long)drops + mist > 15000)
                throw new ArgumentException("Invalid waterfall dimensions or particle count.");

            var vertices = new List<Vector3>();
            var data = new List<Vector4>();
            var triangles = new List<int>();
            void Quad(int a, int stride)
            {
                triangles.Add(a); triangles.Add(a + stride); triangles.Add(a + 1);
                triangles.Add(a + 1); triangles.Add(a + stride); triangles.Add(a + stride + 1);
            }

            // Equal flight times give the texture a natural acceleration under gravity.
            const int rows = 20;
            float duration = Mathf.Sqrt(2 * height / 9.81f);
            for (int row = 0; row <= rows; row++)
            {
                float t = (float)row / rows;
                if (row < rows) Quad(vertices.Count, 2);
                for (int side = 0; side < 2; side++)
                {
                    vertices.Add(new Vector3((side - .5f) * width, height * (1 - t * t), t * reach));
                    data.Add(new Vector4(side, t, width, duration));
                }
            }

            // Negative W identifies billboard type. Seeds are stable across bakes.
            var random = new System.Random(73);
            float Next() => (float)random.NextDouble();
            for (int i = 0; i < drops + mist; i++)
            {
                var center = new Vector3((Next() - .5f) * width, 0, reach + Next() * .091f);
                float seed = Next();
                Quad(vertices.Count, 2);
                for (int corner = 0; corner < 4; corner++)
                {
                    vertices.Add(center);
                    data.Add(new Vector4(corner % 2, corner / 2, seed, i < drops ? -1 : -2));
                }
            }
            var mesh = new Mesh { name = "Classic waterfall" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, data);
            mesh.SetTriangles(triangles, 0);
            var bounds = mesh.bounds;
            bounds.Expand(6);
            mesh.bounds = bounds;
            return mesh;
        }
    }
}
