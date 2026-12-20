#ifndef PSX_LIT_PASS
#define PSX_LIT_PASS

#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderVariables.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/BakedLighting.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/DynamicLighting.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/MaterialFunctions.hlsl"


float SampleDiffuseDetail(float2 uv)
{
    return SAMPLE_TEXTURE2D(_DetailTex, sampler_DetailTex, TRANSFORM_TEX(uv, _DetailTex)).r;
}

float DiffuseDetailMultiplier(float2 uv, float3 positionWS, float3 normalWS)
{
    // Uniform material branches keep disabled materials free of detail fetches
    // without multiplying PSXLit's shader variants.
    UNITY_BRANCH if (_DetailMapping < 0.5)
        return 1.0;

    float grey;
    UNITY_BRANCH if (_DetailMapping > 1.5)
    {
        float3 weights = normalWS * normalWS;
        weights *= weights;
        weights /= max(dot(weights, float3(1, 1, 1)), 1e-5);
        grey = dot(weights, float3(SampleDiffuseDetail(positionWS.zy),
                                   SampleDiffuseDetail(positionWS.xz),
                                   SampleDiffuseDetail(positionWS.xy)));
    }
    else
        grey = SampleDiffuseDetail(uv);

    float start = max(0.0, _DetailFadeStart);
    float fade = smoothstep(start, max(start + 0.001, _DetailFadeEnd),
                            distance(positionWS, _WorldSpaceCameraPos));
    return 1.0 + (2.0 * grey - 1.0) * saturate(_DetailContrast) * (1.0 - fade);
}

// Simply rely on dead code removal to strip unused attributes and varyings from shaders.
// Manually stripping with ifdefing made the shader harder to read.
struct Attributes
{
    float4 vertex : POSITION;
    float2 uv : TEXCOORD0;
    float3 normal : NORMAL;
    float4 color : COLOR;
    float2 lightmapUV : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 vertex : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 positionVS : TEXCOORD1;
    float3 positionWS : TEXCOORD2;
    float3 normalWS : TEXCOORD3;
    float4 color : TEXCOORD4;
    float4 fog : TEXCOORD5;
    float3 lighting : TEXCOORD6;
    float2 lightmapUV : TEXCOORD7;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

Varyings LitPassVertex(Attributes v)
{
    UNITY_SETUP_INSTANCE_ID(v);
    Varyings o;
    ZERO_INITIALIZE(Varyings, o);
    UNITY_TRANSFER_INSTANCE_ID(v, o);
#if defined(PSX_EMISSION_PASS)
    // Collapse non-participants outside the clip volume before fetching textures.
    if (_BloomEmission <= 0.0)
    {
        o.vertex = float4(2, 2, 2, 1);
        return o;
    }
#endif

    float3 objectPositionWS = TransformObjectToWorld(float3(0.0f, 0.0f, 0.0f));
    float3 objectPositionVS = TransformWorldToView(objectPositionWS);
    float3 positionWS = TransformObjectToWorld(v.vertex.xyz);
    float3 positionVS = TransformWorldToView(positionWS);

    float4 positionCS = TransformWorldToHClip(positionWS);
    o.vertex = positionCS;

    float2 uv = ApplyUVAnimationVertex(v.uv, _UVAnimationMode, _UVAnimationParametersFrameLimit, _UVAnimationParameters);

    float3 precisionColor;
    float3 precisionColorInverse;
    float precisionColorIndexNormalized = _PrecisionColor.w;
    float precisionChromaBit = _PrecisionColorInverse.w;
    ApplyPrecisionColorOverride(precisionColor, precisionColorInverse, _PrecisionColor.rgb, _PrecisionColorInverse.rgb, precisionColorIndexNormalized, precisionChromaBit, _PrecisionColorOverrideMode, _PrecisionColorOverrideParameters);

    o.vertex = ApplyRasterPrecision(positionWS, positionVS, o.vertex, _DrawDistanceOverrideMode, _DrawDistanceOverride);
    o.uv = uv;
    o.color = EvaluateVertexColorPerVertex(v.color);
    if (_PSXDecalPass == PSX_DECAL_DEPTH) return o;
    o.positionVS = positionVS;
    o.positionWS = positionWS;
    o.lightmapUV = _UseSceneLightmap > 0.5f ? v.lightmapUV : v.lightmapUV.xy * unity_LightmapST.xy + unity_LightmapST.zw;
    o.normalWS = TransformObjectToWorldNormal(v.normal);
    o.normalWS = EvaluateNormalDoubleSidedPerVertex(o.normalWS, o.positionWS, _WorldSpaceCameraPos);
    if (_UseSceneLightmap < 0.5f)
        o.lighting = EvaluateLightingPerVertex(objectPositionWS, positionWS, o.normalWS, v.color, o.lightmapUV);
    o.fog = EvaluateFogPerVertex(objectPositionWS, objectPositionVS, positionWS, positionVS, _FogWeight, precisionColor, precisionColorInverse);

    return o;
}

half4 LitPassFragment(Varyings i, FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);

#if !defined(_ALPHATEST_ON)
    if (_PSXDecalPass == PSX_DECAL_DEPTH) return 0.0;
#endif
    float2 positionSS = i.vertex.xy;

