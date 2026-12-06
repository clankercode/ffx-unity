// FFXU (lane B125, test-isolation): EditMode tests never read or write the machine's real data folder.
//
// One assembly-wide rule instead of 15 hand-pinned fixtures: every test runs with Paths.Data pointed at a fresh temp
// folder, with UserSettings, LiveLook and FfxuKeys reset to their defaults. A test that needs a look or a setting pins
// it explicitly. A save guard fails loudly if a test still reaches the real settings, and the real data folder is
// hashed before and after the run (Unity's own TestResults.xml is the test framework's output, not a test's write).
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Tests;
using NUnit.Framework;
using NUnit.Framework.Interfaces;

[assembly: FFXU.Tests.RealDataIsolationAction]

namespace FFXU.Tests
{
    /// <summary>
    /// An assembly-level test action: NUnit applies it to every test, including the classes without a namespace (such
    /// as IntroFireTests). One rule for the whole assembly, rather than a SetUp/TearDown copied into every fixture.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class RealDataIsolationAction : Attribute, ITestAction
    {
        public ActionTargets Targets => ActionTargets.Test;
        public void BeforeTest(ITest test) => RealDataIsolation.BeforeTest();
        public void AfterTest(ITest test) => RealDataIsolation.AfterTest();
    }

    /// <summary>
    /// The run-level hooks (a SetUpFixture may only carry OneTimeSetUp/OneTimeTearDown in Unity's NUnit): hash the real
    /// data folder before the run and check it after, and own the temp root the per-test action uses.
    /// </summary>
    [SetUpFixture]
    public sealed class RealDataIsolation
    {
        private static string _root = "";
        private static Dictionary<string, string> _settingsBefore = new();

        /// <summary>The real data folder as it was before the run (TestResults.xml and player logs excluded).</summary>
        internal static Dictionary<string, string> Baseline { get; private set; } = new();

        [OneTimeSetUp]
        public void OneTimeSetUp() => EnsureRun();

        internal static void BeforeTest()
        {
            EnsureRun();
            string dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            Paths.SetDataForTest(dir);
            ResetRuntime();
            _settingsBefore = RealDataSnapshot.Settings();
        }

        internal static void AfterTest()
        {
            var after = RealDataSnapshot.Settings();
            ResetRuntime();
            Paths.SetDataForTest(_root);
            Assert.That(RealDataSnapshot.Lines(after), Is.EqualTo(RealDataSnapshot.Lines(_settingsBefore)),
                "a test changed the machine's real settings files");
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            var after = RealDataSnapshot.All();
            ResetRuntime();
            Paths.SetDataForTest(null);
            UserSettings.RealDataGuard = false;
            try { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
            catch (IOException) { /* a temp folder; leave it for the OS */ }
            Assert.That(RealDataSnapshot.Lines(after), Is.EqualTo(RealDataSnapshot.Lines(Baseline)),
                "the EditMode run changed the machine's real data folder");
        }

        private static void EnsureRun()
        {
            if (_root.Length != 0) return;
            Baseline = RealDataSnapshot.All();
            _root = Path.Combine(Path.GetTempPath(), "ffxu-editmode-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            Paths.SetDataForTest(_root);
            UserSettings.RealDataGuard = true;
            ResetRuntime();
        }

        private static void ResetRuntime()
        {
            UserSettings.ResetForTest();
            LiveLook.ResetForTest(classic: false, pinned: false);
            FfxuKeys.ResetForTest();
            AlwaysAtOne.Forced = null;
        }
    }

    /// <summary>Hashes of the machine's real data folder, for the run-level and per-test guards.</summary>
    internal static class RealDataSnapshot
    {
        // The settings a test could reach through Paths.Data. Hashed around every test (cheap).
        private static readonly string[] SettingsFiles = { "settings.json", "ui-settings.json", "setup.json" };
        // Unity's test framework and the player's own logs, not a test's writes.
        private static readonly string[] IgnoredTopLevel =
            { "TestResults.xml", "PerformanceTestResults.json", "Player.log", "Player-prev.log" };

        public static Dictionary<string, string> Settings()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string name in SettingsFiles) Add(map, name);
            return map;
        }

        public static Dictionary<string, string> All()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            string root = Paths.RealData;
            if (!Directory.Exists(root)) return map;
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(root.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (IsIgnored(relative)) continue;
                Add(map, relative);
            }
            return map;
        }

