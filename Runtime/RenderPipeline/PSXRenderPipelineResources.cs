using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public class PSXRenderPipelineResources : ScriptableObject
    {
        [Serializable, ReloadGroup]
        public sealed class ShaderResources
        {
            [Reload("Runtime/PostProcessing/Shaders/Sky.shader")]
            public Shader skyPS;
            [Reload("Runtime/PostProcessing/Shaders/AccumulationMotionBlur.shader")]
            public Shader accumulationMotionBlurPS;
            [Reload("Runtime/PostProcessing/Shaders/CopyColorRespectFlipY.shader")]
            public Shader copyColorRespectFlipYPS;
            [Reload("Runtime/PostProcessing/Shaders/FinalBlit.shader")]
            public Shader finalBlitPS;

            [Reload("Runtime/PostProcessing/Shaders/PSXBloom.shader")]
            public Shader bloomPS;

            [Reload("Runtime/PostProcessing/Shaders/PSXDepthOfField.shader")]
            public Shader depthOfFieldPS;

            [Reload("Runtime/PostProcessing/Shaders/PSXColorGrading.shader")]
            public Shader gradingPS;

            [Reload("Runtime/Material/PSXDecal/PSXDecal.shader")]
            public Shader decalPS;

            [Reload("Runtime/Material/PSXTerrain/PSXTerrainDetail.shader")]
            public Shader terrainDetailLitPS;

            [Reload("Runtime/Material/PSXTerrain/PSXWavingGrass.shader")]
            public Shader terrainDetailGrassPS;

            [Reload("Runtime/Material/PSXTerrain/PSXWavingGrassBillboard.shader")]
            public Shader terrainDetailGrassBillboardPS;
        }

        [Serializable, ReloadGroup]
        public sealed class TextureResources
        {
            [Reload("Runtime/RenderPipelineResources/Texture/Bayer/BayerL4x4.png", 0, 2)]
            public Texture2D[] framebufferDitherTex;

            [Reload("Runtime/RenderPipelineResources/Texture/Bayer/BayerL4x4.png", 0, 2)]
            public Texture2D[] alphaClippingDitherTex;

            [Reload("Runtime/RenderPipelineResources/Texture/SkyboxTextureCubeDefault.exr")]
            public Texture skyboxTextureCubeDefault;
        }

        [Serializable, ReloadGroup]
        public sealed class MaterialResources
        {
            [Reload("Runtime/RenderPipelineResources/Material/DefaultOpaqueMat.mat")]
            public Material defaultOpaqueMat;
        }

        public ShaderResources shaders;
        public TextureResources textures;
        public MaterialResources materials;
    }
}
