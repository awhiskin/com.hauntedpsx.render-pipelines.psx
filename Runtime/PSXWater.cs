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

        [Header("Classic water displacement (metres)")]
        [Range(0, .35f)] public float swellHeight;
        [Range(0, .2f)] public float impactHeight;
        // xz origin, moving front radius and signed crest height, in metres.
        internal readonly Vector4[] pulses = new Vector4[16];
        int pulseCount;
        bool pulsesDirty = true;
        float lastImpactHeight;
        internal int PreparePulses()
        {
            if (impactHeight <= 0) return 0;
            if (!pulsesDirty && lastImpactHeight == impactHeight) return pulseCount;
            pulseCount = 0;
            pulsesDirty = false;
            lastImpactHeight = impactHeight;
            // Large plumes have a reserved budget independent of rapid fire.
            for (int i = 0; i < ImpactCount; i++)
            {
                var h = impacts[i];
                float size = Mathf.Abs(h.w), age = h.z;
                float radius = .22f * size + age * (1.6f + size);
                float strength = Mathf.Min(1, size * .36f) * Mathf.Min(1, age * 9) * (1 - age * .5f);
                pulses[pulseCount++] = new Vector4(h.x, h.y, radius, impactHeight * strength);
            }
            for (int i = TrailCount - 1; i >= 0 && pulseCount < pulses.Length; i--)
            {
                var data = trails[2 * i + 1];
                if (data.w <= 0) continue;
                var origin = trails[2 * i];
                float radius = .82f * (data.y + data.x * 2.2f);
                float strength = .23f * data.z * Mathf.Min(1, data.x * 12) * (1 - data.x / 1.4f);
                pulses[pulseCount++] = new Vector4(origin.x, origin.y, radius, impactHeight * strength);
            }
            return pulseCount;
        }

        float RippleOffset(Vector3 p)
        {
            float offset = 0;
            int count = PreparePulses();
            for (int i = 0; i < count; i++)
            {
                var h = pulses[i];
                float x = p.x - h.x, z = p.z - h.y;
                float q = (Mathf.Sqrt(x * x + z * z) - h.z) / 1.65f;
                float e = 1 - q * q;
                if (e > 0) offset += h.w * e * e * (1 - 6 * q * q);
            }
            return Mathf.Clamp(offset, -impactHeight, impactHeight);
        }

        // Angular wave vector in radians/metre, angular speed, and fraction of total amplitude.
        internal static readonly Vector4 SwellA = new(.22f, .54f, -1.22f, .56f);
        internal static readonly Vector4 SwellB = new(-.77f, .36f, -1.65f, .29f);
        internal static readonly Vector4 SwellC = new(.41f, -.12f, -.88f, .15f);
        internal bool UsesDepthBlend => Target && Target.sharedMaterial &&
            Target.sharedMaterial.GetTag("WaterOptics", false) == "DepthBlend";
        internal float Amplitude => swellHeight > 0 && UsesDepthBlend ? swellHeight : 0;
        internal float WaveTime => Application.isPlaying ? Time.timeSinceLevelLoad : Time.realtimeSinceStartup;

        static float Offset(Vector3 p, float time, Vector4 k) =>
            k.w * Mathf.Sin(p.x * k.x + p.z * k.y + time * k.z);

        float Sample(Vector3 p, float t, float amplitude)
        {
            if (amplitude <= 0) return Height;
            float swell = Offset(p, t, SwellA) + Offset(p, t, SwellB) + Offset(p, t, SwellC);
            return Height + amplitude * swell + RippleOffset(p);
        }

        /// <summary>Water height in world space at the supplied XZ, including active impacts.</summary>
        public float HeightAt(Vector3 p) => swellHeight > 0 ? Sample(p, WaveTime, Amplitude) : Height;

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

        // Optional bank pairs in local Z, sampled uniformly across the mesh's local X span.
        [HideInInspector] public Vector2[] channelBanks;

        internal bool Contains(Vector3 hit)
        {
            if (!isActiveAndEnabled || !Target || !Target.enabled) return false;
            hit.y = Height;
            var p = transform.InverseTransformPoint(hit);
            var bounds = Target.localBounds;
            if (p.x < bounds.min.x || p.x > bounds.max.x || p.z < bounds.min.z || p.z > bounds.max.z)
                return false;
            var banks = BanksAt(bounds, p.x);
            return p.z >= banks.x && p.z <= banks.y;
        }

        Vector2 BanksAt(Bounds bounds, float x)
        {
            if (channelBanks == null || channelBanks.Length < 2) return new Vector2(bounds.min.z, bounds.max.z);
            float column = Mathf.InverseLerp(bounds.min.x, bounds.max.x, x) * (channelBanks.Length - 1);
            int left = Mathf.Min((int)column, channelBanks.Length - 2);
            return Vector2.Lerp(channelBanks[left], channelBanks[left + 1], column - left);
        }

        internal void Trail(Vector3 from, Vector3 to, float radius, float strength, Stamp stamp)
        {
            pulsesDirty = true;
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
            pulsesDirty = true;
            ImpactCount = TrailCount = 0;
        }

        public static bool IsSubmerged(Vector3 point)
        {
            foreach (var pool in Active)
                if (point.y < pool.HeightAt(point) && pool.Contains(point)) return true;
            return false;
        }

        bool Crosses(Vector3 from, Vector3 to, out Vector3 hit, bool entryOnly = false)
        {
            hit = default;
            float amplitude = Amplitude;
            if (amplitude > 0)
            {
                if (Mathf.Min(from.y, to.y) > Height + amplitude + impactHeight ||
                    Mathf.Max(from.y, to.y) < Height - amplitude - impactHeight) return false;
                float time = WaveTime;
                // A near-horizontal trace can cross a crest even with both ends dry.
                var span = to - from;
                int steps = Mathf.Max(1, Mathf.CeilToInt(new Vector2(span.x, span.z).magnitude * 2));
                float Gap(float u)
                {
                    var p = from + span * u;
                    return p.y - Sample(p, time, amplitude);
                }
                float prev = Gap(0);
                for (int i = 1; i <= steps; i++)
                {
                    float hi = (float)i / steps, next = Gap(hi);
                    bool down = prev > 0 && next <= 0;
                    if (down || (!entryOnly && prev < 0 && next >= 0))
                    {
                        float lo = (float)(i - 1) / steps;
                        for (int j = 0; j < 16; j++)
                        {
                            float mid = (lo + hi) * .5f;
                            if (down ? Gap(mid) > 0 : Gap(mid) < 0) lo = mid;
                            else hi = mid;
                        }
                        hit = from + span * hi;
                        hit.y = Sample(hit, time, amplitude);
                        if (Contains(hit)) return true;
                    }
                    prev = next;
                }
                return false;
            }
            float height = Height;
            // Include the end but not the start so adjacent steps share a single hit.
            if (from.y == to.y || (entryOnly && from.y < to.y)) return false;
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
            bool found = false;
            foreach (var pool in Active)
            {
                if (!pool.Crosses(from, to, out var hit, entryOnly: true)) continue;
                if (found && (hit - from).sqrMagnitude >= (point - from).sqrMagnitude) continue;
                point = hit;
                found = true;
            }
            return found;
        }

        /// <summary>Spray and rings where a resolved flight segment crosses water, in either direction.</summary>
        public static void TraceSplash(Vector3 from, Vector3 to, float radius)
        {
            if (Active.Count == 0 || radius <= 0) return;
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
                if (Mathf.Abs(center.y - pool.Height) >= radius + pool.Amplitude + pool.impactHeight || !pool.Target || !pool.Target.enabled) continue;
                var local = pool.transform.InverseTransformPoint(center);
                var bounds = pool.Target.localBounds;
                local.x = Mathf.Clamp(local.x, bounds.min.x, bounds.max.x);
                var banks = pool.BanksAt(bounds, local.x);
                local.z = Mathf.Clamp(local.z, banks.x, banks.y);
                var hit = pool.transform.TransformPoint(local);
                hit.y = pool.HeightAt(hit);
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
                // Already clamped in local space. A second transform can round a bank hit outside.
                pool.AddImpact(hit, -Mathf.Clamp(reach, 0.12f, 10f));
                pool.Trail(hit, hit, Mathf.Min(reach, 4f), reach / radius, Stamp.Ring);
                overlap = Mathf.Max(overlap, reach / radius);
            }
            return overlap;
        }

        /// <summary>Emit at a known surface hit, e.g. from a projectile trace.</summary>
        public bool TrySplash(Vector3 hit, float downwardSpeed, float radius)
        {
            if (!Contains(hit) || downwardSpeed <= 0 || radius <= 0) return false;

            float scale = Mathf.Clamp(Mathf.Sqrt(radius * downwardSpeed * 0.22f), 0.12f, 1.8f);
            AddImpact(hit, scale);
            return true;
        }

        void AddImpact(Vector3 hit, float scale)
        {
            pulsesDirty = true;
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
            pulsesDirty = true;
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
            camera.transform.position.y > HeightAt(camera.transform.position) && (camera.cullingMask & (1 << gameObject.layer)) != 0 &&
            Target && Target.enabled && !Target.forceRenderingOff && Target.sharedMaterial &&
            Target.sharedMaterial.FindPass("PSXWater") >= 0 && GeometryUtility.TestPlanesAABB(planes, Target.bounds);

        internal float MirrorDistance(Camera camera) => reflection == Resolution.Environment
            ? float.PositiveInfinity : Mathf.Sqrt(Target.bounds.SqrDistance(camera.transform.position));
    }
}
