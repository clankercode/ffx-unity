// FFXU (lane B498, subtitle-speaker-badge): "Subtitle speaker" defaults to Badge, old defaults move once.
using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class SubtitleNameStyleTests
    {
        private string _dir;
        private GameObject _host;
        private PauseView _pause;

        [SetUp]
        public void SetUp() =>
            _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void TearDown()
        {
            _pause?.Dispose(); _pause = null;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Test]
        public void NewSettingsDefaultToBadge()
        {
            Assert.That(MessageView.SubtitleNameStyles[1], Is.EqualTo("Badge"));
            var fresh = new UserSettings();
            Assert.That(fresh.SubtitleNameStyle, Is.EqualTo(1), "new settings start on Badge");
            Assert.That(MessageView.SubtitleNameStyle(fresh.SubtitleNameStyle), Is.EqualTo(1));
        }

        [Test]
        public void OutOfRangeStyleFallsBackToBadge()
        {
            Assert.That(MessageView.SubtitleNameStyle(0), Is.EqualTo(0), "Tinted is still a real choice");
            Assert.That(MessageView.SubtitleNameStyle(1), Is.EqualTo(1));
            Assert.That(MessageView.SubtitleNameStyle(2), Is.EqualTo(2));
            Assert.That(MessageView.SubtitleNameStyle(3), Is.EqualTo(3));
            Assert.That(MessageView.SubtitleNameStyle(-1), Is.EqualTo(1), "out of range falls back to Badge");
            Assert.That(MessageView.SubtitleNameStyle(4), Is.EqualTo(1));
            Assert.That(MessageView.SubtitleNameStyle(99), Is.EqualTo(1));
        }

        [Test]
        public void OldSettingsHoldingTheOldDefaultMoveToBadgeOnce()
        {
            string path = Path.Combine(_dir, "settings.json");
            // A file from before B498 with the old default 0 (Tinted) and no version field gets Badge once.
            File.WriteAllText(path, "{\"UiScale\":1.0,\"SubtitleNameStyle\":0}");
            var moved = UserSettings.Load(_dir);
            Assert.That(moved.SubtitleNameStyle, Is.EqualTo(1), "the old default moves once");
            Assert.That(moved.SubtitleNameStyleVersion, Is.EqualTo(1));

            // The move is saved with the settings and the saved file does not move again.
            moved.Save(_dir);
            string saved = File.ReadAllText(path);
            Assert.That(saved, Does.Contain("\"SubtitleNameStyleVersion\": 1"));
            Assert.That(UserSettings.Load(_dir).SubtitleNameStyle, Is.EqualTo(1));

            // Tinted picked after the move is the player's: it survives save and load (the file says version 1).
            var again = UserSettings.Load(_dir);
            again.SubtitleNameStyle = 0;
            again.Save(_dir);
            Assert.That(UserSettings.Load(_dir).SubtitleNameStyle, Is.EqualTo(0), "Tinted chosen again stays");
            UserSettings.Load(_dir).Save(_dir);
            Assert.That(UserSettings.Load(_dir).SubtitleNameStyle, Is.EqualTo(0), "and stays through the next save");

            // A file the current build writes at Tinted (version 1) is never moved.
            File.WriteAllText(path, "{\"SubtitleNameStyle\":0,\"SubtitleNameStyleVersion\":1}");
            Assert.That(UserSettings.Load(_dir).SubtitleNameStyle, Is.EqualTo(0));
        }

        [Test]
        public void OtherSavedStylesStayAndOldFilesWithoutTheFieldGetBadge()
        {
            string path = Path.Combine(_dir, "settings.json");
            // Any other value in an old file was the player's pick and stays.
            foreach (int pick in new[] { 2, 3 })
            {
                File.WriteAllText(path, "{\"SubtitleNameStyle\":" + pick + "}");
                var kept = UserSettings.Load(_dir);
                Assert.That(kept.SubtitleNameStyle, Is.EqualTo(pick), $"pick {pick}");
                Assert.That(kept.SubtitleNameStyleVersion, Is.EqualTo(1));
            }
            // A file from before the setting existed (no field) keeps the new default, Badge.
            File.WriteAllText(path, "{\"UiScale\":1.0}");
            var missing = UserSettings.Load(_dir);
            Assert.That(missing.SubtitleNameStyle, Is.EqualTo(1));
            Assert.That(missing.SubtitleNameStyleVersion, Is.EqualTo(1));
        }

        [Test]
        public void FreshSettingsShowBadgeOnTheSettingsRow()
        {
            UserSettings.ResetForTest();
            Assert.That(Paths.IsTemporary(Paths.Data), Is.True, "the test runs on a temporary data folder");
            Assert.That(UserSettings.Current.SubtitleNameStyle, Is.EqualTo(1));
            _host = new GameObject("Subtitle speaker fresh row test");
            var ui = _host.AddComponent<Ui>();
            _pause = new PauseView(new VisualElement(), ui);
            _pause.OpenForTest();
            var options = _pause.Options;
            options.SuppressSaveForTest = true;
            options.Show(null, null);
            Assert.That(options.TryRowTextForTest(OptionsPanel.InterfacePage, "Subtitle speaker", out string text), Is.True);
            Assert.That(text, Is.EqualTo("Badge"));
        }
    }
}
