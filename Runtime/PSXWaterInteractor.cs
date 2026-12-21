using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    /// <summary>Place at the lowest point of a moving prop or on an animated foot.</summary>
    [AddComponentMenu("HauntedPS1/PSX Water Interactor")]
    [DefaultExecutionOrder(250)] // Sample after procedural animation and late pose corrections.
    public sealed class PSXWaterInteractor : MonoBehaviour
    {
        public PSXWater surface;
        [Tooltip("Follow the closest active water plane under this point's XZ footprint.")]
        public bool findSurface;
        [Tooltip("Offset from this transform in world metres, e.g. from ankle to sole.")]
        public float verticalOffset;
        [Min(0.01f)] public float radius = 0.35f;
        [Min(0.01f)] public float minimumSpeed = 0.45f;
        [Min(0)] public float rearmHeight = 0.08f;

        [Min(0)] public float interactionDepth = 1.5f;
        [Min(0)] public float trailStrength = 1f;
        [Min(0)] public float exitStrength = 0.25f;

        PSXWater tracked;
        Vector3 anchor;
        float elapsed, ringTimer;
        bool inContact, entered;
        Vector3 exitPoint;
        float exitSpeed;
        Vector3 previous;
        float previousHeight;
        bool armed;

        public void ResetContact() => tracked = null;
        void OnDisable() => ResetContact();
        void LateUpdate() => Sample(Time.deltaTime);

        static PSXWater NearestSurface(Vector3 point)
        {
            PSXWater nearest = null;
            float distance = float.PositiveInfinity;
            foreach (var pool in PSXWater.Active)
            {
                float d = Mathf.Abs(point.y - pool.HeightAt(point));
                if (d >= distance || !pool.Contains(point)) continue;
                nearest = pool;
                distance = d;
            }
            return nearest;
        }

        // LateUpdate sees the completed animation pose, including non-rigidbody motion.
        public bool Sample(float deltaTime)
        {
            if (findSurface && PSXWater.Active.Count == 0)
            {
                surface = tracked = null;
                return false;
            }
            var point = transform.position + Vector3.up * verticalOffset;
            if (findSurface) surface = NearestSurface(point);
            if (!surface || !surface.isActiveAndEnabled)
            {
                tracked = null;
                return false;
            }

            float height = surface.HeightAt(point);
            float startHeight = previousHeight;
            previousHeight = height;
            var start = previous;
            previous = point;
            if (tracked != surface || deltaTime <= 0)
            {
                tracked = surface;
                armed = point.y > height;
                entered = inContact = false;
                exitSpeed = 0;
                ringTimer = 0;
                return false;
            }

            TrackSurface(point, start, height, startHeight, deltaTime);
            // Keep the crossing point until the probe actually clears the jitter band.
            if (point.y <= height) exitSpeed = 0;
            if (entered && start.y <= startHeight && point.y > height)
            {
                entered = false;
                float rise = (point.y - height) - (start.y - startHeight);
                exitPoint = Vector3.Lerp(start, point, (startHeight - start.y) / rise);
                exitSpeed = rise / deltaTime;
            }
            if (point.y > height + rearmHeight)
            {
                armed = true;
                if (exitStrength > 0 && exitSpeed >= minimumSpeed)
                    surface.TrySplash(exitPoint, exitSpeed * exitStrength, radius);
                exitSpeed = 0;
            }
            if (!armed || point.y > height || start.y <= startHeight) return false;
            armed = false;
            float descent = (start.y - startHeight) - (point.y - height);
            float speed = descent / deltaTime;
            if (speed < minimumSpeed) return false;
            // A fast mover can cross the whole pool between samples.
            var hit = Vector3.Lerp(start, point, (start.y - startHeight) / descent);
            entered = surface.TrySplash(hit, speed, radius);
            return entered;
        }

        void TrackSurface(Vector3 point, Vector3 start, float height, float startHeight, float dt)
        {
            float depth = height - point.y;
            bool contact = interactionDepth > 0 && depth >= 0 && depth < interactionDepth &&
                trailStrength > 0 && surface.Contains(point);
            Vector3 travel = point - start;
            travel.y = 0;
            float speed = travel.magnitude / dt;
            // Break history across teleports, stops, dry land or deep submersion.
            if (!contact || speed < minimumSpeed || speed > 100)
            {
                inContact = false;
                ringTimer = 0;
                return;
            }
            if (!inContact)
            {
                anchor = surface.Contains(start) && start.y <= startHeight && start.y > startHeight - interactionDepth
                    ? start : point;
                inContact = true;
                elapsed = 0;
            }
            elapsed += dt;
            ringTimer -= dt;
            Vector3 span = point - anchor;
            span.y = 0;
            if (elapsed < 0.05f || span.sqrMagnitude < 0.0025f) return;
            float attenuation = 1 - Mathf.SmoothStep(0, 1, depth / interactionDepth);
            float weight = Mathf.Clamp01(span.magnitude / elapsed / 12) * attenuation * trailStrength;
            entered = true;
            surface.Trail(anchor, point, radius, weight, PSXWater.Stamp.Wake);
            if (ringTimer <= 0)
            {
                // At speed, let the continuous wake dominate instead of leaving a chain of circles.
                float ring = Mathf.Sqrt(weight) * (1 - 0.84f * Mathf.InverseLerp(5, 16, speed));
                surface.Trail(point, point, radius, ring, PSXWater.Stamp.Ring);
                ringTimer = Mathf.Lerp(0.28f, 0.15f, Mathf.Clamp01(weight));
            }
            anchor = point;
            elapsed = 0;
        }
    }
}
