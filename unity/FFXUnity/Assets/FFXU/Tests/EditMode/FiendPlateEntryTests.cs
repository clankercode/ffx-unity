// FFXU (lane B533, fiend-plate-entry): a followed HUD plate must not be drawn until its target has a valid
// screen point, and the first valid point snaps there (owner build 236: the Ice Flan plate appeared at the top
// of the screen for a few seconds before floating down).
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public class FiendPlateEntryTests
    {
        private const float W = 1920f, H = 1080f, Gap = 8f, Inset = 8f;

        private static HudFollowLayout.Input Input(float x, float y, float depth = 10f, bool wasPlaced = false, float prevOffset = 0f)
            => new HudFollowLayout.Input
            {
                Slot = 0, HeadX = x, HeadY = y, Width = 200f, Height = 26f, Depth = depth,
                PrevOffset = prevOffset, PrevOffsetX = 0f, WasPlaced = wasPlaced,
            };

        private static int PlaceOnce(HudFollowLayout.Input input, HudFollowLayout.Output[] outputs)
            => HudFollowLayout.Place(new[] { input }, 1, (Rect[])null, 0, false, default, W, H, Gap, Inset,
                ModHudOverlap.Stack, ModHudAvoidHud.MoveUp, 0.4f, HudFollowLayout.EaseAlpha(1.0 / 60.0), outputs);

        // Frames 0..N with no valid point (NaN head, behind the camera, or a non-finite depth) must draw
        // nothing at all - never a plate clamped to the top inset.
        [Test]
        public void AFollowGroupWithNoValidPointDrawsNothing()
        {
            var outputs = new HudFollowLayout.Output[1];
            float[][] bad =
            {
                new[] { float.NaN, 500f, 10f },
                new[] { 960f, float.NaN, 10f },
                new[] { float.PositiveInfinity, 500f, 10f },
                new[] { 960f, float.NegativeInfinity, 10f },
                new[] { 960f, 500f, 0f },
                new[] { 960f, 500f, -3f },
                new[] { 960f, 500f, float.NaN },
            };
            foreach (var b in bad)
            {
                var input = Input(b[0], b[1], b[2]);
                int n = PlaceOnce(input, outputs);
                Assert.AreEqual(0, n, $"head ({b[0]},{b[1]}) depth {b[2]}: nothing may be placed");
            }
        }

        // After frames with no valid point, the first valid point snaps the plate straight above the head:
        // no travel from any fallback position, and WasPlaced=false even after the gap.
        [Test]
        public void FirstValidPointAfterNoPointFramesSnapsAboveTheHead()
        {
            var outputs = new HudFollowLayout.Output[1];
            for (int f = 0; f < 5; f++)
                Assert.AreEqual(0, PlaceOnce(Input(float.NaN, float.NaN), outputs), $"frame {f}: no point, no plate");

            int n = PlaceOnce(Input(960f, 600f), outputs);
            Assert.AreEqual(1, n, "the first valid point must place the plate");
            Assert.IsTrue(outputs[0].Placed);
            // gap above the head, plate bottom exactly gap above HeadY
            Assert.AreEqual(600f - Gap, outputs[0].Rect.yMax, 0.01f, "plate bottom sits the gap above the head");
            Assert.AreEqual(600f - Gap - 26f, outputs[0].Rect.y, 0.01f, "first drawn plate is already at the head, not travelling");

            // a wave change / leave-view gap then reappearance: WasPlaced stays false, so the offset snaps too
            Assert.AreEqual(0, PlaceOnce(Input(float.NaN, 600f), outputs));
            n = PlaceOnce(Input(400f, 300f), outputs);
            Assert.AreEqual(1, n);
            Assert.AreEqual(300f - Gap, outputs[0].Rect.yMax, 0.01f, "reappearance snaps to the new head point");
        }

        // A head off-screen (above, below or beside the layer) counts as no point: nothing drawn, and
        // no plate clamped to the top inset floating down as the head enters. The first on-screen
        // point then appears snapped at the point.
        [Test]
        public void AnOffScreenHeadDrawsNothingUntilItEntersTheLayer()
        {
            var outputs = new HudFollowLayout.Output[1];
            float[][] off =
            {
                new[] { 960f, -100f },       // above (the Evil Eye at spawn)
                new[] { 960f, H + 100f },    // below
                new[] { -50f, 500f },        // left
                new[] { W + 50f, 500f },     // right
            };
            foreach (var o in off)
            {
                int n = PlaceOnce(Input(o[0], o[1]), outputs);
                Assert.AreEqual(0, n, $"off-screen head ({o[0]},{o[1]}): nothing may be placed");
            }
            // the head enters the layer: the plate appears at the point, no travel from the inset
            int placed = PlaceOnce(Input(960f, 600f), outputs);
            Assert.AreEqual(1, placed);
            Assert.AreEqual(600f - Gap, outputs[0].Rect.yMax, 0.01f, "entry frame: plate bottom sits the gap above the head");
            // and leaving the view again hides it at once (no clamp, no drift back)
            Assert.AreEqual(0, PlaceOnce(Input(960f, -200f), outputs), "leaving the top hides the plate at once");
        }

        // Lane B533: after battle entry (the spawn pose's first samples), the held envelope offset must
        // snap to the settled raw head at once, not drift back over seconds at the drift cap (the Ice
        // Flan plate sat at the top inset for ~3 s while its true head was mid-screen).
        [Test]
        public void ASettledHeadFarFromTheHeldOffsetSnapsInsteadOfDrifting()
        {
            var sm = new OverheadAnchorSmoother();
            var body = new Vector3(0f, 0f, 0f);
            const float h = 40f;
            // Spawn-pose sample: the head far above the body (the entry artefact).
            sm.StepWorld(3, 99, body + new Vector3(0f, 150f, 0f), body, h, 0.0, snap: false);
            sm.StepWorld(3, 99, body + new Vector3(0f, 150f, 0f), body, h, 0.05, snap: false);
            // The model settles: raw head at its steady offset, ~4 heights from the held one.
            var settled = body + new Vector3(0f, 30f, 0f);
            var got = sm.StepWorld(3, 99, settled, body, h, 0.10, snap: false);
            Assert.That(got, Is.EqualTo(settled), "a far-diverged held offset must snap to the raw head, not drift");
        }

        // A valid head near the top still places inside the layer (not skipped, not off-screen).
        [Test]
        public void AValidHeadNearTheTopStillPlacesInsideTheLayer()
        {
            var outputs = new HudFollowLayout.Output[1];
            int n = PlaceOnce(Input(960f, 20f), outputs);
            Assert.AreEqual(1, n);
            Assert.GreaterOrEqual(outputs[0].Rect.y, Inset - 0.01f);
            Assert.LessOrEqual(outputs[0].Rect.yMax, H - Inset + 0.01f);
        }
    }
}
