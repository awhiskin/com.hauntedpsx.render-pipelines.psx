#ifndef PSX_DECAL_PASS
#define PSX_DECAL_PASS

#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderVariables.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"

#ifdef _DECAL_LIT
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/DynamicLighting.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/BakedLighting.hlsl"

// Decals are drawn via cmd.DrawMesh, which does not bind the per-renderer
// unity_LightIndices / unity_LightData that EvaluateDynamicLighting() relies on.
// Iterate the global light array directly instead.
half3 EvaluateDecalDynamicLighting(float3 positionWS, half3 normalWS, half4 shadowMask)
{
    half3 outgoingRadiance = 0.0h;
    uint lightsCount = (uint)(int)max(0.0, _AdditionalLightsCount.x);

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
SAMPLER(sampler_PSXDecalDepthTexture);
float4 _PSXDecalDepthTextureSize;
float4x4 _PSXDecalInvVP;

TEXTURE2D(_PSXDecalTexture);
SAMPLER(sampler_PSXDecalTexture);
float4 _PSXDecalColor;
float4x4 _PSXDecalWorldToDecal;
float _PSXDecalNormalFadeAngle;
float4 _PSXDecalAlphaClippingScaleBiasMinMax;
float _PSXDecalEdgeFadeWidth;
float _PSXDecalOpacity;
float _PSXDecalAlphaRemap;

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

half4 DecalPassFragment(Varyings i) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);

    float2 depthUV = i.positionCS.xy * _PSXDecalDepthTextureSize.zw;
    float rawDepth = SAMPLE_TEXTURE2D(_PSXDecalDepthTexture, sampler_PSXDecalDepthTexture, depthUV).r;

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

    float4 decalColor = SAMPLE_TEXTURE2D(_PSXDecalTexture, sampler_PSXDecalTexture, decalUV) * _PSXDecalColor;
    decalColor.a = saturate(decalColor.a / _PSXDecalAlphaRemap);
    decalColor.a *= edgeFade;

    float3 ddxWS = ddx(positionWS);
    float3 ddyWS = ddy(positionWS);
    float3 surfaceNormal = normalize(cross(ddyWS, ddxWS));

    float3 decalForward = normalize(float3(_PSXDecalWorldToDecal[1][0], _PSXDecalWorldToDecal[1][1], _PSXDecalWorldToDecal[1][2]));

    float angleCos = abs(dot(surfaceNormal, decalForward));
    float angleFade = _PSXDecalNormalFadeAngle > 0.0 ? saturate(angleCos / _PSXDecalNormalFadeAngle) : 1.0;
    decalColor.a *= angleFade;

    // Bake opacity into alpha so dither halftone and multiply intensity both respect it.
    decalColor.a *= _PSXDecalOpacity;

    // Alpha clipping: soft band when dither enabled, hard threshold at midpoint when not.
    // Matches PSXLit's _ALPHATEST_ON path with _AlphaClippingScaleBiasMinMax.
    float alphaClippingDither;
    float alphaForClipping;
#ifdef _DECAL_DITHER
    ComputeAndFetchAlphaClippingParameters(alphaClippingDither, alphaForClipping, decalColor.a, i.positionCS.xy, 1.0, _PSXDecalAlphaClippingScaleBiasMinMax);
#else
    ComputeAndFetchAlphaClippingParameters(alphaClippingDither, alphaForClipping, decalColor.a, i.positionCS.xy, 0.0, _PSXDecalAlphaClippingScaleBiasMinMax);
#endif
    clip((alphaForClipping > alphaClippingDither) ? 1.0 : -1.0);

    // For lighting, use the decal's own projection axis as a uniform surface normal
    // instead of the per-pixel ddx/ddy reconstruction. This matches a flat PSXLit
    // quad facing the projector and removes per-receiver-triangle faceting.
    half3 lightingNormalWS = (half3)decalForward;

    // Match PSXLit's color flow: do lighting math and the multiply alpha-modulate in linear space,
    // then convert back to sRGB before the blend op (framebuffer is sRGB-stored in HPSXRP).
    decalColor.rgb = SRGBToLinear(decalColor.rgb);

#ifdef _DECAL_MULTIPLY
    // Equivalent to PSXLit's _ALPHAMODULATE_ON: fade decal color toward white based on alpha.
    decalColor.rgb = lerp(float3(1.0, 1.0, 1.0), decalColor.rgb, decalColor.a);
#endif

#ifdef _DECAL_LIT
    half3 lighting = SampleSH(lightingNormalWS) * _BakedLightingMultiplier;
    lighting += EvaluateDecalDynamicLighting(positionWS, lightingNormalWS, half4(1.0, 1.0, 1.0, 1.0)) * _DynamicLightingMultiplier;
    decalColor.rgb *= lighting;
#endif

    decalColor.rgb = LinearToSRGB(decalColor.rgb);

    return (half4)decalColor;
}

#endif
