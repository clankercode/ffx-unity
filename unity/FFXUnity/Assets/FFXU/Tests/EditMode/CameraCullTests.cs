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
    }
}
