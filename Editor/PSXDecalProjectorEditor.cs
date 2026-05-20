using UnityEditor;
using UnityEngine;
using HauntedPSX.RenderPipelines.PSX.Runtime;

namespace HauntedPSX.RenderPipelines.PSX.Editor
{
    [InitializeOnLoad]
    static class PSXDecalProjectorEditor
    {
        const string k_CoreDecalIconPathLight = "Packages/com.unity.render-pipelines.core/Editor/Icons/Processed/DecalProjector Icon.asset";
        const string k_CoreDecalIconPathDark = "Packages/com.unity.render-pipelines.core/Editor/Icons/Processed/d_DecalProjector Icon.asset";
        const string k_BuiltInIconName = "Projector Icon";

        static PSXDecalProjectorEditor()
        {
            EditorApplication.delayCall += SyncIcon;
        }

        static void SyncIcon()
        {
            EditorApplication.delayCall -= SyncIcon;

            string scriptPath = FindScriptPath();
            if (scriptPath == null) return;

            var importer = AssetImporter.GetAtPath(scriptPath) as MonoImporter;
            if (importer == null) return;

            var desired = LoadDesiredIcon();
            if (desired == null) return;

            if (importer.GetIcon() == desired) return;

            importer.SetIcon(desired);
            importer.SaveAndReimport();
        }

        static Texture2D LoadDesiredIcon()
        {
            string preferredPath = EditorGUIUtility.isProSkin ? k_CoreDecalIconPathDark : k_CoreDecalIconPathLight;
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(preferredPath);
            if (icon == null)
                icon = AssetDatabase.LoadAssetAtPath<Texture2D>(k_CoreDecalIconPathLight);
            if (icon == null)
                icon = EditorGUIUtility.IconContent(k_BuiltInIconName)?.image as Texture2D;
            return icon;
        }

        static string FindScriptPath()
        {
            string[] guids = AssetDatabase.FindAssets($"{nameof(PSXDecalProjector)} t:MonoScript");
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var ms = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                if (ms != null && ms.GetClass() == typeof(PSXDecalProjector))
                    return path;
            }
            return null;
        }

        [MenuItem("GameObject/HauntedPS1/PSX Decal Projector", false, 10)]
        static void CreatePSXDecalProjector(MenuCommand menuCommand)
        {
            var go = new GameObject("PSX Decal Projector");
            Undo.RegisterCreatedObjectUndo(go, "Create " + go.name);
            GameObjectUtility.SetParentAndAlign(go, menuCommand.context as GameObject);
            go.AddComponent<PSXDecalProjector>();
            Selection.activeObject = go;
        }
    }
}
