Shader "HauntedPSX/Local Distortion"
{
    Properties
    {
        [Enum(Heat Haze,0,Shockwave,1)] _Mode ("Effect", Float) = 0
        _Pixels ("Displacement (raster pixels)", Range(-16,16)) = 3
        _Width ("Ring width", Range(0.05,0.6)) = 0.25
        _Speed ("Haze speed", Float) = 5
        _Frequency ("Haze frequency", Float) = 12
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Name "PSXDistortion"
            Tags { "LightMode"="PSXDistortion" }
            Cull Off ZWrite Off ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"

            TEXTURE2D(_PSXDistortionSource);
            float4 _PSXDistortionSize;
            CBUFFER_START(UnityPerMaterial)
                float _Mode, _Pixels, _Width, _Speed, _Frequency;
            CBUFFER_END

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float alpha : COLOR;
            };

            Varyings Vert(float3 position : POSITION, float2 uv : TEXCOORD0, float4 color : COLOR)
            {
                Varyings o;
                o.position = TransformObjectToHClip(position);
                o.uv = uv;
                o.alpha = color.a;
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float r = length(p);
                float2 direction;
                float mask;
                if (_Mode > 0.5)
                {
                    float band = (1 - r) / max(_Width, 0.001);
                    mask = saturate(1 - abs(2 * band - 1));
                    direction = p / max(r, 0.001);
                    #if UNITY_UV_STARTS_AT_TOP
                        direction.y = -direction.y;
                    #endif
                }
                else
                {
                    float t = _Time.y * _Speed;
                    float2 q = p * _Frequency;
                    direction = sin(q.yx - t + sin(q.xy * 0.7 + t * 0.6)) * float2(1, 0.45);
                    mask = 1 - smoothstep(0.25, 1, r);
                }
                float alpha = saturate(mask * i.alpha);
                clip(alpha - 0.001);
                float2 pixel = floor(i.position.xy + direction * (_Pixels * alpha));
                pixel = clamp(pixel, 0, _PSXDistortionSize.xy - 1);
                return float4(LOAD_TEXTURE2D(_PSXDistortionSource, int2(pixel)).rgb, alpha);
            }
            ENDHLSL
        }
    }
}
