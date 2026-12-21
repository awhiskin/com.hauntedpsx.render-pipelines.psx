Shader "PSX/PSXDecal"
{
    Properties
    {
        _PSXDecalTexture("Decal Texture", 2D) = "white" {}
        _PSXDecalColor("Decal Color", Color) = (1,1,1,1)
        _PSXDecalNormalFadeAngle("Normal Fade Angle", Range(0, 1)) = 0.3
        _PSXDecalAlphaCutoff("Alpha Cutoff", Range(0, 1)) = 0.01
        [HideInInspector] _SrcBlend("Src Blend", Float) = 5
        [HideInInspector] _DstBlend("Dst Blend", Float) = 10
        [HideInInspector] _BlendOp("Blend Op", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "PSXDecal" "Queue" = "Geometry+1" }

        // PSXDecal pass: projects decal texture onto reconstructed world position from depth.
        Pass
        {
            Name "PSXDecal"
            Tags { "LightMode" = "PSXDecal" }

            Cull Front
            ZWrite Off
            ZTest Always
            BlendOp [_BlendOp]
            Blend [_SrcBlend] [_DstBlend]

            HLSLPROGRAM
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x
            #pragma target 3.0
            #pragma multi_compile _ _PSX_SPOT_COOKIES

            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _DECAL_MULTIPLY
            #pragma multi_compile_local _ _DECAL_DITHER
            #pragma multi_compile_local _ _DECAL_LIT
            #pragma shader_feature _BRDF_MODE_LAMBERT _BRDF_MODE_WRAPPED_LIGHTING

            #pragma vertex DecalPassVertex
            #pragma fragment DecalPassFragment

            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXDecal/PSXDecalPass.hlsl"
            ENDHLSL
        }
    }
}
