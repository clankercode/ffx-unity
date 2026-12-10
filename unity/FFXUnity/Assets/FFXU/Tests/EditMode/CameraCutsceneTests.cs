using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B221 (fp-cutscene-lag): a run may start in a camera mode (<c>--camera=</c>, <c>--camera-lock</c>), and
    /// while the game has the control (a cutscene, an event) the own cameras leave the game its own costs.
    /// </summary>
    public sealed class CameraCutsceneTests
    {
        [Test]
        public void AModesNameAsTheCommandLineGivesIt()
        {
            Assert.That(CameraMath.ParseMode("game"), Is.EqualTo(CameraMode.Game));
            Assert.That(CameraMath.ParseMode("free"), Is.EqualTo(CameraMode.Free));
            Assert.That(CameraMath.ParseMode("third"), Is.EqualTo(CameraMode.Third));
            Assert.That(CameraMath.ParseMode("3rd"), Is.EqualTo(CameraMode.Third));
            Assert.That(CameraMath.ParseMode("first"), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.ParseMode(" FIRST "), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.ParseMode("1st"), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.ParseMode("3"), Is.EqualTo(CameraMode.First), "the operations menu's order");
        }

        [Test]
        public void AnythingElseIsNoMode()
        {
            foreach (string text in new string?[] { null, "", " ", "second", "4", "-1", "first person", "gamecamera" })
                Assert.That(CameraMath.ParseMode(text), Is.Null, $"'{text}'");
        }

        private const int NoMagic = -1;

        /// <summary>An NPC the game's camera culled (hidden for its frustum and its clip distance): a unit matrix, a bone.</summary>
        private static Actor Culled(byte hidden = 0x28, bool drawn = false)
        {
            var a = new Actor
            {
                Id = 0x2001, Kind = 2, Model = "n081", Hidden = hidden, Alpha = 1, Drawn = drawn,
                Flags = GameStateView.CullApplies, World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 0, 7, 1 },
            };
            a.Bones = new List<Bone> { new Bone() };
            return a;
        }

        [Test]
        public void AnOwnCameraShowsAGameCulledCharacterOnlyInsideItsFrustum()
        {
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(), NoMagic, inFrustum: true), Is.True,
                "inside the own camera's frustum: shown");
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(0x08), NoMagic, inFrustum: true), Is.True);
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(), NoMagic, inFrustum: false), Is.False,
                "behind the own camera: neither posed nor clothed, as with the game's camera");
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(hidden: 0, drawn: true), NoMagic, inFrustum: false), Is.True,
                "what the game draws stays drawn");
        }

        [Test]
        public void TheLeaderAnOwnCameraFollowsStaysShownWhereverItStands()
        {
            // the eye and the boom reach a teleported leader a few frames late, and the leader is found again only among
            // the shown (CameraModes.FindLeader)
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(), NoMagic, inFrustum: false, followed: true), Is.True,
                "outside the frustum, but followed");
            Assert.That(GameStateView.ShowsInOwnCamera(Culled(0x38), NoMagic, inFrustum: false, followed: true), Is.False,
                "followed does not lift the other hides");
        }

        [Test]
        public void TheGamesCameraKeepsItsWiderFrustumRule()
        {
            Assert.That(GameStateView.Shows(Culled(0x08), NoMagic, ownCamera: false, widerInFrustum: true), Is.True,
                "culled by the game's narrow frustum, inside the wider view");
            Assert.That(GameStateView.Shows(Culled(0x08), NoMagic, ownCamera: false, widerInFrustum: false), Is.False);
            Assert.That(GameStateView.Shows(Culled(), NoMagic, ownCamera: false, widerInFrustum: true), Is.False,
                "past its clip distance: stays hidden");
        }

        [Test]
        public void TheFrustumCullsOnlyOnceAnOwnCameraHasDrawnAFrameWithoutACut()
        {
            Assert.That(GameStateView.OwnCullApplies(true, true, false, true), Is.True);
            Assert.That(GameStateView.OwnCullApplies(true, true, true, true), Is.False, "a cut: the planes are the old view's");
            Assert.That(GameStateView.OwnCullApplies(true, true, false, false), Is.False, "first frame of an own camera");
            Assert.That(GameStateView.OwnCullApplies(true, false, false, true), Is.False, "no camera");
            Assert.That(GameStateView.OwnCullApplies(false, true, false, true), Is.False, "the game's camera");
        }

        [Test]
        public void TheOldOwnCameraRuleIsTheShowsAllOne()
        {
            // the diagnostic A/B --own-camera-shows-all keeps the rule of before the lane
            Assert.That(GameStateView.Shows(Culled(), NoMagic, ownCamera: true), Is.True, "wherever it stands");
        }

        [Test]
        public void TheOtherHidesStillHoldForAnOwnCamera()
        {
            foreach (byte hidden in new byte[] { 0x01, 0x29, 0x38 })
                Assert.That(GameStateView.ShowsInOwnCamera(Culled(hidden), NoMagic, inFrustum: true), Is.False,
                    $"hide 0x{hidden:x}");
            var purged = Culled();
            purged.Flags2 = 0x20;
            Assert.That(GameStateView.ShowsInOwnCamera(purged, NoMagic, inFrustum: true), Is.False, "the model purged");
        }
    }
}
