// FFXU (lane B141, foliage-distance): EditMode tests for the foliage reveal hold and the doubled fade distances.
#nullable enable
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;
using Decision = FFXU.Runtime.Looks.Foliage.FoliageRevealHold.Decision;

namespace FFXU.Tests
{
    public sealed class FoliageRevealHoldTests
    {
        private const string Bsil00 = "/map/bsil/bsil00/";
        private const string Bsil02 = "/map/bsil/bsil02/";

        [Test]
        public void HoldsACoveredRoomUntilItsFoliageIsReady()
        {
            var hold = new FoliageRevealHold();
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: true, allowed: true, now: 10.0), Is.EqualTo(Decision.Hold));
            Assert.That(hold.Holding, Is.True);
            // the cover may lift meanwhile (it cannot while the game is held, but the rule doesn't care)
            Assert.That(hold.Step(Bsil02, true, covered: false, allowed: true, now: 10.1), Is.EqualTo(Decision.None));
            Assert.That(hold.Step(Bsil02, settingUp: false, covered: true, allowed: true, now: 10.25), Is.EqualTo(Decision.Release));
            Assert.That(hold.Holding, Is.False);
            Assert.That(hold.LastHoldMs, Is.EqualTo(250).Within(0.01));
            // once released, the same room never holds again
            Assert.That(hold.Step(Bsil02, true, true, true, 10.3), Is.EqualTo(Decision.None));
            Assert.That(hold.Holding, Is.False);
            // entering a later room that does not hold clears LastHoldMs instead of echoing the previous room's hold
            Assert.That(hold.Step(Bsil00, settingUp: false, covered: true, allowed: true, now: 11.0), Is.EqualTo(Decision.None));
            Assert.That(hold.LastHoldMs, Is.EqualTo(0));
        }

        [Test]
        public void ARoomSeenUncoveredNeverHoldsLater()
        {
            var hold = new FoliageRevealHold();
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: false, allowed: true, now: 1.0), Is.EqualTo(Decision.None));
            // the screen goes black later (a fade-out to the next room): no hold half-way through the room
            Assert.That(hold.Step(Bsil02, true, covered: true, allowed: true, now: 1.1), Is.EqualTo(Decision.None));
            Assert.That(hold.Holding, Is.False);
        }

        [Test]
        public void ARoomWithNothingToSetUpNeverHolds()
        {
            var hold = new FoliageRevealHold();
            // Classic, Foliage Off and rooms without plants are Ready on their first frame
            Assert.That(hold.Step(Bsil02, settingUp: false, covered: true, allowed: true, now: 1.0), Is.EqualTo(Decision.None));
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: true, allowed: true, now: 1.1), Is.EqualTo(Decision.None));
            Assert.That(hold.Holding, Is.False);
        }

        [Test]
        public void NotAllowedNeverHoldsAndReleasesAHold()
        {
            var hold = new FoliageRevealHold();
            Assert.That(hold.Step(Bsil02, true, true, allowed: false, now: 1.0), Is.EqualTo(Decision.None));
            Assert.That(hold.Holding, Is.False);

            hold = new FoliageRevealHold();
            Assert.That(hold.Step(Bsil02, true, true, true, 1.0), Is.EqualTo(Decision.Hold));
            // a movie starts, the setup screen opens, or the game stops: let go at once
            Assert.That(hold.Step(Bsil02, true, true, allowed: false, now: 1.05), Is.EqualTo(Decision.Release));
            Assert.That(hold.Holding, Is.False);
        }

        [Test]
        public void LiveClassicNeverHoldsAndReleasesWhenSwitchedTo()
        {
            Assert.That(FoliageRuntime.HoldAllowed(running: true, foliageShown: true, Bsil02, Bsil02, Bsil02), Is.True);
            Assert.That(FoliageRuntime.HoldAllowed(running: true, foliageShown: false, Bsil02, Bsil02, Bsil02), Is.False);

            var hold = new FoliageRevealHold();
            bool classicAllowed = FoliageRuntime.HoldAllowed(running: true, foliageShown: false, Bsil02, Bsil02, Bsil02);
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: true, allowed: classicAllowed, now: 1.0), Is.EqualTo(Decision.None));
            Assert.That(hold.Holding, Is.False);

            // switching to live Classic (F7) while a room is held lets go at once
            hold = new FoliageRevealHold();
            bool remasteredAllowed = FoliageRuntime.HoldAllowed(running: true, foliageShown: true, Bsil02, Bsil02, Bsil02);
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: true, allowed: remasteredAllowed, now: 1.0), Is.EqualTo(Decision.Hold));
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: true, allowed: classicAllowed, now: 1.1), Is.EqualTo(Decision.Release));
            Assert.That(hold.Holding, Is.False);
        }

        [Test]
        public void AnEmptyRoomNeverHolds()
        {
            var hold = new FoliageRevealHold();
            Assert.That(hold.Step("", true, true, true, 1.0), Is.EqualTo(Decision.None));
            Assert.That(hold.Holding, Is.False);
        }

        [Test]
        public void ASlowSetUpIsLetGoAtTheLimit()
        {
            var hold = new FoliageRevealHold(limitSeconds: 2.0);
            Assert.That(hold.Step(Bsil02, true, true, true, 5.0), Is.EqualTo(Decision.Hold));
            Assert.That(hold.Step(Bsil02, true, true, true, 6.99), Is.EqualTo(Decision.None));
            Assert.That(hold.Step(Bsil02, true, true, true, 7.0), Is.EqualTo(Decision.TimedOutRelease));
            Assert.That(hold.Holding, Is.False);
            Assert.That(hold.LastHoldMs, Is.EqualTo(2000).Within(0.01));
            Assert.That(hold.Step(Bsil02, true, true, true, 7.1), Is.EqualTo(Decision.None));
        }

        [Test]
        public void ARoomChangeEndsTheOldHold()
        {
            var hold = new FoliageRevealHold();
            Assert.That(hold.Step(Bsil00, true, true, true, 1.0), Is.EqualTo(Decision.Hold));
            // the next room arrives uncovered: the old room's hold ends, the new one does not start (nor later if covered)
            Assert.That(hold.Step(Bsil02, true, covered: false, allowed: true, now: 1.2), Is.EqualTo(Decision.Release));
            Assert.That(hold.Holding, Is.False);
            Assert.That(hold.Room, Is.EqualTo(Bsil02));
            Assert.That(hold.Step(Bsil02, true, covered: true, allowed: true, now: 1.3), Is.EqualTo(Decision.None));
            Assert.That(hold.Holding, Is.False);

            // a new covered room setting up keeps the game held (one hold, no gap)
            hold = new FoliageRevealHold();
            Assert.That(hold.Step(Bsil00, true, true, true, 1.0), Is.EqualTo(Decision.Hold));
            Assert.That(hold.Step(Bsil02, true, true, true, 1.2), Is.EqualTo(Decision.Hold));
            Assert.That(hold.Holding, Is.True);
            Assert.That(hold.Step(Bsil02, false, false, true, 1.3), Is.EqualTo(Decision.Release));
        }

        [Test]
        public void ForceReleaseLetsGoOnlyWhenHolding()
        {
            var hold = new FoliageRevealHold();
            Assert.That(hold.ForceRelease(1.0), Is.EqualTo(Decision.None));
            hold.Step(Bsil02, true, true, true, 1.0);
            Assert.That(hold.ForceRelease(1.5), Is.EqualTo(Decision.Release));
            Assert.That(hold.Holding, Is.False);
            Assert.That(hold.LastHoldMs, Is.EqualTo(500).Within(0.01));
        }

        [Test]
        public void CoveredMeansOpaqueBlackOrTheFullLoadingScreen()
        {
            Assert.That(FoliageRevealHold.Covered(1f, false), Is.True);
            Assert.That(FoliageRevealHold.Covered(FoliageRevealHold.CoveredAlpha, false), Is.True);
            Assert.That(FoliageRevealHold.Covered(.9f, false), Is.False);
            Assert.That(FoliageRevealHold.Covered(0f, false), Is.False);
            Assert.That(FoliageRevealHold.Covered(0f, true), Is.True);
        }

        [Test]
        public void AHeldRoomKeepsTheGamesBlackFadeFullyBlack()
        {
            var fadingIn = new Color(0, 0, 0, .93f);
            try
            {
                ScreenFilterView.HoldBlack = false;
                Assert.That(ScreenFilterView.Drawn(ScreenFilterView.FadeSlot, fadingIn).a, Is.EqualTo(.93f).Within(1e-5));
                ScreenFilterView.HoldBlack = true;
                Assert.That(ScreenFilterView.Drawn(ScreenFilterView.FadeSlot, fadingIn).a, Is.EqualTo(1f));
                // only the black fade slot: a white fade, a flash or a colour filter keeps its own strength
                var white = new Color(1, 1, 1, .5f);
                Assert.That(ScreenFilterView.Drawn(ScreenFilterView.FadeSlot, white), Is.EqualTo(white));
                Assert.That(ScreenFilterView.Drawn(2, fadingIn), Is.EqualTo(fadingIn));
                Assert.That(ScreenFilterView.Drawn(2, Color.clear), Is.EqualTo(Color.clear));
                // a subtractive filter (mode 8) in slot 4 is never turned into a black fade
                Assert.That(ScreenFilterView.Drawn(ScreenFilterView.FadeSlot, fadingIn, subtract: true), Is.EqualTo(fadingIn));
                // the fade already ended (StateView3D kept the last room up meanwhile): the slot still draws black
                Assert.That(ScreenFilterView.Drawn(ScreenFilterView.FadeSlot, Color.clear), Is.EqualTo(new Color(0, 0, 0, 1)));
                ScreenFilterView.HoldBlack = false;
                Assert.That(ScreenFilterView.Drawn(ScreenFilterView.FadeSlot, Color.clear), Is.EqualTo(Color.clear));
            }
            finally { ScreenFilterView.HoldBlack = false; }
        }

        [Test]
        public void NonBlackFadesAndAdditiveFlashesAreNotTurnedBlack()
        {
            // additive or subtractive ScreenFadeView passes never count as opaque covers
            Assert.That(FoliageRuntime.ScreenFadeCoverAlpha(0f, fadeVisible: true, fadeBlend: 1, fadeAlpha: 1f), Is.EqualTo(0f));
            Assert.That(FoliageRuntime.ScreenFadeCoverAlpha(0f, fadeVisible: true, fadeBlend: 2, fadeAlpha: 1f), Is.EqualTo(0f));
            Assert.That(FoliageRuntime.ScreenFadeCoverAlpha(0f, fadeVisible: true, fadeBlend: 0, fadeAlpha: 1f), Is.EqualTo(1f));
            Assert.That(FoliageRuntime.ScreenFadeCoverAlpha(1f, fadeVisible: true, fadeBlend: 1, fadeAlpha: 1f), Is.EqualTo(1f));

            // a white story fade (mode 4 or 5) counts as covered, never as a black cover
            var whiteFade = new FFXU.Api.Snapshot();
            whiteFade.Effects.Filters.Add(new FFXU.Api.ScreenFilter { Slot = 4, Active = true, Drawn = true, Mode = 4, Alpha = 1f });
            Assert.That(FoliageRuntime.FadeFilterAlpha(whiteFade), Is.EqualTo(1f));
            Assert.That(FoliageRuntime.CoverIsBlack(whiteFade), Is.False);
            Assert.That(FoliageRuntime.BlackFadeDrawn(whiteFade), Is.False);

            // a partial fade-in from black (mode 2) counts as BlackFadeDrawn; a partial fade-out to black (mode 3) does not
            var fadeIn = new FFXU.Api.Snapshot();
            fadeIn.Effects.Filters.Add(new FFXU.Api.ScreenFilter { Slot = 4, Active = true, Drawn = true, Mode = 2, Alpha = .5f });
            Assert.That(FoliageRuntime.BlackFadeDrawn(fadeIn), Is.True);

            var fadeOut = new FFXU.Api.Snapshot();
            fadeOut.Effects.Filters.Add(new FFXU.Api.ScreenFilter { Slot = 4, Active = true, Drawn = true, Mode = 3, Alpha = .1f });
            Assert.That(FoliageRuntime.BlackFadeDrawn(fadeOut), Is.False);
        }

        [Test]
        public void EveryLayerFadesAtTwiceItsOldDistance()
        {
            Assert.That(FoliageDistances.Scale, Is.EqualTo(2f));
            Assert.That(FoliageDistances.Grass(true), Is.EqualTo(800f));
            Assert.That(FoliageDistances.Grass(false), Is.EqualTo(440f));
            Assert.That(FoliageDistances.GroundCover(true), Is.EqualTo(600f));
            Assert.That(FoliageDistances.GroundCover(false), Is.EqualTo(360f));
            Assert.That(FoliageDistances.Bushes(true), Is.EqualTo(840f));
            Assert.That(FoliageDistances.Bushes(false), Is.EqualTo(480f));
            Assert.That(FoliageDistances.Underwater(true), Is.EqualTo(920f));
            Assert.That(FoliageDistances.Underwater(false), Is.EqualTo(560f));
            Assert.That(FoliageDistances.Detail(), Is.EqualTo(350f));
            Assert.That(FoliageDistances.Vines(true), Is.EqualTo(760f));
            Assert.That(FoliageDistances.Vines(false), Is.EqualTo(480f));
            Assert.That(FoliageDistances.JointPlants(true), Is.EqualTo(480f));
            Assert.That(FoliageDistances.JointPlants(false), Is.EqualTo(300f));
            // the before/after check's 1x is the pre-B141 table
            Assert.That(FoliageDistances.Grass(true, 1f), Is.EqualTo(400f));
            Assert.That(FoliageDistances.Detail(1f), Is.EqualTo(175f));
        }

        [Test]
        public void DistanceScaleClampsAndRejectsNonFiniteValues()
        {
            Assert.That(FoliageDistances.ClampScale(1.5f), Is.EqualTo(1.5f));
            Assert.That(FoliageDistances.ClampScale(0f), Is.EqualTo(FoliageDistances.MinScale));
            Assert.That(FoliageDistances.ClampScale(-3f), Is.EqualTo(FoliageDistances.MinScale));
            Assert.That(FoliageDistances.ClampScale(100f), Is.EqualTo(FoliageDistances.MaxScale));
            Assert.That(FoliageDistances.ClampScale(float.NaN), Is.EqualTo(FoliageDistances.Scale));
            Assert.That(FoliageDistances.ClampScale(float.PositiveInfinity), Is.EqualTo(FoliageDistances.Scale));
            Assert.That(FoliageDistances.ClampScale(float.NegativeInfinity), Is.EqualTo(FoliageDistances.Scale));

            Assert.That(FoliageDistances.ParseScale(null), Is.EqualTo(FoliageDistances.Scale));
            Assert.That(FoliageDistances.ParseScale(""), Is.EqualTo(FoliageDistances.Scale));
            Assert.That(FoliageDistances.ParseScale("nope"), Is.EqualTo(FoliageDistances.Scale));
            Assert.That(FoliageDistances.ParseScale("NaN"), Is.EqualTo(FoliageDistances.Scale));
            Assert.That(FoliageDistances.ParseScale("Infinity"), Is.EqualTo(FoliageDistances.Scale));
            Assert.That(FoliageDistances.ParseScale("-1"), Is.EqualTo(FoliageDistances.Scale));
            Assert.That(FoliageDistances.ParseScale("0"), Is.EqualTo(FoliageDistances.Scale));
            Assert.That(FoliageDistances.ParseScale("0.1"), Is.EqualTo(FoliageDistances.MinScale));
            Assert.That(FoliageDistances.ParseScale("20"), Is.EqualTo(FoliageDistances.MaxScale));
            Assert.That(FoliageDistances.ParseScale("1.5"), Is.EqualTo(1.5f));
        }

        [Test]
        public void BattleParkKeepsFieldFoliageAcrossBattleAndResumesOnSameParts()
        {
            const string field = "/map/bsil/bsil07/";
            const string otherField = "/map/bsil/bsil06/";
            const string battle = "/btlmap/bsil/bsil07_a/";
            const string battle2 = "/btlmap/bsil/bsil07_b/";

            // Entering battle from a ready field room with matching parked map -> Park
            Assert.That(FoliageBattlePark.ShouldPark(
                legacyRebuild: false, activeRoom: field, activeReady: true, hasBuiltLayer: true,
                settingUp: false, waitingForVisible: false, nextRoom: battle,
                worldParkedRoom: field, worldParkedPartsMatch: true, buildConfigMatches: true), Is.True);

            // Legacy flag, mid-setup, waiting for visibility, nothing built, non-battle room, or mismatched park -> do not park
            Assert.That(FoliageBattlePark.ShouldPark(true, field, true, true, false, false, battle, field, true, true), Is.False);
            Assert.That(FoliageBattlePark.ShouldPark(false, field, false, true, false, false, battle, field, true, true), Is.False);
            Assert.That(FoliageBattlePark.ShouldPark(false, field, true, false, false, false, battle, field, true, true), Is.False);
            Assert.That(FoliageBattlePark.ShouldPark(false, field, true, true, true, false, battle, field, true, true), Is.False);
            Assert.That(FoliageBattlePark.ShouldPark(false, field, true, true, false, true, battle, field, true, true), Is.False);
            Assert.That(FoliageBattlePark.ShouldPark(false, field, true, true, false, false, otherField, field, true, true), Is.False);
            Assert.That(FoliageBattlePark.ShouldPark(false, field, true, true, false, false, battle, otherField, true, true), Is.False);
            Assert.That(FoliageBattlePark.ShouldPark(false, field, true, true, false, false, battle, field, false, true), Is.False);
            Assert.That(FoliageBattlePark.ShouldPark(false, field, true, true, false, false, battle, field, true, false), Is.False);

            // While in battle and StateView3D still holds the parked field map -> StayParked
            Assert.That(FoliageBattlePark.StepParked(field, battle, false, field, true, true), Is.EqualTo(FoliageParkAction.StayParked));

            // Returning to the exact parked field map (win, flee, auto battle, same-room load) -> Resume immediately
            Assert.That(FoliageBattlePark.StepParked(field, field, true, battle, false, true), Is.EqualTo(FoliageParkAction.Resume));

            // Fresh reload of same room (new parts reference, e.g. cold load) -> Evict so it rebuilds cleanly
            Assert.That(FoliageBattlePark.StepParked(field, field, false, battle, false, true), Is.EqualTo(FoliageParkAction.Evict));

            // Second battle arena evicts parked map in StateView3D -> Evict immediately (no orphaned GPU buffers)
            Assert.That(FoliageBattlePark.StepParked(field, battle2, false, battle, false, true), Is.EqualTo(FoliageParkAction.Evict));

            // Story battle ending in another field room or Game Over going to Opening/Title -> Evict
            Assert.That(FoliageBattlePark.StepParked(field, otherField, false, battle, false, true), Is.EqualTo(FoliageParkAction.Evict));
            Assert.That(FoliageBattlePark.StepParked(field, "/map/znkd/znkd00/", false, battle, false, true), Is.EqualTo(FoliageParkAction.Evict));

            // Foliage quality / build config changed during battle -> Evict
            Assert.That(FoliageBattlePark.StepParked(field, battle, false, field, true, buildConfigMatches: false), Is.EqualTo(FoliageParkAction.Evict));
        }

        [Test]
        public void BattleParkEvictsOnLookSwitchQuitLoadAndAllLayersOff()
        {
            const string field = "/map/bsil/bsil07/";
            const string battle = "/btlmap/bsil/bsil07_a/";

            // F7 look switch during battle -> Evict immediately
            Assert.That(FoliageBattlePark.StepParked(
                field, battle, false, field, true, buildConfigMatches: true,
                lookMatches: false, gameRunning: true, loadOrTitleActive: false, anyLayerWanted: true),
                Is.EqualTo(FoliageParkAction.Evict));

            // Game quit / stopped while in battle -> Evict immediately
            Assert.That(FoliageBattlePark.StepParked(
                field, battle, false, field, true, buildConfigMatches: true,
                lookMatches: true, gameRunning: false, loadOrTitleActive: false, anyLayerWanted: true),
                Is.EqualTo(FoliageParkAction.Evict));

            // Save load or Quit-to-Start-Screen during battle -> Evict immediately (even if same room returns transiently)
            Assert.That(FoliageBattlePark.StepParked(
                field, battle, false, field, true, buildConfigMatches: true,
                lookMatches: true, gameRunning: true, loadOrTitleActive: true, anyLayerWanted: true),
                Is.EqualTo(FoliageParkAction.Evict));
            Assert.That(FoliageBattlePark.StepParked(
                field, field, true, battle, false, buildConfigMatches: true,
                lookMatches: true, gameRunning: true, loadOrTitleActive: true, anyLayerWanted: true),
                Is.EqualTo(FoliageParkAction.Evict));

            // All layers turned Off during battle (e.g. PathDetail Off when Foliage was already Off) -> Evict
            Assert.That(FoliageBattlePark.StepParked(
                field, battle, false, field, true, buildConfigMatches: true,
                lookMatches: true, gameRunning: true, loadOrTitleActive: false, anyLayerWanted: false),
                Is.EqualTo(FoliageParkAction.Evict));

            // Transient field frame while leaving battle for a load or mid-load map change defers building foliage
            Assert.That(FoliageBattlePark.ShouldDeferBuildForLoad(loadAsked: true, loadActive: true, mapLoading: false), Is.True);
            Assert.That(FoliageBattlePark.ShouldDeferBuildForLoad(loadAsked: false, loadActive: true, mapLoading: true), Is.True);
            Assert.That(FoliageBattlePark.ShouldDeferBuildForLoad(loadAsked: false, loadActive: true, mapLoading: false), Is.False);
            Assert.That(FoliageBattlePark.ShouldDeferBuildForLoad(loadAsked: false, loadActive: false, mapLoading: true), Is.False);
        }

        [Test]
        public void ColdReturnCoverDoesNotDropDuringResultsClosingFadeOrVisibilityWaitHandoff()
        {
            // Interactive results (open and not closing, or opaque backdrop open) defers hold
            Assert.That(FoliageBattlePark.IsInteractiveResults(battleEndOpen: true, battleEndClosing: false, viewBackdropOpen: true, viewCovering: true), Is.True);
            Assert.That(FoliageBattlePark.IsInteractiveResults(battleEndOpen: true, battleEndClosing: false, viewBackdropOpen: false, viewCovering: true), Is.True);
            Assert.That(FoliageBattlePark.IsInteractiveResults(battleEndOpen: false, battleEndClosing: false, viewBackdropOpen: true, viewCovering: true), Is.True);

            // Closing states (0x1b/0x2b/6/7/8) and translucent GlassFade tail (viewCovering=true, backdropOpen=false) must NOT defer reveal hold
            Assert.That(FoliageBattlePark.IsInteractiveResults(battleEndOpen: true, battleEndClosing: true, viewBackdropOpen: false, viewCovering: true), Is.False);
            Assert.That(FoliageBattlePark.IsInteractiveResults(battleEndOpen: false, battleEndClosing: false, viewBackdropOpen: false, viewCovering: true), Is.False);
            Assert.That(FoliageBattlePark.IsInteractiveResults(battleEndOpen: false, battleEndClosing: false, viewBackdropOpen: false, viewCovering: false), Is.False);

            // Black cover held during visibility settle hands off seamlessly to FoliageRevealHold for the same room
            Assert.That(FoliageBattlePark.ShouldContinueWaitBlackCover(true, Bsil02, Bsil02, foliageShown: true), Is.True);
            // Never leaks across rooms, when not held, or in Classic / Foliage Off
            Assert.That(FoliageBattlePark.ShouldContinueWaitBlackCover(false, Bsil02, Bsil02, foliageShown: true), Is.False);
            Assert.That(FoliageBattlePark.ShouldContinueWaitBlackCover(true, Bsil02, Bsil00, foliageShown: true), Is.False);
            Assert.That(FoliageBattlePark.ShouldContinueWaitBlackCover(true, Bsil02, Bsil02, foliageShown: false), Is.False);
            Assert.That(FoliageBattlePark.ShouldContinueWaitBlackCover(true, "", "", foliageShown: true), Is.False);

            // End-to-end: after waitHeldBlack hands off covered=true (even though game fade ended at 3x), RevealHold engages
            var hold = new FoliageRevealHold();
            bool handoffCovered = FoliageBattlePark.ShouldContinueWaitBlackCover(true, Bsil02, Bsil02, foliageShown: true);
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: handoffCovered, allowed: true, now: 2.0), Is.EqualTo(Decision.Hold));
            Assert.That(hold.Holding, Is.True);
            Assert.That(hold.Step(Bsil02, settingUp: false, covered: false, allowed: true, now: 2.3), Is.EqualTo(Decision.Release));
        }

        [Test]
        public void SameRoomLoadAfterEvictionResetsRevealHoldEvenWhenPreviousRoomWasCleared()
        {
            var hold = new FoliageRevealHold();
            // Transient frame on Bsil02 after eviction left hold decided for Bsil02 while FoliageRuntime._room was ""
            Assert.That(hold.Step(Bsil02, settingUp: false, covered: true, allowed: true, now: 1.0), Is.EqualTo(Decision.None));
            Assert.That(FoliageBattlePark.ShouldResetRevealHoldOnBuild(previousRoom: "", revealHoldRoom: hold.Room, nextRoom: Bsil02), Is.True);
            if (FoliageBattlePark.ShouldResetRevealHoldOnBuild(previousRoom: "", revealHoldRoom: hold.Room, nextRoom: Bsil02))
                hold.Reset();
            // Fresh load build in Bsil02 under LoadCover engages RevealHold cleanly
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: true, allowed: true, now: 1.5), Is.EqualTo(Decision.Hold));
            Assert.That(hold.Holding, Is.True);
            Assert.That(hold.Step(Bsil02, settingUp: false, covered: true, allowed: true, now: 1.8), Is.EqualTo(Decision.Release));
        }

        [Test]
        public void RevealHoldResetAllowsSameRoomReloadAndCoveredRebuildToHold()
        {
            var hold = new FoliageRevealHold();
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: true, allowed: true, now: 1.0), Is.EqualTo(Decision.Hold));
            Assert.That(hold.Step(Bsil02, settingUp: false, covered: true, allowed: true, now: 1.2), Is.EqualTo(Decision.Release));
            // Without Reset, same room stays decided and cannot hold again
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: true, allowed: true, now: 1.3), Is.EqualTo(Decision.None));
            // After Reset (same-room reload or covered visibility rebuild), it engages a fresh hold cleanly
            hold.Reset();
            Assert.That(hold.Step(Bsil02, settingUp: true, covered: true, allowed: true, now: 1.4), Is.EqualTo(Decision.Hold));
            // Calling Reset while actively holding does not drop an active hold
            hold.Reset();
            Assert.That(hold.Holding, Is.True);
            Assert.That(hold.Step(Bsil02, settingUp: false, covered: true, allowed: true, now: 1.5), Is.EqualTo(Decision.Release));
        }
    }
}
