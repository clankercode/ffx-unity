// FFXU (lane B465, plain-label-key-icons): a plain label's game text names its keys as badges, as B403's windows do.
using System;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;

namespace FFXU.Tests
{
    [TestFixture]
    public sealed class KeyRunLabelTests
    {
        // The 18 button arguments the game's own text uses (tools/button-codes.py, every language)
        private static readonly byte[] Census =
        {
            0x20, 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x37, 0x38,
            0x39, 0x41, 0x42, 0x43, 0x44, 0x46, 0x48, 0x49, 0x4c,
        };
        // the game's own plain-label texts with keys: battle help (btl_txt), the menus' help (mmain_txt, status_txt),
        // the battle results' help (btlend_txt)
        private const string Reels = "Stop the reels with {0b:31}!";
        private const string Status = "{0b:30}: Display Status";
        private const string Results = "{0b:31}: Next/Exit/Swap";
        private const string Long = "{09:30}Cast Protect, or defend with {0b:30} to survive the Meteor it casts before"
            + " it dies, then press {0b:31} and {0b:32}{0b:33} to go on.";

        [TearDown]
        public void Reset()
        {
            ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
            FFXU.Runtime.GameInput.ResetBindings();
            FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
        }

        private static string Code(byte arg) => "{0b:" + arg.ToString("x2", CultureInfo.InvariantCulture) + "}";

        private static KeyHintTests.HintPanel Panel(int width = 1600, int height = 900)
        {
            var panel = new KeyHintTests.HintPanel(width, height);
            var battle = Resources.Load<StyleSheet>("ffxu-battle");
            Assert.That(battle, Is.Not.Null, "the battle sheet is a resource");
            panel.Root.styleSheets.Add(battle);
            return panel;
        }

        /// <summary>The battle's help line as BattleMenuView makes it: a plain label in its box.</summary>
        private static Label Help(KeyHintTests.HintPanel panel, float width)
        {
            var box = new VisualElement();
            box.style.position = Position.Absolute;
            box.style.left = 40;
            box.style.top = 30;
            box.style.width = width;
            panel.Root.Add(box);
            return Ui.Label(box, "battle-help");
        }

        private static void Show(KeyHintTests.HintPanel panel, Label label, string text)
        {
            Ui.Text(label, text);
            panel.Layout();
        }

