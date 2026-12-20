using HauntedPSX.RenderPipelines.PSX.Editor;
using NUnit.Framework;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Tests
{
    public class PSXLitMaterialTests
    {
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
