// FFXU (lane B519, ko-body-stays): a KO'd body lies on the field through a summon. The game hides the whole party
// for an aeon (logged: hidden 0x12, alpha 0 on Omega; the battlers' "shown on the field" flag off, the aeon's row on)
// and fades them back in after it (alpha 0.13 -> 1 over 8 updates); a lying body ignores both. A member the game
// takes off the field without an aeon (Change, Escape) and the game's own dissolves still go the game's way.
#nullable enable
using FFXU.Runtime.Battle.Ragdolls;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class KoBodyDrawTests
    {
        // ---- held: whose hiding is ignored --------------------------------------------------------------------------

        [Test]
        public void ABodyOnTheFieldIsHeld() =>
            Assert.That(KoBodyDraw.Held(onField: true, aeonNow: false, updatesSinceAeon: uint.MaxValue), Is.True);

        [Test]
        public void ABodyIsHeldWhileTheAeonIsOutThoughThePartyIsOffTheField() =>
            Assert.That(KoBodyDraw.Held(onField: false, aeonNow: true, updatesSinceAeon: 0), Is.True);

        [Test]
        public void ABodyIsHeldOverTheGapBetweenTheAeonLeavingAndThePartyBack()
        {
            Assert.That(KoBodyDraw.Held(false, false, 1), Is.True);
            Assert.That(KoBodyDraw.Held(false, false, KoBodyDraw.HandOffGrace), Is.True);
        }

        [Test]
        public void AMemberTakenOffTheFieldWithNoAeonIsNotHeld()
        {
            // Change or Escape: the member leaves the field and no aeon came; the game's hiding of it is its own
            Assert.That(KoBodyDraw.Held(onField: false, aeonNow: false, updatesSinceAeon: uint.MaxValue), Is.False);
            Assert.That(KoBodyDraw.Held(false, false, KoBodyDraw.HandOffGrace + 1), Is.False);
        }

        // ---- opacity: what the held body ignores and what it does not -----------------------------------------------

        [Test]
        public void AHeldBodyIsOpaqueWhileTheGameFadesThePartyOutForAnAeon() =>
            Assert.That(KoBodyDraw.Opacity(held: true, game: 0f, vfx: 1f, forced: -1f), Is.EqualTo(1f));

        [Test]
        public void AHeldBodyIsOpaqueWhileTheGameFadesThePartyBackIn() =>
            Assert.That(KoBodyDraw.Opacity(held: true, game: .13f, vfx: 1f, forced: -1f), Is.EqualTo(1f));

        [Test]
        public void AFallbackDeathFadeStillFadesAHeldBody() =>
            Assert.That(KoBodyDraw.Opacity(held: true, game: 1f, vfx: 1f, forced: .4f), Is.EqualTo(.4f).Within(1e-6f));

        [Test]
        public void TheGamesOwnDissolveStillFadesAHeldBody() =>
            Assert.That(KoBodyDraw.Opacity(held: true, game: 0f, vfx: .25f, forced: -1f), Is.EqualTo(.25f).Within(1e-6f));

        [Test]
        public void ABodyNotHeldKeepsTheGamesAlpha()
        {
            Assert.That(KoBodyDraw.Opacity(held: false, game: 0f, vfx: 1f, forced: -1f), Is.EqualTo(0f));
            Assert.That(KoBodyDraw.Opacity(false, .5f, .8f, .3f), Is.EqualTo(.3f).Within(1e-6f));
            Assert.That(KoBodyDraw.Opacity(false, .5f, .8f, -1f), Is.EqualTo(.5f).Within(1e-6f));
        }

        // ---- the kick a running character gives a lying body --------------------------------------------------------

        [Test]
        public void ARunnerKicksABodyAlongItsRunWithALittleLift()
        {
            var kick = KoBodyDraw.Kick(new Vector3(60f, 0f, 0f), sinceLastKick: 10f);
            Assert.That(kick.x, Is.GreaterThan(0f), "along the run");
            Assert.That(kick.y, Is.GreaterThan(0f), "a little lift");
            Assert.That(kick.y, Is.LessThan(kick.x), "not a launch: more along than up");
            Assert.That(kick.magnitude, Is.LessThanOrEqualTo(KoBodyDraw.MostKick + 1e-4f));
        }

        [Test]
        public void AFastRunnerKicksNoHarderThanTheMost() =>
            Assert.That(KoBodyDraw.Kick(new Vector3(0f, 0f, 900f), 10f).magnitude, Is.EqualTo(KoBodyDraw.MostKick).Within(1e-3f));

        [Test]
        public void AWalkerOrAStandingCharacterDoesNotKick()
        {
            Assert.That(KoBodyDraw.Kick(new Vector3(10f, 0f, 0f), 10f), Is.EqualTo(Vector3.zero));
            Assert.That(KoBodyDraw.Kick(Vector3.zero, 10f), Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void ABodyIsKickedOnceAPassNotOnEveryContact() =>
            Assert.That(KoBodyDraw.Kick(new Vector3(60f, 0f, 0f), sinceLastKick: .1f), Is.EqualTo(Vector3.zero));

        [Test]
        public void ABadSpeedGivesNoKick()
        {
            Assert.That(KoBodyDraw.Kick(new Vector3(float.NaN, 0f, 0f), 10f), Is.EqualTo(Vector3.zero));
            Assert.That(KoBodyDraw.Kick(new Vector3(float.PositiveInfinity, 0f, 0f), 10f), Is.EqualTo(Vector3.zero));
        }

        // ---- which hits splash the bodies near their target ---------------------------------------------------------

        [Test]
        public void AnyHitOnTheAeonSplashesTheBodiesNearIt()
        {
            Assert.That(KoBodyDraw.Splashes(aeonActs: false, value: 120, onAeon: true), Is.True);
            Assert.That(KoBodyDraw.Splashes(false, 999, true), Is.True);
        }

        [Test]
        public void SmallHitsOnOthersDoNotSplash() =>
            Assert.That(KoBodyDraw.Splashes(aeonActs: false, value: 120, onAeon: false), Is.False);

        [Test]
        public void BigHitsAndTheAeonsOwnStillSplash()
        {
            Assert.That(KoBodyDraw.Splashes(false, 1000, false), Is.True);
            Assert.That(KoBodyDraw.Splashes(true, 30, false), Is.True);
        }
    }
}
