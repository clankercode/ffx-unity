// FFXU (lane B125, test-isolation): EditMode tests never read or write the machine's real data folder.
//
// One assembly-wide rule instead of 15 hand-pinned fixtures: every test runs with Paths.Data pointed at a fresh temp
// folder, with UserSettings, LiveLook and FfxuKeys reset to their defaults. A test that needs a look or a setting pins
// it explicitly. A save guard fails loudly if a test still reaches the real settings, and the real data folder is
// hashed before and after the run (Unity's own TestResults.xml is the test framework's output, not a test's write).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using FFXU.Runtime;
using FFXU.Runtime.Battle.Ragdolls;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.AmbientOcclusion;
using FFXU.Runtime.Looks.AntiAliasing;
using FFXU.Runtime.Looks.Fire;
using FFXU.Runtime.Looks.FrameGen;
using FFXU.Runtime.Looks.ModelDetail;
using FFXU.Runtime.Looks.Upscale;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.PartyPicker;
using FFXU.Runtime.UI.SphereGrid;
using FFXU.Runtime.UI.Text;
using FFXU.Tests;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using UnityEngine.TestTools;

/// <summary>
/// Assembly-wide run-level hooks (outside any namespace so NUnit wraps every fixture in the assembly, including
/// global-namespace fixtures such as IntroFireTests): hash the real data folder before the run and check it after,
/// own the temp root the per-test action uses, and guarantee the save guard is turned off when the run ends.
/// <para>Carries <see cref="RealDataIsolationAction"/> (<see cref="IOuterUnityTestAction"/>) directly on the
/// <c>[SetUpFixture]</c> because Unity Test Framework walks ancestor <c>TypeInfo</c>s rather than assembly-level
/// <c>ITestAction</c> attributes, and <c>IOuterUnityTestAction</c> runs outside each fixture's <c>[SetUp]</c> and
/// <c>[TearDown]</c>.</para>
/// </summary>
[SetUpFixture]
[RealDataIsolationAction]
public sealed class RealDataIsolation
{
    private static string _root = "";
    private static string _testDir = "";
    private static Dictionary<string, string> _settingsBefore = new();
    private static DateTime _testStartUtc;

    /// <summary>When the run's baseline was taken (UTC), for <see cref="RealDataSnapshot.LivePlayerSince"/>.</summary>
    internal static DateTime RunStartUtc { get; private set; }

    /// <summary>The real data folder as it was before the run (Unity's own files excluded).</summary>
    internal static Dictionary<string, string> Baseline { get; private set; } = new();
    internal static string RootDirectory => _root;

    [OneTimeSetUp]
    public void OneTimeSetUp() => EnsureRun();

    internal static void BeforeTest()
    {
        EnsureRun();
        string dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _testDir = dir;
        Paths.SetDataForTest(dir);
        ResetRuntime();
        _settingsBefore = RealDataSnapshot.Settings();
        _testStartUtc = DateTime.UtcNow;
    }

    internal static void AfterTest()
    {
        Dictionary<string, string> after = null;
        string testDir = _testDir;
        _testDir = "";
        try
        {
            after = RealDataSnapshot.Settings();
        }
        finally
        {
            try { ResetRuntime(); }
            finally
            {
                Paths.SetDataForTest(_root.Length != 0 ? _root : null);
                DeleteQuietly(testDir);
            }
        }
        string[] now = RealDataSnapshot.Lines(after), before = RealDataSnapshot.Lines(_settingsBefore);
        if (!Same(now, before) && RealDataSnapshot.LivePlayerSince(_testStartUtc) is { } live)
            Assert.Inconclusive("the real settings changed while a live FFXU player was writing the real data folder ("
                + live + "); the change cannot be told apart from the player's own save");
        Assert.That(now, Is.EqualTo(before), "a test changed the machine's real settings files");
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        Dictionary<string, string> after = null;
        string root = _root;
        string testDir = _testDir;
        try
        {
            after = RealDataSnapshot.All();
        }
        finally
        {
            try { ResetRuntime(); }
            finally
            {
                Paths.SetDataForTest(null);
                UserSettings.RealDataGuard = false;
                _testDir = "";
                _root = "";
                DeleteQuietly(testDir);
                DeleteQuietly(root);
            }
        }
        string[] now = RealDataSnapshot.Lines(after), before = RealDataSnapshot.Lines(Baseline);
        if (!Same(now, before) && RealDataSnapshot.LivePlayerSince(RunStartUtc) is { } live)
            Assert.Inconclusive("the real data folder changed while a live FFXU player was writing it (" + live
                + "); the change cannot be told apart from the player's own saves");
        Assert.That(now, Is.EqualTo(before), "the EditMode run changed the machine's real data folder");
    }

