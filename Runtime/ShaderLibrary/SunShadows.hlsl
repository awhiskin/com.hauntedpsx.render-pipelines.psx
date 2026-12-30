#ifndef PSX_SUN_SHADOWS
#define PSX_SUN_SHADOWS
// Live sunlight over a bake that holds only soft light. SunShadows.cs draws the maps and sets these.
float _LiveSunOn;
float4 _LiveSunColor, _LiveSunDirection;    // the direction is towards the sun
float4x4 _SunFarMatrix, _SunNearMatrix;     // world to uv and depth
float4 _SunFarTexel, _SunNearTexel;         // 1 / width, 1 / height, metres a texel covers, and whether there is one
TEXTURE2D_SHADOW(_SunFarMap);
TEXTURE2D_SHADOW(_SunNearMap);
SAMPLER_CMP(sampler_LinearClampCompare);

float SunTap(TEXTURE2D_SHADOW_PARAM(map, compare), float3 p, float2 texel)
{
    float2 o = texel * 0.75;
    return 0.25 * (SAMPLE_TEXTURE2D_SHADOW(map, compare, float3(p.xy + float2(-o.x, -o.y), p.z))
        + SAMPLE_TEXTURE2D_SHADOW(map, compare, float3(p.xy + float2(o.x, -o.y), p.z))
        + SAMPLE_TEXTURE2D_SHADOW(map, compare, float3(p.xy + float2(-o.x, o.y), p.z))
        + SAMPLE_TEXTURE2D_SHADOW(map, compare, float3(p.xy + o, p.z)));
}

// One way out of each of these. With returns inside branches, the shader compiler runs out of stack on PSXLit.
// How much of the sun gets past what never moves.
float SunPastStill(float3 positionWS, float3 normalWS)
{
    float3 p = mul(_SunFarMatrix, float4(positionWS + (normalWS * 1.5 + _LiveSunDirection.xyz) * _SunFarTexel.z, 1)).xyz;
    float inside = all(p > 0) && all(p < 1) ? 1 : 0;
    return lerp(1, SunTap(TEXTURE2D_SHADOW_ARGS(_SunFarMap, sampler_LinearClampCompare), p, _SunFarTexel.xy), inside);
}

// The same, and past what moves as well, near the camera.
float SunPastAll(float3 positionWS, float3 normalWS)
{
    float3 p = mul(_SunNearMatrix, float4(positionWS + (normalWS * 1.5 + _LiveSunDirection.xyz) * _SunNearTexel.z, 1)).xyz;
    bool close = _SunNearTexel.w > 0.5 && all(p.xy > 0.01) && all(p.xy < 0.99) && p.z > 0 && p.z < 1;
    float seen;
    UNITY_BRANCH if (close) seen = SunTap(TEXTURE2D_SHADOW_ARGS(_SunNearMap, sampler_LinearClampCompare), p, _SunNearTexel.xy);
    else seen = SunPastStill(positionWS, normalWS);
    return seen;
}

// Sunlight on a surface, as bright as the bake would have made it.
float3 LiveSun(float3 positionWS, float3 normalWS)
{
    float facing = _LiveSunOn > 0.5 ? dot(normalWS, _LiveSunDirection.xyz) : 0;
    float3 light = 0;
    UNITY_BRANCH if (facing > 0) light = _LiveSunColor.rgb * (facing * SunPastAll(positionWS, normalWS));
    return light;
}
#endif
