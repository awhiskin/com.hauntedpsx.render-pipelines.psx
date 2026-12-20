using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Lighting.Editor
{
    /// <summary>Small pure functions used by <see cref="VertexLightBake"/>: light falloff matching HPSXRP, colour encoding and ray sampling.</summary>
    public static class VertexLightingMath
    {
        /// <summary>
        /// Point/spot distance falloff, as HPSXRP's dynamic lights do it (DynamicLighting.hlsl): inverse square,
        /// smoothed to zero at the light's range.
        /// </summary>
        public static float PointAttenuation(float distanceSqr, float range)
        {
            float rangeSqr = Mathf.Max(range * range, 1e-4f);
            float factor = distanceSqr / rangeSqr;
            float smooth = Mathf.Clamp01(1f - factor * factor);
            return smooth * smooth / Mathf.Max(distanceSqr, 1e-4f);
        }

        /// <summary>
        /// Spot cone falloff, as HPSXRP does it: linear from the inner to the outer angle (both full angles in degrees).
        /// <paramref name="fromLight"/> is the unit direction from the light to the surface.
        /// </summary>
        public static float SpotAttenuation(Vector3 lightForward, Vector3 fromLight, float spotAngle, float innerSpotAngle)
        {
            float cosOuter = Mathf.Cos(spotAngle * 0.5f * Mathf.Deg2Rad);
            float cosInner = Mathf.Cos(innerSpotAngle * 0.5f * Mathf.Deg2Rad);
            float invRange = 1f / Mathf.Max(0.001f, cosInner - cosOuter);
            return Mathf.Clamp01((Vector3.Dot(lightForward, fromLight) - cosOuter) * invRange);
        }

        /// <summary>
        /// A light's linear colour, as Unity hands it to HPSXRP: with linear intensity (the project's setting) the
        /// sRGB colour is linearised and then scaled by intensity; otherwise colour × intensity is linearised as a whole.
        /// </summary>
        public static Color LightColour(Color srgb, float intensity, bool linearIntensity)
        {
            var c = linearIntensity ? srgb.linear * intensity : (srgb * intensity).linear;
            c.a = 1f;
            return c;
        }

        /// <summary>
        /// Linear lighting to the vertex colour HPSXRP expects: it reads the colour as sRGB and multiplies by the
        /// volume's Vertex Color Lighting Multiplier, so the colour holds lighting / overbright, sRGB encoded.
        /// </summary>
        public static Color Encode(Color linear, float overbright)
        {
            float inv = 1f / Mathf.Max(overbright, 1e-4f);
            return new Color(
                Mathf.LinearToGammaSpace(Mathf.Clamp01(linear.r * inv)),
                Mathf.LinearToGammaSpace(Mathf.Clamp01(linear.g * inv)),
                Mathf.LinearToGammaSpace(Mathf.Clamp01(linear.b * inv)),
                1f);
        }

        // Sampling: one implementation, in VertexLightingKernels (the bake's Burst jobs use it directly).

        /// <summary>Sample <paramref name="i"/> of <paramref name="n"/> from the Hammersley set: evenly spread points in [0,1)².</summary>
        public static Vector2 Hammersley(int i, int n) => VertexLightingKernels.Hammersley(i, n);

        /// <summary>Two repeatable pseudo-random numbers in [0,1) for <paramref name="seed"/>.</summary>
        public static Vector2 Hash2(int seed) => VertexLightingKernels.Hash2(seed);

        /// <summary>Shifts a sample by <paramref name="offset"/>, wrapping into [0,1)², so each vertex gets its own copy of the set.</summary>
        public static Vector2 Shift(Vector2 sample, Vector2 offset) => VertexLightingKernels.Shift(sample, offset);

        /// <summary>A direction around +Z with cosine-weighted spread, from a sample in [0,1)².</summary>
        public static Vector3 CosineHemisphere(Vector2 s) => VertexLightingKernels.CosineHemisphere(s);

        /// <summary>Two unit vectors at right angles to unit <paramref name="n"/> and each other (Duff et al. 2017).</summary>
        public static void Frame(Vector3 n, out Vector3 t, out Vector3 b)
        {
            VertexLightingKernels.Frame(n, out var t3, out var b3);
            t = t3;
            b = b3;
        }

        /// <summary>Turns <paramref name="local"/> (about +Z) to point about unit <paramref name="n"/>.</summary>
        public static Vector3 AroundNormal(Vector3 local, Vector3 n) => VertexLightingKernels.AroundNormal(local, n);

        /// <summary>A direction spread evenly over a cone of half-angle <paramref name="halfAngle"/> (radians) around unit <paramref name="axis"/>.</summary>
        public static Vector3 ConeDirection(Vector3 axis, float halfAngle, Vector2 s) => VertexLightingKernels.ConeDirection(axis, halfAngle, s);

        /// <summary>A point spread evenly over a disc of radius 1 facing unit <paramref name="axis"/>, as an offset from its centre.</summary>
        public static Vector3 DiscOffset(Vector3 axis, Vector2 s) => VertexLightingKernels.DiscOffset(axis, s);
    }
}
