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

        [TestCase("Ari\nWe should go.", true, 0, "Ari", "We should go.")]
        [TestCase("Ari\nWe should go.", true, 1, "Ari", "We should go.")]
        [TestCase("Ari\nWe should go.", true, 2, "Ari", "We should go.")]
        [TestCase("Ari\nWe should go.", true, 3, "", "Ari\nWe should go.")]
        [TestCase("Ari\nWe should go.", false, 0, "", "Ari\nWe should go.")]
        [TestCase("Wait!\nWe should go.", true, 0, "", "Wait!\nWe should go.")]
        [TestCase("Ari", true, 0, "", "Ari")]
        public void SubtitleSeparatesOnlyAnExistingSpeaker(string body, bool subtitle, int style, string name, string line)
        {
            var snap = new FFXU.Api.Snapshot();
            snap.Save.Valid = true;
            snap.Save.Members.Add(new FFXU.Api.PartyMember { Name = new byte[] { 1 } });
            var text = new UiText { DecodeOverrideForTest = (_, _) => "Ari" };
            var split = typeof(MessageView).GetMethod("SubtitleParts",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.That(split, Is.Not.Null, "The subtitle renderer should separate an existing name");
            Assert.That(split!.Invoke(null, new object[] { body, subtitle, style, snap, text }), Is.EqualTo((name, line)));
        }

        [TestCase(null, -1)]
        [TestCase("", -1)]
        [TestCase("badge", 1)]
        [TestCase("Legacy", 3)]
        [TestCase("2", 2)]
        [TestCase("4", -1)]
        [TestCase("Bold", -1)]
        public void SubtitleNameStyleArgumentNamesAStyle(string? value, int style) =>
            Assert.That(MessageView.ParseSubtitleNameStyle(value), Is.EqualTo(style));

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
