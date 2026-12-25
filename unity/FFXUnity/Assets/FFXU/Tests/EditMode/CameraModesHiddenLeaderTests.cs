// FFXU (lane mp-scene-actors): the own cameras follow a leader a mod hides (API 69).
#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// A mod that walks as somebody of the room hides the player's own character (<c>ffxu.field.set_leader_hidden</c>). He
    /// still walks, unseen, with his matrix and bones live, and the Third and First person cameras go on following him. One
    /// the game hides itself is nobody to follow, as before.
    /// </summary>
    public sealed class CameraModesHiddenLeaderTests
    {
        private const float X = 24, Y = -2, Z = -233;
        private int _frame;

        [SetUp, TearDown]
        public void Reset()
        {
            CameraModes.LeaderHiddenByMod = false;
            SceneHold.Clear();
        }

        private static Actor Person(ushort slot, bool player, byte hidden, bool drawn, float x = X) => new Actor
        {
            Slot = slot, Id = (ushort)(slot + 1), Kind = 0, Model = "c00" + (slot + 1), Player = player, Hidden = hidden, Alpha = 1, Drawn = drawn,
            World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, Y, Z, 1 },
            Bones = new List<Bone> { new Bone { Matrix = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -16, 0, 1 } } },
        };

        private GameStateView Room(params Actor[] actors)
        {
            var s = new Snapshot { Update = (uint)++_frame };
            s.World.PlayerControl = true;
            s.Camera.Scene3d = true;
            s.Actors.AddRange(actors);
            var view = new GameStateView { FrameOverride = _frame };
            view.SetStateForTest(null, s, 1, _frame);
            return view;
        }

        /// <summary>The slot <c>FindLeader</c> takes, and the mode drawn for First person then.</summary>
        private static (int Slot, CameraMode Drawn) Follow(GameStateView view, bool byMod, bool locked = false, int before = -1)
        {
            CameraModes.LeaderHiddenByMod = byMod;
            int slot = CameraModes.LeaderIn(view.Actors(), locked, before) is { } at && at >= 0 ? view.Actors()[at].Actor.Slot : -1;
            var scene = new CameraMath.Scene { PlayerControl = true, Scene3d = true, Leader = slot >= 0 };
            return (slot, CameraMath.Effective(CameraMode.First, scene, locked));
        }

        [Test]
        public void ALeaderAModHidesIsStillFollowed()
        {
            // the event bit alone, as the native side sets it, and with the game's camera culling him too
            foreach (byte hidden in new byte[] { 1, 1 | GameStateView.FrustumHideBit, 1 | GameStateView.DistanceHideBit })
            {
                var room = Room(Person(3, false, 0, true, 50), Person(0, true, hidden, false));
                Assert.That(room.Actors()[1].Shown, Is.False, "he is not drawn");
                Assert.That(Follow(room, byMod: true), Is.EqualTo((0, CameraMode.First)), $"hide byte {hidden:x}");
                Assert.That(Follow(room, byMod: true, locked: true), Is.EqualTo((0, CameraMode.First)));
            }
        }

        [Test]
        public void ALeaderTheGameHidesIsNot()
        {
            var room = Room(Person(3, false, 0, true, 50), Person(0, true, 1, false));
            Assert.That(Follow(room, byMod: false), Is.EqualTo((-1, CameraMode.Game)));
            // hidden by a battle or an effect as well: that is not the mod's bit
            foreach (byte hidden in new byte[] { 0x10, 0x02, 0x11, 0x03 })
                Assert.That(Follow(Room(Person(0, true, hidden, false)), byMod: true).Slot, Is.EqualTo(-1), $"hide byte {hidden:x}");
        }

        [Test]
        public void OneWithoutABodyIsNobodyToFollow()
        {
            var faded = Person(0, true, 1, false);
            faded.Alpha = 0;
            Assert.That(Follow(Room(faded), byMod: true).Slot, Is.EqualTo(-1));
            var noBones = Person(0, true, 1, false);
            noBones.Bones.Clear();
            Assert.That(Follow(Room(noBones), byMod: true).Slot, Is.EqualTo(-1), "its model is not read yet");
            var flat = Person(0, true, 1, false);
            flat.World = new float[16];
            Assert.That(Follow(Room(flat), byMod: true).Slot, Is.EqualTo(-1));
        }

        [Test]
        public void TheUpdateThatShowsOrHidesHimLosesNobody()
        {
            // the flag and the picture come from two reads: either may be one update ahead
            Assert.That(Follow(Room(Person(0, true, 0, true)), byMod: true).Slot, Is.EqualTo(0), "asked for, still drawn");
            Assert.That(Follow(Room(Person(0, true, 0, true)), byMod: false).Slot, Is.EqualTo(0), "seen again");
        }

        [Test]
        public void ALockedCameraKeepsWhomItFollowed()
        {
            // the old rule (lane B41): in a talk nobody is the player's, and the one followed before is kept
            var talk = Room(Person(3, false, 0, true, 50), Person(0, false, 0, true));
            Assert.That(Follow(talk, byMod: false, locked: true, before: 0).Slot, Is.EqualTo(0));
            Assert.That(Follow(talk, byMod: false, locked: false, before: 0).Slot, Is.EqualTo(-1));
            // a hidden player is still the player: nobody else is taken for him
            var hidden = Room(Person(3, false, 0, true, 50), Person(0, true, 1, false));
            Assert.That(Follow(hidden, byMod: true, locked: true, before: 3).Slot, Is.EqualTo(0));
        }
    }
}
