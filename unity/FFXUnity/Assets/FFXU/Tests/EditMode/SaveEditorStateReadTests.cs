// FFXU (lane B543, flakes-244): the reader loop behind the native state reads.
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using FFXU.Interop;

namespace FFXU.Tests
{
    public sealed class SaveEditorStateReadTests
    {
        /// <summary>Writes <paramref name="length"/> a's into the buffer when they fit, and answers the length.</summary>
        private delegate int NativeReader(byte[] buffer, uint capacity, ref int length);

        /// <summary>Runs <paramref name="reader"/> as <see cref="FfxGame.AskText"/> does; the buffers it was given, in order.</summary>
        private static (bool ok, string text, int answer, List<int> buffers) Ask(NativeReader reader, int firstBytes)
        {
            var buffers = new List<int>();
            int length = 0;
            bool ok = FfxGame.AskText((b, n) => { buffers.Add(b.Length); return reader(b, n, ref length); }, firstBytes,
                out string text, out int answer);
            return (ok, text, answer, buffers);
        }

        private static int Fixed(int length, byte[] buffer)
        {
            if (length < buffer.Length) Encoding.ASCII.GetBytes(new string('a', length), 0, length, buffer, 0);
            return length;
        }

        [Test]
        public void ATextThatFitsIsReadWithOneAsk()
        {
            // (a lambda cannot take a ref parameter: the readers are local functions)
            int Fits(byte[] buffer, uint capacity, ref int length) => Fixed(900, buffer);
            var r = Ask(Fits, 1024);
            Assert.That(r.ok, Is.True);
            Assert.That(r.text, Is.EqualTo(new string('a', 900)), "the text the reader wrote");
            Assert.That(r.buffers.Count, Is.EqualTo(1), "asked once");
            Assert.That(r.buffers[0], Is.GreaterThanOrEqualTo(1024), "with the first buffer");
            Assert.That(r.answer, Is.EqualTo(900));
        }

        [Test]
        public void ATextThatGrewBetweenTwoAsksIsAskedAgainAndRead()
        {
            // release 244's live check: forgetting an ability made the abilities' answer one byte longer between the ask
            // for its length and the ask for its bytes. The old reader asked exactly twice with one byte to spare and
            // gave up; this one asks with room to grow.
            int first = 0;
            int Grows(byte[] buffer, uint capacity, ref int length)
            {
                if (first == 0) first = buffer.Length;
                length = length == 0 ? first + 10 : length + 1;
                return Fixed(length, buffer);
            }
            var r = Ask(Grows, 1024);
            Assert.That(r.ok, Is.True, "read at the second ask");
            Assert.That(r.text, Is.EqualTo(new string('a', first + 11)), "the longer text, whole");
            Assert.That(r.buffers.Count, Is.EqualTo(2), "asked twice");
            Assert.That(r.buffers[1], Is.GreaterThan(first + 11), "the second buffer has room for more than the length just asked for");
            Assert.That(r.answer, Is.EqualTo(first + 11));
        }

        [Test]
        public void AReaderThatGrowsWithEveryAskIsAskedAgainUntilItFits()
        {
            int Never(byte[] buffer, uint capacity, ref int length) => buffer.Length + 1; // always one over: never fits
            var r = Ask(Never, 16);
            Assert.That(r.ok, Is.False, "it never fits");
            Assert.That(r.text, Is.Empty);
            Assert.That(r.buffers.Count, Is.EqualTo(FfxGame.MostAsks), "asked the bound's times, no more");
            Assert.That(r.answer, Is.EqualTo(r.buffers[r.buffers.Count - 1] + 1), "the last length it asked for");
        }

        [Test]
        public void NoIsHandedBackWithoutAskingAgain()
        {
            foreach (int no in new[] { -1, -2, 0 })
            {
                int Answers(byte[] buffer, uint capacity, ref int length) => no;
                var r = Ask(Answers, 16);
                Assert.That(r.ok, Is.False, "answer " + no);
                Assert.That(r.text, Is.Empty, "answer " + no);
                Assert.That(r.answer, Is.EqualTo(no), "answer " + no);
                Assert.That(r.buffers.Count, Is.EqualTo(1), "asked once for " + no);
            }
        }

        [Test]
        public void AnAnswerOverTheCapIsRefusedWithoutRentingForIt()
        {
            int Over(byte[] buffer, uint capacity, ref int length) => FfxGame.MostBytes + 1;
            var r = Ask(Over, 16);
            Assert.That(r.ok, Is.False);
            Assert.That(r.answer, Is.EqualTo(FfxGame.MostBytes + 1));
            Assert.That(r.buffers.Count, Is.EqualTo(1), "asked once");
        }

        [Test]
        public void TheFailLineNamesWhatTheReaderAnswered()
        {
            Assert.That(FfxGame.DescribeRead("save editor", "abilities:0", -1),
                Is.EqualTo("save editor 'abilities:0': the native reader answered -1 (no game is loaded)"));
            Assert.That(FfxGame.DescribeRead("save editor", "bogus", -2), Does.Contain("answered -2 (the section is unknown)"));
            Assert.That(FfxGame.DescribeRead("save editor", "party", -3), Is.EqualTo("save editor 'party': the native reader answered -3"));
            Assert.That(FfxGame.DescribeRead("save editor", "party", 0), Does.Contain("answered nothing"));
            Assert.That(FfxGame.DescribeRead("save editor", "items", 9000),
                Is.EqualTo("save editor 'items': the answer kept growing: 9000 B after " + FfxGame.MostAsks + " asks"));
        }
    }
}
