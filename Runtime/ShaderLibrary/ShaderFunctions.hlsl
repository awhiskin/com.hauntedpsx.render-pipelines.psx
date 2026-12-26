#ifndef PSX_SHADER_FUNCTIONS
#define PSX_SHADER_FUNCTIONS

#include "Packages/com.hauntedpsx.render-pipelines.psx/Runtime/ShaderLibrary/ShaderVariables.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/SpaceTransforms.hlsl"

// In Core versions less than 14.0 (2021 and older), GetViewToWorldMatrix and TransformViewToWorld are not defined yet in SpaceTransforms.hlsl.
// But in 14.0, 2022 and up, they are.
// Currently we have no way of detecting the version of core and static branching in our shaders.
// Instead, we simply define our own PSX variants that mimic the functions in newer versions of SpaceTransforms.hlsl, and use those everywhere so that we always have compatability.
float4x4 PSXGetViewToWorldMatrix()
{
    return UNITY_MATRIX_I_V;
}

float3 PSXTransformViewToWorld(float3 positionVS)
{
    return mul(PSXGetViewToWorldMatrix(), float4(positionVS, 1.0)).xyz;
}


float TonemapperGenericScalar(float x)
{
    return saturate(
        pow(x, _TonemapperContrast)
        / (pow(x, _TonemapperContrast * _TonemapperShoulder) * _TonemapperGraypointCoefficients.x + _TonemapperGraypointCoefficients.y)
    );
}

// Improved crosstalk - maintaining saturation.
// http://gpuopen.com/wp-content/uploads/2016/03/GdcVdrLottes.pdf
// https://www.shadertoy.com/view/XljBRK
float3 TonemapperGeneric(float3 rgb)
{
    float peak = max(max(rgb.r, max(rgb.g, rgb.b)), 1.0f / (256.0f * 65536.0f));
    float3 ratio = rgb / peak;
    peak = TonemapperGenericScalar(peak);

    ratio = pow(max(0.0f, ratio), (_TonemapperSaturation + _TonemapperContrast) / _TonemapperCrossTalkSaturation);
    ratio = lerp(ratio, float3(1.0f, 1.0f, 1.0f), pow(peak, _TonemapperCrossTalk));
    ratio = pow(max(0.0f, ratio), _TonemapperCrossTalkSaturation);

    return ratio * peak;
}

float HashShadertoy(float2 uv)
{
    return frac(sin(dot(uv, float2(12.9898f, 78.233f))) * 43758.5453123f);
}

// Low Complexity, High Fidelity: The Rendering of INSIDE
// https://youtu.be/RdN06E6Xn9E?t=1337
// Remaps a [0, 1] value to [-0.5, 1.5] range with a triangular distribution.
float NoiseDitherRemapTriangularDistribution(float v)
{
    float orig = v * 2.0 - 1.0;
    float c0 = 1.0 - sqrt(saturate(1.0 - abs(orig)));
    return 0.5 + ((orig >= 0.0) ? c0 : -c0);
}

float3 NoiseDitherRemapTriangularDistribution(float3 v)
{
    float3 orig = v * 2.0 - 1.0;
    float3 c0 = 1.0 - sqrt(saturate(1.0 - abs(orig)));
    return 0.5 + float3(
        (orig.x >= 0.0) ? c0.x : -c0.x,
        (orig.y >= 0.0) ? c0.y : -c0.y,
        (orig.z >= 0.0) ? c0.z : -c0.z
    );
}

// framebufferDitherWeight is the final amount of dither, whatever the Precision Volume's framebuffer dither is set to.
float3 ComputeFramebufferDiscretizationAbsolute(float3 color, float2 positionSS, float framebufferDitherWeight, float3 precisionColor, float3 precisionColorInverse)
{
    float framebufferDither = 0.5f;
    if (framebufferDitherWeight > 0.0f)
    {
        uint2 framebufferDitherTexelCoord = (uint2)floor(frac(positionSS * _FramebufferDitherScaleAndInverse.yy * _FramebufferDitherSize.zw) * _FramebufferDitherSize.xy);
        framebufferDither = LOAD_TEXTURE2D_LOD(_FramebufferDitherTexture, framebufferDitherTexelCoord, 0).a;
        framebufferDither = NoiseDitherRemapTriangularDistribution(framebufferDither);
        framebufferDither = lerp(0.5f, framebufferDither, framebufferDitherWeight);
    }
    return floor(color.xyz * precisionColor + framebufferDither) * precisionColorInverse;
}

