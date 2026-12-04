using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests
{
    public sealed class GameUiTests
    {
        [SetUp]
        public void ForgetLoggedCodes() => MessageView.ResetUnknownLogForTest();

        [Test]
        public void DialogueStripsControlCodesWithoutLosingExpandedNames()
        {
            var view = MessageView.Layout("{COLOR}Received Potion!\n Save\n Leave{END}", 2, 1);
            Assert.That(view.Body, Is.EqualTo("Received Potion!"));
            Assert.That(view.Options, Is.EqualTo(new[] { "Save", "Leave" }));
            Assert.That(view.Cursor, Is.EqualTo(1));
        }

        [Test]
        public void DialogueUsesChoiceMarkersAndClosesColorAtRowBoundaries()
        {
            var view = MessageView.Layout("{0a:32}Prompt{10:30}Yes{10:31}No{0a:31}", 2, 1);
            Assert.That(view.Body, Does.Match("^<color=#[0-9a-fA-F]{6}>Prompt</color>$"));
            Assert.That(view.Options, Has.Length.EqualTo(2));
            Assert.That(view.Options[0], Does.EndWith("Yes</color>"));
            Assert.That(view.Options[1], Does.EndWith("No</color>"));
            Assert.That(view.Cursor, Is.EqualTo(1));
        }

        [Test]
        public void LiteralBracesSurviveAndUnknownCodesAreReportedOnce()
        {
            LogAssert.Expect(LogType.Warning, "FFXU: unhandled game text code {raw:fe}");
            const string decoded = "{{literal}} {raw:fe}text{raw:fe}";
            Assert.That(MessageView.Clean(decoded), Is.EqualTo("{literal} text"));
            Assert.That(MessageView.Clean(decoded), Is.EqualTo("{literal} text"));
        }

        [Test]
        public void UnsupportedPenArgumentsAreLoggedOncePerArgument()
        {
            LogAssert.Expect(LogType.Warning, "FFXU: unhandled game text code {07:39}");
            LogAssert.Expect(LogType.Warning, "FFXU: unhandled game text code {07:3b}");
            Assert.That(MessageView.Clean("{07:39}{07:39}{07:3b}Text"), Is.EqualTo("Text"));
        }

        [Test]
        public void UnresolvedMacrosShowAMarkerInDevelopment()
        {
            LogAssert.Expect(LogType.Warning, "FFXU: unhandled game text code {23:fa}");
            Assert.That(MessageView.Clean("A{23:fa}B"), Is.EqualTo("A[23:fa]B"));
        }

        [TestCase(1280, 720)]
        [TestCase(3840, 2160)]
        [TestCase(1440, 900)]
        public void DialogueFitsAtTheBottomRightOfTheViewport(int width, int height)
        {
            var at = MessageView.Anchor(new Vector2(width, height), new Vector2(400, 120), 512, 448);
            Assert.That(at.x + 400, Is.LessThan(width));
            Assert.That(at.y + 120, Is.LessThan(height));
            Assert.That(at.y, Is.GreaterThan(height * 0.7f));
        }

        [Test]
        public void PointerNeverConfirmsUntilTheGameCursorArrives()
        {
            var action = new CursorIntent();
            action.Set(2, true);
            Assert.That(action.Next(0), Is.EqualTo(0xd0));
            Assert.That(action.Next(1), Is.EqualTo(0xd0));
            Assert.That(action.Next(2), Is.EqualTo(0x1c));
            Assert.That(action.Next(2), Is.Zero);
        }
    }
}
