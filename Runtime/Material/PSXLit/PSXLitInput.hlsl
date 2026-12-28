#ifndef PSX_LIT_INPUT
#define PSX_LIT_INPUT

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Macros.hlsl"

#if defined(_REFLECTION_ON)
TEXTURECUBE(_PSXEnvironmentCube);
SAMPLER(sampler_PSXEnvironmentCube);
float4 _PSXEnvironmentParams;
#endif

CBUFFER_START(UnityPerMaterial)
TEXTURE2D(_DetailTex);
SAMPLER(sampler_DetailTex);
float4 _DetailTex_ST;
float _DetailMapping;
float _DetailContrast;
float _DetailFadeStart;
float _DetailFadeEnd;
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
float4 _MainTex_ST;
float4 _MainTex_TexelSize;
float4 _MainColor;
TEXTURE2D(_SceneLightmap);
SAMPLER(sampler_SceneLightmap);
float _UseSceneLightmap;
float _ReceiveBakeLights;
float4 _VertexProbeLighting;
float4 _VertexProbeParams;
TEXTURE2D(_EmissionTexture);
SAMPLER(sampler_EmissionTexture);
float3 _EmissionColor;
float _EmissionBakedMultiplier;
float _BloomEmission;
float _SrcBlend;
float _AlphaClippingDitherIsEnabled;
float4 _AlphaClippingScaleBiasMinMax;
float _FogWeight;
float _BlendOp;
float _DstBlend;
int _PrecisionColorOverrideMode;
float3 _PrecisionColorOverrideParameters;
int _DrawDistanceOverrideMode;
float2 _DrawDistanceOverride;
TEXTURE2D(_GlossMask);
SAMPLER(sampler_GlossMask);
float4 _SpecularColor;
float _SpecularStrength;
float _SpecularPower;
float _UseSceneEnvironment;
float _ReflectionStrength;
float _ReflectionShade;
TEXTURECUBE(_ReflectionCubemap);
SAMPLER(sampler_ReflectionCubemap);
TEXTURE2D(_ReflectionTexture);
SAMPLER(sampler_ReflectionTexture);
float4 _ReflectionColor;
int _ReflectionDirectionMode;
int _ReflectionBlendMode;
float4 _DoubleSidedConstants;
int _UVAnimationMode;
float2 _UVAnimationParametersFrameLimit;
float4 _UVAnimationParameters;
int _VertexColorBlendMode;

// Following two variables are feeded by the C++ Editor for Scene selection
int _ObjectId;
int _PassValue;

CBUFFER_END

#endif