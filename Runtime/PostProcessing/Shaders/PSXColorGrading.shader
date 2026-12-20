Shader "Hidden/HauntedPS1/PSX Colour Grading"
{
    SubShader
    {
        Tags { "RenderPipeline" = "PSXRenderPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Grade
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            TEXTURE2D(_PSXGradeSource);
            TEXTURE2D(_PSXGradeLut);
            SAMPLER(sampler_LinearClamp);
            float4 _PSXGradeBalance, _PSXGradeAdjust, _PSXGradeLutSize;
            float3 _PSXGradeLift, _PSXGradeGamma, _PSXGradeGain;

            float4 Vertex(float4 vertex : POSITION) : SV_POSITION { return vertex; }

            float4 Grade(float4 pos : SV_POSITION) : SV_Target
            {
                float3 c = LOAD_TEXTURE2D(_PSXGradeSource, uint2(pos.xy)).rgb;
                float3 balance = exp2(_PSXGradeBalance.rgb + _PSXGradeBalance.w);
                c = saturate(LinearToSRGB(SRGBToLinear(c) * balance));

                // S curve anchored at black and white to avoid clipping the bloom shoulder.
                float3 delta = c - 0.5;
                c += _PSXGradeAdjust.x * delta * (1.0 - abs(2.0 * delta));
                c = lerp(dot(c, float3(0.2126, 0.7152, 0.0722)), c, _PSXGradeAdjust.y);
                c = saturate(c * _PSXGradeGain + _PSXGradeLift * (1.0 - c));
                c = pow(c, rcp(max(_PSXGradeGamma, 0.01)));
                if (_PSXGradeLutSize.w > 0)
                    c = lerp(c, ApplyLut2D(TEXTURE2D_ARGS(_PSXGradeLut, sampler_LinearClamp), c, _PSXGradeLutSize.xyz), _PSXGradeLutSize.w);
                return float4(c, 1);
            }
            ENDHLSL
        }
    }
}
