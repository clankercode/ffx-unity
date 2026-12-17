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
        public void ABodyOnTheFieldIsHeld()
        {
            var hold = new KoBodyHold { Held = true };
            Assert.That(KoBodyDraw.Hold(onField: true, aeonNow: false, cameIn: false, ref hold), Is.True);
        }

        [Test]
        public void ABodyIsHeldWhileTheAeonIsOutThoughThePartyIsOffTheField()
        {
            var hold = new KoBodyHold { Held = true };
            KoBodyDraw.Hold(onField: true, aeonNow: false, cameIn: false, ref hold);
            Assert.That(KoBodyDraw.Hold(onField: false, aeonNow: true, cameIn: false, ref hold), Is.True);
        }

        [Test]
        public void ABodyIsHeldOverTheGapBetweenTheAeonLeavingAndThePartyBack()
        {
            var hold = LyingThroughAnAeon();
            Assert.That(Run(ref hold, onField: false, aeonNow: false, 15), Is.EqualTo(15));
        }

        [Test]
        public void AMemberTakenOffTheFieldWithNoAeonIsNotHeld()
        {
            // Change or Escape: the member leaves the field and no aeon came; the game's hiding of it is its own
            var hold = new KoBodyHold { Held = true };
            KoBodyDraw.Hold(onField: true, aeonNow: false, cameIn: false, ref hold);
            Assert.That(Run(ref hold, onField: false, aeonNow: false, 30), Is.EqualTo(0), "off with no aeon");
            hold = new KoBodyHold { Held = true };
            KoBodyDraw.Hold(onField: true, aeonNow: false, cameIn: false, ref hold);
            Assert.That(ChangedOut(ref hold, 30), Is.EqualTo(0), "changed out");
        }

        // ---- the hold from update to update, per body (aeon KO'd, two KO'd, Change/Escape) --------------------------

        /// <summary>Runs <paramref name="updates"/> updates of one body's hold; how many of them it was held.</summary>
        private static int Run(ref KoBodyHold hold, bool onField, bool aeonNow, int updates)
        {
            int held = 0;
            for (int i = 0; i < updates; i++) if (KoBodyDraw.Hold(onField, aeonNow, cameIn: false, ref hold)) held++;
            return held;
        }

        /// <summary>A Change: the member leaves the field and a reserve member comes on for it, no aeon out.</summary>
        private static int ChangedOut(ref KoBodyHold hold, int updates)
        {
            int held = KoBodyDraw.Hold(onField: false, aeonNow: false, cameIn: true, ref hold) ? 1 : 0;
            return held + Run(ref hold, onField: false, aeonNow: false, updates - 1);
        }

        /// <summary>A body lying on the field, then an aeon out for a while (the party off the field).</summary>
        private static KoBodyHold LyingThroughAnAeon()
        {
            var hold = new KoBodyHold { Held = true };
            Run(ref hold, onField: true, aeonNow: false, 5);
            Assert.That(Run(ref hold, onField: false, aeonNow: true, 300), Is.EqualTo(300), "held while the aeon is out");
            return hold;
        }

        [Test]
        public void ABodyStaysHeldHoweverLongThePartyTakesToComeBackAfterTheAeonIsKod()
        {
            // the aeon KO'd: its row goes at once, and the party comes back after the game's own wait (seconds, not
            // a few updates); the body lies on the field all that time
            var hold = LyingThroughAnAeon();
            Assert.That(Run(ref hold, onField: false, aeonNow: false, 120), Is.EqualTo(120), "held until the party is back");
            Assert.That(Run(ref hold, onField: true, aeonNow: false, 10), Is.EqualTo(10), "held with the party back");
        }

        [Test]
        public void TwoBodiesAreHeldEachByItsOwnState()
        {
            // two KO'd members: each body keeps its own hold, so the second's state does not move the first's
            var first = LyingThroughAnAeon();
            var second = LyingThroughAnAeon();
            Assert.That(Run(ref first, onField: false, aeonNow: false, 60), Is.EqualTo(60));
            Assert.That(Run(ref first, onField: true, aeonNow: false, 1), Is.EqualTo(1), "first member back");
            Assert.That(Run(ref second, onField: false, aeonNow: false, 60), Is.EqualTo(60), "second still waiting, still held");
        }

        [Test]
        public void ABodyIsKeptForAnAeonHoweverLongBeforeItTheGameTookThePartyOff()
        {
            // the summon: the game takes the party off the field, then the aeon's row or actor shows. How many updates
            // lie between is the game's (not bounded in the code read): no one came in for the member, so it is kept
            var hold = new KoBodyHold { Held = true };
            Run(ref hold, onField: true, aeonNow: false, 5);
            Run(ref hold, onField: false, aeonNow: false, 60);
            Assert.That(Run(ref hold, onField: false, aeonNow: true, 100), Is.EqualTo(100), "held while the aeon is out");
            Assert.That(Run(ref hold, onField: false, aeonNow: false, 30), Is.EqualTo(30), "held until the party is back");
        }

        [Test]
        public void ThePartyComingBackAfterTheAeonDoesNotCountAsAChange()
        {
            // the dismissal: the other members come back on (they "came in") while this KO'd member is still off; the
            // body stays kept for the aeon until its own member is back
            var hold = LyingThroughAnAeon();
            Assert.That(KoBodyDraw.Hold(onField: false, aeonNow: false, cameIn: true, ref hold), Is.True);
            Assert.That(Run(ref hold, onField: false, aeonNow: false, 20), Is.EqualTo(20));
        }

        [Test]
        public void ABodyChangedOffTheFieldBeforeTheSummonIsNotBroughtBackByTheAeon()
        {
            // Change takes a KO'd member off the field with no aeon: the game hides it. A summon after that must not
            // show it lying again
            var hold = new KoBodyHold { Held = true };
            Run(ref hold, onField: true, aeonNow: false, 5);
            Assert.That(ChangedOut(ref hold, 20), Is.EqualTo(0), "Change: the game's hiding");
            Assert.That(Run(ref hold, onField: false, aeonNow: true, 100), Is.EqualTo(0), "the aeon does not bring it back");
            Assert.That(Run(ref hold, onField: false, aeonNow: false, 30), Is.EqualTo(0));
        }

        [Test]
        public void ABodyChangedOffTheFieldSoonAfterThePartyIsBackGoesTheGamesWay()
        {
            // the aeon gone and the party back: a Change or an Escape a moment later is the game's hiding again
            var hold = LyingThroughAnAeon();
            Run(ref hold, onField: false, aeonNow: false, 5);
            Run(ref hold, onField: true, aeonNow: false, 2);
            Assert.That(ChangedOut(ref hold, 10), Is.EqualTo(0), "Change right after the return");
            Assert.That(Run(ref hold, onField: false, aeonNow: true, 50), Is.EqualTo(0), "a summon after that does not bring it back");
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

        // ---- the shared floor (lane B519 follow-up 2, review fix) ---------------------------------------------------

        [Test]
        public void ANewlyFallenBodyOutsideTheArenaDoesNotLowerTheSharedFloor()
        {
            // a fighter with no formation slot stands at (0,0,0) (the 9,1,0 test party member): its fall must not drag
            // the floor down for every body already lying in the arena
            var centre = new Vector3(0f, 108f, -100f);
            Assert.That(RagdollDirector.ShouldLowerFloor(centre, 60f, new Vector3(0f, 0f, 0f), 108f), Is.False,
                "far outside the arena: no shared lowering");
            Assert.That(RagdollDirector.ShouldLowerFloor(centre, 60f, new Vector3(5f, 50f, -95f), 108f), Is.True,
                "below the floor inside the arena: still lowers it");
            Assert.That(RagdollDirector.ShouldLowerFloor(centre, 60f, new Vector3(5f, 120f, -95f), 108f), Is.False,
                "inside the arena but not below: no lowering");
        }
    }
}
