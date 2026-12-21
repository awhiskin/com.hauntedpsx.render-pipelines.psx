using System;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Editor
{
    // Bake the periodic slope field once at import. Each slice is linear normal XY,
    // with a separate repeatable mip chain so distant samples never bleed across frames.
    [ScriptedImporter(2, "psxripples")]
    public sealed class PSXWaterRippleImporter : ScriptedImporter
    {
        [Serializable]
        class Spectrum
        {
            public int seed;
            public int size;
            public int frames;
        }

        public override void OnImportAsset(AssetImportContext context)
        {
            var input = JsonUtility.FromJson<Spectrum>(System.IO.File.ReadAllText(context.assetPath));
            int size = input.size, frames = input.frames;
            if ((size != 128 && size != 256) || frames < 1 || frames > 32)
                throw new ArgumentException("Use 128 or 256 texels and 1 to 32 frames.");

            var texture = new Texture2DArray(size, size, frames, TextureFormat.RG16, true, true)
            {
                name = "Water ripple normals", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat
            };
            var random = new System.Random(input.seed);
            var waves = new (int x, int y, int phase, int cycles, Vector2 slope)[72];
            for (int i = 0; i < waves.Length; ++i)
            {
                // Integer spatial and temporal frequencies close both seams and the animation loop.
                float radius = 3f * Mathf.Pow(12, i / (float)waves.Length);
                float angle = (float)random.NextDouble() * Mathf.PI * 2;
                int x = Mathf.RoundToInt(radius * Mathf.Cos(angle) * 0.65f);
                int y = Mathf.RoundToInt(radius * Mathf.Sin(angle));
                var direction = new Vector2(x, y).normalized;
                waves[i] = (x, y, random.Next(size), Mathf.RoundToInt(Mathf.Sqrt(radius / 3)),
                    direction * (0.11f / Mathf.Sqrt(1 + radius * 0.09f)));
            }

            var cosine = new float[size];
            for (int i = 0; i < size; ++i) cosine[i] = Mathf.Cos(2 * Mathf.PI * i / size);
            var data = new byte[2 * size * size];
            for (int frame = 0; frame < frames; ++frame)
            {
                int index = 0;
                for (int y = 0; y < size; ++y)
                for (int x = 0; x < size; ++x)
                {
                    Vector2 slope = Vector2.zero;
                    foreach (var wave in waves)
                    {
                        int phase = wave.x * x + wave.y * y + wave.phase + frame * size * wave.cycles / frames;
                        slope += wave.slope * cosine[phase & (size - 1)];
                    }
                    slope /= Mathf.Sqrt(1 + slope.sqrMagnitude);
                    data[index++] = (byte)Mathf.RoundToInt((slope.x + 1) * 127.5f);
                    data[index++] = (byte)Mathf.RoundToInt((slope.y + 1) * 127.5f);
                }
                texture.SetPixelData(data, 0, frame);
            }
            texture.Apply(true, true);
            context.AddObjectToAsset("normals", texture);
            context.SetMainObject(texture);
            context.AddObjectToAsset("contact", BakeContactMasks());
        }

        // Ring, turbulent foam, wake and droplet silhouette packed into one linear sample.
        static Texture2D BakeContactMasks()
        {
            const int n = 128;
            var masks = new Texture2D(n, n, TextureFormat.RGBA32, true, true)
            {
                name = "Water contact masks", wrapMode = TextureWrapMode.Clamp
            };
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) * 2 / n - 1;
                float v = (y + 0.5f) * 2 / n - 1;
                float noise = Mathf.PerlinNoise(u * 7 + 16, v * 11 + 16) * 0.65f +
                    Mathf.PerlinNoise(u * 27 + 32, v * 31 + 32) * 0.35f;
                float r = Mathf.Sqrt(u*u + v*v) + (noise - 0.5f) * 0.13f;
                float ring = Mathf.Clamp01(1 - 12 * Mathf.Abs(r - 0.82f)) +
                    0.38f * Mathf.Clamp01(1 - 15 * Mathf.Abs(r - 0.63f));
                float wake = Mathf.Clamp01(1 - Mathf.Abs(Mathf.Abs(u) - 0.55f + (noise - 0.5f) * 0.42f) * 3);
                float foam = Mathf.Clamp01((noise - 0.32f) * 3);
                float spray = Mathf.Clamp01((1 - r) * 4) * Mathf.Clamp01(noise * 2.1f);
                masks.SetPixel(x, y, new Color(ring, foam, wake, spray));
            }
            masks.Apply(true, true);
            return masks;
        }
    }
}
