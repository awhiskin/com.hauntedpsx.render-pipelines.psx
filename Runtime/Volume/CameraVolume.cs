using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    [Serializable, VolumeComponentMenu("HauntedPS1/CameraVolume")]
    public class CameraVolume : VolumeComponent
    {
        [Serializable]
        public enum CameraAspectMode
        {
            FreeStretch = 0,
            FreeFitPixelPerfect,
            FreeCropPixelPerfect,
            FreeBleedPixelPerfect,
            LockedFitPixelPerfect,
            LockedFit,
            Native,
            Anamorphic
        };

        [Serializable]
        public sealed class CameraAspectModeParameter : VolumeParameter<CameraAspectMode>
        {
            public CameraAspectModeParameter(CameraAspectMode value, bool overrideState = false)
                : base(value, overrideState) {}
        }

        public enum Anisotropy
        {
            Off = 0,
            [InspectorName("2×")] X2 = 2,
            [InspectorName("4×")] X4 = 4,
            [InspectorName("8×")] X8 = 8,
            [InspectorName("16×")] X16 = 16
        }

        [Serializable]
        public sealed class AnisotropyParameter : VolumeParameter<Anisotropy>
        {
            public AnisotropyParameter(Anisotropy value, bool overrideState = false)
                : base(value, overrideState) {}
        }

        public BoolParameter isFrameLimitEnabled = new BoolParameter(false);
        public MinIntParameter frameLimit = new MinIntParameter(24, 1);
        public CameraAspectModeParameter aspectMode = new CameraAspectModeParameter(CameraAspectMode.FreeBleedPixelPerfect); 
        public ClampedIntParameter targetRasterizationResolutionWidth = new ClampedIntParameter(256, 1, 4096);
        public ClampedIntParameter targetRasterizationResolutionHeight = new ClampedIntParameter(224, 1, 4096);
        public BoolParameter bilinearMipmaps = new BoolParameter(false);
        public AnisotropyParameter anisotropicFiltering = new AnisotropyParameter(Anisotropy.X8);
        public ClampedFloatParameter mipBias = new ClampedFloatParameter(0.5f, -2f, 2f);
        public BoolParameter isDepthBufferEnabled = new BoolParameter(true);
        public BoolParameter isClearDepthAfterBackgroundEnabled = new BoolParameter(true);
        public BoolParameter isClearDepthBeforeUIEnabled = new BoolParameter(true);

        static CameraVolume s_Default = null;
        public static CameraVolume @default
        {
            get
            {
                if (s_Default == null)
                {
                    s_Default = ScriptableObject.CreateInstance<CameraVolume>();
                    s_Default.hideFlags = HideFlags.HideAndDontSave;
                }
                return s_Default;
            }
        }
    }
}