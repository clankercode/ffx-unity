// FFXU (lane B494, watermark-font-prewarm): the boss-bars self-test's hitch line reads the frame-time recorders of the
// frame they describe. The recorders report a few frames late, which had put a first frame's work on "the 4th frame".
using System.Collections.Generic;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public class BossBarsHitchLineTests
    {
        [Test]
        public void RecorderLagIsTheRowOfThePlantedHoldAndTheRowsMoveByIt()
        {
            // The capture's first frame holds the main thread for 60 ms: its row shows at least that much work, 2 late.
            var work = new List<double> { 5, 6, 67.5, 6, 7 };
            Assert.That(BossBarsHitchLine.RecorderLag(work), Is.EqualTo(2));
            Assert.That(BossBarsHitchLine.ShiftedRows(work, 2), Is.EqualTo(new double[] { 67.5, 6, 7, -1, -1 }),
                "row i then holds frame i's work; the last rows are not in yet");

            // A slower frame among the first 16 that is shorter than the hold does not pass for the hold; only rows at
            // least the hold long are candidates, and the longest of them wins should a frame outrun the hold.
            Assert.That(BossBarsHitchLine.RecorderLag(new List<double> { 5, 6, 7, 61, 5, 59.9, 6 }), Is.EqualTo(3));
            Assert.That(BossBarsHitchLine.RecorderLag(new List<double> { 5, 6, 7, 61, 5, 74, 6 }), Is.EqualTo(5));
            Assert.That(BossBarsHitchLine.RecorderLag(new List<double> { 5, 6, 7, 59.9 }), Is.EqualTo(-1), "no hold seen");
            Assert.That(BossBarsHitchLine.RecorderLag(new List<double>()), Is.EqualTo(-1));

            // Unmeasured: the rows are read as they are.
            List<double> unmeasured = new List<double> { 5, 6, 7 };
            Assert.That(BossBarsHitchLine.ShiftedRows(unmeasured, -1), Is.SameAs(unmeasured));
            Assert.That(work, Is.EqualTo(new double[] { 5, 6, 67.5, 6, 7 }), "shifting copies; the capture keeps its rows");
        }
    }
}
