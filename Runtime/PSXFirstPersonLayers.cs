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
        [Tooltip("Vertical angle that held objects are seen with. A narrow one makes them look flatter and less stretched. 0 is the camera's own.")]
        [Range(0f, 120f)] public float fieldOfView;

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

        /// <summary>How much larger held objects are drawn than by the camera's own lens.</summary>
        static float Magnified(float fieldOfView, Matrix4x4 projection) =>
            fieldOfView > 0f ? 1f / (Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad) * projection.m11) : 1f;

        /// <summary>Where something in the world has to be to appear at the same place on screen, and as far away, as a held object that's here.</summary>
        public Vector3 InWorld(Vector3 held)
        {
            var camera = GetComponent<Camera>();
            Vector3 seen = camera.worldToCameraMatrix.MultiplyPoint3x4(held);
            float larger = Magnified(fieldOfView, camera.projectionMatrix);
            return camera.cameraToWorldMatrix.MultiplyPoint3x4(new Vector3(seen.x * larger, seen.y * larger, seen.z));
        }

        /// <summary>The camera's lens with its own angle and clip planes, squeezed into the nearest slice of the depth range.</summary>
        internal Matrix4x4 Squeeze(Matrix4x4 projection)
        {
            float near = Near, far = Far, larger = Magnified(fieldOfView, projection);
            projection.m00 *= larger;
            projection.m11 *= larger;
            projection.SetRow(2, new Vector4(0f, 0f, -(far + near) / (far - near), -2f * far * near / (far - near)));
            // Projection matrices use OpenGL's -1 to 1 depth here on every platform, so near is -w.
            projection.SetRow(2, projection.GetRow(2) * Slice - projection.GetRow(3) * (1f - Slice));
            return projection;
        }
    }

    public partial class PSXRenderPipeline
    {
        static readonly int FirstPersonPass = Shader.PropertyToID("_PSXFirstPersonPass");

        static void BeginFirstPerson(CommandBuffer cmd, Camera camera)
        {
            camera.TryGetComponent<PSXFirstPersonLayers>(out var option);
            cmd.SetGlobalFloat(FirstPersonPass, 1f);
            cmd.SetViewProjectionMatrices(camera.worldToCameraMatrix, option.Squeeze(camera.projectionMatrix));
            if (s_HeldLights != null) cmd.SetGlobalVectorArray(PSXShaderIDs._AdditionalLightsPosition, s_HeldLights);
        }

        static void EndFirstPerson(CommandBuffer cmd, Camera camera)
        {
            cmd.SetGlobalFloat(FirstPersonPass, 0f);
            cmd.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
            if (s_WorldLights != null) cmd.SetGlobalVectorArray(PSXShaderIDs._AdditionalLightsPosition, s_WorldLights);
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
