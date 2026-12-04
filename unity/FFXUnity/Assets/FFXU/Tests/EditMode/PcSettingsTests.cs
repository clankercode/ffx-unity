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
        public void FrameLimitOffers90AndKeepsItAcrossALoad()
        {
            Assert.That(UserSettings.FrameLimits, Is.EqualTo(new[] { 30, 60, 90, 120, 144, 160, 240, -1 }),
                "the Settings page steps through these in order (the owner asked for 90, build 017)");
            File.WriteAllText(Path.Combine(_dir, "settings.json"), "{\"FrameLimit\":90}");
            Assert.That(UserSettings.Load(_dir).FrameLimit, Is.EqualTo(90));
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
        public void SpeedHotkeysStepThroughTheListAndStopAtTheEnds()
        {
            Assert.That(UserSettings.Speeds, Is.EqualTo(new[] { 0.25, 0.5, 1, 1.5, 2, 4, 8 }));
            Assert.That(UserSettings.SpeedNotices.Length, Is.EqualTo(UserSettings.Speeds.Length));
            Assert.That(UserSettings.SpeedNotices[UserSettings.SpeedIndex(1.5)], Is.EqualTo("Game speed ×1.5"));
            double Step(double from, int direction) => UserSettings.Speeds[UserSettings.StepSpeed(from, direction)];
            Assert.That(Step(1, 1), Is.EqualTo(1.5), "x1.5 sits between x1 and x2");
            Assert.That(Step(1.5, 1), Is.EqualTo(2));
            Assert.That(Step(2, -1), Is.EqualTo(1.5));
            Assert.That(Step(1.5, -1), Is.EqualTo(1));
            Assert.That(Step(8, 1), Is.EqualTo(8), "the fast end stays put");
            Assert.That(Step(0.25, -1), Is.EqualTo(0.25), "the slow end stays put");
            // A value not in the list (a hand-edited file, --speed=3) snaps to the nearest before stepping.
            Assert.That(UserSettings.SpeedIndex(3), Is.EqualTo(Array.IndexOf(UserSettings.Speeds, 2.0)));
            Assert.That(UserSettings.SpeedIndex(1.2), Is.EqualTo(Array.IndexOf(UserSettings.Speeds, 1.0)));
            Assert.That(UserSettings.SpeedIndex(100), Is.EqualTo(UserSettings.Speeds.Length - 1));
            Assert.That(UserSettings.SpeedIndex(0), Is.EqualTo(0));
            Assert.That(Step(3, 1), Is.EqualTo(4));
            // A saved x1.5 survives the clamp and the reload.
            var settings = UserSettings.Load(_dir);
            settings.Speed = 1.5;
            settings.Save(_dir);
            Assert.That(UserSettings.Load(_dir).Speed, Is.EqualTo(1.5));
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
