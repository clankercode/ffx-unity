// FFXU (lane B376, blitz-tech-colours): the game's text colours on the blitz lists. The game marks a technique the
// marking player can still learn by wrapping its line in {0a:b1} (bltz0200's Set Mark list, messages 102-133), and
// its own help says "Players can only learn Techs highlighted in blue."
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class BlitzTechColoursTests
    {
        // bltz0200's Set Mark list: the hovered opponent's five techniques, one per line (message 102 none learnable,
        // 103 and 104 the first and the second, 133 all five; the technique names stand in for the game's variables)
        private const string None = "{09:30}\nGrip Gloves\nAnti-Wither\nSpin Ball\nInvisible Shot\nDrain Shot";
        private const string First = "{09:30}\n{0a:b1}Grip Gloves{0a:41}\nAnti-Wither\nSpin Ball\nInvisible Shot\nDrain Shot";
        private const string Second = "{09:30}\nGrip Gloves\n{0a:b1}Anti-Wither{0a:41}\nSpin Ball\nInvisible Shot\nDrain Shot";
        private const string All = "{09:30}\n{0a:b1}Grip Gloves{0a:41}\n{0a:b1}Anti-Wither{0a:41}\n{0a:b1}Spin Ball{0a:41}"
            + "\n{0a:b1}Invisible Shot{0a:41}\n{0a:b1}Drain Shot{0a:41}";
        // The game draws the white face of a highlighted line over a cyan echo (pen nibble 7); flat text takes the
        // middle of the two
        private const string Highlight = "<color=#9cf6fb>";

        [Test]
        public void ALearnableTechniqueIsDrawnInTheGamesBlueAndTheOthersStayPlain()
        {
            // the window's own flags (12290) give more rows than the text marks: the list is drawn as its body
            var view = FFXU.Runtime.UI.MessageView.Layout(First, 48, 0);
            Assert.That(view.Body, Is.EqualTo(Highlight + "Grip Gloves</color>\nAnti-Wither\nSpin Ball\nInvisible Shot\nDrain Shot"));
            Assert.That(FFXU.Runtime.UI.MessageView.Layout(Second, 48, 0).Body,
                Is.EqualTo("Grip Gloves\n" + Highlight + "Anti-Wither</color>\nSpin Ball\nInvisible Shot\nDrain Shot"));
            Assert.That(FFXU.Runtime.UI.MessageView.Clean(First), Is.EqualTo("Grip Gloves\nAnti-Wither\nSpin Ball\nInvisible Shot\nDrain Shot"),
                "plain text never carries a tag");
        }

        [Test]
        public void AKnownOrAnUnlearnableTechniqueIsPlainLikeTheGame()
        {
            // a technique the player knows, or one that is nobody's key technique, is listed in the default colour
            string body = FFXU.Runtime.UI.MessageView.Layout(None, 48, 0).Body;
            Assert.That(body, Is.EqualTo("Grip Gloves\nAnti-Wither\nSpin Ball\nInvisible Shot\nDrain Shot"), "no code, no colour");
            Assert.That(body, Does.Not.Contain("<color="));
        }

        [Test]
        public void EveryLearnableTechniqueOfAListIsBlue()
        {
            string body = FFXU.Runtime.UI.MessageView.Layout(All, 48, 0).Body;
            Assert.That(Count(body, Highlight), Is.EqualTo(5), "all five lines: " + body);
            Assert.That(Count(body, "</color>"), Is.EqualTo(5));
            Assert.That(FFXU.Runtime.UI.MessageView.Rich(All), Is.EqualTo(Highlight + "Grip Gloves</color>\n" + Highlight
                + "Anti-Wither</color>\n" + Highlight + "Spin Ball</color>\n" + Highlight + "Invisible Shot</color>\n"
                + Highlight + "Drain Shot</color>"));
        }

        [Test]
        public void TheHighlightLastsToThePutBackCodeAndOverALineBreakLikeTheGamesPen()
        {
            // the game's pen keeps its colour until a code changes it; {0a:41} puts both nibbles back. FFXU closes and
            // reopens the tag at each line end (a mark must never run past its line), so the second line is its own span
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:b1}A\nB{0a:41}C", 0, -1).Body,
                Is.EqualTo(Highlight + "A</color>\n" + Highlight + "B</color>C"));
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:b1}Key Techniques{0a:41}: x", 0, -1).Body,
                Is.EqualTo(Highlight + "Key Techniques</color>: x"), "the Team Data heading (message 32)");
        }

        [TestCase(0x41, "A")]                 // the put-back code: white face, no echo
        [TestCase(0x42, "<color=#8c8c8c>A</color>")] // grey: the game's dimmed names (placed players, a list's head)
        [TestCase(0x43, "<color=#ffd800>A</color>")] // yellow: every heading ("Action Commands", "Set Mark")
        [TestCase(0x52, "<color=#8c8c8c>A</color>")] // grey face with a grey echo ("Tournament", a choice not open)
        [TestCase(0x88, "<color=#39ecf7>A</color>")] // the game's "blue": the selected Pass or Shoot
        [TestCase(0x94, "<color=#ff4324>A</color>")] // the game's "red": the opposing team's side
        [TestCase(0x97, "<color=#ff8be0>A</color>")] // pink: an Al Bhed letter the player knows
        [TestCase(0xa1, "A")]                 // white face with a pink echo: untranslated Al Bhed stays white
        public void TheGamesColourCodesTakeTheGamesColours(int code, string drawn)
        {
            // The eight codes the game's English event and battle texts use (a census of the archive), each in the
            // colour FFX.exe tints its pen nibble with
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:" + code.ToString("x2") + "}A", 0, -1).Body, Is.EqualTo(drawn));
        }

        [Test]
        public void ACodesNibblesChangeThePenTheWayTheGamesDoes()
        {
            // TOSetDrawInfo: a low nibble l != 0 puts l - 1 in the face nibble, a high nibble from 4 puts the high nibble
            // of (n & 0xf0) - 0x40 in the echo nibble; a zero low nibble or a high nibble below 4 leaves that nibble
            // as it was
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:43}A{0a:01}B", 0, -1).Body,
                Is.EqualTo("<color=#ffd800>A</color>B"), "a low nibble of 1 puts the face back to white; a high nibble of 0 keeps the echo");
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:b1}A{0a:03}B{0a:01}C{0a:41}D", 0, -1).Body,
                Is.EqualTo(Highlight + "A</color><color=#ffd800>B</color>" + Highlight + "C</color>D"),
                "the echo stays under a yellow face (drawn yellow) and shows again when the face is put back to white");
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:b1}A{0a:40}B", 0, -1).Body, Is.EqualTo(Highlight + "A</color>B"),
                "a high nibble of 4 puts the echo back; a zero low nibble keeps the face");
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:92}A", 0, -1).Body, Is.EqualTo("<color=#8c8c8c>A</color>"),
                "an echo behind a coloured face leaves the face its colour");
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:b3}A", 0, -1).Body, Is.EqualTo("<color=#ffd800>A</color>"),
                "the cyan echo behind a yellow face stays yellow");
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:b5}A{0a:41}B", 0, -1).Body, Is.EqualTo(Highlight + "A</color>B"),
                "face 4 is the game's white again (entry 4 of its table equals entry 0)");
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("{0a:81}A{0a:91}B", 0, -1).Body, Is.EqualTo("AB"),
                "a white or a dark echo behind a white face is the game's plain text");
        }

        [Test]
        public void TheSelectedActionCommandIsBlueAndTheOthersPlain()
        {
            // bltz0000's action commands (message 19): with the cursor on Pass, "the commands are highlighted blue"
            const string text = "{0a:43}Action Commands{0a:41}\n{10:30}{0a:88}Pass{07:53}12 HP\n{10:31}{0a:41}Shoot{07:53}10 HP";
            var view = FFXU.Runtime.UI.MessageView.Layout(text, 2, 0);
            Assert.That(view.Options[0], Does.StartWith("<color=#39ecf7>Pass"), view.Options[0]);
            Assert.That(view.Options[1], Does.Not.Contain("<color="), "the row the cursor is not on: " + view.Options[1]);
        }

        [Test]
        public void ADrawnWindowReportsTheColourOfEachOfItsLines()
        {
            // the blitz menu tour's log (--blitz-menus, lane B376) reads what the window was laid out with
            UnityEngine.GameObject host = null;
            FFXU.Runtime.UI.MessageView view = null;
            try
            {
                host = new UnityEngine.GameObject("Blitz tech colours test");
                var ui = host.AddComponent<FFXU.Runtime.UI.Ui>();
                view = new FFXU.Runtime.UI.MessageView(new UnityEngine.UIElements.VisualElement(), ui);
                view.ShowForTest("{0a:b1}Grip Gloves{0a:41}\nAnti-Wither", 256, 448);
                Assert.That(view.ColoursForTest(15), Is.EqualTo(" [-|#9cf6fb|Grip Gloves]"), "the coloured lines only");
                Assert.That(view.ColoursForTest(15, all: true),
                    Is.EqualTo(" [-|#9cf6fb|Grip Gloves] [-|-|Anti-Wither]"), "every line with its colour");
                view.ShowForTest("Grip Gloves", 256, 448);
                Assert.That(view.ColoursForTest(15), Is.EqualTo("none"), "no colour of its own");
                Assert.That(view.ColoursForTest(0), Is.EqualTo("no"), "a window that is not drawn");
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static int Count(string text, string part)
        {
            int n = 0;
            for (int at = text.IndexOf(part, System.StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(part, at + part.Length, System.StringComparison.Ordinal)) n++;
            return n;
        }
    }
}
