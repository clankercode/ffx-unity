// FFXU (lane B479 review): the room-entry census's spike metric.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime.SelfTests;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class RoomEntryCensusTests
    {
        private const int Cells = 4;

        // one row per drawn frame; every cell of a row has the given luma (plus the whole-view slot)
        private static List<float[]> Frames(params float[] luma)
        {
            var rows = new List<float[]>(luma.Length);
            foreach (float l in luma)
            {
                var r = new float[Cells + 1];
                for (int k = 0; k <= Cells; k++) r[k] = l;
                rows.Add(r);
            }
            return rows;
        }

        private static int SpikeFrames(List<float[]> rows, int shownAt = 0) =>
            RoomEntryCensus.Spikes(rows, shownAt, RoomEntryCensus.SpikeStep, Cells).frames;

        [Test]
        public void OneDrawnFrameOffIsASpike()
        {
            Assert.AreEqual(1, SpikeFrames(Frames(20, 20, 200, 20, 20)), "bright for a frame");
            Assert.AreEqual(1, SpikeFrames(Frames(80, 80, 0, 80, 80)), "dark for a frame");
        }

        [Test]
        public void OneCaptureHeldForTwoDrawnFramesIsASpike()
        {
            // B479 review: at 60 fps a capture drawn without a blend is on screen for two frames, so one bad capture
            // is a two-frame plateau. Each of its frames equals one neighbour, and the one-frame rule saw nothing.
            var (frames, max) = RoomEntryCensus.Spikes(Frames(20, 20, 200, 200, 20, 20), 0, RoomEntryCensus.SpikeStep, Cells);
            Assert.AreEqual(2, frames, "both frames of the held bad capture");
            Assert.AreEqual(180f, max, 1e-3f);
        }

        [Test]
        public void FadesStepsAndHeldStairsAreNoSpikes()
        {
            Assert.AreEqual(0, SpikeFrames(Frames(0, 20, 40, 60, 80, 100)), "a fade at 60 Hz");
            Assert.AreEqual(0, SpikeFrames(Frames(0, 0, 30, 30, 60, 60, 90, 90)), "a fade at 30 Hz, each step held");
            Assert.AreEqual(0, SpikeFrames(Frames(20, 20, 200, 200, 200, 200)), "a cut that stays");
            Assert.AreEqual(0, SpikeFrames(Frames(20, 20, 26, 26, 20, 20)), "under the step");
        }

        [Test]
        public void FramesBeforeTheRoomIsShownAreNotCounted()
        {
            Assert.AreEqual(0, SpikeFrames(Frames(20, 200, 20, 20, 20), shownAt: 2), "the flash is before the room shows");
        }
    }
}
