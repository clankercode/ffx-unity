#nullable enable
using System.Collections.Generic;
using FFXU.Interop;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class NameEntryTests
    {
        private static NameEntrySession MakeEnglishSession(int target = 0, string defaultName = "Tidus", int maxChars = 8)
        {
            var chars = new List<string>();
            foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 !?'-.")
                chars.Add(c.ToString());
            return new NameEntrySession
            {
                seq = 1,
                target = target,
                max_chars = maxChars,
                max_bytes = target >= 0 ? 17 : 31,
                language = "us",
                prompt = target < 0 ? "Please enter password." : "Please enter a name.",
                default_name = defaultName,
                current_name = defaultName,
                pages = new[] { new NameEntryPage { label = "ABC", chars = chars.ToArray() } },
            };
        }

        [Test]
        public void TitleAndInitialTextMatchTargetKind()
        {
            var tidus = MakeEnglishSession(0, "Tidus");
            Assert.AreEqual("Name Tidus", NameEntryRules.Title(tidus));
            Assert.AreEqual("Tidus", NameEntryRules.InitialText(tidus));

            var valefor = MakeEnglishSession(8, "Valefor");
            Assert.AreEqual("Name Valefor", NameEntryRules.Title(valefor));
            Assert.AreEqual("Valefor", NameEntryRules.InitialText(valefor));

            var password = MakeEnglishSession(-1, "", 10);
            password.current_name = "";
            Assert.AreEqual("Enter Password", NameEntryRules.Title(password));
            Assert.AreEqual("", NameEntryRules.InitialText(password));
        }

        [Test]
        public void FilterInputRejectsDisallowedCharsAndEnforcesMaxLength()
        {
            var session = MakeEnglishSession(0, "Tidus", 8);
            var allowed = new NameEntryRules.AllowedSet(session);

            string filtered = NameEntryRules.FilterInput("Ti@dus", session, allowed, out string warning);
            Assert.AreEqual("Tidus", filtered);
            Assert.That(warning, Does.Contain("@"));

            filtered = NameEntryRules.FilterInput("TooLongName123", session, allowed, out warning);
            Assert.AreEqual("TooLongN", filtered);
            Assert.That(warning, Does.Contain("8"));

            filtered = NameEntryRules.FilterInput("Blitz-7!", session, allowed, out warning);
            Assert.AreEqual("Blitz-7!", filtered);
            Assert.AreEqual("", warning);
        }

        [Test]
        public void ResolveForSubmitFallsBackToDefaultWhenEmptyOrWhitespace()
        {
            var session = MakeEnglishSession(0, "Tidus", 8);
            var allowed = new NameEntryRules.AllowedSet(session);

            Assert.IsTrue(NameEntryRules.ResolveForSubmit("", session, allowed, out string finalText, out string error));
            Assert.AreEqual("Tidus", finalText);
            Assert.AreEqual("", error);

            Assert.IsTrue(NameEntryRules.ResolveForSubmit("   ", session, allowed, out finalText, out error));
            Assert.AreEqual("Tidus", finalText);

            var password = MakeEnglishSession(-1, "", 10);
            var pwAllowed = new NameEntryRules.AllowedSet(password);
            Assert.IsTrue(NameEntryRules.ResolveForSubmit("", password, pwAllowed, out finalText, out error));
            Assert.AreEqual("", finalText);
        }

        [Test]
        public void AliasesMapAsciiPunctuationToTypographicGameGlyphs()
        {
            var session = new NameEntrySession
            {
                seq = 2,
                target = 0,
                max_chars = 8,
                language = "jp",
                default_name = "ティーダ",
                current_name = "ティーダ",
                pages = new[]
                {
                    new NameEntryPage { label = "ABC", chars = new[] { "A", "B", "\u3000", "\u2019", "\u2212" } },
                },
            };
            var allowed = new NameEntryRules.AllowedSet(session);

            string filtered = NameEntryRules.FilterInput("A 'B-", session, allowed, out string warning);
            Assert.AreEqual("A\u3000\u2019B\u2212", filtered);
            Assert.AreEqual("", warning);
        }

        [Test]
        public void BuildOskPagesSplitsLargeEnglishTableWithoutLosingAnyCharacter()
        {
            var session = MakeEnglishSession(0, "Tidus", 8);
            var pages = NameEntryRules.BuildOskPages(session);
            Assert.AreEqual(3, pages.Count);
            Assert.AreEqual("ABC", pages[0].Label);
            Assert.AreEqual("abc", pages[1].Label);
            Assert.AreEqual("123 & Sym", pages[2].Label);

            var covered = new HashSet<string>();
            foreach (var p in pages)
                foreach (var ch in p.Keys)
                    covered.Add(ch);
            foreach (var ch in session.pages[0].chars)
                Assert.IsTrue(covered.Contains(ch), $"OSK missing allowed char '{ch}'");
        }

        [Test]
        public void CjkPasswordIsTypedGlyphByGlyph()
        {
            // The game's password rows (PasswordText_GetEntry) are typed one glyph per key, like any other grid.
            var session = new NameEntrySession
            {
                seq = 3,
                target = -1,
                max_chars = 10,
                max_bytes = 31,
                language = "kr",
                pages = new[] { new NameEntryPage { label = "List", chars = new[] { "\uAC00", "\uB098", "\uB2E4" } } },
            };
            var allowed = new NameEntryRules.AllowedSet(session);
            Assert.IsTrue(NameEntryRules.ResolveForSubmit("\uAC00\uB2E4\uAC00", session, allowed, out string finalText, out string error), error);
            Assert.AreEqual("\uAC00\uB2E4\uAC00", finalText);
            Assert.IsFalse(NameEntryRules.ResolveForSubmit("\uAC00\uB77C", session, allowed, out _, out error));
            Assert.AreEqual(1, NameEntryRules.BuildOskPages(session).Count);
        }

        [Test]
        public void ResolveForSubmitRefusesOverLongNames()
        {
            var session = MakeEnglishSession(0, "Tidus", 8);
            var allowed = new NameEntryRules.AllowedSet(session);
            Assert.IsFalse(NameEntryRules.ResolveForSubmit("ABCDEFGHI", session, allowed, out _, out string error));
            Assert.That(error, Does.Contain("8"));
            Assert.IsTrue(NameEntryRules.ResolveForSubmit("ABCDEFGH", session, allowed, out string finalText, out _));
            Assert.AreEqual("ABCDEFGH", finalText);
        }

        [Test]
        public void MoveOskWrapsRowsColumnsAndActionBar()
        {
            bool inActions = false;
            int keyIndex = 0, actionIndex = 0;

            // Left from col 0 wraps to last col of row 0.
            NameEntryRules.MoveOsk(ref inActions, ref keyIndex, ref actionIndex, 25, 4, 10, -1, 0);
            Assert.IsFalse(inActions);
            Assert.AreEqual(9, keyIndex);

            // Up from row 0 moves into action bar.
            NameEntryRules.MoveOsk(ref inActions, ref keyIndex, ref actionIndex, 25, 4, 10, 0, -1);
            Assert.IsTrue(inActions);
            Assert.AreEqual(3, actionIndex);

            // Right on last action wraps to action 0.
            NameEntryRules.MoveOsk(ref inActions, ref keyIndex, ref actionIndex, 25, 4, 10, 1, 0);
            Assert.IsTrue(inActions);
            Assert.AreEqual(0, actionIndex);

            // Down from action bar enters row 0.
            NameEntryRules.MoveOsk(ref inActions, ref keyIndex, ref actionIndex, 25, 4, 10, 0, 1);
            Assert.IsFalse(inActions);
            Assert.AreEqual(0, keyIndex);
        }

        [Test]
        public void FullwidthAliasesAndDenseColumnsCoverJapaneseGrids()
        {
            var session = new NameEntrySession
            {
                seq = 4,
                target = 0,
                max_chars = 8,
                max_bytes = 17,
                language = "jp",
                default_name = "ティーダ",
                pages = new[]
                {
                    new NameEntryPage { label = "カナ", chars = new[] { "ア", "イ", "ウ" } },
                    new NameEntryPage { label = "ABC", chars = new[] { "\uFF22", "\uFF4C", "\uFF49", "\uFF54", "\uFF5A" } },
                },
            };
            var allowed = new NameEntryRules.AllowedSet(session);
            string filtered = NameEntryRules.FilterInput("B@litz", session, allowed, out string warning);
            Assert.AreEqual("\uFF22\uFF4C\uFF49\uFF54\uFF5A", filtered);
            Assert.That(warning, Does.Contain("@"));
            Assert.AreEqual(NameEntryRules.OskColumns, NameEntryRules.OskColumnsFor(26));
            Assert.AreEqual(NameEntryRules.DenseOskColumns, NameEntryRules.OskColumnsFor(86));
        }
    }
}
