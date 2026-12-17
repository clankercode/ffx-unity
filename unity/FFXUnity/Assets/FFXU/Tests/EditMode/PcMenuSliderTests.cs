// FFXU (lane B505 slider-control): the shared Settings slider - a click anywhere takes the value, the typed value
// entry (Ctrl+click or a click on the value), Esc cancels, the rows keep their ranges, steps and apply rules.
using System;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class PcMenuSliderTests
    {
        // ---- the shared control: track maths and the pointer ----

        [Test]
        public void APositionOnTheTrackIsWhereTheClickLanded()
        {
            Assert.That(PcMenuSlider.PositionAt(25f, 0f, 100f), Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(PcMenuSlider.PositionAt(75f, 10f, 80f), Is.EqualTo(0.8125f).Within(1e-6f));
            Assert.That(PcMenuSlider.PositionAt(-5f, 0f, 100f), Is.EqualTo(0f).Within(1e-6f), "clamps to the left end");
            Assert.That(PcMenuSlider.PositionAt(200f, 0f, 100f), Is.EqualTo(1f).Within(1e-6f), "clamps to the right end");
            Assert.That(PcMenuSlider.PositionAt(50f, 0f, 0f), Is.EqualTo(0f).Within(1e-6f), "no track: the left end");
        }

        [Test]
        public void AMoveReadsThePointerDeviceOverTheEventUnits()
        {
            Assert.That(PcMenuSlider.ScreenX(100f, 2f, true, 640f), Is.EqualTo(640f).Within(1e-6f),
                "a pointer device's own screen x wins");
            Assert.That(PcMenuSlider.ScreenX(100f, 2f, false, 640f), Is.EqualTo(200f).Within(1e-6f),
                "without a device the event's panel x scales to screen pixels");
        }

        [Test]
        public void AClickOnTheTrackSetsTheValueAndEndsThePress()
        {
            var slider = new PcMenuSlider();
            float dragged = -1f;
            bool released = false;
            slider.Dragged = p => dragged = p;
            slider.Released = () => released = true;
            slider.ClickAt(0.5f);
            Assert.That(slider.Position, Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(dragged, Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(released, Is.True);
            Assert.That(slider.Pressed, Is.False);
        }

        // ---- the value field ----

        [Test]
        public void CtrlClickOpensTheValueFieldInTheValuesPlace()
        {
            var slider = MakeBoundSlider(() => "50%");
            Assert.That(slider.Down(10f, ctrl: true), Is.True, "a Ctrl press opens the entry, not a drag");
            Assert.That(slider.Editing, Is.True);
            Assert.That(slider.EntryTextForTest, Is.EqualTo("50%"), "the field opens with the row's current value");
            Assert.That(slider.EntryForTest.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(slider.EntryForTest.parent, Is.Not.Null, "the field sits in the row");
        }

        [Test]
        public void EnterHandsTheTypedTextToTheRowAndClosesTheField()
        {
            var slider = MakeBoundSlider(() => "50");
            string committed = null;
            slider.CommitEntryText = t => committed = t;
            slider.OpenEntry();
            slider.SetEntryTextForTest("150");
            slider.CommitEntry();
            Assert.That(committed, Is.EqualTo("150"));
            Assert.That(slider.Editing, Is.False);
            Assert.That(slider.EntryForTest.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void EscCancelsAndLeavesTheValue()
        {
            var slider = MakeBoundSlider(() => "50");
            bool committed = false, cancelled = false;
            slider.CommitEntryText = _ => committed = true;
            slider.CancelledEntry = () => cancelled = true;
            slider.OpenEntry();
            slider.SetEntryTextForTest("90");
            slider.CancelEntry();
            Assert.That(committed, Is.False, "Esc never applies");
            Assert.That(cancelled, Is.True);
            Assert.That(slider.Editing, Is.False);
            Assert.That(slider.EntryTextForTest, Is.EqualTo("90"), "the text stays until the row refreshes");
        }

        [Test]
        public void AnEntryClosesItselfBeforeANewDragOrASecondEntry()
        {
            var slider = MakeBoundSlider(() => "50");
            slider.OpenEntry();
            slider.OpenEntry(); // idempotent
            Assert.That(slider.Editing, Is.True);
            slider.CommitEntry();
            Assert.That(slider.Editing, Is.False);
            slider.CommitEntry(); // idempotent when closed
            Assert.That(slider.Editing, Is.False);
        }

        // ---- the audio row's typed level: parse, clamp, snap ----

        [TestCase("50", 0.5f)]
        [TestCase("50%", 0.5f)]
        [TestCase("0.5", 0.5f)]
        [TestCase("33.4", 0.33f)]
        [TestCase("150", 1f)]
        [TestCase("150%", 1f)]
        [TestCase("0", 0f)]
        public void TypedAudioLevelsClampAndSnapToWholePercents(string text, float expected)
        {
            Assert.That(PcMenuAudioRow.ParsePercent(text), Is.EqualTo(expected).Within(1e-6f));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("abc")]
        [TestCase("-5")]
        [TestCase("1e10x")]
        public void TypedAudioTextTheRowCannotParseLeavesTheValue(string text)
        {
            Assert.That(PcMenuAudioRow.ParsePercent(text), Is.Null);
        }

        // ---- the rows in the open Settings panel ----

        private GameObject _host;
        private PauseView _view;

        private OptionsPanel OpenOptions()
        {
            _host = new GameObject("Slider control test");
            var ui = _host.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
            var options = _view.Options;
            options.SuppressSaveForTest = true;
            options.Show(null, null);
            return options;
        }

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose(); _view = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
        }

        private static PcMenuSlider MakeBoundSlider(Func<string> read)
        {
            var slider = new PcMenuSlider();
            var row = new VisualElement();
            var label = new Label();
            row.Add(label);
            slider.ReadEntryText = read;
            slider.BindValueLabel(label);
            return slider;
        }

        [Test]
        public void AClickOnTheMusicTrackSetsThatValueLive()
        {
            float saved = UserSettings.Current.Music;
            try
            {
                UserSettings.Current.Music = 0.1f;
                var options = OpenOptions();
                var row = options.AudioRowForTest("Music");
                Assert.That(row, Is.Not.Null, "the panel builds the Music row");
                Assert.That(row.Slider, Is.Not.Null, "the row is the shared slider");
                row.Slider.ClickAt(0.5f);
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.5f).Within(1e-6f), "audio applies live");
                Assert.That(row.Slider.Position, Is.EqualTo(0.5f).Within(1e-6f));
                Assert.That(row.Slider.Pressed, Is.False, "the click ended the press");
            }
            finally { UserSettings.Current.Music = saved; }
        }

        [Test]
        public void TypedAudioTextClampsUnmutesAndEscCancels()
        {
            float saved = UserSettings.Current.Music;
            bool savedMuted = UserSettings.Current.MuteMusic;
            try
            {
                UserSettings.Current.Music = 0.3f;
                UserSettings.Current.MuteMusic = true;
                var options = OpenOptions();
                var row = options.AudioRowForTest("Music");
                row.Slider.OpenEntry();
                Assert.That(options.EntryEditing, Is.True, "the menu knows an entry is open");
                Assert.That(row.Slider.EntryTextForTest, Is.EqualTo("30"), "the field opens with the kept level");
                row.Slider.SetEntryTextForTest("150");
                options.CommitEntry();
                Assert.That(UserSettings.Current.Music, Is.EqualTo(1f).Within(1e-6f), "150 clamps to the top");
                Assert.That(UserSettings.Current.MuteMusic, Is.False, "a typed level unmutes like a drag");
                row.Slider.OpenEntry();
                row.Slider.SetEntryTextForTest("20");
                options.CommitEntry();
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.2f).Within(1e-6f));
                row.Slider.OpenEntry();
                row.Slider.SetEntryTextForTest("90");
                options.CancelEntry();
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.2f).Within(1e-6f), "Esc leaves the value");
                Assert.That(options.EntryEditing, Is.False);
            }
            finally { UserSettings.Current.Music = saved; UserSettings.Current.MuteMusic = savedMuted; }
        }

        [Test]
        public void TheMenuKeysApplyAndCancelAnOpenEntry()
        {
            float saved = UserSettings.Current.Music;
            try
            {
                UserSettings.Current.Music = 0.4f;
                var options = OpenOptions();
                _view.OptionsPageForTest(); // the entry keys route through the menu's Options page
                _view.SetCategoryForTest(OptionsPanel.AudioPage);
                var row = options.AudioRowForTest("Music"); // after the page switch, so the row is the live one
                row.Slider.OpenEntry();
                row.Slider.SetEntryTextForTest("80");
                _view.HandleOpenInput(new PauseView.MenuKeys { Back = true }); // Backspace must not navigate back
                Assert.That(options.EntryEditing, Is.True, "the entry keeps the keys while it is open");
                _view.HandleOpenInput(new PauseView.MenuKeys { Enter = true });
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.8f).Within(1e-6f));
                Assert.That(options.EntryEditing, Is.False);
                row.Slider.OpenEntry();
                row.Slider.SetEntryTextForTest("10");
                _view.HandleOpenInput(new PauseView.MenuKeys { Escape = true });
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.8f).Within(1e-6f), "Esc cancels");
            }
            finally { UserSettings.Current.Music = saved; }
        }

        [Test]
        public void AnInterfaceScaleClickSnapsAndAppliesOnItsRelease()
        {
            float saved = UserSettings.Current.UiScale;
            try
            {
                UserSettings.Current.UiScale = 1f;
                var options = OpenOptions();
                var row = options.ScaleRowForTest;
                float expected = InterfaceScale.SnapPosition(0.75f);
                row.Slider.PressForTest();
                row.Slider.MoveTo(0.75f);
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1f).Within(1e-6f),
                    "a held drag on Interface scale writes nothing yet");
                Assert.That(row.Pending, Is.True, "the stop the drag shows is not applied yet");
                row.Slider.Release();
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(expected).Within(1e-4f),
                    "the release applies once");
                Assert.That(row.Position, Is.EqualTo(InterfaceScale.ToPosition(expected)).Within(1e-6f));
            }
            finally { UserSettings.Current.UiScale = saved; }
        }

        [Test]
        public void InterfaceScaleEntryAppliesOnceAndEscLeavesIt()
        {
            float saved = UserSettings.Current.UiScale;
            try
            {
                UserSettings.Current.UiScale = 1f;
                var options = OpenOptions();
                var row = options.ScaleRowForTest;
                row.Slider.OpenEntry();
                row.Slider.SetEntryTextForTest("130");
                row.Slider.CommitEntry();
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1.3f).Within(1e-4f),
                    "Enter applies the typed percent once");
                row.Slider.OpenEntry();
                row.Slider.SetEntryTextForTest("40");
                row.Slider.CancelEntry();
                Assert.That(UserSettings.Current.UiScale, Is.EqualTo(1.3f).Within(1e-4f), "Esc leaves the value");
            }
            finally { UserSettings.Current.UiScale = saved; }
        }

        [Test]
        public void SubtitleSizeEntrySnapsToAStopLive()
        {
            float saved = UserSettings.Current.SubtitleScale;
            try
            {
                UserSettings.Current.SubtitleScale = 1f;
                var options = OpenOptions();
                var row = options.SubtitleScaleRowForTest;
                row.Slider.OpenEntry();
                row.Slider.SetEntryTextForTest("150");
                row.Slider.CommitEntry();
                Assert.That(UserSettings.Current.SubtitleScale, Is.EqualTo(1.5f).Within(1e-6f),
                    "150% is a stop and applies live");
                Assert.That(row.ValueText, Is.EqualTo("150%"));
            }
            finally { UserSettings.Current.SubtitleScale = saved; }
        }

        [Test]
        public void KeysStillStepTheRows()
        {
            float saved = UserSettings.Current.Music;
            try
            {
                UserSettings.Current.Music = 0.4f;
                var options = OpenOptions();
                options.StepRowForTest(OptionsPanel.AudioPage, "Music", 1);
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.45f).Within(1e-6f), "Left/Right keeps the 5% step");
                options.StepRowForTest(OptionsPanel.AudioPage, "Music", -1);
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.4f).Within(1e-6f));
            }
            finally { UserSettings.Current.Music = saved; }
        }

        // ---- review of lane B505 ----

        [Test]
        public void OnlyOneValueFieldIsOpenAtATime()
        {
            var a = MakeBoundSlider(() => "10");
            var b = MakeBoundSlider(() => "20");
            bool aCancelled = false;
            a.CancelledEntry = () => aCancelled = true;
            a.OpenEntry();
            b.OpenEntry();
            Assert.That(a.Editing, Is.False, "opening a second field closes the first");
            Assert.That(aCancelled, Is.True, "the first field's row refreshes its label");
            Assert.That(b.Editing, Is.True);
            b.CancelEntry();
        }

        [Test]
        public void APressOnAnotherSliderClosesAnOpenField()
        {
            var a = MakeBoundSlider(() => "10");
            var b = MakeBoundSlider(() => "20");
            a.OpenEntry();
            b.Down(10f, ctrl: false);
            Assert.That(a.Editing, Is.False, "a press elsewhere cancels the open field");
        }

        [Test]
        public void EnterAppliesTheFieldBeingTypedInNotAnOlderOne()
        {
            float savedMusic = UserSettings.Current.Music, savedVoice = UserSettings.Current.Voice;
            try
            {
                UserSettings.Current.Music = 0.4f;
                UserSettings.Current.Voice = 0.4f;
                var options = OpenOptions();
                var music = options.AudioRowForTest("Music");
                var voice = options.AudioRowForTest("Voice");
                music.Slider.OpenEntry();
                music.Slider.SetEntryTextForTest("90");
                voice.Slider.OpenEntry(); // a click on Voice's value while Music's field is open
                voice.Slider.SetEntryTextForTest("70");
                options.CommitEntry();
                Assert.That(UserSettings.Current.Voice, Is.EqualTo(0.7f).Within(1e-6f), "Enter applies Voice's field");
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.4f).Within(1e-6f), "Music's abandoned text is not applied");
                Assert.That(options.EntryEditing, Is.False);
            }
            finally { UserSettings.Current.Music = savedMusic; UserSettings.Current.Voice = savedVoice; }
        }

        [Test]
        public void SpaceOrCWhileTypingDoesNotApplyTheField()
        {
            float saved = UserSettings.Current.Music;
            try
            {
                UserSettings.Current.Music = 0.4f;
                var options = OpenOptions();
                _view.OptionsPageForTest();
                _view.SetCategoryForTest(OptionsPanel.AudioPage);
                var row = options.AudioRowForTest("Music");
                row.Slider.OpenEntry();
                row.Slider.SetEntryTextForTest("8");
                // Space and C are the menu's Confirm, but in a text field they are typed characters
                _view.HandleOpenInput(new PauseView.MenuKeys { Confirm = true });
                Assert.That(options.EntryEditing, Is.True, "a typed Space or C leaves the field open");
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.4f).Within(1e-6f), "nothing applies mid-typing");
                _view.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, Pad = 4096 });
                Assert.That(options.EntryEditing, Is.False, "the pad's South still applies");
                Assert.That(UserSettings.Current.Music, Is.EqualTo(0.08f).Within(1e-6f));
            }
            finally { UserSettings.Current.Music = saved; }
        }
    }
}
