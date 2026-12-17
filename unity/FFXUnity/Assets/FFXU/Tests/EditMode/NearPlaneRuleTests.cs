using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    // lane B503 decal-flicker (owner report 2026-12-17 00:57, Omega Ruins omeg00): a wall glyph flickers while the
    // Third camera pans over it and not under the game camera. FFXU's own camera modes drew with a fixed 0.5 near
    // plane while the game camera draws with the game's scene near (1 on the fields, lane B163): half the depth
    // buffer's precision. The room's near-coplanar wall layers (carvings, glyphs, decals — the widest sub-millimetre
    // overlaps in omeg00's model sit 0.0001–0.0006 apart) span under a depth step at the Third camera's ~52 units
    // with near 0.5, and whole steps at the game camera's near 1. The rule: every camera draws with the scene's
    // near plane, never a fixed tiny one.
    public class NearPlaneRuleTests
    {
        [TestCase(1f, false, 1f)]
        [TestCase(2f, false, 2f)]
        [TestCase(.5f, false, .5f)]
        [TestCase(.25f, false, StateView3D.OwnModeNear)] // floored: mtgz00 reads under 0.01 while its camera changes
        [TestCase(-1f, false, 1f)] // an unusable scene near takes the game's own fallback
        [TestCase(1f, true, 1f)]
        [TestCase(.001f, true, StateView3D.OwnModeNear)]
        [TestCase(1000f, true, 100f)]
        public void EveryCameraDrawsWithTheScenesNearPlane(float gameNear, bool gameCamera, float expected) =>
            Assert.AreEqual(expected, StateView3D.NearFor(gameNear, gameCamera), 1e-6f);

        [Test]
        public void NoCameraDrawsBelowTheFloor() =>
            Assert.That(StateView3D.NearFor(.01f, false), Is.GreaterThanOrEqualTo(StateView3D.OwnModeNear));

        // the census's rule: halving the near plane doubles the depth step, so a coplanar gap that was under a
        // step at 0.5 sits over one at 1.
        [TestCase(.5f, 51.7f)] // omeg00: the Third camera to the glyph wall (owner report, scene space)
        [TestCase(1f, 51.7f)]
        [TestCase(.5f, 7f)] // the sweep's close distances
        [TestCase(1f, 7f)]
        public void HalvingTheNearDoublesTheDepthStep(float near, float distance)
        {
            double stepFloor = StateView3D.DepthBufferStep(StateView3D.OwnModeNear, distance);
            double stepScene = StateView3D.DepthBufferStep(1f, distance);
            // the halved near gives the bigger step
            Assert.That(stepFloor, Is.EqualTo(stepScene * 2).Within(stepScene * .01));
            Assert.That(stepScene, Is.EqualTo(StateView3D.DepthBufferStep(2f, distance) * 2).Within(1e-12));
        }

        [Test]
        public void TheGlyphWallGapSpansMoreStepsUnderTheGamesNear()
        {
            // omeg00's glyph wall: the widest sub-millimetre coplanar layer gap the model's near-wall layers have
            const float gap = .0005f;
            double stepsAtFloor = gap / StateView3D.DepthBufferStep(.5f, 51.7f);
            double stepsAtScene = gap / StateView3D.DepthBufferStep(1f, 51.7f);
            Assert.That(stepsAtScene, Is.GreaterThan(stepsAtFloor));
            Assert.That(stepsAtFloor, Is.LessThan(2), "at 0.5 such gaps sit under two depth steps: they fight");
            Assert.That(stepsAtScene, Is.GreaterThan(2), "the scene's near keeps them apart");
        }
    }
}
