// FFXU (lane B385, blitz-skip-button): where the cutscene skip must not start: the blitzball rooms (owner report
// 2026-12-15: "skip cutscene button comes up in blitzball intermission screen").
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
        /// </summary>
        private static readonly (ushort Map, string Event)[] BlitzRooms =
        {
            (62, "bl/bltz0000"),    // the match pool
            (212, "bl/bltz0201"),   // the half-time score card and the results
            (340, "bl/bltz0001"),   // a second match script (the menus' other way into a match)
            (347, "bl/bltz0200"),   // the team menus
            (352, "bl/bltz0002"),   // the unused match copy
            (355, "bl/bltz0005"),   // the Luca tutorial
            (356, "bl/bltz0006"),   // the tutorial's drills
            (359, "bl/bltz0009"),
        };

        [TestCase((ushort)62)]
        [TestCase((ushort)212)]
        [TestCase((ushort)340)]
        [TestCase((ushort)347)]
        [TestCase((ushort)352)]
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
        public void TheBlitzRoomsAreExactlyTheRoomsABltzEventRunsIn()
        {
            Assert.That(CutsceneSkip.BlitzRooms, Is.EquivalentTo(BlitzRooms.Select(r => r.Map)));
            Assert.That(CutsceneSkip.BlitzRooms, Is.Ordered, "one place, in map order");
            foreach (ushort map in CutsceneSkip.BlitzRooms)
                Assert.That(CutsceneSkip.IsBlitzRoom(map), Is.True, $"room {map}");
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
            Assert.That(CutsceneSkip.IsBlitzRoom(map), Is.False, ev);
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
        /// </summary>
        [TestCase(1)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(8)]
        [TestCase(9)]
        [TestCase(10)]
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
            Assert.That(loops, Is.EqualTo(new[] { 1, 5, 6, 7, 8, 9, 10 }), "raw pad, clock, blitz, challenge, patrol, conveyor, lightning");
            foreach (int reason in new[] { 0, 2, 3, 4, 11, 12 })
                Assert.That(SkipCutsceneButton.InEngineCutscene(Room(17, "ba/besaid00"), false, false, reason), Is.True, $"reason {reason} is no loop");
        }
    }
}
