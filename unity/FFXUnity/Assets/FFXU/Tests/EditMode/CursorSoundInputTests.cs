// FFXU (lane B476 review, menu-cursor-sound): a quiet tap's quiet is its own.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B476 review: the quiet of an extra tap of a walk belongs to that tap. It ends with the tap's hold and it
    /// dies with the queue it was queued in, so nothing the player presses after a walk, and no ordinary tap sent
    /// after one, is fed quiet. And at every game speed a walk's taps are fed once each, four or more game updates
    /// apart (a quiet window is three), the walk's first loud and the rest quiet.
    /// </summary>
    public sealed class CursorSoundInputTests
    {
        private const int Down = 0xd0;
        private Keyboard _keyboard = null!;
        private InputSettings.BackgroundBehavior _prevBg;
        private FfxGame _game = null!;
        private GameInput _input = null!;

        [SetUp]
        public void Setup()
        {
            _prevBg = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _keyboard = InputSystem.AddDevice<Keyboard>("CursorSoundInputTestKb");
            _keyboard.MakeCurrent();
            _game = new FfxGame(false);
            _input = new GameInput();
            GameInput.HoldAll = false;
            GameInput.HorizontalListNav = false;
            GameInput.SuppressDirectionalInput = false;
            GameInput.SuppressGameMouse = false;
            GameInput.OwnModeDrawn = false;
            GameInput.OwnModeKeys = false;
            GameInput.Turn = GameInput.TurnIdentity;
            GameInput.ResetBindings();
            Array.Clear(GameInput.PressesSent, 0, GameInput.PressesSent.Length);
            Array.Clear(GameInput.QuietTapsFed, 0, GameInput.QuietTapsFed.Length);
        }

        [TearDown]
        public void TearDown()
        {
            GameInput.OwnModeDrawn = false;
            GameInput.OwnModeKeys = false;
            _input.ReleaseHeld(_game);
            _input.Dispose();
            _game.Dispose();
            if (_keyboard != null && _keyboard.added) InputSystem.RemoveDevice(_keyboard);
            InputSystem.settings.backgroundBehavior = _prevBg;
        }

        /// <summary>The player taps Down: pressed and let go between two of the game's updates (one frame, two events).</summary>
        private void PlayerTapsDown()
        {
            double t = InputState.currentTime;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.DownArrow), time: t + 0.001);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(), time: t + 0.002);
            InputSystem.Update();
        }

        /// <summary>Frames of the game's updates going by two at a time, with no key held.</summary>
        private void IdleFrames(ref long update, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: update);
                update += 2;
            }
        }

        [Test]
        public void APlayersOwnTapOfTheKeyAfterAWalkIsTheirs()
        {
            long update = 100;
            // A walk's extra tap of Down: queued, fed, held, let go.
            _input.TapUpdates(Down, 2, quiet: true);
            IdleFrames(ref update, 4);
            Assert.That(GameInput.PressesSent[Down], Is.EqualTo(1), "the walk's tap was fed once");
            Assert.That(GameInput.QuietTapsFed[Down], Is.EqualTo(1), "and it was fed quiet");
            Assert.That(_input.IsScanTapBusy(Down), Is.False, "the walk's tap is over");

            PlayerTapsDown();
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[Down], Is.EqualTo(2), "the player's tap reached the game");
            Assert.That(GameInput.QuietTapsFed[Down], Is.EqualTo(1),
                "the player's own tap after the walk is not an extra tap of it: it sounds");
        }

        [Test]
        public void APlayersOwnTapOfTheKeyAfterAWalkWasReleasedMidTapIsTheirs()
        {
            long update = 200;
            _input.TapUpdates(Down, 2, quiet: true);
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update); // the quiet tap's hold begins
            Assert.That(GameInput.QuietTapsFed[Down], Is.EqualTo(1));

            // The menu closes while the walk's tap is still held: every held key is let go.
            _input.ReleaseHeld(_game);
            Assert.That(_input.SentKeyForTest(Down), Is.False, "the tap's key is up");

            IdleFrames(ref update, 2);
            PlayerTapsDown();
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[Down], Is.EqualTo(2), "the player's tap reached the game");
            Assert.That(GameInput.QuietTapsFed[Down], Is.EqualTo(1), "the player's own tap sounds: it is not the walk's");
        }

        [Test]
        public void OrdinaryTapsSentAfterAWalkWasReleasedAreNotFedQuiet()
        {
            // A walk's taps go one at a time: its first (loud) is held and its second (quiet) is queued behind it when
            // the view lets go of every key (the menu closed). The queue is dropped, and its quiet must go with it.
            var input = new GameInput();
            input.TapUpdates(Down, 2);
            input.TapUpdates(Down, 2, quiet: true);
            input.ReleaseHeld(_game);

            // Later, in another menu: two ordinary taps of the same key, each a whole move of the player's.
            input.TapUpdates(Down, 2);
            input.TapUpdates(Down, 2);
            bool fed(int update)
            {
                bool held = input.StepPacedTap(Down, update, update * 0.01, focused: true, paused: false, out bool quiet);
                Assert.That(quiet, Is.False, $"the ordinary tap held at update {update} is not fed quiet");
                return held;
            }
            Assert.That(fed(10), Is.True, "the first is held");
            Assert.That(fed(12), Is.False, "released after its two updates");
            Assert.That(fed(14), Is.True, "the second is held after the release gap: the walk's quiet is not left in the queue");
        }

        [Test]
        public void AQuietTapQueuedWhileThePlayerHoldsThatKeyIsTheirs()
        {
            long update = 300;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.DownArrow));
            InputSystem.Update();
            _input.Poll(_game, focused: true, captured: false, update: update);
            Assert.That(GameInput.PressesSent[Down], Is.EqualTo(1), "the player's press");

            _input.TapUpdates(Down, 2, quiet: true);
            IdleFrames(ref update, 6);
            Assert.That(GameInput.PressesSent[Down], Is.EqualTo(1), "the key is the player's: the walk's tap makes no press of its own");
            Assert.That(GameInput.QuietTapsFed[Down], Is.EqualTo(0), "and no quiet window");
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        [TestCase(8)]
        [TestCase(16)]
        public void AWalksTapsAreFedOnceEachFourUpdatesApartAtEveryGameSpeed(int updatesPerFrame)
        {
            // A walk (its first tap loud, three quiet) and the first tap of the player's next move: four or more
            // game updates between two fed taps whatever the frame rate, so the next is never inside a quiet window.
            _input.TapUpdates(Down, 2);
            _input.TapUpdates(Down, 2, quiet: true);
            _input.TapUpdates(Down, 2, quiet: true);
            _input.TapUpdates(Down, 2, quiet: true);
            _input.TapUpdates(Down, 2);
            long update = 400;
            var fedAt = new List<long>();
            int sent = 0;
            for (int frame = 0; frame < 400 / updatesPerFrame + 8 && sent < 5; frame++)
            {
                InputSystem.Update();
                _input.Poll(_game, focused: true, captured: false, update: update);
                if (GameInput.PressesSent[Down] > sent)
                {
                    Assert.That(GameInput.PressesSent[Down], Is.EqualTo(sent + 1), "one press a frame");
                    sent = GameInput.PressesSent[Down];
                    fedAt.Add(update);
                }
                update += updatesPerFrame;
            }
            Assert.That(sent, Is.EqualTo(5), $"{updatesPerFrame} updates a frame: every tap was fed once");
            Assert.That(GameInput.QuietTapsFed[Down], Is.EqualTo(3),
                $"{updatesPerFrame} updates a frame: the walk's three extra taps, and only they, were quiet");
            for (int i = 1; i < fedAt.Count; i++)
                Assert.That(fedAt[i] - fedAt[i - 1], Is.GreaterThanOrEqualTo(4),
                    $"{updatesPerFrame} updates a frame: taps {i - 1} and {i} are four updates apart");
        }

        [Test]
        public void PollWithAWalkInFlightAllocatesNothing()
        {
            long update = 500;
            for (int i = 0; i < 200; i++) _input.TapUpdates(Down, 2, quiet: (i & 1) == 1);
            Allocations.None("GameInput.Poll with a walk's taps in flight", () =>
            {
                for (int i = 0; i < 32; i++)
                {
                    _input.Poll(_game, focused: true, captured: false, update: update);
                    update += 2;
                }
            });
        }
    }
}