        public static string[] Lines(Dictionary<string, string> map)
        {
            var lines = new List<string>(map.Count);
            foreach (var entry in map) lines.Add(entry.Key + "=" + entry.Value);
            lines.Sort(StringComparer.Ordinal);
            return lines.ToArray();
        }

        private static bool IsIgnored(string relative)
        {
            if (relative.IndexOf(Path.DirectorySeparatorChar) >= 0
                || relative.IndexOf(Path.AltDirectorySeparatorChar) >= 0) return false;
            if (Array.IndexOf(IgnoredTopLevel, relative) >= 0) return true;
            return relative.StartsWith("TestResults-", StringComparison.Ordinal)
                && relative.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
        }

        private static void Add(Dictionary<string, string> map, string relative)
        {
            string path = Path.Combine(Paths.RealData, relative);
            try
            {
                if (!File.Exists(path)) { map[relative] = "<missing>"; return; }
                using var sha = SHA256.Create();
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                map[relative] = Convert.ToBase64String(sha.ComputeHash(stream));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                map[relative] = "<unreadable>";
            }
        }
    }

    [TestFixture]
    public sealed class RealDataIsolationTests
    {
        [Test]
        public void EveryTestRunsOnATempDataFolder()
        {
            Assert.That(Paths.IsTemporary(Paths.Data), Is.True);
            Assert.That(Paths.SameDirectory(Paths.Data, Paths.RealData), Is.False);
            Assert.That(UserSettings.RealDataGuard, Is.True);
        }

        [Test]
        public void SavingTheRealSettingsIsRefused()
        {
            var e = Assert.Throws<InvalidOperationException>(() => new UserSettings().Save(Paths.RealData));
            Assert.That(e.Message, Does.Contain("real data folder"));
            var nested = Assert.Throws<InvalidOperationException>(
                () => new UserSettings().Save(Path.Combine(Paths.RealData, "nested")));
            Assert.That(nested.Message, Does.Contain("real data folder"));
            var nonTemp = Assert.Throws<InvalidOperationException>(
                () => new UserSettings().Save(Directory.GetCurrentDirectory()));
            Assert.That(nonTemp.Message, Does.Contain("outside a temp folder"));
            Assert.That(Paths.IsTemporary(""), Is.False);
            Assert.That(Paths.IsTemporary(null), Is.False);
            Assert.That(Paths.IsTemporary(Paths.RealData), Is.False);
            Assert.That(Paths.IsTemporary(Path.Combine(Paths.RealData, "nested")), Is.False);
        }

        [Test]
        public void SavingToATempFolderIsAllowed()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-save-guard-" + Guid.NewGuid().ToString("N"));
            try
            {
                new UserSettings().Save(dir);
                Assert.That(File.Exists(Path.Combine(dir, "settings.json")), Is.True);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }

            string cache = UnityEngine.Application.temporaryCachePath;
            if (!string.IsNullOrWhiteSpace(cache) && !Paths.IsInside(cache, Paths.RealData))
            {
                string cacheDir = Path.Combine(cache, "ffxu-save-guard-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Assert.That(Paths.IsTemporary(cacheDir), Is.True);
                    new UserSettings().Save(cacheDir);
                    Assert.That(File.Exists(Path.Combine(cacheDir, "settings.json")), Is.True);
                }
                finally
                {
                    if (Directory.Exists(cacheDir)) Directory.Delete(cacheDir, true);
                }
            }
        }

        [Test]
        public void ATestThatSetsItsOwnTempDataFolderWorks()
        {
            string custom = Path.Combine(Path.GetTempPath(), "ffxu-custom-data-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(custom);
            try
            {
                Paths.SetDataForTest(custom);
                UserSettings.ResetForTest();
                UserSettings.Current.Speed = 2;
                UserSettings.Current.Save(Paths.Data);
                Assert.That(File.Exists(Path.Combine(custom, "settings.json")), Is.True);
                Assert.That(UserSettings.Load(custom).Speed, Is.EqualTo(2));
            }
            finally
            {
                if (Directory.Exists(custom)) Directory.Delete(custom, true);
            }
        }

        [Test]
        public void TheRealDataFolderIsUnchangedByTheRun()
        {
            Assert.That(RealDataSnapshot.Lines(RealDataSnapshot.All()),
                Is.EqualTo(RealDataSnapshot.Lines(RealDataIsolation.Baseline)));
        }
    }
}