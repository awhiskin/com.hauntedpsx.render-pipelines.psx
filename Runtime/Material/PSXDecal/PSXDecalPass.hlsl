#ifndef PSX_DECAL_PASS
#define PSX_DECAL_PASS

#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderVariables.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"

TEXTURE2D(_PSXDecalDepthTexture);
SAMPLER(sampler_PSXDecalDepthTexture);
float4 _PSXDecalDepthTextureSize;
float4x4 _PSXDecalInvVP;

TEXTURE2D(_PSXDecalTexture);
SAMPLER(sampler_PSXDecalTexture);
float4 _PSXDecalColor;
float4x4 _PSXDecalWorldToDecal;
float _PSXDecalNormalFadeAngle;
float _PSXDecalAlphaCutoff;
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
    clip(decalColor.a - _PSXDecalAlphaCutoff);

    float3 ddxWS = ddx(positionWS);
    float3 ddyWS = ddy(positionWS);
    float3 surfaceNormal = normalize(cross(ddyWS, ddxWS));

    float3 decalForward = normalize(float3(_PSXDecalWorldToDecal[1][0], _PSXDecalWorldToDecal[1][1], _PSXDecalWorldToDecal[1][2]));

    float angleCos = abs(dot(surfaceNormal, decalForward));
    float angleFade = _PSXDecalNormalFadeAngle > 0.0 ? saturate(angleCos / _PSXDecalNormalFadeAngle) : 1.0;
    decalColor.a *= angleFade;

#ifdef _DECAL_MULTIPLY
    float3 multiplyColor = pow(max(decalColor.rgb, 0.0001), decalColor.a);
    float finalAlpha = _PSXDecalOpacity * decalColor.a;
#else
    decalColor.a *= _PSXDecalOpacity;
    float finalAlpha = decalColor.a;
#endif

    clip(finalAlpha - 0.001);

#ifdef _DECAL_DITHER
    float alphaClippingDither;
    float alphaForClipping;
    ComputeAndFetchAlphaClippingParameters(alphaClippingDither, alphaForClipping, finalAlpha, i.positionCS.xy, 1.0, float4(1.0, 0.0, 0.0, 1.0));
    clip(alphaForClipping > alphaClippingDither ? 1.0 : -1.0);
#endif

#ifdef _DECAL_MULTIPLY
    return half4(lerp(1.0, multiplyColor, _PSXDecalOpacity), 1.0);
#else
    return (half4)decalColor;
#endif
}

#endif