    float3 normalWS = normalize(i.normalWS);
    normalWS = EvaluateNormalDoubleSidedPerPixel(normalWS, cullFace);

    float2 uv = i.uv;
    float2 uvColor = TRANSFORM_TEX(uv, _MainTex);

    float4 texelSizeLod;
    float lod;
    ComputeLODAndTexelSizeMaybeCallDDX(texelSizeLod, lod, uvColor, _MainTex_TexelSize);
    uvColor = ApplyUVAnimationPixelMaybeCallDDX(texelSizeLod, lod, uvColor, _UVAnimationMode, _UVAnimationParametersFrameLimit, _UVAnimationParameters, _MainTex_TexelSize);

    float4 color = _MainColor * SampleTextureWithFilterMode(TEXTURE2D_ARGS(_MainTex, sampler_MainTex), uvColor, texelSizeLod, lod);

    color = ApplyVertexColorPerPixelColor(color, i.color, _VertexColorBlendMode);

#if _ALPHATEST_ON
    // Perform alpha cutoff transparency (i.e: discard pixels in the holes of a chain link fence texture, or in the negative space of a leaf texture).
    // Any alpha value < alphaClippingDither will trigger the pixel to be discarded, any alpha value greater than or equal to alphaClippingDither will trigger the pixel to be preserved.
    float alphaClippingDither;
    float alphaForClipping;
    ComputeAndFetchAlphaClippingParameters(alphaClippingDither, alphaForClipping, color.a, positionSS, _AlphaClippingDitherIsEnabled, _AlphaClippingScaleBiasMinMax);
    clip((alphaForClipping > alphaClippingDither) ? 1.0f : -1.0f);
    if (_PSXDecalPass == PSX_DECAL_DEPTH) return 0.0;
#endif

#if defined(PSX_EMISSION_PASS)
    // Opaque surfaces contribute their authored emission only. Additive FX use
    // the animated sprite texture, particle colour and source blend coverage.
    float3 energy = 0;
#if defined(_EMISSION)
    energy = _EmissionColor * SampleTextureWithFilterMode(TEXTURE2D_ARGS(_EmissionTexture, sampler_EmissionTexture), uvColor, texelSizeLod, lod).rgb;
    energy = ApplyVertexColorPerPixelEmission(energy, i.color);
#else
    energy = color.rgb;
#endif
    if (_SrcBlend == 5.0) energy *= saturate(color.a); // BlendMode.SrcAlpha
#if defined(_FOG_ON)
    float3 fogPrecision, inversePrecision;
    ApplyPrecisionColorOverride(fogPrecision, inversePrecision, _PrecisionColor.rgb, _PrecisionColorInverse.rgb,
        _PrecisionColor.w, _PrecisionColorInverse.w, _PrecisionColorOverrideMode, _PrecisionColorOverrideParameters);
    float4 fog = EvaluateFogPerPixel(i.positionWS, i.positionVS, positionSS, i.fog, _FogWeight, fogPrecision, inversePrecision);
    energy *= saturate(1.0 - fog.a);
#endif
    return half4(max(energy, 0.0) * _BloomEmission, 0);
#else
#if defined(SCENESELECTIONPASS)
    // We use depth prepass for scene selection in the editor, this code allow to output the outline correctly
    return float4(_ObjectId, _PassValue, 1.0, 1.0);
#endif

