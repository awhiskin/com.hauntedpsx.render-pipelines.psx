using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using HauntedPSX.RenderPipelines.PSX.Editor;
using HauntedPSX.RenderPipelines.PSX.Runtime;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>Writes vertex streams, lightmapped copies, terrain lighting and probes beside the scene.</summary>
    public static class VertexLightBakeAssets
    {
        const string LogPrefix = "[Vertex Lighting] ";

        // Automation needs the assets immediately. Inspector actions instead yield while jobs run.
        public static void Bake(VertexLightBaker baker, bool preview = false)
        {
            if (IsBaking) throw new System.InvalidOperationException("A lighting bake is already running.");
            try
            {
                BakeCore(baker, preview, false, default).GetAwaiter().GetResult();
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        static CancellationTokenSource active;
        static int progressId;
        public static bool IsBaking => active != null;
        public static string Stage { get; private set; }
        public static float Fraction { get; private set; }

        public static void Cancel() => active?.Cancel();

        public static async Task BakeAsync(VertexLightBaker baker, bool preview = false)
        {
            if (IsBaking || !baker) return;
            using var cancellation = new CancellationTokenSource();
            active = cancellation;
            progressId = Progress.Start(preview ? "Preview static lighting" : "Bake static lighting");
            Progress.RegisterCancelCallback(progressId, () => { Cancel(); return true; });
            var scene = baker.gameObject.scene;
            Stage = "Starting bake";
            Fraction = 0;
            void Closing(Scene closing, bool removing) { if (closing == scene) Cancel(); }
            void PlayChanged(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingEditMode) Cancel(); }
            UndoPropertyModification[] Edited(UndoPropertyModification[] edits)
            {
                foreach (var edit in edits)
                {
                    var obj = edit.currentValue.target;
                    if (obj is Component component && component.gameObject.scene == scene ||
                        obj is GameObject go && go.scene == scene) Cancel();
                }
                return edits;
            }

            // Do not unload managed code while a job still owns native arrays.
            EditorApplication.LockReloadAssemblies();
            EditorSceneManager.sceneClosing += Closing;
            EditorApplication.playModeStateChanged += PlayChanged;
            Undo.undoRedoPerformed += Cancel;
            Undo.postprocessModifications += Edited;
            try
            {
                await BakeCore(baker, preview, true, cancellation.Token);
            }
            catch (System.OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Debug.Log(LogPrefix + "Cancelled. Kept the previous lighting.");
            }
            finally
            {
                Undo.postprocessModifications -= Edited;
                Undo.undoRedoPerformed -= Cancel;
                EditorApplication.playModeStateChanged -= PlayChanged;
                EditorSceneManager.sceneClosing -= Closing;
                if (Progress.Exists(progressId)) Progress.Remove(progressId);
                active = null;
                EditorApplication.UnlockReloadAssemblies();
                SceneView.RepaintAll();
            }
        }

        static async Task BakeCore(VertexLightBaker baker, bool preview, bool interactive, CancellationToken token)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError(LogPrefix + "Leave play mode to bake.");
                return;
            }
            var scene = baker.gameObject.scene;
            if (string.IsNullOrEmpty(scene.path))
            {
                Debug.LogError(LogPrefix + "Save the scene before baking: the lighting is saved next to it.");
                return;
            }

            string path = DataPath(scene);
            var data = AssetDatabase.LoadAssetAtPath<VertexLightingData>(path);
            if (data == null && AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                Debug.LogError(LogPrefix + $"Cannot bake over an unrelated asset at {path}.", baker);
                return;
            }

            if (baker.bakeLightmaps)
            {
                foreach (var renderer in baker.GetComponentsInChildren<MeshRenderer>())
                {
                    if (renderer.TryGetComponent<VertexLitProxy>(out _) || !renderer.TryGetComponent<MeshFilter>(out _)) continue;
                    if (!renderer.enabled && !renderer.TryGetComponent<VertexLitMesh>(out _)) continue;
                    foreach (var material in renderer.sharedMaterials)
                        if (material != null && !material.HasProperty("_SceneLightmap"))
                        {
                            Debug.LogError(LogPrefix + $"{renderer.name} needs a PSX/PSXLit material for lightmaps. Previous bake retained.", renderer);
                            return;
                        }
                }
            }

            bool Report(string stage, float fraction)
            {
                if (!interactive) return EditorUtility.DisplayCancelableProgressBar("Baking static lighting", stage, fraction);
                Stage = stage;
                Fraction = fraction;
                if (!token.IsCancellationRequested && Progress.Exists(progressId))
                    Progress.Report(progressId, fraction, stage);
                return token.IsCancellationRequested || !baker || !scene.isLoaded || baker.gameObject.scene != scene ||
                       EditorApplication.isPlayingOrWillChangePlaymode;
            }

            var result = await VertexLightBake.ComputeCore(baker, Report, null, null, preview, interactive, token);
            if (result == null)
            {
                Debug.Log(LogPrefix + "Bake cancelled; nothing changed.");
                return;
            }

            var textures = new Dictionary<Component, Texture2D>();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                foreach (var m in result.meshes)
                {
                    if (m.lightmapSize == 0) continue;
                    textures.Add(m.renderer, LightingTexture(m.renderer.name, m.lightmapSize, m.lighting, baker.overbright));
                    if (interactive && timer.ElapsedMilliseconds > 12)
                    {
                        await Task.Yield();
                        token.ThrowIfCancellationRequested();
                        timer.Restart();
                    }
                }
                foreach (var t in result.terrains)
                    if (t.terrain.materialTemplate && t.terrain.materialTemplate.HasProperty(TerrainLightingProperty))
                        textures.Add(t.terrain, LightingTexture(t.terrain.name, t.size, t.lighting, baker.overbright));

                if (interactive)
                {
                    Report("Applying lighting", 1);
                    await Task.Yield();
                    token.ThrowIfCancellationRequested();
                }
                if (!baker || !scene.isLoaded || baker.gameObject.scene != scene || path != DataPath(scene) ||
                    EditorApplication.isPlayingOrWillChangePlaymode ||
                    result.meshes.Exists(m => !m.renderer) || result.terrains.Exists(t => !t.terrain)) return;
                timer.Restart();
                Apply(baker, scene, path, data, result, textures);
                Debug.Log(LogPrefix + $"Applied lighting in {timer.ElapsedMilliseconds} ms.");
            }
            finally
            {
                foreach (var texture in textures.Values)
                    if (texture && !EditorUtility.IsPersistent(texture)) Object.DestroyImmediate(texture);
                foreach (var m in result.meshes)
                    if ((m.cut || m.lightmapSize > 0) && m.source && !EditorUtility.IsPersistent(m.source))
                        Object.DestroyImmediate(m.source);
            }
        }

        /// <summary>
        /// Puts <paramref name="from"/>'s geometry into <paramref name="to"/>, keeping its asset identity. Not
        /// CopySerialized: that leaves the GPU copy with the old UV2, so a lightmap that changed size reads scrambled.
        /// </summary>
        static void CopyMesh(Mesh from, Mesh to)
        {
            to.Clear();
            to.name = from.name;
            to.indexFormat = from.indexFormat;
            to.SetVertices(from.vertices);
            to.SetNormals(from.normals);
            to.SetTangents(from.tangents);
            to.SetColors(from.colors32);
            for (int channel = 0; channel < 8; channel++)
            {
                var attribute = VertexAttribute.TexCoord0 + channel;
                if (!from.HasVertexAttribute(attribute)) continue;
                if (from.GetVertexAttributeDimension(attribute) <= 2)
                {
                    var uv = new List<Vector2>();
                    from.GetUVs(channel, uv);
                    to.SetUVs(channel, uv);
                }
                else
                {
                    var uv = new List<Vector4>();
                    from.GetUVs(channel, uv);
                    to.SetUVs(channel, uv);
                }
            }
            to.subMeshCount = from.subMeshCount;
            for (int sub = 0; sub < from.subMeshCount; sub++)
                to.SetIndices(from.GetIndices(sub, false), from.GetTopology(sub), sub, false, (int)from.GetBaseVertex(sub));
            to.bounds = from.bounds;
        }

        static void Apply(VertexLightBaker baker, Scene scene, string path, VertexLightingData data,
            VertexLightBake.Result result, Dictionary<Component, Texture2D> textures)
        {
            // No yields during the swap. The old scene stays lit while preparing the new assets.
            var dirty = new HashSet<Object>();
            // Keep the file IDs referenced by the last saved scene on a lightmap rebake.
            // Match by renderer, since multiple instances can share both a name and a mesh.
            var retained = new HashSet<Object>();
            foreach (var m in result.meshes)
            {
                if (m.lightmapSize == 0 || !m.renderer.TryGetComponent<VertexLitMesh>(out var lit) ||
                    !lit.proxy || !lit.proxy.TryGetComponent<VertexLitProxy>(out var previous) ||
                    !previous.Lightmap || !lit.proxy.TryGetComponent<MeshFilter>(out var filter) ||
                    !filter.sharedMesh || AssetDatabase.GetAssetPath(previous.Lightmap) != path ||
                    AssetDatabase.GetAssetPath(filter.sharedMesh) != path ||
                    retained.Contains(previous.Lightmap) || retained.Contains(filter.sharedMesh)) continue;

                var oldMesh = filter.sharedMesh;
                var oldTexture = previous.Lightmap;
                CopyMesh(m.source, oldMesh);
                EditorUtility.CopySerialized(textures[m.renderer], oldTexture);
                oldTexture.Apply(false, false);
                EditorUtility.SetDirty(oldMesh);
                EditorUtility.SetDirty(oldTexture);
                retained.Add(oldMesh);
                retained.Add(oldTexture);
                Object.DestroyImmediate(m.source);
                Object.DestroyImmediate(textures[m.renderer]);
                m.source = oldMesh;
                textures[m.renderer] = oldTexture;
            }
            Restore(scene);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<VertexLightingData>();
                AssetDatabase.CreateAsset(data, path);
            }
            else
            {
                // Preserve the main asset GUID when switching modes.
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (asset != null && asset != data && !retained.Contains(asset)) Object.DestroyImmediate(asset, true);
            }
            data.probes = result.probes;
            EditorUtility.SetDirty(data);
            baker.lightingData = result.probes != null ? data : null;
            baker.bakedSun = result.probeSun;
            PrefabUtility.RecordPrefabInstancePropertyModifications(baker);
            EditorUtility.SetDirty(baker);

            var lightmapped = new List<VertexLitProxy>();
            var materials = new HashSet<Material>();
            foreach (var m in result.meshes)
            {
                if (m.lightmapSize > 0)
                {
                    var texture = textures[m.renderer];
                    if (!retained.Contains(texture)) AssetDatabase.AddObjectToAsset(texture, data);
                    lightmapped.Add(AddProxy(m, null, data, texture, baker.receiveLocalLights));
                    continue;
                }
                var colours = new Color32[m.lighting.Length];
                for (int i = 0; i < colours.Length; i++)
                    colours[i] = VertexLightingMath.Encode(m.lighting[i], baker.overbright);
                if (m.cut)
                {
                    AddProxy(m, colours, data);
                    foreach (var mat in m.renderer.sharedMaterials)
                        if (mat != null) materials.Add(mat);
                    continue;
                }
                var stream = ColourStream(m.source, colours);
                AssetDatabase.AddObjectToAsset(stream, data);

                m.renderer.additionalVertexStreams = stream;
                PrefabUtility.RecordPrefabInstancePropertyModifications(m.renderer);
                var lit = m.renderer.gameObject.AddComponent<VertexLitMesh>();
                lit.sourceMesh = m.source;
                PrefabUtility.RecordPrefabInstancePropertyModifications(lit);
                foreach (var mat in m.renderer.sharedMaterials)
                    if (mat != null) materials.Add(mat);
            }
            foreach (var t in result.terrains)
            {
                var material = t.terrain.materialTemplate;
                if (material == null || !material.HasProperty(TerrainLightingProperty))
                {
                    Debug.LogWarning(LogPrefix + $"Terrain '{t.terrain.name}' does not expose _BakedLightingTex, so its baked lighting can't show.", t.terrain);
                    continue;
                }
                var texture = textures[t.terrain];
                AssetDatabase.AddObjectToAsset(texture, data);
                Undo.RecordObject(material, "Vertex lighting terrain");
                material.SetTexture(TerrainLightingProperty, texture);
                if (material.HasProperty("_UseBakedLightingTex")) material.SetFloat("_UseBakedLightingTex", 1f);
                SetLocalLights(material, baker.receiveLocalLights);
                SetLightingFlags(material, baked: false, dynamic: false);
                EditorUtility.SetDirty(material);
                dirty.Add(material);
                RefreshTerrain(t.terrain);
            }

            int changed = 0;
            foreach (var mat in materials)
                if (SetUpMaterial(mat, baker.receiveLocalLights)) { dirty.Add(mat); changed++; }
            int volumes = SetUpVolumes(scene, baker.overbright, dirty);
            AssetDatabase.SaveAssetIfDirty(data);
            foreach (var asset in dirty) AssetDatabase.SaveAssetIfDirty(asset);
            // Importing the asset can invalidate the texture handle in a property block
            // while leaving its enable flag set. Bind again after all imports finish.
            foreach (var proxy in lightmapped) proxy.SetLightmap(proxy.Lightmap);
            EditorSceneManager.MarkSceneDirty(scene);

            if (result.probes != null)
                Debug.Log(LogPrefix + $"Dynamic probes: {result.probes.DetailedBlocks:N0} detailed blocks, {result.probes.Bytes / 1024f:N1} KiB packed.");
            Debug.Log(LogPrefix + (result.preview ? "Preview: " : "") + $"Baked {result.meshes.Count} meshes and {result.terrains.Count} terrain(s) ({result.vertices:N0} points lit, {result.rays / 1e6:F1}M rays, sky from {result.skySource}) in {result.seconds:F1}s into {path}." +
                      (result.lightmapTexels > 0 ? $" Lightmaps: {result.lightmapTexels / 1e6:F2}M texels at {result.lightmapDensity:F2} per metre (most {baker.texelsPerMetre:0.##}{(baker.lightmapBudget > 0f ? $", budget {baker.lightmapBudget:0.##}M" : "")})." : "") +
                      (result.stitchSeconds > 0 ? $" Stitched {result.stitchedEdges:N0} edges in {result.stitchSeconds * 1000:F2} ms." : "") +
                      $" Burst: {(result.burst ? "on" : "OFF, running as plain C#")}. Times: {result.timings}." +
                      (changed > 0 ? $" Set {changed} material(s) to vertex colour lighting." : ""));
            if (volumes == 0)
                Debug.LogWarning(LogPrefix + $"No lighting volume in the scene to set up: add HauntedPS1/LightingVolume to a volume profile and set Vertex Color Lighting Multiplier to {baker.overbright}, or the baked lighting won't show.");
        }

        /// <summary>
        /// Puts the original meshes back in <paramref name="scene"/>, deletes its baked lighting and returns the baked
        /// materials to Unity lightmaps and realtime lights.
        /// </summary>
        public static void Clear(Scene scene)
        {
            if (IsBaking || string.IsNullOrEmpty(scene.path)) return;
            foreach (var baker in VertexLightBake.FindAll<VertexLightBaker>(FindObjectsInactive.Include))
            {
                if (baker.gameObject.scene != scene) continue;
                baker.lightingData = null;
                baker.bakedSun = null;
                PrefabUtility.RecordPrefabInstancePropertyModifications(baker);
                EditorUtility.SetDirty(baker);
            }
            var materials = new HashSet<Material>();
            foreach (var lit in VertexLightBake.FindAll<VertexLitMesh>(FindObjectsInactive.Include))
                if (lit.gameObject.scene == scene && lit.TryGetComponent<MeshRenderer>(out var r) &&
                    !(lit.proxy != null && lit.proxy.TryGetComponent<VertexLitProxy>(out var proxy) && proxy.Lightmap != null))
                    foreach (var m in r.sharedMaterials)
                        if (m != null) materials.Add(m);
            foreach (var m in materials)
            {
                if (!m.HasProperty("_VertexColorMode") || !m.HasProperty("_LightingBaked")) continue;
                Undo.RecordObject(m, "Clear vertex lighting");
                SetLocalLights(m, false);
                m.SetFloat("_VertexColorMode", (float)PSXMaterialUtils.VertexColorMode.Disabled);
                m.SetFloat("_LightingBaked", 1f);
                m.SetFloat("_LightingDynamic", 1f);
                PSXMaterialUtils.SetMaterialKeywords(m);
                EditorUtility.SetDirty(m);
            }
            foreach (var t in VertexLightBake.FindAll<Terrain>(FindObjectsInactive.Include))
            {
                var m = t.materialTemplate;
                if (t.gameObject.scene != scene || m == null || !m.HasProperty(TerrainLightingProperty) || m.GetTexture(TerrainLightingProperty) == null) continue;
                Undo.RecordObject(m, "Clear vertex lighting");
                SetLocalLights(m, false);
                m.SetTexture(TerrainLightingProperty, null);
                if (m.HasProperty("_UseBakedLightingTex")) m.SetFloat("_UseBakedLightingTex", 0f);
                SetLightingFlags(m, baked: true, dynamic: true);
                EditorUtility.SetDirty(m);
                RefreshTerrain(t);
            }

            Restore(scene);
            string path = DataPath(scene);
            if (AssetDatabase.LoadAssetAtPath<VertexLightingData>(path) != null) AssetDatabase.DeleteAsset(path);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log(LogPrefix + "Cleared the baked lighting.");
        }

        const string TerrainLightingProperty = "_BakedLightingTex";

        /// <summary>Linear lighting / overbright as a linear half-float texture, one texel per sample.</summary>
        static Texture2D LightingTexture(string name, int size, Color[] lighting, float overbright)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBAHalf, false, true)
            {
                name = name + " (baked lighting)",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color[lighting.Length];
            float inv = 1f / overbright;
            for (int i = 0; i < pixels.Length; i++)
            {
                var c = lighting[i] * inv;
                c.a = 1f;
                pixels[i] = c;
            }
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>Makes a terrain pick up changes made to its material from script (it renders from its own copy).</summary>
        static void RefreshTerrain(Terrain terrain)
        {
            var material = terrain.materialTemplate;
            terrain.materialTemplate = null;
            terrain.materialTemplate = material;
            terrain.Flush();
            SceneView.RepaintAll();
        }

        /// <summary>Turns a PSX material's Unity baked lighting and realtime lights on or off, keeping its keywords in step.</summary>
        static void SetLightingFlags(Material m, bool baked, bool dynamic)
        {
            if (m.HasProperty("_LightingBaked")) m.SetFloat("_LightingBaked", baked ? 1f : 0f);
            if (m.HasProperty("_LightingDynamic")) m.SetFloat("_LightingDynamic", dynamic ? 1f : 0f);
            if (baked) m.EnableKeyword("_LIGHTING_BAKED_ON"); else m.DisableKeyword("_LIGHTING_BAKED_ON");
            if (dynamic) m.EnableKeyword("_LIGHTING_DYNAMIC_ON"); else m.DisableKeyword("_LIGHTING_DYNAMIC_ON");
        }

        public static string DataPath(Scene scene)
        {
            string dir = Path.Combine(Path.GetDirectoryName(scene.path) ?? "Assets", Path.GetFileNameWithoutExtension(scene.path)).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(dir))
                AssetDatabase.CreateFolder(Path.GetDirectoryName(dir)?.Replace('\\', '/') ?? "Assets", Path.GetFileName(dir));
            return dir + "/VertexLighting.asset";
        }

        /// <summary>
        /// Draws the unwrapped or grid-cut copy from a child in place of its own renderer, which is switched
        /// off. (ProBuilder puts its own mesh back in the MeshFilter whenever the object loads, so the copy can't go there.)
        /// </summary>
        static VertexLitProxy AddProxy(VertexLightBake.MeshLighting m, Color32[] colours, VertexLightingData data, Texture2D lightmap = null, bool localLights = false)
        {
            var renderer = m.renderer;
            var mesh = m.source;
            string suffix = lightmap != null ? " (lightmapped)" : " (vertex lit)";
            mesh.name = renderer.name + suffix;
            if (colours != null) mesh.colors32 = colours;
            mesh.UploadMeshData(false);
            if (!EditorUtility.IsPersistent(mesh)) AssetDatabase.AddObjectToAsset(mesh, data);

            var go = new GameObject(renderer.name + suffix) { layer = renderer.gameObject.layer };
            go.transform.SetParent(renderer.transform, false);
            GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(renderer.gameObject));
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = renderer.sharedMaterials;
            r.shadowCastingMode = renderer.shadowCastingMode;
            r.receiveShadows = renderer.receiveShadows;
            r.renderingLayerMask = renderer.renderingLayerMask;
            var proxy = go.AddComponent<VertexLitProxy>();
            if (lightmap != null) proxy.SetLightmap(lightmap, localLights);
            go.hideFlags = HideFlags.NotEditable;
            SceneVisibilityManager.instance.DisablePicking(go, false); // clicks land on the ProBuilder object

            renderer.enabled = false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            var lit = renderer.gameObject.AddComponent<VertexLitMesh>();
            lit.proxy = go;
            lit.sourceHash = MeshHash(renderer.GetComponent<MeshFilter>().sharedMesh);
            PrefabUtility.RecordPrefabInstancePropertyModifications(lit);
            return proxy;
        }

        // An async continuation can run outside Unity's normal editor callback window.
        // Mesh.vertices rejects imported meshes with Read/Write off in that context.
        static Vector3[] Positions(Mesh mesh)
        {
            using var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
            using var positions = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
            data[0].GetVertices(positions);
            return positions.ToArray();
        }

        /// <summary>A fingerprint of a mesh's shape: its vertex count and positions.</summary>
        public static int MeshHash(Mesh mesh)
        {
            if (mesh == null) return 0;
            unchecked
            {
                int h = mesh.vertexCount;
                foreach (var v in Positions(mesh))
                    h = h * 31 + v.GetHashCode();
                return h;
            }
        }

        /// <summary>Removes a ProBuilder mesh's baked copy and switches its own renderer back on.</summary>
        public static void RemoveProxy(VertexLitMesh lit)
        {
            if (lit.proxy != null) Object.DestroyImmediate(lit.proxy);
            lit.proxy = null;
            if (lit.TryGetComponent<MeshRenderer>(out var renderer) && !renderer.enabled)
            {
                renderer.enabled = true;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
        }

        static void Restore(Scene scene)
        {
            foreach (var lit in VertexLightBake.FindAll<VertexLitMesh>(FindObjectsInactive.Include))
            {
                if (lit.gameObject.scene != scene) continue;
                if (lit.proxy != null || lit.merged) RemoveProxy(lit);
                if (lit.TryGetComponent<MeshRenderer>(out var renderer) && renderer.additionalVertexStreams != null)
                {
                    renderer.additionalVertexStreams = null;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                }
                // Bakes before vertex streams swapped the MeshFilter's mesh for a coloured copy.
                var filter = lit.GetComponent<MeshFilter>();
                if (filter != null && lit.sourceMesh != null && filter.sharedMesh != lit.sourceMesh)
                {
                    filter.sharedMesh = lit.sourceMesh;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(filter);
                }
                Object.DestroyImmediate(lit);
            }
            // Joined copies, and any left without their VertexLitMesh (say, one deleted by hand).
            foreach (var proxy in VertexLightBake.FindAll<VertexLitProxy>(FindObjectsInactive.Include))
                if (proxy.gameObject.scene == scene)
                {
                    var holder = proxy.transform.parent;
                    Object.DestroyImmediate(proxy.gameObject);
                    if (holder && holder.name == "Merged" && holder.childCount == 0) Object.DestroyImmediate(holder.gameObject);
                }
        }

        /// <summary>
        /// An extra vertex stream for a renderer drawing <paramref name="source"/>: just positions (Unity needs them in
        /// any mesh; they match the source's) and 8-bit <paramref name="colours"/>, 16 bytes a vertex.
        /// </summary>
        public static Mesh ColourStream(Mesh source, Color32[] colours)
        {
            var mesh = new Mesh { name = source.name + " (vertex lighting)", indexFormat = source.indexFormat };
            mesh.vertices = Positions(source);
            mesh.colors32 = colours;
            mesh.bounds = source.bounds;
            return mesh;
        }

        static void SetLocalLights(Material m, bool enabled)
        {
            if (m.HasProperty("_ReceiveBakeLights")) m.SetFloat("_ReceiveBakeLights", enabled ? 1f : 0f);
        }

        static bool SetUpMaterial(Material m, bool localLights)
        {
            if (!m.HasProperty("_VertexColorMode") || !m.HasProperty("_LightingBaked") || !m.HasProperty("_LightingDynamic")) return false;
            const float lighting = (float)PSXMaterialUtils.VertexColorMode.Lighting;
            if (m.GetFloat("_VertexColorMode") == lighting && m.GetFloat("_LightingBaked") == 0f && m.GetFloat("_LightingDynamic") == 0f &&
                (!m.HasProperty("_ReceiveBakeLights") || (m.GetFloat("_ReceiveBakeLights") > 0.5f) == localLights)) return false;
            Undo.RecordObject(m, "Vertex lighting material");
            m.SetFloat("_VertexColorMode", lighting);
            // Keep probes and the full dynamic loop off. The bake already includes the sun.
            m.SetFloat("_LightingBaked", 0f);
            m.SetFloat("_LightingDynamic", 0f);
            SetLocalLights(m, localLights);
            PSXMaterialUtils.SetMaterialKeywords(m);
            EditorUtility.SetDirty(m);
            return true;
        }

        /// <summary>Sets Vertex Color Lighting Multiplier on every lighting volume used in <paramref name="scene"/>. Returns how many it found.</summary>
        static int SetUpVolumes(Scene scene, float overbright, HashSet<Object> dirty)
        {
            int found = 0;
            foreach (var volume in VertexLightBake.FindAll<Volume>(FindObjectsInactive.Include))
            {
                if (volume.gameObject.scene != scene || volume.sharedProfile == null) continue;
                if (!volume.sharedProfile.TryGet<LightingVolume>(out var lighting)) continue;
                found++;
                if (lighting.vertexColorLightingMultiplier.overrideState && lighting.vertexColorLightingMultiplier.value == overbright) continue;
                Undo.RecordObject(lighting, "Vertex lighting volume");
                lighting.vertexColorLightingMultiplier.Override(overbright);
                EditorUtility.SetDirty(lighting);
                EditorUtility.SetDirty(volume.sharedProfile);
                dirty.Add(volume.sharedProfile);
            }
            return found;
        }
    }

    [CustomEditor(typeof(VertexLightBaker))]
    public class VertexLightBakerEditor : UnityEditor.Editor
    {
        static async void StartBake(VertexLightBaker baker, bool preview)
        {
            try { await VertexLightBakeAssets.BakeAsync(baker, preview); }
            catch (System.Exception error) { Debug.LogException(error); }
        }

        public override bool RequiresConstantRepaint() => VertexLightBakeAssets.IsBaking;

        public override void OnInspectorGUI()
        {
            if (VertexLightBakeAssets.IsBaking)
            {
                EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(false, 22), VertexLightBakeAssets.Fraction, VertexLightBakeAssets.Stage);
                if (GUILayout.Button("Cancel bake")) VertexLightBakeAssets.Cancel();
                return;
            }
            DrawDefaultInspector();
            EditorGUILayout.Space();
            var baker = (VertexLightBaker)target;
            EditorGUILayout.HelpBox(baker.bakeLightmaps
                ? "Bake creates a UV2 copy and a bilinear lightmap per PSX/PSXLit renderer. The original meshes and materials stay intact. Preview halves texel density."
                : "Bake writes vertex colours and switches shared mesh materials to vertex lighting. Terrain uses a texture in both modes.", MessageType.Info);
            if (baker.bakeProbes)
                EditorGUILayout.HelpBox("The cyan box covers moving objects. Preview doubles probe spacing. Leave a cell around the playable area for fading.", MessageType.Info);
            var grid = baker.lightingData != null ? baker.lightingData.probes : null;
            if (grid != null && grid.IsBaked)
                EditorGUILayout.LabelField("Last probe bake", $"{grid.DetailedBlocks:N0} detailed blocks, {grid.Bytes / 1024f:N1} KiB");
            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Bake"))
                    EditorApplication.delayCall += () => StartBake(baker, false);
                if (GUILayout.Button(new GUIContent("Preview Bake", "About a tenth of the work: fewer rays, hard shadows, one bounce, coarser terrain. For a quick look while laying out.")))
                    EditorApplication.delayCall += () => StartBake(baker, true);
                if (GUILayout.Button("Clear"))
                    EditorApplication.delayCall += () => { if (baker != null) VertexLightBakeAssets.Clear(baker.gameObject.scene); };
            }
        }
    }
}
