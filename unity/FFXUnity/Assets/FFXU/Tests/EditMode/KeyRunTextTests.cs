// FFXU (lane B403, game-text-key-icons): a game text's buttons as glyph runs, their badges on the text's baseline.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;
using FFXU.Runtime.SelfTests;

namespace FFXU.Tests
{
    [TestFixture]
    public sealed class KeyRunTextTests
    {
        // A tutorial's line as the game sends it (bjyt08's "Press {Cross} to dive."), and the owner's lists: nagi05
        // (2026-12-15 18:29; nagi0500 #27: two columns on a line, its "???" the game's own marks) and zkrn03
        // (2026-12-16 00:01; zkrn0300 #10). Each opens with {09:30}; the game puts a pen space before every key
        private const string Dive = "Press {0b:32} to dive.";
        private const string Nagi05 = "{09:30}{07:e4}{0b:41}: Chamber of the Fayth{07:81}{07:e4}{0b:44}: Entrance"
            + "\n{07:e4}{0b:48}: ???{07:81}{07:e4}{0b:42}: ???\n{07:e4}{0b:31}: Confirm";
        private const string Zkrn03 = "{09:30}{07:e4}{0b:41}: Dome Corridor\n{07:e4}{0b:44}: Ruins"
            + "\n{07:e4}{0b:31}: Confirm";
        // The two the owner sent after those (2026-12-16): the Bevelle trials' hint (05:14; bvyt1100 #13) and the
        // blitzball tech screen's help (13:52; bltz0200 #44; its {12:..} are the game's own values)
        private const string Bvyt11 = "{09:30}{07:e4}{0b:31}: Confirm direction";
        private const string Bltz02 = "{09:30}\n{0a:43}{12:30}{0a:41}\nHP Cost: {12:31}  SH +{12:32}\n"
            + "Adds random amount to SH.\nPress {0b:31} to select.";
        // The 18 button arguments the game's own text uses (tools/button-codes.py, every language)
        private static readonly byte[] Census =
        {
            0x20, 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x37, 0x38,
            0x39, 0x41, 0x42, 0x43, 0x44, 0x46, 0x48, 0x49, 0x4c,
        };
        private static readonly char Thin = KeyRunText.Thin;

        [TearDown]
        public void Reset()
        {
            ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
            FFXU.Runtime.GameInput.ResetBindings();
            FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
        }

        private static string Run(string label) => KeyRunText.Run(label, false);

        private static string Code(byte arg) => "{0b:" + arg.ToString("x2", CultureInfo.InvariantCulture) + "}";

        private static string Label(byte code) => ButtonCodes.Label(code);

        [Test]
        public void EveryButtonCodeIsAGlyphRunInTheRichTextAndBracketsInThePlain()
        {
            var codes = new List<byte>();
            for (byte c = 0x30; c <= 0x39; c++) codes.Add(c);
            for (byte c = 0x40; c <= 0x4f; c++) codes.Add(c);
            codes.AddRange(new byte[] { 0x20, 0x21, 0x22 });
            Assert.That(codes, Is.SupersetOf(Census), "the census finds no code FFXU does not draw");
            foreach (byte code in codes)
            {
                string label = Label(code);
                Assert.That(label, Is.Not.Null.And.Not.Empty, "code " + Code(code) + " has a label");
                Assert.That(MessageView.Rich("Press " + Code(code) + " now."),
                    Is.EqualTo("Press " + Run(label) + " now."), Code(code));
                Assert.That(MessageView.Clean("Press " + Code(code) + " now."),
                    Is.EqualTo("Press [" + label + "] now."), Code(code) + " plain");
            }
        }

        [Test]
        public void TheRunsColourIsTheLooksKeyColour()
        {
            Assert.That(MessageView.Rich(Dive), Does.Contain("<color=" + KeyRunText.Remastered + "><b>X</b>"));
            FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: true, pinned: true);
            Assert.That(MessageView.Rich(Dive), Does.Contain("<color=" + KeyRunText.Classic + "><b>X</b>"));
        }

        [Test]
        public void TwoKeysWrittenOneAfterTheOtherGetAThinSpaceAndWordsBetweenThemNone()
        {
            string cross = Run(Label(0x32)), square = Run(Label(0x33));
            Assert.That(MessageView.Rich("Press {0b:32}{0b:33} together."),
                Is.EqualTo("Press " + cross + Thin + square + " together."));
            Assert.That(MessageView.Rich("{0b:32} and {0b:33}."), Is.EqualTo(cross + " and " + square + Thin + "."), "a stop after a key keeps clear of its badge");
            Assert.That(MessageView.Rich("{0b:32}{07:e2}{0b:33}"), Does.Not.Contain(Thin.ToString()),
                "a pen space between two keys is their gap");
            // the game's own: the four d-pad keys one after the other (bltz0005's Manual movement)
            Assert.That(MessageView.Rich("{0b:41}{0b:44}{0b:48}{0b:42}"),
                Is.EqualTo(Run("↑") + Thin + Run("↓") + Thin + Run("←") + Thin + Run("→")));
        }

