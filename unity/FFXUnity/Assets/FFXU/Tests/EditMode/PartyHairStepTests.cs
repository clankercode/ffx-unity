// FFXU: ×8 at 30 fps must still step party hair. A gap of 0.35 s used to snap the strands; a true teleport still does.
#nullable enable
using FFXU.Runtime.Looks.Hair;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class PartyHairStepTests
    {
        [Test]
        public void EightTimesAtThirtyFpsStillStepsHair()
        {
            float x8 = PartyHairRuntime.GameStep(8.0 / 30.0, out bool cut);
            Assert.That(cut, Is.False);
            Assert.That(x8, Is.GreaterThan(0f), "×8 at 30 fps is not dropped");
            float cap = HairStrandSolver.MaxSubstep * HairStrandSolver.MaxSubsteps;
            Assert.That(x8, Is.EqualTo(8f / 30f).Within(1e-5f), "the strand budget covers ×8 at 30 fps");
            Assert.That(x8, Is.LessThanOrEqualTo(cap + 1e-5f));

            float hitch = PartyHairRuntime.GameStep(0.5, out cut);
            Assert.That(cut, Is.False, "a hitch under a second is not a teleport");
            Assert.That(hitch, Is.EqualTo(cap).Within(1e-5f), "a hitch is clamped, not dropped");

            Assert.That(PartyHairRuntime.GameStep(1.5, out cut), Is.EqualTo(0f));
            Assert.That(cut, Is.True, "a teleport holds");
            Assert.That(PartyHairRuntime.GameStep(0.0, out cut), Is.EqualTo(0f));
            Assert.That(cut, Is.False, "a pause holds without snapping");
            Assert.That(PartyHairRuntime.GameStep(-0.2, out cut), Is.EqualTo(0f));
            Assert.That(cut, Is.True, "time going backwards is a cut");
        }
    }
}
