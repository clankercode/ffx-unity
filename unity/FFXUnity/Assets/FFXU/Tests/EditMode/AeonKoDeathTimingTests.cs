// FFXU (review of lane B181, battle-visuals-2): a fallback death (an enemy aeon, a boss's own end) waits for the
// game's own death effect, and its body fade never hides a body the game dissolves itself.
using FFXU.Runtime;
using FFXU.Runtime.Effects.Remaster;
using NUnit.Framework;
using UnityEngine;
using Release = FFXU.Runtime.Effects.Remaster.RemasterRuntime.FallbackRelease;

namespace FFXU.Tests
{
    /// <summary>
    /// Owner report 2026-12-09 23:30 (Mi'ihen, build 104): killing Belgemine's aeon, the pyreflies started during the
    /// killing spell (magic 603) and the body vanished, before the game's own departure dissolve (magic 161) drew it.
    /// The native fallback sends the death a few updates after the KO; these are the rules that hold it.
    /// </summary>
    public sealed class AeonKoDeathTimingTests
    {
        private static FxEvent Death(uint update, uint actor = 0x14, uint pattern = 1, uint part = 0, int slot = 3) =>
            new FxEvent(FxEvent.Death, update, slot, 0x111c, actor, pattern, 0, part, Vector3.zero, 7);

        [Test]
        public void AFallbackDeathIsOneWithoutAGameEffectPartThatThePyrefliesTake()
        {
            Assert.That(RemasterRuntime.IsFallbackDeath(Death(100)), Is.True, "a boss's own end, an enemy aeon (pattern 1, no part)");
            Assert.That(RemasterRuntime.IsFallbackDeath(Death(100, pattern: 3, part: 0x2a)), Is.False, "a fiend's fade has the game's part: due at once");
            Assert.That(RemasterRuntime.IsFallbackDeath(Death(100, actor: 0x02)), Is.False, "a party member's death is not ours");
            Assert.That(RemasterRuntime.IsFallbackDeath(Death(100, slot: -1)), Is.False, "no actor to wait for");
            Assert.That(RemasterRuntime.IsFallbackDeath(Death(100, pattern: 2)), Is.False, "a summoner's own death keeps the game's effect");
        }

        [Test]
        public void TheDeathWaitsWhileTheKillingSpellStillDrawsTheBody()
        {
            // the owner's case: the death came at update 813700, magic 603 still playing, the aeon drawn as before
            for (uint u = 813700; u < 813700 + 60; u++)
                Assert.That(RemasterRuntime.Release(bodyDrawn: true, gameDissolves: false, u, 813700), Is.EqualTo(Release.Hold), $"update {u}");
        }

        [Test]
        public void TheGamesOwnDissolveReleasesThePyrefliesWithoutOurFade()
        {
            // magic 161: the game hands the aeon to its VFX pass and fades it by its own alpha
            Assert.That(RemasterRuntime.Release(bodyDrawn: false, gameDissolves: true, 813760, 813700), Is.EqualTo(Release.Fire));
            Assert.That(RemasterRuntime.Release(bodyDrawn: true, gameDissolves: true, 813701, 813700), Is.EqualTo(Release.Fire));
        }

        [Test]
        public void ABodyTheGameStopsDrawingGetsThePyrefliesAndOurFade()
        {
            // a boss popped out of the draw with no alpha (Sinspawn Geneaux): our 16-update fade stands in, as before
            Assert.That(RemasterRuntime.Release(bodyDrawn: false, gameDissolves: false, 1177, 1177), Is.EqualTo(Release.FireAndFade));
        }

        [Test]
        public void ABodyTheGameKeepsDrawingIsHeldPastAnyWait()
        {
            // Lane B428 (owner report 0216, the Magus Sisters): a dead sister stays drawn, in her death pose, while
            // any sister lives; the game dissolves them all at the last death. Our old 150-update cap faded her and
            // the game showed her again for its own dissolve.
            uint at = 5000;
            foreach (uint after in new uint[] { RemasterRuntime.FallbackHoldCap - 1, RemasterRuntime.FallbackHoldCap,
                         RemasterRuntime.FallbackHoldCap + 91, 3000, 40000 })
                Assert.That(RemasterRuntime.Release(true, false, at + after, at), Is.EqualTo(Release.Hold), $"{after} updates after");
            Assert.That(RemasterRuntime.Release(true, true, at + 3000, at), Is.EqualTo(Release.Fire), "the game's dissolve, however late");
            Assert.That(RemasterRuntime.Release(false, false, at + 3000, at), Is.EqualTo(Release.FireAndFade), "the game dropped it, however late");
            Assert.That(RemasterRuntime.Release(false, false, at - 1, at), Is.EqualTo(Release.Drop), "a load took the updates back");
        }

