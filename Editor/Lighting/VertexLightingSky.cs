using System.IO;
using System.Threading;
using HauntedPSX.RenderPipelines.PSX.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>
    /// The sky light for <see cref="VertexLightBake"/>: the light arriving from each direction, as a small
    /// latitude/longitude table (linear). It comes from the skybox the scene's HPSXRP sky volume draws (or a texture
    /// set on the baker), or else from Unity's Lighting > Environment ambient.
    /// </summary>
    public static class VertexLightingSky
    {
        public const int Width = 64, Height = 32;

        /// <summary>The sky table for <paramref name="baker"/>'s settings, and a line saying where it came from.</summary>
        public static Color[] Build(VertexLightBaker baker, out string source) =>
            Capture(baker, out source, default)();

        // Read Unity textures and render settings on the editor thread. The returned
        // function owns only pixel data and can integrate a large sky on a worker.
        internal static System.Func<Color[]> Capture(VertexLightBaker baker, out string source, CancellationToken token)
        {
            if (baker.skySource == VertexLightBaker.SkySource.SkyVolume)
            {
                var rotation = Quaternion.identity;
                var texture = baker.skyTextureOverride;
                if (texture == null) texture = SceneSkybox(baker.gameObject.scene, out rotation);
                if (texture != null)
                {
                    var table = FromTexture(texture, rotation, token, out string problem);
                    if (table != null)
                    {
                        source = $"sky texture '{texture.name}'";
                        return table;
                    }
                    Debug.LogWarning($"[Vertex Lighting] Can't use sky texture '{texture.name}': {problem} Using Unity's ambient lighting instead.", texture);
                }
                else
                    Debug.LogWarning("[Vertex Lighting] No HPSXRP sky volume in Skybox mode with a texture in the scene, and no sky texture set on the baker. Using Unity's ambient lighting instead.", baker);
            }
            source = $"Unity ambient ({RenderSettings.ambientMode})";
            var ambient = FromAmbient();
            return () => ambient;
        }

        /// <summary>The skybox texture and rotation of the highest-priority HPSXRP sky volume in <paramref name="scene"/> set to Skybox.</summary>
        static Texture SceneSkybox(Scene scene, out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            Texture best = null;
            float bestPriority = float.NegativeInfinity;
            foreach (var volume in VertexLightBake.FindAll<Volume>())
            {
                if (volume.gameObject.scene != scene || !volume.enabled || volume.sharedProfile == null) continue;
                if (!volume.sharedProfile.TryGet<SkyVolume>(out var sky) || !sky.active) continue;
                if (sky.skyMode.value != SkyVolume.SkyMode.Skybox || sky.skyboxTexture.value == null) continue;
                if (volume.priority <= bestPriority) continue;
                bestPriority = volume.priority;
                best = sky.skyboxTexture.value;
                rotation = Quaternion.Euler(sky.skyRotation.value);
            }
            return best;
        }

        /// <summary>
        /// Reads a cube texture from its source image: a strip of six square faces (+X, -X, +Y, -Y, +Z, -Z), side by
        /// side or stacked, as Unity imports a cubemap from. Returns null and a reason if it can't.
        /// </summary>
        static System.Func<Color[]> FromTexture(Texture texture, Quaternion rotation, CancellationToken token, out string problem)
        {
            string path = AssetDatabase.GetAssetPath(texture);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg")
            {
                problem = "only PNG or JPG strips of six faces are supported.";
                return null;
            }
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!image.LoadImage(File.ReadAllBytes(path)))
                {
                    problem = "its image couldn't be read.";
                    return null;
                }
                int width = image.width, height = image.height;
                if (width != height * 6 && height != width * 6)
                {
                    problem = $"it is {width}x{height}, not a 6:1 or 1:6 strip of faces.";
                    return null;
                }
                problem = null;
                var pixels = image.GetPixels();
                return () =>
                {
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
                        pixels[i] = pixels[i].linear;
                    }
                    return FromCubeStrip(pixels, width, height, rotation, token);
                };
            }
            finally
            {
                Object.DestroyImmediate(image);
            }
        }

        /// <summary>
        /// The sky table from a strip of six cube faces (linear pixels, row 0 at the bottom as Unity stores them).
        /// Each table cell averages the texels that fall in it, weighted by the solid angle they cover. The sky is
        /// turned by <paramref name="rotation"/> (HPSXRP's sky rotation). A small image leaves some cells without a
        /// texel of their own; those take the texel nearest their direction. Returns null if the image isn't a strip.
        /// </summary>
        public static Color[] FromCubeStrip(Color[] pixels, int width, int height, Quaternion rotation, CancellationToken token = default)
        {
            bool across = width == height * 6, down = height == width * 6;
            if (!across && !down) return null;
            int face = across ? height : width;
            var sum = new Color[Width * Height];
            var weight = new float[Width * Height];

            // Calls visit(direction, colour, solid-angle weight) for every texel of the strip.
            void ForEachTexel(System.Action<Vector3, Color, float> visit)
            {
                for (int f = 0; f < 6; f++)
                for (int py = 0; py < face; py++)
                for (int px = 0; px < face; px++)
                {
                    if (px == 0) token.ThrowIfCancellationRequested();
                    // Face coordinates in [-1, 1], with t = -1 at the face image's top.
                    float s = (px + 0.5f) / face * 2f - 1f;
                    float t = 1f - (py + 0.5f) / face * 2f;
                    int ix = across ? f * face + px : px;
                    int iy = across ? face - 1 - py : (5 - f) * face + (face - 1 - py); // rows count up from the bottom
                    visit(rotation * FaceDirection(f, s, t), pixels[iy * width + ix], 1f / Mathf.Pow(1f + s * s + t * t, 1.5f));
                }
            }

            ForEachTexel((dir, colour, w) =>
            {
                int cell = Cell(dir);
                sum[cell] += colour * w;
                weight[cell] += w;
            });

            var empty = new System.Collections.Generic.List<int>();
            for (int i = 0; i < weight.Length; i++)
                if (weight[i] <= 0f) empty.Add(i);
            if (empty.Count > 0)
            {
                var cellDirs = new Vector3[empty.Count];
                var best = new float[empty.Count];
                for (int e = 0; e < empty.Count; e++)
                {
                    cellDirs[e] = Direction(empty[e] % Width, empty[e] / Width);
                    best[e] = -2f;
                }
                ForEachTexel((dir, colour, w) =>
                {
                    for (int e = 0; e < cellDirs.Length; e++)
                    {
                        float d = Vector3.Dot(dir, cellDirs[e]);
                        if (d <= best[e]) continue;
                        best[e] = d;
                        sum[empty[e]] = colour;
                        weight[empty[e]] = 1f;
                    }
                });
            }

            var table = new Color[Width * Height];
            for (int i = 0; i < table.Length; i++)
            {
                var c = weight[i] > 0f ? sum[i] / weight[i] : Color.black;
                table[i] = new Color(c.r, c.g, c.b, 1f);
            }
            return table;
        }

        /// <summary>
        /// Direction of a point on cube face <paramref name="f"/> (+X, -X, +Y, -Y, +Z, -Z) at face coordinates
        /// (<paramref name="s"/> across, <paramref name="t"/> down the face image), by the usual cube-map layout.
        /// </summary>
        public static Vector3 FaceDirection(int f, float s, float t)
        {
            Vector3 d;
            switch (f)
            {
                case 0: d = new Vector3(1f, -t, -s); break;
                case 1: d = new Vector3(-1f, -t, s); break;
                case 2: d = new Vector3(s, 1f, t); break;
                case 3: d = new Vector3(s, -1f, -t); break;
                case 4: d = new Vector3(s, -t, 1f); break;
                default: d = new Vector3(-s, -t, -1f); break;
            }
            return d.normalized;
        }

        /// <summary>The sky table from Unity's Lighting > Environment ambient settings.</summary>
        static Color[] FromAmbient()
        {
            var dirs = new Vector3[Width * Height];
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                dirs[y * Width + x] = Direction(x, y);
            var colours = new Color[dirs.Length];
            switch (RenderSettings.ambientMode)
            {
                case AmbientMode.Skybox:
                    RenderSettings.ambientProbe.Evaluate(dirs, colours);
                    break;
                case AmbientMode.Trilight:
                {
                    var sky = RenderSettings.ambientSkyColor.linear;
                    var equator = RenderSettings.ambientEquatorColor.linear;
                    var ground = RenderSettings.ambientGroundColor.linear;
                    for (int i = 0; i < dirs.Length; i++)
                        colours[i] = dirs[i].y >= 0f ? Color.Lerp(equator, sky, dirs[i].y) : Color.Lerp(equator, ground, -dirs[i].y);
                    break;
                }
                default:
                {
                    var flat = RenderSettings.ambientLight.linear;
                    for (int i = 0; i < dirs.Length; i++) colours[i] = flat;
                    break;
                }
            }
            for (int i = 0; i < colours.Length; i++)
                colours[i] = new Color(Mathf.Max(0f, colours[i].r), Mathf.Max(0f, colours[i].g), Mathf.Max(0f, colours[i].b), 1f);
            return colours;
        }

        /// <summary>The direction through the middle of table cell (<paramref name="x"/>, <paramref name="y"/>); row 0 is straight up.</summary>
        public static Vector3 Direction(int x, int y)
        {
            float theta = (y + 0.5f) / Height * Mathf.PI;
            float phi = ((x + 0.5f) / Width - 0.5f) * 2f * Mathf.PI;
            float st = Mathf.Sin(theta);
            return new Vector3(st * Mathf.Cos(phi), Mathf.Cos(theta), st * Mathf.Sin(phi));
        }

        /// <summary>The table cell a unit direction falls in.</summary>
        public static int Cell(Vector3 d) => VertexLightingKernels.SkyCell(d);

        public static Color Lookup(Color[] table, Vector3 d) => table[Cell(d)];
    }
}
