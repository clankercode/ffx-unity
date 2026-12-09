using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class UiTextTests
    {
        private static Snapshot MakeSnapshot(params byte[][] names)
        {
            var s = new Snapshot();
            for (int i = 0; i < names.Length; i++)
                s.Save.Members.Add(new PartyMember { Index = (byte)i, Name = names[i], Joined = true });
            return s;
        }

        [Test]
        public void MemberDecodesThroughActiveLanguageAndClearsCacheOnLanguageChange()
        {
            // US-encoded bytes for "Tidus" as stored in Western saves / devsaves (0x63 0x78 0x73 0x84 0x82).
            var tidusBytes = new byte[] { 0x63, 0x78, 0x73, 0x84, 0x82 };
            var snap = MakeSnapshot(tidusBytes);

            var calls = new List<string>();
            var text = new UiText
            {
                DecodeOverrideForTest = (bytes, lang) =>
                {
                    calls.Add(lang);
                    // Matches the game's own single-table decode path (TOGetFontInfo / Text_ToUtf8):
                    // Western bytes decoded with the JP charset produce JP glyphs, just as the game draws them.
                    return lang == "jp" ? "おてたげ" : "Tidus";
                },
            };

            text.Bind(null, 1); // English ("us")
            Assert.That(text.Language, Is.EqualTo("us"));
            Assert.That(text.Member(snap, 0), Is.EqualTo("Tidus"));
            Assert.That(text.Member(snap, 0), Is.EqualTo("Tidus"), "cached on repeated lookup");
            Assert.That(calls, Is.EqualTo(new[] { "us" }));

            text.Bind(null, 0); // Japanese
            Assert.That(text.Language, Is.EqualTo("jp"));
            Assert.That(text.Member(snap, 0), Is.EqualTo("おてたげ"), "follows active JP charset, matching the game");
            Assert.That(calls, Is.EqualTo(new[] { "us", "jp" }));

            text.Bind(null, 1); // Back to English ("us")
            Assert.That(text.Member(snap, 0), Is.EqualTo("Tidus"));
            Assert.That(calls, Is.EqualTo(new[] { "us", "jp", "us" }));
        }

        [Test]
        public void MemberFallsBackToIndexWhenMissingOrEmpty()
        {
            var snap = MakeSnapshot(System.Array.Empty<byte>(), new byte[] { 0x68, 0x84, 0x7d, 0x70 });
            var text = new UiText
            {
                DecodeOverrideForTest = (_, _) => "Yuna",
            };
            text.Bind(null, 1);

            Assert.That(text.Member(snap, 0), Is.EqualTo("#0"), "empty bytes fall back to #index");
            Assert.That(text.Member(snap, 1), Is.EqualTo("Yuna"));
            Assert.That(text.Member(snap, -1), Is.EqualTo("#-1"));
            Assert.That(text.Member(snap, 5), Is.EqualTo("#5"));
            Assert.That(text.Member(null, 2), Is.EqualTo("#2"));
        }
    }
}
