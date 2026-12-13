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
        public void TheMarkIsATriangleWithItsPointDown()
        {
            var texture = MessageView.MoreTexture();
            Assert.AreEqual(10, texture.width);
            Assert.AreEqual(6, texture.height);
            Assert.Greater(MessageView.MoreAlpha(5, 0), 0.99f, "the base's middle is solid");
            Assert.GreaterOrEqual(MessageView.MoreAlpha(5, 5), 0.75f, "and so is the point (it falls between two pixels)");
            Assert.AreEqual(0f, MessageView.MoreAlpha(0, 5), "the corners beside the point are empty");
            Assert.AreEqual(0.5f, MessageView.MoreAlpha(0, 0), "the base's ends are half covered");
            Assert.Greater(MessageView.MoreAlpha(2, 0), MessageView.MoreAlpha(2, 3), "narrower toward the point");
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
