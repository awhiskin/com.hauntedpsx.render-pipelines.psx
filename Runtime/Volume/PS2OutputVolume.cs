using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HauntedPSX.RenderPipelines.PSX.Runtime
{
    [Serializable, VolumeComponentMenu("HauntedPS1/PS2 Output")]
    public sealed class PS2OutputVolume : VolumeComponent
    {
        public enum ReadMode { Field, Frame }
        public enum Timing { NTSC, PAL, HoldEven, HoldOdd }

        [Serializable]
        public sealed class ReadParameter : VolumeParameter<ReadMode>
        {
            public ReadParameter(ReadMode value) : base(value) {}
        }

        [Serializable]
        public sealed class TimingParameter : VolumeParameter<Timing>
        {
            public TimingParameter(Timing value) : base(value) {}
        }

        [Tooltip("Present the final framebuffer, including UI drawn into it.")]
        public BoolParameter isEnabled = new BoolParameter(false);

        [Tooltip("Use interlaced GS readout with bob reconstruction for a progressive display.")]
        public BoolParameter interlaced = new BoolParameter(true);

        [Tooltip("SMODE2.FFMD. Field reads alternating rows of a full-height buffer (448). Frame reads every row of a field-height buffer (224). Set height in Camera Volume.")]
        public ReadParameter readMode = new ReadParameter(ReadMode.Field);

        [Tooltip("Sample the field clock at 59.94 or 50 Hz, or hold a parity for inspection. Unity presents at most one field per rendered frame.")]
        public TimingParameter fieldTiming = new TimingParameter(Timing.NTSC);

        [Tooltip("Blend two display circuits reading the same buffer one row apart, as in PS2SDK libgraph. Also available in progressive mode.")]
        public BoolParameter mergeCircuits = new BoolParameter(true);

        [Tooltip("PMODE.ALP weight of the first circuit. 112 (0x70) matches PS2SDK. 255 selects only the current row, 0 only the next.")]
        public ClampedIntParameter circuitAlpha = new ClampedIntParameter(0x70, 0, 255);

        [Header("Optional display processing")]
        [Tooltip("Smooth point scaling toward bilinear interpolation on the host display.")]
        public ClampedFloatParameter upscaleSmoothing = new ClampedFloatParameter(0f, 0f, 1f);
        public ClampedFloatParameter horizontalSoftness = new ClampedFloatParameter(0f, 0f, 1f);
        public ClampedFloatParameter colourBleed = new ClampedFloatParameter(0f, 0f, 1f);

        public static int FieldParity(Timing timing, double seconds)
        {
            if (timing == Timing.HoldEven) return 0;
            if (timing == Timing.HoldOdd) return 1;
            double frequency = timing == Timing.PAL ? 50.0 : 60000.0 / 1001.0;
            return (int)((long)(seconds * frequency) & 1L);
        }
    }
}
