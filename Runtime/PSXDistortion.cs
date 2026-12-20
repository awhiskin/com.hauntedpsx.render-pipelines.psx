using System.Collections.Generic;
using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    /// <summary>Registers a single-material quad or billboard system for local refraction.</summary>
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Renderer))]
    [AddComponentMenu("HauntedPS1/PSX Distortion")]
    public sealed class PSXDistortion : MonoBehaviour
    {
        internal static readonly List<PSXDistortion> Active = new List<PSXDistortion>();
        internal Renderer Target { get; private set; }
        ParticleSystem particles;

        void OnEnable()
        {
            Target = GetComponent<Renderer>();
            particles = GetComponent<ParticleSystem>();
            Active.Add(this);
        }

        void OnDisable() => Active.Remove(this);

        internal bool CanDraw(Camera camera, Plane[] planes)
        {
            return Target && Target.enabled && !Target.forceRenderingOff &&
                (camera.cullingMask & (1 << gameObject.layer)) != 0 &&
                (!particles || particles.particleCount > 0) &&
                GeometryUtility.TestPlanesAABB(planes, Target.bounds);
        }
    }
}
