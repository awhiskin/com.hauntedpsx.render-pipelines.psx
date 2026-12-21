Shader "Hidden/HauntedPS1/FinalBlit"
{
    Properties
    {
        [HideInInspector] _OutputDstBlend("Destination blend", Float) = 0
    }

    HLSLINCLUDE
    int _PSXOverlayCamera;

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
            : float4(0.0, 0.0, 0.0, 1.0 - _PSXOverlayCamera);
    }

    float4 _PS2Output; // host smoothing, PMODE.ALP / 255, softness, bleed
    float2 _PS2Field;  // parity (-1 progressive), SMODE2.FFMD

    // The pipeline stores the top of the image at the high end of the active
    // texture range. GS DBY increases downwards from that top edge.
    float4 ReadCircuit(float x, float row)
    {
        float2 uv = float2(x, _ScreenSizeRasterization.y - row - 0.5) * _ScreenSizeRasterizationRTScaled.zw;
        uv = ClampRasterizationRTUV(uv);
        return SAMPLE_TEXTURE2D_LOD(_FrameBufferTexture, s_linear_clamp_sampler, uv, 0);
    }

    float4 MergeCircuits(float x, float row)
    {
        float4 rc1 = ReadCircuit(x, row);
        // PS2SDK graph_set_framebuffer_filtered uses DBY+1 and a shorter
        // DISPLAY2. Outside RC2 the GS selects BGCOLOR (black here).
        if (_PS2Output.y < 1.0)
        {
            float4 rc2 = row + 1 < _ScreenSizeRasterization.y ? ReadCircuit(x, row + 1) : 0;
            rc1.rgb = lerp(rc2.rgb, rc1.rgb, _PS2Output.y);
            if (_PSXOverlayCamera) rc1.a = lerp(rc2.a, rc1.a, _PS2Output.y);
        }
        return rc1;
    }

    float4 PresentField(float x, float scanLine)
    {
        float last = _ScreenSizeRasterization.y - 1;
        float4 color;
        if (_PS2Field.x < 0)
        {
            scanLine = clamp(scanLine, 0, last);
            float row = floor(scanLine);
            color = MergeCircuits(x, row);
            if (_PS2Output.x > 0)
                color = lerp(color, MergeCircuits(x, min(row + 1, last)), frac(scanLine));
        }
        else
        {
            // GS manual §5, Interlace Read. FIELD skips rows, FRAME consumes
            // every row of a field-sized buffer. Bob only after merging each pair.
            bool frame = _PS2Field.y > 0;
            float first = frame ? 0 : min(_PS2Field.x, last);
            float stride = frame ? 1 : 2;
            float end = floor((last - first) / stride);
            float index = clamp((scanLine - _PS2Field.x) * 0.5, 0, end);
            float row = first + stride * floor(index);
            color = lerp(MergeCircuits(x, row), MergeCircuits(x, min(row + stride, last)), frac(index));
        }
        return color;
    }

    float4 FragmentPS2(Varyings input) : SV_Target0
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
        if (!ComputeRasterizationRTUVIsInBounds(input.uvFramebuffer))
            return float4(0, 0, 0, 1 - _PSXOverlayCamera);

        float2 uv = input.uvFramebuffer;
        if (ShouldFlipY())
            uv = ComputeRasterizationRTUVFlipVerticallyInBounds(uv);
        float2 pixel = uv * _ScreenSizeRasterizationRTScaled.xy;
        pixel.y = _ScreenSizeRasterization.y - pixel.y;
        if (_PS2Field.x >= 0 && _PS2Field.y > 0)
            pixel.y *= 2;
        // At fractional scales (e.g. 448 to 720) an entire display row can
        // land on a texel boundary. Resolve interpolation noise consistently.
        float2 nearest = floor(pixel + 0.000244140625) + 0.5;
        pixel = lerp(nearest, pixel, _PS2Output.x);
        float scanLine = pixel.y - 0.5;
        float4 color = PresentField(pixel.x, scanLine);

        // Optional display effects, separate from GS scanout.
        if (_PS2Output.z + _PS2Output.w > 0)
        {
            float4 delta = 0.5 * (PresentField(pixel.x - 1, scanLine)
                                 + PresentField(pixel.x + 1, scanLine)) - color;
            float luma = dot(delta.rgb, float3(0.299, 0.587, 0.114));
            color.rgb = saturate(color.rgb + 0.5 * _PS2Output.z * delta.rgb + _PS2Output.w * (delta.rgb - luma));
            // Keep premultiplied coverage aligned with the horizontal colour filter.
            if (_PSXOverlayCamera) color.a += 0.5 * _PS2Output.z * delta.a;
        }
        return color;
    }
    ENDHLSL

    SubShader
    {
        Tags{ "RenderPipeline" = "PSXRenderPipeline" }

        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend One [_OutputDstBlend]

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
            Blend One [_OutputDstBlend]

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
