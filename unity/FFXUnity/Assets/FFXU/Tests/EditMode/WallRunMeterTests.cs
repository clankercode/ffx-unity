// FFXU (lane B514 review): the wall self-test must not pass a run where the leader never moved, and one snap must not
// become the free speed. Numbers from the lane's own test-box logs (run-walk-after: 0.0 units each way at stick 0.35,
// PASS; run-room2d-after3: a 6603/s room-entry snap, then 96 of 97 frames "blocked").
#nullable enable
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class WallRunMeterTests
    {
        private const float Dt = 1f / 60f;

        [Test]
        public void ALeaderThatNeverMovesHasNotMoved()
        {
            var meter = new WallRunMeter();
            for (int i = 0; i < 150; i++) meter.Step(0f, Dt);
            Assert.IsFalse(meter.Moved, "2.5 s of stick with 0.0 units travelled must fail the run");
            Assert.AreEqual(0f, meter.Travelled);
        }

        [Test]
        public void AWalkAtHalfSpeedHasMoved()
        {
            var meter = new WallRunMeter();
            for (int i = 0; i < 30; i++) Assert.AreEqual(WallRunMeter.Kind.Free, meter.Step(61.6f * Dt, Dt));
            Assert.IsTrue(meter.Moved);
            Assert.AreEqual(61.6f, meter.FreeSpeed, 0.01f);
        }

        [Test]
        public void ASnapIsNeitherTravelNorTheFreeSpeed()
        {
            var meter = new WallRunMeter();
            for (int i = 0; i < 10; i++) meter.Step(113f * Dt, Dt);
            Assert.AreEqual(WallRunMeter.Kind.Jump, meter.Step(6603f * Dt, Dt), "a room-entry snap");
            Assert.AreEqual(113f, meter.FreeSpeed, 0.01f, "the snap does not raise the free speed");
            Assert.AreEqual(WallRunMeter.Kind.Free, meter.Step(113f * Dt, Dt), "running on after the snap is still free");
            Assert.AreEqual(1, meter.Jumps);
            Assert.AreEqual(11 * 113f * Dt, meter.Travelled, 1e-3f);
        }

        [Test]
        public void SlowingAgainstAWallIsBlocked()
        {
            var meter = new WallRunMeter();
            for (int i = 0; i < 10; i++) meter.Step(113f * Dt, Dt);
            Assert.AreEqual(WallRunMeter.Kind.Blocked, meter.Step(5f * Dt, Dt));
            Assert.AreEqual(WallRunMeter.Kind.Blocked, meter.Step(0f, Dt));
        }

        [Test]
        public void ABadFrameIsSkipped()
        {
            var meter = new WallRunMeter();
            Assert.AreEqual(WallRunMeter.Kind.Jump, meter.Step(1f, 0f));
            Assert.AreEqual(WallRunMeter.Kind.Jump, meter.Step(float.NaN, Dt));
            Assert.AreEqual(0f, meter.Travelled);
        }
    }
}
