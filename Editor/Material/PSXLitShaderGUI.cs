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

        // collect properties from the material properties
        public override void FindProperties(MaterialProperty[] properties)
        {
            base.FindProperties(properties);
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
            DrawReflectionProperties(material);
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
