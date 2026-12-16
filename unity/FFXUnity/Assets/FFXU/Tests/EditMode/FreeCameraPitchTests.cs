using FFXU.Runtime.Cameras;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Lane B458: the pitch limits each own camera looks with. Unity pitch is positive looking down, so the
    /// negative bound is how far up the camera can point. The owner found the free camera's up angle too
    /// conservative (2026-12-16) and asked for more "up": it now takes nearly the whole range, stopping one
    /// degree short of vertical so the view never flips. First and Third keep the limits they had.</summary>
    public sealed class FreeCameraPitchTests
    {
        [Test]
        public void TheFreeCameraLooksNearlyVerticalBothWays()
        {
            // the free camera points 89 degrees up and 89 degrees down: as far as it can go without flipping
            var (min, max) = CameraModes.PitchLimits(CameraMode.Free);
            Assert.That(min, Is.EqualTo(-89f), "free camera looking up");
            Assert.That(max, Is.EqualTo(89f), "free camera looking down");
        }

        [Test]
        public void TheFreeCameraNeverReachesVertical()
        {
            // one degree of headroom on both ends keeps the view from flipping over the top
            var (min, max) = CameraModes.PitchLimits(CameraMode.Free);
            Assert.That(max, Is.LessThan(90f), "down never reaches straight-down flip");
            Assert.That(min, Is.GreaterThan(-90f), "up never reaches straight-up flip");
        }

        [Test]
        public void FirstAndThirdKeepTheirOldLimits()
        {
            // only the free camera's range changed: first person keeps 35 up and 75 down
            var (min, max) = CameraModes.PitchLimits(CameraMode.First);
            Assert.That(min, Is.EqualTo(-35f), "first person looking up");
            Assert.That(max, Is.EqualTo(75f), "first person looking down");

            // third person clamps again for its boom, but its look input starts from these same limits
            var (tmin, tmax) = CameraModes.PitchLimits(CameraMode.Third);
            Assert.That(tmin, Is.EqualTo(-35f), "third person looking up");
            Assert.That(tmax, Is.EqualTo(75f), "third person looking down");
        }
    }
}
