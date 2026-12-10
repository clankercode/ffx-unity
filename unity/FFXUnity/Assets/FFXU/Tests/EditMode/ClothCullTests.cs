// FFXU (lane B218, cloth-cull-root): the C# cloth's off-screen cull and every reader of it (the census, the counters)
// decide on the same root in the same frame: the root drawn that frame, not one saved at the game update.
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class ClothCullTests
    {
        private const ushort Walker = 17, Still = 4;

        private static Actor At(ushort slot, string model, float x, float z) => new Actor
        {
            Slot = slot, Id = (ushort)(0x2000 + slot), Kind = 2, Model = model, Drawn = false, Alpha = 1,
            World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, 0, z, 1 },
        };

        private static Snapshot Snap(uint update, params Actor[] actors)
        {
            var s = new Snapshot { Update = update };
            foreach (var a in actors) s.Actors.Add(a);
            return s;
        }

        /// <summary>A camera at the origin looking along +Z (30° high, 16:9), as CameraCullTests builds it.</summary>
        private static Plane[] Planes()
        {
            var cam = new GameStateView.CameraFrame(
                new FFXU.Gd.Transform3D(FFXU.Gd.Basis.Identity, Vector3.zero),
                30f * Mathf.Deg2Rad, 65536f, 16f / 9f, false, Vector2.zero, 0f, 0f);
            var planes = new Plane[6];
            GameStateView.GameFrustumPlanes(cam, Viewport.For(16f / 9f), planes);
            return planes;
        }

        private static Vector3 RootOf(GameStateView view, ushort slot)
        {
            foreach (var f in view.Actors()) if (f.Actor.Slot == slot) return f.Root.Origin;
            Assert.Fail($"slot {slot} not drawn");
            return default;
        }

        [Test]
        public void TheCullAndTheCensusAgreeEveryFrameAsARootCrossesTheBoxEdge()
        {
            var planes = Planes();
            using var cloth = new ClothView();
            var view = new GameStateView();
            // a walker that crosses the padded box's right edge between update 1 and 2 (45 units: interpolated, no warp),
            // and one standing well inside the view
            var before = Snap(1, At(Walker, "w012", 90f, 140f), At(Still, "c003", 0f, 140f));
            var after = Snap(2, At(Walker, "w012", 135f, 140f), At(Still, "c003", 0f, 140f));
            // drawn frames: the update's own frames (alpha rising), then the game held (the Free camera): alpha 1, no update
            var alphas = new List<float> { 0f, .088f, .25f, .5f, .75f, 1f };
            for (int i = 0; i < 30; i++) alphas.Add(1f);
            int frame = 100, inBox = 0, outBox = 0, staleWrong = 0;
            bool? savedAtUpdate = null;
            foreach (float alpha in alphas)
            {
                frame++;
                view.FrameOverride = frame;
                view.SetStateForTest(before, after, alpha, decoded: 7);
                cloth.DecideOffScreenForTest(view, planes, frame, Walker, Still);

                // the census's question, asked as the census asks it (slot and frame), against the root drawn this frame
                Vector3 drawn = RootOf(view, Walker);
                bool offNow = !GameStateView.InPaddedFrustum(planes, drawn);
                Assert.That(cloth.SkipsOffScreen(Walker, frame), Is.EqualTo(offNow),
                    $"frame {frame} alpha {alpha}: the cull and the drawn root {drawn} agree");
                Assert.That(cloth.SkipsOffScreen(Still, frame), Is.False, $"frame {frame}: the one in view is never culled");
                Assert.That(cloth.SkipsOffScreen(Walker, frame - 1), Is.False, "another frame's question gets no answer");
                if (offNow) outBox++; else inBox++;

                // B194's rule: the root saved when the list was built (the update's first drawn frame, alpha .088 in the log)
                if (alpha == .088f) savedAtUpdate = !GameStateView.InPaddedFrustum(planes, drawn);
                if (savedAtUpdate is bool stale && stale != offNow) staleWrong++;
            }
            Assert.That(inBox, Is.GreaterThan(0), "the walker is in the box on some frames");
            Assert.That(outBox, Is.GreaterThan(0), "and out of it on others: the case crosses the edge");
            Assert.That(staleWrong, Is.GreaterThan(30), "a root saved at the update disagrees for the whole hold (the bug)");
        }

        [Test]
        public void TheIndependentInViewCheckSeesAWrongCullAndSparesTheEdge()
        {
            var planes = Planes();
            // well inside the view: a cull of this root would be wrong, whatever the cull itself decided
            Assert.That(HdSleevesSelfTest.ClearlyInside(planes, new Vector3(0f, 0f, 140f)), Is.True);
            // behind the camera and far to the side: not in view
            Assert.That(HdSleevesSelfTest.ClearlyInside(planes, new Vector3(0f, 0f, -400f)), Is.False);
            Assert.That(HdSleevesSelfTest.ClearlyInside(planes, new Vector3(900f, 0f, 140f)), Is.False);
            // the cull's own agreement test: every root the cull calls off screen is not clearly inside
            using var cloth = new ClothView();
            var view = new GameStateView { FrameOverride = 7 };
            view.SetStateForTest(null, Snap(3, At(Walker, "w012", 0f, 140f), At(Still, "c003", 0f, -400f)), 1f, decoded: 1);
            cloth.DecideOffScreenForTest(view, planes, 7, Walker, Still);
            Assert.That(cloth.SkipsOffScreen(Still, 7), Is.True);
            Assert.That(HdSleevesSelfTest.ClearlyInside(planes, RootOf(view, Still)), Is.False);
            Assert.That(cloth.SkipsOffScreen(Walker, 7), Is.False);
        }

        [Test]
        public void AForcedCharacterAndAStrangerAreNeverCulled()
        {
            var planes = Planes();
            using var cloth = new ClothView();
            var view = new GameStateView { FrameOverride = 5 };
            // both far behind the camera
            view.SetStateForTest(null, Snap(3, At(Walker, "w012", 0f, -400f), At(Still, "c003", 0f, -400f)), 1f, decoded: 1);
            ClothFallback.Forced.Add("c003");
            try
            {
                cloth.DecideOffScreenForTest(view, planes, 5, Walker, Still);
                Assert.That(cloth.SkipsOffScreen(Walker, 5), Is.True, "behind the camera: culled");
                Assert.That(cloth.SkipsOffScreen(Still, 5), Is.False, "a forced character's cloth always runs");
                Assert.That(cloth.SkipsOffScreen(9, 5), Is.False, "a slot with no C# cloth is not culled");
            }
            finally { ClothFallback.Forced.Remove("c003"); }
        }
    }
}
