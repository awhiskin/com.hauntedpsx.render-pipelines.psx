#ifndef PSX_DECAL_PASS
#define PSX_DECAL_PASS

#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderVariables.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"

#ifdef _DECAL_LIT
float4 _VertexProbeLighting;
float4 _VertexProbeParams;
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/DynamicLighting.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/BakedLighting.hlsl"

// Decals are drawn via cmd.DrawMesh, which does not bind the per-renderer
// unity_LightIndices / unity_LightData that EvaluateDynamicLighting() relies on.
// Iterate the global light array directly instead.
half3 EvaluateDecalDynamicLighting(float3 positionWS, half3 normalWS, half4 shadowMask)
{
    half3 outgoingRadiance = 0.0h;
    uint lightsCount = (uint)(int)min(_AdditionalLightsCount.x, _AdditionalLightsCount.w);

    for (uint lightIndex = 0u; lightIndex < lightsCount; ++lightIndex)
    {
        Light light = GetAdditionalPerObjectLight((int)lightIndex, positionWS, shadowMask);
        half3 lightColor = light.color * light.distanceAttenuation;

    #if defined(_BRDF_MODE_LAMBERT)
        outgoingRadiance += LightingLambert(lightColor, light.direction, normalWS);
    #elif defined(_BRDF_MODE_WRAPPED_LIGHTING)
        outgoingRadiance += LightingWrappedLighting(lightColor, light.direction, normalWS);
    #endif
    }
    return outgoingRadiance;
}
#endif

TEXTURE2D(_PSXDecalDepthTexture);
float4x4 _PSXDecalInvVP;

TEXTURE2D(_PSXDecalTexture);
SAMPLER(sampler_PSXDecalTexture);
float4 _PSXDecalColor;
float4x4 _PSXDecalWorldToDecal;
float _PSXDecalNormalFadeAngle;
float4 _PSXDecalAlphaClippingScaleBiasMinMax;
float _PSXDecalEdgeFadeWidth;
float _PSXDecalOpacity;
float4 _PSXDecalShadowMap; // xy = dimensions (zero for colour decals), z = caster bias, w = receiver tolerance

// Compare before filtering so an empty neighbour cannot pull the caster behind the receiver.
float ShadowCoverage(float2 uv, float receiver)
{
    float2 texel = uv * _PSXDecalShadowMap.xy - 0.5;
    int2 lo = int2(floor(texel));
    int2 hi = min(lo + 1, int2(_PSXDecalShadowMap.xy) - 1);
    lo = max(lo, 0);
    float2 a = LOAD_TEXTURE2D(_PSXDecalTexture, lo).rg;
    float2 b = LOAD_TEXTURE2D(_PSXDecalTexture, int2(hi.x, lo.y)).rg;
    float2 c = LOAD_TEXTURE2D(_PSXDecalTexture, int2(lo.x, hi.y)).rg;
    float2 d = LOAD_TEXTURE2D(_PSXDecalTexture, hi).rg;
    float4 covered = float4(a.r, b.r, c.r, d.r) > (receiver + _PSXDecalShadowMap.z);
    // Allow neighbouring samples on a slope, but reject surfaces behind the first receiver.
    covered *= float4(a.g, b.g, c.g, d.g) <= (receiver + _PSXDecalShadowMap.w);
    float2 f = frac(texel);
    float2 rows = lerp(covered.xz, covered.yw, f.x);
    return lerp(rows.x, rows.y, f.y);
}

