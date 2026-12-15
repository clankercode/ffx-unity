// FFXU (lane B385, blitz-skip-button): where the cutscene skip must not start: the blitzball rooms (owner report
// 2026-12-15: "skip cutscene button comes up in blitzball intermission screen"), the Bevelle conveyor's loop and
// the airship's menu (owner report: "skip cutscene can show up in the airship menu too").
using System;
using System.Linq;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class CutsceneSkipRoomTests
    {
        private static Snapshot Room(ushort map, string ev) => new() { Update = 100, World = new World { Map = map, Event = ev } };

        /// <summary>
        /// Every blitzball room with the <c>bltz</c> event it runs (<c>docs/lanes/BACKLOG.md</c>, B154/B180; the map
        /// catalogue: level <c>lchb08</c> for the matches and the tutorial, <c>bltz02</c> for the half-time screens).
        /// Review of lane B385: the catalogue lists nine such events, and the ninth room was missing here and in the
        /// set. 354 is a match script like 340's, and the team menus end into it too (<c>bltz0200</c>: <c>v127 == 2</c>
        /// sends <c>MapChange(354)</c>).
        /// </summary>
        private static readonly (ushort Map, string Event)[] BlitzRooms =
        {
            (62, "bl/bltz0000"),    // the match pool: the story match and the exhibitions (blitz.rs)
            (212, "bl/bltz0201"),   // the half-time score card and the results
            (340, "bl/bltz0001"),   // a second match script (the menus' other way into a match)
            (347, "bl/bltz0200"),   // the team menus
            (352, "bl/bltz0002"),   // the later matches (blitz.rs)
            (354, "bl/bltz0004"),   // the menus' third match room
            (355, "bl/bltz0005"),   // the Luca tutorial
            (356, "bl/bltz0006"),   // the tutorial's drills
            (359, "bl/bltz0009"),   // a short menu screen: three windows, no voice, two ways out
        };

        [TestCase((ushort)62)]
        [TestCase((ushort)212)]
        [TestCase((ushort)340)]
        [TestCase((ushort)347)]
        [TestCase((ushort)352)]
        [TestCase((ushort)354)]
        [TestCase((ushort)355)]
        [TestCase((ushort)356)]
        [TestCase((ushort)359)]
        public void NoSkipButtonAndNoChordSkipInABlitzRoom(ushort map)
        {
            string ev = BlitzRooms.First(r => r.Map == map).Event;
            // The half-time card: the player has no control and nothing is asked, which is all a cutscene is to
            // the scene rule. With the mouse moving for 5 s the button still never shows.
            var s = Room(map, ev);
            var button = new SkipCutsceneButton.Controller();
            for (double t = 0; t < SkipCutsceneButton.Controller.MinSceneSeconds + 1; t += 0.1)
                Assert.That(button.Tick(SkipCutsceneButton.InEngineCutscene(s, false, false), true, false, false, true, t), Is.False, $"{ev}, t={t:F1}");

            // The chord does not start a skip there either, and leaves the speed alone.
            var skip = new CutsceneSkip();
            double speed = 2;
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Ignored), $"{ev}: the chord must not start");
            Assert.That(speed, Is.EqualTo(2), ev);

            // A skip begun in a story scene ends when the game comes into the room, with the player's speed back.
            speed = 2;
            Assert.That(skip.OnChord(Room(72, "lchb1300"), false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            s.Update = 101;
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, null, currentSpeed: speed), Is.EqualTo(CutsceneSkip.StopReason.Blitzball), ev);
            Assert.That(skip.Active, Is.False, ev);
            Assert.That(speed, Is.EqualTo(2), ev);
        }

        [Test]
        public void TheSetHoldsTheBlitzRoomsAndTheAirshipMenuAndNothingElse()
        {
            var set = CutsceneSkip.NoCutsceneRooms;
            Assert.That(set.Select(r => r.Map), Is.Unique.And.Ordered, "one place, in map order");
            Assert.That(set.Where(r => r.Reason == CutsceneSkip.StopReason.Blitzball).Select(r => r.Map),
                Is.EquivalentTo(BlitzRooms.Select(r => r.Map)), "a room is a blitzball room exactly when its event is bltz*");
            Assert.That(set.Where(r => r.Reason == CutsceneSkip.StopReason.Menu).Select(r => r.Map),
                Is.EqualTo(new[] { AirshipMenuMap }), "the airship's menu room alone ends a skip as a menu");
            foreach (var (map, reason) in set)
                Assert.That(CutsceneSkip.NotCutsceneReason(map), Is.EqualTo(reason), $"room {map}");
        }

        /// <summary>
        /// Review of lane B385: the set was read from the rule "a room is a blitzball room when its event is
        /// <c>bltz*</c>", but its rooms were written down by hand and one was missed (354, a match). So the skip reads
        /// the rule as well as the list: a <c>bltz</c> event is never a cutscene in whatever room it runs, one of the
        /// set or one nobody has listed (room 17 here stands for any room outside it; not 348, which is the title map
        /// and ends a skip as Title first). With the mouse moving for 5 s the button never shows, the chord does not
        /// start, and a skip begun in a story scene ends as blitzball when the event begins.
        /// </summary>
        [TestCase("a match script in a room nobody has listed", (ushort)17, "bl/bltz0004")]
        [TestCase("the half-time card's event outside its own room", (ushort)17, "bl/bltz0201")]
        public void ABlitzEventIsNotACutsceneInAnyRoom(string what, ushort map, string ev)
        {
            Assert.That(CutsceneSkip.NotCutsceneReason(map), Is.EqualTo(CutsceneSkip.StopReason.None), "the room alone is not in the set");
            var s = Room(map, ev);
            var button = new SkipCutsceneButton.Controller();
            for (double t = 0; t < SkipCutsceneButton.Controller.MinSceneSeconds + 1; t += 0.1)
                Assert.That(button.Tick(SkipCutsceneButton.InEngineCutscene(s, false, false), true, false, false, true, t), Is.False, $"{what}: {ev} in room {map}, t={t:F1}");

            var skip = new CutsceneSkip();
            double speed = 2;
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Ignored), $"{what}: the chord must not start");
            Assert.That(speed, Is.EqualTo(2), what);

            // A skip begun in a story scene ends when the event begins, with the player's speed back.
            Assert.That(skip.OnChord(Room(72, "lchb1300"), false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started), what);
            s.Update = 101;
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, null, currentSpeed: speed), Is.EqualTo(CutsceneSkip.StopReason.Blitzball), what);
            Assert.That(skip.Active, Is.False, what);
            Assert.That(speed, Is.EqualTo(2), what);
        }

        /// <summary>
        /// The story scenes around Luca's match are not <c>bltz</c> events: the stadium's own rooms (the pool's story
        /// rooms 121 and 124-126, the Aurochs' locker room 72, the stands 250, the main gate 123). They stay cutscenes:
        /// the button shows and the chord skips there.
        /// </summary>
        [TestCase((ushort)121, "lchb0800")]
        [TestCase((ushort)124, "lchb0801")]
        [TestCase((ushort)72, "lchb1300")]
        [TestCase((ushort)250, "lchb0601")]
        [TestCase((ushort)123, "lchb0000")]
        public void ABlitzStorySceneStillShowsTheButtonAndSkips(ushort map, string ev)
        {
            var s = Room(map, ev);
            s.Messages.Add(new Message { Window = 0, State = 2, Mode = CutsceneSkip.WaitingModeBit, Choice = -1, Text = new byte[] { 0x50, 0x51 } });
            Assert.That(CutsceneSkip.NotCutsceneReason(map), Is.EqualTo(CutsceneSkip.StopReason.None), ev);
            Assert.That(SkipCutsceneButton.InEngineCutscene(s, false, false), Is.True, ev);

            var button = new SkipCutsceneButton.Controller();
            for (double t = 0; t < 5; t += 0.1) button.Tick(true, true, false, false, true, t);
            Assert.That(button.Visible, Is.True, $"{ev}: the button comes up after 4 s");

            var skip = new CutsceneSkip();
            double speed = 2;
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started), ev);
            s.Update = 101;
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, null, currentSpeed: speed), Is.EqualTo(CutsceneSkip.StopReason.None), ev);
            Assert.That(skip.Active, Is.True, ev);
        }
        /// <summary>
        /// Lane B385 census, live log 2026-12-15: the Bevelle conveyor (room 306) holds control off and reads the pad
        /// itself for as long as its loop runs, with no window, choice or menu slot, so the scene rule took it for a
        /// cutscene and the button was up there for half a minute. The native mini-game marker says it is a game.
        /// Review of lane B385: reason 10 (the lightning dodge) is not among these: see
        /// <see cref="TheLightningDodgesCounterIsNotASceneBreak"/>.
        /// </summary>
        [TestCase(1)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(8)]
        [TestCase(9)]
        public void AMiniGameLoopIsNotACutsceneThoughNothingIsAsked(int reason)
        {
            var s = Room(306, "bv/bvyt1100");
            s.Messages.Add(new Message { Window = 0, State = 2, Mode = CutsceneSkip.WaitingModeBit, Choice = -1, Text = new byte[] { 0x50, 0x51 } });
            Assert.That(SkipCutsceneButton.InEngineCutscene(s, false, false), Is.True, "the snapshot alone looks like a cutscene");
            Assert.That(SkipCutsceneButton.InEngineCutscene(s, false, false, reason), Is.False, $"reason {reason}: no button");
            Assert.That(CutsceneSkip.CanStartInEngine(s, false, false, reason), Is.False, $"reason {reason}");

            var skip = new CutsceneSkip();
            double speed = 2;
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v, minigame: reason), Is.EqualTo(CutsceneSkip.TriggerResult.Ignored), $"reason {reason}: the chord must not start");
            Assert.That(speed, Is.EqualTo(2));

            // A skip begun before the loop starts ends when the loop is entered, with the player's speed back.
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started), $"reason {reason}");
            s.Update = 101;
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, null, currentSpeed: speed, minigame: reason), Is.EqualTo(CutsceneSkip.StopReason.Minigame), $"reason {reason}");
            Assert.That(skip.Active, Is.False, $"reason {reason}");
            Assert.That(speed, Is.EqualTo(2), $"reason {reason}");
        }

        [Test]
        public void OnlyALoopCountsNotTheBoosterTables()
        {
            int[] loops = Enumerable.Range(0, 13).Where(CutsceneSkip.MinigameLoop).ToArray();
            Assert.That(loops, Is.EqualTo(new[] { 1, 5, 6, 7, 8, 9 }), "raw pad, clock, blitz, challenge, patrol, conveyor");
            foreach (int reason in new[] { 0, 2, 3, 4, 10, 11, 12 })
                Assert.That(SkipCutsceneButton.InEngineCutscene(Room(17, "ba/besaid00"), false, false, reason), Is.True, $"reason {reason} is no loop");
        }

        /// <summary>
        /// Review of lane B385: reason 10 is not a mini-game's moment but a worker that never stops. In
        /// <c>ka/kami0000</c> (the south plains, room 140) worker 30 parks while <c>v18</c> is zero and otherwise reads
        /// the raw pad once a frame, for the rest of the room; the dodge itself is free roam with control on, where the
        /// button never shows anyway. Live, developer save 51 (<c>--skip-button-log</c>): the marker read 10 for every
        /// logged second of the room, the 71 with control and the 4 without. While 10 counted as a loop, no later scene
        /// in the room could be skipped and a skip that ran into the room ended as a mini-game. So the reason leaves
        /// the skip's loop set: with it on, the button still comes up on a scene there and the chord starts.
        /// </summary>
        [TestCase((ushort)140, "ka/kami0000")]
        [TestCase((ushort)162, "ka/kami0300")]
        public void TheLightningDodgesCounterIsNotASceneBreak(ushort map, string ev)
        {
            const int dodge = 10;
            var s = Room(map, ev);
            s.Messages.Add(new Message { Window = 0, State = 2, Mode = CutsceneSkip.WaitingModeBit, Choice = -1, Text = new byte[] { 0x50, 0x51 } });
            Assert.That(SkipCutsceneButton.InEngineCutscene(s, false, false, dodge), Is.True, $"{ev}: reason 10 is no loop");

            var button = new SkipCutsceneButton.Controller();
            for (double t = 0; t < 5; t += 0.1)
                button.Tick(SkipCutsceneButton.InEngineCutscene(s, false, false, dodge), true, false, false, true, t);
            Assert.That(button.Visible, Is.True, $"{ev}: the button comes up after 4 s");

            var skip = new CutsceneSkip();
            double speed = 2;
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v, minigame: dodge), Is.EqualTo(CutsceneSkip.TriggerResult.Started), $"{ev}: the chord starts");
            s.Update = 101;
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, null, currentSpeed: speed, minigame: dodge), Is.EqualTo(CutsceneSkip.StopReason.None), $"{ev}: the skip runs on");
            Assert.That(skip.Active, Is.True, ev);
        }

        /// <summary>The airship's menu room: <c>hiku21</c>, the NavMap.</summary>
        private const ushort AirshipMenuMap = 382;

        /// <summary>
        /// Lane B385, owner report 2026-12-15: "skip cutscene can show up in the airship menu too (which it also
        /// shouldn't)". The NavMap is one room, <c>hi/hiku2100</c> (382), the game's own Flash menu, and every page of
        /// it is in that room: the main page with its three options (List, Input, Search), the destination list, the
        /// airship helper's windows over it (B355) and the password and search entry. The script holds control off from
        /// the menu's first update and reads the pad itself. Live before the fix (developer save 108, the helper's own
        /// check): the button was up for 10 logged seconds on the main page with the helper's window and on the
        /// destination list (no menu slot, one open window); it never came up on the password screen (the name entry
        /// slot 0x4000). With the mouse moving for 5 s the button never shows on a page, the chord does not start
        /// there, and a skip begun in a story scene ends as a menu when the game comes into the room.
        /// </summary>
        [TestCase("the main page, the destination list and the helper's window", 0)]
        [TestCase("the password screen (the name entry slot)", (int)CutsceneSkip.NameEntryMask)]
        public void NoSkipButtonAndNoChordSkipOnTheAirshipMenu(string screen, int mainMask)
        {
            var s = Room(AirshipMenuMap, "hi/hiku2100");
            s.Menus.MainMask |= (uint)mainMask;
            s.Messages.Add(new Message { Window = 0, State = 2, Mode = CutsceneSkip.WaitingModeBit, Choice = -1, Text = new byte[] { 0x50, 0x51 } });
            var button = new SkipCutsceneButton.Controller();
            for (double t = 0; t < SkipCutsceneButton.Controller.MinSceneSeconds + 1; t += 0.1)
                Assert.That(button.Tick(SkipCutsceneButton.InEngineCutscene(s, false, false), true, false, false, true, t), Is.False, $"{screen}, t={t:F1}");

            var skip = new CutsceneSkip();
            double speed = 2;
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Ignored), $"{screen}: the chord must not start");
            Assert.That(speed, Is.EqualTo(2), screen);

            // A skip begun in a story scene ends when the game comes into the room, with the player's speed back.
            speed = 2;
            Assert.That(skip.OnChord(Room(72, "lchb1300"), false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started));
            s.Update = 101;
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, null, currentSpeed: speed), Is.EqualTo(CutsceneSkip.StopReason.Menu), screen);
            Assert.That(skip.Active, Is.False, screen);
            Assert.That(speed, Is.EqualTo(2), screen);
        }

        /// <summary>
        /// The airship's other rooms keep their scenes: the bridge (<c>hiku0800</c>, 194: Cid's talk has control off, a
        /// voice line and a window per line), <c>hiku0000</c> (211) and the rides (<c>hiku1900</c>, 374;
        /// <c>hiku2000</c>, 375: live on save 108, the ride onto the airship still reads as a scene). They are not in
        /// the set: the button comes up on their lines and the chord skips there.
        /// </summary>
        [TestCase((ushort)194, "hi/hiku0800")]
        [TestCase((ushort)211, "hi/hiku0000")]
        [TestCase((ushort)374, "hi/hiku1900")]
        [TestCase((ushort)375, "hi/hiku2000")]
        public void TheAirshipsOtherRoomsStillShowTheButtonAndSkip(ushort map, string ev)
        {
            var s = Room(map, ev);
            s.Messages.Add(new Message { Window = 0, State = 2, Mode = CutsceneSkip.WaitingModeBit, Choice = -1, Text = new byte[] { 0x50, 0x51 } });
            Assert.That(CutsceneSkip.NotCutsceneReason(map), Is.EqualTo(CutsceneSkip.StopReason.None), ev);
            Assert.That(SkipCutsceneButton.InEngineCutscene(s, false, false), Is.True, ev);

            var button = new SkipCutsceneButton.Controller();
            for (double t = 0; t < 5; t += 0.1) button.Tick(true, true, false, false, true, t);
            Assert.That(button.Visible, Is.True, $"{ev}: the button comes up after 4 s");

            var skip = new CutsceneSkip();
            double speed = 2;
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started), ev);
            s.Update = 101;
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, null, currentSpeed: speed), Is.EqualTo(CutsceneSkip.StopReason.None), ev);
            Assert.That(skip.Active, Is.True, ev);
        }

        /// <summary>
        /// Lane B385 census: the Jecht Shot is the other raw-pad loop the native marker names (<c>minigame.rs</c>,
        /// reason 1 of <see cref="CutsceneSkip.MinigameLoop"/>: <c>sw/swin0000</c>, <c>sw/swin0200</c>). Not run
        /// live: by the marker alone the button stays away and a skip ends while the loop runs.
        /// </summary>
        [TestCase((ushort)302, "sw/swin0000")]
        [TestCase((ushort)94, "sw/swin0200")]
        public void TheJechtShotIsNotACutsceneWhileItsMarkerIsOn(ushort map, string ev)
        {
            var s = Room(map, ev);
            s.Messages.Add(new Message { Window = 0, State = 2, Mode = CutsceneSkip.WaitingModeBit, Choice = -1, Text = new byte[] { 0x50, 0x51 } });
            Assert.That(SkipCutsceneButton.InEngineCutscene(s, false, false), Is.True, $"{ev}: the snapshot alone looks like a cutscene");
            Assert.That(SkipCutsceneButton.InEngineCutscene(s, false, false, 1), Is.False, $"{ev}: reason 1: no button");

            var skip = new CutsceneSkip();
            double speed = 2;
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v, minigame: 1), Is.EqualTo(CutsceneSkip.TriggerResult.Ignored), $"{ev}: the chord must not start");
            Assert.That(skip.OnChord(s, false, null, false, speed, v => speed = v), Is.EqualTo(CutsceneSkip.TriggerResult.Started), ev);
            s.Update = 101;
            Assert.That(skip.Tick(s, false, false, 0, v => speed = v, null, currentSpeed: speed, minigame: 1), Is.EqualTo(CutsceneSkip.StopReason.Minigame), ev);
            Assert.That(skip.Active, Is.False, ev);
            Assert.That(speed, Is.EqualTo(2), ev);
        }
    }
}