    color.rgb *= DiffuseDetailMultiplier(uv, i.positionWS, normalWS);

    if (!_IsPSXQualityEnabled)
    {
        // TODO: Handle premultiply alpha case here?
        if (_PSXDecalPass == PSX_DECAL_RECEIVE)
            color.rgb = LinearToSRGB(ApplyDecals(SRGBToLinear(color.rgb), positionSS));
        return color;
    }

    // Rather than paying the cost of interpolating our 6 floats for precision color per vertex, we simply recompute them per pixel here.
    float3 precisionColor;
    float3 precisionColorInverse;
    float precisionColorIndexNormalized = _PrecisionColor.w;
    float precisionChromaBit = _PrecisionColorInverse.w;
    ApplyPrecisionColorOverride(precisionColor, precisionColorInverse, _PrecisionColor.rgb, _PrecisionColorInverse.rgb, precisionColorIndexNormalized, precisionChromaBit, _PrecisionColorOverrideMode, _PrecisionColorOverrideParameters);

    color = ApplyPrecisionColorToColorSRGB(color, precisionColor, precisionColorInverse);
    color.rgb = SRGBToLinear(color.rgb);
    color = ApplyAlphaBlendTransformToColor(color);

    // The custom bake includes direct light and bounces. Sample it per pixel
    // even on Gouraud materials, without adding Unity probes or the sun twice.
    if (_UseSceneLightmap > 0.5f)
    {
        if (_LightingIsEnabled > 0.5f)
        {
            float3 baked = SAMPLE_TEXTURE2D(_SceneLightmap, sampler_SceneLightmap, i.lightmapUV).rgb;
            float3 lighting = baked * _VertexColorLightingMultiplier;
            if (_ReceiveBakeLights > 0.5f)
                lighting += BakeLocalLighting(i.positionWS, normalWS);
            color.rgb *= ApplyLightingClampModeToLighting(lighting);
        }
    }
    else
    {
        float3 lighting = EvaluateLightingPerPixel(i.positionWS, normalWS, i.lighting, i.lightmapUV);
#if defined(_VERTEX_COLOR_MODE_LIGHTING) && !defined(_LIGHTING_DYNAMIC_ON)
        if (_ReceiveBakeLights > 0.5f)
            lighting += BakeLocalLighting(i.positionWS, normalWS);
#endif
        color = ApplyLightingToColor(ApplyLightingClampModeToLighting(lighting), color);
    }

#if defined(_EMISSION)
    // Convert to sRGB 5:6:5 color space, then from sRGB to Linear.
    float3 emission = _EmissionColor.rgb * SampleTextureWithFilterMode(TEXTURE2D_ARGS(_EmissionTexture, sampler_EmissionTexture), uvColor, texelSizeLod, lod).rgb;
    emission = ApplyPrecisionColorToColorSRGB(float4(emission, 0.0f), precisionColor, precisionColorInverse).rgb;
    emission = SRGBToLinear(emission);
    emission = ApplyVertexColorPerPixelEmission(emission, i.color);
    emission = ApplyAlphaBlendTransformToEmission(emission, color.a);

    color.rgb += emission;
#endif

#if defined(_REFLECTION_ON) || (defined(_SPECULAR_ON) && defined(_LIGHTING_DYNAMIC_ON))
    float2 glossMask = SAMPLE_TEXTURE2D(_GlossMask, sampler_GlossMask, uvColor).rg;
    float3 V = normalize(i.positionWS - _WorldSpaceCameraPos);
    float3 R = reflect(V, normalWS);
#endif

#if defined(_SPECULAR_ON) && defined(_LIGHTING_DYNAMIC_ON)
    // Phong highlights stay per pixel even when diffuse is Gouraud shaded.
    if (_LightingIsEnabled > 0.5f && _UseSceneLightmap <= 0.5f)
    {
        half4 shadowMask = 1.0h;
    #if defined(LIGHTMAP_SHADOW_MASK)
        shadowMask = SampleShadowMask(i.lightmapUV);
    #endif
        float3 highlights = 0.0f;
        uint lightCount = GetAdditionalLightsCount();
        for (uint index = 0u; index < lightCount; ++index)
        {
            Light light = GetAdditionalLight(index, i.positionWS, shadowMask);
            float lobe = pow(saturate(dot(R, light.direction)), _SpecularPower);
            highlights += light.color * light.distanceAttenuation * saturate(dot(normalWS, light.direction)) * lobe;
        }
        highlights *= SRGBToLinear(_SpecularColor.rgb) * (_DynamicLightingMultiplier * _SpecularStrength * glossMask.r);
        color.rgb += ApplyAlphaBlendTransformToEmission(highlights, color.a);
    }
#endif

#if defined(_REFLECTION_ON)
    float3 reflection = _ReflectionColor.rgb * SAMPLE_TEXTURE2D(_ReflectionTexture, sampler_ReflectionTexture, uvColor).rgb;
    reflection = ApplyPrecisionColorToColorSRGB(float4(reflection, 0.0f), precisionColor, precisionColorInverse).rgb;
    reflection = SRGBToLinear(reflection);
    reflection = ApplyAlphaBlendTransformToEmission(reflection, color.a);