struct Attributes
{
    float4 vertex : POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

Varyings DecalPassVertex(Attributes v)
{
    UNITY_SETUP_INSTANCE_ID(v);
    Varyings o;
    ZERO_INITIALIZE(Varyings, o);
    UNITY_TRANSFER_INSTANCE_ID(v, o);

    float3 positionWS = TransformObjectToWorld(v.vertex.xyz);
    o.positionCS = TransformWorldToHClip(positionWS);

    return o;
}

// Hardware blending composes scale and offset in projector order. Starting
// from (1, 0), each receiver can evaluate the entire stack before its own fog.
struct DecalOutput
{
    half4 scale : SV_Target0;
    half4 offset : SV_Target1;
};

DecalOutput DecalPassFragment(Varyings i)
{
    UNITY_SETUP_INSTANCE_ID(i);

    float rawDepth = LOAD_TEXTURE2D(_PSXDecalDepthTexture, uint2(i.positionCS.xy)).r;

    #if UNITY_REVERSED_Z
        clip(rawDepth - 0.0001);
    #else
        clip(0.9999 - rawDepth);
    #endif

    // Screen UV [0,1] using viewport dimensions
    float2 screenUV = i.positionCS.xy * _ScreenSizeRasterization.zw;

    // Use our own inverse VP matrix computed on CPU with correct flip state
    float3 positionWS = ComputeWorldSpacePosition(screenUV, rawDepth, _PSXDecalInvVP);

    float3 positionDS = mul(_PSXDecalWorldToDecal, float4(positionWS, 1.0)).xyz;

    float3 absDS = abs(positionDS);
    clip(0.5 - absDS);

    float3 edgeDist = 0.5 - absDS;
    float edgeFade = 1.0;
    if (_PSXDecalEdgeFadeWidth > 0.0)
    {
        float3 axisFade = saturate(edgeDist / _PSXDecalEdgeFadeWidth);
        edgeFade = axisFade.x * axisFade.y * axisFade.z;
    }

    float2 decalUV = positionDS.xz + 0.5;

    float4 decalColor = _PSXDecalColor;
    if (_PSXDecalShadowMap.x > 0.0)
        decalColor.a *= ShadowCoverage(decalUV, positionDS.y + 0.5);
    else
        decalColor *= SAMPLE_TEXTURE2D(_PSXDecalTexture, sampler_PSXDecalTexture, decalUV);
    decalColor.a *= edgeFade;

    float3 ddxWS = ddx(positionWS);
    float3 ddyWS = ddy(positionWS);
    float3 surfaceNormal = normalize(cross(ddyWS, ddxWS));

    float3 decalForward = normalize(float3(_PSXDecalWorldToDecal[1][0], _PSXDecalWorldToDecal[1][1], _PSXDecalWorldToDecal[1][2]));

    float angleCos = abs(dot(surfaceNormal, decalForward));
    float angleFade = _PSXDecalNormalFadeAngle > 0.0 ? saturate(angleCos / _PSXDecalNormalFadeAngle) : 1.0;
    decalColor.a *= angleFade;

    // Dither coverage follows opacity. A hard cutoff keeps the same silhouette
    // while the lifetime and distance fades reduce the surviving pixels' alpha.
    float alphaClippingDither;
    float alphaForClipping;
#ifdef _DECAL_DITHER
    ComputeAndFetchAlphaClippingParameters(alphaClippingDither, alphaForClipping, decalColor.a * _PSXDecalOpacity, i.positionCS.xy, 1.0, _PSXDecalAlphaClippingScaleBiasMinMax);
#else
    ComputeAndFetchAlphaClippingParameters(alphaClippingDither, alphaForClipping, decalColor.a, i.positionCS.xy, 0.0, _PSXDecalAlphaClippingScaleBiasMinMax);
#endif
    clip((alphaForClipping > alphaClippingDither) ? 1.0 : -1.0);

    // For lighting, use the decal's own projection axis as a uniform surface normal
    // instead of the per-pixel ddx/ddy reconstruction. This matches a flat PSXLit
    // quad facing the projector and removes per-receiver-triangle faceting.
    half3 lightingNormalWS = (half3)decalForward;

    // The receiver consumes both targets in linear space, before tonemapping.
    decalColor.rgb = SRGBToLinear(decalColor.rgb);

#ifdef _DECAL_MULTIPLY
    // Equivalent to PSXLit's _ALPHAMODULATE_ON: fade decal color toward white based on alpha.
    decalColor.rgb = lerp(float3(1.0, 1.0, 1.0), decalColor.rgb, decalColor.a);
#endif

#ifdef _DECAL_LIT
    half3 lighting = lerp(SampleSH(lightingNormalWS), _VertexProbeLighting.rgb, _VertexProbeParams.x) * _BakedLightingMultiplier;
    lighting += EvaluateDecalDynamicLighting(positionWS, lightingNormalWS, half4(1.0, 1.0, 1.0, 1.0)) * _DynamicLightingMultiplier;
    decalColor.rgb *= lighting;
#endif

    DecalOutput result;
#ifdef _DECAL_MULTIPLY
    // DstColor / Zero multiplies both parts of the previous stack.
    decalColor.rgb = lerp(1.0, decalColor.rgb, _PSXDecalOpacity);
    result.scale = decalColor;
#else
    // SrcAlpha / OneMinusSrcAlpha attenuates both parts. Add and reverse
    // subtract use One for the destination, so only the offset changes.
    decalColor.a *= _PSXDecalOpacity;
    result.scale = half4(0.0, 0.0, 0.0, decalColor.a);
#endif
    result.offset = decalColor;
    return result;
}

#endif
