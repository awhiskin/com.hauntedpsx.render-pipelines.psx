Shader "Hidden/HauntedPS1/PSX Depth Of Field"
{
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

    TEXTURE2D(_PSXDofScene);
    TEXTURE2D(_PSXDofDepth);
    TEXTURE2D(_PSXDofNear);
    TEXTURE2D(_PSXDofBehind);
    TEXTURE2D(_PSXDofFar);
    TEXTURE2D(_PSXDofSource);
    SAMPLER(sampler_LinearClamp);
    float4 _PSXDofSize;      // full width and height, half width and height
    float4 _PSXDofLens;      // near plane, far plane
    float4 _PSXDofHeldLens;  // the same for held objects, and their share of the depth range
    float4 _PSXDofNearRange; // blur = distance * x + y, times z
    float4 _PSXDofFarRange;
    float _PSXDofBands;
    float4 _PSXDofRadius;
    float4 _PSXDofHeldSoft;  // size of the held objects' own small blur, in pixels

    float4 Vertex(float4 vertex : POSITION) : SV_POSITION
    {
        return vertex;
    }

    float Distance(int2 pixel)
    {
        float d = LOAD_TEXTURE2D(_PSXDofDepth, pixel).r;
        #if !UNITY_REVERSED_Z
            d = 1 - d;
        #endif
        // PSXFirstPersonLayers squeezes held objects into the front of the range. Put them back where they are.
        float2 lens = _PSXDofLens.xy;
        float start = 1 - _PSXDofHeldLens.z;
        if (_PSXDofHeldLens.z > 0 && d > start)
        {
            d = (d - start) / _PSXDofHeldLens.z;
            lens = _PSXDofHeldLens.xy;
        }
        return lens.x * lens.y / (lens.x + d * (lens.y - lens.x));
    }

    bool Held(int2 pixel)
    {
        float d = LOAD_TEXTURE2D(_PSXDofDepth, pixel).r;
        #if !UNITY_REVERSED_Z
            d = 1 - d;
        #endif
        return _PSXDofHeldLens.z > 0 && d > 1 - _PSXDofHeldLens.z;
    }

    float Amount(float distance, float4 range)
    {
        float blur = saturate(distance * range.x + range.y);
        if (_PSXDofBands > 0) blur = ceil(blur * _PSXDofBands - 0.001) / _PSXDofBands;
        return blur * range.z;
    }

    float4 Pick(float4 pos, int layer)
    {
        int2 first = int2(pos.xy) * 2, last = int2(_PSXDofSize.xy) - 1;
        float4 sum = 0;
        for (int i = 0; i < 4; ++i)
        {
            int2 pixel = min(first + int2(i & 1, i >> 1), last);
            float distance = Distance(pixel);
            float weight = layer == 2 ? Amount(distance, _PSXDofFarRange) : Amount(distance, _PSXDofNearRange);
            // A wall you stand against can be a little blurred itself, and still has to count as behind the gun.
            if (layer == 1) weight = saturate(1 - 4 * weight);
            sum += float4(LOAD_TEXTURE2D(_PSXDofScene, pixel).rgb, 1) * weight;
        }
        return sum * 0.25;
    }

    float4 PickNear(float4 pos : SV_POSITION) : SV_Target { return Pick(pos, 0); }
    float4 PickBehind(float4 pos : SV_POSITION) : SV_Target { return Pick(pos, 1); }
    float4 PickFar(float4 pos : SV_POSITION) : SV_Target { return Pick(pos, 2); }

    float4 Disc(float4 pos : SV_POSITION) : SV_Target
    {
        float2 uv = pos.xy / _PSXDofSize.zw;
        const int count = 24;
        float4 sum = 0;
        for (int i = 0; i < count; ++i)
        {
            // Evenly spread over the disc by the golden angle.
            float angle = i * 2.39996323;
            float2 at = float2(cos(angle), sin(angle)) * sqrt((i + 0.5) / count);
            sum += SAMPLE_TEXTURE2D_LOD(_PSXDofSource, sampler_LinearClamp, uv + at * _PSXDofRadius.xy, 0);
        }
        return sum / count;
    }

    float4 Smooth(float4 pos : SV_POSITION) : SV_Target
    {
        float2 uv = pos.xy / _PSXDofSize.zw;
        float2 d = max(0.5 / _PSXDofSize.zw, _PSXDofRadius.xy * 0.18);
        return 0.25 * (SAMPLE_TEXTURE2D_LOD(_PSXDofSource, sampler_LinearClamp, uv + d, 0)
            + SAMPLE_TEXTURE2D_LOD(_PSXDofSource, sampler_LinearClamp, uv - d, 0)
            + SAMPLE_TEXTURE2D_LOD(_PSXDofSource, sampler_LinearClamp, uv + float2(d.x, -d.y), 0)
            + SAMPLE_TEXTURE2D_LOD(_PSXDofSource, sampler_LinearClamp, uv + float2(-d.x, d.y), 0));
    }

    // A small blur of the part of a held object that the near blur leaves sharp, like a front sight. What's beyond stays sharp.
    float4 SoftenHeld(float4 pos : SV_POSITION) : SV_Target
    {
        int2 pixel = int2(pos.xy), last = int2(_PSXDofSize.xy) - 1;
        float4 held = 0, beyond = 0;
        float4 c = 0;
        bool isHeld = false;
        for (int y = -3; y <= 3; ++y)
        for (int x = -3; x <= 3; ++x)
        {
            int2 at = clamp(pixel + int2(x, y), 0, last);
            float4 colour = float4(LOAD_TEXTURE2D(_PSXDofScene, at).rgb, 1);
            bool holds = Held(at);
            // Its near end is blurred later on, and mustn't leave a line round itself here.
            bool near = holds && Amount(Distance(at), _PSXDofNearRange) > 0.25;
            if (x == 0 && y == 0)
            {
                c = colour;
                isHeld = holds;
            }
            float2 away = float2(x, y) / _PSXDofHeldSoft.xy;
            float weight = near ? 0 : exp(-2 * dot(away, away));
            if (holds) held += colour * weight;
            else beyond += colour * weight;
        }
        if (held.a <= 0 || isHeld && Amount(Distance(pixel), _PSXDofNearRange) > 0.25) return c;
        float3 behind = isHeld && beyond.a > 0 ? beyond.rgb / beyond.a : c.rgb;
        return float4(lerp(behind, held.rgb / held.a, held.a / (held.a + beyond.a)), 1);
    }

    float4 Composite(float4 pos : SV_POSITION) : SV_Target
    {
        int2 pixel = int2(pos.xy);
        // Half-size texels start on even pixels, so an odd width or height isn't quite double.
        float2 uv = pos.xy * 0.5 / _PSXDofSize.zw;
        float distance = Distance(pixel);
        float3 c = LOAD_TEXTURE2D(_PSXDofScene, pixel).rgb;

        // Far blur stops at the outline of anything sharp in front of it.
        float4 far = SAMPLE_TEXTURE2D_LOD(_PSXDofFar, sampler_LinearClamp, uv, 0);
        if (far.a > 0.001) c = lerp(c, far.rgb / far.a, Amount(distance, _PSXDofFarRange));

        // Near blur spills over its own outline. Inside it, the sharp original gives way to what's behind.
        float4 near = SAMPLE_TEXTURE2D_LOD(_PSXDofNear, sampler_LinearClamp, uv, 0);
        if (near.a > 0.001)
        {
            float4 behind = SAMPLE_TEXTURE2D_LOD(_PSXDofBehind, sampler_LinearClamp, uv, 0);
            float own = Amount(distance, _PSXDofNearRange);
            if (behind.a > 0.001) c = lerp(c, behind.rgb / behind.a, own * saturate(behind.a * 8));
            c = lerp(c, near.rgb / near.a, saturate(near.a));
        }
        return float4(c, 1);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "PSXRenderPipeline" }
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            Name "Near"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment PickNear
            ENDHLSL
        }
        Pass
        {
            Name "Behind"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment PickBehind
            ENDHLSL
        }
        Pass
        {
            Name "Far"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment PickFar
            ENDHLSL
        }
        Pass
        {
            Name "Disc"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Disc
            ENDHLSL
        }
        Pass
        {
            Name "Smooth"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Smooth
            ENDHLSL
        }
        Pass
        {
            Name "Composite"
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Composite
            ENDHLSL
        }
        Pass
        {
            Name "Soften Held"
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment SoftenHeld
            ENDHLSL
        }
    }
}
