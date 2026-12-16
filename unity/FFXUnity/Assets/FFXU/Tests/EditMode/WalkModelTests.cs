// FFXU (lane B483, walk-model-mod): the walking-model rules: which model the leader shows for each member and
// outfit in both looks, which leaders are swapped, the cut-revert gate, pool keys and the choice's validation.
#nullable enable
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class WalkModelTests
    {
        [TearDown]
        public void TearDown() => WalkModel.ResetForTest();

        [Test]
        public void EveryMemberShowsTheirOwnModelOnTidus()
        {
            Assert.That(WalkModel.VisualFor("c001", "yuna", "", false, false, false), Is.EqualTo("c002"));
            Assert.That(WalkModel.VisualFor("c001", "auron", "", false, false, false), Is.EqualTo("c003"));
            Assert.That(WalkModel.VisualFor("c001", "kimahri", "", false, false, false), Is.EqualTo("c004"));
            Assert.That(WalkModel.VisualFor("c001", "wakka", "", false, false, false), Is.EqualTo("c005"));
            Assert.That(WalkModel.VisualFor("c001", "lulu", "", false, false, false), Is.EqualTo("c006"));
            Assert.That(WalkModel.VisualFor("c001", "rikku", "", false, false, false), Is.EqualTo("c007"));
            Assert.That(WalkModel.VisualFor("c001", "tidus", "", false, false, false), Is.Null, "Tidus on Tidus is no swap");
        }

        [Test]
        public void HighDetailFieldShowsTheMembersHdModelInRemasteredOnly()
        {
            Assert.That(WalkModel.VisualFor("c001", "yuna", "", highDetailField: true, classic: false, x2Available: false), Is.EqualTo("c102"));
            Assert.That(WalkModel.VisualFor("c001", "yuna", "", highDetailField: true, classic: true, x2Available: false), Is.EqualTo("c002"));
            // the game's own HD Tidus (a cutscene model) takes the member's HD model in either look
            Assert.That(WalkModel.VisualFor("c101", "auron", "", false, true, false), Is.EqualTo("c103"));
            // Tidus's own HD in the field is the high-detail setting's business, not this one's
            Assert.That(WalkModel.VisualFor("c001", "tidus", "", true, false, false), Is.Null);
        }

        [Test]
        public void OutfitsFollowTheCharacterModelsRules()
        {
            // the wedding dress is HD in Remastered, standard in Classic; it needs no FFX-2 data
            Assert.That(WalkModel.VisualFor("c001", "yuna", "wedding", false, false, false), Is.EqualTo("c121"));
            Assert.That(WalkModel.VisualFor("c001", "yuna", "wedding", false, true, false), Is.EqualTo("c043"));
            // FFX-2 outfits need the archive and are standard unless HD field models are on
            Assert.That(WalkModel.VisualFor("c001", "rikku", "x2-thief", false, false, true), Is.EqualTo("x2_c026"));
            Assert.That(WalkModel.VisualFor("c001", "rikku", "x2-thief", true, false, true), Is.EqualTo("x2_c202"));
            Assert.That(WalkModel.VisualFor("c001", "yuna", "x2-gunner", false, false, true), Is.EqualTo("x2_c001"));
        }

        [Test]
        public void AMissingOrFailedOutfitFallsBackToTheMembersOwnClothes()
        {
            Assert.That(WalkModel.VisualFor("c001", "rikku", "x2-thief", false, false, x2Available: false), Is.EqualTo("c007"));
            Assert.That(WalkModel.VisualFor("c001", "yuna", "wedding", false, false, true, outfitFailed: true), Is.EqualTo("c002"));
        }

        [Test]
        public void OnlyTheStorysTidusIsSwapped()
        {
            foreach (var story in new[] { "c002", "c102", "c007", "n001", "", "m001" })
                Assert.That(WalkModel.VisualFor(story, "auron", "", false, false, true), Is.Null, story);
            Assert.That(WalkModel.IsSwappableLeader("C001"), Is.True);
            Assert.That(WalkModel.IsSwappableLeader("c101"), Is.True);
            Assert.That(WalkModel.IsSwappableLeader("c002"), Is.False, "Via Purifico's Yuna keeps her own model");
        }

        [Test]
        public void ChoiceIsValidatedAndBumpsTheRevisionOnlyOnChange()
        {
            int r0 = WalkModel.Revision;
            Assert.That(WalkModel.TrySet("Yuna", "Wedding", "m", out _), Is.True);
            Assert.That(WalkModel.ChosenMember, Is.EqualTo("yuna"));
            Assert.That(WalkModel.ChosenOutfit, Is.EqualTo("wedding"));
            Assert.That(WalkModel.Owner, Is.EqualTo("m"));
            int r1 = WalkModel.Revision;
            Assert.That(r1, Is.GreaterThan(r0));
            Assert.That(WalkModel.TrySet("yuna", "wedding", "m", out _), Is.True);
            Assert.That(WalkModel.Revision, Is.EqualTo(r1), "the same choice again changes nothing");

            Assert.That(WalkModel.TrySet("seymour", null, "m", out var e1), Is.False);
            Assert.That(e1, Does.Contain("seymour"));
            Assert.That(WalkModel.TrySet("auron", "wedding", "m", out var e2), Is.False);
            Assert.That(e2, Does.Contain("auron"));
            Assert.That(WalkModel.ChosenMember, Is.EqualTo("yuna"), "a refused choice keeps the last one");

            Assert.That(WalkModel.TrySet("rikku", "ffx", "m", out _), Is.True);
            Assert.That(WalkModel.ChosenOutfit, Is.EqualTo(""));
            Assert.That(WalkModel.TrySet(null, null, "m", out _), Is.True);
            Assert.That(WalkModel.Chosen, Is.False);
            Assert.That(WalkModel.Owner, Is.Null);
        }

        [Test]
        public void ResetPutsTheStorysLeaderBack()
        {
            WalkModel.TrySet("lulu", null, "m", out _);
            WalkModel.Reset();
            Assert.That(WalkModel.Chosen, Is.False);
            Assert.That(WalkModel.Visual("c001", false, false, false), Is.Null);
        }

        [Test]
        public void CrossCharacterIsTwoDifferentPartyModels()
        {
            Assert.That(WalkModel.IsCrossCharacter("c001", "c002"), Is.True);
            Assert.That(WalkModel.IsCrossCharacter("c001", "c107"), Is.True);
            Assert.That(WalkModel.IsCrossCharacter("c001", "c101"), Is.False, "Tidus's HD swap is the same character");
            Assert.That(WalkModel.IsCrossCharacter("c002", "c102"), Is.False);
            // review (B483): an outfit walked on Tidus is another character's model too (Yuna's, Rikku's): it is posed on
            // another member's motions (hair hangs, unmapped cloth hangs) like the member's own clothes
            Assert.That(WalkModel.IsCrossCharacter("c001", "x2_c001"), Is.True);
            Assert.That(WalkModel.IsCrossCharacter("c001", "c121"), Is.True);
            Assert.That(WalkModel.IsCrossCharacter("c101", "x2_c202"), Is.True);
            // the Character models setting's outfits stay on their own member: not another character
            Assert.That(WalkModel.IsCrossCharacter("c002", "x2_c001"), Is.False);
            Assert.That(WalkModel.IsCrossCharacter("c002", "c043"), Is.False);
            Assert.That(WalkModel.IsCrossCharacter("c007", "x2_c026"), Is.False);
            Assert.That(WalkModel.IsCrossCharacter("c001", "c999"), Is.False, "not a party model");
        }

        [Test]
        public void AChangeOfChoiceKeepsAnyWalkerUntilTheNextIsReady()
        {
            Assert.That(WalkModel.IsWalkerOf("c001", "c002"), Is.True);
            Assert.That(WalkModel.IsWalkerOf("c001", "c043"), Is.True, "outfit to outfit draws no Tidus between");
            Assert.That(WalkModel.IsWalkerOf("c101", "x2_c202"), Is.True);
            Assert.That(WalkModel.IsWalkerOf("c001", ""), Is.False);
            Assert.That(WalkModel.IsWalkerOf("c002", "c003"), Is.False, "only Tidus is ever walked as someone else");
        }

        [Test]
        public void PoolKeysAreBuiltOnceForEveryPair()
        {
            string? k = WalkModel.PoolKey("c001", "c003");
            Assert.That(k, Is.EqualTo("c001>c003"));
            Assert.That(ReferenceEquals(k, WalkModel.PoolKey("c001", "c003")), Is.True, "no string per frame");
            Assert.That(WalkModel.PoolKey("c101", "x2_c202"), Is.EqualTo("c101>x2_c202"));
            Assert.That(WalkModel.PoolKey("c002", "c003"), Is.Null);
            Assert.That(WalkModel.PoolKey("c001", "c001"), Is.Null);
        }

        [Test]
        public void GateShowsTheChoiceWhileThePlayerControlsAndUntilTheFirstCutAfter()
        {
            var g = new WalkModel.Gate();
            Assert.That(g.Step(false, false, false, false, "bsil00"), Is.False, "a room that opens on a cutscene starts on the story's leader");
            Assert.That(g.Step(true, false, false, false, "bsil00"), Is.True);
            // a talk: control goes, the field camera stays: the walker stays
            Assert.That(g.Step(false, false, false, false, "bsil00"), Is.True);
            // the scene cuts: the story's Tidus is back
            Assert.That(g.Step(false, false, false, true, "bsil00"), Is.False);
            Assert.That(g.Step(false, false, false, false, "bsil00"), Is.False);
            Assert.That(g.Step(true, false, false, false, "bsil00"), Is.True, "control back: the walker is back");
        }

        [Test]
        public void GateKeepsTheWalkerAcrossARoomChangeAndDropsItInBattle()
        {
            var g = new WalkModel.Gate();
            g.Step(true, false, false, false, "bsil00");
            // the room change: no control, a cut, a map change, a new level: the walker walks on into the next room
            Assert.That(g.Step(false, false, true, true, "bsil00"), Is.True);
            Assert.That(g.Step(false, false, false, true, "bsil01"), Is.True, "the new room's first cut is not a scene cut");
            Assert.That(g.Step(true, false, false, false, "bsil01"), Is.True);
            Assert.That(g.Step(false, true, false, true, "btl"), Is.False, "battle draws the game's own party");
            Assert.That(g.Step(true, false, false, true, "bsil01"), Is.True);
            g.Reset();
            Assert.That(g.On, Is.False);
        }

        [Test]
        public void TheWalkerStaysUntilTheStorysLeaderIsPosed()
        {
            // review (B483): a room entered as the walker has no story Tidus posed; the first cut of its scene must not
            // draw the leader as an empty node while he loads
            Assert.That(WalkModel.KeepsWalker(battle: false, walkerOnSlot: true, storyReady: false, storyFailed: false, heldFrames: 0),
                Is.True, "the cut hands back only once Tidus is ready");
            Assert.That(WalkModel.KeepsWalker(false, true, storyReady: true, false, 0), Is.False, "Tidus is ready: he is drawn");
            Assert.That(WalkModel.KeepsWalker(battle: true, true, false, false, 0), Is.False, "battle draws its own party at once");
            Assert.That(WalkModel.KeepsWalker(false, walkerOnSlot: false, false, false, 0), Is.False, "nothing to keep");
            Assert.That(WalkModel.KeepsWalker(false, true, false, storyFailed: true, 0), Is.False, "a model that cannot load is not waited for");
            Assert.That(WalkModel.KeepsWalker(false, true, false, false, WalkModel.MaxHandBackFrames), Is.False, "the wait is capped");
            Assert.That(WalkModel.KeepsWalker(false, true, false, false, WalkModel.MaxHandBackFrames - 1), Is.True);
        }

        [Test]
        public void MinigamesDrawTheStorysLeaderAndKeepTheGate()
        {
            Assert.That(WalkModel.IsMinigame(0), Is.False);
            Assert.That(WalkModel.IsMinigame(0x00010203u), Is.True, "the reason is the low byte; worker and pad above it");
            Assert.That(WalkModel.IsMinigame(0xffff0000u), Is.False);
            var g = new WalkModel.Gate();
            Assert.That(g.Step(true, false, false, false, "kino01"), Is.True);
            Assert.That(g.Step(true, false, false, false, "kino01", minigame: true), Is.False, "a game clock, the conveyor...");
            Assert.That(g.Step(true, false, false, false, "kino01"), Is.True, "the walker is back after it");
        }

        [Test]
        public void ReportBumpsItsRevisionOnlyOnChange()
        {
            int r0 = WalkModel.ShownRevision;
            WalkModel.Report("c001", "c002", WalkModel.StatusShown);
            int r1 = WalkModel.ShownRevision;
            Assert.That(r1, Is.GreaterThan(r0));
            WalkModel.Report("c001", "c002", WalkModel.StatusShown);
            Assert.That(WalkModel.ShownRevision, Is.EqualTo(r1));
        }
    }
}