float3 ComputeFramebufferDiscretization(float3 color, float2 positionSS, float ditherWeight, float3 precisionColor, float3 precisionColorInverse)
{
    return ComputeFramebufferDiscretizationAbsolute(color, positionSS, _FramebufferDither * ditherWeight, precisionColor, precisionColorInverse);
}

float3 ComputeFramebufferDiscretization(float3 color, float2 positionSS, float3 precisionColor, float3 precisionColorInverse)
{
    return ComputeFramebufferDiscretization(color, positionSS, 1.0f, precisionColor, precisionColorInverse);
}



void ComputeAndFetchAlphaClippingParameters(out float alphaClippingDither, out float alphaForClipping, float alpha, float2 positionSS, float alphaClippingDitherIsEnabled, float4 alphaClippingScaleBiasMinMax)
{
    if (alphaClippingDitherIsEnabled > 0.5f)
    {
        uint2 alphaClippingDitherTexelCoord = (uint2)floor(frac(positionSS * _FramebufferDitherScaleAndInverse.yy * _AlphaClippingDitherSize.zw) * _AlphaClippingDitherSize.xy);
        alphaClippingDither = LOAD_TEXTURE2D_LOD(_AlphaClippingDitherTexture, alphaClippingDitherTexelCoord, 0).a;
        alphaClippingDither = min(0.999f, alphaClippingDither);
        alphaForClipping = saturate(alpha * alphaClippingScaleBiasMinMax.x + alphaClippingScaleBiasMinMax.y);
    }
    else
    {
        alphaClippingDither = alphaClippingScaleBiasMinMax.z;
        alphaForClipping = alpha;
    }
}

float3 DirectionalFogColor(float3 baseColor, float3 rayWS)
{
    if (_FogSun.w <= 0.0f)
        return baseColor;

    float facing = saturate(dot(SafeNormalize(rayWS), _FogSun.xyz));
    return lerp(baseColor, _FogSunTint.rgb, _FogSun.w * facing * facing);
}

struct FogFalloffData
{
    float falloff;
    float falloffDistance;
    float falloffHeight;
    float3 falloffDirectionWS;
};

FogFalloffData EvaluateFogFalloffData(float3 positionWS, float3 cameraPositionWS, float3 positionVS, int fogFalloffMode, bool fogHeightFalloffMirrored, float4 fogDistanceScaleBias, float fogFalloffCurvePower)
{
    float falloffDepth = 0.0f;

    if (fogFalloffMode == PSX_FOG_FALLOFF_MODE_PLANAR)
    {
        falloffDepth = abs(positionVS.z);
    }
    else if (fogFalloffMode == PSX_FOG_FALLOFF_MODE_CYLINDRICAL)
    {
        falloffDepth = length(positionWS.xz - cameraPositionWS.xz);
    }
    else // fogFalloffMode == PSX_FOG_FALLOFF_MODE_SPHERICAL
    {
        falloffDepth = length(positionVS);
    }

    // fogDistanceScaleBias.xy contains distance falloff scale bias terms.
    // fogDistanceScaleBias.zw contains height falloff scale bias terms.
    float falloffDistance = falloffDepth * fogDistanceScaleBias.x + fogDistanceScaleBias.y;
    falloffDistance = saturate(falloffDistance);
    falloffDistance = pow(falloffDistance, fogFalloffCurvePower);

    float falloffHeight = positionWS.y;
    falloffHeight = falloffHeight * fogDistanceScaleBias.z + fogDistanceScaleBias.w;
    float falloffHeightSign = (falloffHeight >= 0.0f) ? 1.0f : -1.0f;
    falloffHeight = fogHeightFalloffMirrored ? abs(falloffHeight) : falloffHeight;
    falloffHeight = saturate(falloffHeight);
    falloffHeight = pow(falloffHeight, fogFalloffCurvePower);

    float falloff = falloffDistance * falloffHeight;

    float falloffHeightForLUT = fogHeightFalloffMirrored
        ? (falloffHeight * falloffHeightSign * 0.5f + 0.5f)
        : falloffHeight;

    FogFalloffData res;
    res.falloff = falloff;
    res.falloffDistance = falloffDistance;
    res.falloffHeight = falloffHeightForLUT;
    res.falloffDirectionWS = mul(float3x3(_FogColorLUTRotationTangent, _FogColorLUTRotationBitangent, _FogColorLUTRotationNormal), normalize(positionWS - cameraPositionWS));

    return res;
}