        [Test]
        public void AHeldDeathWhoseMonsterTheGameRevivesIsForgotten()
        {
            // Review (B428): with no wait cap, a held death lives as long as the body is drawn. The game takes a KO back
            // only in MsRelife (+0xdcc cleared, ffx-battle chr_damage.rs); the native side then sends a second death
            // when the monster falls again (fxevents.rs, the reuse test). The first one must go, or the second death
            // fires two bursts, and a monster revived for good would get pyreflies and our fade over a living body.
            uint at = 5000;
            Assert.That(RemasterRuntime.Release(true, false, at + 400, at, revived: true), Is.EqualTo(Release.Undone));
            Assert.That(RemasterRuntime.Release(false, false, at + 400, at, revived: true), Is.EqualTo(Release.Undone),
                "revived and out of the draw: still no pyreflies");
            Assert.That(RemasterRuntime.Release(true, true, at + 400, at, revived: true), Is.EqualTo(Release.Undone),
                "a dissolve after a revive belongs to the next death's event");
            Assert.That(RemasterRuntime.Release(true, false, at + 400, at, revived: false), Is.EqualTo(Release.Hold));
            Assert.That(FxSelfTest.ReleaseOk(Release.Undone, bodyDrawn: true, gameDissolves: false), Is.True,
                "a death the game took back made no pyreflies, rightly");
        }

        [Test]
        public void TheSnapshotSaysWhenAHeldDeathsMonsterLivesAgain()
        {
            var s = new FFXU.Api.Snapshot();
            Assert.That(RemasterRuntime.Revived(s, 0x15), Is.False, "not listed (a monster that left the battle): not revived");
            s.Battlers.Add(new FFXU.Api.Battler { Index = 0x15, Dead = true });
            Assert.That(RemasterRuntime.Revived(s, 0x15), Is.False, "KO'd, in its death pose");
            s.Battlers[0].Dead = false;
            Assert.That(RemasterRuntime.Revived(s, 0x15), Is.True, "listed and no longer KO'd");
            Assert.That(RemasterRuntime.Revived(s, 0x16), Is.False, "another battler");
        }

        [Test]
        public void AGroupWhoseMembersDieApartFiresEachOneAtTheGamesDissolve()
        {
            // Lane B428: three members, KO'd at 1181, 1243 and 1700 (the last one's death is the group's end); the
            // game keeps the first two drawn until 1712, then dissolves all three together in its VFX pass. Each one
            // fires once, at 1712, with the game's alpha as the fade: none early, none faded by us, none dropped.
            uint[] deaths = { 1181, 1243, 1700 };
            const uint dissolve = 1712;
            var fired = new uint[deaths.Length];
            var how = new Release[deaths.Length];
            for (uint u = 1181; u < 1800; u++)
                for (int i = 0; i < deaths.Length; i++)
                {
                    if (fired[i] != 0 || u < deaths[i]) continue;
                    var r = RemasterRuntime.Release(bodyDrawn: u < dissolve, gameDissolves: u >= dissolve, u, deaths[i]);
                    if (r == Release.Hold) continue;
                    fired[i] = u;
                    how[i] = r;
                }
            for (int i = 0; i < deaths.Length; i++)
            {
                Assert.That(fired[i], Is.EqualTo(dissolve), $"member {i} (KO at {deaths[i]})");
                Assert.That(how[i], Is.EqualTo(Release.Fire), $"member {i}: the game's own dissolve, not our fade");
            }
        }

