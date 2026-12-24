using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    public partial class PSXRenderPipeline
    {
        Material gradingMaterial;
        static readonly int GradeSource = Shader.PropertyToID("_PSXGradeSource");
        static readonly int GradeBalance = Shader.PropertyToID("_PSXGradeBalance");
        static readonly int GradeAdjust = Shader.PropertyToID("_PSXGradeAdjust");
        static readonly int GradeLift = Shader.PropertyToID("_PSXGradeLift");
        static readonly int GradeGamma = Shader.PropertyToID("_PSXGradeGamma");
        static readonly int GradeGain = Shader.PropertyToID("_PSXGradeGain");
        static readonly int GradeLut = Shader.PropertyToID("_PSXGradeLut");
        static readonly int GradeLutSize = Shader.PropertyToID("_PSXGradeLutSize");

        bool ColorGradingIsEnabled()
        {
            var grade = VolumeManager.instance.stack.GetComponent<PSXColorGradingVolume>();
            return gradingMaterial && grade && grade.isEnabled.value;
        }

        // Copy only the active viewport of the camera's potentially oversized RTHandle.
        static void CopySceneColor(CommandBuffer cmd, RTHandle color, int id, int width, int height)
        {
            cmd.GetTemporaryRT(id, width, height, 0, FilterMode.Point, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            cmd.CopyTexture(color.rt, 0, 0, 0, 0, width, height, id, 0, 0, 0, 0);
        }

        void DrawColorGrading(CommandBuffer cmd, RTHandle color, RTHandle depth, int width, int height)
        {
            var grade = VolumeManager.instance.stack.GetComponent<PSXColorGradingVolume>();

            cmd.BeginSample("PSX Colour Grading");
            CopySceneColor(cmd, color, GradeSource, width, height);
            float warmth = grade.temperature.value * 0.005f;
            float tint = grade.tint.value * 0.005f;
            cmd.SetGlobalVector(GradeBalance, new Vector4(warmth + tint * 0.5f, -tint, -warmth + tint * 0.5f, grade.exposure.value));
            cmd.SetGlobalVector(GradeAdjust, new Vector4(grade.contrast.value * 0.01f, 1f + grade.saturation.value * 0.01f, 0, 0));
            cmd.SetGlobalVector(GradeLift, grade.lift.value);
            cmd.SetGlobalVector(GradeGamma, grade.gamma.value);
            cmd.SetGlobalVector(GradeGain, grade.gain.value);

            var lut = grade.lut.value;
            bool valid = lut && lut.dimension == TextureDimension.Tex2D && lut.height > 1 && lut.width == lut.height * lut.height;
            cmd.SetGlobalTexture(GradeLut, valid ? lut : Texture2D.blackTexture);
            cmd.SetGlobalVector(GradeLutSize, valid
                ? new Vector4(1f / lut.width, 1f / lut.height, lut.height - 1, grade.lutStrength.value)
                : Vector4.zero);
            bool bloom = PushDeferredBloom(cmd);
            BindRasterTarget(cmd, color, depth);
            cmd.DrawMesh(fullscreenMesh, Matrix4x4.identity, gradingMaterial, 0, bloom ? 1 : 0);
            ReleaseDeferredBloom(cmd);
            cmd.ReleaseTemporaryRT(GradeSource);
            cmd.EndSample("PSX Colour Grading");
        }
    }
}
