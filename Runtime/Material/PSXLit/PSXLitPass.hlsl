#ifndef PSX_LIT_PASS
#define PSX_LIT_PASS

#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderVariables.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderFunctions.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/BakedLighting.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/DynamicLighting.hlsl"
#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/MaterialFunctions.hlsl"


bool DiffuseDetailEnabled()
{
    return _DetailMapping >= 0.5 && _DetailContrast > 0.0;
}

float2 MeshDetailUV(float2 uv)
{
    // Wrap in detail tiles. Scaling an already wrapped pan jumps by a
    // fractional tile whenever non-integer tiling crosses a base UV period.
    float4 pan = _UVAnimationParameters;
    if (_UVAnimationMode == PSX_UV_ANIMATION_MODE_PAN_LINEAR)
        pan.xy *= _DetailTex_ST.xy;
    else if (_UVAnimationMode == PSX_UV_ANIMATION_MODE_PAN_SIN)
        pan.zw *= _DetailTex_ST.xy; // Keep the sine frequency unchanged.

    return ApplyUVAnimationVertex(TRANSFORM_TEX(uv, _DetailTex), _UVAnimationMode,
                                  _UVAnimationParametersFrameLimit, pan);
}

float SampleWorldDetail(float2 uv, float2 dx, float2 dy)
{
    return SAMPLE_TEXTURE2D_GRAD(_DetailTex, sampler_DetailTex, TRANSFORM_TEX(uv, _DetailTex),
                                 dx * _DetailTex_ST.xy, dy * _DetailTex_ST.xy).r;
}