        [Test]
        public void TheSelfTestPassesAFallbackDeathByWhenItWentOffNotBySkippedDraws()
        {
            // Lane B428: a fallback death owns no game draw, so 0 skipped draws is right for it; the live Magus Sisters
            // run (3 fallback deaths, all Fire at the game's dissolve) must pass, a native death still needs its draws
            Assert.That(FxSelfTest.DeathsOk(nativeTaken: 0, skippedDraws: 0, fallbackTaken: 3, fallbackReleased: 3, badReleases: 0), Is.True);
            Assert.That(FxSelfTest.DeathsOk(1, 0, 0, 0, 0), Is.False, "a native death whose game draws were never hidden");
            Assert.That(FxSelfTest.DeathsOk(1, 12, 0, 0, 0), Is.True);
            Assert.That(FxSelfTest.DeathsOk(0, 0, 0, 0, 0), Is.False, "no death taken at all");
            Assert.That(FxSelfTest.DeathsOk(0, 0, 3, 2, 0), Is.False, "a sister still held when the check ran: no pyreflies for her");
            Assert.That(FxSelfTest.DeathsOk(0, 0, 3, 3, 1), Is.False, "one went off wrongly");
        }

        [Test]
        public void APlantedEarlyFadeOrForcedReleaseFailsTheSelfTestsRule()
        {
            Assert.That(FxSelfTest.ReleaseOk(Release.Fire, bodyDrawn: true, gameDissolves: true), Is.True, "the game's dissolve");
            Assert.That(FxSelfTest.ReleaseOk(Release.Fire, bodyDrawn: false, gameDissolves: true), Is.True);
            Assert.That(FxSelfTest.ReleaseOk(Release.FireAndFade, bodyDrawn: false, gameDissolves: false), Is.True, "the game dropped it");
            // planted faults: the old 150-update cap (our fade over a body the game still draws, the owner's bug),
            // pyreflies before the game's end of the body, our fade over the game's own dissolve, a dropped death
            Assert.That(FxSelfTest.ReleaseOk(Release.FireAndFade, bodyDrawn: true, gameDissolves: false), Is.False, "forced end of a kept body");
            Assert.That(FxSelfTest.ReleaseOk(Release.Fire, bodyDrawn: true, gameDissolves: false), Is.False, "early pyreflies");
            Assert.That(FxSelfTest.ReleaseOk(Release.FireAndFade, bodyDrawn: false, gameDissolves: true), Is.False, "our fade over the game's");
            Assert.That(FxSelfTest.ReleaseOk(Release.Drop, bodyDrawn: false, gameDissolves: false), Is.False, "a dropped death");
            Assert.That(FxSelfTest.ReleaseOk(Release.Hold, bodyDrawn: true, gameDissolves: false), Is.False);
            // the old cap, replayed over the group: the first two sisters go off as FireAndFade while drawn
            uint[] deaths = { 1181, 1243, 1700 };
            int bad = 0;
            foreach (uint d in deaths)
            {
                uint at = d + RemasterRuntime.FallbackHoldCap;
                bool drawn = at < 1712, dissolves = at >= 1712;
                var r = dissolves ? Release.Fire : Release.FireAndFade;
                if (!FxSelfTest.ReleaseOk(r, drawn, dissolves)) bad++;
            }
            Assert.That(bad, Is.EqualTo(2));
            Assert.That(FxSelfTest.DeathsOk(0, 0, 3, 3, bad), Is.False, "the old cap fails the check");
        }

        [Test]
        public void TheFallbackFadeNeverHidesABodyTheGameDissolves()
        {
            Assert.That(StateView3D.YieldToGame(0f, vfxDrawn: true), Is.EqualTo(-1f), "fade ended, the game still dissolves it: the game's alpha decides");
            Assert.That(StateView3D.YieldToGame(0.4f, vfxDrawn: true), Is.EqualTo(-1f));
            Assert.That(StateView3D.YieldToGame(0f, vfxDrawn: false), Is.EqualTo(0f), "a body the game dropped stays hidden after our fade");
            Assert.That(StateView3D.YieldToGame(0.4f, vfxDrawn: false), Is.EqualTo(0.4f));
            Assert.That(StateView3D.YieldToGame(-1f, vfxDrawn: false), Is.EqualTo(-1f));
        }
    }
}