    float reflectionWeight = saturate(glossMask.g * _ReflectionStrength);
    float3 reflectionDirection = EvaluateReflectionDirectionMode(_ReflectionDirectionMode, R, normalWS, V);
    float4 reflectionCubemap = SAMPLE_TEXTURECUBE(_ReflectionCubemap, sampler_ReflectionCubemap, reflectionDirection);
    reflectionCubemap.rgb *= reflectionCubemap.a;
    reflectionCubemap.rgb = ApplyPrecisionColorToColorSRGB(float4(reflectionCubemap.rgb, 0.0f), precisionColor, precisionColorInverse).rgb;
    // TODO: Convert reflectionCubemap from SRGB to linear space, but only if an LDR texture was supplied...
    // reflectionCubemap = SRGBToLinear(reflectionCubemap);
    reflection *= reflectionCubemap.rgb;

    if (_ReflectionBlendMode == 0)
    {
        // Additive
        color.rgb += reflection * reflectionWeight;
    }
    else if (_ReflectionBlendMode == 1)
    {
        // Subtractive
        color.rgb = max(0.0f, color.rgb - reflection * reflectionWeight);
    }
    else if (_ReflectionBlendMode == 2)
    {
        // Multiply
        color.rgb *= lerp(1.0f, reflection, reflectionWeight);
    }

#endif

    color.rgb = ApplyDecals(color.rgb, positionSS);
    float4 fog = EvaluateFogPerPixel(i.positionWS, i.positionVS, positionSS, i.fog, _FogWeight, precisionColor, precisionColorInverse);
    fog.a = ApplyAlphaBlendTransformToFog(fog.a, color.a);
    // The background already contains the fog colour. Fade additive layers after
    // dithering so even overlapping sprites contribute nothing in full fog.
    float visibility = 1.0;
#if defined(_FOG_ON)
    if (_BlendOp == 0.0 && _DstBlend == 1.0) // BlendOp.Add, BlendMode.One
    {
        if (_FogBlendMode == PSX_FOG_BLEND_MODE_OVER)
            visibility = 1.0 - fog.a;
        else
            color = ApplyFogToColorWithHardwareAdditiveBlend(fog, color);
    }
    else
        color = ApplyFogToColor(fog, color);
#endif

#if defined(_OUTPUT_LDR)

#if !defined(_BLENDMODE_TONEMAPPER_OFF)
    // Apply tonemapping and gamma correction.
    // This is a departure from classic PS1 games, but it allows for greater flexibility, giving artists more controls for creating the final look and feel of their game.
    // Otherwise, they would need to spend a lot more time in the texturing phase, getting the textures alone to produce the mood they are aiming for.
    if (_TonemapperIsEnabled)
    {
        color.rgb = TonemapperGeneric(color.rgb);
    }
#endif

    color.rgb = LinearToSRGB(color.rgb);

    // Convert the final color value to 5:6:5 color space (default) - this will actually be whatever color space the user specified in the Precision Volume Override.
    // This emulates a the limited bit-depth frame buffer.
    color.rgb = ComputeFramebufferDiscretization(color.rgb, positionSS, precisionColor, precisionColorInverse);
#endif

    color.rgb *= visibility;
    return (half4)color;
#endif // PSX_EMISSION_PASS
}

#endif
