// FFXU (lane B453, esc-menu-shell): the window shell's parts on their own: key badges as text and the crumbs' links.
#nullable enable
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class EscShellTests
    {
        [Test]
        public void KeyBadgesReadAsTheOldTextLineAndWordsOnlyHintsHaveNoBrackets()
        {
            var hints = new[]
            {
                new KeyHint(KeyBadgeRow.Esc, "Back"), new KeyHint(KeyBadgeRow.UpDown, "Select"),
                new KeyHint("", "Blank uses default"),
            };
            Assert.That(KeyBadgeRow.Format(hints), Is.EqualTo("[Esc] Back    [↑↓] Select    Blank uses default"));
            Assert.That(KeyBadgeRow.Format(null), Is.Empty);
            Assert.That(KeyBadgeRow.PadEast(false), Is.EqualTo("B"));
            Assert.That(KeyBadgeRow.PadEast(true), Is.EqualTo("○"));
            Assert.That(KeyBadgeRow.PadStart(false), Is.EqualTo("Menu"));
            Assert.That(KeyBadgeRow.PadStart(true), Is.EqualTo("Options"));
        }

        [Test]
        public void ABadgeRowShowsOnlyItsHintsAndOnlyActionsTakeClicks()
        {
            var parent = new VisualElement();
            var row = new KeyBadgeRow(parent, "test-keys", 4);
            int backs = 0;
            row.Show(new[] { new KeyHint(KeyBadgeRow.Esc, "Back", () => backs++), new KeyHint(KeyBadgeRow.UpDown, "Select") });
            Assert.That(row.Count, Is.EqualTo(2));
            Assert.That(row.Text, Is.EqualTo("[Esc] Back    [↑↓] Select"));
            Assert.That(row.Item(2).style.display.value, Is.EqualTo(DisplayStyle.None), "unused badges are hidden");
            Assert.That(row.ClickForTest(0), Is.True);
            Assert.That(backs, Is.EqualTo(1));
            Assert.That(row.ClickForTest(1), Is.False, "a hint without an action is not a button");
            Assert.That(row.Item(1).pickingMode, Is.EqualTo(PickingMode.Ignore));
            Assert.That(row.ClickForTest(3), Is.False);
        }

        [Test]
        public void CrumbsLinkOnlyTheLevelsAboveThePage()
        {
            var crumbs = new VisualElement();
            var buttons = new VisualElement();
            var shell = new ShellHeader(crumbs, buttons);
            int clicked = -1, closes = 0;
            shell.CrumbClicked = i => clicked = i;
            shell.Close = () => closes++;
            shell.Crumbs(2, ShellHeader.Home, "Settings", "Display");
            Assert.That(shell.Text, Is.EqualTo("FFX Unity › Settings › Display"));
            Assert.That(shell.CrumbCount, Is.EqualTo(3));
            Assert.That(shell.Crumb(1).ClassListContains("shell-crumb-link"), Is.True);
            Assert.That(shell.Crumb(2).ClassListContains("shell-crumb-link"), Is.False);
            Assert.That(shell.Crumb(2).ClassListContains("shell-crumb-current"), Is.True);
            Assert.That(shell.ClickCrumbForTest(2), Is.False);
            Assert.That(shell.ClickCrumbForTest(1), Is.True);
            Assert.That(clicked, Is.EqualTo(1));
            shell.Crumbs(0, ShellHeader.Home);
            Assert.That(shell.Text, Is.EqualTo("FFX Unity"));
            Assert.That(shell.Crumb(1).style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(shell.CloseButton.focusable, Is.False, "the shell's buttons never take Tab's focus");
            Assert.That(shell.CloseButton.text, Is.EqualTo("×"));
        }
    }
}
