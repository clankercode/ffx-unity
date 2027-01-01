// FFXU (lane B509, shop-lists): a hint of FFXU's own names its keys for the player's device and bindings and draws
// them as badges; and the rule over the sources: a hint never writes a key as plain words.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;

namespace FFXU.Tests
{
    [TestFixture]
    public sealed class HintLineTests
    {
        private const string Shop = "Click to select  ·  [Enter] confirm  ·  [Mark] Sell Marked ({0})  ·  [Esc] back";

        // The tests use the game's and FFXU's default bindings (B29, B391): the keyboard's Enter, Esc, Z, S and D.
        [SetUp]
        public void DefaultBindings()
        {
            var prefs = FFXU.Runtime.UserSettings.Current;
            prefs.Keys = Array.Empty<int>();
            prefs.PadButtons = Array.Empty<int>();
            prefs.FfxuKeyBindings = Array.Empty<FFXU.Runtime.FfxuKeyBinding>();
            FFXU.Runtime.FfxuKeys.ResetForTest();
            FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
            HintLine.ResetForTest();
        }

        [TearDown]
        public void KeyboardAgain()
        {
            ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
            FFXU.Runtime.GameInput.ResetBindings();
        }

        private static Label Footer(KeyHintTests.HintPanel panel)
        {
            var box = new VisualElement();
            box.style.position = Position.Absolute;
            box.style.left = 40;
            box.style.top = 30;
            box.style.width = 900;
            panel.Root.Add(box);
            return Ui.Label(box, "equip-hint");
        }