    internal static bool Same(string[] a, string[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
        return true;
    }

    private static void EnsureRun()
    {
        if (_root.Length != 0) return;
        RunStartUtc = DateTime.UtcNow;
        Baseline = RealDataSnapshot.All();
        _root = Path.Combine(Path.GetTempPath(), "ffxu-editmode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        Paths.SetDataForTest(_root);
        UserSettings.RealDataGuard = true;
        ResetRuntime();
    }

    private static void DeleteQuietly(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temp folder; OS reclaims */ }
    }

    private static void ResetRuntime()
    {
        UserSettings.ResetForTest();
        LiveLook.ResetForTest(classic: false, pinned: false);
        FfxuKeys.ResetForTest();
        ModKeys.ClearForTest();
        AlwaysAtOne.Forced = null;
        FireLook.Override = null;
        FireLook.BladeStyle = BladeFireStyle.Sheet; // lane B253
        MovieFrameGenRuntime.ResetForTest(null, false);
        MovieFrameGenResources.SetSupportedForTest(null);
        ModelDetailSettings.ResetForTest();
        FFXU.Runtime.Looks.Hair.PartyHairSettings.ResetForTest();
        UpscalerRuntime.SetOverride(null);
        UpscalerRuntime.Apply(new UpscaleSettings());
        UpscalerRuntime.MovieTargetOverride = default;
        AntiAliasingRuntime.SetOverride(null);
        AntiAliasingRuntime.Apply(new UserSettings { AntiAliasing = (int)AntiAliasingMode.Off }, null);
        AmbientOcclusionRuntime.ResetForTest();
        GameStateView.ClearModelBoundsForTest();
        Viewport.CutsceneSetting = CutsceneWidth.Sixteen9;
        SafeArea.SetLayout(UiLayout.FullWidth);
        SkipFmvButton.ForcedEnabled = null;
        OptionsPanel.SkipFmvArgForTest = null;
        OptionsPanel.MessageSkipArgForTest = null;
        OptionsPanel.ApShareArgForTest = null;
        OptionsPanel.ApShareFlagForTest = false;
        OptionsPanel.AlwaysSensorArgForTest = null;
        OptionsPanel.AlwaysSensorFlagForTest = false;
        OptionsPanel.BlitzAutoTechCopyArgForTest = null;
        OptionsPanel.BlitzAutoTechCopyFlagForTest = false;
        OptionsPanel.ResetDisplayForTest();
        BackgroundPower.TestUnityFocus = null;
        BackgroundPower.TestProbe = null;
        BackgroundPower.TestCommandLineFullSpeed = null;
        BackgroundPower.TestCommandLinePauseMinimized = null;
        BackgroundPower.TestCommandLineUnfocusedFps = null;
        CameraModes.ForcedTurn = null;
        ClickToMoveController.Forced = null;
        RagdollDirector.Forced = null;
        SaveLibrary.StepForTest = null;
        SphereGridBackgroundRules.ResetForTest();
        AutosaveChocobo.ResetForTest();
        SubtitleScale.ResetForTest();
        GameInput.SuppressGameMouse = false;
        ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
        BattleCameraBar.ResetForTest();
        PartyPickerStage.ResetModelBasesCacheForTest();
        ClassicLibrary.Asset.HairWorkerHookForTest = null;
    }
}

namespace FFXU.Tests
{
    /// <summary>
    /// Per-test isolation hook attached to the global <see cref="RealDataIsolation"/> SetUpFixture. Implements
    /// <see cref="IOuterUnityTestAction"/> so Unity Test Framework invokes it for every test in the assembly (both
    /// namespaced and global-namespace fixtures), running <c>BeforeTest</c> before the fixture's <c>[SetUp]</c> and
    /// <c>AfterTest</c> after its <c>[TearDown]</c>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class RealDataIsolationAction : Attribute, IOuterUnityTestAction
    {
        public IEnumerator BeforeTest(ITest test)
        {
            RealDataIsolation.BeforeTest();
            yield break;
        }

        public IEnumerator AfterTest(ITest test)
        {
            RealDataIsolation.AfterTest();
            yield break;
        }
    }

