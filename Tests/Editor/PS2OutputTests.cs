using HauntedPSX.RenderPipelines.PSX.Runtime;
using NUnit.Framework;
using Timing = HauntedPSX.RenderPipelines.PSX.Runtime.PS2OutputVolume.Timing;

namespace HauntedPSX.RenderPipelines.PSX.Tests
{
    public class PS2OutputTests
    {
        [Test]
        public void FieldClockTracksVideoTimeAcrossRepeatedAndSkippedPresents()
        {
            // 16.67 ms is past a 60 Hz tick but still before the first NTSC field boundary.
            Assert.AreEqual(0, PS2OutputVolume.FieldParity(Timing.NTSC, 0.01667));
            Assert.AreEqual(1, PS2OutputVolume.FieldParity(Timing.NTSC, 0.017));
            Assert.AreEqual(0, PS2OutputVolume.FieldParity(Timing.PAL, 0.017));
            Assert.AreEqual(1, PS2OutputVolume.FieldParity(Timing.PAL, 0.021));
            Assert.AreEqual(1, PS2OutputVolume.FieldParity(Timing.PAL, 0.061));
            Assert.AreEqual(0, PS2OutputVolume.FieldParity(Timing.HoldEven, 0.021));
            Assert.AreEqual(1, PS2OutputVolume.FieldParity(Timing.HoldOdd, 0.0));
        }
    }
}
