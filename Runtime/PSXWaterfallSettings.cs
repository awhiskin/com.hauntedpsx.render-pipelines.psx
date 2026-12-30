using UnityEngine;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    /// <summary>Per-renderer overrides for a Classic Waterfall sharing a material.</summary>
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(MeshRenderer))]
    [AddComponentMenu("HauntedPS1/PSX Waterfall Settings")]
    public sealed class PSXWaterfallSettings : MonoBehaviour
    {
        [Tooltip("Sheet scroll relative to free fall. Zero freezes just the sheet.")]
        [Range(0, 2)] public float speed = .56f;
        [Tooltip("Whitewater bursts at the foot of the sheet.")]
        [Range(0, 2)] public float splash = 1;
        [Tooltip("Slow haze rising above the landing.")]
        [Range(0, 2)] public float mist = 1;

        static readonly int Controls = Shader.PropertyToID("_FallOverrides");
        MeshRenderer target;
        MaterialPropertyBlock properties;
        Vector4 applied;

        Vector4 Values => new Vector4(speed, splash, mist, 1);

        void OnEnable()
        {
            target = GetComponent<MeshRenderer>();
            properties ??= new MaterialPropertyBlock();
            Apply(Values);
        }

        void Update()
        {
            if (!Values.Equals(applied)) Apply(Values);
        }

        void OnDisable()
        {
            if (target) Apply(Vector4.zero);
        }

        void Apply(Vector4 values)
        {
            target.GetPropertyBlock(properties);
            properties.SetVector(Controls, values);
            target.SetPropertyBlock(properties);
            applied = values;
        }
    }
}
