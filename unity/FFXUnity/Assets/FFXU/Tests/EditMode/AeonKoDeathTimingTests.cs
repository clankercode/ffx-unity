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
        public void TheWaitEndsAtTheCapAndOldDeathsAreDropped()
        {
            uint at = 5000;
            Assert.That(RemasterRuntime.Release(true, false, at + RemasterRuntime.FallbackHoldCap - 1, at), Is.EqualTo(Release.Hold));
            Assert.That(RemasterRuntime.Release(true, false, at + RemasterRuntime.FallbackHoldCap, at), Is.EqualTo(Release.FireAndFade));
            Assert.That(RemasterRuntime.Release(true, false, at + RemasterRuntime.FallbackHoldCap + 91, at), Is.EqualTo(Release.Drop), "frames far past it");
            Assert.That(RemasterRuntime.Release(false, false, at - 1, at), Is.EqualTo(Release.Drop), "a load took the updates back");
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
