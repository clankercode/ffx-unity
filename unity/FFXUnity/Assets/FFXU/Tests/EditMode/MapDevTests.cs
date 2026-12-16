using FFXU.Runtime.RoomMap;
using FFXU.Runtime.Field.ClickToMove;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class MapDevTests
    {
        [Test]
        public void ToggleOnlyRoutesToAnOpenDeveloperMap()
        {
            Assert.False(MapDev.Route(false, true, true));
            Assert.False(MapDev.Route(true, false, true));
            Assert.False(MapDev.Route(true, true, false));
            Assert.True(MapDev.Route(true, true, true));
        }

        [Test]
        public void ReversingDrawerKeepsItsProgressAndDisarmsPicking()
        {
            var dev = new MapDev();
            dev.Motion.Toggle();
            dev.Motion.Advance(.08f);
            float middle = dev.Motion.Eased;
            Assert.That(middle, Is.InRange(.001f, .999f));
            dev.Motion.Toggle();
            Assert.AreEqual(middle, dev.Motion.Eased);
            dev.Motion.Advance(1);
            Assert.Zero(dev.Motion.Eased);
            dev.Motion.Open();
            dev.Motion.Advance(1);
            Assert.False(dev.CanLift(true));
            dev.Enabled = true;
            Assert.False(dev.CanLift(false));
            Assert.True(dev.CanLift(true));
            dev.Motion.Close();
            Assert.False(dev.CanLift(true));
        }

        [TestCase(0, 2, true)]
        [TestCase(14, 2, false)]
        [TestCase(1, 2, false)]
        [TestCase(0, -1, false)]
        public void PickUsesFloorHeightAndNeverPullsAMissAcrossAnEdge(int kind, int x, bool allowed)
        {
            var nav = new WalkMeshNav(new WalkMesh {
                Vertices = new float[] { 0,0,0, 0,0,10, 10,-10,0 },
                Triangles = new[] { 0,1,2,-1,-1,-1,kind }
            });
            Assert.AreEqual(allowed, MapDev.Pick(nav, new Ray(new Vector3(x,20,2), Vector3.down), out var hit));
            if (allowed) Assert.AreEqual(2, hit.Point.y, .001f);
        }
    }
}
