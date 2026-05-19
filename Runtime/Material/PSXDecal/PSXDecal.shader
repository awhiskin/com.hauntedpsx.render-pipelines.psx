Shader "PSX/PSXDecal"
{
    Properties
    {
        _PSXDecalTexture("Decal Texture", 2D) = "white" {}
        _PSXDecalColor("Decal Color", Color) = (1,1,1,1)
        _PSXDecalNormalFadeAngle("Normal Fade Angle", Range(0, 1)) = 0.3
        _PSXDecalAlphaCutoff("Alpha Cutoff", Range(0, 1)) = 0.01
    }
    SubShader
    {
        Tags { "RenderType" = "PSXDecal" "Queue" = "Geometry+1" }

        Pass
        {
            Name "PSXDecal"
            Tags { "LightMode" = "PSXDecal" }

            Cull Front
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x
            #pragma target 3.0

            #pragma multi_compile_instancing

            #pragma vertex DecalPassVertex
            #pragma fragment DecalPassFragment

            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/Material/PSXDecal/PSXDecalPass.hlsl"
            ENDHLSL
        }
    }
}
