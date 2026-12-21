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

        // xyz = impact centre (XZ) and age in seconds, w = impact scale.
        // Keep the capacity in sync with PSXWater.shader.
        internal readonly Vector4[] impacts = new Vector4[8];
        internal int ImpactCount { get; private set; }

        // Localised textured stamps use their own budget, independent of large impact rings.
        // Each pair is a swept XZ segment followed by age, radius, strength and a ring flag.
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

        internal void Trail(Vector3 from, Vector3 to, float radius, float strength, bool ring)
        {
            if (TrailCount * 2 == trails.Length)
            {
                System.Array.Copy(trails, 2, trails, 0, trails.Length - 2);
                --TrailCount;
            }
            int index = 2 * TrailCount++;
            trails[index] = new Vector4(from.x, from.z, to.x, to.z);
            trails[index + 1] = new Vector4(0, radius, strength, ring ? 1 : 0);
        }

        void OnDisable()
        {
            Active.Remove(this);
            ImpactCount = TrailCount = 0;
        }

        /// <summary>Emit at a known surface hit, e.g. from a projectile trace. Assumes a rectangular plane.</summary>
        public bool TrySplash(Vector3 hit, float downwardSpeed, float radius)
        {
            if (!Contains(hit) || downwardSpeed <= 0 || radius <= 0) return false;

            if (ImpactCount == impacts.Length)
            {
                System.Array.Copy(impacts, 1, impacts, 0, impacts.Length - 1);
                --ImpactCount;
            }
            float scale = Mathf.Clamp(Mathf.Sqrt(radius * downwardSpeed * 0.22f), 0.12f, 1.8f);
            impacts[ImpactCount++] = new Vector4(hit.x, hit.z, 0, scale);
            return true;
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
