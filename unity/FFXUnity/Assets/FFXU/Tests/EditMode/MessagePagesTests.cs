using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B248: a multi-page message shows one page at a time, with the game's mark while another follows (the owner,
    /// 2026-12-11: the Thunder Plains Agency's record "runs together"). The page itself is the core's
    /// (native message_text.rs); this is the window's side of it.
    /// </summary>
    public sealed class MessagePagesTests
    {
        private static MessageView View(out GameObject host)
        {
            host = new GameObject("message pages test");
            return new MessageView(new VisualElement(), host.AddComponent<Ui>());
        }

        private static void Close(GameObject host)
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        [Test]
        public void APageEndingInABreakShowsTheMarkAndTheLastPageDoesNot()
        {
            GameObject host;
            var view = View(out host);
            try
            {
                view.ShowForTest("Tidus Record", 256, 448);
                Assert.IsFalse(view.MoreWantedForTest(15), "a single page: no mark");
                Assert.IsFalse(view.MoreDrawnForTest(15));

                view.ShowForTest("{13:30}'s Record{01}", 256, 448);
                Assert.IsTrue(view.MoreWantedForTest(15), "the page ends in its break: another follows");
                Assert.IsTrue(view.MoreDrawnForTest(15), "the mark is drawn");

                view.ShowForTest("15 lightning bolts have struck towards Tidus.{01}", 256, 448, bare: true);
                Assert.IsTrue(view.MoreWantedForTest(15), "a bare line has its mark too");

                view.ShowForTest("In commemoration of the record.", 256, 448);
                Assert.IsFalse(view.MoreWantedForTest(15), "the last page has none");
                Assert.IsFalse(view.MoreDrawnForTest(15), "and the mark is gone");
            }
            finally { Close(host); }
        }

        [Test]
        public void TheMarkIsATriangleWithItsBaseAtTheBottomAndItsPointUp()
        {
            // (the owner, 2026-12-16: "a little white triangle pointing up")
            var look = new MessageView.MoreLook { Width = 10, Height = 6, Face = Color.white };
            var px = MessageView.MorePixels(in look);
            Assert.That(px.Length, Is.EqualTo(60));
            Color32 At(int x, int y) => px[y * 10 + x];
            // Lane B461 review: the base's edge is the texture's last row, and an edge is soft over a pixel: of the nine
            // samples of that pixel the three nearest the edge are two-thirds covered, so 8/9 of it (227), not all
            Assert.That(At(5, 0).a, Is.InRange(220, 234), "the base's middle is solid to within the soft edge");
            Assert.That(At(5, 0), Is.EqualTo(new Color32(255, 255, 255, At(5, 0).a)), "in the face's colour");
            Assert.That(At(5, 5).a, Is.InRange(90, 160), "the point falls between two pixels of the top row");
            Assert.That(At(0, 5).a, Is.EqualTo(0), "the corner beside the point is empty");
            Assert.That(At(9, 5).a, Is.EqualTo(0), "and the other one");
            Assert.That(At(0, 0).a, Is.InRange(90, 160), "the base's end is part covered");
            Assert.That(At(2, 0).a, Is.GreaterThan(At(2, 3).a), "narrower toward the point");
        }

        [Test]
        public void TheMarkTakesTheTextStrokeOutsideItsEdgeAndTheShadowUnderIt()
        {
            var look = new MessageView.MoreLook
            {
                Width = 14, Height = 10, Pad = 2, Outline = 2f, Face = Color.white, OutlineColor = Color.black,
            };
            var px = MessageView.MorePixels(in look);
            Color32 At(int x, int y) => px[y * 14 + x];
            Assert.That(At(7, 3).r, Is.GreaterThan(240), "the middle of the triangle is the face");
            Assert.That(At(7, 9).a, Is.GreaterThan(150), "the stroke reaches 2 px past the point");
            Assert.That(At(7, 9).r, Is.LessThan(20), "in the stroke's colour");
            Assert.That(At(2, 1).a, Is.GreaterThan(200), "and 2 px below the base");
            Assert.That(At(1, 1).r, Is.LessThan(20), "there in the stroke's colour too");
            Assert.That(At(13, 9).a, Is.EqualTo(0), "and no further");

            // a shadow: the same shape, moved and blurred, under the stroke (the body's text-shadow)
            look.Width = 18; look.Height = 14; look.Pad = 4; look.Blur = 2f;
            look.ShadowX = 0f; look.ShadowY = -2f;
            look.Shadow = new Color32(0, 0, 0, 128);
            px = MessageView.MorePixels(in look);
            Color32 At2(int x, int y) => px[y * 18 + x];
            Assert.That(At2(9, 1).a, Is.GreaterThan(20), "the shadow shows below the base (its room is baked for)");
            Assert.That(At2(9, 1).r, Is.LessThan(20), "in the shadow's colour");
            Assert.That(At2(9, 7).r, Is.GreaterThan(240), "the triangle itself is still on top");
            Assert.That(At2(0, 13).a, Is.EqualTo(0), "the corners past both stay empty");
        }

        [Test]
        public void TheMarkFadesInAndOutWithEasingAndNeverVanishes()
        {
            double p = MessageView.MoreFadePeriod;
            Assert.That(MessageView.MoreOpacity(0), Is.EqualTo(MessageView.MoreMinOpacity).Within(1e-6), "it starts dim");
            Assert.That(MessageView.MoreOpacity(p * 0.5), Is.EqualTo(1.0).Within(1e-6), "and is brightest half-way");
            for (int i = 0; i < 20; i++)
            {
                double a = MessageView.MoreOpacity(p * i / 40.0), b = MessageView.MoreOpacity(p * (i + 1) / 40.0);
                Assert.That(b, Is.GreaterThanOrEqualTo(a - 1e-9), "rises through the first half");
                double c = MessageView.MoreOpacity(p * (20 + i) / 40.0), d = MessageView.MoreOpacity(p * (21 + i) / 40.0);
                Assert.That(d, Is.LessThanOrEqualTo(c + 1e-9), "falls through the second half");
            }
            Assert.That(MessageView.MoreOpacity(p - 1e-9), Is.EqualTo(MessageView.MoreOpacity(0)).Within(1e-6), "no jump at the wrap");
            Assert.That(MessageView.MoreOpacity(0.05), Is.LessThan(MessageView.MoreMinOpacity + 0.03), "eased in: barely moved after 50 ms");
            Assert.That(MessageView.MoreOpacity(p * 0.5 + 0.05), Is.GreaterThan(0.97), "and eased out at the top");
            Assert.That(MessageView.MoreOpacity(p * 1.25), Is.EqualTo(MessageView.MoreOpacity(p * 0.25)).Within(1e-9), "periodic");
            Assert.That(MessageView.MoreOpacity(-0.35), Is.GreaterThanOrEqualTo(MessageView.MoreMinOpacity), "any time: never gone");
        }

        [Test]
        public void TheMarkFollowsTheTextSize()
        {
            // (the owner, 2026-12-16: "lower res than the text and looks fuzzy")
            GameObject host;
            var view = View(out host);
            try
            {
                view.ShowForTest("Page one.{01}", 256, 448, bare: true);
                // Lane B461 review: the test line takes its own size until the test sets its subtitle size: the default subtitle size is 140%, 14 x 8 there
                view.SubtitleScaleForTest(1f, 1f);
                Assert.That(view.MoreSizeForTest(15, out int w, out int h, out int pad), Is.True, "the mark is baked");
                Assert.That((w - 2 * pad, h - 2 * pad), Is.EqualTo((10, 6)), "beside a 22 pt body: 10 x 6");
                Assert.That(pad, Is.GreaterThanOrEqualTo(2), "with room for the heavy style's 3.5 pt stroke, half outside");

                view.SubtitleScaleForTest(1.5f, 1f);
                Assert.That(view.MoreSizeForTest(15, out w, out h, out pad), Is.True);
                Assert.That((w - 2 * pad, h - 2 * pad), Is.EqualTo((15, 9)), "a half larger at subtitle size 150%");
                Assert.That(pad, Is.GreaterThanOrEqualTo(3), "and more room for the stroke, which grew too");

                view.SubtitleScaleForTest(1f, 1f);
                Assert.That(view.MoreSizeForTest(15, out w, out h, out pad), Is.True);
                Assert.That((w - 2 * pad, h - 2 * pad), Is.EqualTo((10, 6)), "and back at 100%");
            }
            finally { Close(host); }
        }

        [Test]
        public void FadingTheMarkThroughAWholeCycleAllocatesNothing()
        {
            // Lane B461 review (the allocation windows rule): the mark fades on every frame the test line waits for
            // its reader; a whole cycle of it, step by step, takes no memory
            GameObject host;
            var view = View(out host);
            try
            {
                view.ShowForTest("Page one.{01}", 256, 448, bare: true);
                view.Tick(1f / 60f);
                Assert.That(view.MoreDrawnForTest(15), Is.True, "the mark shows");
                Allocations.None("the next-page mark fading through a cycle", () =>
                {
                    for (int i = 0; i <= 280; i++) view.FadeMoreForTest(15, i * 0.005);
                });
                // the same cycle again, read back: it really moved the mark's opacity, and never below the floor
                var seen = new System.Collections.Generic.HashSet<float>();
                float low = 1f, high = 0f;
                for (int i = 0; i <= 280; i++)
                {
                    view.FadeMoreForTest(15, i * 0.005);
                    float o = view.MoreOpacityForTest(15);
                    seen.Add(o);
                    low = Mathf.Min(low, o);
                    high = Mathf.Max(high, o);
                }
                Assert.That(seen.Count, Is.GreaterThanOrEqualTo(24), "the cycle changed the mark's opacity step by step");
                Assert.That(low, Is.EqualTo(MessageView.MoreMinOpacity).Within(0.02f), "never fainter than the floor");
                Assert.That(high, Is.EqualTo(1f).Within(0.001f), "and up to whole");
            }
            finally { Close(host); }
        }

        [Test]
        public void ABreakInsideATextStartsANewLineAndOneAtTheEndDrawsNothing()
        {
            Assert.AreEqual("Page one.", MessageView.Clean("Page one.{01}"), "a page's last break: nothing");
            Assert.AreEqual("Page one.\nPage two.", MessageView.Clean("Page one.{01}Page two."),
                "a record without page pointers: paragraphs, not one line");
            Assert.IsTrue(MessageView.HasMorePages("Page one.{01}"));
            Assert.IsFalse(MessageView.HasMorePages("Page one.{01}Page two."), "the break is not the last code");
            Assert.IsFalse(MessageView.HasMorePages("Page one."));
        }

        [Test]
        public void MessageViewHasNoLinesOver120Characters()
        {
            string path = System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/UI/MessageView.cs");
            string[] lines = System.IO.File.ReadAllLines(path);
            var over = new System.Collections.Generic.List<string>();
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Length > 120) over.Add($"L{i + 1} ({lines[i].Length})");
            Assert.That(over, Is.Empty, "MessageView.cs lines over 120 chars: " + string.Join(", ", over));
        }
    }
}
