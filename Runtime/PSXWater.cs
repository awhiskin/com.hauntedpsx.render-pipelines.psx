using System.Collections.Generic;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    /// <summary>One horizontal mesh, with its pivot at the waterline.</summary>
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(MeshRenderer))]
    [AddComponentMenu("HauntedPS1/PSX Water")]
    public sealed class PSXWater : MonoBehaviour
    {
        public enum Resolution { Environment = 0, Full = 1, Half = 2, Quarter = 4 }
        public Resolution reflection = Resolution.Half;
        [Min(0)] public float reflectionDistance = 120f;

        internal static readonly List<PSXWater> Active = new List<PSXWater>();
        internal MeshRenderer Target { get; private set; }
        internal float Height => transform.position.y;

        void OnEnable()
        {
            Target = GetComponent<MeshRenderer>();
            Active.Add(this);
        }

        // xyz = impact centre (XZ) and age in seconds, w = scale (negative for blast plumes).
        // Keep the capacity in sync with PSXWater.shader.
        internal readonly Vector4[] impacts = new Vector4[8];
        internal int ImpactCount { get; private set; }

        // Localised textured stamps use their own budget, independent of large impact rings.
        // Each pair is a swept XZ segment followed by age, radius, strength and stamp type.
        internal enum Stamp { Wake, Ring, Projectile }
        internal readonly Vector4[] trails = new Vector4[128];
        internal int TrailCount { get; private set; }

        internal bool Contains(Vector3 hit)
        {
            if (!isActiveAndEnabled || !Target || !Target.enabled) return false;
            hit.y = Height;
            var p = transform.InverseTransformPoint(hit);
            var bounds = Target.localBounds;
            return p.x >= bounds.min.x && p.x <= bounds.max.x && p.z >= bounds.min.z && p.z <= bounds.max.z;
        }

        internal void Trail(Vector3 from, Vector3 to, float radius, float strength, Stamp stamp)
        {
            if (TrailCount * 2 == trails.Length)
            {
                System.Array.Copy(trails, 2, trails, 0, trails.Length - 2);
                --TrailCount;
            }
            int index = 2 * TrailCount++;
            trails[index] = new Vector4(from.x, from.z, to.x, to.z);
            trails[index + 1] = new Vector4(0, radius, strength, (float)stamp);
        }

        void OnDisable()
        {
            Active.Remove(this);
            ImpactCount = TrailCount = 0;
        }

        public static bool IsSubmerged(Vector3 point)
        {
            foreach (var pool in Active)
                if (point.y < pool.Height && pool.Contains(point)) return true;
            return false;
        }

        bool Crosses(Vector3 from, Vector3 to, out Vector3 hit)
        {
            hit = default;
            float height = Height;
            // Include the end but not the start so adjacent steps share a single hit.
            if (from.y == to.y) return false;
            float t = (height - from.y) / (to.y - from.y);
            if (t <= 0 || t > 1) return false;
            hit = Vector3.LerpUnclamped(from, to, t);
            hit.y = height;
            return Contains(hit);
        }

        /// <summary>First downward water crossing along a segment already clipped to solid cover.</summary>
        public static bool TryFindEntry(Vector3 from, Vector3 to, out Vector3 point)
        {
            point = default;
            if (from.y <= to.y) return false;
            bool found = false;
            foreach (var pool in Active)
            {
                if (!pool.Crosses(from, to, out var hit) || (found && hit.y <= point.y)) continue;
                point = hit;
                found = true;
            }
            return found;
        }

        /// <summary>Spray and rings where a resolved flight segment crosses water, in either direction.</summary>
        public static void TraceSplash(Vector3 from, Vector3 to, float radius)
        {
            if (Active.Count == 0 || radius <= 0 || from.y == to.y) return;
            foreach (var pool in Active)
            {
                if (!pool.Crosses(from, to, out var hit)) continue;

                // Use the lightweight wake budget so automatic fire cannot evict large plumes.
                pool.Trail(hit, hit, radius, Mathf.Clamp01(0.7f + radius), Stamp.Projectile);
            }
        }

        /// <summary>Disturb each finite surface reached by a blast, including from below.</summary>
        /// <returns>Largest unobstructed fraction of the radius reaching past the water surface.</returns>
        public static float BlastSplash(Vector3 center, float radius, int obstructionMask = 0)
        {
            if (radius <= 0) return 0;
            float overlap = 0;
            foreach (var pool in Active)
            {
                if (Mathf.Abs(center.y - pool.Height) >= radius || !pool.Target || !pool.Target.enabled) continue;
                var local = pool.transform.InverseTransformPoint(center);
                var bounds = pool.Target.localBounds;
                local.x = Mathf.Clamp(local.x, bounds.min.x, bounds.max.x);
                local.z = Mathf.Clamp(local.z, bounds.min.z, bounds.max.z);
                var hit = pool.transform.TransformPoint(local);
                hit.y = pool.Height;
                float distance = Vector3.Distance(center, hit);
                if (distance >= radius) continue;
                if (obstructionMask != 0 && distance > 0.02f)
                {
                    // Trace down from the higher point to catch one-sided terrain. Ignore the
                    // last centimetre so a detonation on the riverbed still reaches the surface.
                    var top = center.y > hit.y ? center : hit;
                    var bottom = center.y > hit.y ? hit : center;
                    if (Physics.Raycast(top, bottom - top, distance - 0.01f, obstructionMask,
                            QueryTriggerInteraction.Ignore)) continue;
                }

                // A grazing blast displaces less water than one centred on the surface.
                float reach = radius - distance;
                if (pool.Contains(hit))
                {
                    // A blast displaces water across its radius, independent of the footstep speed cap.
                    pool.AddImpact(hit, -Mathf.Clamp(reach, 0.12f, 10f));
                    pool.Trail(hit, hit, Mathf.Min(reach, 4f), reach / radius, Stamp.Ring);
                    overlap = Mathf.Max(overlap, reach / radius);
                }
            }
            return overlap;
        }

        /// <summary>Emit at a known surface hit, e.g. from a projectile trace. Assumes a rectangular plane.</summary>
        public bool TrySplash(Vector3 hit, float downwardSpeed, float radius)
        {
            if (!Contains(hit) || downwardSpeed <= 0 || radius <= 0) return false;

            float scale = Mathf.Clamp(Mathf.Sqrt(radius * downwardSpeed * 0.22f), 0.12f, 1.8f);
            AddImpact(hit, scale);
            return true;
        }

        void AddImpact(Vector3 hit, float scale)
        {
            if (ImpactCount == impacts.Length)
            {
                System.Array.Copy(impacts, 1, impacts, 0, impacts.Length - 1);
                --ImpactCount;
            }
            impacts[ImpactCount++] = new Vector4(hit.x, hit.z, 0, scale);
        }

        void Update() => AdvanceSplashes(Time.deltaTime);

        public void AdvanceSplashes(float seconds)
        {
            int retained = 0;
            for (int i = 0; i < ImpactCount; ++i)
            {
                var impact = impacts[i];
                impact.z += Mathf.Max(0, seconds);
                if (impact.z < 2f) impacts[retained++] = impact;
            }
            ImpactCount = retained;
            retained = 0;
            for (int i = 0; i < TrailCount; i++)
            {
                var data = trails[2 * i + 1];
                data.x += Mathf.Max(0, seconds);
                if (data.x >= (data.w > 0 ? 1.4f : 0.8f)) continue;
                trails[2 * retained] = trails[2 * i];
                trails[2 * retained + 1] = data;
                retained++;
            }
            TrailCount = retained;
        }

        internal bool Visible(Camera camera, Plane[] planes) =>
            camera.transform.position.y > Height && (camera.cullingMask & (1 << gameObject.layer)) != 0 &&
            Target && Target.enabled && !Target.forceRenderingOff && Target.sharedMaterial &&
            Target.sharedMaterial.FindPass("PSXWater") >= 0 && GeometryUtility.TestPlanesAABB(planes, Target.bounds);

        internal float MirrorDistance(Camera camera) => reflection == Resolution.Environment
            ? float.PositiveInfinity : Mathf.Sqrt(Target.bounds.SqrDistance(camera.transform.position));
    }
}