// SAMPLE_TEXTURECUBE_LOD() is not supported in vertex shaders in SM 5.0 or lower (i.e: WebGL2)
// Rather than branching feature support per platform, for consistency we force fog to be evaluated per pixel if _FOG_COLOR_LUT_MODE_TEXTURECUBE is requested.
#if defined(_FOG_COLOR_LUT_MODE_TEXTURECUBE)
#define _FOG_EVALUATION_MODE_FORCE_PER_PIXEL
#endif

float4 EvaluateFogFalloffColorPerVertex(FogFalloffData fogFalloffData)
{
    float4 fogColorLUTSample = float4(1.0f, 1.0f, 1.0f, 1.0f);

#if defined(_FOG_COLOR_LUT_MODE_TEXTURE2D_DISTANCE_AND_HEIGHT)
    // Flip Y so that LUT authoring is more intuitive: height fog min value is at the bottom of the texture and height fog max value is at the top.
    float2 colorLUTUV = float2(fogFalloffData.falloffDistance, 1.0f - fogFalloffData.falloffHeight);
    fogColorLUTSample = SAMPLE_TEXTURE2D_LOD(_FogColorLUTTexture2D, s_linear_clamp_sampler, colorLUTUV, 0);

#else // defined(_FOG_COLOR_LUT_MODE_DISABLED) || defined(_FOG_COLOR_LUT_MODE_TEXTURECUBE)
    fogColorLUTSample = float4(1.0f, 1.0f, 1.0f, 1.0f);
#endif

    return fogColorLUTSample;
}

float4 EvaluateFogFalloffColorPerPixel(FogFalloffData fogFalloffData)
{
    float4 fogColorLUTSample = float4(1.0f, 1.0f, 1.0f, 1.0f);

#if defined(_FOG_COLOR_LUT_MODE_TEXTURE2D_DISTANCE_AND_HEIGHT)
    // Flip Y so that LUT authoring is more intuitive: height fog min value is at the bottom of the texture and height fog max value is at the top.
    float2 colorLUTUV = float2(fogFalloffData.falloffDistance, 1.0f - fogFalloffData.falloffHeight);
    fogColorLUTSample = SAMPLE_TEXTURE2D(_FogColorLUTTexture2D, s_linear_clamp_sampler, colorLUTUV);

#elif defined(_FOG_COLOR_LUT_MODE_TEXTURECUBE)
    fogColorLUTSample = SAMPLE_TEXTURECUBE(_FogColorLUTTextureCube, s_linear_clamp_sampler,  fogFalloffData.falloffDirectionWS);

#else // defined(_FOG_COLOR_LUT_MODE_DISABLED)
    fogColorLUTSample = float4(1.0f, 1.0f, 1.0f, 1.0f);
#endif

    return fogColorLUTSample;
}

float ComputeFogAlphaDiscretization(float alpha, float2 positionSS)
{
    float dither = 0.5f;
    if (_FogPrecisionAlphaDither > 0.0f)
    {
        uint2 ditherTexelCoord = (uint2)floor(frac(positionSS * _FramebufferDitherScaleAndInverse.yy * _FogPrecisionAlphaDitherSize.zw) * _FogPrecisionAlphaDitherSize.xy);
        dither = LOAD_TEXTURE2D_LOD(_FogPrecisionAlphaDitherTexture, ditherTexelCoord, 0).a;
        dither = NoiseDitherRemapTriangularDistribution(dither);
        dither = lerp(0.5f, dither, _FogPrecisionAlphaDither);
    }

    return saturate(floor(alpha * _FogPrecisionAlphaAndInverse.x + dither) * _FogPrecisionAlphaAndInverse.y);
}

bool EvaluateDrawDistanceIsVisible(float3 positionWS, float3 cameraPositionWS, float3 positionVS, int drawDistanceFalloffMode, float drawDistance, float drawDistanceSquared)
{
    if (drawDistanceFalloffMode == PSX_DRAW_DISTANCE_FALLOFF_MODE_PLANAR)
    {
        return abs(positionVS.z) < drawDistance;
    }
    else if (drawDistanceFalloffMode == PSX_DRAW_DISTANCE_FALLOFF_MODE_CYLINDRICAL)
    {
        float2 offset = positionWS.xz - cameraPositionWS.xz;
        return dot(offset, offset) < drawDistanceSquared;
    }
    else // drawDistanceFalloffMode == PSX_DRAW_DISTANCE_FALLOFF_MODE_SPHERICAL
    {
        float3 offset = positionVS;
        return dot(offset, offset) < drawDistanceSquared;
    }
}

