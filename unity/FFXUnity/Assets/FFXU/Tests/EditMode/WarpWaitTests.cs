// FFXU (lane B309, warp-settle): EditMode tests for WarpWait's room-shown and control-mode rules on plain snapshots.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Runtime;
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

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
                ready &= WarpWait.IsReady(s, 195, viewLevel, coverUp: false);
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.IsTrue(ready);
            Assert.AreEqual(0L, after - before, "WarpWait.IsReady must be allocation-free per frame");
        }
    }
}
