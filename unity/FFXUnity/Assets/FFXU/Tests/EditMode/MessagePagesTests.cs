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

        private static void Close(MessageView view, GameObject host)
        {
            view.Dispose(); // lane B492: the view's teardown, as the Ui's is (each window's baked mark is released)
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
            finally { Close(view, host); }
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
            finally { Close(view, host); }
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
            finally { Close(view, host); }
        }

        [Test]
        public void AMarkFadesInFromItsOwnPhaseWheneverItShows()
        {
            // Lane B492 (B461's follow-up 3): the fade took its phase from the clock, so a mark that appeared
            // mid-cycle started half faded. It counts from when it shows: its floor, then up and down.
            GameObject host;
            var view = View(out host);
            try
            {
                float floor = (float)MessageView.MoreMinOpacity, step = 1f / 64f + 1e-3f;
                view.ShowForTest("Page one.{01}", 256, 448, bare: true);
                Assert.That(view.MoreOpacityForTest(15), Is.EqualTo(floor).Within(step),
                    "a mark that just showed is at phase 0, its floor");
                view.Tick(0.35f);
                Assert.That(view.MoreOpacityForTest(15), Is.EqualTo((float)MessageView.MoreOpacity(0.35)).Within(step),
                    "a quarter of a cycle on, it has faded in that far, whatever the clock says");
                view.Tick(0.35f);
                Assert.That(view.MoreOpacityForTest(15), Is.EqualTo(1f).Within(step), "half a cycle on, it is whole");

                // a page turns under the standing mark: its fade runs on (it does not fade out and in again)
                view.ShowForTest("Page two.{01}", 256, 448, bare: true);
                view.Tick(0.35f);
                Assert.That(view.MoreOpacityForTest(15), Is.EqualTo((float)MessageView.MoreOpacity(1.05)).Within(step),
                    "a page's turn does not restart the mark's fade");

                // the last page hides the mark; the next message's mark starts again from phase 0
                view.ShowForTest("Page three.", 256, 448, bare: true);
                Assert.IsFalse(view.MoreDrawnForTest(15), "the last page has no mark");
                view.ShowForTest("Another message.{01}", 256, 448, bare: true);
                Assert.That(view.MoreOpacityForTest(15), Is.EqualTo(floor).Within(step),
                    "shown again, it fades in from its floor again");
            }
            finally { Close(view, host); }
        }

        [Test]
        public void TheMarksTextureIsReleasedWhenTheViewIsTornDown()
        {
            // Lane B492 (B461's follow-up 3): each window bakes its mark into a texture of its own, and nothing
            // released it when the view went
            GameObject host;
            var view = View(out host);
            Texture baked = null;
            try
            {
                view.ShowForTest("Page one.{01}", 256, 448, bare: true);
                baked = view.MoreTextureForTest(15);
                Assert.That(baked, Is.Not.Null, "the mark is baked into a texture");
                Assert.That(baked.name, Is.EqualTo("ffxu-message-more"));
                view.Dispose();
                Assert.That(baked == null, Is.True, "the view's teardown released it");
                Assert.That(view.MoreTextureForTest(15), Is.Null, "and the window holds none");
            }
            finally { Close(view, host); }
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
