Shader "HauntedPSX/Classic Waterfall"
{
    Properties
    {
        [NoScaleOffset] _Sequence ("Normal sequence from Flowing", 2DArray) = "" {}
        _Body ("Sheet", Color) = (.145,.235,.245,.84)
        _Foam ("Whitewater", Color) = (.64,.73,.74,.91)
        [HideInInspector][PerRendererData] _FallOverrides ("Speed, splash, mist, enabled", Vector) = (0,0,0,0)
        _FallSpeed ("Sheet speed", Range(0,2)) = .56
        _SplashStrength ("Splash strength", Range(0,2)) = 1
        _MistStrength ("Mist strength", Range(0,2)) = 1
        _TimeOffset ("Motion offset (seconds)", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" }
        Pass
        {
            Tags { "LightMode"="PSXLit" }
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Off ZWrite Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"
            TEXTURE2D_ARRAY(_Sequence);
            SAMPLER(sampler_Sequence);
            CBUFFER_START(UnityPerMaterial)
                float4 _Body, _Foam, _FallOverrides;
                float _TimeOffset, _FallSpeed, _SplashStrength, _MistStrength;
            CBUFFER_END

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                float4 data : TEXCOORD1;
                float speedOrFade : TEXCOORD2;
            };

            Varyings Vert(float3 position : POSITION, float4 data : TEXCOORD0)
            {
                Varyings o;
                float3 settings = _FallOverrides.w > 0 ? _FallOverrides.xyz :
                    float3(_FallSpeed, _SplashStrength, _MistStrength);
                o.speedOrFade = settings.x;
                o.data = data;
                float2 corner = data.xy * 2 - 1;
                float2 offset = 0;
                if (data.w < 0)
                {
                    float seed = data.z;
                    float3 r = frac(seed * float3(17,31,73));
                    bool mist = data.w < -1;
                    float life = mist ? 1.1 + .85 * r.y : .34 + .41 * r.y;
                    float t = frac((_Time.y + _TimeOffset) / life + seed);
                    // Concentrate spray at the toe of the sheet. Only the haze drifts away.
                    position.x += (r.x - .5) * t * (mist ? .32 : .14);
                    position.z += t * (mist ? .17 : .07);
                    float pulse = 4 * t * (1 - t);
                    position.y += mist ? .025 + t * (.12 + .12 * r.x) : -.018 + (.035 + .044 * r.y) * pulse;
                    offset = corner * (mist ? float2(.235,.135) * (.68 + t) : float2(.121,.068) * (.52 + .56 * r.z + .4 * t));
                    o.speedOrFade = pulse * (mist ? settings.z : settings.y);
                }
                o.world = TransformObjectToWorld(position) + UNITY_MATRIX_V[0].xyz * offset.x + UNITY_MATRIX_V[1].xyz * offset.y;
                o.position = TransformWorldToHClip(o.world);
                return o;
            }

            float2 Noise(float2 uv)
            {
                return SAMPLE_TEXTURE2D_ARRAY(_Sequence, sampler_Sequence, uv, 2).rg * 2 - 1;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float4 d = i.data;
                float4 color = _Foam;
                if (d.w > 0)
                {
                    float2 uv = float2(d.x * d.z, d.y * d.w - i.speedOrFade * _Time.y - _TimeOffset);
                    // A broad oblique ripple bends the streaks across tile boundaries.
                    // Work in flight time so the distortion descends with the sheet.
                    float2 bend = Noise(float2(.127 * uv.x + .074 * uv.y, .173 * uv.y - .053 * uv.x));
                    float2 threads = Noise(uv * float2(.46,.39) + bend * float2(.095,.16));
                    float2 churn = Noise(uv * float2(1.91,1.37) + threads * .09 + bend * .21);
                    float edge = min(d.x, 1 - d.x) * d.z;
                    float white = .19 + .33 * d.y + .49 * threads.x + .29 * churn.y + .19 * bend.y;
                    color = lerp(_Body, _Foam, smoothstep(.08,.97,white));
                    color.a *= (1 - smoothstep(.81,1.,d.y)*.56) * smoothstep(0,.16,edge + threads.y * .22 + churn.x * .1);
                }
                else
                {
                    float2 p = d.xy * 2 - 1;
                    float radial = saturate(1 - dot(p,p));
                    float2 froth = Noise(d.xy * float2(.41,.26) + float2(d.z, -.19 * (_Time.y + _TimeOffset)));
                    float broken = smoothstep(.18,.72,radial + .69 * froth.x + .34 * froth.y);
                    color.rgb = lerp(_Foam.rgb, float3(.89,.94,.92),.57);
                    color.a *= saturate(i.speedOrFade * (d.w < -1 ? .16 * radial * radial : .49 * radial * broken));
                }
                FogFalloffData fog = EvaluateFogFalloffData(i.world, _WorldSpaceCameraPos, TransformWorldToView(i.world),
                    _FogFalloffMode, _FogHeightFalloffMirrored, _FogDistanceScaleBias, _FogFalloffCurvePower);
                color.rgb = lerp(color.rgb, DirectionalFogColor(_FogColor.rgb, i.world - _WorldSpaceCameraPos), saturate(fog.falloff * _FogColor.a));
                return color;
            }
            ENDHLSL
        }
    }
}