float DiffuseDetailMultiplier(float2 meshUV, float3 positionWS, float3 normalWS, float3 dx, float3 dy)
{
    float multiplier = 1.0;
    float start = max(0.0, _DetailFadeStart);
    float endDistance = max(start + 0.001, _DetailFadeEnd);
    float3 delta = positionWS - _WorldSpaceCameraPos;
    float distanceSq = dot(delta, delta);
    UNITY_BRANCH if (DiffuseDetailEnabled() && distanceSq < endDistance * endDistance)
    {
        float grey;
        UNITY_BRANCH if (_DetailMapping > 1.5)
        {
            float3 weights = normalWS * normalWS;
            weights *= weights;
            weights /= max(dot(weights, float3(1, 1, 1)), 1e-5);
            grey = dot(weights, float3(SampleWorldDetail(positionWS.zy, dx.zy, dy.zy),
                                       SampleWorldDetail(positionWS.xz, dx.xz, dy.xz),
                                       SampleWorldDetail(positionWS.xy, dx.xy, dy.xy)));
        }
        else
            grey = SAMPLE_TEXTURE2D_GRAD(_DetailTex, sampler_DetailTex, meshUV, dx.xy, dy.xy).r;

        float fade = smoothstep(start, endDistance, sqrt(distanceSq));
        multiplier = 1.0 + (2.0 * grey - 1.0) * saturate(_DetailContrast) * (1.0 - fade);
    }
    return multiplier;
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

#if defined(_VERTEX_COLOR_MODE_COLOR)
float4 _PSXLineHead; // world position and full width, zero width disables filtering
float4 _PSXLineTail;
#endif

struct Varyings
{
    float4 vertex : SV_POSITION;
    float4 uv : TEXCOORD0; // xy: base, zw: independently tiled mesh detail
    float3 positionVS : TEXCOORD1;
    float3 positionWS : TEXCOORD2;
    float3 normalWS : TEXCOORD3;
    float4 color : TEXCOORD4;
    float4 fog : TEXCOORD5;
    float3 lighting : TEXCOORD6;
    float2 lightmapUV : TEXCOORD7;
#if defined(_VERTEX_COLOR_MODE_COLOR)
    float3 lineCoverage : TEXCOORD8;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

float _PSXFirstPersonPass;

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

    // In the narrow held depth range, rounding clip Z and W separately
    // can put the glove through the cuff. Project from one camera-relative position.
    UNITY_BRANCH if (_PSXFirstPersonPass > 0.5)
    {
        float3 origin = objectPositionWS - _WorldSpaceCameraPos;
        float3 relative = origin + mul((float3x3)UNITY_MATRIX_M, v.vertex.xyz);
        positionVS = mul((float3x3)UNITY_MATRIX_V, relative);
        o.vertex = mul(UNITY_MATRIX_P, float4(positionVS, 1.0));
    }
    else
        o.vertex = TransformWorldToHClip(positionWS);

    float2 uv = ApplyUVAnimationVertex(v.uv, _UVAnimationMode, _UVAnimationParametersFrameLimit, _UVAnimationParameters);

    float3 precisionColor;
    float3 precisionColorInverse;
    float precisionColorIndexNormalized = _PrecisionColor.w;
    float precisionChromaBit = _PrecisionColorInverse.w;
    ApplyPrecisionColorOverride(precisionColor, precisionColorInverse, _PrecisionColor.rgb, _PrecisionColorInverse.rgb, precisionColorIndexNormalized, precisionChromaBit, _PrecisionColorOverrideMode, _PrecisionColorOverrideParameters);

    o.vertex = ApplyRasterPrecision(positionWS, positionVS, o.vertex, _DrawDistanceOverrideMode, _DrawDistanceOverride);
#if defined(_VERTEX_COLOR_MODE_COLOR)
    UNITY_BRANCH if (_PSXLineHead.w > 0 && o.vertex.w != 0)
    {
        // Stretch UVs run from head to tail. Pad the raster footprint on both
        // sides while keeping depth on the original line for water occlusion.
        float4 a = TransformWorldToHClip(_PSXLineHead.xyz);
        float4 b = TransformWorldToHClip(_PSXLineTail.xyz);
        float4 center = lerp(a, b, v.uv.x);
        float2 axis = (b.xy * a.w - a.xy * b.w) * _ScreenSizeRasterization.xy;
        float2 normal = float2(-axis.y, axis.x) * rsqrt(max(dot(axis, axis), 1e-12));
        float radius = 0.25 * _PSXLineHead.w * (1 - v.uv.x)
            * abs(UNITY_MATRIX_P._m11) * _ScreenSizeRasterization.y;
        // Store pixel distances times clip W to cancel perspective interpolation.
        float edge = (radius + 0.75 * center.w) * (2 * v.uv.y - 1);
        o.vertex = center;
        o.vertex.xy += normal * edge * 2 * _ScreenSizeRasterization.zw;
        o.lineCoverage = float3(edge, radius, center.w);
    }
#endif
    o.uv.xy = uv;
    o.color = EvaluateVertexColorPerVertex(v.color);
    if (_PSXDecalPass == PSX_DECAL_DEPTH) return o;
    UNITY_BRANCH if (DiffuseDetailEnabled() && _DetailMapping <= 1.5)
        o.uv.zw = MeshDetailUV(v.uv);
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

int _PSXOverlayCamera;

// Depth-only cameras composite a premultiplied layer. Source alpha controls
// the brightness of an additive sprite but does not cover the world behind it.
float4 OverlayColor(float4 color)
{
    if (!_PSXOverlayCamera) return color;
    if (_SrcBlend == 1 && _DstBlend == 0) color.a = 1; // opaque, including cutouts
    if (_SrcBlend == 5) color.rgb *= saturate(color.a); // SrcAlpha
    if (_DstBlend == 1) color.a = 0; // additive
    // Destination-dependent operations cannot be represented by a separate colour layer.
    if (_BlendOp != 0 || _SrcBlend == 2) return 0;
    return color;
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

    float2 uv = i.uv.xy;
    float2 uvColor = TRANSFORM_TEX(uv, _MainTex);

    float4 texelSizeLod;
    float lod;
    ComputeLODAndTexelSizeMaybeCallDDX(texelSizeLod, lod, uvColor, _MainTex_TexelSize);
    uvColor = ApplyUVAnimationPixelMaybeCallDDX(texelSizeLod, lod, uvColor, _UVAnimationMode, _UVAnimationParametersFrameLimit, _UVAnimationParameters, _MainTex_TexelSize);

    float4 color = _MainColor * SampleTextureWithFilterMode(TEXTURE2D_ARGS(_MainTex, sampler_MainTex), uvColor, texelSizeLod, lod);

    color = ApplyVertexColorPerPixelColor(color, i.color, _VertexColorBlendMode);
#if defined(_VERTEX_COLOR_MODE_COLOR)
    if (_PSXLineHead.w > 0)
    {
        // Overlap with a one-pixel box across the line, shared with emission.
        float2 ribbon = i.lineCoverage.xy / max(i.lineCoverage.z, 1e-5);
        color.a *= saturate(min(2 * ribbon.y, ribbon.y + 0.5 - abs(ribbon.x)));
    }
#endif

    // Derivatives need the full quad before alpha clipping and distance rejection.
    // Mesh UVs already include tiling. World projections scale each axis below.
    float3 detailDx = 0.0, detailDy = 0.0;
    UNITY_BRANCH if (DiffuseDetailEnabled() && _PSXDecalPass != PSX_DECAL_DEPTH)
    {
        float3 coord = _DetailMapping > 1.5 ? i.positionWS : float3(i.uv.zw, 0.0);
        detailDx = ddx(coord);
        detailDy = ddy(coord);
    }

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

    color.rgb *= DiffuseDetailMultiplier(i.uv.zw, i.positionWS, normalWS, detailDx, detailDy);

    if (!_IsPSXQualityEnabled)
    {
        if (_PSXDecalPass == PSX_DECAL_RECEIVE)
            color.rgb = LinearToSRGB(ApplyDecals(SRGBToLinear(color.rgb), positionSS));
#if defined(_ALPHAPREMULTIPLY_ON)
        if (_PSXOverlayCamera) color.rgb *= color.a;
#endif
        return OverlayColor(color);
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
            float3 lighting = baked * _VertexColorLightingMultiplier + LiveSun(i.positionWS, normalWS);
            if (_ReceiveBakeLights > 0.5f)
                lighting += BakeLocalLighting(i.positionWS, normalWS);
            color.rgb *= ApplyLightingClampModeToLighting(lighting);
        }
    }
#if defined(PSX_SUN_ON_MOVERS)
    else if (_SunPerPixel > 0.5f && _LiveSunOn > 0.5f)
    {
        // Props that are left out of the bake, so that copies can share a draw and any of them can go.
        if (_LightingIsEnabled > 0.5f)
        {
            float3 lighting = _VertexProbeLighting.rgb * (1.0f + 0.5f * normalWS.y) + LiveSun(i.positionWS, normalWS)
                + BakeLocalLighting(i.positionWS, normalWS);
            color.rgb *= ApplyLightingClampModeToLighting(lighting);
        }
    }
#endif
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
    // Keep texture derivatives in uniform control flow. Skip the shared fetch
    // when neither effect can contribute, including specular-only scene bakes.
    float highlightStrength = 0.0f;
    float reflectionStrength = 0.0f;
#if defined(_SPECULAR_ON) && defined(_LIGHTING_DYNAMIC_ON)
    if (_LightingIsEnabled > 0.5f && _UseSceneLightmap <= 0.5f)
        highlightStrength = _DynamicLightingMultiplier * _SpecularStrength;
#endif
#if defined(_REFLECTION_ON)
    bool useSceneEnvironment = _UseSceneEnvironment > 0.5f;
    reflectionStrength = _ReflectionStrength * (useSceneEnvironment ? _PSXEnvironmentParams.x : 1.0f);
#endif
    float2 glossMask = 0.0f;
    UNITY_BRANCH if (highlightStrength > 0.0f || reflectionStrength > 0.0f)
        glossMask = SAMPLE_TEXTURE2D(_GlossMask, sampler_GlossMask, uvColor).rg;

    // Orthographic incident rays are parallel to camera forward (view -Z).
    float3 V = UNITY_MATRIX_P._m33 == 1.0f
        ? -UNITY_MATRIX_V[2].xyz
        : normalize(i.positionWS - _WorldSpaceCameraPos);
    float3 R = reflect(V, normalWS);
#endif

#if defined(_SPECULAR_ON) && defined(_LIGHTING_DYNAMIC_ON)
    // Phong highlights stay per pixel even when diffuse is Gouraud shaded.
    UNITY_BRANCH if (highlightStrength * glossMask.r > 0.0f)
    {
        half4 shadowMask = SampleShadowMask(i.lightmapUV);
        float3 highlights = 0.0f;
        uint lightCount = GetAdditionalLightsCount();
        for (uint index = 0u; index < lightCount; ++index)
        {
            Light light = GetAdditionalLight(index, i.positionWS, shadowMask);
            float lobe = pow(saturate(dot(R, light.direction)), _SpecularPower);
            highlights += light.color * light.distanceAttenuation * saturate(dot(normalWS, light.direction)) * lobe;
        }
        highlights *= SRGBToLinear(_SpecularColor.rgb) * (highlightStrength * glossMask.r);
        color.rgb += ApplyAlphaBlendTransformToEmission(highlights, color.a);
    }
#endif

#if defined(_REFLECTION_ON)
    UNITY_BRANCH if (reflectionStrength > 0.0f)
    {
        float3 reflection = _ReflectionColor.rgb * SAMPLE_TEXTURE2D(_ReflectionTexture, sampler_ReflectionTexture, uvColor).rgb;
        reflection = ApplyPrecisionColorToColorSRGB(float4(reflection, 0.0f), precisionColor, precisionColorInverse).rgb;
        reflection = SRGBToLinear(reflection);

        float reflectionWeight = saturate(glossMask.g * reflectionStrength);
        float3 reflectionDirection = EvaluateReflectionDirectionMode(_ReflectionDirectionMode, R, normalWS, V);
        UNITY_BRANCH if (useSceneEnvironment)
        {
            reflection *= SAMPLE_TEXTURECUBE(_PSXEnvironmentCube, sampler_PSXEnvironmentCube, reflectionDirection).rgb
                * _PSXEnvironmentParams.y;
        }
        else
        {
            float4 reflectionCubemap = SAMPLE_TEXTURECUBE(_ReflectionCubemap, sampler_ReflectionCubemap, reflectionDirection);
            reflectionCubemap.rgb *= reflectionCubemap.a;
            reflection *= ApplyPrecisionColorToColorSRGB(float4(reflectionCubemap.rgb, 0.0f), precisionColor, precisionColorInverse).rgb;
        }

        // The cubemap shows the open. Probe-lit objects can dim it by how much
        // darker the baked light is where they stand.
        reflection *= 1.0f - saturate(_ReflectionShade * _VertexProbeParams.x * _VertexProbeParams.w);

        if (_ReflectionBlendMode == PSX_REFLECTION_BLEND_MODE_ADDITIVE)
        {
            // Additive
            color.rgb += ApplyAlphaBlendTransformToEmission(reflection, color.a) * reflectionWeight;
        }
        else if (_ReflectionBlendMode == PSX_REFLECTION_BLEND_MODE_SUBTRACTIVE)
        {
            // Subtractive
            color.rgb = max(0.0f, color.rgb - ApplyAlphaBlendTransformToEmission(reflection, color.a) * reflectionWeight);
        }
        else if (_ReflectionBlendMode == PSX_REFLECTION_BLEND_MODE_MULTIPLY)
        {
            // Premultiplied colour already carries coverage. For a modulating
            // surface, fade the multiplier toward neutral white at zero alpha.
#if defined(_ALPHAMODULATE_ON)
            reflectionWeight *= color.a;
#endif
            color.rgb *= lerp(1.0f, reflection, reflectionWeight);
        }
        else if (_ReflectionBlendMode == PSX_REFLECTION_BLEND_MODE_LERP)
        {
            // Match the base surface's coverage, including neutral white for modulation.
            float3 target = ApplyAlphaBlendTransformToColor(float4(reflection, color.a)).rgb;
            color.rgb = lerp(color.rgb, target, reflectionWeight);
        }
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
    return (half4)OverlayColor(color);
#endif // PSX_EMISSION_PASS
}

#endif
