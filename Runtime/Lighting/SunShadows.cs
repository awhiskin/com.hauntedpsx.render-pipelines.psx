using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Lighting
{
    /// <summary>
    /// Sunlight with live shadows, for a scene whose bake leaves the sun to it (<see cref="VertexLightBaker.liveSun"/>). The sun never moves,
    /// so what stands still is drawn once for the whole scene, and again in more detail round the camera each time that has gone a few
    /// metres. Only what moves is drawn every frame, once it has been given to <see cref="Add"/>.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [AddComponentMenu("Rendering/HPSXRP/Sun Shadows")]
    public sealed class SunShadows : MonoBehaviour
    {
        [Tooltip("The scene's directional light.")]
        public Light sun;
        [Tooltip("Hidden/HauntedPS1/SunDepth. It's named here so that builds have it.")]
        public Shader depth;
        [Tooltip("How far (m) from the camera shadows have more detail, and people and vehicles have one.")]
        [Min(5f)] public float near = 45f;

        const int FarWide = 8192, FarHigh = 4096, NearWide = 2048, NearHigh = 1024;
        const float Step = 6f; // metres the camera goes before what's near it is drawn again
        const float Deep = 160f; // metres towards the sun and away from it that count as near

        sealed class Caster
        {
            public Renderer renderer; // or, for the ground, a mesh
            public Mesh mesh;
            public Bounds bounds;
            public Material[] materials;
        }

        // Copies of one mesh that stand still. A draw for each of thousands of plants would make a stutter of the frame that has them.
        sealed class Copies
        {
            public Mesh mesh;
            public Material material;
            public readonly List<Matrix4x4> places = new List<Matrix4x4>();
            public readonly List<Vector4> balls = new List<Vector4>(); // around each
        }

        sealed class Mover
        {
            public Transform root;
            public int parts = -1;
            public readonly List<Caster> casters = new List<Caster>();
        }

        static readonly List<Mover> Movers = new List<Mover>();
        static readonly List<SunShadows> Working = new List<SunShadows>();
        static readonly int On = Shader.PropertyToID("_LiveSunOn"), Colour = Shader.PropertyToID("_LiveSunColor"), Towards = Shader.PropertyToID("_LiveSunDirection"),
            View = Shader.PropertyToID("_SunView"), MainTex = Shader.PropertyToID("_MainTex"), Cut = Shader.PropertyToID("_Cut"),
            FarMap = Shader.PropertyToID("_SunFarMap"), FarMatrix = Shader.PropertyToID("_SunFarMatrix"), FarTexel = Shader.PropertyToID("_SunFarTexel"),
            NearMap = Shader.PropertyToID("_SunNearMap"), NearMatrix = Shader.PropertyToID("_SunNearMatrix"), NearTexel = Shader.PropertyToID("_SunNearTexel"),
            Places = Shader.PropertyToID("_SunCopies"), First = Shader.PropertyToID("_SunFirstCopy");

        readonly List<Caster> _still = new List<Caster>();
        readonly Dictionary<MeshRenderer, Caster> _direct = new Dictionary<MeshRenderer, Caster>();
        readonly Dictionary<(Mesh, Material), Copies> _copies = new Dictionary<(Mesh, Material), Copies>();
        readonly List<Matrix4x4> _shown = new List<Matrix4x4>();
        readonly List<(Copies, int, int)> _draws = new List<(Copies, int, int)>();
        readonly List<Material> _shared = new List<Material>();
        Material _earth;
        Caster _hills;
        Bounds _all;
        bool _any;
        GraphicsBuffer _places;
        readonly Dictionary<Material, Material> _depths = new Dictionary<Material, Material>(), _together = new Dictionary<Material, Material>();
        RenderTexture _far, _nearStill, _near;
        Matrix4x4 _nearView;
        Vector3 _nearMiddle;
        Mesh _ground;
        CommandBuffer _cmd;
        bool _again, _redraw, _nearAgain;

        /// <summary>Everything drawn under it casts a shadow from now on, wherever it goes and whatever it holds.</summary>
        public static void Add(Transform root)
        {
            Movers.RemoveAll(m => !m.root); // on a map without live sun nothing else does
            Movers.Add(new Mover { root = root });
        }

        /// <summary>Something that stood still has come, gone or changed, so the next frame draws all of it again.</summary>
        public void Again() => _again = true;

        /// <summary>The same for a whole scene, if it has live sun.</summary>
        public static void Changed(UnityEngine.SceneManagement.Scene scene)
        {
            foreach (var it in Working) if (it.gameObject.scene == scene) it.Again();
        }

        /// <summary>Only the mesh on this stationary renderer changed. DrawRenderer reads it again on the next draw.</summary>
        public static void MeshChanged(MeshRenderer renderer)
        {
            var scene = renderer.gameObject.scene;
            foreach (var it in Working)
            {
                if (it.gameObject.scene != scene || it._again) continue;
                // Instanced copies store the mesh itself. They and any change to the caster list need a full collection.
                if (it.CanRedraw(renderer)) it._redraw = true;
                else it.Again();
            }
        }

        bool CanRedraw(MeshRenderer renderer)
        {
            if (!_direct.TryGetValue(renderer, out var caster) || !renderer.enabled || !renderer.gameObject.activeInHierarchy
                || renderer.shadowCastingMode == ShadowCastingMode.Off || renderer.bounds != caster.bounds) return false;
            renderer.GetSharedMaterials(_shared);
            if (_shared.Count != caster.materials.Length) return false;
            for (int i = 0; i < _shared.Count; i++)
                if (Depth(_shared[i]) != caster.materials[i]) return false;
            return true;
        }

        void OnEnable()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            _cmd = new CommandBuffer { name = "Sun shadows" };
            Working.Add(this);
            _again = true;
            RenderPipelineManager.beginCameraRendering += Draw;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.hierarchyChanged += Again;
#endif
        }

        void OnDisable()
        {
            if (_cmd == null) return;
            Working.Remove(this);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.hierarchyChanged -= Again;
#endif
            RenderPipelineManager.beginCameraRendering -= Draw;
            Shader.SetGlobalFloat(On, 0f);
            foreach (var map in new[] { _far, _nearStill, _near }) if (map) { map.Release(); CoreUtils.Destroy(map); }
            foreach (var m in _depths.Values) CoreUtils.Destroy(m);
            foreach (var m in _together.Values) CoreUtils.Destroy(m);
            _together.Clear();
            foreach (var c in _still) if (c.mesh) CoreUtils.Destroy(c.materials[0]);
            CoreUtils.Destroy(_ground);
            _hills = null;
            _depths.Clear();
            _still.Clear();
            _direct.Clear();
            _copies.Clear();
            _places?.Dispose();
            _places = null;
            _cmd.Release();
            (_cmd, _far, _nearStill, _near) = (null, null, null, null);
        }

        static RenderTexture Map(string name, int width, int height) => new RenderTexture(width, height, 16, RenderTextureFormat.Shadowmap)
            { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };

        // Nothing for what's see-through. The soft fringes of leaves are, and the solid ones under them cast.
        Material Depth(Material from)
        {
            if (!from) return null;
            if (_depths.TryGetValue(from, out var made)) return made;
            if (from.renderQueue > (int)RenderQueue.GeometryLast) return _depths[from] = null;
            made = new Material(depth) { hideFlags = HideFlags.HideAndDontSave };
            if (from.renderQueue >= (int)RenderQueue.AlphaTest && from.HasProperty(MainTex) && from.GetTexture(MainTex))
            {
                made.SetTexture(MainTex, from.GetTexture(MainTex));
                made.SetTextureScale(MainTex, from.GetTextureScale(MainTex));
                made.SetTextureOffset(MainTex, from.GetTextureOffset(MainTex));
                made.SetFloat(Cut, 0.5f);
            }
            return _depths[from] = made;
        }

        Caster Make(Renderer r)
        {
            if (r.shadowCastingMode == ShadowCastingMode.Off || !(r is MeshRenderer || r is SkinnedMeshRenderer)) return null;
            var shared = r.sharedMaterials;
            var materials = new Material[shared.Length];
            bool any = false;
            for (int i = 0; i < shared.Length; i++) any |= materials[i] = Depth(shared[i]);
            return any ? new Caster { renderer = r, bounds = r.bounds, materials = materials } : null;
        }

        // Whether it's one of the copies of a mesh. Unity's static batching has taken what's drawn of some.
        bool Copy(MeshRenderer r)
        {
            if (!SystemInfo.supportsComputeShaders || r.isPartOfStaticBatch || r.shadowCastingMode == ShadowCastingMode.Off || !r.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) return false;
            r.GetSharedMaterials(_shared);
            // The first is enough to tell them apart, once the rest has been seen to cast nothing.
            var first = _shared.Count > 0 ? Depth(_shared[0]) : null;
            if (!first || filter.sharedMesh.subMeshCount != 1) return false;
            for (int i = 1; i < _shared.Count; i++) if (Depth(_shared[i])) return false;
            if (!_copies.TryGetValue((filter.sharedMesh, first), out var copies))
                _copies[(filter.sharedMesh, first)] = copies = new Copies { mesh = filter.sharedMesh, material = Together(first) };
            var b = r.bounds;
            copies.places.Add(r.localToWorldMatrix);
            copies.balls.Add(new Vector4(b.center.x, b.center.y, b.center.z, b.extents.magnitude));
            Include(b);
            return true;
        }

        void Include(Bounds b)
        {
            if (_any) _all.Encapsulate(b); else _all = b;
            _any = true;
        }

        void Collect()
        {
            _still.Clear();
            _direct.Clear();
            _copies.Clear();
            _any = false;
            var moving = new HashSet<Transform>();
            foreach (var m in Movers) if (m.root) moving.Add(m.root);
            bool Moves(Transform t)
            {
                for (; t; t = t.parent) if (moving.Contains(t)) return true;
                return false;
            }
            foreach (var root in gameObject.scene.GetRootGameObjects())
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!r.enabled || Moves(r.transform) || Copy(r) || !(Make(r) is { } caster)) continue;
                    _still.Add(caster);
                    _direct.Add(r, caster);
                    Include(caster.bounds);
                }
            int count = 0;
            foreach (var c in _copies.Values) count += c.places.Count;
            if (count > 0 && (_places == null || _places.count < count))
            {
                _places?.Dispose();
                _places = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 64);
            }
            var terrain = Terrain.activeTerrain;
            if (terrain && terrain.gameObject.scene == gameObject.scene) _still.Add(Ground(terrain));
        }

        // Hills cast shadows too. It's a little low, so that the ground doesn't shade itself.
        Caster Ground(Terrain terrain)
        {
            // While playing it never changes, and there's a lot of it to work out.
            if (Application.isPlaying && _hills != null) return _hills;
            const int n = 401;
            const float low = 0.35f;
            if (!_ground) _ground = new Mesh { name = "Ground for sun shadows", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            var data = terrain.terrainData;
            var points = new Vector3[n * n];
            var triangles = new int[(n - 1) * (n - 1) * 6];
            for (int z = 0, k = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    float u = x / (n - 1f), v = z / (n - 1f);
                    int i = z * n + x;
                    points[i] = terrain.transform.position + new Vector3(u * data.size.x, data.GetInterpolatedHeight(u, v) - low, v * data.size.z);
                    if (x == n - 1 || z == n - 1) continue;
                    (triangles[k], triangles[k + 1], triangles[k + 2], triangles[k + 3], triangles[k + 4], triangles[k + 5]) = (i, i + n, i + 1, i + 1, i + n, i + n + 1);
                    k += 6;
                }
            _ground.Clear();
            _ground.vertices = points;
            _ground.triangles = triangles;
            if (!_earth) _earth = new Material(depth) { hideFlags = HideFlags.HideAndDontSave };
            return _hills = new Caster { mesh = _ground, bounds = _ground.bounds, materials = new[] { _earth } };
        }

        Matrix4x4 From(Vector3 at) => Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(at, sun.transform.rotation, Vector3.one).inverse;

        static Bounds Seen(Matrix4x4 view, Bounds b)
        {
            var seen = new Bounds(view.MultiplyPoint3x4(b.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
                seen.Encapsulate(view.MultiplyPoint3x4(b.min + Vector3.Scale(b.size, new Vector3(i & 1, i >> 1 & 1, i >> 2))));
            return seen;
        }

        static Matrix4x4 ToMap(Matrix4x4 projection, Matrix4x4 view) =>
            Matrix4x4.TRS(new Vector3(0.5f, 0.5f, 0), Quaternion.identity, new Vector3(0.5f, 0.5f, 1)) * GL.GetGPUProjectionMatrix(projection, false) * view;

        void Cast(Caster c)
        {
            if (c.mesh) _cmd.DrawMesh(c.mesh, Matrix4x4.identity, c.materials[0]);
            else if (c.renderer)
                for (int i = 0; i < c.materials.Length; i++)
                    if (c.materials[i]) _cmd.DrawRenderer(c.renderer, c.materials[i], i);
        }

        // Those that reach into a box as the sun sees it, or all of them.
        void CastCopies(Matrix4x4 view, Vector3? box)
        {
            _shown.Clear();
            _draws.Clear();
            foreach (var c in _copies.Values)
            {
                int from = _shown.Count;
                if (box is { } reach)
                    for (int i = 0; i < c.balls.Count; i++)
                    {
                        var ball = c.balls[i];
                        var at = view.MultiplyPoint3x4(ball);
                        if (Mathf.Abs(at.x) < reach.x + ball.w && Mathf.Abs(at.y) < reach.y + ball.w && Mathf.Abs(at.z) < reach.z + ball.w) _shown.Add(c.places[i]);
                    }
                else _shown.AddRange(c.places);
                if (_shown.Count > from) _draws.Add((c, from, _shown.Count - from));
            }
            if (_shown.Count == 0) return;
            _cmd.SetBufferData(_places, _shown);
            _cmd.SetGlobalBuffer(Places, _places);
            foreach (var (c, from, count) in _draws)
            {
                _cmd.SetGlobalInt(First, from);
                _cmd.DrawMeshInstancedProcedural(c.mesh, 0, c.material, 0, count);
            }
        }

        // The same with the copies' keyword. What's drawn alone has it without.
        Material Together(Material alone)
        {
            if (_together.TryGetValue(alone, out var made)) return made;
            made = new Material(alone) { hideFlags = HideFlags.HideAndDontSave };
            made.EnableKeyword("_COPIES");
            return _together[alone] = made;
        }

        void DrawAll()
        {
            if (_again) Collect();
            var all = _any ? _all : new Bounds(transform.position, Vector3.one * near);
            var view = From(all.center);
            var seen = Seen(view, all);
            var projection = Matrix4x4.Ortho(seen.min.x, seen.max.x, seen.min.y, seen.max.y, -seen.max.z - 5f, -seen.min.z + 5f);
            _cmd.SetRenderTarget(_far);
            _cmd.ClearRenderTarget(true, false, Color.clear);
            _cmd.SetGlobalMatrix(View, GL.GetGPUProjectionMatrix(projection, true) * view);
            foreach (var c in _still) Cast(c);
            CastCopies(view, null);
            Shader.SetGlobalMatrix(FarMatrix, ToMap(projection, view));
            Shader.SetGlobalVector(FarTexel, new Vector4(1f / FarWide, 1f / FarHigh, Mathf.Max(seen.size.x / FarWide, seen.size.y / FarHigh), 1f));
            _nearAgain = true;
        }

        void DrawNear(Camera camera)
        {
            float wide = near + Step, high = near * 0.45f + Step;
            var to = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
            var middle = camera.transform.position + to * (near * 0.55f);
            if (_nearAgain || (middle - _nearMiddle).sqrMagnitude > Step * Step)
            {
                // It only ever moves by whole texels, or the edges of shadows would crawl.
                var turn = sun.transform.rotation;
                var flat = Quaternion.Inverse(turn) * middle;
                float x = 2f * wide / NearWide, y = 2f * high / NearHigh;
                var view = From(turn * new Vector3(Mathf.Round(flat.x / x) * x, Mathf.Round(flat.y / y) * y, flat.z));
                var projection = Matrix4x4.Ortho(-wide, wide, -high, high, -Deep, Deep);
                _nearView = GL.GetGPUProjectionMatrix(projection, true) * view;
                (_nearMiddle, _nearAgain) = (middle, false);
                Shader.SetGlobalMatrix(NearMatrix, ToMap(projection, view));
                _cmd.SetRenderTarget(_nearStill);
                _cmd.ClearRenderTarget(true, false, Color.clear);
                _cmd.SetGlobalMatrix(View, _nearView);
                var box = new Bounds(Vector3.zero, new Vector3(2f * wide, 2f * high, 2f * Deep));
                foreach (var c in _still) if (Seen(view, c.bounds).Intersects(box)) Cast(c);
                CastCopies(view, box.extents);
            }
            _cmd.CopyTexture(_nearStill, _near);
            _cmd.SetRenderTarget(_near);
            _cmd.SetGlobalMatrix(View, _nearView);
            for (int i = Movers.Count - 1; i >= 0; i--)
            {
                var m = Movers[i];
                if (!m.root) { Movers.RemoveAt(i); continue; }
                if (!m.root.gameObject.activeInHierarchy || (m.root.position - middle).sqrMagnitude > (wide + Step) * (wide + Step)) continue;
                if (m.parts != m.root.hierarchyCount)
                {
                    m.parts = m.root.hierarchyCount;
                    m.casters.Clear();
                    foreach (var r in m.root.GetComponentsInChildren<Renderer>(true)) if (Make(r) is { } caster) m.casters.Add(caster);
                }
                foreach (var c in m.casters) if (c.renderer && c.renderer.enabled && !c.renderer.forceRenderingOff && c.renderer.gameObject.activeInHierarchy) Cast(c);
            }
        }

        void Draw(ScriptableRenderContext context, Camera camera)
        {
            if (!sun || !depth) return;
            _cmd.Clear();
            if (!_far) (_far, _nearStill, _near) = (Map("Sun shadows", FarWide, FarHigh), Map("Sun shadows near, still", NearWide, NearHigh), Map("Sun shadows near", NearWide, NearHigh));
            // A lost graphics device takes the maps with it.
            if (!_far.IsCreated() || !_nearStill.IsCreated() || !_near.IsCreated())
            {
                _far.Create(); _nearStill.Create(); _near.Create();
                _again = true;
            }
            if (_again || _redraw) DrawAll();
            _again = _redraw = false;
            // One camera has the detail. Any other, such as the scene view's, does with the map of everything.
            bool close = Application.isPlaying && camera.cameraType == CameraType.Game && camera.CompareTag("MainCamera");
            if (close) DrawNear(camera);
            Shader.SetGlobalTexture(FarMap, _far);
            Shader.SetGlobalTexture(NearMap, _near);
            Shader.SetGlobalVector(NearTexel, new Vector4(1f / NearWide, 1f / NearHigh, 2f * (near + Step) / NearWide, close ? 1f : 0f));
            Shader.SetGlobalVector(Towards, -sun.transform.forward);
            // As the bake has it.
            var tint = sun.color * (sun.useColorTemperature && GraphicsSettings.lightsUseColorTemperature ? Mathf.CorrelatedColorTemperatureToRGB(sun.colorTemperature) : Color.white);
            Shader.SetGlobalVector(Colour, GraphicsSettings.lightsUseLinearIntensity ? tint.linear * sun.intensity : (tint * sun.intensity).linear);
            Shader.SetGlobalFloat(On, sun.isActiveAndEnabled ? 1f : 0f);
            context.ExecuteCommandBuffer(_cmd);
        }
    }
}