        [Test]
        public void TheOwnersIndentedListsGetBadges()
        {
            // zkrn03's: every line one key, a pen space before it: a key block (B361's badges, one per line)
            KeyHintRows rows = KeyHintRows.Parse(Zkrn03);
            Assert.That(rows, Is.Not.Null);
            Assert.That(rows.Count, Is.EqualTo(3));
            Assert.That(rows.Label(0, FFXU.Runtime.UserSettings.Current, PromptDevice.PlayStation), Is.EqualTo("↑"));
            Assert.That(rows.Label(1, FFXU.Runtime.UserSettings.Current, PromptDevice.PlayStation), Is.EqualTo("↓"));
            Assert.That(rows.Label(2, FFXU.Runtime.UserSettings.Current, PromptDevice.PlayStation), Is.EqualTo("○"));
            // nagi05's: two keys on a line (two columns), so no block: a text whose keys are glyph runs
            Assert.That(KeyHintRows.Parse(Nagi05), Is.Null, "two keys on a line");
            string rich = MessageView.Rich(Nagi05);
            int at = 0;
            foreach (string label in new[] { "↑", "↓", "←", "→", Label(0x31) })
            {
                int start = rich.IndexOf(Run(label), at, StringComparison.Ordinal);
                Assert.That(start, Is.GreaterThanOrEqualTo(0), "a run for " + label);
                at = start + 1;
            }
            Assert.That(rich, Does.Not.Contain("<mark"), "no marked box is left");
            // a pen column is not an indent: a list laid out in columns keeps its text
            Assert.That(KeyHintRows.Parse("{07:80}{0b:41}: Besaid\n{07:80}{0b:42}: Kilika"), Is.Null);
            Assert.That(KeyHintRows.Parse("Press {07:e4}{0b:32} to dive."), Is.Null, "and a sentence is no block");
        }