        [Test]
        public void AShopHintNamesItsKeysAndDrawsThemAsBadges()
        {
            // the owner (hiku05): "'Enter confirm' should be '[Enter] confirm' where [Enter] is our pretty
            // 'button' rendering method, same for 'Z Sell Marked' and 'Esc' for back"
            using var panel = new KeyHintTests.HintPanel(1600, 900);
            var label = Footer(panel);
            Ui.Hint(label, string.Format(CultureInfo.InvariantCulture, Shop, 3));
            panel.Layout();
            Assert.That(KeyRunLabel.ActiveForTest(label, out string source), Is.True, "the label draws keys");
            Assert.That(source, Is.EqualTo("Click to select  ·  [Enter] confirm  ·  [Z] Sell Marked (3)  ·  [Esc] back"));
            Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out _, out float height), Is.True);
            Assert.That(boxes.Length, Is.EqualTo(3), "Enter, Z and Esc");
            Assert.That(height, Is.GreaterThan(0f));
            Assert.That(label.text, Does.Not.Contain("[Enter]"), "no [Enter] box: the key is a glyph run");
            Assert.That(label.text, Does.Contain(KeyRunText.Run("Z", false)), "the mark key as a run");
            Assert.That(KeyRunLabel.PaintsForTest(label), Is.True, "the badges are painted");
        }

        [TestCase(PromptDevice.Keyboard, "Enter", "Esc", "Z", "S", "D")]
        [TestCase(PromptDevice.Xbox, "A", "B", "X", "LB", "RB")]
        [TestCase(PromptDevice.PlayStation, "×", "○", "□", "L1", "R1")]
        public void AHintsKeysFollowTheDevice(int deviceValue, string confirm, string back, string mark, string l1, string r1)
        {
            var device = (PromptDevice)deviceValue;
            ButtonGlyphs.UseForTest(device);
            string expected = $"[{confirm}] ok  ·  [{back}]  ·  [{mark}] Mark  ·  [{l1}]/[{r1}] Member  ·  [{back}] Cancel"
                + $"  ·  [{confirm}] Yes  ·  [{confirm}]/[{back}] Close";
            // every way a template writes confirm and back comes to the same two keys
            Assert.That(HintLine.Of("[Confirm] ok  ·  [Back]  ·  [Mark] Mark  ·  [L1]/[R1] Member  ·  [Esc] Cancel"
                + "  ·  [Enter] Yes  ·  [Enter]/[Esc] Close").Plain, Is.EqualTo(expected));
            Assert.That(HintLine.Of("[↑]/[↓] Select").Plain, Is.EqualTo("[↑]/[↓] Select"), "the d-pad's arrows");
            Assert.That(HintLine.Of("[↑↓] Select").Plain,
                Is.EqualTo(device == PromptDevice.Keyboard ? "[↑↓] Select" : "[D-pad] Select"));
        }

        [Test]
        public void AHintsKeysFollowTheBindings()
        {
            var prefs = FFXU.Runtime.UserSettings.Current;
            Assert.That(HintLine.Of("[Mark] Sell Marked").Plain, Is.EqualTo("[Z] Sell Marked"), "the default");
            // the mark key rebound (Controls › FFXU), as --bind=equip-mark:G would
            prefs.FfxuKeyBindings = new[] { new FFXU.Runtime.FfxuKeyBinding { Id = "equip-mark", Key = "G" } };
            FFXU.Runtime.FfxuKeys.Changed();
            Assert.That(HintLine.Of("[Mark] Sell Marked").Plain, Is.EqualTo("[G] Sell Marked"), "a text shown before follows");
            Assert.That(HintLine.Of("[L1] Member").Plain, Is.EqualTo("[S] Member"), "the game's L1 is S by default");
            // the game's Square (V on the keyboard is Triangle; Square is Z) onto R, as KeyHintTests binds it
            FFXU.Runtime.GameInput.Bind(prefs, 0x1f, 0x13, false);
            ButtonGlyphs.Observe(null, null, int.MinValue / 2);   // far from the frame Observe last checked: the bindings again
            Assert.That(HintLine.Of("[L1] Member").Plain, Is.EqualTo("[R] Member"), "a game key follows its binding too");
        }

        [Test]
        public void TheSameHintCostsNothingWhileItStays()
        {
            using var panel = new KeyHintTests.HintPanel(1600, 900);
            var label = Footer(panel);
            string template = string.Format(CultureInfo.InvariantCulture, Shop, 3);
            Ui.Hint(label, template);
            panel.Layout();
            Ui.Hint(label, template);
            panel.Layout();
            Assert.That(Allocations.Least(() => Ui.Hint(label, template), attempts: 5), Is.EqualTo(0),
                "a view sets its hint every frame");
        }

        [Test]
        public void AHintWithoutAKeyIsAPlainLabelAndOneThatStopsDrawingKeysGivesTheLabelBack()
        {
            using var panel = new KeyHintTests.HintPanel(1600, 900);
            var label = Footer(panel);
            bool rich = label.enableRichText;
            Ui.Hint(label, "Confirm or click to use on all");
            Assert.That(label.text, Is.EqualTo("Confirm or click to use on all"));
            Assert.That(KeyRunLabel.ActiveForTest(label, out _), Is.False, "nothing to draw");
            Ui.Hint(label, "[Confirm] or click to use on all");
            panel.Layout();
            Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out _, out _), Is.True);
            Assert.That(boxes.Length, Is.EqualTo(1));
            Assert.That(KeyRunLabel.ActiveForTest(label, out string source), Is.True);
            Assert.That(source, Is.EqualTo("[Enter] or click to use on all"));
            Ui.Hint(label, "Confirm or click to use on all");
            Assert.That(label.text, Is.EqualTo("Confirm or click to use on all"));
            Assert.That(KeyRunLabel.ActiveForTest(label, out _), Is.False, "no badge stays");
            Assert.That(label.enableRichText, Is.EqualTo(rich), "the label as it was");
        }

        [Test]
        public void ABracketThatIsNoKeyStaysAsWritten()
        {
            var text = HintLine.Of("Use [foo], then [Enter]");
            Assert.That(text.Plain, Is.EqualTo("Use [foo], then [Enter]"));
            Assert.That(text.Spans.Length, Is.EqualTo(2), "one key: Enter");
            Assert.That(HintLine.IsKey("foo"), Is.False);
            foreach (string key in new[] { "Enter", "Esc", "Confirm", "Back", "Mark", "↑", "L1", "R2", "End", "F5", "Z",
                "Space", "Tab", "Ctrl+Enter", "Shift+F9", "L3", "Cross" })
                Assert.That(HintLine.IsKey(key), Is.True, key);
            // a keyboard key a pad has no button for keeps its name
            Assert.That(HintLine.Resolve("Skip: [End], [L3]", PromptDevice.Xbox, FFXU.Runtime.UserSettings.Current).Plain,
                Is.EqualTo("Skip: [End], [LS]"));
        }

        [TestCase(PromptDevice.Keyboard, "Enter", "Esc", "N")]
        [TestCase(PromptDevice.Xbox, "A", "B", "View")]
        [TestCase(PromptDevice.PlayStation, "\u00d7", "\u25cb", "Share")]
        public void TheBattleEndHintsNameConfirmBackAndTheSelectButtonToo(int deviceValue, string confirm, string back, string select)
        {
            // the review of lane B509: the gear exchange's lines badged their arrows and left Confirm, Cancel and the
            // game's Select button as words; a keyboard player was never told Select is N
            var device = (PromptDevice)deviceValue;
            ButtonGlyphs.UseForTest(device);
            Assert.That(HintLine.Of("[Confirm]: skip the count").Plain, Is.EqualTo($"[{confirm}]: skip the count"));
            Assert.That(HintLine.Of("[↑] [↓]  choose     [Confirm]: swap     [Back]: back").Plain,
                Is.EqualTo($"[↑] [↓]  choose     [{confirm}]: swap     [{back}]: back"));
            Assert.That(HintLine.Of("[←] [→]  switch list     [↑] [↓]  choose     [Confirm]: pick     [Select]: done").Plain,
                Is.EqualTo($"[←] [→]  switch list     [↑] [↓]  choose     [{confirm}]: pick     [{select}]: done"));
        }

        [Test]
        public void AGameHelpWithAHintUnderItDrawsBothKindsOfKey()
        {
            // ExtraMenuPage.WithTutorial: the game's help line, then "Tutorial · Skip tutorial: End, L3 or the button"
            string help = MessageView.Clean("Press {0b:31} to go on.");
            Assert.That(help, Does.Contain("[C]"), "the game's text names its key as MessageView cleans it");
            const string hint = "Tutorial · Skip tutorial: [End][L3] or the button";
            string block = HintLine.Joined(help, hint);
            Assert.That(block, Is.EqualTo(help + "\n" + hint));
            using var panel = new KeyHintTests.HintPanel(1600, 900);
            var label = Footer(panel);
            Ui.Text(label, block);
            panel.Layout();
            Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out var lines, out _), Is.True, "three keys");
            Assert.That(boxes.Length, Is.EqualTo(3), "the game's C, FFXU's End and R3");
            Assert.That(lines, Is.EqualTo(new[] { 0, 1, 1 }), "the hint's keys are under the game's");
            // a page that pads and trims its help line finds the keys too (KeyRunText.Remember keeps both)
            string padded = HintLine.Joined("  " + help + "\n", hint);
            Assert.That(KeyRunText.KeysOf(padded), Is.Not.Null);
            Assert.That(KeyRunText.KeysOf(padded.Trim()), Is.Not.Null);
            Assert.That(HintLine.Joined("", "Tutorial · Skip: [End]"), Is.EqualTo("Tutorial · Skip: [End]"), "no help: the hint alone");
        }

        // ---- the rule over the sources -----------------------------------------------------------------------------------------

        // The files that are the names themselves (a button's name on a device, a key's short name, a badge row's
        // texts) and the hint's own resolver.
        private static readonly string[] NameTables =
        {
            "Text/ButtonGlyphs.cs", "Text/ButtonCodes.cs", "Text/KeyRunText.cs", "Text/HintLine.cs", "ShellChrome.cs",
        };

        // A hint statement's literal that stays as written, with why. A badge row's own badge texts (the first
        // argument of `new KeyHint(`) are not hints' words and are not listed.
        private static readonly Dictionary<string, string> HintAllow = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["FieldMenu/EquipmentPage.cs|L1"] = "the label is the badge: `equip-shoulder-hint` draws as one, at the strip's end",
            ["FieldMenu/EquipmentPage.cs|R1"] = "the label is the badge: `equip-shoulder-hint` draws as one, at the strip's end",
            ["LookToast.cs|F7"] = "the label is the badge: `look-toast-key` draws as one",
            ["NameEntryView.cs|Enter a password."] = "the verb (a prompt the player types into), not the key",
            ["NameEntryView.cs|Enter a name."] = "the verb (a prompt the player types into), not the key",
            ["NameEntryRules.cs|Enter a password and confirm."] = "the verb (a prompt the player types into), not the key",
            ["NameEntryView.cs|Backspace"] = "the word: what the pad's East button does on the name page (B453's badge row)",
            ["SkipFmvButton.cs|X / B cancels"] = "B435: the owner's own words for the theater films' line, a pad's and a keyboard's key at once",
        };

        // A literal that has a hint's separator and names a key but is no hint, with why (the net below stays honest).
        private static readonly Dictionary<string, string> NotAHint = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Shop/ShopModel.cs|{0}   ·   {1:N0} Gil   (Gil: {2:N0} → {3:N0})"] = "a shop's summary: the arrow is between two sums of gil",
            ["Shop/ShopModel.cs|{0}   ·   +{1:N0} Gil   (Gil: {2:N0} → {3:N0})"] = "a shop's summary: the arrow is between two sums of gil",
            ["Shop/ShopView.cs|Marked as a favourite  ·  +{0:N0} Gil   (Gil: {1:N0} → {2:N0})"] = "FFXU's own shop summary: the arrow is between two sums of gil",
        };

        private static readonly Regex HintIdent = new Regex(@"hint|prompt|footer|help",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex BadgeArgument = new Regex(@"new\s+KeyHint\s*\(\s*$", RegexOptions.Compiled);
        private static readonly Regex FieldDeclaration = new Regex(
            @"^(?:(?:public|private|protected|internal|static|readonly|const|sealed|override|virtual|abstract|new|unsafe|partial)\s+)+[\w<>\[\],\.\? ]+\s+\w+\s*(=|;|\{|=>)",
            RegexOptions.Compiled);
        private static readonly Regex ConstDeclaration = new Regex(@"\bconst\s+\w+(\[\])?\s+\w+\s*=\s*$", RegexOptions.Compiled);
        private static readonly Regex Declaration = new Regex(
            @"^(?:(?:public|private|protected|internal|static|override|virtual|sealed|abstract|async|extern|new|unsafe|partial)\s+)+.*?\s([A-Za-z_]\w*)\s*\(",
            RegexOptions.Compiled);
        private static readonly Regex Brackets = new Regex(@"\[[^\]]*\]", RegexOptions.Compiled);
        private static readonly Regex Holes = new Regex(@"\{[^{}]*\}", RegexOptions.Compiled);
        private static readonly Regex Tokens = new Regex(@"\[[^\]\[]*\]", RegexOptions.Compiled);
        private const string KeyWords =
            @"Enter|Esc|Escape|Space|Backspace|PgUp|PgDn|PageUp|PageDown|Tab|Home|End|Delete|Del|Insert|Ins|Shift|Ctrl|Alt|Pause|NumLock|CapsLock"
            + @"|F\d{1,2}|L[123]|R[123]|LB|RB|LT|RT|LS|RS";
        private const string Arrows = @"←|↑|→|↓|◀|▶|▲|▼";
        // a key as plain words: a key's name, or a letter on its own ("R: Rename", "Z Sell Marked")
        private static readonly Regex BareKey = new Regex(@"(?<![A-Za-z0-9\]\)_])(?:" + KeyWords + @"|Arrows?|D-?[Pp]ad|WASD|"
            + Arrows + @"|[A-Z](?![A-Za-z0-9_]))", RegexOptions.Compiled);
        // the names that are a key's and nothing else's
        private static readonly Regex KeyWord = new Regex(@"(?<![A-Za-z0-9\]\)_])(?:" + KeyWords + "|" + Arrows
            + @")(?![A-Za-z0-9])", RegexOptions.Compiled);
        private static readonly Regex Separator = new Regex(@"[·•]|\s{4}", RegexOptions.Compiled);

        private sealed class Lit
        {
            internal string Rel, Text, Context, Method;
            internal int Line;
            internal bool Badge, Hint;
            internal string Where => Rel + ":" + Line + " \"" + Text + "\"";
        }

        private static List<Lit> Literals(string src, string rel)
        {
            int n = src.Length;
            var blanked = new StringBuilder(n);
            var found = new List<(int Start, int End)>();
            int i = 0;
            while (i < n)
            {
                char c = src[i], d = i + 1 < n ? src[i + 1] : '\0';
                if (c == '/' && d == '/') { int e = LineEnd(src, i); Blank(blanked, src, i, e); i = e; continue; }
                if (c == '/' && d == '*')
                {
                    int at = src.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    int e = at < 0 ? n : at + 2;
                    Blank(blanked, src, i, e);
                    i = e;
                    continue;
                }
                if (c == '#')
                {
                    // a preprocessor line (#region Name's): to its end, so an apostrophe in it is no char literal
                    int ls = i == 0 ? 0 : src.LastIndexOf('\n', i - 1) + 1;
                    if (IsSpaceRun(src, ls, i))
                    {
                        int e = LineEnd(src, i);
                        Blank(blanked, src, i, e);
                        i = e;
                        continue;
                    }
                }
                if (c == '\'') { int e = CharEnd(src, i); Blank(blanked, src, i, e); i = e; continue; }
                int start = i;
                bool verbatim = false, interpolated = false;
                if (c == '@' && d == '"') { verbatim = true; i += 2; }
                else if (c == '$' && d == '"') { interpolated = true; i += 2; }
                else if (c == '$' && d == '@' && i + 2 < n && src[i + 2] == '"') { verbatim = interpolated = true; i += 3; }
                else if (c == '@' && d == '$' && i + 2 < n && src[i + 2] == '"') { verbatim = interpolated = true; i += 3; }
                else if (c == '"') { i += 1; }
                else { blanked.Append(c); i++; continue; }
                int end = verbatim ? VerbatimEnd(src, i) : interpolated ? InterpolatedEnd(src, i) : RegularEnd(src, i);
                found.Add((start, end));
                Blank(blanked, src, start, end);
                i = end;
            }
            string code = blanked.ToString();
            var list = new List<Lit>(found.Count);
            foreach (var (start, end) in found)
            {
                int from = Math.Max(Math.Max(code.LastIndexOf(';', start), code.LastIndexOf('{', start)),
                    code.LastIndexOf('}', start)) + 1;
                string context = code.Substring(from, start - from);
                string raw = src.Substring(start, end - start);
                int open = raw.IndexOf('"');
                list.Add(new Lit
                {
                    Rel = rel,
                    Line = 1 + CountOf(src, '\n', 0, start),
                    Text = raw.Substring(open + 1, raw.Length - open - 2),
                    Context = context,
                    Method = MethodOf(code, from),
                    Badge = IsBadgeArgument(context),
                });
            }
            return list;
        }

        /// <summary>
        /// A badge row's first argument (the badge's own text, B453): the text since the statement began ends in
        /// <c>new KeyHint(</c> and whatever follows it (a condition's two texts) has no comma or bracket of its own.
        /// </summary>
        private static bool IsBadgeArgument(string context)
        {
            int open = context.LastIndexOf("new KeyHint(", StringComparison.Ordinal);
            if (open >= 0)
            {
                string after = context.Substring(open + "new KeyHint(".Length);
                return after.IndexOf(',') < 0 && after.IndexOf('(') < 0 && after.IndexOf(')') < 0;
            }
            return BadgeArgument.IsMatch(context);
        }

        private static bool IsSpaceRun(string s, int from, int to)
        {
            for (int i = from; i < to; i++) if (s[i] != ' ' && s[i] != '\t') return false;
            return true;
        }

        private static int LineEnd(string s, int i)
        {
            int at = s.IndexOf('\n', i);
            return at < 0 ? s.Length : at + 1;
        }

        private static int CharEnd(string s, int i)
        {
            i++;
            while (i < s.Length && s[i] != '\'') i += s[i] == '\\' ? 2 : 1;
            return Math.Min(s.Length, i + 1);
        }

        private static int RegularEnd(string s, int i)
        {
            while (i < s.Length && s[i] != '"') i += s[i] == '\\' ? 2 : 1;
            return Math.Min(s.Length, i + 1);
        }

        private static int VerbatimEnd(string s, int i)
        {
            while (i < s.Length)
            {
                if (s[i] == '"')
                {
                    if (i + 1 < s.Length && s[i + 1] == '"') { i += 2; continue; }
                    return i + 1;
                }
                i++;
            }
            return s.Length;
        }

        /// <summary>Just past an interpolated string's closing quote: its holes' braces (and the strings in them) skip.</summary>
        private static int InterpolatedEnd(string s, int i)
        {
            int n = s.Length, depth = 0;
            while (i < n)
            {
                char c = s[i];
                char d = i + 1 < n ? s[i + 1] : '\0';
                if (depth == 0)
                {
                    if (c == '"') return i + 1;
                    if (c == '{' && d == '{') { i += 2; continue; }
                    if (c == '}' && d == '}') { i += 2; continue; }
                    if (c == '{') depth = 1;
                    else if (c == '\\') { i += 2; continue; }
                    i++;
                    continue;
                }
                if (c == '{') depth++;
                else if (c == '}') depth--;
                else if (c == '"') { i = RegularEnd(s, i + 1); continue; }
                else if (c == '\'') { i = CharEnd(s, i); continue; }
                else if (c == '@' && d == '"') { i = VerbatimEnd(s, i + 2); continue; }
                i++;
            }
            return n;
        }

        private static void Blank(StringBuilder sb, string src, int from, int to)
        {
            for (int i = from; i < to; i++) sb.Append(src[i] == '\n' ? '\n' : ' ');
        }

        private static int CountOf(string s, char c, int from, int to)
        {
            int count = 0;
            for (int i = from; i < to; i++) if (s[i] == c) count++;
            return count;
        }

        /// <summary>The name of the method the statement at <paramref name="from"/> is in (the line its declaration is on).</summary>
        private static string MethodOf(string code, int from)
        {
            for (int at = from; at > 0; )
            {
                int ls = code.LastIndexOf('\n', at - 1);
                string line = code.Substring(ls + 1, at - ls - 1).Trim();
                if (FieldDeclaration.IsMatch(line) && !Declaration.IsMatch(line)) return "";   // a member of the class, not of a method
                Match m = Declaration.Match(line);
                int equals = line.IndexOf('=');
                if (m.Success && (equals < 0 || equals > m.Groups[1].Index)) return m.Groups[1].Value;
                at = ls;
            }
            return "";
        }

        // read once for the four tests that ask (they only read it); dropped with the fixture
        private static List<Lit> _census;

        [OneTimeTearDown]
        public void DropTheCensus() => _census = null;

        private static List<Lit> Census() => _census ??= ReadCensus();

        private static List<Lit> ReadCensus()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime", "UI"));
            var all = new List<Lit>();
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("SelfTest") || Array.IndexOf(NameTables, rel) >= 0) continue;
                all.AddRange(Literals(File.ReadAllText(file), rel));
            }
            foreach (Lit lit in all)
                lit.Hint = !lit.Badge && (HintIdent.IsMatch(lit.Context) || HintIdent.IsMatch(lit.Method));
            return all;
        }

        [Test]
        public void TheCensusSeesTheSources()
        {
            List<Lit> all = Census();
            Assert.That(all.Count, Is.GreaterThan(5000), "literals read");
            Assert.That(all.Count(l => l.Hint), Is.GreaterThan(150), "hint literals found");
            Assert.That(all.Count(l => l.Badge), Is.GreaterThan(10), "badge texts found");
            Assert.That(all.Any(l => l.Method == "BuildHint"), Is.True, "an enclosing method's name counts");
            Assert.That(all.Any(l => l.Text.Contains("·") && !l.Hint), Is.True, "lines with a separator that are no hint");
        }

        [Test]
        public void NoHintInRuntimeUiWritesABareKeyName()
        {
            var bad = new List<string>();
            foreach (Lit lit in Census())
            {
                if (!lit.Hint || HintAllow.ContainsKey(lit.Rel + "|" + lit.Text)) continue;
                Match key = BareKey.Match(Holes.Replace(Brackets.Replace(lit.Text, ""), ""));
                if (key.Success)
                    bad.Add(lit.Where + " writes " + key.Value + " as words; a key is a token, \"[" + key.Value + "]\"");
            }
            Assert.That(bad, Is.Empty, "A hint of FFXU's own names a key as a token HintLine knows and shows as a badge:\n  "
                + string.Join("\n  ", bad));
        }

        [Test]
        public void EveryBracketAHintWritesIsAKey()
        {
            var bad = new List<string>();
            foreach (Lit lit in Census())
            {
                if (!lit.Hint) continue;
                string text = Holes.Replace(lit.Text, "");
                foreach (Match token in Tokens.Matches(text))
                    if (!HintLine.IsKey(token.Value.Substring(1, token.Value.Length - 2)))
                        bad.Add(lit.Where + ": [" + token.Value.Substring(1, token.Value.Length - 2) + "] is no key");
            }
            Assert.That(bad, Is.Empty, "A bracket in a hint is a key (HintLine.KeyName);\n  " + string.Join("\n  ", bad));
        }

        [Test]
        public void NoOtherLineWithAHintSeparatorWritesAKeyName()
        {
            // the net under the rule: a line laid out as a hint is (a separator and a key's name) is either a hint
            // statement (above) or listed here with why
            var bad = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Lit lit in Census())
            {
                // a named constant that is not named as a hint is a table's data (a font's glyph sample), not a line
                if (lit.Hint || ConstDeclaration.IsMatch(lit.Context) || !Separator.IsMatch(lit.Text)
                    || !KeyWord.IsMatch(Holes.Replace(Brackets.Replace(lit.Text, ""), "")))
                    continue;
                string key = lit.Rel + "|" + lit.Text;
                if (!NotAHint.ContainsKey(key)) bad.Add(lit.Where);
                seen.Add(key);
            }
            var stale = new List<string>();
            foreach (string key in NotAHint.Keys) if (!seen.Contains(key)) stale.Add(key);
            Assert.That(bad, Is.Empty, "a key in a line with a hint's separator is a token (Ui.Hint) or listed in NotAHint:\n  "
                + string.Join("\n  ", bad));
            Assert.That(stale, Is.Empty, "NotAHint lists a literal that is gone:\n  " + string.Join("\n  ", stale));
        }
    }
}
