Shader "Hidden/HauntedPS1/PSX Bloom"
{
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

    TEXTURE2D(_PSXBloomSource);
    SAMPLER(sampler_LinearClamp);
    float4 _PSXBloomSize;
    float4 _PSXBloomSamples;
    float4 _PSXBloomParams;
    float4 _PSXBloomTint;
    float _PSXBloomOffset;
    float _PSXEmissionStrength;
    float3 _PSXBloomDiffusion;
    TEXTURE2D(_PSXBloomOriginal);

    float4 Vertex(float4 vertex : POSITION) : SV_POSITION
    {
        return vertex;
    }

    float3 ReadBloom(float2 uv)
    {
        return SAMPLE_TEXTURE2D(_PSXBloomSource, sampler_LinearClamp, uv).rgb;
    }

    float3 Highlight(float3 c)
    {
        float brightness = Max3(c.r, c.g, c.b);
        float delta = brightness - _PSXBloomParams.x;
        float knee = _PSXBloomParams.y;
        float soft = clamp(delta + knee, 0.0, 2.0 * knee);
        soft = soft * soft / max(4.0 * knee, 0.0001);
        return c * (max(soft, delta) / max(brightness, 0.0001));
    }

    float3 Prefilter(float2 pixel, bool highlights)
    {
        float2 stepUV = _PSXBloomSize.xy * _PSXBloomParams.zw;
        float2 first = (pixel - 0.5 + 0.5 * _PSXBloomSamples.zw) * stepUV;
        float2 stride = stepUV * _PSXBloomSamples.zw;
        float3 sum = 0;
        [loop] for (int y = 0; y < (int)_PSXBloomSamples.y; ++y)
        {
            [loop] for (int x = 0; x < (int)_PSXBloomSamples.x; ++x)
            {
                float2 uv = first + float2(x, y) * stride;
                float3 c = SAMPLE_TEXTURE2D_LOD(_PSXBloomSource, sampler_LinearClamp, uv, 0).rgb;
                sum += highlights ? Highlight(c) : c;
            }
        }
        return sum * _PSXBloomSamples.z * _PSXBloomSamples.w;
    }

    float4 Extract(float4 pos : SV_POSITION) : SV_Target
    {
        return float4(Prefilter(pos.xy, true), 1);
    }

    float4 Blur(float4 pos : SV_POSITION) : SV_Target
    {
        float2 uv = pos.xy * _PSXBloomSize.xy;
        float2 d = _PSXBloomSize.xy * _PSXBloomOffset;
        return float4(0.25 * (ReadBloom(uv + d) + ReadBloom(uv - d)
            + ReadBloom(uv + float2(d.x, -d.y)) + ReadBloom(uv + float2(-d.x, d.y))), 1);
    }

    float4 Composite(float4 pos : SV_POSITION) : SV_Target
    {
        return float4(ReadBloom(pos.xy * _PSXBloomSize.zw) * _PSXBloomTint.rgb, 0);
    }

    float3 BoxSample(float2 uv, float2 d)
    {
        return 0.25 * (ReadBloom(uv + d) + ReadBloom(uv - d)
            + ReadBloom(uv + float2(d.x, -d.y)) + ReadBloom(uv + float2(-d.x, d.y)));
    }

    float4 Downsample(float4 pos : SV_POSITION) : SV_Target
    {
        return float4(Prefilter(pos.xy, false), 1);
    }

    float4 EmissionComposite(float4 pos : SV_POSITION) : SV_Target
    {
        // Compress only after the blur so energy above white reaches nearby pixels.
        float3 energy = ReadBloom(pos.xy * _PSXBloomSize.zw);
        return float4(1.0 - exp2(-energy * _PSXEmissionStrength), 0);
    }

    float4 SoftFocus(float4 pos : SV_POSITION) : SV_Target
    {
        return float4(BoxSample(pos.xy * _PSXBloomSize.zw, 0.65 * _PSXBloomSize.xy), _PSXBloomDiffusion.x);
    }

    float4 DiffuseGlow(float4 pos : SV_POSITION) : SV_Target
    {
        float3 c = ReadBloom(pos.xy * _PSXBloomSize.zw);
        // Ease out in deep shadow so the wide blur doesn't turn blacks grey.
        float weight = smoothstep(0.08, 0.52, Max3(c.r, c.g, c.b));
        if (_PSXBloomDiffusion.z > 0)
        {
            float3 original = SAMPLE_TEXTURE2D(_PSXBloomOriginal, sampler_LinearClamp, pos.xy * _PSXBloomSize.zw).rgb;
            float luma = dot(original, float3(0.2126, 0.7152, 0.0722));
            weight *= lerp(1.0, smoothstep(0.08, 0.55, luma), _PSXBloomDiffusion.z);
        }
        return float4(c * weight * _PSXBloomDiffusion.y, 0);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "PSXRenderPipeline" }
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment Extract
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment Blur
            ENDHLSL
        }
        Pass
        {
            Blend One One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment Composite
            ENDHLSL
        }
        Pass
        {
            Blend Off
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment Downsample
            ENDHLSL
        }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment SoftFocus
            ENDHLSL
        }
        Pass
        {
            Blend OneMinusDstColor One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment DiffuseGlow
            ENDHLSL
        }
        Pass
        {
            Blend OneMinusDstColor One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment Composite
            ENDHLSL
        }
        Pass
        {
            Blend OneMinusDstColor One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment EmissionComposite
            ENDHLSL
        }
    }
}
