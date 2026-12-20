using HauntedPSX.RenderPipelines.PSX.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Tests
{
    public class PSXDistortionTests
    {
        [Test]
        public void SceneCopyEligibilityFollowsEffectiveDisplacement()
        {
            var material = new Material(Shader.Find("HauntedPSX/Local Distortion"));
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            try
            {
                var renderer = quad.GetComponent<Renderer>();
                renderer.sharedMaterial = material;
                var effect = quad.AddComponent<PSXDistortion>();
                material.SetFloat("_Pixels", 0);
                Assert.IsFalse(effect.TryGetPass(out _, out _));

                // An inward wave can enable a renderer whose shared material is off.
                var block = new MaterialPropertyBlock();
                block.SetFloat("_Pixels", -1);
                renderer.SetPropertyBlock(block);
                Assert.IsTrue(effect.TryGetPass(out _, out _));

                // A slot-specific zero overrides both the renderer and the material.
                material.SetFloat("_Pixels", 1);
                block.SetFloat("_Pixels", 0);
                renderer.SetPropertyBlock(block, 0);
                Assert.IsFalse(effect.TryGetPass(out _, out _));

                renderer.SetPropertyBlock(null, 0);
                renderer.SetPropertyBlock(null);
                Assert.IsTrue(effect.TryGetPass(out _, out _));
            }
            finally
            {
                Object.DestroyImmediate(quad);
                Object.DestroyImmediate(material);
            }
        }
    }
}
