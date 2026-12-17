// FFXU (lane B517, soundtrack-toggle): the Settings › Audio Soundtrack row: value read from the save, greyed with
// its reason when refused, and the change queued the game's way.
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class SoundtrackToggleTests
    {
        private GameObject _host;
        private PauseView _view;
        private OptionsPanel _options;

        [SetUp]
        public void SetUp()
        {
            SoundtrackToggle.ClearForTest();
            SoundtrackToggle.ProbeSetForTest = true;
            _host = new GameObject("soundtrack toggle test");
            var ui = _host.AddComponent<Ui>(); // Awake does not run in EditMode: only the helpers are used
            _view = new PauseView(new VisualElement(), ui);
            _view.OpenForTest();
            _options = _view.Options;
            _options.SuppressSaveForTest = true;
        }

        [TearDown]
        public void TearDown()
        {
            SoundtrackToggle.ClearForTest();
            _view?.Dispose(); _view = null;
            if (_host != null) Object.DestroyImmediate(_host);
        }

        private static SoundtrackToggle.State State(int value, bool available, string reason = "") =>
            new SoundtrackToggle.State { Value = value, Available = available, Reason = reason };

        [Test]
        public void RowReadsTheSavesValueEachTimeThePageOpens()
        {
            SoundtrackToggle.ProbeForTest = State(1, true);
            _options.Show(null, null);
            _options.SetCategory(OptionsPanel.AudioPage);
            Assert.That(_options.TryRowTextForTest(OptionsPanel.AudioPage, "Soundtrack", out string text), Is.True);
            Assert.That(text, Is.EqualTo("Original"));
            Assert.That(_options.TryRowEnabledForTest(OptionsPanel.AudioPage, "Soundtrack", out bool enabled, out bool greyed), Is.True);
            Assert.That((enabled, greyed), Is.EqualTo((true, false)));

            // The game's own config menu changed the save value while the settings were closed: the next open reads it.
            SoundtrackToggle.ProbeForTest = State(0, true);
            _options.Show(null, null);
            _options.SetCategory(OptionsPanel.AudioPage);
            Assert.That(_options.TryRowTextForTest(OptionsPanel.AudioPage, "Soundtrack", out text), Is.True);
            Assert.That(text, Is.EqualTo("Arranged"));

            // Returning to the page also reads it again (no reopen needed).
            SoundtrackToggle.ProbeForTest = State(1, true);
            _options.SetCategory(OptionsPanel.DisplayPage);
            _options.SetCategory(OptionsPanel.AudioPage);
            Assert.That(_options.TryRowTextForTest(OptionsPanel.AudioPage, "Soundtrack", out text), Is.True);
            Assert.That(text, Is.EqualTo("Original"));
            Assert.That(SoundtrackToggle.ApplyCallsForTest, Is.EqualTo(0), "reading never applies");
        }

        [Test]
        public void AStepAppliesTheChosenValueThroughTheSwitch()
        {
            SoundtrackToggle.ProbeForTest = State(0, true);
            _options.Show(null, null);
            _options.SetCategory(OptionsPanel.AudioPage);
            _options.StepRowForTest(OptionsPanel.AudioPage, "Soundtrack", 1);
            Assert.That(SoundtrackToggle.AppliedIndexForTest, Is.EqualTo(1), "Original is index 1");
            Assert.That(SoundtrackToggle.ApplyCallsForTest, Is.EqualTo(1));
            Assert.That(_options.TryRowTextForTest(OptionsPanel.AudioPage, "Soundtrack", out string text), Is.True);
            Assert.That(text, Is.EqualTo("Original"));

            _options.StepRowForTest(OptionsPanel.AudioPage, "Soundtrack", 1);
            Assert.That(SoundtrackToggle.AppliedIndexForTest, Is.EqualTo(0), "wraps back to Arranged");
            Assert.That(SoundtrackToggle.ApplyCallsForTest, Is.EqualTo(2));
            Assert.That(_options.TryRowTextForTest(OptionsPanel.AudioPage, "Soundtrack", out text), Is.True);
            Assert.That(text, Is.EqualTo("Arranged"));
        }

        // Lane B517 review: steps made while a switch is running must settle on the LAST choice, not the
        // first queued one. A third step used to be dropped, so 0 -> 1 -> 0 -> 1 settled on 0.
        [Test]
        public void StepsWhileASwitchRunsSettleOnTheLastChoice()
        {
            SoundtrackToggle.ProbeForTest = State(0, true);
            SoundtrackToggle.HoldTicketForTest = true;
            SoundtrackToggle.PendingForTest = true;
            _options.Show(null, null);
            _options.SetCategory(OptionsPanel.AudioPage);

            PcMenuChoiceRow choice = ChoiceRow("Soundtrack");
            Assert.That(choice, Is.Not.Null);
            choice.ClickForTest(1); // Arranged -> Original: ticket held pending
            Assert.That(SoundtrackToggle.ApplyCallsForTest, Is.EqualTo(1));
            choice.ClickForTest(0); // while it runs: queued
            choice.ClickForTest(1); // while it runs: the last choice, must replace the queued one
            Assert.That(SoundtrackToggle.ApplyCallsForTest, Is.EqualTo(1), "no second switch while the first runs");

            SoundtrackToggle.PendingForTest = false; // the game thread answers with 1
            _options.Tick(true, 1.0);
            Assert.That(SoundtrackToggle.ApplyCallsForTest, Is.EqualTo(1),
                "the queued choice equals the answered one, so TickSoundtrack skips the second switch");
            Assert.That(SoundtrackToggle.ProbeForTest.Value, Is.EqualTo(1));
            Assert.That(_options.TryRowTextForTest(OptionsPanel.AudioPage, "Soundtrack", out string text), Is.True);
            Assert.That(text, Is.EqualTo("Original"), "settles on the last choice stepped to");
        }

        private PcMenuChoiceRow ChoiceRow(string name)
        {
            foreach (var c in _options.ChoiceRowsOnPageForTest(OptionsPanel.AudioPage))
                if (c.Name == name) return c;
            return null;
        }

        [Test]
        public void RefusedRowIsGreyedWithTheReasonInItsDescription()
        {
            foreach (string why in new[] { "no game is loaded", "the title screen is showing", "a loading screen is showing", "a movie is playing" })
            {
                SoundtrackToggle.ProbeForTest = State(0, false, why);
                _options.Show(null, null);
                _options.SetCategory(OptionsPanel.AudioPage);
                Assert.That(_options.TryRowEnabledForTest(OptionsPanel.AudioPage, "Soundtrack", out bool enabled, out bool greyed), Is.True);
                Assert.That(enabled, Is.False, why);
                Assert.That(greyed, Is.True, why);
                Assert.That(_options.TryRowDescriptionForTest(OptionsPanel.AudioPage, "Soundtrack", out string description, out Label label), Is.True);
                Assert.That(description, Does.Contain(why), "the reason is in the description");
                Assert.That(description, Does.Contain("save"), "the row says the setting belongs to the save");
                Assert.That(description.Length, Is.LessThanOrEqualTo(120));
                Assert.That(label, Is.Not.Null);
                Assert.That(label.text, Is.EqualTo(description));

                _options.StepRowForTest(OptionsPanel.AudioPage, "Soundtrack", 1);
                Assert.That(SoundtrackToggle.ApplyCallsForTest, Is.EqualTo(0), "a greyed row does nothing");
            }

            // Allowed again: the row goes back to live and its description loses the refusal.
            SoundtrackToggle.ProbeForTest = State(1, true);
            _options.SetCategory(OptionsPanel.DisplayPage);
            _options.SetCategory(OptionsPanel.AudioPage);
            Assert.That(_options.TryRowEnabledForTest(OptionsPanel.AudioPage, "Soundtrack", out bool en, out bool gr), Is.True);
            Assert.That((en, gr), Is.EqualTo((true, false)));
            Assert.That(_options.TryRowDescriptionForTest(OptionsPanel.AudioPage, "Soundtrack", out string desc, out Label lbl), Is.True);
            Assert.That(desc, Does.Not.Contain("Unavailable"));
            Assert.That(desc, Does.Contain("save"));
            Assert.That(desc, Does.Contain("switches the music now"));
            Assert.That(desc.Length, Is.LessThanOrEqualTo(120));
            Assert.That(lbl.text, Is.EqualTo(desc));
        }

        [Test]
        public void DescriptionIsOneLabelUnderTheRowAndNotTheLabel()
        {
            SoundtrackToggle.ProbeForTest = State(0, true);
            _options.Show(null, null);
            _options.SetCategory(OptionsPanel.AudioPage);
            var rows = _options.RowsForTest(OptionsPanel.AudioPage);
            int index = -1;
            for (int i = 0; i < rows.Count; i++) if (rows[i].Name == "Soundtrack") index = i;
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            Assert.That(rows[index].Kind, Is.EqualTo(OptionsPanel.RowKind.Setting));
            Assert.That(string.IsNullOrWhiteSpace(rows[index].Description), Is.False);
            Assert.That(rows[index].Description, Is.Not.EqualTo("Soundtrack"));
            Assert.That(rows[index].Label, Is.Not.Null);
            Assert.That(rows[index].Description, Does.Contain("save"));
            Assert.That(rows[index].Label.text, Is.EqualTo(rows[index].Description));
        }
    }
}
