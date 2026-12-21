Shader "HauntedPSX/Planar Water"
{
    Properties
    {
        _Tint ("Deep colour", Color) = (0.055,0.25,0.27,1)
        _Depth ("Absorption distance (m)", Float) = 4
        _Shore ("Shore fade (m)", Float) = 0.45
        _Fallback ("Missing environment colour", Color) = (0.46,0.61,0.68,1)
        _Reflectance ("Face-on reflection", Range(0,1)) = 0.12
        [Header(Ripples)]
        [Enum(Normal Map,0,Procedural,1,Sequence,2)] _Procedural ("Ripple source", Float) = 2
        [NoScaleOffset] _Sequence ("Normal sequence (linear RG)", 2DArray) = "" {}
        _FPS ("Sequence frames per second", Range(0,60)) = 8
        _TimeOffset ("Motion offset (seconds)", Float) = 0
        _StartFrame ("Starting frame", Float) = 0
        [NoScaleOffset][Normal] _NormalMap ("Ripple normal", 2D) = "bump" {}
        _Scale ("Layer A tiles per metre", Float) = 0.16
        _ScaleB ("Layer B tiles per metre", Float) = 0.277
        _Flow ("Scroll A (XY), B (ZW)", Vector) = (0.04,0.02,-0.02,0.03)
        _Waves ("Wave strength", Range(0,1)) = 0.18
        [Header(Impacts)]
        [NoScaleOffset] _ContactMasks ("Ring / foam / wake / spray", 2D) = "white" {}
        _EdgeFoam ("Contact foam", Range(0,1)) = 0
        _EdgeWidth ("Contact depth (m)", Range(0.05,2)) = 0.48
        _Foam ("Foam and spray", Color) = (0.82,0.94,0.96,0.88)
        _Wake ("Ripple strength", Range(0,2)) = 1
        [Header(Optics)]
        _Pixels ("Refraction distortion (pixels)", Range(0,32)) = 6
        _MirrorPixels ("Reflection distortion (pixels)", Range(0,32)) = 6
        _RefractTint ("Refraction tint", Color) = (1,1,1,1)
        _ReflectTint ("Reflection tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        HLSLINCLUDE
            #include "RiverMotion.hlsl"
            #include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Foam;
                float _Wake, _EdgeFoam, _EdgeWidth;
                float4 _Tint, _Fallback, _Flow, _ReflectTint, _RefractTint;
                float _TimeOffset, _ScaleB, _FPS, _StartFrame, _MirrorPixels;
                float _Procedural, _Depth, _Shore, _Reflectance, _Scale, _Waves, _Pixels;
            CBUFFER_END

            TEXTURE2D(_ContactMasks);
            SAMPLER(sampler_ContactMasks);
            int _PSXWaterImpactCount;
            float4 _PSXWaterImpacts[8];
            float4 _PSXWaterTrailData[128];
            float _PSXWaterHeight;

            float2 Corner(uint vertex)
            {
                uint corner = vertex % 6;
                return float2(corner == 1 || corner == 4 || corner == 5 ? 1 : -1,
                              corner == 2 || corner == 3 || corner == 5 ? 1 : -1);
            }
        ENDHLSL
        Pass
        {
            Name "PSXWater"
            Tags { "LightMode"="PSXWater" }
            Cull Off ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            TEXTURE2D(_PSXWaterColor);
            TEXTURE2D(_PSXWaterTrailMap);
            TEXTURE2D(_PSXWaterDepth);
            TEXTURE2D(_PSXWaterMirror);
            TEXTURECUBE(_PSXEnvironmentCube);
            SAMPLER(sampler_PSXEnvironmentCube);
            float4 _PSXEnvironmentParams;
            float _PSXWaterRange, _PSXWaterRefraction;
            float _PSXWaterFrames;
            TEXTURE2D_ARRAY(_Sequence);
            SAMPLER(sampler_Sequence);
            TEXTURE2D(_NormalMap);
            SAMPLER(sampler_NormalMap);
            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
            };

            Varyings Vert(float3 position : POSITION)
            {
                Varyings o;
                o.world = TransformObjectToWorld(position);
                o.position = TransformWorldToHClip(o.world);
                return o;
            }

            float EyeDepth(int2 pixel)
            {
                float z = LOAD_TEXTURE2D(_PSXWaterDepth, pixel).r;
                #if !UNITY_REVERSED_Z
                    z = 1 - z;
                #endif
                if (UNITY_MATRIX_P._m33 == 1) return lerp(_ProjectionParams.z, _ProjectionParams.y, z);
                return _ProjectionParams.y * _ProjectionParams.z / lerp(_ProjectionParams.y, _ProjectionParams.z, z);
            }

            float2 Ripple(float2 uv)
            {
                if (_Procedural < 0.5)
                    return UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv)).xy;
                if (_Procedural > 1.5 && _PSXWaterFrames > 0)
                {
                    float frame = _StartFrame + (_Time.y + _TimeOffset) * _FPS;
                    float first = floor(frame);
                    float2 slices = frac(float2(first, first + 1) / _PSXWaterFrames) * _PSXWaterFrames;
                    float2 a = SAMPLE_TEXTURE2D_ARRAY(_Sequence, sampler_Sequence, uv, round(slices.x)).rg;
                    float2 b = SAMPLE_TEXTURE2D_ARRAY(_Sequence, sampler_Sequence, uv, round(slices.y)).rg;
                    return lerp(a, b, frac(frame)) * 2 - 1;
                }
                float2 phase = uv * 6.283185;
                phase += 1.8 * sin(phase.yx * float2(0.73, 0.43) + phase * 0.29);
                return float2(cos(phase.x + sin(phase.y)), sin(phase.y * 3 + cos(phase.x))) * 0.5;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float3 eye = _WorldSpaceCameraPos - i.world;
                float distanceWS = length(eye);
                bool ortho = UNITY_MATRIX_P._m33 == 1;
                float3 view = ortho ? UNITY_MATRIX_V[2].xyz : eye / max(distanceWS, 0.001);
                float2 uv = i.world.xz;
                float2 a = Ripple(uv * _Scale + (_Time.y + _TimeOffset) * _Flow.xy);
                float2 b = Ripple((uv * _ScaleB + (_Time.y + _TimeOffset) * _Flow.zw).yx).yx;
                float2 ripple = (a + b) * _Waves;
                float3 contact = SAMPLE_TEXTURE2D_LOD(_PSXWaterTrailMap, s_linear_clamp_sampler,
                    i.position.xy / _ScreenSizeRasterization.xy, 0).xyz;
                float foam = contact.z;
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
                float3 normal = normalize(float3(ripple.x, 1, ripple.y));

                float2 size = _ScreenSizeRasterization.xy;
                // Without scene copies retain the opaque tint, ripples and reflections.
                float thickness = 0, shore = 1;
                float2 mirrorOffset = -ripple * _MirrorPixels;
                float3 scene = _Tint.rgb, transmission = _Tint.rgb;
                UNITY_BRANCH if (_PSXWaterRefraction > 0)
                {
                    float surface = -TransformWorldToView(i.world).z;
                    thickness = max(0, EyeDepth(int2(i.position.xy)) - surface);
                    shore = saturate(thickness / max(0.001, _Shore));
                    float2 offset = ripple * (_Pixels * shore);
                    float2 source = clamp(i.position.xy + offset, 0.5, size - 0.5);
                    // Compare against the water plane at the displaced pixel as well.
                    // Plane depth is affine in orthographic views, reciprocal depth in perspective.
                    float planeDepth = ortho ? surface : rcp(surface);
                    float2 gradient = float2(ddx(planeDepth), ddy(planeDepth));
                    // In screen space the gradient points toward nearer water (reverse
                    // for linear orthographic depth). Keep the bilinear mirror footprint
                    // on this side of the shore, even when one texel spans several pixels.
                    mirrorOffset *= shore;
                    float2 toward = ortho ? -gradient : gradient;
                    float clearance = ortho ? thickness : planeDepth - rcp(surface + thickness);
                    uint mw, mh;
                    _PSXWaterMirror.GetDimensions(mw, mh);
                    float2 footprint = size / float2(mw, mh);
                    float deficit = dot(abs(toward), footprint) - clearance - dot(toward, mirrorOffset);
                    mirrorOffset += toward * (max(0, deficit) / max(1e-16, dot(toward, toward)));

                    float displaced = planeDepth + dot(gradient, floor(source) - floor(i.position.xy));
                    float sourceSurface = ortho ? displaced : rcp(max(1e-6, displaced));
                    if (EyeDepth(int2(source)) <= max(surface, sourceSurface)) source = i.position.xy;
                    scene = LOAD_TEXTURE2D(_PSXWaterColor, int2(source)).rgb;
                    transmission = lerp(scene * _RefractTint.rgb, _Tint.rgb, 1 - exp2(-thickness / max(0.001, _Depth)));
                }

                float3 reflection = _Fallback.rgb;
                if (_PSXEnvironmentParams.x > 0)
                    reflection = SAMPLE_TEXTURECUBE_LOD(_PSXEnvironmentCube, sampler_PSXEnvironmentCube,
                        reflect(-view, normal), 0).rgb * _PSXEnvironmentParams.y;
                float planar = saturate(5 * (1 - distanceWS / max(_PSXWaterRange, 0.001)));
                float2 mirrorUV = clamp(i.position.xy + mirrorOffset, 0.5, size - 0.5) / size;
                reflection = lerp(reflection, SAMPLE_TEXTURE2D_LOD(_PSXWaterMirror, s_linear_clamp_sampler, mirrorUV, 0).rgb, planar);
                float fresnel = lerp(_Reflectance, 1, pow(1 - saturate(dot(view, normal)), 5));
                float3 water = lerp(transmission, reflection * _ReflectTint.rgb, fresnel);
                water = lerp(water, _Foam.rgb, saturate(foam * _Foam.a));
                FogFalloffData fog = EvaluateFogFalloffData(i.world, _WorldSpaceCameraPos, TransformWorldToView(i.world),
                    _FogFalloffMode, _FogHeightFalloffMirrored, _FogDistanceScaleBias, _FogFalloffCurvePower);
                water = lerp(water, DirectionalFogColor(_FogColor.rgb, -eye), saturate(fog.falloff * _FogColor.a));
                float3 result = lerp(scene, water, shore);
                // Optical contact band, also applies to moving opaque geometry.
                float edge = thickness / _EdgeWidth + (a.x + b.y) * 0.22;
                float fringe = saturate(1 - abs(edge - 0.35) * 2.2) * saturate(0.62 + a.y + b.x);
                return float4(lerp(result, _Foam.rgb, fringe * _EdgeFoam * _PSXWaterRefraction), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "PSXWaterSpray"
            Tags { "LightMode"="PSXWaterSpray" }
            Cull Off ZTest LEqual ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex SprayVert
            #pragma fragment SprayFrag

            struct Spray
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float opacity : TEXCOORD1;
            };

            Spray SprayVert(uint vertex : SV_VertexID)
            {
                // A short skirt of broad sheets and a longer flight of individual drops.
                uint id = vertex / 6;
                uint burstCount = 96 * _PSXWaterImpactCount;
                // Projectile rings use their 20 spray quads for a tight crown and airborne drops.
                float4 hit;
                float seed;
                bool bullet = id >= burstCount;
                if (bullet)
                {
                    uint trail = ((id - burstCount) / 20) * 2;
                    float4 path = _PSXWaterTrailData[trail];
                    float4 info = _PSXWaterTrailData[trail + 1];
                    seed = (id - burstCount) % 20;
                    if (info.w < 2)
                    {
                        Spray drop = (Spray)0;
                        drop.position = float4(0, 0, 0, 1);
                        if (info.w > 0 || info.z < 0.18 || info.x > 0.7) return drop;
                        float3 hash = frac(sin((seed + 1 + path.x) * float3(7.17, 3.41, 12.91)) * 3515);
                        float2 axis = normalize(path.zw - path.xy);
                        float2 side = float2(axis.y, -axis.x) * (seed < 10 ? -1 : 1);
                        float t = info.x;
                        float strength = saturate(info.z);
                        float rise = t * ((1.6 + hash.y * 2.8) * strength - 4.905 * t);
                        if (rise < 0) return drop;
                        float2 centre = lerp(path.xy, path.zw, hash.x) +
                            side * (info.y * 0.46 + t * (1.8 + hash.z * 3.2) * strength);
                        float baseY = _PSXWaterHeight + RiverWave(lerp(path.xy,path.zw,hash.x), t).x;
                        float3 view = TransformWorldToView(float3(centre.x, baseY + rise, centre.y));
                        drop.uv = Corner(vertex);
                        view.xy += drop.uv * float2(0.095, 0.18) * (0.32 + hash.x) * strength;
                        drop.position = mul(UNITY_MATRIX_P, float4(view, 1));
                        drop.opacity = strength * saturate(1 - t * 1.45);
                        return drop;
                    }
                    hit = float4(path.xy, info.x, clamp(0.55 + info.y * 2, 0.6, 1.45));
                }
                else
                {
                    hit = _PSXWaterImpacts[id / 96];
                    seed = id % 96;
                }
                // Vary consecutive strikes without changing a drop's trajectory as the queue compacts.
                float phase = bullet ? frac(dot(hit.xy, float2(0.71, 0.43))) * 6.28 : 0;
                float3 random = frac(sin((seed + 1 + phase) * float3(13.13, 7.73, 5.51)) * 4375.3);
                bool sheet = seed < (bullet ? 9 : 32);
                float angle = seed * 2.39996 + phase;
                float2 dir = float2(cos(angle), sin(angle));
                float t = hit.z;
                bool blast = hit.w < 0;
                hit.w = abs(hit.w);
                float speed = sqrt(hit.w);
                float vy = speed * (sheet ? 2.2 + random.y * 1.9 : 2.6 + random.y * 3.7);
                // A faster, narrower jet than the wide skirt of an explosion.
                if (bullet)
                {
                    t *= 2.25;
                    vy = speed * (sheet ? 3.6 + random.y * 1.9 : 4.4 + random.y * 2.6);
                }
                // Scale the whole arc to the blast radius while keeping the spray inside its two-second lifetime.
                if (blast)
                {
                    t *= speed;
                    vy = speed * (sheet ? 3.0 + random.y * 2.6 : 4.0 + random.y * 2.8);
                }
                float y = t * (vy - 4.905 * t);
                float2 centre = hit.xy + dir * (0.22 * hit.w + speed * t * (1.1 + 2.2 * random.x));
                float2 halfSize = sheet ? float2(0.16 * hit.w, max(0, y) * 0.68)
                                       : float2(0.035, 0.069) * hit.w * (0.6 + random.z);
                if (bullet)
                {
                    centre = lerp(hit.xy, centre, sheet ? 0.19 : 0.38);
                    halfSize *= sheet ? float2(1.65, 1) : float2(2.1, 2.6);
                }
                if (blast)
                {
                    // Keep a tall core inside the lower, outward-breaking crown.
                    float spread = sheet ? lerp(0.08, 0.65, random.x) : 0.65;
                    centre = lerp(hit.xy, centre, spread);
                    halfSize.x *= sheet ? 1.55 : 1;
                }
                float originY = _PSXWaterHeight + RiverWave(sheet ? centre : hit.xy, sheet ? 0 : hit.z).x;
                float3 world = float3(centre.x, originY + (sheet ? y * 0.55 : y), centre.y);
                float2 uv = Corner(vertex);
                float3 view = TransformWorldToView(world);
                if (sheet)
                {
                    // Taper the rim and fan the top of each sheet away from the impact.
                    float lateral = mul((float3x3)UNITY_MATRIX_V, float3(dir.x, 0, dir.y)).x;
                    view.x += lateral * uv.y * halfSize.y * (bullet || blast ? 0.23 : 0.4);
                    halfSize.x *= 1 - uv.y * 0.65;
                }
                view.xy += uv * halfSize;
                Spray o;
                o.position = mul(UNITY_MATRIX_P, float4(view, 1));
                o.uv = uv;
                o.opacity = saturate(y * 12) * (sheet ? (bullet || blast ? 0.7 : 0.4) : 1) * saturate(1 - t / (0.3 * vy));
                return o;
            }

            float4 SprayFrag(Spray i) : SV_Target
            {
                float mask = SAMPLE_TEXTURE2D(_ContactMasks, sampler_ContactMasks, i.uv * 0.5 + 0.5).a;
                mask *= saturate((1 - dot(i.uv, i.uv)) * 4);
                return float4(_Foam.rgb, mask * i.opacity * _Foam.a);
            }
            ENDHLSL
        }
        Pass
        {
            Name "PSXWaterTrail"
            Tags { "LightMode"="PSXWaterTrail" }
            Cull Off ZTest Always ZWrite Off Blend One One
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex TrailVert
            #pragma fragment TrailFrag

            struct Trail
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 side : TEXCOORD1;
                float2 weight : TEXCOORD2;
            };

            Trail TrailVert(uint vertex : SV_VertexID)
            {
                uint index = (vertex / 6) * 2;
                float4 path = _PSXWaterTrailData[index];
                float4 data = _PSXWaterTrailData[index + 1];
                bool ring = data.w > 0;
                float age = data.x / (ring ? 1.4 : 0.8);
                float2 axis = ring ? float2(0,1) : normalize(path.zw - path.xy);
                float2 side = float2(axis.y, -axis.x);
                float width = ring ? data.y + data.x * 2.2 : data.y + age * (0.8 + data.z * 1.7);
                float halfLength = ring ? width : length(path.zw - path.xy) * 0.5 + width * 0.42;
                float2 uv = Corner(vertex);
                float2 centreXZ = (path.xy + path.zw) * 0.5 + axis * uv.y * halfLength + side * uv.x * width;
                Trail o;
                if (_RiverMotion.x > 0)
                {
                    float2 clipXY = StampUV(centreXZ) * 2 - 1;
                    #if UNITY_UV_STARTS_AT_TOP
                        clipXY.y *= -1;
                    #endif
                    o.position = float4(clipXY,.5,1);
                }
                else o.position = TransformWorldToHClip(float3(centreXZ.x, _PSXWaterHeight, centreXZ.y));
                o.uv = uv;
                o.side = side;
                o.weight = float2(data.z * (1 - age), ring ? 1 : 0);
                return o;
            }

            float4 TrailFrag(Trail i) : SV_Target
            {
                float3 masks = SAMPLE_TEXTURE2D(_ContactMasks, sampler_ContactMasks, i.uv * 0.5 + 0.5).rgb;
                float fade = saturate((1 - abs(i.uv.y)) * 3);
                float wake = fade * (masks.b + 0.24 * saturate(1 - abs(i.uv.x) * 2));
                float amount = lerp(wake, masks.r, i.weight.y) * i.weight.x;
                float2 slope = lerp(i.side * sign(i.uv.x), i.uv, i.weight.y);
                return float4(slope * amount * 0.4, (0.28 + masks.g) * amount, 0);
            }
            ENDHLSL
        }
    }
}
