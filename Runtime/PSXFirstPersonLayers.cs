using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    /// <summary>
    /// Keeps held guns and hands from poking into walls. The chosen layers still draw with the world, so they share its
    /// lighting, multisampling, bloom and grading, but in a slice of the depth range reserved in front of everything else.
    /// </summary>
    [RequireComponent(typeof(Camera)), DisallowMultipleComponent]
    [AddComponentMenu("HauntedPS1/PSX First Person Layers")]
    public sealed class PSXFirstPersonLayers : MonoBehaviour
    {
        public LayerMask layers;
        [Tooltip("Held objects are cut off nearer than this, in metres. It can be much closer than the camera's own near plane.")]
        [Min(0.001f)] public float nearClip = 0.1f;
        [Tooltip("Held objects are cut off further than this, in metres.")]
        [Min(0.01f)] public float farClip = 10f;

        internal float Near => Mathf.Max(0.001f, nearClip);
        internal float Far => Mathf.Max(Near + 0.01f, farClip);

        /// <summary>Share of the depth range set aside. World geometry only reaches it within about 1.1 near-plane distances.</summary>
        internal const float Slice = 0.1f;

        internal static int For(Camera camera)
        {
            return camera.cameraType == CameraType.Game && !camera.orthographic && !PSXCamera.IsOverlay(camera)
                && camera.TryGetComponent<PSXFirstPersonLayers>(out var option) && option.isActiveAndEnabled
                ? option.layers.value & camera.cullingMask : 0;
        }

        /// <summary>The camera's lens with its own clip planes, squeezed into the nearest slice of the depth range.</summary>
        internal Matrix4x4 Squeeze(Matrix4x4 projection)
        {
            float near = Near, far = Far;
            projection.SetRow(2, new Vector4(0f, 0f, -(far + near) / (far - near), -2f * far * near / (far - near)));
            // Projection matrices use OpenGL's -1 to 1 depth here on every platform, so near is -w.
            projection.SetRow(2, projection.GetRow(2) * Slice - projection.GetRow(3) * (1f - Slice));
            return projection;
        }
    }

    public partial class PSXRenderPipeline
    {
        static void BeginFirstPerson(CommandBuffer cmd, Camera camera)
        {
            camera.TryGetComponent<PSXFirstPersonLayers>(out var option);
            cmd.SetViewProjectionMatrices(camera.worldToCameraMatrix, option.Squeeze(camera.projectionMatrix));
        }

        static void EndFirstPerson(CommandBuffer cmd, Camera camera)
        {
            cmd.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
        }

        static void PushFirstPerson(ScriptableRenderContext context, Camera camera, bool begin)
        {
            var cmd = CommandBufferPool.Get("PSX First Person");
            if (begin) BeginFirstPerson(cmd, camera);
            else EndFirstPerson(cmd, camera);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
    }
}
