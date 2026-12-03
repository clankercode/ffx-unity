using System;
using System.IO;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class PcSettingsTests
    {
        private string _dir;
        [SetUp] public void SetUp() => _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        [TearDown] public void TearDown() => Directory.Delete(_dir, true);

        [Test]
        public void MigratesLegacyIndicesOnceWithoutChangingTheirMeaning()
        {
            var legacy = Path.Combine(_dir, "ui-settings.json");
            File.WriteAllText(legacy, "{\"Cap\":5,\"Speed\":2,\"Glow\":false,\"SkipIntro\":true}");
            var first = UserSettings.Load(_dir, false);
            Assert.That(first.FrameLimit, Is.EqualTo(160));
            Assert.That(first.Speed, Is.EqualTo(2));
            Assert.That(first.Glow, Is.False);
            Assert.That(first.SkipIntro, Is.True);
            Assert.That(File.Exists(Path.Combine(_dir, "settings.json")), Is.True);
            File.WriteAllText(legacy, "{\"Cap\":0}");
            Assert.That(UserSettings.Load(_dir, false).FrameLimit, Is.EqualTo(160));
        }

        [Test]
        public void ClampsSerializedValuesAndPreservesDefaultsForMissingFields()
        {
            File.WriteAllText(Path.Combine(_dir, "settings.json"),
                "{\"Master\":-2,\"RenderScale\":10,\"FrameLimit\":133,\"TextLanguage\":\"unknown\"}");
            var settings = UserSettings.Load(_dir, true);
            Assert.That(settings.Master, Is.Zero);
            Assert.That(settings.RenderScale, Is.EqualTo(1));
            Assert.That(settings.FrameLimit, Is.EqualTo(160));
            Assert.That(settings.TextLanguage, Is.Empty);
            Assert.That(settings.SkipIntro, Is.True);
        }

        [Test]
        public void RunOverridesNeverReplaceSavedPreferences()
        {
            var settings = UserSettings.Load(_dir, false);
            settings.Speed = 2;
            settings.TextLanguage = "en";
            var run = settings.WithOverrides(name => name == "speed" ? "0.5" : name == "language" ? "jp" : null, _ => false);
            settings.Save(_dir);
            Assert.That(run.Speed, Is.EqualTo(0.5));
            Assert.That(run.TextLanguage, Is.EqualTo("jp"));
            var loaded = UserSettings.Load(_dir, false);
            Assert.That(loaded.Speed, Is.EqualTo(2));
            Assert.That(loaded.TextLanguage, Is.EqualTo("en"));
        }
    }
}
