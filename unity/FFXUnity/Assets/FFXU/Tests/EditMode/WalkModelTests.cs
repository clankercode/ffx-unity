// FFXU (lane B483, walk-model-mod): the walking-model rules: which model the leader shows for each member and
// outfit in both looks, which leaders are swapped, the cut-revert gate, pool keys and the choice's validation.
#nullable enable
using System.IO;
using System.Linq;
using FFXU.Runtime;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class WalkModelTests
    {
        [TearDown]
        public void TearDown()
        {
            WalkModel.ResetForTest();
            ReserveIdle.ResetForTests();
        }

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

            Assert.That(WalkModel.TrySet("shelinda", null, "m", out var e1), Is.False);
            Assert.That(e1, Does.Contain("shelinda").And.EndWith("braska, yunalesca, cid, kinoc, botta)"));
            Assert.That(WalkModel.TrySet("yunalesca", null, "m", out e1, WalkModel.Api71Members), Is.False, "a mod at API 71 knows three of the story");
            Assert.That(e1, Does.EndWith("rikku, seymour, jecht, braska)"));
            Assert.That(WalkModel.TrySet("seymour", null, "m", out e1, WalkModel.PartyMembers), Is.False, "a mod below API 71 knows the party alone");
            Assert.That(e1, Is.EqualTo("no member 'seymour' (tidus, yuna, auron, wakka, lulu, kimahri, rikku)"));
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

        /// <summary>Lane B618: the people of the story who can be walked as beside the party, and what each needs for it. Yunalesca
        /// has no run in the game: she walks, faster (the last number is her walk's).</summary>
        private static readonly (string Id, int Key, string Model, string Motions, int Stand, int Walk, int Run)[] People =
        {
            ("seymour", 8, "c008", "c008", 0x103e, 0x1050, 0x103f), ("jecht", 0x20EE, "n238", "k505", 0x1004, 0x1005, 0x1006),
            ("braska", 0x20FA, "n250", "k503", 0x1002, 0x1003, 0x1004), ("yunalesca", 0x20F8, "n248", "k502", 0x100c, 0x100d, 0x100d),
            ("cid", 0x2101, "n257", "k504", 0x1008, 0x1009, 0x100a), ("kinoc", 0x211B, "n283", "k006", 0x1002, 0x1001, 0x1000),
            ("botta", 0x20AF, "n175", "k004", 0x1001, 0x1002, 0x101c),
        };

        [Test]
        public void TheStorysPeopleWalkInTheirOwnModelWithTheirOwnMoves()
        {
            foreach (var p in People)
            {
                Assert.That(WalkModel.TryByKey(p.Key, out var member), Is.True, p.Id);
                Assert.That((member.Id, member.Standard, member.Motions), Is.EqualTo((p.Id, p.Model, p.Motions)));
                Assert.That(WalkModel.VisualFor("c001", p.Id, "", false, false, false), Is.EqualTo(p.Model));
                string hd = p.Key == 8 ? "c108" : p.Model; // the others' only model is a detailed one
                Assert.That(WalkModel.VisualFor("c001", p.Id, "", true, false, false), Is.EqualTo(hd));
                foreach (string shown in new[] { p.Model, hd })
                {
                    Assert.That(WalkModel.CharacterOf(shown), Is.EqualTo(p.Key), shown);
                    Assert.That(WalkModel.IsCrossCharacter("c001", shown), Is.True, "posed through the canonical rig: " + shown);
                    Assert.That(WalkModel.IsCrossCharacter(p.Model, shown), Is.False, "in a scene of their own: " + shown);
                    Assert.That(WalkModel.PoolKey("c001", shown), Is.EqualTo("c001>" + shown));
                    Assert.That(WalkModel.IsWalkerOf("c101", shown), Is.True);
                    Assert.That(WalkModel.WalkerHiddenParts(shown, true) | WalkModel.WalkerHiddenParts(shown, false), Is.Zero);
                    foreach (var (tidus, own) in new[] { (0x1040, p.Stand), (0x1094, p.Walk), (0x1093, p.Run) })
                    {
                        Assert.That(WalkModel.TryOwnMotion(shown, Tidus(tidus), out string model, out int motion), Is.True, shown);
                        Assert.That((model, motion), Is.EqualTo((p.Model, own)), "the skeleton is the model's own");
                        Assert.That(WalkModel.MotionsOf(model), Is.EqualTo(p.Motions), "and the clip where the game keeps it");
                    }
                    Assert.That(WalkModel.TryOwnRest(shown, WalkModel.PoseSet.Battle, out string rest, out int at), Is.True, shown);
                    Assert.That((rest, at), Is.EqualTo((p.Model, p.Key == 8 ? 0x1000 : p.Stand)), "without a battle idle they rest in their stand");
                }
            }
            Assert.That(WalkModel.MotionsOf("c002"), Is.EqualTo("c002"));
            Assert.That(WalkModel.Members.Skip(WalkModel.PartyMembers).Select(m => m.Id), Is.EqualTo(People.Select(p => p.Id)), "and nobody else");
            foreach (int none in new[] { 0, -1, 9, 0x20F7, 0x2085, 0x120EE }) Assert.That(WalkModel.TryByKey(none, out _), Is.False, none.ToString());
        }

        /// <summary>The clip of a walker whose motions are a shared skeleton group's is read from that group, for the walker's own
        /// bones: read as the group numbers them, Cid, Kinoc and Botta come out twisted.</summary>
        [Test]
        public void ASharedSkeletonsClipIsReadFromItsGroupForTheWalkersBones()
        {
            var asked = new System.Collections.Generic.List<string>();
            ReserveIdle.ReadOverride = (model, motion) => { asked.Add($"{model} {motion:x4}"); return System.Array.Empty<byte>(); };
            ReserveIdle.WornReadOverride = (wearer, owner, motion) => { asked.Add($"{wearer} {owner} {motion:x4}"); return System.Array.Empty<byte>(); };
            WalkModel.WalkerClips("n238", Tidus(0x1093), true, null, out _, out _, out _, out _);
            Assert.That(asked, Is.EqualTo(new[] { "n238 k505 1006", "n238 k505 1004" }), "the run, and with none the stand to rest in");
            asked.Clear();
            WalkModel.WalkerClips("n248", Tidus(0x1093), true, null, out _, out _, out _, out _);
            Assert.That(asked, Is.EqualTo(new[] { "n248 k502 100d", "n248 k502 100c" }), "who has no run walks");
            asked.Clear();
            WalkModel.WalkerClips("c008", Tidus(0x1093), true, null, out _, out _, out _, out _);
            Assert.That(asked, Is.EqualTo(new[] { "c008 103f", "c008 1000" }), "motions of one's own are read as they are");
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

        // Lane B541 (owner, 2026-12-18: the walker changed back to Tidus at save spheres). A live census of talks,
        // chests, a save sphere and a story scene (developer saves 6 and 71; bsil00, bsvr00, sins04, bvyt04) found
        // every event alike frame by frame: control lost, the player flag cleared, the leader on its slot, a window,
        // a motion outside the field table (talk and chest 0x1107e, idle 0x10b8, the sphere's touch 0x1129a). B525's
        // window-and-motion rule read them all as scenes. Interactions never cut the camera or fade; a scene does.
        private static uint TidusMotion(int number) => 0x00010000u | (uint)number;

        [Test]
        public void ATalkChestOrPlatformBeatKeepsTheWalker()
        {
            var g = new WalkModel.Gate();
            Assert.That(g.Step(false, false, false, "bsil00"), Is.False, "a room that opens on a cutscene starts on the story's leader");
            Assert.That(g.Step(true, false, false, "bsil00"), Is.True);
            // a talk or chest beat, a platform ride: no control, no cut, no fade, however long
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks * 4; i++)
                Assert.That(g.Step(false, false, false, "bsil00"), Is.True, "talk/chest/platform beat");
            Assert.That(g.Step(true, false, false, "bsil00"), Is.True, "control back: the walker is back");
        }

        [Test]
        public void ASaveSphereKeepsTheWalkerThroughItsWindowAndItsSaveScreen()
        {
            var g = new WalkModel.Gate();
            g.Step(true, false, false, "bsvr00");
            // the touch: control lost, the player flag cleared, the sphere's choice window (census, bsvr00 worker 32)
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks * 4; i++)
                Assert.That(g.Step(false, false, false, "bsvr00"), Is.True, "touching the sphere");
            // the save screen (the game reports control with its menu up), closing it, control again
            Assert.That(g.Step(true, false, false, "bsvr00"), Is.True, "the save screen");
            Assert.That(g.Step(false, false, false, "bsvr00"), Is.True, "closing it");
            Assert.That(g.Step(true, false, false, "bsvr00"), Is.True, "back in the field");
        }

        [Test]
        public void AStorySceneHandsBackOnceItsCutOrItsFadeLasts()
        {
            var g = new WalkModel.Gate();
            g.Step(true, false, false, "bvyt04");
            // the census's story scene: control lost, a window, a scripted motion, then a fade
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks; i++)
                Assert.That(g.Step(false, false, false, "bvyt04", fading: true), Is.True, $"scene frame {i}: the fade may give control back");
            Assert.That(g.Step(false, false, false, "bvyt04", fading: true), Is.False, "the scene lasts: the story's Tidus is back");
            Assert.That(g.Step(false, false, false, "bvyt04"), Is.False, "and stays through the scene");
            Assert.That(g.Step(true, false, false, "bvyt04"), Is.True, "control back: the walker is back");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks; i++) g.Step(false, false, false, "bvyt04", cut: true);
            Assert.That(g.Step(false, false, false, "bvyt04"), Is.False, "a camera cut, then a scene that lasts");
        }

        [Test]
        public void AShortFadeOrAnotherRoomsFadeInIsNotAScene()
        {
            var g = new WalkModel.Gate();
            g.Step(true, false, false, "bsil00");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks - 1; i++)
                Assert.That(g.Step(false, false, false, "bsil00", fading: true), Is.True);
            Assert.That(g.Step(true, false, false, "bsil00"), Is.True, "control back inside the fade: no scene, no flash of Tidus");
            Assert.That(g.Step(false, false, false, "bsil00"), Is.True, "the next beat starts clean");
            // a room change: the new room fades in before the player controls anything there
            Assert.That(g.Step(false, false, true, "bsil00", fading: true), Is.True);
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks * 2; i++)
                Assert.That(g.Step(false, false, false, "bsil01", fading: true), Is.True, "the new room's fade-in");
            Assert.That(g.Step(true, false, false, "bsil01"), Is.True);
            // after a battle the field fades in without control first
            Assert.That(g.Step(false, true, false, "btl"), Is.False);
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks * 2; i++)
                Assert.That(g.Step(false, false, false, "bsil01", fading: true), Is.True, "the field's fade-in after the battle");
            Assert.That(g.Step(true, false, false, "bsil01"), Is.True);
            // a cut or a fade under the player's control (walking between camera zones) is direction for nobody
            Assert.That(g.Step(true, false, false, "bsil01", cut: true, fading: true), Is.True);
        }

        [Test]
        public void AShortFadeTailAtTheStartOfATalkDoesNotHandBack()
        {
            // reviewer, x-left sphere run 20261218-154328: the player talks to the sphere on the room-entry
            // fade's last update. Control is lost while the fade still runs for one update, then it ends:
            // a beat of a talk, not a scene. The gate must not hand back 15 updates later.
            var g = new WalkModel.Gate();
            Assert.That(g.Step(true, false, false, "bsvr00", fading: true), Is.True, "the room's fade-in runs under control");
            Assert.That(g.Step(false, false, false, "bsvr00", fading: true), Is.True, "one no-control update, the fade's tail");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks * 4; i++)
                Assert.That(g.Step(false, false, false, "bsvr00"), Is.True,
                    $"the talk runs on with no fade, tick {i}");
            Assert.That(g.Step(true, false, false, "bsvr00"), Is.True, "control back");
            // a fade that does last still hands back afterwards
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks; i++)
                Assert.That(g.Step(false, false, false, "bsvr00", fading: true), Is.True, $"a sustained fade, tick {i}");
            Assert.That(g.Step(false, false, false, "bsvr00", fading: true), Is.False, "and that one is a scene");
        }

        [Test]
        public void ASceneIsACutOrAFadeWhileThePlayerHasNoControl()
        {
            Assert.That(WalkModel.IsScene(playerControl: false, cut: true, fading: false), Is.True);
            Assert.That(WalkModel.IsScene(false, false, fading: true), Is.True);
            Assert.That(WalkModel.IsScene(false, cut: false, fading: false), Is.False, "a talk, a chest, a save sphere, a platform ride");
            Assert.That(WalkModel.IsScene(true, cut: true, fading: true), Is.False, "under control: never");
        }

        [Test]
        public void AWalkedExitKeepsTheWalkerIntoTheNextRoom()
        {
            var g = new WalkModel.Gate();
            g.Step(true, false, false, "bsil00");
            // walking into an exit: control lost, the screen fades out for long enough to hand back
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks; i++)
                Assert.That(g.Step(false, false, false, "bsil00", fading: true), Is.True, $"fade-out tick {i}");
            Assert.That(g.Step(false, false, false, "bsil00", fading: true), Is.False, "a fade without control");
            // ... until the map changes: that was an exit, not a scene
            Assert.That(g.Step(false, false, true, "bsil00"), Is.False, "the update of the change itself");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks * 4; i++)
                Assert.That(g.Step(false, false, false, "bsil01", fading: true), Is.True,
                    $"the next room's fade-in, tick {i}");
            Assert.That(g.Step(true, false, false, "bsil01"), Is.True);
        }

        [Test]
        public void ACutsHandBackABattleOrATimeOutMakesTheFadeFinal()
        {
            var g = new WalkModel.Gate();
            g.Step(true, false, false, "bsil00");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks; i++) g.Step(false, false, false, "bsil00", cut: true);
            Assert.That(g.Step(false, false, false, "bsil00"), Is.False);
            Assert.That(g.Step(false, false, true, "bsil00"), Is.False);
            Assert.That(g.Step(false, false, false, "bsil01"), Is.False,
                "a scene's cut is not undone by the room it ends in");
            // a fade, then a battle before any room to walk into: the scene goes on without the walker
            var h = new WalkModel.Gate();
            h.Step(true, false, false, "sin010");
            for (int i = 0; i <= WalkModel.Gate.ConfirmTicks; i++) h.Step(false, false, false, "sin010", fading: true);
            Assert.That(h.Step(false, true, false, "btl"), Is.False);
            Assert.That(h.Step(false, false, false, "sin010"), Is.False, "after the battle");
            // a fade's hand-back nobody follows with a room change: final after ExitTicks
            var k = new WalkModel.Gate();
            k.Step(true, false, false, "bvyt04");
            for (int i = 0; i <= WalkModel.Gate.ConfirmTicks; i++) k.Step(false, false, false, "bvyt04", fading: true);
            for (int i = 0; i < WalkModel.Gate.ExitTicks; i++)
                Assert.That(k.Step(false, false, false, "bvyt04"), Is.False, $"after the fade, tick {i}");
            Assert.That(k.Step(false, false, false, "bvyt05"), Is.False, "too late to be an exit");
        }

        [Test]
        public void TheGateCountsGameUpdatesNotDrawnFrames()
        {
            var g = new WalkModel.Gate();
            const uint u = 100;
            Assert.That(g.Step(true, false, false, "bvyt04", false, false, update: u, minigameState: 0), Is.True);
            // between two updates the same one is drawn many times (a fast frame rate, a paused game): one tick
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks * 4; i++)
                Assert.That(g.Step(false, false, false, "bvyt04", false, true, update: u, minigameState: 0), Is.True,
                    "one update is one tick");
            for (int t = 1; t <= WalkModel.Gate.ConfirmTicks; t++)
                Assert.That(g.Step(false, false, false, "bvyt04", false, true, update: u + (uint)t, minigameState: 0),
                    Is.True, $"update {t}");
            Assert.That(g.Step(false, false, false, "bvyt04", false, true, update: u + (uint)WalkModel.Gate.ConfirmTicks + 1,
                minigameState: 0), Is.False, "15 updates without control after the fade began");
            // updates skipped between two drawn frames (a slow frame, a faster game) count as that many
            var h = new WalkModel.Gate();
            h.Step(true, false, false, "bvyt04", false, false, update: u, minigameState: 0);
            h.Step(false, false, false, "bvyt04", false, true, update: u + 1, minigameState: 0);
            Assert.That(h.Step(false, false, false, "bvyt04", false, true, update: u + 16, minigameState: 0), Is.False,
                "15 updates, drawn once");
        }

        [Test]
        public void GateKeepsTheWalkerAcrossARoomChangeAndDropsItInBattle()
        {
            var g = new WalkModel.Gate();
            g.Step(true, false, false, "bsil00");
            // the room change: no control, a cut, a map change, a new level: the walker walks on into the next room
            Assert.That(g.Step(false, false, true, "bsil00"), Is.True);
            Assert.That(g.Step(false, false, false, "bsil01"), Is.True, "the new room's entry beat is not a scene");
            Assert.That(g.Step(true, false, false, "bsil01"), Is.True);
            Assert.That(g.Step(false, true, false, "btl"), Is.False, "battle draws the game's own party");
            Assert.That(g.Step(true, false, false, "bsil01"), Is.True);
            g.Reset();
            Assert.That(g.On, Is.False);
        }

        [Test]
        public void EndsWalkerOnlyForANoControlSameRoomScene()
        {
            Assert.That(WalkModel.EndsWalker(false, false, true, true), Is.True);
            Assert.That(WalkModel.EndsWalker(true, false, true, true), Is.False, "control on: never");
            Assert.That(WalkModel.EndsWalker(false, true, true, true), Is.False, "a map change keeps it");
            Assert.That(WalkModel.EndsWalker(false, false, false, true), Is.False, "a new room keeps it");
            Assert.That(WalkModel.EndsWalker(false, false, true, false), Is.False, "no scene: a chest/platform/talk beat keeps it");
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
        public void MinigameReasonsAreReadFromTheLowByte()
        {
            Assert.That(WalkModel.IsMinigame(0), Is.False);
            Assert.That(WalkModel.IsMinigame(0x00010203u), Is.True, "the reason is the low byte; worker and pad above it");
            Assert.That(WalkModel.IsMinigame(0xffff0000u), Is.False);
            for (uint reason = 1; reason <= 9; reason++)
                Assert.That(WalkModel.IsMinigame(reason), Is.True, $"reason {reason}");
            Assert.That(WalkModel.IsMinigame(WalkModel.LightningReason), Is.False, "the lightning dodge is field walking");
            Assert.That(WalkModel.IsMinigame(0xffff000au), Is.False, "worker/pad bits above the byte do not matter");
        }

        // Lane B573 (owner, 2026-12-20, sins05: "player model flickers between tidus and rikku here"): Sin's icicle
        // challenge loop (reason 7, state 0x00070007) runs while the player walks Tidus with control, and it
        // toggles. Census of the native reasons (minigame.rs, MinigameSpeed.ReasonName): the field reasons the
        // player walks Tidus through are 5 (the butterfly and cactuar hunts on foot), 7 (Gagazet's ring throw,
        // Sin's icicles), 8 (the Macalania Temple patrol), 9 (the Bevelle conveyor) and 10 (the lightning dodge);
        // the games that take the leader over swap its model (5's chocobo trainer and Remiem race: f051) or are
        // battles (2, 4, blitzball 3/6). Review (B573): only reason 1 (the Jecht Shot's raw-pad loop, which plays
        // the story's Tidus) is read, and it drops the walker; 3 (the PC port's own booster-off maps: blitzball's
        // pool, the chase of Sin, Home's escape) is not. Blitzball gives way by its event (the battle status, as
        // DecideWalk reads it); the chase of Sin and Home's escape swap no model, so the walker stays there while
        // the player walks Tidus, as in any field room (not run live: no developer save is on those maps).
        private const uint ChallengeLoop = 0x00070007u;

        [Test]
        public void ABackgroundLoopWithControlKeepsTheWalker()
        {
            for (uint reason = 0; reason <= 11; reason++)
            {
                // the one reason that is not a loop the player walks Tidus through (TheJechtShotDropsTheWalkerWhateverThePlayerFlagSays)
                if (reason == WalkModel.RawPadReason) continue;
                uint state = 0x00070000u | reason;
                var gate = new WalkModel.Gate();
                Assert.That(gate.Step(true, false, false, "sins05", false, false, state), Is.True);
                Assert.That(WalkModel.Decide(true, gate.On, false, gate.RawPad, state, "c001"), Is.EqualTo(WalkModel.StatusShown),
                    $"Tidus walked with control through reason {reason}");
                Assert.That(WalkModel.Decide(true, gate.On, false, gate.RawPad, state, "c101"), Is.EqualTo(WalkModel.StatusShown),
                    $"HD Tidus, reason {reason}");
            }
            var g = new WalkModel.Gate();
            Assert.That(g.Step(true, false, false, "sins05"), Is.True);
            // the loop's beats: control held, no cut, no fade, however long
            for (int i = 0; i < 300; i++)
                Assert.That(WalkModel.Decide(true, g.Step(true, false, false, "sins05", false, false, ChallengeLoop), false,
                    g.RawPad, ChallengeLoop, "c001"), Is.EqualTo(WalkModel.StatusShown), $"update {i}");
        }

        [Test]
        public void ARealMinigameDropsTheWalker()
        {
            // the Calm Lands trainer and the Remiem race (reason 5): the leader is the chocobo f051, rider and all
            Assert.That(WalkModel.Decide(true, true, false, false, 0x00000005u, "f051"), Is.EqualTo(WalkModel.StatusMinigame));
            Assert.That(WalkModel.Decide(true, true, false, false, 0, "f051"), Is.EqualTo(WalkModel.StatusStory),
                "riding outside a game: the game's own chocobo and rider");
            // blitzball and battles draw the game's own party
            Assert.That(WalkModel.Decide(true, true, true, false, 0x00000003u, "c001"), Is.EqualTo(WalkModel.StatusBattle));
            Assert.That(WalkModel.Decide(true, true, true, false, 0, "c001"), Is.EqualTo(WalkModel.StatusBattle));
            // a story leader who is not Tidus, a story scene, no choice
            Assert.That(WalkModel.Decide(true, true, false, false, 0, "c002"), Is.EqualTo(WalkModel.StatusStory));
            Assert.That(WalkModel.Decide(true, false, false, false, ChallengeLoop, "c001"), Is.EqualTo(WalkModel.StatusStory),
                "the gate's scene wins");
            Assert.That(WalkModel.Decide(false, true, false, false, ChallengeLoop, "c001"), Is.EqualTo(WalkModel.StatusOff));
        }

        [Test]
        public void NoFlickerWhenTheMinigameStateToggles()
        {
            var g = new WalkModel.Gate();
            g.Step(true, false, false, "sins05");
            int changes = 0;
            string last = WalkModel.StatusShown;
            for (int i = 0; i < 400; i++)
            {
                uint state = i % 3 == 0 ? ChallengeLoop : 0u;
                // a beat without control now and then (an icicle hit), as the loop runs
                bool control = i % 50 >= 4;
                bool on = g.Step(control, false, false, "sins05", false, false, state);
                string verdict = WalkModel.Decide(true, on, false, g.RawPad, state, "c001");
                if (verdict != last) changes++;
                last = verdict;
            }
            Assert.That(changes, Is.Zero, "the walker never gives way while the state toggles");
        }

        /// <summary>Tidus's field walk (c001 move table), the motion a script's walk-in plays.</summary>
        private const uint FieldWalk = 0x00011094u;
        /// <summary>A scripted motion outside the field table (a scene's).</summary>
        private const uint SceneMotion = 0x00013010u;

        private static FFXU.Api.Actor Chr(ushort slot, ushort id, string model, bool player = false, byte hidden = 0,
            uint motion = FieldWalk) =>
            new FFXU.Api.Actor { Slot = slot, Id = id, Model = model, Player = player, Hidden = hidden, Motion = motion };

        private static FFXU.Api.Actor? Lead(WalkModel.LeaderTrack t, string room, params FFXU.Api.Actor[] actors) =>
            Lead(t, room, false, actors);

        private static FFXU.Api.Actor? Lead(WalkModel.LeaderTrack t, string room, bool walkIn, params FFXU.Api.Actor[] actors)
        {
            t.Begin(room);
            foreach (var a in actors) t.Offer(a);
            return t.End(walkIn);
        }

        [Test]
        public void ARoomChangeInSinKeepsTheWalker()
        {
            // owner, 2026-12-20, sins04 (build 270): sins09 to sins04, the leader walks in without control. The
            // report's snapshot: event si/sins0400 frame 34, no control, no fade, slot 0 Tidus (id 1, c001) with no
            // player flag. Nothing was flagged in sins04 yet, so no leader was found and Tidus was drawn.
            var track = new WalkModel.LeaderTrack();
            var g = new WalkModel.Gate();
            Assert.That(Lead(track, "sins09", Chr(0, 1, "c001", player: true), Chr(4, 0x2005, "n005"))!.Slot, Is.EqualTo(0));
            Assert.That(g.Step(true, false, false, "sins09"), Is.True);
            // the exit: control lost, the map changes, the new room cuts in and fades in while Tidus walks in
            Assert.That(g.Step(false, false, true, "sins09"), Is.True);
            for (int i = 0; i < 20; i++)
                Assert.That(g.Step(false, false, false, "sins04", cut: i == 0, fading: true), Is.True, $"fade-in {i}");
            for (int i = 0; i < 60; i++)
            {
                Assert.That(g.Step(false, false, false, "sins04"), Is.True, $"walk-in {i}");
                Assert.That(g.WalkIn, Is.True, $"a walked exit's walk-in, {i}");
                var leader = Lead(track, "sins04", g.WalkIn, Chr(2, 0x2010, "n010"), Chr(0, 1, "c001"));
                Assert.That(leader, Is.Not.Null, "the leader is found by the character id led before");
                Assert.That(leader!.Id, Is.EqualTo(1));
            }
            Assert.That(WalkModel.Decide(true, g.On, false, g.RawPad, ChallengeLoop, "c001"), Is.EqualTo(WalkModel.StatusShown),
                "no control yet in the new room: the walk-in keeps the walker");
            Assert.That(g.Step(true, false, false, "sins04"), Is.True, "control in the new room");
            Assert.That(g.WalkIn, Is.False, "control ends the walk-in");
        }

        [Test]
        public void TheOldRuleDrewTidusOnASinWalkIn()
        {
            // what the owner saw (build 270, sins04): without the walk-in carry the tracker finds no leader in a room
            // entered without control, so nothing is drawn as the walker
            var track = new WalkModel.LeaderTrack();
            Lead(track, "sins09", Chr(0, 1, "c001", player: true));
            Assert.That(Lead(track, "sins04", walkIn: false, Chr(0, 1, "c001")), Is.Null);
            Assert.That(Lead(track, "sins04", walkIn: true, Chr(0, 1, "c001")), Is.Not.Null);
        }

        [Test]
        public void AStorySceneThatFadesIntoAnotherRoomGetsTheStorysTidus()
        {
            // review (B573) 1a: a scene ends the walker with a fade, then the map changes; its next room is the scene's,
            // not a walk-in: no leader by id, so the story's Tidus is drawn
            var track = new WalkModel.LeaderTrack();
            var g = new WalkModel.Gate();
            Lead(track, "bvyt03", g.WalkIn, Chr(0, 1, "c001", player: true));
            Assert.That(g.Step(true, false, false, "bvyt03"), Is.True);
            int ticks = 0;
            // the scene: control lost, the fade holds until the confirm hands back; the scene goes on for seconds
            while (g.On && ticks < 400) { g.Step(false, false, false, "bvyt03", fading: true); ticks++; }
            Assert.That(g.On, Is.False, "the scene handed back");
            for (int i = 0; i < 200; i++) g.Step(false, false, false, "bvyt03", fading: i < 30);
            g.Step(false, false, true, "bvyt03", fading: true);
            for (int i = 0; i < 120; i++)
            {
                g.Step(false, false, false, "bvyt04", cut: i == 0, fading: i < 20);
                Assert.That(g.WalkIn, Is.False, $"no walk-in after a scene, {i}");
                Assert.That(Lead(track, "bvyt04", g.WalkIn, Chr(0, 1, "c001")), Is.Null, $"no leader by id, {i}");
            }
            // a scene whose fade changes the room at once looks like a walked exit to the gate (the walker is carried),
            // but the scene's Tidus plays the scene's motions, which no field move matches: no leader by id
            var h = new WalkModel.Gate();
            var t2 = new WalkModel.LeaderTrack();
            Lead(t2, "kami03", h.WalkIn, Chr(0, 1, "c001", player: true));
            h.Step(true, false, false, "kami03");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks + 5; i++) h.Step(false, false, false, "kami03", fading: true);
            h.Step(false, false, true, "kami03", fading: true);
            for (int i = 0; i < 60; i++)
            {
                h.Step(false, false, false, "kami04", fading: i < 20);
                Assert.That(Lead(t2, "kami04", h.WalkIn, Chr(0, 1, "c001", motion: SceneMotion)), Is.Null, $"scene motion, {i}");
            }
            // and a room entered long after control is never a walk-in
            var k = new WalkModel.Gate();
            k.Step(true, false, false, "kami03");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks + 5; i++) k.Step(false, false, false, "kami03", fading: true);
            for (int i = 0; i < WalkModel.Gate.WalkInReach + 10; i++) k.Step(false, false, false, "kami03");
            k.Step(false, false, true, "kami03");
            k.Step(false, false, false, "kami04", fading: true);
            Assert.That(k.WalkIn, Is.False, "control was too long ago for a walked exit");
        }

        [Test]
        public void TheSceneAfterABattleGetsTheStorysTidus()
        {
            // review (B573) 1b: a battle ends in an aftermath scene in the field; the battle reset the slot, and the
            // walker must not be found by its id there
            var track = new WalkModel.LeaderTrack();
            var g = new WalkModel.Gate();
            Lead(track, "sins04", g.WalkIn, Chr(0, 1, "c001", player: true));
            g.Step(true, false, false, "sins04");
            for (int i = 0; i < 30; i++) { g.Step(false, true, false, "btl_sinb"); Lead(track, "btl_sinb", g.WalkIn); }
            for (int i = 0; i < 200; i++)
            {
                g.Step(false, false, false, "sins04", cut: i == 40, fading: i < 15);
                Assert.That(g.WalkIn, Is.False, $"never a walk-in after a battle, {i}");
                Assert.That(Lead(track, "sins04", g.WalkIn, Chr(0, 1, "c001")), Is.Null, $"no leader by id, {i}");
            }
            Assert.That(g.Step(true, false, false, "sins04"), Is.True, "control back in the field: the walker");
            Assert.That(Lead(track, "sins04", g.WalkIn, Chr(0, 1, "c001", player: true)), Is.Not.Null);
        }

        [Test]
        public void AWalkInEndsAfterItsCapOrWithControl()
        {
            var g = new WalkModel.Gate();
            g.Step(true, false, false, "sins09");
            g.Step(false, false, true, "sins09");
            for (int i = 0; i < 30; i++) g.Step(false, false, false, "sins04", fading: true);
            Assert.That(g.WalkIn, Is.True, "a fade does not use up the walk-in");
            for (int i = 0; i < WalkModel.Gate.WalkInTicks - 1; i++) g.Step(false, false, false, "sins04");
            Assert.That(g.WalkIn, Is.True);
            g.Step(false, false, false, "sins04");
            Assert.That(g.WalkIn, Is.False, "capped: a long walk-in is a scene's, the id no longer leads");
            // an id-found slot leads only during the walk-in; once flagged, the slot leads again (a talk, a chest)
            var t = new WalkModel.LeaderTrack();
            Lead(t, "sins09", false, Chr(0, 1, "c001", player: true));
            Assert.That(Lead(t, "sins04", true, Chr(3, 1, "c001"))!.Slot, Is.EqualTo(3));
            Assert.That(Lead(t, "sins04", false, Chr(3, 1, "c001")), Is.Null, "an id-found slot only leads during the walk-in");
            Assert.That(Lead(t, "sins04", false, Chr(3, 1, "c001", player: true)), Is.Not.Null);
            Assert.That(Lead(t, "sins04", false, Chr(3, 1, "c001")), Is.Not.Null, "a flagged slot leads after a talk");
        }

        [Test]
        public void AHiddenActorIsNotTheLeaderById()
        {
            var t = new WalkModel.LeaderTrack();
            Lead(t, "sins09", false, Chr(0, 1, "c001", player: true));
            Assert.That(Lead(t, "sins04", true, Chr(5, 1, "c001", hidden: 1)), Is.Null);
            Assert.That(Lead(t, "sins04", true, Chr(5, 1, "c001", hidden: 1), Chr(2, 1, "c001"))!.Slot, Is.EqualTo(2));
            // once found by id, its slot leads only while it plays field moves
            Assert.That(Lead(t, "sins04", true, Chr(2, 1, "c001", motion: SceneMotion)), Is.Null);
        }

        /// <summary>The Jecht Shot's raw-pad loop as the native side reports it: reason 1, controller 1, worker 1.</summary>
        private const uint JechtShot = 0x00010001u;

        /// <summary>One field update with the gate: its step and this frame's verdict for the leader <paramref name="model"/>.</summary>
        private static string Shot(WalkModel.Gate g, bool control, uint state, string model = "c001") =>
            WalkModel.Decide(true, g.Step(control, false, false, "swin02", false, false, state), false, g.RawPad, state, model);

        [Test]
        public void TheJechtShotDropsTheWalkerWhateverThePlayerFlagSays()
        {
            // review (B573) 3: the raw-pad loop (reason 1) kicks the ball as the story's Tidus; nothing promises it a
            // cut or a lasting fade, so the reason itself drops the walker. The player flag is not read: no run of
            // swin00/swin02 shows whether the loop keeps it, and reading it would flicker if the loop cleared it
            // part-way (the owner, 2026-12-20, sins05)
            var g = new WalkModel.Gate();
            Assert.That(g.Step(true, false, false, "swin02"), Is.True, "walking the deck");
            // the game as an event plays it: control off, no cut, no fade (so the gate would keep the walker)
            Assert.That(Shot(g, false, JechtShot), Is.EqualTo(WalkModel.StatusMinigame), "the loop drops the walker at once");
            Assert.That(Shot(g, false, JechtShot, "c101"), Is.EqualTo(WalkModel.StatusMinigame), "HD Tidus");
            // between kicks and attempts the loop is gone and control is still not the player's: the story's Tidus stays
            for (int i = 0; i < 300; i++)
                Assert.That(Shot(g, false, i % 40 < 20 ? 0u : JechtShot), Is.EqualTo(WalkModel.StatusMinigame), $"update {i}");
            // the event is over: control back, the walker at once
            Assert.That(Shot(g, true, 0), Is.EqualTo(WalkModel.StatusShown), "control back: the walker");
            // the same loop seen while the player kept control (no event of the game is known to run one that way):
            // the drop lasts RawPadHold updates after the loop was last seen, then the walker
            var h = new WalkModel.Gate();
            h.Step(true, false, false, "swin02");
            Assert.That(Shot(h, true, JechtShot), Is.EqualTo(WalkModel.StatusMinigame));
            for (int i = 0; i < WalkModel.Gate.RawPadHold - 1; i++)
                Assert.That(Shot(h, true, 0), Is.EqualTo(WalkModel.StatusMinigame), $"update {i}: a kick's animation");
            Assert.That(Shot(h, true, 0), Is.EqualTo(WalkModel.StatusShown), "RawPadHold updates after the loop");
            // a scene in the shot (the gate off) draws the story's Tidus by the gate, whatever the reason says
            Assert.That(WalkModel.Decide(true, false, false, true, JechtShot, "c001"), Is.EqualTo(WalkModel.StatusMinigame));
            Assert.That(WalkModel.Decide(true, false, false, false, ChallengeLoop, "c001"), Is.EqualTo(WalkModel.StatusStory),
                "Sin's challenge loop is a scene there, not a mini-game");
            // only reason 1: another number in the reason's byte is no loop, nor is the lightning dodge's
            var k = new WalkModel.Gate();
            k.Step(true, false, false, "kami03");
            Assert.That(Shot(k, false, 0x00000011u), Is.EqualTo(WalkModel.StatusShown), "reason 17 is not reason 1");
            Assert.That(Shot(k, false, WalkModel.LightningReason), Is.EqualTo(WalkModel.StatusShown),
                "the lightning dodge's raw-pad loop is field walking");
            Assert.That(Shot(k, false, 0xffff0001u), Is.EqualTo(WalkModel.StatusMinigame),
                "worker and pad bits above the reason");
            // a battle or another room ends the drop
            var b = new WalkModel.Gate();
            b.Step(true, false, false, "swin02");
            Shot(b, false, JechtShot);
            b.Step(false, true, true, "btl_sw");
            Assert.That(b.RawPad, Is.False, "a battle ends it");
            var r = new WalkModel.Gate();
            r.Step(true, false, false, "swin02");
            Shot(r, false, JechtShot);
            r.Step(false, false, true, "swin03", false, true);
            Assert.That(r.RawPad, Is.False, "another room ends it");
        }

        [Test]
        public void TheJechtShotDropIsReadByTheUpdateTakingStep()
        {
            // the renderer steps the gate by the snapshot's update number (the eight-argument Step, review B573), not
            // tick by tick: the drop is read there too, and a frame that draws the same update again changes nothing
            var g = new WalkModel.Gate();
            uint update = 1;
            Assert.That(g.Step(true, false, false, "swin02", false, false, update++, 0), Is.True, "walking the deck");
            for (int i = 0; i < 300; i++)
            {
                uint state = i % 40 < 20 ? JechtShot : 0u;
                bool on = g.Step(false, false, false, "swin02", false, false, update, state);
                Assert.That(WalkModel.Decide(true, on, false, g.RawPad, state, "c001"), Is.EqualTo(WalkModel.StatusMinigame),
                    $"update {update}");
                Assert.That(g.Step(false, false, false, "swin02", false, false, update, 0), Is.True, "the same update, drawn again");
                Assert.That(g.RawPad, Is.True, $"update {update}, drawn again");
                update++;
            }
            Assert.That(g.Step(true, false, false, "swin02", false, false, update, 0), Is.True, "control back");
            Assert.That(g.RawPad, Is.False, "the walker");
            // seen under control at one update, frames drawn every third update: RawPadHold updates after it
            var h = new WalkModel.Gate();
            uint u = 1;
            h.Step(true, false, false, "swin02", false, false, u++, 0);
            Assert.That(h.Step(true, false, false, "swin02", false, false, u, JechtShot), Is.True);
            for (int k = 1; k < WalkModel.Gate.RawPadHold / 3; k++)
            {
                u += 3;
                h.Step(true, false, false, "swin02", false, false, u, 0);
                Assert.That(h.RawPad, Is.True, $"update {u}: held");
            }
            u += 3;
            h.Step(true, false, false, "swin02", false, false, u, 0);
            Assert.That(h.RawPad, Is.False, $"update {u}: RawPadHold updates after the loop");
        }

        [Test]
        public void ThePerFrameWalkRuleAllocatesNothing()
        {
            // review (B573) 4: the pure part of StateView3D.DecideWalk, once a frame: the gate's step, the leader
            // track over a room's actors and the verdict (the renderer's own work is measured by the live windows)
            var track = new WalkModel.LeaderTrack();
            var gate = new WalkModel.Gate();
            var actors = new[]
            {
                Chr(0, 1, "c001", player: true), Chr(4, 0x2005, "n005"), Chr(5, 0x2006, "n006"), Chr(6, 1, "c001", hidden: 1),
            };
            uint update = 1;
            Allocations.None("walk rule: one frame (gate, leader track, verdict)", () =>
            {
                bool on = gate.Step(true, false, false, "sins05", false, false, update++, ChallengeLoop);
                track.Begin("sins05");
                foreach (var a in actors) track.Offer(a);
                var leader = track.End(gate.WalkIn);
                string verdict = WalkModel.Decide(true, on, false, gate.RawPad, ChallengeLoop, leader!.Model);
                WalkModel.Report(leader.Model, "c007", verdict);
            });
        }

        [Test]
        public void AResetForgetsTheLeaderLedBefore()
        {
            // review (B573) 3: the renderer resets the track when the choice goes off and while a save load is under
            // way (ASaveLoadStartsTheWalkGateAndTheLeaderTrackOver): after it neither the character id nor the slot
            // leads until the player is flagged again in the loaded room
            var t = new WalkModel.LeaderTrack();
            Lead(t, "sins09", Chr(0, 1, "c001", player: true));
            t.Reset();
            Assert.That(t.Id, Is.EqualTo(-1));
            Assert.That(Lead(t, "sins04", true, Chr(0, 1, "c001")), Is.Null, "the id no longer leads in a walk-in");
            Assert.That(Lead(t, "sins04", false, Chr(0, 1, "c001")), Is.Null, "nor does the slot");
            Assert.That(Lead(t, "sins04", false, Chr(2, 1, "c001", player: true))!.Slot, Is.EqualTo(2), "the flag does");
        }

        [Test]
        public void AShortSceneThatChangesRoomsKeepsTheWalkerForAtMostTheWalkIn()
        {
            // review (B573) 1, the bound left: a scene whose fade comes at once and whose next room shows Tidus
            // walking by field moves looks like a walked exit to the gate (control lost, a lasting fade, the room
            // changes within the exit's window), so the leader is found by its id there. It cannot be told apart
            // before the player gets control back, so the carry is capped: it ends with the walk-in
            // (<see cref="WalkModel.Gate.WalkInTicks"/>) or at the scene's first cut after the entry
            var t = new WalkModel.LeaderTrack();
            var g = new WalkModel.Gate();
            Lead(t, "bvyt03", g.WalkIn, Chr(0, 1, "c001", player: true));
            g.Step(true, false, false, "bvyt03");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks + 5; i++) g.Step(false, false, false, "bvyt03", fading: true);
            Assert.That(g.On, Is.False, "the fade handed back");
            g.Step(false, false, true, "bvyt03");
            for (int i = 0; i < 20; i++) g.Step(false, false, false, "bvyt04", fading: true);
            Assert.That(g.On, Is.True, "carried, as a walked exit is");
            int carried = 0;
            for (int i = 0; i < WalkModel.Gate.WalkInTicks + 10; i++)
            {
                g.Step(false, false, false, "bvyt04");
                bool leader = Lead(t, "bvyt04", g.WalkIn, Chr(0, 1, "c001")) != null;
                if (leader) carried++;
                else Assert.That(g.WalkIn, Is.False, $"the walk-in is over, {i}");
            }
            Assert.That(carried, Is.EqualTo(WalkModel.Gate.WalkInTicks - 1),
                "the visible frames of the walk-in (its cap counts the room's first update, the fade-in's), then the story's Tidus");
            Assert.That(g.Step(true, false, false, "bvyt04"), Is.True, "control back: the walker");
        }

        private static string Source(params string[] parts)
        {
            var all = new string[parts.Length + 2];
            all[0] = Application.dataPath;
            all[1] = "FFXU";
            System.Array.Copy(parts, 0, all, 2, parts.Length);
            return File.ReadAllText(Path.Combine(all));
        }

        [Test]
        public void ASaveLoadStartsTheWalkGateAndTheLeaderTrackOver()
        {
            // review (B573) 3: StateView3D.DecideWalk cannot run in a test, so its wiring is pinned in the source:
            // while a save load is queued (the cover is opaque from there to the loaded room) the gate and the
            // leader track start over, as when the choice is off. A load the game refuses (Asked) changes nothing
            string walk = Source("Runtime", "StateView3D.Walk.cs");
            int decide = walk.IndexOf("private void DecideWalk(", System.StringComparison.Ordinal);
            Assert.That(decide, Is.GreaterThanOrEqualTo(0), "DecideWalk");
            int end = walk.IndexOf("private bool HoldWalker(", System.StringComparison.Ordinal);
            string body = walk.Substring(decide, end - decide);
            const string choiceOff = "if (!chosen) { _walkGate.Reset(); _leaderTrack.Reset(); }";
            StringAssert.Contains(choiceOff, body, "the choice off: both start over");
            const string queued = "Saves.LoadCover.Rule.Active && !Saves.LoadCover.Rule.Asked";
            int at = body.IndexOf(queued, System.StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), "DecideWalk reads the load cover's queued state, never Asked alone");
            string branch = body.Substring(at, body.IndexOf("if (!chosen && previous.Length == 0)", System.StringComparison.Ordinal) - at);
            StringAssert.Contains("_walkGate.Reset();", branch, "the gate starts over in the loaded room");
            StringAssert.Contains("_leaderTrack.Reset();", branch, "and the character id led before the load is forgotten");
            // the mini-game state is read whenever a choice is made, not only without control
            StringAssert.Contains("game.MinigameState()", body);
        }

        [Test]
        public void TheLeaderIsTheFlaggedActorItsSlotOrTheIdLedBefore()
        {
            var t = new WalkModel.LeaderTrack();
            Assert.That(Lead(t, "bsil00", true, Chr(0, 1, "c001")), Is.Null, "no flag ever: nobody");
            Assert.That(Lead(t, "bsil00", Chr(0, 1, "c001", player: true))!.Slot, Is.EqualTo(0));
            Assert.That(t.Id, Is.EqualTo(1));
            // a talk clears the flag; the actor on the slot is still the leader, whatever its id
            Assert.That(Lead(t, "bsil00", Chr(5, 1, "c001"), Chr(0, 1, "c001"))!.Slot, Is.EqualTo(0));
            // another room, walked into: the slot is forgotten, the id is not
            Assert.That(Lead(t, "bsil01", true, Chr(0, 0x2003, "n003"), Chr(3, 1, "c001"))!.Slot, Is.EqualTo(3));
            Assert.That(Lead(t, "bsil01", true, Chr(3, 1, "c001"))!.Slot, Is.EqualTo(3), "then its slot");
            Assert.That(Lead(t, "bsil02", true, Chr(0, 0x2003, "n003")), Is.Null, "a room without that character");
            Assert.That(Lead(t, "bsil02", true, Chr(1, 1, ""), Chr(0, 0x2003, "n003")), Is.Null, "nor one not loaded yet");
            // the chocobo: the flag moves to f051 and the id with it
            Assert.That(Lead(t, "nagi00", Chr(0, 20531, "f051", player: true))!.Model, Is.EqualTo("f051"));
            Assert.That(t.Id, Is.EqualTo(20531));
            t.Reset();
            Assert.That(t.Id, Is.EqualTo(-1));
        }

        [Test]
        public void ARoomThatOpensOnAStorySceneStillHandsBack()
        {
            // the walker is carried into a room whose script then directs a scene (a cut or a lasting fade once the
            // room's entry is over): the story's Tidus comes back as in any room
            var g = new WalkModel.Gate();
            g.Step(true, false, false, "bvyt03");
            g.Step(false, false, true, "bvyt03");
            for (int i = 0; i < 20; i++) g.Step(false, false, false, "bvyt04", cut: i == 0, fading: true);
            for (int i = 0; i < WalkModel.Gate.EntryTicks; i++)
                Assert.That(g.Step(false, false, false, "bvyt04"), Is.True, $"the entry, tick {i}");
            Assert.That(g.Step(false, false, false, "bvyt04", cut: true), Is.True, "the scene's first cut");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks - 1; i++) g.Step(false, false, false, "bvyt04");
            Assert.That(g.Step(false, false, false, "bvyt04"), Is.False, "the scene lasts: the story's Tidus");
            Assert.That(g.Step(true, false, false, "bvyt04"), Is.True, "control back: the walker");
            // a cut at the entry itself (the room's own camera) is no scene
            var h = new WalkModel.Gate();
            h.Step(true, false, false, "bvyt03");
            h.Step(false, false, true, "bvyt03");
            for (int i = 0; i < WalkModel.Gate.ConfirmTicks * 4; i++)
                Assert.That(h.Step(false, false, false, "bvyt04", cut: i < WalkModel.Gate.EntryTicks && i % 3 == 0), Is.True,
                    $"entry cut {i}");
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

        // Lane B514: the walking model plays its own character's field moves (owner: Yuna stood like Tidus).
        private static uint Tidus(int number) => 0x00010000u | (uint)number;

        [Test]
        public void YunaAndHerOutfitsPlayYunasOwnStandWalkAndRun()
        {
            foreach (var visual in new[] { "c002", "c102", "c043", "c121", "x2_c001", "x2_c201" })
            {
                Assert.That(WalkModel.TryOwnMotion(visual, Tidus(0x1040), out var model, out int stand), Is.True, visual);
                Assert.That(model, Is.EqualTo("c002"), visual);
                Assert.That(stand, Is.EqualTo(0x100a), visual);
                Assert.That(WalkModel.TryOwnMotion(visual, Tidus(0x1094), out _, out int walk) && walk == 0x1045, Is.True, visual);
                Assert.That(WalkModel.TryOwnMotion(visual, Tidus(0x1093), out _, out int run) && run == 0x1044, Is.True, visual);
            }
        }

        [Test]
        public void EveryMemberHasItsOwnMoveForEachOfTidussMoves()
        {
            var expected = new (string Visual, int Stand, int Walk, int Run)[]
            {
                ("c003", 0x1064, 0x1065, 0x1066), ("c004", 0x1028, 0x1024, 0x1023), ("c005", 0x102e, 0x1033, 0x1035),
                ("c006", 0x1029, 0x1022, 0x1023), ("c007", 0x1047, 0x1044, 0x1045), ("x2_c026", 0x1047, 0x1044, 0x1045),
            };
            foreach (var e in expected)
            {
                Assert.That(WalkModel.TryOwnMotion(e.Visual, Tidus(0x1040), out _, out int s) && s == e.Stand, Is.True, e.Visual);
                Assert.That(WalkModel.TryOwnMotion(e.Visual, Tidus(0x1094), out _, out int w) && w == e.Walk, Is.True, e.Visual);
                Assert.That(WalkModel.TryOwnMotion(e.Visual, Tidus(0x1093), out _, out int r) && r == e.Run, Is.True, e.Visual);
            }
            // the HD Tidus's own set maps the same way
            Assert.That(WalkModel.TryOwnMotion("c102", 0x00650000u | 0x104f, out _, out int hdRun) && hdRun == 0x1044, Is.True);
        }

        [Test]
        public void TurnsMapByTheirPlaceInTheSet()
        {
            Assert.That(WalkModel.TryOwnMotion("c002", Tidus(0x1067), out _, out int t0) && t0 == 0x1021, Is.True);
            Assert.That(WalkModel.TryOwnMotion("c002", Tidus(0x1066), out _, out int t3) && t3 == 0x1020, Is.True);
            // a member without its own turns keeps the leader's retargeted turn
            Assert.That(WalkModel.TryOwnMotion("c007", Tidus(0x1067), out _, out _), Is.False);
        }

        [Test]
        public void ScriptedMotionsAndTheLeadersOwnCharacterKeepTheRetarget()
        {
            Assert.That(WalkModel.TryOwnMotion("c002", Tidus(0x10aa), out _, out _), Is.False, "a scripted motion");
            Assert.That(WalkModel.TryOwnMotion("c101", Tidus(0x1040), out _, out _), Is.False, "Tidus on Tidus");
            Assert.That(WalkModel.TryOwnMotion("c002", 0x00020000u | 0x100a, out _, out _), Is.False, "Yuna's own motion");
            Assert.That(WalkModel.TryOwnMotion("n001", Tidus(0x1040), out _, out _), Is.False, "not a party model");
            Assert.That(WalkModel.MoveOf(Tidus(0x1093)), Is.EqualTo(WalkModel.Move.Run));
        }
        [Test]
        public void TheOwnClipIsStretchedOverTheLeadersCycle()
        {
            // half-way through the leader's 32-frame walk is half-way through Yuna's 40-frame walk
            Assert.That(WalkModel.OwnClipSeconds(0f, 16f, false, 1f, 0f, 32f, 40, 30f, true), Is.EqualTo(20f / 30f).Within(1e-4f));
            // blended between two updates of the same motion
            Assert.That(WalkModel.OwnClipSeconds(8f, 16f, true, 0.5f, 0f, 32f, 40, 30f, true), Is.EqualTo(15f / 30f).Within(1e-4f));
            // across the loop's wrap the blend keeps going forward (31 -> 1 is two frames on, not thirty back)
            Assert.That(WalkModel.OwnClipSeconds(31f, 1f, true, 0.5f, 0f, 32f, 40, 30f, true), Is.EqualTo(0f).Within(1e-4f));
            // a new motion is not blended from the old one's frame
            Assert.That(WalkModel.OwnClipSeconds(31f, 4f, false, 0.5f, 0f, 32f, 40, 30f, true), Is.EqualTo(5f / 30f).Within(1e-4f));
            // a turn plays once: it holds its last frame past the span's end
            Assert.That(WalkModel.OwnClipSeconds(0f, 40f, false, 1f, 0f, 32f, 10, 30f, false), Is.EqualTo(9f / 30f).Within(1e-4f));
            Assert.That(WalkModel.Loops(WalkModel.Move.Run), Is.True);
            Assert.That(WalkModel.Loops(WalkModel.Move.Turn0), Is.False);
        }

        [Test]
        public void TheOwnStandAdvancesOneClipFrameEachGameUpdateAtAnySpeed()
        {
            // Lane B568 (owner, build 246, nagi05 x4): Auron's arm ran through his stand super fast. His stand was stretched
            // over Tidus's 40-frame stand; a stand has no steps to keep in time, so it plays at its own rate on game time:
            // one game update (1/30 s) is one clip frame, whatever the leader's stand span and whatever the game speed.
            const int frames = 160;
            const float fps = 30f;
            var stand = WalkModel.Move.Stand;
            // review B568: drawn frames at 60 fps for 30 s of wall time at x1, x2 and x4. Each update the game runs `speed`
            // ticks (its clock moves speed/30 s) and the leader's 40-frame stand moves `speed` frames, as at x4 in nagi05.
            // The own stand must move with the game clock alone: speed/60 s of clip a drawn frame (one clip frame a game
            // tick), across its own loop's wraps and the leader's, never twice that (the clock and the leader's frame
            // both speeding it) and never the leader's span stretched over its length.
            foreach (int speed in new[] { 1, 2, 4 })
            {
                double game = 12.0;
                float leaderFrame = 3f, prevLeader = 3f;
                float last = WalkModel.OwnClipTime(stand, game, prevLeader, leaderFrame, true, 1f, 0f, 40f, frames, fps);
                int wraps = 0;
                for (int f = 1; f <= 1800; f++)
                {
                    game += speed / 60.0;
                    if (f % 2 == 0) { prevLeader = leaderFrame; leaderFrame = (leaderFrame + speed) % 40f; }
                    float now = WalkModel.OwnClipTime(stand, game, prevLeader, leaderFrame, true, (f % 2) * 0.5f + 0.5f, 0f,
                        40f, frames, fps);
                    float step = now - last;
                    if (step < 0f) { step += frames / fps; wraps++; }
                    Assert.That(step, Is.EqualTo(speed / 60f).Within(1e-3f), $"x{speed} frame {f}: the clock's step, once");
                    last = now;
                }
                // 30 s of wall time is 30*speed game seconds: that many own loops (160 frames = 5.33 s), not more
                Assert.That(wraps, Is.EqualTo((int)(30.0 * speed / (frames / fps))), $"x{speed}: loops of its own length");
                // the leader's own stand span does not set its rate
                float b = WalkModel.OwnClipTime(stand, 20.0, 4f, 5f, true, 1f, 0f, 40f, frames, fps);
                float c = WalkModel.OwnClipTime(stand, 20.0, 4f, 5f, true, 1f, 0f, 10f, frames, fps);
                Assert.That(c, Is.EqualTo(b).Within(1e-5f), $"x{speed}: the leader's span does not stretch it");
            }
            // paused (the clock holds): the stand holds, whatever the leader's frame says
            Assert.That(WalkModel.OwnClipTime(stand, 30.0, 4f, 9f, true, 0.5f, 0f, 40f, frames, fps),
                Is.EqualTo(WalkModel.OwnClipTime(stand, 30.0, 0f, 1f, false, 1f, 0f, 40f, frames, fps)).Within(1e-6f));
            // it loops over its own length
            Assert.That(WalkModel.OwnClipTime(stand, frames / fps + 0.5, 0f, 0f, false, 1f, 0f, 40f, frames, fps),
                Is.EqualTo(0.5f).Within(1e-4f));
            // steps keep the leader's timing (B514): half-way through the leader's walk is half-way through the own walk
            uint walk = 0x00010000u | 0x1094;
            Assert.That(WalkModel.OwnClipTime(WalkModel.MoveOf(walk), 99.0, 0f, 16f, false, 1f, 0f, 32f, 40, 30f),
                Is.EqualTo(20f / 30f).Within(1e-4f));
        }

        /// <summary>A walk that stands in for a run plays faster, on game time, and does not jump where the leader's run begins again.</summary>
        [Test]
        public void AWalkForARunPlaysFasterAndOnGameTime()
        {
            foreach (var p in People)
                foreach (var move in new[] { WalkModel.Move.Stand, WalkModel.Move.Walk, WalkModel.Move.Run })
                    Assert.That(WalkModel.MoveRate(p.Key, move), Is.EqualTo(p.Id == "yunalesca" && move == WalkModel.Move.Run ? WalkModel.WalkAsRunRate : 1f), p.Id + " " + move);
            Assert.That(WalkModel.MoveRate(1, WalkModel.Move.Run) + WalkModel.MoveRate(99, WalkModel.Move.Run), Is.EqualTo(2f));
            const float length = 26 / 30f;
            float At(int update) => WalkModel.OwnClipTime(WalkModel.Move.Run, 1000 + update / 30.0, (update + 23) % 24, update % 24, true, 1f, 0f, 24f,
                26, 30f, WalkModel.WalkAsRunRate);
            for (int i = 0; i < 100; i++)
            {
                float step = At(i + 1) - At(i);
                if (step < 0f) step += length;
                Assert.That(step, Is.EqualTo(WalkModel.WalkAsRunRate / 30f).Within(1e-3f), "update " + i);
            }
        }

        [Test]
        public void TheWalkersPartSetFollowsTheClipItPlays()
        {
            // Lane B568 (owner, build 246): Auron's walker drew both right arms at once (the leader's hidden models are
            // Tidus's and never apply), a stiff free hand beside the hand in his coat. His own field moves pose the arm
            // tucked in his coat (model 2), the leader's retargeted motion moves the free arm (model 1): the walker shows
            // the pair of the clip it plays, as the menus' figures do (B542).
            Assert.That(WalkModel.WalkerHiddenParts("c003", ownMove: true), Is.EqualTo(1UL << 1), "own move: the free arm hides");
            Assert.That(WalkModel.WalkerHiddenParts("c003", ownMove: false), Is.EqualTo(1UL << 2), "leader's motion: the tucked arm hides");
            // members without alternate parts hide nothing, either way; the HD model has no arm split
            foreach (var m in new[] { "c002", "c004", "c005", "c006", "c007", "c103", "c104" })
            {
                Assert.That(WalkModel.WalkerHiddenParts(m, true), Is.EqualTo(0UL), m);
                Assert.That(WalkModel.WalkerHiddenParts(m, false), Is.EqualTo(0UL), m);
            }
            Assert.That(WalkModel.WalkerHiddenParts(null, true), Is.EqualTo(0UL));
            Assert.That(WalkModel.WalkerHiddenParts("n001", false), Is.EqualTo(0UL));
        }

        [Test]
        public void TheWalkersOwnBonesRestOnItsSetsRest()
        {
            // Lane B568: under the leader's retargeted motion the walker's bones no member shares (Kimahri's tail, fingers)
            // rest in its own battle idle. Lane B570: a field-only model (HD Auron, whose mesh has only the arm tucked in
            // his coat) rests in its member's field stand instead, so that arm stays in the coat.
            Assert.That(WalkModel.TryOwnRest("c004", out string model, out int motion), Is.True);
            Assert.That((model, motion), Is.EqualTo(("c004", 0x1006)), "the one-set default is the battle idle");
            Assert.That(WalkModel.TryOwnRest("c004", WalkModel.PoseSet.Battle, out model, out motion), Is.True);
            Assert.That((model, motion), Is.EqualTo(("c004", 0x1006)));
            Assert.That(WalkModel.TryOwnRest("c004", WalkModel.PoseSet.Field, out model, out motion), Is.True);
            Assert.That((model, motion), Is.EqualTo(("c004", 0x1028)), "the field set rests in the field stand");
            Assert.That(WalkModel.TryOwnRest("c103", WalkModel.PoseSet.Battle, out model, out motion), Is.True);
            Assert.That((model, motion), Is.EqualTo(("c003", 0x1000)), "the HD model's motions are its member's");
            Assert.That(WalkModel.TryOwnRest("c103", WalkModel.PoseSet.Field, out model, out motion), Is.True);
            Assert.That((model, motion), Is.EqualTo(("c003", 0x1064)), "HD Auron rests in Auron's field stand");
            Assert.That(WalkModel.TryOwnRest("n001", WalkModel.PoseSet.Field, out _, out _), Is.False);
            Assert.That(WalkModel.TryOwnRest("n001", out _, out _), Is.False);
        }

        [Test]
        public void InClassicWhoBorrowsMotionsKeepsTheirOwnRest()
        {
            foreach (var who in WalkModel.Members)
            {
                // Seymour's motions are his own model's, and Classic plays them: his robe legs are not in the bind pose.
                bool ownRest = System.Array.IndexOf(WalkModel.Members, who) >= WalkModel.PartyMembers
                    && (who.Motions != who.Standard || who.Id == "seymour");
                Assert.That(WalkModel.OwnRestInClassic(who.Standard), Is.EqualTo(ownRest), who.Id);
                Assert.That(WalkModel.TryOwnRest(who.Standard, out _, out int motion) && motion > 0, Is.True, who.Id);
            }
            foreach (string? other in new[] { "c043", "c121", "c101", "n001", "", null })
                Assert.That(WalkModel.OwnRestInClassic(other), Is.False, other);
        }

        [Test]
        public void ClassicWalkingSeymourPlaysHisOwnMoves()
        {
            // Classic otherwise keeps the leader's motion. Seymour's robe legs are unmapped and only his own clips
            // pose them, so Classic plays those clips (the same gate StateView3D.PoseWalkerOwnMove uses). The garment
            // legs stay off the drape solver.
            foreach (string shown in new[] { "c008", "c108" })
            {
                Assert.That(WalkModel.ClassicPlaysOwnMoves(shown), Is.True, shown);
                Assert.That(WalkModel.OwnRestInClassic(shown), Is.True, shown);
                bool classic = true;
                bool ownMoves = !classic || WalkModel.ClassicPlaysOwnMoves(shown);
                Assert.That(ownMoves, Is.True, shown);
                Assert.That(WalkModel.TryOwnMotion(shown, Tidus(0x1094), out string model, out int motion), Is.True, shown);
                Assert.That((model, motion), Is.EqualTo(("c008", 0x1050)), "his walk, not the leader's");
            }
            foreach (string other in new[] { "c001", "c002", "c003", "n248", "c121" })
            {
                Assert.That(WalkModel.ClassicPlaysOwnMoves(other), Is.False, other);
                bool classic = true;
                Assert.That(!classic || WalkModel.ClassicPlaysOwnMoves(other), Is.False, other);
            }
        }

        [Test]
        public void TheWalkersPoseSetIsTheMeshsOneSetElseTheClipsSet()
        {
            // Lane B570: a model whose mesh carries one pose set only stays in it, whatever it plays; any other model is in
            // its own field move's set or the leader's motion's (battle) set
            Assert.That(WalkModel.WalkerPoseSet(true, null), Is.EqualTo(WalkModel.PoseSet.Field));
            Assert.That(WalkModel.WalkerPoseSet(false, null), Is.EqualTo(WalkModel.PoseSet.Battle));
            Assert.That(WalkModel.WalkerPoseSet(true, WalkModel.PoseSet.Field), Is.EqualTo(WalkModel.PoseSet.Field));
            Assert.That(WalkModel.WalkerPoseSet(false, WalkModel.PoseSet.Field), Is.EqualTo(WalkModel.PoseSet.Field),
                "HD Auron under the leader's motion keeps the tucked arm's set");
            Assert.That(WalkModel.WalkerPoseSet(true, WalkModel.PoseSet.Battle), Is.EqualTo(WalkModel.PoseSet.Battle));
            Assert.That(WalkModel.WalkerPoseSet(false, WalkModel.PoseSet.Battle), Is.EqualTo(WalkModel.PoseSet.Battle));
        }

        [Test]
        public void WithoutItsOwnClipTheWalkersFingersTakeItsRest()
        {
            // B568 review follow-up, as behaviour: the walker's own walk is missing from the archive, so it plays the
            // leader's retargeted motion and its own bones (a finger the canonical rig leaves unmapped) take its rest clip
            var curl = Quaternion.AngleAxis(60f, Vector3.forward);
            var reads = new System.Collections.Generic.List<(string, int)>();
            ReserveIdle.ReadOverride = (m, motion) =>
            {
                reads.Add((m, motion));
                return motion == 0x1006 || motion == 0x1064 ? FingerClipBytes(curl) : System.Array.Empty<byte>();
            };
            var node = new GameObject("b570-own-rest");
            try
            {
                var pose = ReserveIdleTests.OwnTrackRig(node, out var driver, out _, out _, out var finger);
                pose.SetOwnTracks(new[] { -1, -1, -1, -1, 4 }, null, null, clipPositions: true);

                int source = WalkModel.WalkerClips("c004", Tidus(0x1094), ownMoves: true, fixedSet: null,
                    out string clipModel, out var clip, out var rest, out int restMotion);
                Assert.That(reads, Does.Contain(("c004", 0x1024)), "the own walk was asked for");
                Assert.That(source, Is.EqualTo(0), "no own walk: the leader's motion");
                Assert.That(clip, Is.Null);
                Assert.That(clipModel, Is.Empty);
                Assert.That(restMotion, Is.EqualTo(0x1006), "Kimahri rests in his battle idle");
                Assert.That(rest, Is.Not.Null);
                Assert.That(Quaternion.Angle(finger.localRotation, Quaternion.identity), Is.LessThan(1f), "bind pose before");
                Assert.That(pose.PoseOwnBones(rest!, 0f, driver), Is.EqualTo(1));
                Assert.That(Quaternion.Angle(finger.localRotation, curl), Is.LessThan(0.5f), "the finger takes the idle");

                // a field-only model rests in its member's field stand, on its own moves or the leader's
                WalkModel.WalkerClips("c103", Tidus(0x1094), ownMoves: false, WalkModel.PoseSet.Field,
                    out _, out _, out rest, out restMotion);
                Assert.That(restMotion, Is.EqualTo(0x1064));
                Assert.That(rest, Is.Not.Null);
                WalkModel.WalkerClips("c103", Tidus(0x1094), ownMoves: false, null, out _, out _, out _, out restMotion);
                Assert.That(restMotion, Is.EqualTo(0x1000), "no fixed set: the leader's motion rests in the battle idle");
            }
            finally
            {
                Object.DestroyImmediate(node);
            }
        }

        /// <summary>A 2-frame, 5-bone clip in the export's bytes that curls the finger (bone 4) by <paramref name="curl"/>.</summary>
        private static byte[] FingerClipBytes(Quaternion curl)
        {
            const int frames = 2, bones = 5;
            var vals = new float[frames * bones * ReserveIdle.Clip.Stride];
            var pos = new[] { new Vector3(0f, -8f, 0f), new Vector3(1.5f, -3f, 0f), new Vector3(2f, 0f, 0f),
                new Vector3(2f, 0f, 0f), new Vector3(0.5f, 0f, 0f) };
            for (int f = 0; f < frames; f++)
                for (int b = 0; b < bones; b++)
                {
                    // the export is glTF right-handed: Parse mirrors x (position -x, rotation (x, -y, -z, w))
                    var q = b == 4 ? curl : Quaternion.identity;
                    int o = (f * bones + b) * ReserveIdle.Clip.Stride;
                    vals[o] = -pos[b].x; vals[o + 1] = pos[b].y; vals[o + 2] = pos[b].z;
                    vals[o + 3] = q.x; vals[o + 4] = -q.y; vals[o + 5] = -q.z; vals[o + 6] = q.w;
                    vals[o + 7] = vals[o + 8] = vals[o + 9] = 1f;
                }
            var bytes = new byte[12 + vals.Length * 4];
            System.BitConverter.GetBytes(frames).CopyTo(bytes, 0);
            System.BitConverter.GetBytes(bones).CopyTo(bytes, 4);
            System.BitConverter.GetBytes(30f).CopyTo(bytes, 8);
            System.Buffer.BlockCopy(vals, 0, bytes, 12, vals.Length * 4);
            return bytes;
        }

        [Test]
        public void ASourceChangeFadesOverTheGamesBlend()
        {
            Assert.That(WalkModel.FadeSeconds(8), Is.EqualTo(8f / 30f).Within(1e-6f));
            Assert.That(WalkModel.FadeSeconds(0), Is.EqualTo(4f / 30f).Within(1e-6f), "a snap in the game still fades a little");
            Assert.That(WalkModel.FadeWeight(0, 0.2f), Is.EqualTo(0f));
            Assert.That(WalkModel.FadeWeight(0.1, 0.2f), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(WalkModel.FadeWeight(0.3, 0.2f), Is.EqualTo(1f));
            Assert.That(WalkModel.FadeWeight(0.1, 0f), Is.EqualTo(1f));
        }
        [Test]
        public void TheHairSelfTestsHangWindowsSplitTheWalksStartFromItsSteadyPart()
        {
            // review B534: a turn's swing is not the walk's hang, so the hair self-test logs each window apart
            Assert.That(WalkModel.HangWindow("walk", 0f), Is.EqualTo(0));
            Assert.That(WalkModel.HangWindow("walk", 0.49f), Is.EqualTo(0));
            Assert.That(WalkModel.HangWindow("walk", 0.5f), Is.EqualTo(1));
            Assert.That(WalkModel.HangWindow("walk", 2.9f), Is.EqualTo(1));
            Assert.That(WalkModel.HangWindow("stand", 0f), Is.EqualTo(2));
            Assert.That(WalkModel.HangWindows, Has.Length.EqualTo(3));
        }

    }
}