float ComputeLODFromTexelDDXDDY(float2 texelDDX, float2 texelDDY)
{
    // In isotropic mipmapping, we simply take the max magnitude of x and y.
    float ddMaxSquared = max(dot(texelDDX, texelDDX), dot(texelDDY, texelDDY));

    // log2(1) == 0
    // clamp to lod 0 and guard against -infinity at the same time via max(1, x).
    ddMaxSquared = max(1.0f, ddMaxSquared);

    // 0.5 * log2(x) == log2(sqrt(x))
    float lod = 0.5f * log2(ddMaxSquared);

    return lod;
}

void ComputeLODAndTexelSizeFromEvaluateDDXDDY(out float4 texelSizeLod, out float lod, float2 uv, float4 texelSize)
{
    // WARNING: Because we are calling ddx(), we need to ensure we do not discard any fragments via clip() before this function call.
    // Otherwise, the result of ddx() will be undefined.
    float2 texel = uv * texelSize.zw;
    float2 texelDDX = ddx(texel);
    float2 texelDDY = ddy(texel);
    lod = ComputeLODFromTexelDDXDDY(texelDDX, texelDDY);

    // Simulate bilinear filtering where we simply round to the nearest, rather then blending between neighboring lod steps.
    // Rounding seems to give closest results to hardware in our tests.
    // ceil() would be more conservative, and would guarentee less aliasing, but also would overblur more compared to round.
    // floor() would be least conservative and would guarentee less blurring, but would also alias more compared to round.
    lod = floor(lod + 0.5f);

    // Alternatively, we could perform exp2(lod) on xy rather than rcp(). Unsure which is faster in practice.
    texelSizeLod.zw = texelSize.zw * exp2(-lod);
    texelSizeLod.xy = rcp(texelSizeLod.zw);
}

float4 SampleTextureWithFilterModePoint(TEXTURE2D_PARAM(tex, samp), float2 uv, float4 texelSizeLod, float lod)
{
    float2 texel = floor(uv * texelSizeLod.zw) + 0.5f;
    float2 uvPoint = texel * texelSizeLod.xy;

    return SAMPLE_TEXTURE2D_LOD(tex, samp, uvPoint, lod);
}

float2 ComputeRasterizationRTUV(float2 uv)
{
    return uv * _RasterizationRTScaledMaxSSAndUV.zw;
}

float2 ClampRasterizationRTUV(float2 uv)
{
    return clamp(uv, _RasterizationRTScaledClampBoundsUV.xy, _RasterizationRTScaledClampBoundsUV.zw);
}

bool ComputeRasterizationRTUVIsInBounds(float2 uv)
{
    return (min(uv.x, uv.y) >= 0.0f)
        && (uv.x <= _RasterizationRTScaledMaxSSAndUV.z)
        && (uv.y <= _RasterizationRTScaledMaxSSAndUV.w);
}

bool ComputeRasterizationRTPositionSSIsInBounds(float2 positionSS)
{
    return (min(positionSS.x, positionSS.y) >= 0.0f)
        && (positionSS.x <= _RasterizationRTScaledMaxSSAndUV.x)
        && (positionSS.y <= _RasterizationRTScaledMaxSSAndUV.y);
}

float2 ComputeRasterizationRTUVFlipVerticallyInBounds(float2 uv)
{
    return ComputeRasterizationRTUVIsInBounds(uv)
        ? float2(
            uv.x,
            _RasterizationRTScaledMaxSSAndUV.w - uv.y
        )
        : uv;
}

float2 ComputeRasterizationRTPositionSSFlipVerticallyInBounds(float2 positionSS)
{
    return ComputeRasterizationRTPositionSSIsInBounds(positionSS)
        ? float2(
            positionSS.x,
            _RasterizationRTScaledMaxSSAndUV.y - positionSS.y
        )
        : positionSS;
}

float2 ComputeRasterizationRTUVNormalizedFromAbsolute(float2 uvAbsolute)
{
    return uvAbsolute / _RasterizationRTScaledMaxSSAndUV.zw;
}

