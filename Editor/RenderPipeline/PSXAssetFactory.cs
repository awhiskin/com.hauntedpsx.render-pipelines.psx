using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using HauntedPSX.RenderPipelines.PSX.Runtime;
using UnityEditor;

namespace HauntedPSX.RenderPipelines.PSX.Editor
{
    [ExecuteInEditMode]
    static class PSXRenderPipelineAssetFactory
    {
    	static readonly string s_PackagePath = "Packages/com.hauntedpsx.render-pipelines.psx/";

        [MenuItem("HauntedPS1/Create PS2 Volume Profile")]
        static void CreatePS2VolumeProfile()
        {
            ProjectWindowUtil.StartNameEditingIfProjectWindowExists(EntityId.None,
                ScriptableObject.CreateInstance<CreatePS2ProfileAction>(), "PS2 Volume Profile.asset",
                CoreUtils.GetIconForType<VolumeProfile>(), null);
        }

        sealed class CreatePS2ProfileAction : UnityEditor.ProjectWindowCallback.AssetCreationEndAction
        {
            public override void Action(EntityId entityId, string pathName, string resourceFile)
            {
                // Keep defaults local to new profiles. Changing the volume stack defaults
                // would also affect existing scenes with unchecked overrides.
                var profile = CreateInstance<VolumeProfile>();
                profile.name = Path.GetFileNameWithoutExtension(pathName);
                AssetDatabase.CreateAsset(profile, AssetDatabase.GenerateUniqueAssetPath(pathName));
                profile.Add<QualityOverrideVolume>().isPSXQualityEnabled.Override(true);

                var camera = profile.Add<CameraVolume>();
                camera.aspectMode.Override(CameraVolume.CameraAspectMode.Anamorphic);
                camera.targetRasterizationResolutionWidth.Override(640);
                camera.targetRasterizationResolutionHeight.Override(448);
                camera.bilinearMipmaps.Override(true);
                camera.anisotropicFiltering.Override(CameraVolume.Anisotropy.X8);
                camera.mipBias.Override(0.5f);

                var precision = profile.Add<PrecisionVolume>();
                precision.color.Override(6f / 7f); // Seven bits per channel.
                precision.chroma.Override(0f);
                precision.framebufferDither.Override(0.62f);
                precision.drawDistance.Override(1000f);

                foreach (var component in profile.components)
                    AssetDatabase.AddObjectToAsset(component, profile);
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
                ProjectWindowUtil.ShowCreatedAsset(profile);
            }
        }

#if UNITY_2021_2_OR_NEWER
        [MenuItem("HauntedPS1/Create HauntedPS1 Render Pipeline Asset", priority = CoreUtils.Priorities.assetsCreateRenderingMenuPriority)]
#else
        [MenuItem("HauntedPS1/Create HauntedPS1 Render Pipeline Asset", priority = CoreUtils.assetCreateMenuPriority1)]
#endif
        static void CreatePSXRenderPipelineAsset()
        {
            var icon = EditorGUIUtility.FindTexture("ScriptableObject Icon");
            ProjectWindowUtil.StartNameEditingIfProjectWindowExists(0, ScriptableObject.CreateInstance<DoCreateNewAssetPSXRenderPipelineAsset>(), "PSXRenderPipelineAsset.asset", icon, null);
        }

        class DoCreateNewAssetPSXRenderPipelineAsset : UnityEditor.ProjectWindowCallback.EndNameEditAction
        {
            public override void Action(int instanceId, string pathName, string resourceFile)
            {
                var newAsset = CreateInstance<PSXRenderPipelineAsset>();
                newAsset.name = Path.GetFileName(pathName);

                ResourceReloader.ReloadAllNullIn(newAsset, s_PackagePath);

                AssetDatabase.CreateAsset(newAsset, pathName);
                ProjectWindowUtil.ShowCreatedAsset(newAsset);
            }
        }

#if UNITY_2021_2_OR_NEWER
        [MenuItem("HauntedPS1/Create HauntedPS1 Render Pipeline Resources", priority = CoreUtils.Priorities.assetsCreateRenderingMenuPriority)]
#else
        [MenuItem("HauntedPS1/Create HauntedPS1 Render Pipeline Resources", priority = CoreUtils.assetCreateMenuPriority1)]
#endif
        static void CreatePSXRenderPipelineResources()
        {
            var icon = EditorGUIUtility.FindTexture("ScriptableObject Icon");
            ProjectWindowUtil.StartNameEditingIfProjectWindowExists(0, ScriptableObject.CreateInstance<DoCreateNewAssetPSXRenderPipelineResources>(), "PSXRenderPipelineResources.asset", icon, null);
        }

        class DoCreateNewAssetPSXRenderPipelineResources : UnityEditor.ProjectWindowCallback.EndNameEditAction
        {
            public override void Action(int instanceId, string pathName, string resourceFile)
            {
                var newAsset = CreateInstance<PSXRenderPipelineResources>();
                newAsset.name = Path.GetFileName(pathName);

                ResourceReloader.ReloadAllNullIn(newAsset, s_PackagePath);

                AssetDatabase.CreateAsset(newAsset, pathName);
                ProjectWindowUtil.ShowCreatedAsset(newAsset);
            }
        }
    }
}
