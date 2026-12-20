using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("com.hauntedpsx.render-pipelines.psx.Lighting.Tests")]
#endif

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
        static readonly int Pixels = Shader.PropertyToID("_Pixels");
        MaterialPropertyBlock overrides;

        internal bool TryGetPass(out Material material, out int pass)
        {
            material = Target.sharedMaterial;
            pass = material ? material.FindPass("PSXDistortion") : -1;
            if (pass < 0)
                return false;

            if (Target.HasPropertyBlock())
            {
                // A per-material block takes precedence over the renderer-wide block.
                overrides ??= new MaterialPropertyBlock();
                Target.GetPropertyBlock(overrides, 0);
                if (overrides.isEmpty)
                    Target.GetPropertyBlock(overrides);
                if (overrides.HasFloat(Pixels))
                    return overrides.GetFloat(Pixels) != 0f;
            }
            return !material.HasProperty(Pixels) || material.GetFloat(Pixels) != 0f;
        }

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
