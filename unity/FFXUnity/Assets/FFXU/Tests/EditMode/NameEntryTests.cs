#nullable enable
using System.Collections.Generic;
using FFXU.Interop;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine.UIElements;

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
        public void FilterInputRejectsDisallowedCharsAllowsOverLimitUpToCap()
        {
            var session = MakeEnglishSession(0, "Tidus", 8);
            var allowed = new NameEntryRules.AllowedSet(session);

            string filtered = NameEntryRules.FilterInput("Ti@dus", session, allowed, out string warning);
            Assert.AreEqual("Tidus", filtered);
            Assert.That(warning, Does.Contain("@"));

            // Over max_chars (8) but within InputCap (16): preserved for red overflow display, with limit warning.
            filtered = NameEntryRules.FilterInput("TooLongName123", session, allowed, out warning);
            Assert.AreEqual("TooLongName123", filtered);
            Assert.IsTrue(NameEntryRules.IsOverLimit(filtered, session));
            Assert.IsFalse(NameEntryRules.CanConfirm(filtered, session));
            Assert.That(warning, Does.Contain("8"));

            // Past InputCap (16): clamped at twice max_chars.
            filtered = NameEntryRules.FilterInput("ABCDEFGHIJKLMNOPQRST", session, allowed, out warning);
            Assert.AreEqual(NameEntryRules.InputCap(session), filtered.Length);
            Assert.AreEqual("ABCDEFGHIJKLMNOP", filtered);
            Assert.That(warning, Does.Contain("8"));

            filtered = NameEntryRules.FilterInput("Blitz-7!", session, allowed, out warning);
            Assert.AreEqual("Blitz-7!", filtered);
            Assert.IsFalse(NameEntryRules.IsOverLimit(filtered, session));
            Assert.IsTrue(NameEntryRules.CanConfirm(filtered, session));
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

        [Test]
        public void OverLimitRuleCoversUnderAtOverAndSplitRichText()
        {
            var session = MakeEnglishSession(0, "Tidus", 8);
            var allowed = new NameEntryRules.AllowedSet(session);

            Assert.AreEqual(8, NameEntryRules.MaxChars(session));
            Assert.AreEqual(16, NameEntryRules.InputCap(session));

            // Under limit
            Assert.IsFalse(NameEntryRules.IsOverLimit("Tidus", session));
            Assert.IsTrue(NameEntryRules.CanConfirm("Tidus", session));
            NameEntryRules.SplitAtLimit("Tidus", session, out string within, out string overflow);
            Assert.AreEqual("Tidus", within);
            Assert.AreEqual("", overflow);
            Assert.AreEqual("Tidus", NameEntryRules.FormatRichTextWithOverflow("Tidus", session));
            Assert.IsTrue(NameEntryRules.ResolveForSubmit("Tidus", session, allowed, out string submitted, out _));
            Assert.AreEqual("Tidus", submitted);

            // Exactly at limit
            Assert.IsFalse(NameEntryRules.IsOverLimit("12345678", session));
            Assert.IsTrue(NameEntryRules.CanConfirm("12345678", session));
            NameEntryRules.SplitAtLimit("12345678", session, out within, out overflow);
            Assert.AreEqual("12345678", within);
            Assert.AreEqual("", overflow);
            Assert.IsTrue(NameEntryRules.ResolveForSubmit("12345678", session, allowed, out submitted, out _));
            Assert.AreEqual("12345678", submitted);

            // Over limit
            Assert.IsTrue(NameEntryRules.IsOverLimit("TidusExtra", session));
            Assert.IsFalse(NameEntryRules.CanConfirm("TidusExtra", session));
            NameEntryRules.SplitAtLimit("TidusExtra", session, out within, out overflow);
            Assert.AreEqual("TidusExt", within);
            Assert.AreEqual("ra", overflow);
            Assert.AreEqual(
                $"TidusExt<color={NameEntryRules.OverflowColorHex}>ra</color>",
                NameEntryRules.FormatRichTextWithOverflow("TidusExtra", session));
            Assert.IsFalse(NameEntryRules.ResolveForSubmit("TidusExtra", session, allowed, out submitted, out string error));
            Assert.AreEqual("", submitted);
            Assert.AreEqual("Maximum 8 characters.", error);

            // Over-limit whitespace must also be refused rather than falling back to default.
            Assert.IsFalse(NameEntryRules.ResolveForSubmit("         ", session, allowed, out submitted, out error));
            Assert.AreEqual("", submitted);
            Assert.AreEqual("Maximum 8 characters.", error);
        }

        [Test]
        public void FormatRichTextWithOverflowEscapesAngleBrackets()
        {
            var session = MakeEnglishSession(0, "Tidus", 4);
            string formatted = NameEntryRules.FormatRichTextWithOverflow("A<B>C<D", session);
            Assert.AreEqual(
                $"A<noparse><</noparse>B><color={NameEntryRules.OverflowColorHex}>C<noparse><</noparse>D</color>",
                formatted);
        }

        [Test]
        public void OverLimitRuleAppliesToAeonsAndAirshipPassword()
        {
            var aeon = MakeEnglishSession(8, "Valefor", 8);
            var aeonAllowed = new NameEntryRules.AllowedSet(aeon);
            Assert.AreEqual("Valefor12", NameEntryRules.FilterInput("Valefor12", aeon, aeonAllowed, out string warn));
            Assert.AreEqual("Maximum 8 characters.", warn);
            Assert.IsFalse(NameEntryRules.CanConfirm("Valefor12", aeon));
            Assert.IsFalse(NameEntryRules.ResolveForSubmit("Valefor12", aeon, aeonAllowed, out _, out _));

            var password = MakeEnglishSession(-1, "", 10);
            password.current_name = "";
            var pwAllowed = new NameEntryRules.AllowedSet(password);
            Assert.AreEqual(20, NameEntryRules.InputCap(password));
            Assert.AreEqual("VICTORIOUS", NameEntryRules.FilterInput("VICTORIOUS", password, pwAllowed, out warn));
            Assert.AreEqual("", warn);
            Assert.IsTrue(NameEntryRules.CanConfirm("VICTORIOUS", password));
            Assert.IsTrue(NameEntryRules.ResolveForSubmit("VICTORIOUS", password, pwAllowed, out string pwFinal, out _));
            Assert.AreEqual("VICTORIOUS", pwFinal);

            Assert.AreEqual("VICTORIOUS12", NameEntryRules.FilterInput("VICTORIOUS12", password, pwAllowed, out warn));
            Assert.AreEqual("Maximum 10 characters.", warn);
            Assert.IsFalse(NameEntryRules.CanConfirm("VICTORIOUS12", password));
            Assert.IsFalse(NameEntryRules.ResolveForSubmit("VICTORIOUS12", password, pwAllowed, out pwFinal, out string err));
            Assert.AreEqual("", pwFinal);
            Assert.AreEqual("Maximum 10 characters.", err);
        }

        [Test]
        public void ViewDisablesConfirmDrawsRedOverflowAndRestoresOnBackspace()
        {
            var session = MakeEnglishSession(0, "Tidus", 8);
            var submittedNames = new List<string>();
            var view = new NameEntryView(new VisualElement());
            view.OpenForTest(session, (uint seq, string name, out string err) =>
            {
                err = "";
                submittedNames.Add(name);
                return true;
            });

            // Starts at default ("Tidus", 5 / 8): Confirm enabled, no overflow.
            Assert.AreEqual("Tidus", view.CurrentText);
            Assert.AreEqual("5 / 8", view.CounterText);
            Assert.IsFalse(view.CounterIsOver);
            Assert.IsFalse(view.OverflowVisible);
            Assert.IsTrue(view.CanConfirm);
            Assert.IsTrue(view.ConfirmButtonEnabled);

            // Type via OSK past the 8-char limit to 10 chars ("Tidus12345").
            foreach (char c in "12345")
                view.TypeGlyphForTest(c.ToString());
            Assert.AreEqual("Tidus12345", view.CurrentText);
            Assert.AreEqual("10 / 8", view.CounterText);
            Assert.IsTrue(view.CounterIsOver);
            Assert.IsTrue(view.OverflowVisible);
            Assert.AreEqual(
                $"Tidus123<color={NameEntryRules.OverflowColorHex}>45</color>",
                view.OverflowDisplayText);
            Assert.IsFalse(view.CanConfirm);
            Assert.IsFalse(view.ConfirmButtonEnabled);
            Assert.AreEqual("Maximum 8 characters.", view.StatusText);
            Assert.IsTrue(view.StatusIsOver);

            // Direct submit and pad Start must both refuse without sending anything to the game.
            Assert.IsFalse(view.SubmitForTest());
            view.PadStepForTest(0, 0, start: true);
            Assert.AreEqual(0, submittedNames.Count);

            // Typing past InputCap (16) stops at 16.
            for (int i = 0; i < 12; i++)
                view.TypeGlyphForTest("X");
            Assert.AreEqual(16, view.CurrentText.Length);
            Assert.AreEqual("16 / 8", view.CounterText);
            Assert.IsFalse(view.ConfirmButtonEnabled);

            // Trim back to 10, Backspace once to 9 (still over), then once more to 8 (fits again).
            view.SetTextForTest("Tidus12345");
            view.BackspaceForTest();
            Assert.AreEqual("Tidus1234", view.CurrentText);
            Assert.AreEqual("9 / 8", view.CounterText);
            Assert.IsTrue(view.CounterIsOver);
            Assert.IsTrue(view.OverflowVisible);
            Assert.IsFalse(view.CanConfirm);
            Assert.IsFalse(view.ConfirmButtonEnabled);
            Assert.AreEqual("Maximum 8 characters.", view.StatusText);
            Assert.IsTrue(view.StatusIsOver);
            Assert.IsFalse(view.SubmitForTest());

            view.BackspaceForTest();
            Assert.AreEqual("Tidus123", view.CurrentText);
            Assert.AreEqual("8 / 8", view.CounterText);
            Assert.IsFalse(view.CounterIsOver);
            Assert.IsFalse(view.OverflowVisible);
            Assert.IsTrue(view.CanConfirm);
            Assert.IsTrue(view.ConfirmButtonEnabled);
            Assert.IsFalse(view.StatusIsOver);

            // Confirm now succeeds and sends the exact 8-character name.
            Assert.IsTrue(view.SubmitForTest());
            Assert.AreEqual(1, submittedNames.Count);
            Assert.AreEqual("Tidus123", submittedNames[0]);
            Assert.LessOrEqual(submittedNames[0].Length, session.max_chars);
        }

        [Test]
        public void ManualRenameEscapeDiscardsEditsWithoutSaving()
        {
            var session = MakeEnglishSession(0, "Tidus");
            var view = new NameEntryView(new VisualElement());
            string? submitted = null;
            int closed = 0;
            view.OpenManual(null, session, (uint _, string text, out string err) =>
            {
                submitted = text;
                err = "";
                return true;
            }, () => closed++);

            view.SetTextForTest("Zephyr");
            view.EscapeForTest();
            Assert.That(view.Open, Is.False);
            Assert.That(view.ManualOpen, Is.False);
            Assert.That(submitted, Is.Null, "Esc keeps the name the box was opened with");
            Assert.That(closed, Is.EqualTo(1));

            view.OpenManual(null, session, (uint _, string text, out string err) =>
            {
                submitted = text;
                err = "";
                return true;
            }, () => closed++);
            view.SetTextForTest("Zephyr");
            Assert.That(view.SubmitForTest(), Is.True, "Enter still saves");
            Assert.That(submitted, Is.EqualTo("Zephyr"));
            Assert.That(closed, Is.EqualTo(2));
        }

        [Test]
        public void ViewEnforcesPasswordLimitAndPadBackspace()
        {
            var password = MakeEnglishSession(-1, "", 10);
            password.current_name = "";
            var submittedNames = new List<string>();
            var view = new NameEntryView(new VisualElement());
            view.OpenForTest(password, (uint seq, string name, out string err) =>
            {
                err = "";
                submittedNames.Add(name);
                return true;
            });

            view.SetTextForTest("VICTORIOUS9");
            Assert.AreEqual("VICTORIOUS9", view.CurrentText);
            Assert.AreEqual("11 / 10", view.CounterText);
            Assert.IsTrue(view.CounterIsOver);
            Assert.IsTrue(view.OverflowVisible);
            Assert.IsFalse(view.CanConfirm);
            Assert.IsFalse(view.ConfirmButtonEnabled);
            Assert.AreEqual("Maximum 10 characters.", view.StatusText);
            Assert.IsFalse(view.SubmitForTest());
            Assert.AreEqual(0, submittedNames.Count);

            // Pad Backspace (east) brings it back to 10 chars and re-enables Confirm; pad Start submits.
            view.PadStepForTest(0, 0, east: true);
            Assert.AreEqual("VICTORIOUS", view.CurrentText);
            Assert.AreEqual("10 / 10", view.CounterText);
            Assert.IsFalse(view.CounterIsOver);
            Assert.IsFalse(view.OverflowVisible);
            Assert.IsTrue(view.CanConfirm);
            Assert.IsTrue(view.ConfirmButtonEnabled);

            view.PadStepForTest(0, 0, start: true);
            Assert.AreEqual(1, submittedNames.Count);
            Assert.AreEqual("VICTORIOUS", submittedNames[0]);
        }
    }
}
