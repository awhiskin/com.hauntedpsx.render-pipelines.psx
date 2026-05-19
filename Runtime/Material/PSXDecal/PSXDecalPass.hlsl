#ifndef PSX_DECAL_PASS
#define PSX_DECAL_PASS

#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderVariables.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"

TEXTURE2D(_PSXDecalDepthTexture);
SAMPLER(sampler_PSXDecalDepthTexture);
float4 _PSXDecalDepthTextureSize;

TEXTURE2D(_PSXDecalTexture);
SAMPLER(sampler_PSXDecalTexture);
float4 _PSXDecalColor;
float4x4 _PSXDecalWorldToDecal;
float _PSXDecalNormalFadeAngle;
float _PSXDecalAlphaCutoff;

struct Attributes
{
    float4 vertex : POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    float4 screenPos : TEXCOORD0;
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

    // Screen position: xy = clip * 0.5 + 0.5 (scaled by w for perspective-correct interpolation)
    o.screenPos.xy = (o.positionCS.xy + o.positionCS.w) * 0.5;
    #if UNITY_UV_STARTS_AT_TOP
        o.screenPos.y = o.positionCS.w - o.screenPos.y;
    #endif
    o.screenPos.zw = o.positionCS.zw;

    return o;
}

half4 DecalPassFragment(Varyings i) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);

    float2 screenUV = i.screenPos.xy / i.screenPos.w;

    screenUV = clamp(screenUV, _RasterizationRTScaledClampBoundsUV.xy, _RasterizationRTScaledClampBoundsUV.zw);

    float rawDepth = SAMPLE_TEXTURE2D(_PSXDecalDepthTexture, sampler_PSXDecalDepthTexture, screenUV).r;

    float2 ndc = screenUV * 2.0 - 1.0;

    float4 positionNDC = float4(ndc, rawDepth, 1.0);

    #if !UNITY_REVERSED_Z
        positionNDC.z = positionNDC.z * 2.0 - 1.0;
    #endif

    float4 positionWS4 = mul(UNITY_MATRIX_I_VP, positionNDC);
    float3 positionWS = positionWS4.xyz / positionWS4.w;

    // Transform world position into decal's local space
    // Decal local space: origin at center, extents [-0.5, 0.5] on each axis
    // Y is the projection direction (depth into surface)
    float3 positionDS = mul(_PSXDecalWorldToDecal, float4(positionWS, 1.0)).xyz;

    float3 absDS = abs(positionDS);
    clip(0.5 - absDS);

    // UV from decal-space XZ, remapped from [-0.5, 0.5] to [0, 1]
    float2 decalUV = positionDS.xz + 0.5;

    float4 decalColor = SAMPLE_TEXTURE2D(_PSXDecalTexture, sampler_PSXDecalTexture, decalUV) * _PSXDecalColor;

    clip(decalColor.a - _PSXDecalAlphaCutoff);

    // Angle-based fade: reconstruct surface normal from depth via ddx/ddy of world position
    float3 ddxWS = ddx(positionWS);
    float3 ddyWS = ddy(positionWS);
    float3 surfaceNormal = normalize(cross(ddyWS, ddxWS));

    // Decal projection direction is the decal's local Y axis in world space
    // The second row of WorldToDecal gives us the projection direction
    float3 decalForward = normalize(float3(_PSXDecalWorldToDecal[1][0], _PSXDecalWorldToDecal[1][1], _PSXDecalWorldToDecal[1][2]));

    float angleCos = abs(dot(surfaceNormal, decalForward));
    float angleFade = saturate((angleCos - _PSXDecalNormalFadeAngle) / (1.0 - _PSXDecalNormalFadeAngle));
    decalColor.a *= angleFade;

    clip(decalColor.a - 0.001);

    return (half4)decalColor;
}

#endif
