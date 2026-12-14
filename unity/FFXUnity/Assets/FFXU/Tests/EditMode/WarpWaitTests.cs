// FFXU (lane B309, warp-settle): EditMode tests for WarpWait's room-shown and control-mode rules on plain snapshots.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class WarpWaitTests
    {
        private static Snapshot MakeSnapshot(
            ushort map = 195,
            string level = "/map/bvyt/bvyt10/",
            bool mapChange = false,
            bool mapLoading = false,
            bool playerControl = false)
        {
            var s = new Snapshot();
            s.World.Map = map;
            s.World.Level = level;
            s.World.MapChange = mapChange;
            s.World.MapLoading = mapLoading;
            s.World.PlayerControl = playerControl;
            return s;
        }

        [Test]
        public void NullSnapshot_IsNotReady()
        {
            Assert.IsFalse(WarpWait.IsReady(null, 195, "/map/bvyt/bvyt10/", coverUp: false));
            Assert.IsFalse(WarpWait.IsReady(null, 195, "/map/bvyt/bvyt10/", coverUp: false, requireControl: true));
        }

        [Test]
        public void MapMismatch_IsNotReady()
        {
            var s = MakeSnapshot(map: 70, level: "/map/bsil/bsil03/", playerControl: true);
            Assert.IsFalse(WarpWait.IsReady(s, 195, "/map/bsil/bsil03/", coverUp: false));
            Assert.IsFalse(WarpWait.IsReady(s, 195, "/map/bsil/bsil03/", coverUp: false, requireControl: true));
        }

        [Test]
        public void MapChangeInFlight_IsNotReady()
        {
            var s = MakeSnapshot(map: 195, level: "/map/bvyt/bvyt10/", mapChange: true, playerControl: true);
            Assert.IsFalse(WarpWait.IsReady(s, 195, "/map/bvyt/bvyt10/", coverUp: false));
            Assert.IsFalse(WarpWait.IsReady(s, 195, "/map/bvyt/bvyt10/", coverUp: false, requireControl: true));
        }

        [Test]
        public void MapLoading_IsNotReady()
        {
            var s = MakeSnapshot(map: 195, level: "/map/bvyt/bvyt10/", mapLoading: true, playerControl: true);
            Assert.IsFalse(WarpWait.IsReady(s, 195, "/map/bvyt/bvyt10/", coverUp: false));
            Assert.IsFalse(WarpWait.IsReady(s, 195, "/map/bvyt/bvyt10/", coverUp: false, requireControl: true));
        }

        [Test]
        public void ViewNotLoaded_IsNotReady()
        {
            var s = MakeSnapshot(map: 134, level: "/map/znkd/znkd07/", playerControl: true);
            Assert.IsFalse(WarpWait.IsReady(s, 134, null, coverUp: false));
            Assert.IsFalse(WarpWait.IsReady(s, 134, "", coverUp: false));
            Assert.IsFalse(WarpWait.IsReady(s, 134, "/map/bsil/bsil03/", coverUp: false));

            // Empty world level must not match an empty view level.
            var emptyLevel = MakeSnapshot(map: 134, level: "", playerControl: true);
            Assert.IsFalse(WarpWait.IsReady(emptyLevel, 134, "", coverUp: false));
        }

        [Test]
        public void CoverUp_IsNotReady()
        {
            var s = MakeSnapshot(map: 134, level: "/map/znkd/znkd07/", playerControl: true);
            Assert.IsFalse(WarpWait.IsReady(s, 134, "/map/znkd/znkd07/", coverUp: true));
            Assert.IsFalse(WarpWait.IsReady(s, 134, "/map/znkd/znkd07/", coverUp: true, requireControl: true));
        }

        [Test]
        public void ControlOffWithRoomShown_IsReadyInDefaultMode()
        {
            var znkd07 = MakeSnapshot(map: 134, level: "/map/znkd/znkd07/", playerControl: false);
            var bvyt10 = MakeSnapshot(map: 195, level: "/map/bvyt/bvyt10/", playerControl: false);

            Assert.IsTrue(WarpWait.IsReady(znkd07, 134, "/map/znkd/znkd07/", coverUp: false));
            Assert.IsTrue(WarpWait.IsReady(bvyt10, 195, "/map/bvyt/bvyt10/", coverUp: false));
        }

        [Test]
        public void ControlMode_RequiresPlayerControl()
        {
            var noControl = MakeSnapshot(map: 307, level: "/map/nagi/nagi07/", playerControl: false);
            var withControl = MakeSnapshot(map: 307, level: "/map/nagi/nagi07/", playerControl: true);

            Assert.IsFalse(WarpWait.IsReady(noControl, 307, "/map/nagi/nagi07/", coverUp: false, requireControl: true));
            Assert.IsTrue(WarpWait.IsReady(withControl, 307, "/map/nagi/nagi07/", coverUp: false, requireControl: true));
            Assert.IsTrue(WarpWait.IsReady(withControl, 307, "/map/nagi/nagi07/", coverUp: false, requireControl: false));
        }

        [Test]
        public void IsReady_AllocatesZeroBytesPerFrame()
        {
            var s = MakeSnapshot(map: 195, level: "/map/bvyt/bvyt10/", playerControl: false);
            const string viewLevel = "/map/bvyt/bvyt10/";
            // Warm up JIT.
            bool ready = WarpWait.IsReady(s, 195, viewLevel, coverUp: false);
            Assert.IsTrue(ready);

            // B309 review: GC.GetAllocatedBytesForCurrentThread reads 0 for everything in this runner (the zero proved
            // nothing); the shared counter picks the source that counts, and AllocationCounter_SeesAnAllocation proves it
            if (AllocCounter.TotalBytes() < 0) Assert.Ignore(AllocCounter.NotMeasurable);
            long allocated = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 1000; i++)
                    ready &= WarpWait.IsReady(s, 195, viewLevel, coverUp: false);
                return AllocCounter.Since(before);
            });

            Assert.IsTrue(ready);
            Assert.AreEqual(0L, allocated, "WarpWait.IsReady must be allocation-free per frame");
        }

        // B309 review: the counter must really count here, or the zero above proves nothing.
        [Test]
        public void AllocationCounter_SeesAnAllocation()
        {
            long before = AllocCounter.TotalBytes();
            if (before < 0) Assert.Ignore(AllocCounter.NotMeasurable);
            var planted = new byte[65536];
            long allocated = AllocCounter.Since(before);
            GC.KeepAlive(planted);
            Assert.GreaterOrEqual(allocated, 65536L, "the allocation counter must see a planted 64 KB array");
        }

        // B309 review: look-only waits keep waiting for control where the room gives it (the old behaviour), and go on
        // without it only after the room has been shown for the grace (rooms that open in a cutscene).
        [Test]
        public void ControlOrGrace_ControlPassesAtOnce()
        {
            var gate = new WarpWait.ControlOrGrace(5.0);
            Assert.IsTrue(gate.Step(shown: true, control: true, now: 10.0));
        }

        [Test]
        public void ControlOrGrace_NoControlWaitsTheGraceWhileShown()
        {
            var gate = new WarpWait.ControlOrGrace(5.0);
            Assert.IsFalse(gate.Step(shown: true, control: false, now: 10.0));
            Assert.IsFalse(gate.Step(shown: true, control: false, now: 14.9));
            Assert.IsTrue(gate.Step(shown: true, control: false, now: 15.0));
        }

        [Test]
        public void ControlOrGrace_NotShownNeverPassesAndRestartsTheClock()
        {
            var gate = new WarpWait.ControlOrGrace(5.0);
            Assert.IsFalse(gate.Step(shown: false, control: true, now: 0.0));
            Assert.IsFalse(gate.Step(shown: true, control: false, now: 1.0));
            Assert.IsFalse(gate.Step(shown: false, control: false, now: 4.0)); // a fade or reload: the clock starts again
            Assert.IsFalse(gate.Step(shown: true, control: false, now: 5.0));
            Assert.IsFalse(gate.Step(shown: true, control: false, now: 9.9));
            Assert.IsTrue(gate.Step(shown: true, control: false, now: 10.0));
        }

        [Test]
        public void ControlOrGrace_ResetStartsAgain()
        {
            var gate = new WarpWait.ControlOrGrace(5.0);
            Assert.IsFalse(gate.Step(shown: true, control: false, now: 0.0));
            gate.Reset();
            Assert.IsFalse(gate.Step(shown: true, control: false, now: 6.0));
            Assert.IsTrue(gate.Step(shown: true, control: false, now: 11.0));
        }

        [Test]
        public void ControlOrGrace_StepAllocatesNothing()
        {
            var gate = new WarpWait.ControlOrGrace(5.0);
            // warm every branch; the counter may also see another thread's bytes, so the best of three tries counts
            gate.Step(shown: false, control: false, now: 0.0);
            gate.Step(shown: true, control: true, now: 0.0);
            gate.Step(shown: true, control: false, now: 0.0);
            if (AllocCounter.TotalBytes() < 0) Assert.Ignore(AllocCounter.NotMeasurable);
            long best = Allocations.LeastBytes(() =>
            {
                    long before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 1000; i++) gate.Step(shown: (i % 7) != 0, control: (i & 1) == 0, now: i * 0.016);
                return AllocCounter.Since(before);
            });
            Assert.AreEqual(0L, best);
        }
    }
}
