// FFXU (lane B248, thunder-plains): the rule that keeps a window that follows a battler inside the picture.
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class FollowPlacementTests
    {
        private const float W = 1920, H = 1080, M = FollowPlacement.Margin;

        private static FollowPlacement Mid(float x, float y, float w = 160, float h = 24) =>
            FollowPlacement.Place(true, x, y, x / W, y / H, w, h, W, H);

        [Test]
        public void AMonsterMidScreenKeepsItsLabelCentredOverItsHead()
        {
            var p = Mid(960, 500);
            Assert.IsTrue(p.Shown);
            Assert.AreEqual(880, p.X, 0.01, "centred");
            Assert.AreEqual(476, p.Y, 0.01, "its bottom on the head");
            Assert.IsFalse(p.Below);
            Assert.AreEqual(FollowPlacement.None, p.Marker);
        }

        // The owner, 2026-12-10 (Thunder Plains, a Gold Element): "the monster's HP is off the top of the screen".
        [Test]
        public void AMonsterAtTheTopEdgeKeepsItsLabelInsideThePicture()
        {
            foreach (float head in new[] { 5f, 12f, 20f })
            {
                var p = Mid(960, head);
                Assert.IsTrue(p.Shown, "head " + head);
                Assert.That(p.Y, Is.GreaterThanOrEqualTo(M - 0.01), "the label's top is in the picture (head " + head + ")");
                Assert.That(p.Y + 24, Is.LessThanOrEqualTo(H - M + 0.01));
                Assert.IsTrue(p.Below, "no room above the head: the label is under it");
                Assert.AreEqual(FollowPlacement.None, p.Marker, "the head itself is on the screen");
            }
        }

        [Test]
        public void AMonsterOffTheScreenIsMarkedAtTheNearestEdge()
        {
            var up = FollowPlacement.Place(true, 960, -200, 0.5f, -0.2f, 160, 24, W, H);
            Assert.IsTrue(up.Shown, "still shown: pinned");
            Assert.AreEqual(M, up.Y, 0.01);
            Assert.AreEqual(FollowPlacement.Up, up.Marker, "above the picture");

            var left = FollowPlacement.Place(true, -300, 500, -0.2f, 0.5f, 160, 24, W, H);
            Assert.AreEqual(M, left.X, 0.01);
            Assert.AreEqual(FollowPlacement.LeftMark, left.Marker);

            var right = FollowPlacement.Place(true, W + 400, 500, 1.2f, 0.5f, 160, 24, W, H);
            Assert.AreEqual(W - M - 160, right.X, 0.01);
            Assert.AreEqual(FollowPlacement.RightMark, right.Marker);

            var down = FollowPlacement.Place(true, 960, H + 100, 0.5f, 1.2f, 160, 24, W, H);
            Assert.AreEqual(H - M - 24, down.Y, 0.01);
            Assert.AreEqual(FollowPlacement.Down, down.Marker);

            // the furthest side wins; on the screen, and within a tenth of its edge, there is no mark
            Assert.AreEqual(FollowPlacement.Up, FollowPlacement.MarkFor(0.5f, -0.6f));
            Assert.AreEqual(FollowPlacement.LeftMark, FollowPlacement.MarkFor(-0.9f, -0.2f));
            Assert.AreEqual(FollowPlacement.RightMark, FollowPlacement.MarkFor(1.5f, 0.5f));
            Assert.AreEqual(FollowPlacement.None, FollowPlacement.MarkFor(1.08f, -0.1f));
            Assert.AreEqual(FollowPlacement.None, FollowPlacement.MarkFor(-0.05f, 0.5f));
            Assert.AreEqual(FollowPlacement.None, FollowPlacement.MarkFor(0.5f, 1.05f));

            // a head just outside the picture: the label at the edge, without a mark
            var near = FollowPlacement.Place(true, 960, -40, 0.5f, -0.05f, 160, 24, W, H);
            Assert.IsTrue(near.Shown);
            Assert.AreEqual(M, near.Y, 0.01);
            Assert.AreEqual(FollowPlacement.None, near.Marker);
        }

        [Test]
        public void AMonsterBehindTheCameraOrAnUnlaidLayerHidesItsLabel()
        {
            Assert.IsFalse(FollowPlacement.Place(false, 960, 500, 0.5f, 0.5f, 160, 24, W, H).Shown, "behind the camera");
            Assert.IsFalse(FollowPlacement.Place(true, 960, 500, 0.5f, 0.5f, 160, 24, 0, 0).Shown, "no layer yet");
            Assert.IsFalse(FollowPlacement.Place(true, float.NaN, 500, 0.5f, 0.5f, 160, 24, W, H).Shown, "no place");
        }

        [Test]
        public void EveryHeadInThePictureAndAroundItGivesAWholeLabelInsideItsLayer()
        {
            var layer = new[] { (1920f, 1080f), (1280f, 720f), (1600f, 1200f) };
            foreach (var (lw, lh) in layer)
            foreach (float fx in new[] { -1.5f, -0.3f, -0.05f, 0f, 0.01f, 0.2f, 0.5f, 0.8f, 0.99f, 1f, 1.05f, 1.4f })
            foreach (float fy in new[] { -1.5f, -0.3f, -0.05f, 0f, 0.01f, 0.2f, 0.5f, 0.8f, 0.99f, 1f, 1.05f, 1.4f })
            foreach (var (w, h) in new[] { (160f, 24f), (420f, 60f), (3000f, 24f), (160f, 2000f) })
            {
                var p = FollowPlacement.Place(true, fx * lw, fy * lh, fx, fy, w, h, lw, lh);
                Assert.IsTrue(p.Shown);
                Assert.That(p.X, Is.GreaterThanOrEqualTo(M - 0.01), $"x at {fx},{fy} {w}x{h} in {lw}x{lh}");
                if (w <= lw - 2 * M) Assert.That(p.X + w, Is.LessThanOrEqualTo(lw - M + 0.01), $"right at {fx},{fy} {w}x{h} in {lw}x{lh}");
                Assert.That(p.Y, Is.GreaterThanOrEqualTo(M - 0.01), $"y at {fx},{fy} {w}x{h} in {lw}x{lh}");
                if (h <= lh - 2 * M) Assert.That(p.Y + h, Is.LessThanOrEqualTo(lh - M + 0.01), $"bottom at {fx},{fy} {w}x{h} in {lw}x{lh}");
                // a mark only past the band around the picture's edge
                float e = FollowPlacement.Edge;
                bool off = fx < -e || fx > 1f + e || fy < -e || fy > 1f + e;
                Assert.AreEqual(off, p.Marker != FollowPlacement.None, $"mark at {fx},{fy}");
            }
        }

        [Test]
        public void AWiderLabelThanItsLayerSitsAtTheMargin()
        {
            var p = Mid(960, 500, 4000, 24);
            Assert.AreEqual(M, p.X, 0.01);
            Assert.AreEqual(M, Mid(960, 500, 160, 4000).Y, 0.01);
        }

        // The owner, 2026-12-13 (Thunder Plains, a battle, Battle camera controls on): "Camera3053ato3600" at the top
        // centre: the Iron Giant's HP label, pinned to the top edge while it was off the screen, lay over the camera
        // toolbar's "Camera · auto". Before lane B252 the label kept y = Margin over the toolbar (this failed).
        [Test]
        public void ALabelPinnedToTheTopKeepsClearOfTheCameraToolbar()
        {
            var tool = new UnityEngine.Rect(900, 2, 120, 22);
            var up = FollowPlacement.Place(true, 960, -200, 0.5f, -0.2f, 160, 24, W, H, tool);
            Assert.IsTrue(up.Shown);
            Assert.AreEqual(FollowPlacement.Up, up.Marker, "still marked as above the screen");
            Assert.That(up.Y, Is.GreaterThanOrEqualTo(tool.yMax), "under the toolbar, not over it");
            bool crosses = up.X < tool.xMax && up.X + 160 > tool.xMin && up.Y < tool.yMax && up.Y + 24 > tool.yMin;
            Assert.IsFalse(crosses);

            // a label away from the toolbar, or with no toolbar drawn, stays where it was
            var aside = FollowPlacement.Place(true, 200, -200, 0.1f, -0.2f, 160, 24, W, H, tool);
            Assert.AreEqual(M, aside.Y, 0.01, "nothing to keep clear of at the left");
            var none = FollowPlacement.Place(true, 960, -200, 0.5f, -0.2f, 160, 24, W, H, default);
            Assert.AreEqual(M, none.Y, 0.01, "no toolbar: the top edge");
            var mid = FollowPlacement.Place(true, 960, 500, 0.5f, 0.5f, 160, 24, W, H, tool);
            Assert.AreEqual(476, mid.Y, 0.01, "a label mid-screen is untouched");
        }
    }
}