    /// <summary>
    /// Hashes of the machine's real data folder, for the run-level and per-test guards. Files up to 1 MiB (all
    /// settings, saves, thumbnails, reports and mod stores) are SHA-256 hashed; larger files (such as the gigabyte-scale
    /// classic asset cache) are fingerprinted by length and UTC write ticks so every creation, deletion or write is
    /// still caught without hashing gigabytes three times per run.
    /// <para>Unity's own runner/editor files (<c>TestResults*.xml</c>, <c>PerformanceTestResults.json</c>,
    /// <c>Player*.log</c>, <c>prefs</c> and <c>Unity/</c>) are excluded so sibling Unity checks, builds and tmc players
    /// sharing the box do not trip the guard. A concurrent non-isolated process writing directly to FFXU's own real data
    /// files (e.g. a pre-B125 lane) can still trip it. A live player on the default folder (the owner playing a
    /// progress build while a release runs) writes its own saves and settings; when <c>Player.log</c> was written
    /// during the window, a changed snapshot is reported Inconclusive with the reason instead of a false failure
    /// (<see cref="LivePlayerSince"/>).</para>
    /// </summary>
    internal static class RealDataSnapshot
    {
        private const long MaxHashBytes = 1024 * 1024;
        // The settings a test could reach through Paths.Data. Hashed around every test (cheap).
        private static readonly string[] SettingsFiles =
            { "settings.json", "ui-settings.json", "setup.json", "dev-autosave-copies.json" };
        // Unity's test framework, player logs and Unity-owned session prefs, not a test's writes.
        private static readonly string[] IgnoredTopLevel =
            { "TestResults.xml", "PerformanceTestResults.json", "Player.log", "Player-prev.log", "prefs" };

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

