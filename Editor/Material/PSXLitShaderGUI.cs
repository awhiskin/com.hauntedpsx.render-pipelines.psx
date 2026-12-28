using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor;

namespace HauntedPSX.RenderPipelines.PSX.Editor
{
    internal class PSXLitShaderGUI : BaseShaderGUI
    {
        MaterialProperty detailMapping, detailTex, detailContrast, detailFadeStart, detailFadeEnd;

        void DrawDiffuseDetail()
        {
            if (detailMapping == null) return;
            materialEditor.ShaderProperty(detailMapping, new GUIContent("Detail Mapping",
                "Mesh UV uses independent tiling. World Triplanar repeats per world unit on each axis."));
            if (!detailMapping.hasMixedValue && detailMapping.floatValue == 0f) return;

            materialEditor.TexturePropertySingleLine(new GUIContent("Greyscale Detail",
                "Use a repeating linear texture (sRGB off). Red 0.5 leaves diffuse unchanged."), detailTex);
            materialEditor.TextureScaleOffsetProperty(detailTex);
            materialEditor.ShaderProperty(detailContrast, "Contrast");
            materialEditor.ShaderProperty(detailFadeStart, "Fade Start (m)");
            materialEditor.ShaderProperty(detailFadeEnd, "Fade End (m)");
        }

        MaterialProperty bloomEmission;
        MaterialProperty glossMask, specular, specularColor, specularStrength, specularPower, reflectionStrength, reflectionShade, useSceneEnvironment;

        // collect properties from the material properties
        public override void FindProperties(MaterialProperty[] properties)
        {
            base.FindProperties(properties);
            glossMask = FindProperty("_GlossMask", properties, false);
            specular = FindProperty("_Specular", properties, false);
            specularColor = FindProperty("_SpecularColor", properties, false);
            specularStrength = FindProperty("_SpecularStrength", properties, false);
            specularPower = FindProperty("_SpecularPower", properties, false);
            useSceneEnvironment = FindProperty("_UseSceneEnvironment", properties, false);
            reflectionStrength = FindProperty("_ReflectionStrength", properties, false);
            reflectionShade = FindProperty("_ReflectionShade", properties, false);
            detailMapping = FindProperty("_DetailMapping", properties, false);
            detailTex = FindProperty("_DetailTex", properties, false);
            detailContrast = FindProperty("_DetailContrast", properties, false);
            detailFadeStart = FindProperty("_DetailFadeStart", properties, false);
            detailFadeEnd = FindProperty("_DetailFadeEnd", properties, false);
            bloomEmission = FindProperty("_BloomEmission", properties, false);
        }

        // material changed check
        public override void MaterialChanged(Material material)
        {
            if (material == null) { throw new ArgumentNullException("material"); }

            PSXMaterialUtils.SetMaterialKeywords(material);
        }

        // material main surface options
        public override void DrawSurfaceOptions(Material material)
        {
            if (material == null)
                throw new ArgumentNullException("material");

            // Use default labelWidth
            EditorGUIUtility.labelWidth = 0f;

            base.DrawSurfaceOptions(material);
        }

        // material main surface inputs
        public override void DrawSurfaceInputs(Material material)
        {
            base.DrawSurfaceInputs(material);
            DrawEmissionProperties(material);
            if (bloomEmission != null)
                materialEditor.ShaderProperty(bloomEmission, new GUIContent("Bloom Emission",
                    "Extra HDR glow from the emission map, or the sprite colour for effects without a map. Zero disables it."));
            if (glossMask != null)
                materialEditor.TexturePropertySingleLine(new GUIContent("Gloss Mask (R/G)",
                    "Linear texture using base UVs. Red controls highlights, green controls reflections. White enables full strength."), glossMask);
            if (specular != null)
            {
                materialEditor.ShaderProperty(specular, new GUIContent("Specular Highlights",
                    "Per-pixel highlights from dynamic lights. Disabled on scene lightmaps."));
                using (new EditorGUI.DisabledScope(specular.floatValue == 0))
                {
                    materialEditor.ShaderProperty(specularColor, specularColor.displayName);
                    materialEditor.ShaderProperty(specularStrength, specularStrength.displayName);
                    materialEditor.ShaderProperty(specularPower, new GUIContent("Highlight Power", "Higher values give smaller, sharper highlights."));
                }
            }
            DrawReflectionProperties(material);
            if (reflectionStrength != null)
                using (new EditorGUI.DisabledScope(reflectionProp.floatValue == 0))
                {
                    if (useSceneEnvironment != null)
                        materialEditor.ShaderProperty(useSceneEnvironment, new GUIContent("Use Scene Environment",
                            "Sample EnvironmentVolume instead of the stored material cubemap. No scene map disables reflection."));
                    materialEditor.ShaderProperty(reflectionStrength, reflectionStrength.displayName);
                    if (reflectionShade != null)
                        materialEditor.ShaderProperty(reflectionShade, new GUIContent("Dim In Shade",
                            "Darken reflections with the baked light on moving objects lit by probes. Meant for Additive and Lerp. Zero leaves them as bright as in the open."));
                }
            PSXMaterialUtils.DrawTileOffset(materialEditor, mainTexProp);
            DrawDiffuseDetail();
        }

        // material main advanced options
        public override void DrawAdvancedOptions(Material material)
        {
            base.DrawAdvancedOptions(material);
        }

        public override void AssignNewShaderToMaterial(Material material, Shader oldShader, Shader newShader)
        {
            if (material == null)
                throw new ArgumentNullException("material");

            // _Emission property is lost after assigning Standard shader to the material
            // thus transfer it before assigning the new shader
            if (material.HasProperty("_Emission"))
            {
                material.SetColor("_EmissionColor", material.GetColor("_Emission"));
            }

            base.AssignNewShaderToMaterial(material, oldShader, newShader);

            if (oldShader == null || !oldShader.name.Contains("Legacy Shaders/"))
            {
                PSXMaterialUtils.SetupMaterialBlendMode(material);
                return;
            }

            PSXMaterialUtils.SurfaceType surfaceType = PSXMaterialUtils.SurfaceType.Opaque;
            PSXMaterialUtils.BlendMode blendMode = PSXMaterialUtils.BlendMode.AlphaPostmultiply;
            if (oldShader.name.Contains("/Transparent/Cutout/"))
            {
                surfaceType = PSXMaterialUtils.SurfaceType.Opaque;
                material.SetFloat("_AlphaClip", 1);
            }
            else if (oldShader.name.Contains("/Transparent/"))
            {
                // NOTE: legacy shaders did not provide physically based transparency
                // therefore Fade mode
                surfaceType = PSXMaterialUtils.SurfaceType.Transparent;
                blendMode = PSXMaterialUtils.BlendMode.AlphaPostmultiply;
            }
            material.SetFloat("_Surface", (float)surfaceType);
            material.SetFloat("_Blend", (float)blendMode);

            MaterialChanged(material);
        }
    }
}