        /// <summary>
        /// The owner's Bevelle trials hint (one line, a pen space before its key) is a key block: a badge, the colon
        /// gone. The blitzball tech screen's help, a description whose last line alone names a key, is no block: its
        /// key is a glyph run with one badge, on that line's baseline. Neither keeps the marked box.
        /// </summary>
        [Test]
        public void TheTrialsHintAndTheBlitzballHelpDrawTheirKeyAsABadge()
        {
            GameObject host = null;
            try
            {
                using var panel = new KeyHintTests.HintPanel(1600, 900);
                host = new GameObject("Key run late reports test");
                var view = new MessageView(panel.Root, host.AddComponent<Ui>());

                Assert.That(KeyHintRows.Parse(Bvyt11), Is.Not.Null, "one line, one key after a pen space: a block");
                view.ShowForTest(Bvyt11, 256, 448);
                panel.Layout();
                Assert.That(view.KeyHintForTest(15, out var badges, out var words), Is.True, "drawn as a key block");
                Assert.That(badges.Length, Is.EqualTo(1));
                Assert.That(badges[0].text, Is.EqualTo("C"), "the keyboard's key for confirm");
                Assert.That(badges[0].ClassListContains("message-key"), Is.True, "a badge");
                Assert.That(words.Length, Is.EqualTo(1));
                Assert.That(words[0].text, Is.EqualTo("Confirm direction"), "the colon is gone");
                Assert.That(view.KeyRunsForTest(15), Is.Null, "and no run beside it");

                Assert.That(KeyHintRows.Parse(Bltz02), Is.Null, "a description is no key block");
                string rich = MessageView.Rich(Bltz02);
                Assert.That(Regex.Matches(rich, Regex.Escape(Run(Label(0x31)))).Count, Is.EqualTo(1), "one run");
                Assert.That(rich, Does.Not.Contain("<mark"), "no marked box is left");
                view.ShowForTest(Bltz02, 256, 448);
                panel.Layout();
                view.PlaceForTest();
                panel.Layout();
                Assert.That(view.KeyHintForTest(15, out _, out _), Is.False);
                Assert.That(Shown(panel.Root), Is.EqualTo(1), "one badge, for the last line's key");
                string body = view.BodyLabelForTest(15).text;
                Assert.That(body.IndexOf(Run(Label(0x31)), StringComparison.Ordinal),
                    Is.GreaterThan(body.LastIndexOf('\n')), "the run is on the text's last line");
                CheckOnBaseline(view, panel.Root, 1f, false, Label(0x31));
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [TestCase(0.85f), TestCase(1f), TestCase(1.25f), TestCase(1.5f)]
        public void BadgesSitOnTheTextBaselineAtEachInterfaceScale(float setting)
        {
            GameObject host = null;
            Vector2Int window = InterfaceScale.WindowForTest;
            Vector2Int? screen = SubtitleScale.ScreenSizeForTest;
            try
            {
                // the game at a 1080p window with the Interface scale at the setting: its panel scale, its window in
                // the panel's units and its text size are what it draws there
                var size = new Vector2Int(1920, 1080);
                InterfaceScale.WindowForTest = size;
                SubtitleScale.ScreenSizeForTest = size;
                FFXU.Runtime.UserSettings.Current.UiScale = setting;
                float panel = InterfaceScale.Current;
                Assert.That(panel, Is.EqualTo(InterfaceScale.Base * setting).Within(0.001f));
                using var hintPanel = new KeyHintTests.HintPanel(1600, 900);
                hintPanel.Window(size, panel);
                host = new GameObject("Key run scale test");
                var view = new MessageView(hintPanel.Root, host.AddComponent<Ui>());
                foreach (bool bare in new[] { false, true })
                {
                    view.ShowForTest(Dive, 256, 448, bare: bare);
                    hintPanel.Layout();
                    view.PlaceForTest();
                    hintPanel.Layout();
                    CheckOnBaseline(view, hintPanel.Root, panel, bare, "X");
                }
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                InterfaceScale.WindowForTest = window;
                SubtitleScale.ScreenSizeForTest = screen;
                FFXU.Runtime.UserSettings.Current.UiScale = 1f;
            }
        }

        /// <summary>
        /// Lead review: the game redraws a message at every update while it is shown, and each redraw syncs its key
        /// runs. A text with keys that has not moved must cost nothing then: no measures, no substrings.
        /// </summary>
        [Test]
        public void AShownTextWithKeysAllocatesNothingOnceItsBadgesArePlaced()
        {
            GameObject host = null;
            try
            {
                using var panel = new KeyHintTests.HintPanel(700, 400);
                host = new GameObject("Key run alloc test");
                var view = new MessageView(panel.Root, host.AddComponent<Ui>());
                view.ShowForTest(Dive, 256, 448);
                panel.Layout();
                view.PlaceForTest();
                panel.Layout();
                view.PlaceForTest();
                Assume.That(view.KeyRunsForTest(15), Is.Not.Null, "the text has badges");
                string before = view.KeyRunsForTest(15);
                Assert.That(Allocations.Least(() => view.PlaceForTest()), Is.EqualTo(0),
                    "a second sync with nothing changed allocates nothing");
                Assert.That(view.KeyRunsForTest(15), Is.EqualTo(before), "and leaves the badges where they were");
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void BadgesSitOnTheBaselineAtThreeFontSizesAndFollowTheLinesTheyBreakInto()
        {
            GameObject host = null;
            try
            {
                // narrow: the window may take a share of 700 points, so a tutorial's sentence breaks into lines
                using var panel = new KeyHintTests.HintPanel(700, 400);
                host = new GameObject("Key run wrap test");
                var view = new MessageView(panel.Root, host.AddComponent<Ui>());
                foreach (bool bare in new[] { false, true })
                {
                    view.ShowForTest(Dive, 256, 448, bare: bare);
                    panel.Layout();
                    view.PlaceForTest();
                    panel.Layout();
                    var body = view.BodyLabelForTest(15);
                    foreach (float share in new[] { 0.85f, 1f, 1.25f })
                    {
                        body.style.fontSize = SubtitleScale.BaseBodyFontSize * share;
                        panel.Layout();
                        view.PlaceForTest();
                        panel.Layout();
                        Assert.That(view.RunMetricsForTest(15, out float size, out _, out _, out _, out _, out _),
                            Is.True);
                        Assert.That(size, Is.EqualTo(body.resolvedStyle.fontSize).Within(0.01f), "the size was taken");
                        CheckOnBaseline(view, panel.Root, 1f, bare, "X");
                    }

                    // the same line with words before it, too many for one line: the key ends up on a later line
                    const string long_ = "When you stand by a save sphere, press {0b:32} to open the menu, "
                        + "and save your journey there.";
                    view.ShowForTest(long_, 256, 448, bare: bare);
                    panel.Layout();
                    view.PlaceForTest();
                    panel.Layout();
                    string text = view.BodyLabelForTest(15).text;
                    Assert.That(text, Does.Contain(Run("X")), "the run is whole");
                    int lines = text.Count(c => c == '\n') + 1;
                    Assert.That(lines, Is.GreaterThan(1), "the sentence broke into lines");
                    string[] groups = view.KeyRunsForTest(15).Split(';');
                    Assert.That(groups.Length, Is.EqualTo(1), "one key");
                    int line = int.Parse(groups[0].Split(':')[0], CultureInfo.InvariantCulture);
                    int start = text.IndexOf(Run("X"), StringComparison.Ordinal);
                    int before = text.Substring(0, start).Count(c => c == '\n');
                    Assert.That(line, Is.EqualTo(before), "the badge is on its run's line");
                    Assert.That(line, Is.GreaterThan(0), "not on the first: words come before it");
                    CheckOnBaseline(view, panel.Root, 1f, bare, "X");
                    foreach (string part in text.Split('\n'))
                        Assert.That(part, Does.Not.StartWith(" "), "no line begins with a space");
                }
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void BadgesFollowTheDeviceAndGoWithTheirText()
        {
            GameObject host = null;
            try
            {
                using var panel = new KeyHintTests.HintPanel(1600, 900);
                host = new GameObject("Key run device test");
                var view = new MessageView(panel.Root, host.AddComponent<Ui>());
                view.ShowForTest(Dive, 256, 448);
                panel.Layout();
                view.PlaceForTest();
                Assert.That(Shown(panel.Root), Is.EqualTo(1), "one badge for one key");

                ButtonGlyphs.UseForTest(PromptDevice.PlayStation);
                string cross = Label(0x32), square = Label(0x33), start = Label(0x38);
                Assert.That(cross, Is.EqualTo("×"), "the pad's glyphs, as its buttons are named");
                view.ShowForTest(Dive, 256, 448);
                panel.Layout();
                view.PlaceForTest();
                panel.Layout();
                Assert.That(view.BodyLabelForTest(15).text, Does.Contain("<b>" + cross + "</b>"), "the pad's glyph");
                CheckOnBaseline(view, panel.Root, 1f, false, cross);

                view.ShowForTest("Two keys: {0b:33} and {0b:38}.", 256, 448);
                panel.Layout();
                view.PlaceForTest();
                panel.Layout();
                Assert.That(Shown(panel.Root), Is.EqualTo(2), "a badge for each");
                CheckOnBaseline(view, panel.Root, 1f, false, square, start);

                view.ShowForTest("Tidus", 256, 448);
                panel.Layout();
                Assert.That(Shown(panel.Root), Is.EqualTo(0), "none left when the text names no key");
                Assert.That(view.KeyRunsForTest(15), Is.Null);
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// The owner's nagi05 list (two columns on a line, a pen move between them): five badges, each on its own
        /// line's baseline, in the text's order, the two lines' second columns under one another.
        /// </summary>
        [Test]
        public void TheOwnersTwoColumnListGetsABadgePerKeyOnItsOwnLine()
        {
            GameObject host = null;
            try
            {
                using var panel = new KeyHintTests.HintPanel(1600, 900);
                host = new GameObject("Key run columns test");
                var view = new MessageView(panel.Root, host.AddComponent<Ui>());
                view.ShowForTest(Nagi05, 256, 448);
                panel.Layout();
                view.PlaceForTest();
                panel.Layout();
                Assert.That(view.KeyHintForTest(15, out _, out _), Is.False, "no block: it stays a text");
                var badges = ShownElements(panel.Root);
                Assert.That(badges.Count, Is.EqualTo(5), "a badge for each of the five keys");
                string[] groups = view.KeyRunsForTest(15).Split(';');
                Assert.That(string.Join(",", groups.Select(g => g.Split(':')[0])), Is.EqualTo("0,0,1,1,2"),
                    "each badge on its key's line");
                // in the text's order: along each line
                Assert.That(badges[0].worldBound.xMin, Is.LessThan(badges[1].worldBound.xMin), "line 1");
                Assert.That(badges[2].worldBound.xMin, Is.LessThan(badges[3].worldBound.xMin), "line 2");
                Assert.That(badges[1].worldBound.xMin, Is.EqualTo(badges[3].worldBound.xMin).Within(1f),
                    "the second column lines up");
                Assert.That(badges[0].worldBound.xMin, Is.EqualTo(badges[2].worldBound.xMin).Within(1f));
                // Lato draws the down arrow a little lower than the up arrow: its badge sits lower by that, under a
                // tenth of the line's font size (the screen's y grows downward)
                Assert.That(view.RunMetricsForTest(15, out float size, out _, out _, out _, out _, out _), Is.True);
                Assert.That(badges[1].worldBound.yMax - badges[0].worldBound.yMax, Is.InRange(0f, 0.1f * size),
                    "line 1: the down arrow's badge a little lower");
                // a letter's badge (the third line's) stands a little lower than an arrow's, and still leaves a
                // gap under the second line's: the badges are no taller than the lines leave
                Assert.That(badges[4].worldBound.yMin - badges[2].worldBound.yMax,
                    Is.GreaterThanOrEqualTo(KeyRunText.GapEm * size - 1f), "under the second line's badge");
                Assert.That(badges[2].worldBound.yMax, Is.EqualTo(badges[3].worldBound.yMax).Within(0.5f), "line 2");
                // the second column's badges one line apart (two arrows) leave the same gap
                Assert.That(badges[3].worldBound.yMin - badges[1].worldBound.yMax,
                    Is.GreaterThanOrEqualTo(KeyRunText.GapEm * size - 1f), "the second column's badges leave a gap");
                // the badges take the pitch the label itself lays its lines at: its measure of many lines less
                // one (the box one line is measured in, rounded up to the pixel, is not it), read here as the
                // window reads it
                Assert.That(view.RunMetricsForTest(15, out _, out float lineHeight, out float pitch, out _, out _,
                    out _), Is.True);
                Assert.That(pitch, Is.EqualTo(Advance(view, 9, "")).Within(0.1f), "the label's own line pitch");
                Assert.That(lineHeight, Is.EqualTo(pitch).Within(0.01f), "no pitch tag: the font's natural line");
            }

            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// Lane B403, for the checks: how far apart the label lays its lines that begin with <paramref name="lead"/>
        /// (points), read from <paramref name="lines"/> lines less one, as the window reads its own.
        /// </summary>
        private static float Advance(MessageView view, int lines, string lead)
        {
            var body = view.BodyLabelForTest(15);
            var mode = VisualElement.MeasureMode.Undefined;
            float H(string s) => body.MeasureTextSize(s, 0f, mode, 0f, mode).y;
            return (H(lead + string.Join("\n", Enumerable.Repeat("0", lines))) - H(lead + "0")) / (lines - 1);
        }

        [Test]
        public void ThePromptStylesFlagsAreReadAsFlags()
        {
            // the check's --prompt-bare and --prompt-pitched stand alone on the command line: read as values'
            // names they were never set, and every "bare" and "pitched" still showed a plate at the text's own pitch
            Assert.That(ButtonPromptTest.StyleFor(new[] { "ffxu", "--prompt-line=x", "--prompt-bare" }),
                Is.EqualTo((true, false)), "a flag that stands alone");
            Assert.That(ButtonPromptTest.StyleFor(new[] { "ffxu", "--prompt-pitched", "--ui-scale=1",
                "--prompt-line=x" }), Is.EqualTo((false, true)), "the other one, wherever it stands");
            Assert.That(ButtonPromptTest.StyleFor(new[] { "ffxu", "--prompt-line=x", "--prompt-bare=1" }),
                Is.EqualTo((false, false)), "a value is not the flag");
        }

        /// <summary>
        /// A window laid out at the game's line pitch (a blitzball list's, lane B167): its lines are a pitch tag's
        /// apart, the tag's measure and not the window's rows, and its first line's baseline is the font's natural
        /// ascent still. The owner's list's badges sit on their baselines there, at the Interface scale 85, 100 and
        /// 125%, and the bare line settles (its height is not whole points: the window must not alternate between
        /// two positions for ever).
        /// </summary>
        [TestCase(0.85f), TestCase(1f), TestCase(1.25f)]
        public void APitchedWindowsBadgesFollowItsTagAndKeepTheNaturalAscent(float setting)
        {
            GameObject host = null;
            Vector2Int window = InterfaceScale.WindowForTest;
            Vector2Int? screen = SubtitleScale.ScreenSizeForTest;
            try
            {
                var size = new Vector2Int(1920, 1080);
                InterfaceScale.WindowForTest = size;
                SubtitleScale.ScreenSizeForTest = size;
                FFXU.Runtime.UserSettings.Current.UiScale = setting;
                float panel = InterfaceScale.Current;
                using var hintPanel = new KeyHintTests.HintPanel(1600, 900);
                hintPanel.Window(size, panel);
                host = new GameObject("Key run pitched test");
                var view = new MessageView(hintPanel.Root, host.AddComponent<Ui>());
                view.TestPitched = true;
                foreach (bool bare in new[] { false, true })
                {
                    view.ShowForTest(Nagi05, 256, 448, bare: bare);
                    hintPanel.Layout();
                    view.PlaceForTest();
                    hintPanel.Layout();
                    // and it settles: the bare line is three pitches high, not whole points, and its top must not
                    // alternate between two positions of the text's pixel grid for ever
                    Assert.That(view.BoundsForTest(15, out Rect box, out _), Is.True);
                    hintPanel.Layout();
                    Assert.That(view.BoundsForTest(15, out Rect again, out _), Is.True);
                    Assert.That(again.y, Is.EqualTo(box.y).Within(0.01f), "the window stays where it settled");
                    Assert.That(view.RunMetricsForTest(15, out _, out float natural, out float pitch, out _, out _,
                        out _), Is.True);
                    string tag = view.BodyLabelForTest(15).text;
                    Assert.That(tag, Does.StartWith("<line-height"), "the body's lines go by the pitch tag");
                    tag = tag.Substring(0, tag.IndexOf('>') + 1);
                    Assert.That(pitch, Is.EqualTo(Advance(view, 9, tag)).Within(0.1f),
                        "the badges take the advance the tag lays the lines at");
                    Assert.That(natural, Is.EqualTo(Advance(view, 9, "")).Within(0.1f),
                        "the first line's ascent is read from the font's natural line");
                    Assert.That(pitch, Is.GreaterThan(natural + 1f), "the tag stands the lines further apart");
                    CheckOnBaseline(view, hintPanel.Root, panel, bare, "↑", "↓", "←", "→", Label(0x31));
                    // and the window keeps room for the badges of its last line: the plate ends below them
                    Rect plate = view.PlateForTest(15).worldBound;
                    foreach (VisualElement badge in ShownElements(hintPanel.Root))
                        Assert.That(badge.worldBound.yMax, Is.LessThanOrEqualTo(plate.yMax + panel),
                            "a badge ends inside the window");
                }
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                InterfaceScale.WindowForTest = window;
                SubtitleScale.ScreenSizeForTest = screen;
                FFXU.Runtime.UserSettings.Current.UiScale = 1f;
            }
        }

        /// <summary>
        /// Every shown badge lies on its line the same way: the badges of the text are one height (the room <see
        /// cref="KeyRunText.PadEm"/> says around the ink, as far as the lines leave: a badge on a line stands a
        /// line's pitch below the one before it, a letter's a little lower than an arrow's, and the two keep a gap),
        /// and each has the ink of its glyph in its middle (the font's figures), within a pixel of the screen at
        /// every scale, so a letter's, an arrow's and a pad sign's badge each sit right on the line; and it begins
        /// where its run begins in the text.
        /// </summary>
        private static void CheckOnBaseline(MessageView view, VisualElement root, float scale, bool bare,
            params string[] labels)
        {
            string[] groups = view.KeyRunsForTest(15)?.Split(';');
            Assert.That(groups, Is.Not.Null, "the keys are laid out as runs");
            float box = 0f;
            var badges = ShownElements(root);
            Assert.That(badges.Count, Is.EqualTo(labels.Length));
            Assert.That(view.RunMetricsForTest(15, out float size, out float lineHeight, out float pitch,
                out float shift, out _, out box), Is.True);
            var body = view.BodyLabelForTest(15);
            Assert.That(view.HeavyForTest(15, out _), Is.EqualTo(bare));
            Assert.That(view.RunLayerForTest(15), Is.EqualTo(bare ? 1 : 0),
                "the badges are under the fill in the heavy style, under the text otherwise");
            Assert.That(view.FillWrappedForTest(15, out _), Is.True,
                "and the body and its fill still share one wrapper");
            string text = body.text;
            float ascent = KeyRunText.AscentRatio * lineHeight;
            // the badges of this text: one height over the tallest ink, the room KeyRunText.PadEm says around it
            var font = body.resolvedStyle.unityFontDefinition.fontAsset;
            float stroke = bare ? body.resolvedStyle.unityTextOutlineWidth * 0.5f / size : 0f, tallest = 0f;
            foreach (string label in labels)
            {
                Assert.That(KeyRunText.Ink(font, label, out float inkTop, out float inkBottom), Is.True, label);
                tallest = Mathf.Max(tallest, inkTop - inkBottom);
            }
            // as placed: the room the tallest ink asks, as far as the lines leave (a badge on a line stands a
            // line's pitch below the one before it, a letter's a little lower than an arrow's, and the two keep a gap)
            float boxHeight = box;
            Assert.That(boxHeight, Is.GreaterThan(0f), "the badges were placed");
            float asked = Mathf.Max(16f, KeyRunText.BoxHeightEm(tallest, stroke) * size);
            float pitchEm = pitch / size, stagger = 0f;
            var lines = new int[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                lines[i] = int.Parse(groups[i].Split(':')[0], CultureInfo.InvariantCulture);
                Assert.That(KeyRunText.Ink(font, labels[i], out float top, out float bottom), Is.True, labels[i]);
                for (int j = 0; j < labels.Length; j++)
                    if (lines[j] == lines[i] + 1 && KeyRunText.Ink(font, labels[j], out float tj, out float bj))
                        stagger = Mathf.Max(stagger, (top + bottom - tj - bj) * 0.5f);
            }
            Assert.That(boxHeight, Is.LessThanOrEqualTo(asked + 0.01f), "no taller than the ink's room asks");
            Assert.That(boxHeight, Is.GreaterThanOrEqualTo(
                Mathf.Max(16f, (tallest + 0.04f) * size) - 0.01f), "the tallest ink keeps a little room");
            if (pitchEm > tallest)
                Assert.That(boxHeight + (stagger + KeyRunText.GapEm) * size,
                    Is.GreaterThanOrEqualTo(Mathf.Min(asked, pitchEm * size) - 0.01f),
                    "as tall as the ink's room asks, as far as the lines leave");
            int at = 0;
            for (int i = 0; i < badges.Count; i++)
            {
                Rect b = badges[i].worldBound;
                string run = Run(labels[i]);
                int start = text.IndexOf(run, at, StringComparison.Ordinal);
                Assert.That(start, Is.GreaterThanOrEqualTo(0), "the label's run is in the text");
                at = start + run.Length;
                int line = text.Substring(0, start).Count(c => c == '\n');
                Assert.That(groups[i].Split(':')[0], Is.EqualTo(line.ToString(CultureInfo.InvariantCulture)),
                    "the badge's line");
                float top = body.worldBound.yMin / scale + body.resolvedStyle.paddingTop + shift + line * pitch;
                // within a pixel of the screen, at this scale
                float pixel = 1f / scale;
                Assert.That(KeyRunText.Ink(font, labels[i], out float inkTop, out float inkBottom), Is.True, labels[i]);
                Assert.That((b.yMin + b.yMax) * 0.5f / scale,
                    Is.EqualTo(top + ascent - (inkTop + inkBottom) * 0.5f * size).Within(pixel),
                    "badge " + i + ": the ink is in the middle of the box");
                Assert.That(b.height / scale, Is.EqualTo(boxHeight).Within(pixel),
                    "badge " + i + ": the badges' one height");
                Assert.That(b.height / scale * 0.5f - (inkTop - inkBottom) * 0.5f * size,
                    Is.GreaterThanOrEqualTo(Mathf.Min(KeyRunText.RoomEm(stroke),
                        (pitchEm - stagger - KeyRunText.GapEm) * 0.5f - tallest * 0.5f) * size - pixel),
                    "badge " + i + ": the room around the ink");
                int lineStart = start > 0 ? text.LastIndexOf('\n', start - 1) + 1 : 0;
                // as the label measures them: with a digit after a text that ends in a space (the space counts)
                float probe = body.MeasureTextSize("0", 0f, VisualElement.MeasureMode.Undefined, 0f,
                    VisualElement.MeasureMode.Undefined).x;
                float head = start > lineStart
                    ? body.MeasureTextSize(text.Substring(lineStart, start - lineStart) + "0", 0f,
                        VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x - probe
                    : 0f;
                float width = body.MeasureTextSize(run + "0", 0f, VisualElement.MeasureMode.Undefined, 0f,
                    VisualElement.MeasureMode.Undefined).x - probe;
                float left = body.worldBound.xMin / scale + body.resolvedStyle.paddingLeft + head
                    + (width - b.width / scale) * 0.5f;
                Assert.That(b.xMin / scale, Is.EqualTo(left).Within(pixel), "badge " + i + ": around its run");
                Assert.That(b.width / scale, Is.GreaterThanOrEqualTo(width - pixel), "and wide enough for it");
            }
        }

        private static int Shown(VisualElement root) => ShownElements(root).Count;

        private static List<VisualElement> ShownElements(VisualElement root) =>
            root.Query<VisualElement>(className: "message-key-run")
                .Where(e => e.resolvedStyle.display != DisplayStyle.None).ToList();

        [Test]
        public void WrapBreaksAlineOnlyWhereItMay()
        {
            // a measure that counts every character the reader sees (tags left out) as 10 points
            System.Func<string, float> ten = s => Regex.Replace(s, "<[^>]*>", "").Length * 10f;
            string run = Run("X");
            const string words = "aaaaaaaa bbbbbbbb cccccccc ";
            string rich = words + run + " dddddddd";
            Assert.That(KeyRunText.Wrap(rich, 1000f, ten), Is.SameAs(rich), "nothing to break: the same text");
            Assert.That(KeyRunText.Wrap(rich, 230f, ten),
                Is.EqualTo("aaaaaaaa bbbbbbbb\ncccccccc " + run + " dddddddd"),
                "at its spaces, never through the run");
            // a line that would be too wide with the key on it ends before the key, and the key keeps what follows
            // it when that fits
            Assert.That(KeyRunText.Wrap(rich, 150f, ten),
                Is.EqualTo("aaaaaaaa\nbbbbbbbb\ncccccccc " + run + "\ndddddddd"),
                "the line ends before the key");
            // whatever the width, a run is whole on one line and no line begins with a space
            for (float width = 20f; width <= 400f; width += 7f)
            {
                string wrapped = KeyRunText.Wrap(rich, width, ten);
                foreach (string part in wrapped.Split('\n'))
                {
                    Assert.That(part.Contains(run), Is.EqualTo(part.Contains("<b>")),
                        "a run is never split at " + width);
                    Assert.That(part, Does.Not.StartWith(" "), "no line begins with a space at " + width);
                    Assert.That(part, Does.Not.EndWith(" "), "no line ends with one at " + width);
                }
                Assert.That(wrapped.Count(c => c == '\n'), Is.LessThanOrEqualTo(rich.Length - 1),
                    "and it ends: every break shortens a line at " + width);
            }
            // closing punctuation never begins a line: with no break that fits, the line breaks inside the word
            Assert.That(KeyRunText.Wrap("aaaaaaaaaaaa .bbbbbbbb", 150f, ten), Is.EqualTo("aaaaaaaaaaaa .b\nbbbbbbb"));
            Assert.That(KeyRunText.Wrap("one two three.four five", 110f, ten),
                Is.EqualTo("one two\nthree.four\nfive"), "a full stop inside a word is the word's");
            // between CJK characters, never before a small kana
            string kanji = new string('一', 8);
            Assert.That(KeyRunText.Wrap(kanji, 60f, ten), Is.EqualTo(new string('一', 6) + "\n" + new string('一', 2)));
            string kana = "あぁあぁあぁあぁ";
            Assert.That(KeyRunText.Wrap(kana, 40f, ten), Is.EqualTo("あぁあぁ\nあぁあぁ"));
            // one word wider than the line: the most characters that fit
            Assert.That(KeyRunText.Wrap("aaaaaaaaaaaaaaaaaaaa", 100f, ten), Is.EqualTo("aaaaaaaaaa\naaaaaaaaaa"));
            // a text that is already lines keeps them, without the spaces before each line's end
            Assert.That(KeyRunText.Wrap("aaaa\nbbbb cccc", 85f, ten), Is.EqualTo("aaaa\nbbbb\ncccc"));
            Assert.That(KeyRunText.Wrap("aaaa  \nbbbb  ", 1000f, ten), Is.EqualTo("aaaa\nbbbb"));
            Assert.That(KeyRunText.Wrap("aaaa  ", 1000f, ten), Is.EqualTo("aaaa"), "the last line too");
            Assert.That(KeyRunText.Wrap(null, 100f, ten), Is.Null);
            Assert.That(KeyRunText.Wrap(rich, 0f, ten), Is.SameAs(rich), "no width known: nothing is broken");
        }

        [Test]
        public void BreakBetweenFollowsTheRulesOfALine()
        {
            Assert.That(KeyRunText.BreakBetween('a', KeyRunText.Pad), Is.False, "never before a run's padding");
            Assert.That(KeyRunText.BreakBetween(KeyRunText.Pad, 'a'), Is.False, "nor after it");
            Assert.That(KeyRunText.BreakBetween(Thin, 'a'), Is.False, "nor after the gap of two keys");
            Assert.That(KeyRunText.BreakBetween('a', Thin), Is.False, "nor before it");
            Assert.That(KeyRunText.BreakBetween(' ', KeyRunText.Pad), Is.True, "after a space, before a key");
            Assert.That(KeyRunText.BreakBetween('a', '.'), Is.False, "never before a full stop");
            Assert.That(KeyRunText.BreakBetween('(', 'a'), Is.False, "nor after a bracket");
            Assert.That(KeyRunText.BreakBetween('一', '二'), Is.True, "between kanji");
            Assert.That(KeyRunText.BreakBetween('a', '一'), Is.True, "and beside them");
            Assert.That(KeyRunText.BreakBetween('あ', 'ぁ'), Is.False, "never before a small kana");
            Assert.That(KeyRunText.BreakBetween('-', 'a'), Is.True, "after a dash");
            Assert.That(KeyRunText.BreakBetween('a', '-'), Is.False, "never before one");
        }

        /// <summary>
        /// The badge's figures are the font's: Lato's ascent is the part of its line above the baseline that
        /// <see cref="KeyRunText.AscentRatio"/> says; where a glyph's ink stands is read from the font (<see
        /// cref="KeyRunText.Ink"/>), and the badge around it has the ink in its middle and leaves the room <see
        /// cref="KeyRunText.PadEm"/> says above and below it. Where the font tells not, the box still holds every
        /// glyph the labels use (a heavy line's stroke included, half its width outside the glyph).
        /// </summary>
        [Test]
        public void TheBadgeIsTheGlyphsInkWithRoomAroundIt()
        {
            // a letter, a digit, the arrows, the PlayStation signs, words with and without a descender
            string[] labels =
            {
                "X", "C", "A", "B", "Z", "V", "1", "↑", "↓", "←", "→", "↑↓←→", "×", "○", "□", "Δ", "Options", "PgUp",
                "PgDn", "Enter", "Esc", "Space", "Tab", "Shift", "Backspace", "Arrows", "D-pad",
            };
            foreach (string name in new[] { "Lato-Regular", "Lato-Bold" })
            {
                Font font = Resources.Load<Font>(name);
                Assert.That(font, Is.Not.Null, name);
                // the font as the text engine reads it (sampled at 90): its face's lines, and each glyph's box
                var asset = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(font);
                try
                {
                    Assert.That(asset, Is.Not.Null, name);
                    Assert.That(asset.TryAddCharacters(string.Concat(labels)), Is.True,
                        name + " has every label's characters");
                    var face = asset.faceInfo;
                    Assert.That(KeyRunText.AscentRatio, Is.EqualTo(face.ascentLine / face.lineHeight).Within(0.004f),
                        name + ": the ascent is the font's");
                    float stroke = name == "Lato-Bold"
                        ? SubtitleScale.BaseBodyOutlineWidth * 0.5f / SubtitleScale.BaseBodyFontSize : 0f;
                    float room = KeyRunText.RoomEm(stroke);
                    foreach (string label in labels)
                    {
                        Assert.That(KeyRunText.Ink(asset, label, out float top, out float bottom), Is.True,
                            name + " tells where the ink of " + label + " stands");
                        float height = KeyRunText.BoxHeightEm(top - bottom, stroke);
                        float boxTop = KeyRunText.BoxTopEm(top, bottom, height);
                        Assert.That(boxTop - height * 0.5f - (top + bottom) * 0.5f, Is.EqualTo(0f).Within(0.001f),
                            name + " " + label + ": the ink is in the middle of the box");
                        Assert.That(boxTop - top, Is.GreaterThanOrEqualTo(room - 0.001f),
                            name + " " + label + ": the room above the ink");
                        Assert.That(bottom - (boxTop - height), Is.GreaterThanOrEqualTo(room - 0.001f),
                            name + " " + label + ": and below it");
                        Assert.That(height, Is.GreaterThanOrEqualTo(KeyRunText.LeastHeightEm), name + " " + label);
                        // and where the font tells not: the fixed box still holds it
                        Assert.That(top + stroke, Is.LessThanOrEqualTo(KeyRunText.TopEm),
                            name + " " + label + ": rises past the badge's top");
                        Assert.That(-bottom + stroke, Is.LessThanOrEqualTo(KeyRunText.HeightEm - KeyRunText.TopEm),
                            name + " " + label + ": sinks past its bottom");
                    }
                    // the figures the first stills showed: a letter is the cap height and stands on the baseline, the
                    // up arrow rises above the letters and sinks below the baseline, "Options" descends, the cross
                    // sign is a small sign above the baseline
                    Assert.That(KeyRunText.Ink(asset, "X", out float xTop, out float xBottom), Is.True);
                    TestContext.WriteLine("{0}: X {1:F3}..{2:F3} em", name, xTop, xBottom);
                    Assert.That(xTop, Is.InRange(0.70f, 0.74f), name + ": X is the cap height");
                    Assert.That(xBottom, Is.InRange(-0.02f, 0.005f), name + ": X stands on the baseline");
                    Assert.That(KeyRunText.Ink(asset, "↑", out float upTop, out float upBottom), Is.True);
                    TestContext.WriteLine("{0}: the up arrow {1:F3}..{2:F3} em", name, upTop, upBottom);
                    Assert.That(upTop, Is.GreaterThan(xTop), name + ": the up arrow rises above the letters");
                    Assert.That(upBottom, Is.LessThan(xBottom - 0.03f), name + ": and sinks below the baseline");
                    // the down arrow stands over the line like the up arrow (its foot at the baseline, not under
                    // the next line), a little lower: Lato draws the pair a few hundredths of an em apart
                    Assert.That(KeyRunText.Ink(asset, "↓", out float downTop, out float downBottom), Is.True);
                    TestContext.WriteLine("{0}: the down arrow {1:F3}..{2:F3} em", name, downTop, downBottom);
                    Assert.That(downTop, Is.InRange(upTop - 0.09f, upTop), name + ": under the up arrow's top");
                    Assert.That(downBottom, Is.InRange(upBottom - 0.08f, upBottom + 0.03f),
                        name + ": and near the up arrow's foot");
                    Assert.That(KeyRunText.BoxHeightEm(upTop - upBottom, stroke), Is.LessThanOrEqualTo(1.17f),
                        name + ": an arrow's badge stays inside a line pitch of 1.17 em");
                    Assert.That(KeyRunText.Ink(asset, "←", out float leftTop, out float leftBottom), Is.True);
                    TestContext.WriteLine("{0}: the left arrow {1:F3}..{2:F3} em", name, leftTop, leftBottom);
                    Assert.That(leftTop - leftBottom, Is.LessThan(upTop - upBottom), name + ": a flat arrow is lower");
                    Assert.That(KeyRunText.Ink(asset, "Options", out float optionsTop, out float optionsBottom),
                        Is.True);
                    Assert.That(optionsBottom, Is.LessThan(-0.15f), name + ": the p of Options descends");
                    Assert.That(KeyRunText.Ink(asset, "×", out float crossTop, out float crossBottom), Is.True);
                    TestContext.WriteLine("{0}: the cross sign {1:F3}..{2:F3} em", name, crossTop, crossBottom);
                    Assert.That(crossTop, Is.LessThan(0.6f), name + ": the cross sign is small");
                    Assert.That(crossBottom, Is.GreaterThan(-0.03f), name + ": and stands above the baseline");
                }
                finally
                {
                    TextCoreTestFonts.Destroy(asset);
                }
            }
        }
    }
}
