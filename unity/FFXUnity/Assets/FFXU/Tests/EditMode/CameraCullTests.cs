// FFXU (lane B35, camera-cull): the game's draw choice split into its camera part and the rest.
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// With the game's camera a character shows exactly when the game drew it; with FFXU's own cameras (Third, First,
    /// Free) also when the game hid it only for its camera (<c>Ch_CullByDistance</c>'s hide bits 0x08 and 0x20).
    /// </summary>
    public sealed class CameraCullTests
    {
        private const int NoMagic = -1;

        /// <summary>An NPC the game would draw: cull applies, alpha 1, a unit matrix, a bone.</summary>
        private static Actor Npc(byte hidden = 0, bool drawn = false, ushort id = 0x2001)
        {
            var a = new Actor
            {
                Id = id, Kind = (byte)(id >> 12), Model = "n081", Hidden = hidden, Alpha = 1, Drawn = drawn,
                Flags = GameStateView.CullApplies, World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 0, 7, 1 },
            };
            a.Bones = new List<Bone> { new Bone() };
            return a;
        }

        [Test]
        public void TheGamesCameraKeepsTheGamesChoice()
        {
            Assert.That(GameStateView.Shows(Npc(drawn: true), NoMagic, ownCamera: false), Is.True, "drawn by the game: shown");
            Assert.That(GameStateView.Shows(Npc(hidden: 0x08), NoMagic, ownCamera: false), Is.False, "out of the game camera's view: hidden as before");
            Assert.That(GameStateView.Shows(Npc(hidden: 0x20), NoMagic, ownCamera: false), Is.False, "past its clip distance: hidden as before");
            Assert.That(GameStateView.Shows(Npc(hidden: 0x01), NoMagic, ownCamera: false), Is.False);
        }

        [Test]
        public void TheGamesCameraIsExactlyDrawn()
        {
            // every combination of the inputs gives the old answer with the game's camera
            foreach (bool drawn in new[] { false, true })
            foreach (byte hidden in new byte[] { 0, 1, 8, 0x12, 0x20, 0x28, 0x29 })
            foreach (float alpha in new[] { 0f, .5f, 1f })
            {
                var a = Npc(hidden, drawn); a.Alpha = alpha;
                Assert.That(GameStateView.Shows(a, NoMagic, ownCamera: false), Is.EqualTo(GameStateView.Drawn(a)), $"drawn {drawn} hide 0x{hidden:x} alpha {alpha}");
            }
        }

        [Test]
        public void OwnCamerasShowWhatOnlyTheGamesCameraCulled()
        {
            Assert.That(GameStateView.Shows(Npc(hidden: 0x08), NoMagic, ownCamera: true), Is.True, "behind the game's camera, maybe in ours");
            Assert.That(GameStateView.Shows(Npc(hidden: 0x20), NoMagic, ownCamera: true), Is.True, "far from the game's camera: everything loaded shows");
            Assert.That(GameStateView.Shows(Npc(hidden: 0x28), NoMagic, ownCamera: true), Is.True);
            Assert.That(GameStateView.Shows(Npc(drawn: true), NoMagic, ownCamera: true), Is.True, "what the game draws stays drawn");
        }

        [Test]
        public void OwnCamerasKeepTheGamesOtherHides()
        {
            // the script's hide (1), the 0x10/0x12 states, any camera bit together with another
            foreach (byte hidden in new byte[] { 0x01, 0x02, 0x10, 0x12, 0x09, 0x21, 0x80 })
                Assert.That(GameStateView.Shows(Npc(hidden), NoMagic, ownCamera: true), Is.False, $"hide 0x{hidden:x}");
            // undrawn with a clear hide byte: skipped for another reason (purged, a per-id case), not culled
            Assert.That(GameStateView.Shows(Npc(), NoMagic, ownCamera: true), Is.False);
        }

        [Test]
        public void OwnCamerasKeepTheNonCameraReasons()
        {
            var purged = Npc(0x08); purged.Flags2 = 0x20;
            Assert.That(GameStateView.Shows(purged, NoMagic, true), Is.False, "flags2 0x20: the model purged");
            var faded = Npc(0x08); faded.Alpha = 0;
            Assert.That(GameStateView.Shows(faded, NoMagic, true), Is.False, "alpha 0");
            var parked = Npc(0x08); parked.World = new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5, 0, 7, 1 };
            Assert.That(GameStateView.Shows(parked, NoMagic, true), Is.False, "a matrix without size (parked)");
            var unread = Npc(0x08); unread.Bones.Clear();
            Assert.That(GameStateView.Shows(unread, NoMagic, true), Is.False, "no skeleton read");
            var noCull = Npc(0x08); noCull.Flags = 0;
            Assert.That(GameStateView.Shows(noCull, NoMagic, true), Is.False, "the cull never applies to it: 0x08 is not the camera's");
        }

        [Test]
        public void OwnCamerasKeepThePerIdAndMagicCases()
        {
            Assert.That(GameStateView.Shows(Npc(0x08, id: 0x0001), 0x13c, true), Is.False, "magic 0x13c hides kind 0");
            Assert.That(GameStateView.Shows(Npc(0x08, id: 0x3001), 0x13c, true), Is.False, "and kind 3");
            Assert.That(GameStateView.Shows(Npc(0x08, id: 0x2001), 0x13c, true), Is.True, "not kind 2");
            var effect = Npc(0x08); effect.Flags |= 0x2000;
            Assert.That(GameStateView.Shows(effect, 0x280, true), Is.False, "F_DRAW_EFFECT under magic 0x280");
            Assert.That(GameStateView.Shows(effect, 0x245, true), Is.False, "and 0x245");
            Assert.That(GameStateView.Shows(effect, NoMagic, true), Is.True, "no such magic");
            Assert.That(GameStateView.Shows(Npc(0x08, id: 0x10d3), 0xa8, true), Is.False, "0x10d3 under magic 0xa8");
            Assert.That(GameStateView.Shows(Npc(0x08, id: 0x5075), NoMagic, true), Is.False, "0x5075's own hide table");
        }

        [Test]
        public void WidescreenGameCameraShowsFrustumCulledActorsButKeepsClipDistanceAndOtherHides()
        {
            // Lane B159 (lchb01 flag, ptkl16 pier lady): Hidden == 0x08 (frustum cull) shows on wider viewports when
            // inside Unity's frustum, while Hidden == 0x20 (ChrSetClipZ) and all other hides stay hidden in Game mode.
            Assert.That(GameStateView.CulledByGameFrustum(Npc(hidden: 0x08), NoMagic), Is.True, "0x08 alone is frustum cull");
            Assert.That(GameStateView.CulledByGameFrustum(Npc(hidden: 0x20), NoMagic), Is.False, "0x20 is ChrSetClipZ distance clip");
            Assert.That(GameStateView.CulledByGameFrustum(Npc(hidden: 0x28), NoMagic), Is.False, "0x20|0x08 still respects ChrSetClipZ");
            Assert.That(GameStateView.CulledByGameFrustum(Npc(hidden: 0x01), NoMagic), Is.False, "event hide stays hidden");

            Assert.That(GameStateView.Shows(Npc(hidden: 0x08), NoMagic, ownCamera: false, widerInFrustum: true), Is.True,
                "widescreen Game camera shows 0x08 actors inside Unity's frustum");
            Assert.That(GameStateView.Shows(Npc(hidden: 0x08), NoMagic, ownCamera: false, widerInFrustum: false), Is.False,
                "0x08 actors outside Unity's frustum or at 16:9 stay culled");
            Assert.That(GameStateView.Shows(Npc(hidden: 0x20), NoMagic, ownCamera: false, widerInFrustum: true), Is.False,
                "ChrSetClipZ (0x20) is never overridden by widescreen Game camera");
            Assert.That(GameStateView.Shows(Npc(hidden: 0x01), NoMagic, ownCamera: false, widerInFrustum: true), Is.False,
                "script/event hide (0x01) is never overridden");

            Assert.That(GameStateView.ViewWiderThanGame(Viewport.For(16f / 9f), 16f / 9f), Is.False, "16:9 matches game 16:9");
            Assert.That(GameStateView.ViewWiderThanGame(Viewport.For(21f / 9f), 16f / 9f), Is.True, "21:9 sees wider than 16:9");
            Assert.That(GameStateView.ViewWiderThanGame(Viewport.For(16f / 9f), 4f / 3f), Is.True, "16:9 sees wider than 4:3");
            Assert.That(GameStateView.ViewWiderThanGame(Viewport.For(0.75f), 16f / 9f), Is.True, "portrait Vert- sees taller than 16:9");
        }

        [Test]
        public void PaddedFrustumIncludesWidescreenSideActorsAndExcludesBehindCamera()
        {
            // Camera at origin looking along +Z with 30 deg vertical FOV
            var cam = new GameStateView.CameraFrame(
                new FFXU.Gd.Transform3D(FFXU.Gd.Basis.Identity, UnityEngine.Vector3.zero),
                30f * UnityEngine.Mathf.Deg2Rad, 65536f, 16f / 9f, false, UnityEngine.Vector2.zero, 0f, 0f);
            // At z = 140, half-height = 140 * tan(15 deg) = 37.51.
            // 16:9 half-width = 66.7, 21:9 half-width = 87.5.
            // An actor at x = -78, z = 140 is outside 16:9 (hence Hidden == 0x08) but inside 21:9!
            var planes21 = new UnityEngine.Plane[6];
            GameStateView.GameFrustumPlanes(cam, Viewport.For(21f / 9f), planes21);
            Assert.That(GameStateView.InPaddedFrustum(planes21, new UnityEngine.Vector3(-78f, 0f, 140f)), Is.True,
                "actor in the 21:9 side strip is inside the 21:9 frustum");
            Assert.That(GameStateView.InPaddedFrustum(planes21, new UnityEngine.Vector3(0f, 0f, -150f)), Is.False,
                "actor behind the camera stays culled");
        }
    }
}
