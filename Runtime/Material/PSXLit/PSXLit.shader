Shader "PSX/PSXLit"
{
    Properties
    {
        [HideInInspector] _SunPerPixel("Live sun for each pixel", Float) = 0.0
        [HideInInspector][PerRendererData] _SceneLightmap("Baked mesh lighting", 2D) = "white" {}
        [HideInInspector][PerRendererData] _UseSceneLightmap("Use baked mesh lighting", Float) = 0
        [HideInInspector] _ReceiveBakeLights("Realtime local lights over bake", Float) = 0
        [HideInInspector] _VertexProbeLighting("Ambient RGB and sun visibility", Vector) = (0,0,0,1)
        [HideInInspector] _VertexProbeParams("Probe blend, sun key and shade", Vector) = (0,0,0,0)
        [Enum(Off,0,Mesh UV,1,World Triplanar,2)] _DetailMapping("Detail Mapping", Float) = 0
        _DetailTex("Greyscale Detail", 2D) = "gray" {}
        _DetailContrast("Detail Contrast", Range(0, 1)) = 0.25
        _DetailFadeStart("Detail Fade Start", Float) = 10
        _DetailFadeEnd("Detail Fade End", Float) = 30
        _MainTex("MainTex", 2D) = "white" {}
        _MainColor("MainColor", Color) = (1,1,1,1)
        _BloomEmission("Bloom emission", Range(0, 12)) = 0
        _EmissionTexture("EmissionTexture", 2D) = "white" {}
        _EmissionColor("EmissionColor", Color) = (0,0,0,0)
        _EmissionBakedMultiplier("EmissionBakedMultiplier", Float) = 1.0
        _AlphaClippingDitherIsEnabled("_AlphaClippingDitherIsEnabled", Float) = 0.0
        _AlphaClippingScaleBiasMinMax("_AlphaClippingScaleBiasMinMax", Vector) = (1.0, 0.0, 0.0, 1.0)
        _PrecisionColorOverrideMode("_PrecisionColorOverrideMode", Float) = 0.0
        _PrecisionColorOverrideParameters("_PrecisionColorOverrideParameters", Vector) = (0, 0, 0, 0)
        _FogWeight("_FogWeight", Float) = 1.0
        _DrawDistanceOverrideMode("_DrawDistanceOverrideMode", Int) = 0
        _DrawDistanceOverride("_DrawDistanceOverride", Vector) = (100, 10000, 0, 0)
        [NoScaleOffset] _GlossMask("Gloss Mask (R Specular, G Reflection)", 2D) = "white" {}
        [Toggle(_SPECULAR_ON)] _Specular("Specular Highlights", Float) = 0
        _SpecularColor("Highlight Tint", Color) = (1,1,1,1)
        _SpecularStrength("Highlight Strength", Range(0, 4)) = 0.35
        _SpecularPower("Highlight Power", Range(1, 128)) = 32
        [ToggleUI] _UseSceneEnvironment("Use Scene Environment", Float) = 0
        _ReflectionStrength("Reflection Strength", Range(0, 1)) = 1
        _ReflectionShade("Dim Reflections In Shade", Range(0, 1)) = 0
        _ReflectionCubemap("_ReflectionCubemap", Cube) = "black" {}
        _ReflectionTexture("_ReflectionTexture", 2D) = "white" {}
        _ReflectionColor("_ReflectionColor", Color) = (1,1,1,1)
        _ReflectionDirectionMode("_ReflectionDirectionMode", Int) = 0
        _ReflectionBlendMode("_ReflectionBlendMode", Int) = 0
        [HideInInspector] _DoubleSidedConstants("_DoubleSidedConstants", Vector) = (1, 1, 1, 0)
        _UVAnimationMode("_UVAnimationMode", Float) = 0.0
        _UVAnimationParametersFrameLimit("_UVAnimationParametersFrameLimit", Vector) = (0, 60, 0, 0)
        _UVAnimationParameters("_UVAnimationParameters", Vector) = (1, 1, 0, 0)
        _VertexColorBlendMode("_VertexColorBlendMode", Float) = 0.0

        // C# side material state tracking.
        [HideInInspector] _TextureFilterMode("__textureFilterMode", Float) = 0.0
        [HideInInspector] _VertexColorMode("__vertexColorMode", Float) = 0.0
        [HideInInspector] _RenderQueueCategory("__renderQueueCategory", Float) = 0.0
        [HideInInspector] _LightingMode("__lightingMode", Float) = 0.0
        [HideInInspector] _LightingBaked("__lightingBaked", Float) = 1.0
        [HideInInspector] _LightingDynamic("__lightingDynamic", Float) = 1.0
        [HideInInspector] _ShadingEvaluationMode("__shadingEvaluationMode", Float) = 0.0
        [HideInInspector] _BRDFMode("__brdfMode", Float) = 0.0
        [HideInInspector] _Surface("__surface", Float) = 0.0
        [HideInInspector] _Blend("__blend", Float) = 0.0
        [HideInInspector] _AlphaClip("__clip", Float) = 0.0
        [HideInInspector] _BlendOp("__blendOp", Float) = 0.0
        [HideInInspector] _SrcBlend("__src", Float) = 1.0
        [HideInInspector] _DstBlend("__dst", Float) = 0.0
        [HideInInspector] _ZWrite("__zw", Float) = 1.0
        [HideInInspector] _Cull("__cull", Float) = 2.0
        [HideInInspector] _ColorMask("__colorMask", Float) = 15.0 // UnityEngine.Rendering.ColorWriteMask.All
        [HideInInspector] _Reflection("__reflection", Float) = 0.0
        [HideInInspector] _DoubleSidedNormalMode("__doubleSidedNormalMode", Float) = 0.0
    }
    SubShader
    {
        Tags { "RenderType" = "PSXLit" }
        LOD 100

        Pass
        {
            Name "PSXLit"
            Tags { "LightMode" = "PSXLit" "PSXOverlayBlend" = "Coverage" }

            BlendOp[_BlendOp]
            Blend[_SrcBlend][_DstBlend]
            ZWrite[_ZWrite]
            Cull[_Cull]
            ColorMask[_ColorMask]

            HLSLPROGRAM
            #define PSX_SUN_ON_MOVERS
            // Required to compile gles 2.0 with standard srp library
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x
            #pragma target 3.0
            #pragma multi_compile _ _PSX_SPOT_COOKIES

            // -------------------------------------
            // Global Keywords (set by render pipeline)
            #pragma multi_compile _OUTPUT_LDR _OUTPUT_HDR
            #pragma multi_compile _FOG_COLOR_LUT_MODE_DISABLED _FOG_COLOR_LUT_MODE_TEXTURE2D_DISTANCE_AND_HEIGHT _FOG_COLOR_LUT_MODE_TEXTURECUBE
            #pragma multi_compile _ LIGHTMAP_SHADOW_MASK

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature _TEXTURE_FILTER_MODE_TEXTURE_IMPORT_SETTINGS _TEXTURE_FILTER_MODE_POINT _TEXTURE_FILTER_MODE_POINT_MIPMAPS
            #pragma shader_feature _ _VERTEX_COLOR_MODE_COLOR _VERTEX_COLOR_MODE_LIGHTING _VERTEX_COLOR_MODE_COLOR_BACKGROUND _VERTEX_COLOR_MODE_ALPHA_ONLY _VERTEX_COLOR_MODE_EMISSION _VERTEX_COLOR_MODE_EMISSION_AND_ALPHA_ONLY _VERTEX_COLOR_MODE_SPLIT_COLOR_AND_LIGHTING
            #pragma shader_feature _LIGHTING_BAKED_ON
            #pragma shader_feature _LIGHTING_DYNAMIC_ON
            #pragma shader_feature _SHADING_EVALUATION_MODE_PER_VERTEX _SHADING_EVALUATION_MODE_PER_PIXEL _SHADING_EVALUATION_MODE_PER_OBJECT
            #pragma shader_feature _BRDF_MODE_LAMBERT _BRDF_MODE_WRAPPED_LIGHTING
            #pragma shader_feature _EMISSION
            #pragma shader_feature _ALPHATEST_ON
            #pragma shader_feature _ _ALPHAPREMULTIPLY_ON _ALPHAMODULATE_ON
            #pragma shader_feature_local_fragment _SPECULAR_ON
            #pragma shader_feature _REFLECTION_ON
            #pragma shader_feature _FOG_ON
            #pragma shader_feature _DOUBLE_SIDED_ON
            #pragma shader_feature _BLENDMODE_TONEMAPPER_OFF
            #pragma shader_feature _LOD_REQUIRES_ADJUSTMENT

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing

            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment

            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXLit/PSXLitInput.hlsl"
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXLit/PSXLitPass.hlsl"            
            ENDHLSL
        }

        Pass
        {
            Name "PSXEmission"
            Tags { "LightMode" = "PSXEmission" }
            Blend One One
            ZWrite Off
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment
            #pragma multi_compile _FOG_COLOR_LUT_MODE_DISABLED _FOG_COLOR_LUT_MODE_TEXTURE2D_DISTANCE_AND_HEIGHT _FOG_COLOR_LUT_MODE_TEXTURECUBE
            #pragma shader_feature _TEXTURE_FILTER_MODE_TEXTURE_IMPORT_SETTINGS _TEXTURE_FILTER_MODE_POINT _TEXTURE_FILTER_MODE_POINT_MIPMAPS
            #pragma shader_feature _ _VERTEX_COLOR_MODE_COLOR _VERTEX_COLOR_MODE_LIGHTING _VERTEX_COLOR_MODE_COLOR_BACKGROUND _VERTEX_COLOR_MODE_ALPHA_ONLY _VERTEX_COLOR_MODE_EMISSION _VERTEX_COLOR_MODE_EMISSION_AND_ALPHA_ONLY _VERTEX_COLOR_MODE_SPLIT_COLOR_AND_LIGHTING
            #pragma shader_feature _SHADING_EVALUATION_MODE_PER_VERTEX _SHADING_EVALUATION_MODE_PER_PIXEL _SHADING_EVALUATION_MODE_PER_OBJECT
            #pragma shader_feature _EMISSION
            #pragma shader_feature _ALPHATEST_ON
            #pragma shader_feature _FOG_ON
            #pragma shader_feature _LOD_REQUIRES_ADJUSTMENT
            #pragma multi_compile_instancing
            #define PSX_EMISSION_PASS 1
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXLit/PSXLitInput.hlsl"
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXLit/PSXLitPass.hlsl"
            ENDHLSL
        }

        // This pass it not used during regular rendering, only for lightmap baking.
        Pass
        {
            Name "Meta"
            Tags{"LightMode" = "Meta"}

            Cull Off

            HLSLPROGRAM
            // Required to compile gles 2.0 with standard srp library
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x
            #pragma target 3.0

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature _ _VERTEX_COLOR_MODE_COLOR _VERTEX_COLOR_MODE_LIGHTING _VERTEX_COLOR_MODE_COLOR_BACKGROUND _VERTEX_COLOR_MODE_ALPHA_ONLY _VERTEX_COLOR_MODE_SPLIT_COLOR_AND_LIGHTING
            #pragma shader_feature _EMISSION
            #pragma shader_feature _ALPHATEST_ON
            #pragma shader_feature _ _ALPHAPREMULTIPLY_ON _ALPHAMODULATE_ON

            #pragma vertex LitMetaPassVertex
            #pragma fragment LitMetaPassFragment

            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXLit/PSXLitInput.hlsl"
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXLit/PSXLitMetaPass.hlsl"

            ENDHLSL
        }

        Pass
        {
            Name "SceneSelectionPass"
            Tags { "LightMode" = "SceneSelectionPass" }

            BlendOp[_BlendOp]
            Blend[_SrcBlend][_DstBlend]
            ZWrite[_ZWrite]
            Cull[_Cull]

            HLSLPROGRAM
            // Required to compile gles 2.0 with standard srp library
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x
            #pragma target 3.0

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature _ALPHATEST_ON

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing

            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment

            #define SCENESELECTIONPASS // This will drive the output of the scene selection shader
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXLit/PSXLitInput.hlsl"
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXLit/PSXLitPass.hlsl"            
            ENDHLSL
        }
    }

    CustomEditor "HauntedPSX.RenderPipelines.PSX.Editor.PSXLitShaderGUI"
}
