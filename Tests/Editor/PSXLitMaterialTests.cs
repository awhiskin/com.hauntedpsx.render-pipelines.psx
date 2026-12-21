using HauntedPSX.RenderPipelines.PSX.Editor;
using NUnit.Framework;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Tests
{
    public class PSXLitMaterialTests
    {
        // Values 3 and 4 were serialized by the two retired three-point filters.
        [TestCase(3, "_TEXTURE_FILTER_MODE_N64")]
        [TestCase(4, "_TEXTURE_FILTER_MODE_N64_MIPMAPS")]
        public void InspectorMigratesRetiredFilters(int mode, string keyword)
        {
            var material = new Material(Shader.Find("PSX/PSXLit"));
            try
            {
                material.SetFloat("_TextureFilterMode", mode);
                material.EnableKeyword(keyword);
                PSXMaterialUtils.SetMaterialKeywords(material);
                Assert.AreEqual(0f, material.GetFloat("_TextureFilterMode"));
                Assert.IsTrue(material.IsKeywordEnabled("_TEXTURE_FILTER_MODE_TEXTURE_IMPORT_SETTINGS"));
                Assert.IsFalse(material.IsKeywordEnabled(keyword));
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void InspectorRebuildKeepsSpecularAndReflectionIndependent()
        {
            var material = new Material(Shader.Find("PSX/PSXLit"));
            try
            {
                // The inspector clears all keywords on every material edit.
                void Check(bool specular, bool reflection)
                {
                    PSXMaterialUtils.SetMaterialKeywords(material);
                    Assert.AreEqual(specular, material.IsKeywordEnabled("_SPECULAR_ON"));
                    Assert.AreEqual(reflection, material.IsKeywordEnabled("_REFLECTION_ON"));
                }

                Check(false, false);
                material.SetFloat("_Specular", 1);
                Check(true, false);
                material.SetFloat("_Reflection", 1);
                Check(true, true);
                material.SetFloat("_Specular", 0);
                Check(false, true);
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }
    }
}