        /// <summary>
        /// A short description of a live FFXU player using the real data folder since <paramref name="sinceUtc"/>
        /// (its <c>Player.log</c> written in that window), or null. EditMode never writes <c>Player.log</c>.
        /// </summary>
        public static string LivePlayerSince(DateTime sinceUtc)
        {
            try
            {
                var log = new FileInfo(Path.Combine(Paths.RealData, "Player.log"));
                if (!log.Exists || sinceUtc == default) return null;
                return log.LastWriteTimeUtc >= sinceUtc.AddSeconds(-1)
                    ? "Player.log written at " + log.LastWriteTimeUtc.ToString("HH:mm:ss") + " UTC"
                    : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }

        public static string[] Lines(Dictionary<string, string> map)
        {
            var lines = new List<string>(map.Count);
            foreach (var entry in map) lines.Add(entry.Key + "=" + entry.Value);
            lines.Sort(StringComparer.Ordinal);
            return lines.ToArray();
        }

        internal static bool IsIgnored(string relative)
        {
            if (relative.StartsWith("Unity" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || relative.StartsWith("Unity" + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
                return true;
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
                var info = new FileInfo(path);
                if (!info.Exists) { map[relative] = "<missing>"; return; }
                if (info.Length > MaxHashBytes)
                {
                    map[relative] = "stat:" + info.Length + ":" + info.LastWriteTimeUtc.Ticks;
                    return;
                }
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
            Assert.That(Paths.IsInside(Paths.Data, RealDataIsolation.RootDirectory), Is.True);
            Assert.That(Paths.SameDirectory(Paths.Data, RealDataIsolation.RootDirectory), Is.False,
                "each test gets its own per-test temp subfolder, not the shared root");
            Assert.That(UserSettings.RealDataGuard, Is.True);
            Assert.That(typeof(RealDataIsolation).Namespace, Is.Null,
                "SetUpFixture must live in the global namespace so OneTimeTearDown runs for global-namespace fixtures too");
            Assert.That(Directory.GetDirectories(RealDataIsolation.RootDirectory).Length, Is.EqualTo(1),
                "prior tests' temp folders are deleted in AfterTest");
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
            string[] now = RealDataSnapshot.Lines(RealDataSnapshot.All());
            string[] before = RealDataSnapshot.Lines(RealDataIsolation.Baseline);
            if (!RealDataIsolation.Same(now, before)
                && RealDataSnapshot.LivePlayerSince(RealDataIsolation.RunStartUtc) is { } live)
                Assert.Inconclusive("the real data folder changed while a live FFXU player was writing it (" + live
                    + "); the change cannot be told apart from the player's own saves");
            Assert.That(now, Is.EqualTo(before));
        }

        [Test]
        public void NoLivePlayerIsSeenBeforeTheEpochOrInTheFarFuture()
        {
            Assert.That(RealDataSnapshot.LivePlayerSince(default), Is.Null);
            Assert.That(RealDataSnapshot.LivePlayerSince(DateTime.UtcNow.AddYears(1)), Is.Null);
            Assert.That(RealDataIsolation.Same(new[] { "a" }, new[] { "a" }), Is.True);
            Assert.That(RealDataIsolation.Same(new[] { "a" }, new[] { "b" }), Is.False);
            Assert.That(RealDataIsolation.Same(new[] { "a" }, new[] { "a", "b" }), Is.False);
        }

        [Test]
        public void SnapshotExcludesOnlyUnityOwnedFiles()
        {
            Assert.That(RealDataSnapshot.IsIgnored("TestResults.xml"), Is.True);
            Assert.That(RealDataSnapshot.IsIgnored("TestResults-123.xml"), Is.True);
            Assert.That(RealDataSnapshot.IsIgnored("PerformanceTestResults.json"), Is.True);
            Assert.That(RealDataSnapshot.IsIgnored("Player.log"), Is.True);
            Assert.That(RealDataSnapshot.IsIgnored("Player-prev.log"), Is.True);
            Assert.That(RealDataSnapshot.IsIgnored("prefs"), Is.True);
            Assert.That(RealDataSnapshot.IsIgnored("Unity" + Path.DirectorySeparatorChar + "local.1" + Path.DirectorySeparatorChar + "Editor" + Path.DirectorySeparatorChar + "Analytics" + Path.DirectorySeparatorChar + "values"), Is.True);

            Assert.That(RealDataSnapshot.IsIgnored("settings.json"), Is.False);
            Assert.That(RealDataSnapshot.IsIgnored("setup.json"), Is.False);
            Assert.That(RealDataSnapshot.IsIgnored("dev-autosave-copies.json"), Is.False);
            Assert.That(RealDataSnapshot.IsIgnored("anywhere" + Path.DirectorySeparatorChar + "ffx_000"), Is.False);
            Assert.That(RealDataSnapshot.IsIgnored("reports" + Path.DirectorySeparatorChar + "r1" + Path.DirectorySeparatorChar + "report.md"), Is.False);
            Assert.That(RealDataSnapshot.IsIgnored("classic" + Path.DirectorySeparatorChar + "map" + Path.DirectorySeparatorChar + "bsil01.glb"), Is.False);
        }
    }
}