float2 ComputeRasterizationRTUVAbsoluteFromNormalized(float2 uvNormalized)
{
    return uvNormalized * _RasterizationRTScaledMaxSSAndUV.xy * _ScreenSizeRasterizationRTScaled.zw;
}

float3 EvaluateReflectionDirectionMode(int reflectionDirectionMode, float3 R, float3 N, float3 V)
{
    float3 reflectionDirection = R;
    if (reflectionDirectionMode == PSX_REFLECTION_DIRECTION_MODE_NORMAL)
    {
        reflectionDirection = N;
    }
    else if (reflectionDirectionMode == PSX_REFLECTION_DIRECTION_MODE_VIEW)
    {
        reflectionDirection = V;
    }
    return reflectionDirection;
}

float3 remap(float a, float b, float3 v) {
    //return (v-a) / (b-a);
    return clamp((v - a) / (b - a), 0.0, 1.0);
}

float3 remap_noclamp(float a, float b, float3 v)
{
    return (v - float3(a, a, a)) / (b - a);
}

//note: smooth minium, soft-min
//      https://www.shadertoy.com/view/ltf3W2
float SAbs(float x, float k)
{
    return sqrt(x * x + k);
}

float SRamp1(float x, float k)
{
    return 0.5 * (x - sqrt(x * x + k));
}

float SMin1(float a, float b, float k)
{
    return a + SRamp1(b - a, k);
}
//note: smax = -smin(-a, -b, k )
float3 SMin1(float3 a, float3 b, float k)
{
    return float3(SMin1(a.r, b.r, k),
        SMin1(a.g, b.g, k),
        SMin1(a.b, b.b, k));
}

float3 gamma_softmin(float3 x, float4 params)
{
    //note: sensible defaults for single-parameter control (t)
    //note: black-cutoff, white-cutoff, power, soft-clipping


    x = max(x, params.xxx); //note: clamp below min
    x = remap_noclamp(params.x, params.y, x);

    x = SMin1(x, params.y, params.z); //upper

    return x;
}


// ============================================

float SMinC2(float a, float b, float r)
{
    float n = max(0.0, 1.0 - abs(a - b) / r);

    float o = n * n * n * 0.166667;

    return min(a, b) - o * r;
}

float3 gamma(float3 x, float4 params)
{
    //float3 softmin = gamma_softmin(x, params);

    ////note: renormalize (0,0) and (1,1) values
    ////note: should be done in app or vertex-shader
    //float softmin0 = gamma_softmin(float3(0, 0, 0), params).r;
    //float softmin1 = gamma_softmin(params.y, params).r;

    //return remap(softmin0, softmin1, softmin);

    float r = (params.z / 8.0) * 8.0;// / params.y;
    float3 v = float3(
        SMinC2(x.x, params.y, r),
        SMinC2(x.y, params.y, r),
        SMinC2(x.z, params.y, r)
    );

    float softmin0 = SMinC2(0.0, params.y, r);
    float softmin1 = SMinC2(params.y, params.y, r);

    v = (v - softmin0) / (softmin1 - softmin0) * softmin1;

    return v;
}

float3 ApplyLightingClampModeToLighting(float3 lighting)
{
    if (_LightingClampMode == PSX_LIGHTING_CLAMP_MODE_NONE)
    {
        // Nothing to do here.
    }
    else if (_LightingClampMode == PSX_LIGHTING_CLAMP_MODE_CLAMP)
    {
        lighting = min(lighting, (float3)_LightingClampParameters.x);
    }
    else if (_LightingClampMode == PSX_LIGHTING_CLAMP_MODE_SOFT_CLAMP)
    {
        // https://loopit.dk/rendering_inside.pdf pg.21
        float limit = _LightingClampParameters.x;
        float sharpnessExponent = _LightingClampParameters.y;
        float scale = _LightingClampParameters.z;
        float bias = _LightingClampParameters.w;
        /*float3 clampRatio = (limit > 1e-5) ? ((lighting * scale + bias) / limit) : 0.0;
        float3 clampOffsetNormalized = 1.0 - clampRatio;
        float3 clampSoftminNormalized = 0.5 * (clampOffsetNormalized - sqrt(clampOffsetNormalized * clampOffsetNormalized + sharpnessExponent));
        lighting = clampSoftminNormalized * scale + bias;*/

        lighting = gamma(lighting, float4(0.0, limit, sharpnessExponent, 1.0));
    }

    return lighting;
}

#endif