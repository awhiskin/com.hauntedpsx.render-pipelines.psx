Shader "HauntedPSX/Classic Water"
{
    Properties
    {
        _Depth ("Half transmission distance (m)", Range(0.5,10)) = 4.5
        _Reflectance ("Minimum surface opacity", Range(0,1)) = 0.16
        _SkyIntensity ("Sky reflection intensity", Range(0,1.5)) = 1
        _Shade ("Water shade strength", Range(0,1)) = 0.68
        _GlintShade ("Glint reduction under cover", Range(0,1)) = 0.28
        _SkyLift ("Extra sky weight", Range(0,.3)) = .105
        _CloudContrast ("Cloud contrast", Range(1,3)) = 1.55
        _GlintSpread ("Glint spread", Range(.08,.65)) = .39
        _Spans ("Shade spans along X (m)", Vector) = (0,0,0,0)
        _Deck ("Shade Z centre, inner, outer and X feather (m)", Vector) = (0,2,10,3)
        [Header(Ripples)]
        [NoScaleOffset] _Sequence ("Normal sequence (linear RG)", 2DArray) = "" {}
        _TimeOffset ("Motion offset (seconds)", Float) = 0
        _Scale ("Layer A tiles per metre", Float) = 0.16
        _ScaleB ("Layer B tiles per metre", Float) = 0.277
        _Flow ("Scroll A (XY), B (ZW)", Vector) = (0.04,0.02,-0.02,0.03)
        _Current ("Current XZ (m/s, replaces scroll when nonzero)", Vector) = (0,0,0,0)
        [ToggleUI] _ChannelOffset ("Subtract channel Z from UV3.y for X flow", Float) = 0
        _ShoreFade ("Shore fade (m)", Range(0,1)) = 0
        _ChannelShade ("Channel darkening from UV3.z", Range(0,0.6)) = 0
        _ChannelWidth ("Channel shade width", Range(0.1,0.9)) = 0.5
        _BankFoam ("Foam from UV3.x", Range(0,2)) = 0
        _BankFoamStrength ("Bank and pool foam strength", Range(0,1)) = .6
        _Waves ("Wave strength", Range(0,1)) = 0.18
        [Header(Impacts)]
        [NoScaleOffset] _ContactMasks ("Ring / foam / wake / spray", 2D) = "white" {}
        _Foam ("Foam and spray", Color) = (0.82,0.94,0.96,0.88)
        _Wake ("Ripple strength", Range(0,2)) = 1
        [NoScaleOffset] _Sky ("Static sky", Cube) = "" {}
    }
    SubShader
    {
        Tags { "WaterOptics"="DepthBlend" }
        HLSLINCLUDE
            #include "RiverMotion.hlsl"
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Foam, _Current;
                float _BankFoam, _BankFoamStrength, _ChannelOffset, _ChannelShade;
                float _ChannelWidth, _ShoreFade;
                float4 _Flow, _Spans, _Deck;
                float _Wake, _TimeOffset, _ScaleB, _Depth, _Reflectance, _Scale, _Waves;
                float _SkyIntensity, _Shade, _GlintShade;
                float _SkyLift, _CloudContrast, _GlintSpread;
            CBUFFER_END

            TEXTURE2D(_ContactMasks);
            SAMPLER(sampler_ContactMasks);
            int _PSXWaterImpactCount;
            float4 _PSXWaterImpacts[8];
        ENDHLSL
        Pass
        {
            Name "PSXWater"
            Tags { "LightMode"="PSXWater" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            Cull Off ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            TEXTURE2D(_PSXWaterTrailMap);
            TEXTURECUBE(_Sky);
            SAMPLER(sampler_Sky);
            TEXTURE2D_ARRAY(_Sequence);
            SAMPLER(sampler_Sequence);
            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 slope : TEXCOORD1;
                float3 bank : TEXCOORD2;
                float shore : TEXCOORD3;
            };

            Varyings Vert(float3 position : POSITION, float4 bank : TEXCOORD2, float2 edge : TEXCOORD3)
            {
                Varyings o;
                o.shore = edge.x;
                o.world = TransformObjectToWorld(position);
                float3 wave = RiverWave(o.world.xz,0);
                o.world.y += wave.x;
                o.slope = wave.yz;
                // Width is the fraction of the river at or above half shade.
                // UV3.w keeps the fade at drops independent of the lateral falloff.
                float width = clamp(_ChannelWidth, .1, .9);
                float feather = min(width, 1 - width);
                float shade = smoothstep(1 - width - feather, 1 - width + feather, bank.z);
                o.bank = float3(bank.x * _BankFoam, bank.y * _ChannelOffset, shade * bank.w * _ChannelShade);
                o.position = TransformWorldToHClip(o.world);
                return o;
            }

            TEXTURE2D(_PSXWaterDepth);
            float _HasWaterDepth;

            float EyeDepth(int2 pixel)
            {
                float z = LOAD_TEXTURE2D(_PSXWaterDepth, pixel).r;
                #if !UNITY_REVERSED_Z
                    z = 1 - z;
                #endif
                if (UNITY_MATRIX_P._m33 == 1) return lerp(_ProjectionParams.z, _ProjectionParams.y, z);
                return _ProjectionParams.y * _ProjectionParams.z / lerp(_ProjectionParams.y, _ProjectionParams.z, z);
            }

            float2 Wave(float2 uv, float slice)
            {
                return SAMPLE_TEXTURE2D_ARRAY(_Sequence, sampler_Sequence, uv, slice).rg * 2 - 1;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float3 eye = _WorldSpaceCameraPos - i.world;
                float distanceWS = length(eye);
                bool ortho = UNITY_MATRIX_P._m33 == 1;
                float3 view = ortho ? UNITY_MATRIX_V[2].xyz : eye / max(distanceWS, 0.001);
                float2 uv = i.world.xz - float2(0, i.bank.y);
                float tRiver = _Time.y + _TimeOffset;
                bool river = dot(_Current.xz, _Current.xz) > 0;
                float2 drift = tRiver * _Current.xz;
                float2 a = Wave(river ? (uv - drift) * _Scale : uv * _Scale + tRiver * _Flow.xy, 0);
                float2 b = Wave((river ? (uv - .76 * drift) * _ScaleB : uv * _ScaleB + tRiver * _Flow.zw).yx, 5).yx;
                float2 ripple = (a + b) * _Waves - i.slope;
                float3 contact = SAMPLE_TEXTURE2D_LOD(_PSXWaterTrailMap, s_linear_clamp_sampler,
                    _RiverMotion.x > 0 ? StampUV(i.world.xz) : i.position.xy / _ScreenSizeRasterization.xy, 0).xyz;
                float foam = contact.z * (1.65 + .65 * a.x + .45 * b.y);
                if (i.bank.x > 0)
                {
                    // The envelope stays on the bank while broken crests pass through it.
                    float2 chop = Wave((uv - drift * .68) * .39 + .04 * b + tRiver * .016, 2);
                    float crest = i.bank.x + .61 * chop.x + .32 * a.y - .22 * b.x;
                    foam += _BankFoamStrength * saturate(i.bank.x * 3) * smoothstep(.22, .88, crest) * saturate(.88 + .42 * chop.y);
                }
                ripple += contact.xy * _Wake;
                [loop] for (int j = 0; j < _PSXWaterImpactCount; ++j)
                {
                    float4 hit = _PSXWaterImpacts[j];
                    hit.w = abs(hit.w);
                    float2 delta = i.world.xz - hit.xy;
                    float radius = length(delta);
                    float t = hit.z;
                    float fade = (1 - t * 0.5) * min(1, hit.w * 1.5);
                    float front = 0.22 * hit.w + t * (1.6 + hit.w);
                    if (radius > front + 1.4 + 0.22 * hit.w) continue;
                    float x = (radius - front) / (0.14 + 0.22 * hit.w);
                    float band = saturate(1 - abs(x + 0.75) * 0.5);
                    float crest = sin(x * 5 + (a.x + b.y) * 0.6) * band;
                    ripple += delta / max(0.001, radius) * (crest * fade * _Wake * 0.43);
                    float froth = saturate(1 - abs(x + a.x * 0.6)) + saturate(1 - abs(x + 1.6 + b.y)) * 0.42;
                    foam += froth * fade * saturate(1.7 - t) * saturate(0.78 + a.y + b.x);
                }
                // Keep deck shade independent of sky intensity.
                float x = i.world.x + .55 * a.x;
                float feather = max(.01, _Deck.w);
                float4 edges = smoothstep(_Spans - feather, _Spans + feather, x);
                float cover = saturate(edges.x - edges.y + edges.z - edges.w);
                cover *= 1 - smoothstep(_Deck.y, _Deck.z, abs(i.world.z - _Deck.x + .6 * b.y));
                float grazing = 1 - saturate(view.y);
                // Preserve the original waterline and chase views.
                float elevated = smoothstep(5, 23, _WorldSpaceCameraPos.y - TransformObjectToWorld(float3(0,0,0)).y);
                float overhead = elevated * smoothstep(.12, .72, view.y);
                float fade = saturate(1 - distanceWS / lerp(86, 158, elevated));

                // A slower layer turns the sky across the valley.
                float2 swell = Wave(uv * float2(.042,.065) + (river ? -drift * float2(.042,.065) : tRiver * float2(.011,-.027)), 3);
                float3 normal = normalize(float3(ripple.x,1,ripple.y) + float3(swell.x,0,swell.y) * .25);
                float3 ray = reflect(-view, normal);
                ray.y = abs(ray.y);
                float3 sky = SAMPLE_TEXTURECUBE_LOD(_Sky,sampler_Sky,ray,1).rgb;
                float luminance = dot(sky,float3(.21,.72,.07));
                sky = saturate(sky + (luminance - .69) * (_CloudContrast - 1)) * _SkyIntensity;
                float3 body = float3(.072,.234,.222) * (1 - _Shade * cover * float3(1,.82,.68));

                // Broad moving teal bands follow the existing swell texture.
                float patchTone = smoothstep(-.24, .28, swell.x - .65 * swell.y);
                body *= lerp(float3(1,1,1), lerp(float3(.50,.64,.78), float3(1.25,1.32,1.46), patchTone), overhead);

                float shine = dot(ray,normalize(float3(.27,.43,1)));
                float face = dot(view.xz,normal.xz);
                float fleck = smoothstep(.14,.48,.78*swell.x - swell.y*.58 + .7*a.x - .56*b.y);
                float lobe = smoothstep(1 - _GlintSpread,.98,shine);
                float crest = smoothstep(.015,.15,face + .07*swell.y);
                float3 glint = float3(.36,.38,.37) * fleck * (.25 + .75*lobe) * fade * (1 - _GlintShade * cover);
                float weight = saturate(.17 + .145 * overhead + .41 * pow(grazing,3) + _SkyLift + (.29*crest - .132) * fade);
                // Shade the channel beneath the glints, foam and atmospheric fog.
                float3 water = lerp(body,sky,weight) + .35 * ripple.y;
                water = water * (1 - i.bank.z * float3(1, .88, .71)) + glint;
                water = lerp(water, _Foam.rgb, saturate(foam * _Foam.a));
                FogFalloffData fog = EvaluateFogFalloffData(i.world, _WorldSpaceCameraPos, TransformWorldToView(i.world),
                    _FogFalloffMode, _FogHeightFalloffMirrored, _FogDistanceScaleBias, _FogFalloffCurvePower);
                water = lerp(water, DirectionalFogColor(_FogColor.rgb, -eye), saturate(fog.falloff * _FogColor.a));
                // Blend in place, with no scene-colour lookup or displaced UVs.
                float transmission = .43;
                if (_HasWaterDepth > 0)
                {
                    float surface = -TransformWorldToView(i.world).z;
                    float path = max(0, EyeDepth(int2(i.position.xy)) - surface);
                    transmission = exp2(-path / max(.01, _Depth));
                }
                float sheen = saturate((water.g - .45) * 1.9);
                // Keep the extra sky light from hiding the bottom between glints.
                sheen = min(sheen, saturate(glint.g * 1.15 + .07));
                float opacity = lerp(_Reflectance, .74, grazing * grazing * grazing);
                transmission *= (1 - opacity) * (1 - sheen) * (1 - saturate(foam * _Foam.a));
                float alpha = 1 - transmission;
                if (_ShoreFade > 0)
                {
                    float variation = clamp(.09 * a.x + .06 * b.y, -.075, .075);
                    alpha *= smoothstep(0, _ShoreFade, i.shore + variation);
                }
                return float4(water, alpha);
            }
            ENDHLSL
        }
        UsePass "HauntedPSX/Planar Water/PSXWaterSpray"
        UsePass "HauntedPSX/Planar Water/PSXWaterTrail"
    }
}
