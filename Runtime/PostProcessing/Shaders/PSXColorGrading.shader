Shader "Hidden/HauntedPS1/PSX Colour Grading"
{
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

    TEXTURE2D(_PSXGradeSource);
    TEXTURE2D(_PSXGradeLut);
    SAMPLER(sampler_LinearClamp);
    float4 _PSXGradeBalance, _PSXGradeAdjust, _PSXGradeLutSize;
    float3 _PSXGradeLift, _PSXGradeGamma, _PSXGradeGain;

    float4 Vertex(float4 vertex : POSITION) : SV_POSITION { return vertex; }

    TEXTURE2D(_PSXBloomHighlights);
    TEXTURE2D(_PSXBloomGlow);
    TEXTURE2D(_PSXBloomScene);
    TEXTURE2D(_PSXBloomEmission);
    float4 _PSXBloomSize, _PSXBloomTint, _PSXBloomLayers;
    float3 _PSXBloomDiffusion;
    float _PSXEmissionStrength;

    float3 ReadBloom(TEXTURE2D_PARAM(tex, samp), float2 uv)
    {
        return SAMPLE_TEXTURE2D_LOD(tex, samp, uv, 0).rgb;
    }

    // Same maths and order as the separate blends in PSXBloom.shader. Keep them in step.
    float3 ApplyBloom(float3 scene, float2 uv)
    {
        float3 c = scene;
        if (_PSXBloomDiffusion.x > 0)
        {
            float2 d = 0.65 * _PSXBloomSize.xy;
            float3 soft = 0.25 * (ReadBloom(TEXTURE2D_ARGS(_PSXBloomScene, sampler_LinearClamp), uv + d)
                + ReadBloom(TEXTURE2D_ARGS(_PSXBloomScene, sampler_LinearClamp), uv - d)
                + ReadBloom(TEXTURE2D_ARGS(_PSXBloomScene, sampler_LinearClamp), uv + float2(d.x, -d.y))
                + ReadBloom(TEXTURE2D_ARGS(_PSXBloomScene, sampler_LinearClamp), uv + float2(-d.x, d.y)));
            c = lerp(c, soft, _PSXBloomDiffusion.x);
        }
        if (_PSXBloomDiffusion.y > 0)
        {
            float3 glow = ReadBloom(TEXTURE2D_ARGS(_PSXBloomGlow, sampler_LinearClamp), uv);
            // Ease out in deep shadow so the wide blur doesn't turn blacks grey.
            float weight = smoothstep(0.08, 0.52, Max3(glow.r, glow.g, glow.b));
            float luma = dot(scene, float3(0.2126, 0.7152, 0.0722));
            weight *= lerp(1.0, smoothstep(0.08, 0.55, luma), _PSXBloomDiffusion.z);
            c += saturate(glow * weight * _PSXBloomDiffusion.y) * (1.0 - c);
        }
        if (_PSXBloomLayers.x > 0)
        {
            float3 highlights = saturate(ReadBloom(TEXTURE2D_ARGS(_PSXBloomHighlights, sampler_LinearClamp), uv) * _PSXBloomTint.rgb);
            c = saturate(c + highlights * (_PSXBloomLayers.y > 0 ? 1.0 - c : 1.0));
        }
        if (_PSXBloomLayers.z > 0)
        {
            float3 energy = ReadBloom(TEXTURE2D_ARGS(_PSXBloomEmission, sampler_LinearClamp), uv);
            c += (1.0 - exp2(-energy * _PSXEmissionStrength)) * (1.0 - c);
        }
        return c;
    }

    float4 Grade(float3 c)
    {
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

    float4 GradeScene(float4 pos : SV_POSITION) : SV_Target
    {
        return Grade(LOAD_TEXTURE2D(_PSXGradeSource, uint2(pos.xy)).rgb);
    }

    float4 GradeSceneWithBloom(float4 pos : SV_POSITION) : SV_Target
    {
        float3 scene = LOAD_TEXTURE2D(_PSXGradeSource, uint2(pos.xy)).rgb;
        return Grade(ApplyBloom(scene, pos.xy * _PSXBloomSize.zw));
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "PSXRenderPipeline" }
        Cull Off ZWrite Off ZTest Always ColorMask RGB
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment GradeScene
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment GradeSceneWithBloom
            ENDHLSL
        }
    }
}
