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
            Assert.That(split!.Invoke(null, new object[] { body, subtitle, style, snap, text, false }),
                Is.EqualTo((name, line)));
        }

        // Lane B274: who speaks a subtitle is the core's mark on the first line (the game named a speaker there by a
        // name macro or a name of its dictionaries), whoever it is: not only a saved party member. Synthetic names.
        private static (string, string) Split(string decoded, int style = 0, bool validSave = true)
        {
            var snap = new FFXU.Api.Snapshot();
            snap.Save.Valid = validSave;
            if (validSave) snap.Save.Members.Add(new FFXU.Api.PartyMember { Name = new byte[] { 1 } });
            var text = new UiText { DecodeOverrideForTest = (_, _) => "Ari" };
            // what Render does: the mark is seen on the decoded text, then Layout strips its code
            bool marked = MessageView.HasSpeakerMark(decoded);
            string body = MessageView.Layout(decoded, 0, -1).Body;
            return MessageView.SubtitleParts(body, true, style, snap, text, marked);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void AMarkedSpeakerWhoIsNotInThePartyIsSplit(int style) =>
            Assert.That(Split("Zorvo{08:53}\nWe should go.", style), Is.EqualTo(("Zorvo", "We should go.")));

        [Test]
        public void AMarkedSpeakerIsSplitWithoutASave() =>
            Assert.That(Split("Zorvo{08:53}\nWe should go.", 0, validSave: false), Is.EqualTo(("Zorvo", "We should go.")));

        [Test]
        public void AMarkedSpeakerInItsGameColourIsSplitWithoutTheColour() =>
            Assert.That(Split("{0a:43}Zorvo{0a:41}{08:53}\nWe should go.").Item1, Is.EqualTo("Zorvo"));

        [Test]
        public void TwoMarkedSpeakersAreOneName() =>
            Assert.That(Split("Ari & Zorvo{08:53}\nNow!"), Is.EqualTo(("Ari & Zorvo", "Now!")));

        [Test]
        public void APartyNameIsStillSplitWithAndWithoutTheMark()
        {
            Assert.That(Split("Ari{08:53}\nWe should go."), Is.EqualTo(("Ari", "We should go.")));
            Assert.That(Split("Ari\nWe should go."), Is.EqualTo(("Ari", "We should go.")));
        }

        [TestCase("Wait!\nWe should go.")]
        [TestCase("Zorvo\nWe should go.")]
        [TestCase("Scout Level: 1\nWe should go.")]
        public void AnUnmarkedFirstLineThatIsNoPartyNameIsNeverSplit(string decoded) =>
            Assert.That(Split(decoded), Is.EqualTo(("", decoded)));

        [Test]
        public void AMarkOnALaterLineSplitsNothing()
        {
            Assert.That(MessageView.HasSpeakerMark("Wait!\nZorvo{08:53}\nGo."), Is.False);
            Assert.That(Split("Wait!\nZorvo{08:53}\nGo.").Item1, Is.EqualTo(""));
        }

        [Test]
        public void AMarkedNameWithNothingSaidIsNotSplit() =>
            Assert.That(Split("Zorvo{08:53}").Item1, Is.EqualTo(""));

        [Test]
        public void AChoiceKeepsItsPromptAndRows()
        {
            var view = MessageView.Layout("Zorvo{08:53}\nWhich?{10:30}Yes{10:31}No", 2, 0);
            Assert.That(view.Options, Is.EqualTo(new[] { "Yes", "No" }));
            Assert.That(Split("Zorvo{08:53}\nWhich?"), Is.EqualTo(("Zorvo", "Which?")));
            Assert.That(Split("{10:30}Yes\n{10:31}No").Item1, Is.EqualTo(""));
        }

        [TestCase("\u30be\u30eb\u30f4\u30a9", "\u884c\u3053\u3046\u3002")] // Japanese (katakana, kanji)
        [TestCase("\uc870\ub974\ubcf4", "\uac00\uc790.")] // Korean
        [TestCase("\u4f50\u5c14\u6c83", "\u8d70\u5427\u3002")] // Chinese
        [TestCase("Z\u00f6rv\u00f8", "\u00a1Vamos!")] // Latin with marks
        public void AMarkedSpeakerSplitsInEveryScript(string name, string said) =>
            Assert.That(Split(name + "{08:53}\n" + said), Is.EqualTo((name, said)));

        [Test]
        public void CutsceneSubtitlesOnNonZeroWindowsAreSpeakerEligibleAndNotBorderlessLabels()
        {
            var centred = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 1, Anchor = 4, State = 2 };
            var corner = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 1, Anchor = 0, State = 2 };
            var boxed = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 0, Anchor = 4, State = 2 };
            Assert.That(MessageView.IsSpeakerEligible(true, centred, false, -1, 0, false), Is.True);
            Assert.That(MessageView.IsBorderlessLabel(false, 1, centred, 0), Is.False);
            Assert.That(MessageView.IsBorderlessLabel(false, 2, centred, 0), Is.False);
            Assert.That(MessageView.IsBorderlessLabel(false, 1, corner, 0), Is.True);
            Assert.That(MessageView.IsSpeakerEligible(true, boxed, false, -1, 0, false), Is.False);
            Assert.That(MessageView.IsSpeakerEligible(true, centred, false, 0, 0, false), Is.False);
            Assert.That(MessageView.IsSpeakerEligible(true, centred, false, -1, 2, false), Is.False);
        }

        [Test]
        public void BlitzballCentredSubtitlesAreSpeakerEligibleWhileCornerTagsAndPitchedLogsAreNot()
        {
            var centred = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 1, Anchor = 4, State = 2 };
            var corner = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 1, Anchor = 3, State = 2 };
            Assert.That(MessageView.IsSpeakerEligible(true, centred, blitz: true, -1, 0, pitched: false), Is.True);
            Assert.That(MessageView.IsSpeakerEligible(true, corner, blitz: true, -1, 0, pitched: false), Is.False);
            Assert.That(MessageView.IsSpeakerEligible(true, centred, blitz: true, -1, 0, pitched: true), Is.False);
        }

        [Test]
        public void UnmarkedLiveWindowNeverSplitsEvenWhenFirstLineMatchesPartyName()
        {
            var centred = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 1, Anchor = 4, State = 2 };
            var snap = new FFXU.Api.Snapshot();
            snap.Save.Valid = true;
            snap.Save.Members.Add(new FFXU.Api.PartyMember { Name = new byte[] { 1 } });
            var text = new UiText { DecodeOverrideForTest = (_, _) => "Ari" };
            // Live kind 0/1 window omits SPEAKER_MARK: C# must not fall back to B250 party-name text lookup.
            bool unmarkedLive = MessageView.IsSpeakerEligible(
                true, centred, blitz: false, -1, 0, pitched: false, marked: false, liveNative: true);
            Assert.That(unmarkedLive, Is.False);
            Assert.That(MessageView.SubtitleParts("Ari\nA plain kind-0 box.", unmarkedLive, 0, snap, text, false),
                Is.EqualTo(("", "Ari\nA plain kind-0 box.")));
            // Marked live kind 2/3 window still splits.
            bool markedLive = MessageView.IsSpeakerEligible(
                true, centred, blitz: false, -1, 0, pitched: false, marked: true, liveNative: true);
            Assert.That(markedLive, Is.True);
            Assert.That(MessageView.SubtitleParts("Ari\nSpoken line.", markedLive, 0, snap, text, true),
                Is.EqualTo(("Ari", "Spoken line.")));
        }

        [Test]
        public void BlitzballCentredSubtitlesSkipGamePitchWhileEncounterLogAndMenusStayPitched()
        {
            var centred = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 1, Anchor = 4, State = 2 };
            var corner = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 1, Anchor = 0, State = 2 };
            var boxed = new FFXU.Interop.MessageWindowFrame { Known = true, Kind = 0, Anchor = 4, State = 2 };
            // Window 0 centred farewell/announcer subtitle (e.g. bltz0201 / bltz0000) skips game pitch.
            Assert.That(MessageView.IsBlitzCentredSubtitle(0, true, centred, -1, 0, 0, marked: true), Is.True);
            Assert.That(MessageView.IsBlitzCentredSubtitle(0, true, centred, -1, 0, 0, marked: false), Is.True);
            // Window 6 core-marked goal commentary (bltz0000/0005/0006 JP/KR/CH) skips game pitch.
            Assert.That(MessageView.IsBlitzCentredSubtitle(6, true, centred, -1, 0, 0, marked: true), Is.True);
            // Window 6 encounter log (unmarked, empty line 0) and Window 4 PRIZES stay pitched.
            Assert.That(MessageView.IsBlitzCentredSubtitle(6, true, centred, -1, 0, 0, marked: false), Is.False);
            Assert.That(MessageView.IsBlitzCentredSubtitle(4, true, centred, -1, 0, 0, marked: false), Is.False);
            // Corner-anchored menus/tags, boxed windows, and choice menus stay pitched.
            Assert.That(MessageView.IsBlitzCentredSubtitle(0, true, corner, -1, 0, 0, marked: true), Is.False);
            Assert.That(MessageView.IsBlitzCentredSubtitle(0, true, boxed, -1, 0, 0, marked: true), Is.False);
            Assert.That(MessageView.IsBlitzCentredSubtitle(0, true, centred, 0, 2, 2, marked: true), Is.False);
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