        [Test]
        public void EveryKeyArgumentInAPlainHelpLineGivesABadgeNotBrackets()
        {
            foreach (var device in new[] { PromptDevice.Keyboard, PromptDevice.Xbox, PromptDevice.PlayStation })
            {
                ButtonGlyphs.UseForTest(device);
                using var panel = Panel();
                var label = Help(panel, 600f);
                foreach (byte arg in Census)
                {
                    string key = ButtonCodes.Label(arg);
                    Assume.That(key, Is.Not.Null.And.Not.Empty, Code(arg));
                    string plain = MessageView.Clean("Press " + Code(arg) + " at the right time!");
                    Assert.That(plain, Does.Contain("[" + key + "]"), "the plain text still names the key as before");
                    Show(panel, label, plain);
                    string where = device + " " + Code(arg) + " (" + key + ")";
                    Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out _, out float height), Is.True,
                        where + ": the label draws a badge");
                    Assert.That(boxes.Length, Is.EqualTo(1), where);
                    Assert.That(height, Is.GreaterThan(0f), where);
                    Assert.That(label.text, Does.Not.Contain("[" + key + "]"), where + ": no [X] box");
                    Assert.That(label.text, Does.Contain(KeyRunText.Run(key, false)), where + ": the key as a run");
                    Assert.That(label.enableRichText, Is.True, where);
                    Assert.That(KeyRunLabel.PaintsForTest(label), Is.True, where + ": the badges are painted");
                }
            }
        }

        [Test]
        public void TheGamesHelpTextsThroughTheirCachesGiveBadges()
        {
            // the caches every plain label reads (UiText.Raw: the sensor's help, the menus' help lines) clean once
            var text = new UiText { DecodeOverrideForTest = (bytes, _) => System.Text.Encoding.UTF8.GetString(bytes) };
            using var panel = Panel();
            var label = Help(panel, 600f);
            foreach (string source in new[] { Reels, Status, Results })
            {
                string plain = text.Raw(System.Text.Encoding.UTF8.GetBytes(source));
                Assert.That(plain, Does.Contain("["), source);
                Show(panel, label, plain);
                Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out _, out _), Is.True, source);
                Assert.That(boxes.Length, Is.EqualTo(1), source);
                // and a menu that trims its help line first (the field menus' HelpLine)
                Show(panel, label, ("  " + plain + "\n").Trim());
                Assert.That(KeyRunLabel.BadgesForTest(label, out boxes, out _, out _), Is.True, source + " trimmed");
                Assert.That(boxes.Length, Is.EqualTo(1), source + " trimmed");
            }
        }

        [TestCase(0.85f), TestCase(1f), TestCase(1.25f), TestCase(1.5f)]
        public void BadgesSitOnTheTextBaselineAtEachInterfaceScale(float setting)
        {
            Vector2Int window = InterfaceScale.WindowForTest;
            Vector2Int? screen = SubtitleScale.ScreenSizeForTest;
            try
            {
                var size = new Vector2Int(1920, 1080);
                InterfaceScale.WindowForTest = size;
                SubtitleScale.ScreenSizeForTest = size;
                FFXU.Runtime.UserSettings.Current.UiScale = setting;
                float scale = InterfaceScale.Current;
                using var panel = Panel();
                panel.Window(size, scale);
                foreach (bool classic in new[] { false, true })
                {
                    FFXU.Runtime.Looks.LiveLook.ResetForTest(classic, pinned: false);
                    foreach (float width in new[] { 600f, 230f })
                    {
                        var label = Help(panel, width);
                        Show(panel, label, MessageView.Clean(Long));
                        CheckOnBaseline(label, scale, classic, ButtonCodes.Label(0x30), ButtonCodes.Label(0x31),
                            ButtonCodes.Label(0x32), ButtonCodes.Label(0x33));
                        label.parent.RemoveFromHierarchy();
                    }
                }
            }
            finally
            {
                InterfaceScale.WindowForTest = window;
                SubtitleScale.ScreenSizeForTest = screen;
                FFXU.Runtime.UserSettings.Current.UiScale = 1f;
            }
        }

        /// <summary>
        /// Each badge on its run's line (the label breaks no line again: the lines it shows are the ones placed), its
        /// ink in the middle of the box on the line's baseline, around its run, as B403's windows place theirs.
        /// </summary>
        private static void CheckOnBaseline(Label label, float scale, bool classic, params string[] keys)
        {
            string where = (classic ? "Classic" : "Remastered") + " at " + scale.ToString("0.00",
                CultureInfo.InvariantCulture) + " in " + label.contentRect.width.ToString("0",
                CultureInfo.InvariantCulture);
            Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out var lines, out float height), Is.True,
                where);
            Assert.That(boxes.Length, Is.EqualTo(keys.Length), where);
            string text = label.text;
            var mode = VisualElement.MeasureMode.Undefined;
            float width = label.contentRect.width;
            // the lines the label shows are the text's own: none broken again by the label
            float free = label.MeasureTextSize(text, 0f, mode, 0f, mode).y;
            float fitted = label.MeasureTextSize(text, width, VisualElement.MeasureMode.Exactly, 0f, mode).y;
            Assert.That(fitted, Is.EqualTo(free).Within(0.5f), where + ": the label breaks no line of its own");
            Assert.That(label.MeasureTextSize(text, 0f, mode, 0f, mode).x, Is.LessThanOrEqualTo(width + 0.5f),
                where + ": every line fits");
            var style = label.resolvedStyle;
            float size = style.fontSize;
            var font = style.unityFontDefinition.fontAsset;
            float one = label.MeasureTextSize("0", 0f, mode, 0f, mode).y;
            string block = string.Join("\n", Enumerable.Repeat("0", 16));
            float natural = (label.MeasureTextSize(block, 0f, mode, 0f, mode).y - one) / 15f;
            float probe = label.MeasureTextSize("0", 0f, mode, 0f, mode).x;
            float tallest = 0f;
            foreach (string key in keys)
            {
                Assert.That(KeyRunText.Ink(font, key, out float t, out float b), Is.True, key);
                tallest = Mathf.Max(tallest, t - b);
            }
            Assert.That(height, Is.GreaterThanOrEqualTo((tallest + 0.04f) * size - 0.01f), where + ": room for the ink");
            float pixel = 1f / scale;
            int at = 0;
            var content = label.contentRect;
            for (int i = 0; i < keys.Length; i++)
            {
                string run = KeyRunText.Run(keys[i], classic);
                int start = text.IndexOf(run, at, StringComparison.Ordinal);
                if (start < 0)
                {
                    // a key written right after another has a thin space before it
                    start = text.IndexOf(KeyRunText.Thin + run, at, StringComparison.Ordinal);
                    if (start >= 0) start++;
                }
                Assert.That(start, Is.GreaterThanOrEqualTo(0), where + ": key " + i + "'s run is in the text");
                at = start + run.Length;
                int line = text.Substring(0, start).Count(c => c == '\n');
                Assert.That(lines[i], Is.EqualTo(line), where + ": badge " + i + "'s line");
                Rect b = boxes[i];
                Assert.That(KeyRunText.Ink(font, keys[i], out float inkTop, out float inkBottom), Is.True, keys[i]);
                float baseline = content.y + KeyRunText.AscentRatio * natural + line * natural;
                Assert.That((b.yMin + b.yMax) * 0.5f, Is.EqualTo(baseline - (inkTop + inkBottom) * 0.5f * size)
                    .Within(pixel), where + ": badge " + i + " has its ink in its middle, on the line's baseline");
                Assert.That(b.height, Is.EqualTo(height).Within(0.01f), where + ": the badges' one height");
                int lineStart = start > 0 ? text.LastIndexOf('\n', start - 1) + 1 : 0;
                float head = start > lineStart
                    ? label.MeasureTextSize(text.Substring(lineStart, start - lineStart) + "0", 0f, mode, 0f, mode).x
                        - probe
                    : 0f;
                float runWidth = label.MeasureTextSize(run + "0", 0f, mode, 0f, mode).x - probe;
                Assert.That(b.xMin, Is.EqualTo(content.x + head + (runWidth - b.width) * 0.5f).Within(pixel),
                    where + ": badge " + i + " around its run");
                Assert.That(b.width, Is.GreaterThanOrEqualTo(runWidth - pixel), where + ": and wide enough for it");
                Assert.That(b.xMax, Is.LessThanOrEqualTo(content.xMax + KeyRunText.ExtraEm * size + pixel),
                    where + ": badge " + i + " inside the label");
            }
        }

        [Test]
        public void ShowingTheSameTextAgainAllocatesNothing()
        {
            using var panel = Panel();
            var label = Help(panel, 400f);
            string plain = MessageView.Clean(Long);
            Show(panel, label, plain);
            Assume.That(KeyRunLabel.BadgesForTest(label, out _, out _, out _), Is.True);
            // as a view sets its help at every update: the same string, and an equal one read again
            string again = new string(plain.ToCharArray());
            Assert.That(Allocations.Least(() =>
            {
                for (int i = 0; i < 8; i++)
                {
                    Ui.Text(label, plain);
                    Ui.Text(label, again);
                }
            }), Is.EqualTo(0), "a label that shows its text already allocates nothing");
            // (the test panel's own update allocates its reflection arguments: the label's part is measured alone)
            Assert.That(Allocations.Least(() =>
            {
                for (int i = 0; i < 8; i++) KeyRunLabel.RelayoutForTest(label);
            }), Is.EqualTo(0), "and a layout that moved nothing places nothing again");
        }

        [Test]
        public void TheLookAndTheDeviceAreFollowed()
        {
            using var panel = Panel();
            var label = Help(panel, 600f);
            Show(panel, label, MessageView.Clean(Reels));
            string keyboard = ButtonCodes.Label(0x31);
            Assert.That(label.text, Does.Contain(KeyRunText.Run(keyboard, false)));
            FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: true, pinned: false);
            Show(panel, label, MessageView.Clean(Reels));
            Assert.That(label.text, Does.Contain(KeyRunText.Run(keyboard, true)), "the Classic look's key colour");
            ButtonGlyphs.UseForTest(PromptDevice.PlayStation);
            string pad = ButtonCodes.Label(0x31);
            Assume.That(pad, Is.Not.EqualTo(keyboard));
            Show(panel, label, MessageView.Clean(Reels));
            Assert.That(label.text, Does.Contain(KeyRunText.Run(pad, true)), "the pad's button");
            Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out _, out _), Is.True);
            Assert.That(boxes.Length, Is.EqualTo(1));
        }

        [Test]
        public void ATextWithoutGameKeysLeavesTheLabelPlain()
        {
            using var panel = Panel();
            var label = Help(panel, 600f);
            var draw = label.generateVisualContent;
            // FFXU's own brackets are no keys, and nothing about a plain label changes for them
            Show(panel, label, "[Esc] Back  <b>not a tag</b>");
            Assert.That(KeyRunLabel.ActiveForTest(label, out _), Is.False);
            Assert.That(label.text, Is.EqualTo("[Esc] Back  <b>not a tag</b>"));
            Assert.That(label.enableRichText, Is.False);
            // a game text with keys, then one without: the label is as it was
            Show(panel, label, MessageView.Clean("<b> " + Reels));
            Assert.That(KeyRunLabel.ActiveForTest(label, out _), Is.True);
            Assert.That(label.text, Does.Contain("<noparse><</noparse>b>"), "the text's own '<' is no tag");
            Show(panel, label, "Steal");
            Assert.That(KeyRunLabel.ActiveForTest(label, out _), Is.False);
            Assert.That(label.text, Is.EqualTo("Steal"));
            Assert.That(label.enableRichText, Is.False, "rich text off again");
            Assert.That(label.generateVisualContent, Is.EqualTo(draw), "its own draw again");
            Assert.That(label.ClassListContains("key-run-label"), Is.False);
        }

        /// <summary>
        /// Review of B465: a text a cache holds (UiText keeps a menu's help line, the kernel's help, for as long as
        /// the language and the device stay) keeps its keys however many other keyed texts were read since: the
        /// game's messages with values in them (a blitzball tech's HP cost, a name) are new texts every time.
        /// </summary>
        [Test]
        public void AHeldTextKeepsItsKeysAfterManyOtherTextsWereRead()
        {
            string held = MessageView.Clean(Status);
            Assume.That(KeyRunText.KeysOf(held), Is.Not.Null);
            for (int i = 0; i < 1500; i++)
                MessageView.Clean("HP Cost: " + i.ToString(CultureInfo.InvariantCulture) + "\nPress {0b:31} to select.");
            Assert.That(KeyRunText.KeysOf(held), Is.Not.Null, "the held text still names its key");
            using var panel = Panel();
            var label = Help(panel, 600f);
            Show(panel, label, held);
            Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out _, out _), Is.True, "and draws its badge");
            Assert.That(boxes.Length, Is.EqualTo(1));
        }

        /// <summary>
        /// Review of B465: a label as wide as its own text (in a row, no width of its own) shows its line as it is:
        /// the lines broken half a point inside its width must not break a line that fits, or each layout narrows the
        /// label and breaks the text again, down to a word a line.
        /// </summary>
        [Test]
        public void ALabelAsWideAsItsTextKeepsItsLine()
        {
            using var panel = Panel();
            var row = new VisualElement();
            row.style.position = Position.Absolute;
            row.style.left = 40;
            row.style.top = 30;
            row.style.flexDirection = FlexDirection.Row;
            panel.Root.Add(row);
            var label = Ui.Label(row, "battle-help");
            label.style.maxHeight = StyleKeyword.None;
            Show(panel, label, MessageView.Clean(Results));
            for (int i = 0; i < 6; i++)
            {
                KeyRunLabel.RelayoutForTest(label);
                panel.Layout();
            }
            Assert.That(KeyRunLabel.BadgesForTest(label, out _, out var lines, out _), Is.True);
            Assert.That(label.text, Does.Not.Contain("\n"), "one line, as the text is");
            Assert.That(lines[0], Is.EqualTo(0));
        }

        // ---- lane B575 (audit-small-fixes): a hint row never narrows below its text ----

        /// <summary>The Monster Arena's footer hint as its help page writes it: words, then keys (the four arrows,
        /// confirm, exit).</summary>
        private const string ArenaHint = "Select: {0b:4f}  Confirm: {0b:31}  Exit: {0b:39}";

        /// <summary>A footer's hint: a label with no width of its own at the end of a row <paramref name="width"/> wide.</summary>
        private static Label FooterLabel(KeyHintTests.HintPanel panel, float width)
        {
            var row = new VisualElement { name = "footer" };
            row.style.position = Position.Absolute;
            row.style.left = 20;
            row.style.top = 20;
            row.style.width = width;
            row.style.flexDirection = FlexDirection.Row;
            panel.Root.Add(row);
            var label = Ui.Label(row, "battle-help");
            label.style.maxHeight = StyleKeyword.None;
            return label;
        }

        /// <summary>Frames of the panel: each answers the label's geometry change, then lays the tree out.</summary>
        private static void Settle(KeyHintTests.HintPanel panel, Label label, int frames = 8)
        {
            for (int i = 0; i < frames; i++)
            {
                KeyRunLabel.RelayoutForTest(label);
                panel.Layout();
            }
        }

        /// <summary>The width of <paramref name="plain"/>'s keys as runs, on one line.</summary>
        private static float Natural(Label label, string plain)
        {
            var mode = VisualElement.MeasureMode.Undefined;
            return label.MeasureTextSize(KeyRunText.Rich(plain, KeyRunText.KeysOf(plain), false), 0f, mode, 0f, mode).x;
        }

        /// <summary>
        /// On a label <paramref name="plain"/> is shown whole: the width of its first two parts (the hint's third part,
        /// "Exit", begins where the measure ends) and of all of it.
        /// </summary>
        private static (float Two, float All) Room(Label label, string plain)
        {
            // measured as the footer's label draws it: a label that draws no keys counts the tags as letters
            label.enableRichText = true;
            string rich = KeyRunText.Rich(plain, KeyRunText.KeysOf(plain), false);
            int third = rich.LastIndexOf("Exit:", StringComparison.Ordinal);
            Assert.That(third, Is.GreaterThan(0), rich);
            var mode = VisualElement.MeasureMode.Undefined;
            float two = label.MeasureTextSize(rich.Substring(0, third).TrimEnd(), 0f, mode, 0f, mode).x;
            float all = label.MeasureTextSize(rich, 0f, mode, 0f, mode).x;
            Assert.That(all - two, Is.GreaterThan(20f), "the third part has a width of its own");
            return (two, all);
        }

        /// <summary>The words of a text: its tags, a key run's padding and its thin spaces gone, its spaces one each.</summary>
        private static string Words(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            bool space = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<')
                {
                    int close = text.IndexOf('>', i + 1);
                    if (close >= 0) { i = close; continue; }
                }
                if (c == KeyRunText.Pad || c == KeyRunText.Thin) c = ' ';
                if (c == ' ' || c == '\n') { space = sb.Length > 0; continue; }
                if (space) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string[] Lines(string text) => Array.ConvertAll(text.Split('\n'), Words);

        /// <summary>The words of a plain text with keys as badges: the same as its rich text's (the brackets gone).</summary>
        private static string Plain(string text) => text.Replace("[", string.Empty).Replace("]", string.Empty);

        /// <summary>
        /// Lane B575 (the owner's report of 2026-12-17 14:29, build 228, the Monster Arena): a footer's hint with no
        /// width of its own shows a short line (the fiend list's Back), then the game's longer hint. The longer line is
        /// shown whole: the row has room for it. Its lines were broken at the short line's width, and every layout
        /// broke them again at the narrower width they left, down to two letters a line under an empty footer.
        /// </summary>
        [TestCase(0.85f, 1920, 1080), TestCase(1f, 1920, 1080), TestCase(1.25f, 1920, 1080),
         TestCase(0.85f, 2560, 1080), TestCase(1f, 2560, 1080), TestCase(1.25f, 2560, 1080)]
        public void AShorterLineThenTheGamesHintShowsTheHintWhole(float uiScale, int width, int height)
        {
            Vector2Int window = InterfaceScale.WindowForTest;
            Vector2Int? screen = SubtitleScale.ScreenSizeForTest;
            try
            {
                var size = new Vector2Int(width, height);
                InterfaceScale.WindowForTest = size;
                SubtitleScale.ScreenSizeForTest = size;
                FFXU.Runtime.UserSettings.Current.UiScale = uiScale;
                using var panel = Panel();
                panel.Window(size, InterfaceScale.Current);
                string where = "UI " + uiScale.ToString("0.00", CultureInfo.InvariantCulture) + ", " + width + "x" + height;
                var label = FooterLabel(panel, panel.Root.style.width.value.value - 40f);
                string hint = MessageView.Clean(ArenaHint);
                Show(panel, label, MessageView.Clean(Results));
                Settle(panel, label);
                Show(panel, label, hint);
                Settle(panel, label);
                Assert.That(label.text, Does.Not.Contain("\n"), where + ": one line, as the row has room for it");
                Assert.That(label.contentRect.width, Is.GreaterThanOrEqualTo(Natural(label, hint) - 1f),
                    where + ": as wide as its text");
                Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out _, out _), Is.True, where);
                Assert.That(boxes.Length, Is.EqualTo(3), where + ": the four arrows, confirm and exit");
            }
            finally
            {
                InterfaceScale.WindowForTest = window;
                SubtitleScale.ScreenSizeForTest = screen;
                FFXU.Runtime.UserSettings.Current.UiScale = 1f;
            }
        }

        /// <summary>
        /// Lane B575: a hint a row has no room for on one line is broken at the room the row leaves, by whole hints
        /// (at its spaces), once. The label is narrower after its lines are broken, and no layout may break them again
        /// at that width: that narrowed the Monster Arena's hint to two letters a line.
        /// </summary>
        [TestCase(0.85f), TestCase(1f), TestCase(1.25f)]
        public void AHintThatMustWrapKeepsTheLinesOfItsFirstBreak(float uiScale)
        {
            Vector2Int window = InterfaceScale.WindowForTest;
            Vector2Int? screen = SubtitleScale.ScreenSizeForTest;
            try
            {
                var size = new Vector2Int(1920, 1080);
                InterfaceScale.WindowForTest = size;
                SubtitleScale.ScreenSizeForTest = size;
                FFXU.Runtime.UserSettings.Current.UiScale = uiScale;
                using var panel = Panel();
                panel.Window(size, InterfaceScale.Current);
                string where = "UI " + uiScale.ToString("0.00", CultureInfo.InvariantCulture);
                string hint = MessageView.Clean(ArenaHint);
                var probe = Help(panel, 2000f);
                panel.Layout();
                var widths = Room(probe, hint);
                probe.parent.RemoveFromHierarchy();
                // room for two of the hint's three parts, not for all three
                var label = FooterLabel(panel, widths.Item1 + (widths.Item2 - widths.Item1) * 0.3f);
                Show(panel, label, hint);
                Settle(panel, label, 2);
                string first = label.text;
                Settle(panel, label, 12);
                Assert.That(label.text, Is.EqualTo(first), where + ": no later layout breaks the lines again");
                string[] lines = Lines(first);
                Assert.That(lines.Length, Is.EqualTo(2), where + ": two lines in a row this narrow: " + first);
                Assert.That(Words(first), Is.EqualTo(Words(Plain(hint))), where + ": whole hints, broken at their spaces");
                Assert.That(lines[1], Is.Not.Empty, where);
                Assert.That(lines[0].Length, Is.GreaterThan(2), where + ": no line of two letters: " + first);
            }
            finally
            {
                InterfaceScale.WindowForTest = window;
                SubtitleScale.ScreenSizeForTest = screen;
                FFXU.Runtime.UserSettings.Current.UiScale = 1f;
            }
        }

        /// <summary>
        /// Lane B575: a row that changes its width after its hint wrapped: wider, the hint is one line again; narrower,
        /// its lines are broken at the new room, by whole hints, and stay.
        /// </summary>
        [Test]
        public void AWrappedHintFollowsItsRowsWidthBothWays()
        {
            using var panel = Panel();
            string hint = MessageView.Clean(ArenaHint);
            var probe = Help(panel, 2000f);
            panel.Layout();
            var widths = Room(probe, hint);
            probe.parent.RemoveFromHierarchy();
            float two = widths.Item1, natural = widths.Item2;
            var label = FooterLabel(panel, two + (natural - two) * 0.3f);
            var row = label.parent;
            Show(panel, label, hint);
            Settle(panel, label);
            string narrow = label.text;
            Assert.That(narrow, Does.Contain("\n"), "wrapped in the narrow row");

            row.style.width = natural * 2f;
            Settle(panel, label);
            Assert.That(label.text, Does.Not.Contain("\n"), "one line again in the wide row");
            Assert.That(label.contentRect.width, Is.GreaterThanOrEqualTo(natural - 1f));

            // narrower than the first two parts together, wider than any one part
            row.style.width = natural * 0.5f;
            Settle(panel, label, 2);
            string first = label.text;
            Settle(panel, label, 12);
            Assert.That(label.text, Is.EqualTo(first), "no later layout breaks the lines again");
            string[] lines = Lines(first);
            Assert.That(lines.Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(Words(first), Is.EqualTo(Words(Plain(hint))), "whole hints, broken at their spaces");
            foreach (string line in lines)
                Assert.That(line.Length, Is.GreaterThan(2), "no line of two letters: " + first);
        }

        /// <summary>
        /// Review of B575: a hint inside a padded box that is as wide as its content (the Sphere Grid's footer: a
        /// column with padding and a border) has for its room the room that box has, not the width of the line before
        /// it. The box's padding and border were left out of its natural width, so the box was taken for one with a
        /// width of its own, and its hints were broken at the short line's width (census: 50 px, 8 lines).
        /// </summary>
        [Test]
        public void AHintInAPaddedBoxKeepsItsLine()
        {
            using var panel = Panel();
            var box = new VisualElement { name = "sg-footer-left" };
            box.style.position = Position.Absolute;
            box.style.left = 18;
            box.style.top = 20;
            box.style.paddingLeft = 14;
            box.style.paddingRight = 14;
            box.style.paddingTop = 7;
            box.style.paddingBottom = 7;
            box.style.borderLeftWidth = 3;
            box.style.borderRightWidth = 1;
            box.style.borderTopWidth = 1;
            box.style.borderBottomWidth = 1;
            box.style.maxWidth = new Length(85f, LengthUnit.Percent);
            panel.Root.Add(box);
            var label = Ui.Label(box, "battle-help");
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.maxHeight = StyleKeyword.None;
            string hint = MessageView.Clean(ArenaHint);
            Show(panel, label, MessageView.Clean(Results));
            Settle(panel, label);
            Show(panel, label, hint);
            Settle(panel, label);
            Assert.That(label.text, Does.Not.Contain("\n"), "one line: the box has room for it, after a short line");
            Assert.That(label.contentRect.width, Is.GreaterThanOrEqualTo(Natural(label, hint) - 1f),
                "as wide as its text");
            Assert.That(box.layout.width, Is.LessThan(Natural(label, hint) + 40f),
                "the box is as wide as its content, inside its padding and border");
        }

        /// <summary>A footer's row that stays while its hints come and go (a pooled row, a rebuilt footer).</summary>
        private static VisualElement KeptRow(KeyHintTests.HintPanel panel)
        {
            var row = new VisualElement { name = "footer" };
            row.style.position = Position.Absolute;
            row.style.left = 20;
            row.style.top = 20;
            row.style.width = 400;
            row.style.flexDirection = FlexDirection.Row;
            panel.Root.Add(row);
            return row;
        }

        /// <summary>
        /// Overwrites the stack below its caller. The editor's collector takes a word on a stack for a reference (it
        /// scans conservatively), and a frame that has returned leaves its locals there: a thing a helper made is
        /// "alive" until something wrote over that slot.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static long Overwrite(int depth)
        {
            long a = depth, b = depth + 1, c = depth + 2, d = depth + 3, e = depth + 4, f = depth + 5, g = depth + 6,
                h = depth + 7;
            if (depth > 0) return a + b + c + d + e + f + g + h + Overwrite(depth - 1);
            return a + b + c + d + e + f + g + h;
        }

        /// <summary>
        /// Review of B575: a hint as wide as its text follows its row's geometry while it shows keys. A row that
        /// outlives the hint must not keep the hint alive by that follow: taken out of its row, the label is collected
        /// while the row stays. The follow held the label strongly (the row's callback named the label's state).
        /// <para>
        /// The check's panel is disposed first: the checks' <see cref="KeyHintTests.HintPanel.Layout"/> runs no binding
        /// phase, so until the panel goes it keeps every element that was ever in its tree (a frame of the game
        /// releases them; review of B575). The row is held by the test while the label is collected.
        /// </para>
        /// </summary>
        [Test]
        public void AHintTakenOutOfItsRowIsNotHeldByTheRow()
        {
            var (row, gone) = RowThatOutlivedItsHint();
            GC.KeepAlive(Overwrite(600));
            int alive = Garbage.AliveAfter(new[] { gone }, 5, out _);
            GC.KeepAlive(row);
            Assert.That(alive, Is.EqualTo(0), "the row keeps its hint alive through the geometry it is followed for");
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static (VisualElement Row, WeakReference Hint) RowThatOutlivedItsHint()
        {
            var panel = Panel();
            var row = KeptRow(panel);
            WeakReference gone = HintIn(row, panel);
            Assert.That(row.childCount, Is.EqualTo(0), "the hint is out of its row");
            row.style.width = 440; // the row's geometry moves after the hint is gone
            panel.Layout();
            panel.Dispose();
            return (row, gone);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference HintIn(VisualElement row, KeyHintTests.HintPanel panel)
        {
            var label = Ui.Label(row, "battle-help");
            label.style.maxHeight = StyleKeyword.None;
            Show(panel, label, MessageView.Clean(ArenaHint));
            Settle(panel, label);
            Assert.That(KeyRunLabel.RoomForTest(label, out _, out bool byContent), Is.True);
            Assert.That(byContent, Is.True, "the hint is as wide as its text: its row is followed");
            row.Remove(label);
            return new WeakReference(label);
        }

        /// <summary>
        /// Review of B575: the other way round. A hint that shows keys and leaves its row (to be shown in another one)
        /// does not keep that row alive by the follow: the row is collected while the hint is still shown. The follow
        /// held the row strongly (the label's state kept its parents). The panel is disposed first, as above.
        /// </summary>
        [Test]
        public void ARowItsHintLeftIsNotHeldByTheHint()
        {
            var (hint, gone) = HintThatLeftItsRow();
            GC.KeepAlive(Overwrite(600));
            int alive = Garbage.AliveAfter(new[] { gone }, 5, out _);
            GC.KeepAlive(hint);
            Assert.That(alive, Is.EqualTo(0), "the hint keeps its old row alive through the geometry it followed");
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static (Label Hint, WeakReference Row) HintThatLeftItsRow()
        {
            var panel = Panel();
            Label hint = HintOutOf(panel, out WeakReference gone);
            panel.Dispose();
            return (hint, gone);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Label HintOutOf(KeyHintTests.HintPanel panel, out WeakReference rowGone)
        {
            var row = KeptRow(panel);
            var label = Ui.Label(row, "battle-help");
            label.style.maxHeight = StyleKeyword.None;
            Show(panel, label, MessageView.Clean(ArenaHint));
            Settle(panel, label);
            Assert.That(KeyRunLabel.RoomForTest(label, out _, out bool byContent), Is.True);
            Assert.That(byContent, Is.True, "the hint is as wide as its text: its row is followed");
            row.Remove(label);
            panel.Root.Remove(row);
            rowGone = new WeakReference(row);
            return label;
        }

        /// <summary>
        /// Review of B575: a hint as wide as its text reads its room on every layout (the room is not in its own
        /// geometry), so a layout that moved nothing must still allocate nothing there, as on a label with a width of
        /// its own (<see cref="ShowingTheSameTextAgainAllocatesNothing"/>).
        /// </summary>
        [Test]
        public void AHintAsWideAsItsTextLaysOutAgainWithoutAllocating()
        {
            using var panel = Panel();
            var label = FooterLabel(panel, 400f);
            Show(panel, label, MessageView.Clean(ArenaHint));
            Settle(panel, label);
            Assert.That(KeyRunLabel.RoomForTest(label, out _, out bool byContent), Is.True);
            Assert.That(byContent, Is.True, "the hint is as wide as its text");
            Assert.That(Allocations.Least(() =>
            {
                for (int i = 0; i < 8; i++) KeyRunLabel.RelayoutForTest(label);
            }), Is.EqualTo(0), "a layout that moved nothing places nothing again");
        }

        /// <summary>
        /// Review of B575: the rule breaks the lines of a label that breaks its lines (its sheets say so) and only of
        /// that one. A label set never to break them (white-space nowrap or pre, as the Abilities and Items pages'
        /// hints are) keeps them, as before the lane: the lane set its breaking flag for every laid-out label, so a
        /// key line wider than such a label's box came out broken.
        /// </summary>
        [TestCase(WhiteSpace.NoWrap), TestCase(WhiteSpace.Pre)]
        public void ALabelSetNeverToBreakItsLinesKeepsThem(WhiteSpace whiteSpace)
        {
            using var panel = Panel();
            var label = Help(panel, 300f);
            label.style.whiteSpace = whiteSpace;
            string plain = MessageView.Clean(Long);
            Show(panel, label, plain);
            Settle(panel, label);
            Assert.That(label.resolvedStyle.whiteSpace, Is.EqualTo(whiteSpace));
            Assert.That(Natural(label, plain), Is.GreaterThan(310f), "the line is wider than its box");
            Assert.That(label.text, Does.Not.Contain("\n"), "never broken: one line, past its box");
            Assert.That(KeyRunLabel.BadgesForTest(label, out _, out var lines, out _), Is.True);
            Assert.That(lines, Is.All.EqualTo(0), "every badge on the one line");
        }

        /// <summary>
        /// Review of B465: the game's messages are cleaned again at every update while they are shown (MessageView's
        /// blank test), so remembering a text that is remembered already must cost nothing.
        /// </summary>
        [Test]
        public void RememberingATextAgainAllocatesNothing()
        {
            string plain = MessageView.Clean(Reels);
            var spans = new System.Collections.Generic.List<int>(KeyRunText.KeysOf(plain));
            string again = new string(plain.ToCharArray());
            Assert.That(Allocations.Least(() =>
            {
                for (int i = 0; i < 8; i++) KeyRunText.Remember(again, spans);
            }), Is.EqualTo(0));
            Assert.That(KeyRunText.KeysOf(again), Is.EqualTo(spans.ToArray()));
        }

        /// <summary>
        /// Review of B465 (the lane's follow-up, "V: Display Status"): a colon or a full stop right after a key keeps
        /// a gap from the badge, in a message window and in a plain label alike: the badge reaches past its run's
        /// padding, so the run is followed by a thin space before such a mark.
        /// </summary>
        [Test]
        public void APunctuationMarkAfterAKeyKeepsClearOfItsBadge()
        {
            string key = ButtonCodes.Label(0x30);
            Assert.That(MessageView.Rich(Status), Does.StartWith(KeyRunText.Run(key, false) + KeyRunText.Thin + ":"),
                "a message window's run");
            Assert.That(MessageView.Rich("Press {0b:30}."), Does.EndWith(KeyRunText.Run(key, false) + KeyRunText.Thin
                + "."));
            Assert.That(MessageView.Rich("Press {0b:30} now."), Does.Contain(KeyRunText.Run(key, false) + " now."),
                "a space is gap enough");
            using var panel = Panel();
            var label = Help(panel, 600f);
            Show(panel, label, MessageView.Clean(Status));
            Assert.That(KeyRunLabel.BadgesForTest(label, out var boxes, out _, out _), Is.True);
            string text = label.text;
            int colon = text.IndexOf(':');
            Assert.That(colon, Is.GreaterThan(0));
            var mode = VisualElement.MeasureMode.Undefined;
            float probe = label.MeasureTextSize("0", 0f, mode, 0f, mode).x;
            float pen = label.MeasureTextSize(text.Substring(0, colon) + "0", 0f, mode, 0f, mode).x - probe;
            Assert.That(boxes[0].xMax, Is.LessThanOrEqualTo(label.contentRect.x + pen),
                "the badge ends before the colon begins");
        }

        [Test]
        public void CleanStillWritesBracketsAndRemembersWhereTheKeysAre()
        {
            string key = ButtonCodes.Label(0x31);
            string plain = MessageView.Clean("{09:30}\n" + Results);
            Assert.That(plain, Is.EqualTo("[" + key + "]: Next/Exit/Swap"), "logs, mods and comparisons read the same");
            var spans = KeyRunText.KeysOf(plain);
            Assert.That(spans, Is.EqualTo(new[] { 0, key.Length + 2 }));
            Assert.That(KeyRunText.KeysOf("[" + key + "]: something FFXU wrote"), Is.Null,
                "a text no game text made names no key");
        }
    }
}
