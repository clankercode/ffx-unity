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
            var first = UserSettings.Load(_dir);
            Assert.That(first.FrameLimit, Is.EqualTo(160));
            Assert.That(first.Speed, Is.EqualTo(2));
            Assert.That(first.Glow, Is.False);
            Assert.That(first.SkipIntro, Is.True);
            Assert.That(File.Exists(Path.Combine(_dir, "settings.json")), Is.True);
            File.WriteAllText(legacy, "{\"Cap\":0}");
            Assert.That(UserSettings.Load(_dir).FrameLimit, Is.EqualTo(160));
        }

        [Test]
        public void ClampsSerializedValuesAndPreservesDefaultsForMissingFields()
        {
            File.WriteAllText(Path.Combine(_dir, "settings.json"),
                "{\"Master\":-2,\"RenderScale\":10,\"FrameLimit\":133,\"TextLanguage\":\"unknown\"}");
            var settings = UserSettings.Load(_dir);
            Assert.That(settings.Master, Is.Zero);
            Assert.That(settings.RenderScale, Is.EqualTo(1));
            Assert.That(settings.FrameLimit, Is.EqualTo(160));
            Assert.That(settings.TextLanguage, Is.Empty);
            Assert.That(settings.SkipIntro, Is.False, "the opening plays unless the player turned it off");
        }

        [Test]
        public void OpeningPlaysByDefaultAndAutomatedRunsSkipIt()
        {
            static Func<string, string> Args(string skip) => name => name == "skip-intro" ? skip : null;
            Func<string, bool> noFlags = _ => false;
            var fresh = UserSettings.Load(_dir);
            Assert.That(fresh.SkipIntro, Is.False, "default: off, in every build");
            Assert.That(fresh.WithOverrides(Args(null), noFlags).SkipIntro, Is.False, "a normal launch plays it");
            // Self-ending runs (self-tests, benches, shots) and developer saves skip it unless told otherwise.
            Assert.That(UserSettings.IsAutomated(new[] { "--selftest-ux" }, 0), Is.True);
            Assert.That(UserSettings.IsAutomated(new[] { "--ux-shots=x" }, 0), Is.True);
            Assert.That(UserSettings.IsAutomated(new[] { "-screen-width", "1920" }, 7), Is.True);
            Assert.That(UserSettings.IsAutomated(new[] { "-screen-width", "1920" }, 0), Is.False);
            Assert.That(fresh.WithOverrides(Args(null), noFlags, automated: true).SkipIntro, Is.True);
            Assert.That(fresh.WithOverrides(Args("off"), noFlags, automated: true).SkipIntro, Is.False, "--skip-intro=off wins");
            Assert.That(fresh.WithOverrides(Args("false"), noFlags, automated: true).SkipIntro, Is.False);
            Assert.That(fresh.WithOverrides(Args("on"), noFlags).SkipIntro, Is.True, "--skip-intro=on");
            Assert.That(fresh.WithOverrides(Args(null), name => name == "skip-opening").SkipIntro, Is.True, "--skip-opening");
            // An explicit saved choice still wins, and a run override is never saved.
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"SkipIntro\":true}");
            var saved = UserSettings.Load(_dir);
            Assert.That(saved.WithOverrides(Args(null), noFlags).SkipIntro, Is.True);
            fresh.WithOverrides(Args(null), noFlags, automated: true);
            Assert.That(fresh.SkipIntro, Is.False);
        }

        [Test]
        public void RunOverridesNeverReplaceSavedPreferences()
        {
            var settings = UserSettings.Load(_dir);
            settings.Speed = 2;
            settings.TextLanguage = "en";
            var run = settings.WithOverrides(name => name == "speed" ? "0.5" : name == "language" ? "jp" : null, _ => false);
            settings.Save(_dir);
            Assert.That(run.Speed, Is.EqualTo(0.5));
            Assert.That(run.TextLanguage, Is.EqualTo("jp"));
            var loaded = UserSettings.Load(_dir);
            Assert.That(loaded.Speed, Is.EqualTo(2));
            Assert.That(loaded.TextLanguage, Is.EqualTo("en"));
        }
    }
}
