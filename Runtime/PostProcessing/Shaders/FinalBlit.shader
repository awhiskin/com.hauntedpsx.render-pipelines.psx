Shader "Hidden/HauntedPS1/FinalBlit"
{
    HLSLINCLUDE

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Macros.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/UnityInstancing.hlsl"

    #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderVariables.hlsl"
    #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"

    float4 _CameraAspectModeUVScaleBias;
    int _FlipY;
    TEXTURE2D(_FrameBufferTexture);

    struct Attributes
    {
        float4 vertex : POSITION;
        float2 uv : TEXCOORD0;
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float2 uvFramebuffer : TEXCOORD0;
        UNITY_VERTEX_OUTPUT_STEREO
    };

    Varyings Vertex(Attributes input)
    {
        Varyings output;
        output.positionCS = input.vertex;

        output.uvFramebuffer = input.uv * _CameraAspectModeUVScaleBias.xy + _CameraAspectModeUVScaleBias.zw;

        return output;
    }

    bool ShouldFlipY()
    {
        #if UNITY_UV_STARTS_AT_TOP
            return _FlipY == 1;
        #else
            return _FlipY != 1;
        #endif
    }

    float4 Fragment(Varyings input) : SV_Target0
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

        float2 positionFramebufferNDC = input.uvFramebuffer;
        if (ShouldFlipY())
            positionFramebufferNDC = ComputeRasterizationRTUVFlipVerticallyInBounds(positionFramebufferNDC);

        return ComputeRasterizationRTUVIsInBounds(positionFramebufferNDC)
            ? SAMPLE_TEXTURE2D_LOD(_FrameBufferTexture, s_point_clamp_sampler, positionFramebufferNDC, 0)
            : float4(0.0, 0.0, 0.0, 1.0);
    }

    // Parameters are in source pixels, independently of presentation aspect.
    float4 _PS2Output; // upscale smoothing, flicker, horizontal softness, colour bleed
    float _PS2Field;   // -1 progressive, otherwise source row parity

    float4 ReadOutput(float2 pixel)
    {
        float2 uv = ClampRasterizationRTUV(pixel * _ScreenSizeRasterizationRTScaled.zw);
        return SAMPLE_TEXTURE2D_LOD(_FrameBufferTexture, s_linear_clamp_sampler, uv, 0);
    }

    float4 FilterOutput(float2 pixel)
    {
        float4 center = ReadOutput(pixel);
        float3 vertical = ReadOutput(pixel - float2(0, 1)).rgb + ReadOutput(pixel + float2(0, 1)).rgb;
        float3 horizontal = ReadOutput(pixel - float2(1, 0)).rgb + ReadOutput(pixel + float2(1, 0)).rgb;
        float3 rgb = center.rgb + 0.25 * (_PS2Output.y * (vertical - 2 * center.rgb)
                                       + _PS2Output.z * (horizontal - 2 * center.rgb));

        // Diffuse only the chroma difference so bleed preserves fine text contrast.
        float3 delta = 0.5 * horizontal - rgb;
        float luma = dot(delta, float3(0.299, 0.587, 0.114));
        return float4(saturate(rgb + _PS2Output.w * (delta - luma)), center.a);
    }

    float4 FragmentPS2(Varyings input) : SV_Target0
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
        float2 uv = input.uvFramebuffer;
        if (ShouldFlipY())
            uv = ComputeRasterizationRTUVFlipVerticallyInBounds(uv);
        if (!ComputeRasterizationRTUVIsInBounds(uv))
            return float4(0, 0, 0, 1);

        float2 pixel = uv * _ScreenSizeRasterizationRTScaled.xy;
        pixel = lerp(floor(pixel) + 0.5, pixel, _PS2Output.x);
        if (_PS2Field < 0)
            return FilterOutput(pixel);

        // Bob deinterlace. Clamp to rows belonging to this field, even at odd heights.
        float last = _RasterizationRTScaledMaxSSAndUV.y - 1;
        float first = min(_PS2Field, last);
        float row = clamp((pixel.y - 0.5 - first) * 0.5, 0, floor((last - first) * 0.5));
        pixel.y = first + 2 * floor(row) + 0.5;
        return lerp(FilterOutput(pixel), FilterOutput(pixel + float2(0, 2)), frac(row));
    }
    ENDHLSL

    SubShader
    {
        Tags{ "RenderPipeline" = "PSXRenderPipeline" }

        Pass
        {
            Cull Off ZWrite Off ZTest Always

            HLSLPROGRAM
            // Required to compile gles 2.0 with standard srp library
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x
            #pragma target 3.0

            #pragma vertex Vertex
            #pragma fragment Fragment

            ENDHLSL
        }

        Pass
        {
            Name "PS2 Output"
            Cull Off ZWrite Off ZTest Always

            HLSLPROGRAM
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment FragmentPS2
            ENDHLSL
        }
    }
}
