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

        // The HUD places a watermark in LateUpdate and the capture samples its rows just before that, so the frame the
        // word was placed on is the row before the first that shows it, and that frame's gap and its bytes are sampled
        // in the row after its work: a frame's three numbers come from two rows.
        [Test]
        public void APlacedFramesGapAndBytesComeFromTheRowAfterItsWork()
        {
            var work = new List<double> { 5, 20.4, 6.4 };
            var gap = new List<double> { 6, 6.2, 21.2, 6.3 };
            var bytes = new List<double> { 1120, 1120, 143080, 1600 };
            string line = BossBarsHitchLine.PlacedFrames(work, gap, bytes, placedAt: 1, count: 3);
            Assert.That(line, Is.EqualTo("+0 work 20.4 gap 21.2 alloc 143080; +1 work 6.4 gap 6.3 alloc 1600; +2 work n/a gap n/a alloc n/a"));
            Assert.That(BossBarsHitchLine.PlacedFrames(work, gap, bytes, placedAt: 0, count: 1), Is.EqualTo("+0 work 5.0 gap 6.2 alloc 1120"));
        }
    }
}
