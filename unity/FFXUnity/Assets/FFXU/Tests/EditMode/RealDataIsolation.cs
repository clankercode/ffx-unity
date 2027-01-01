// FFXU (lane B125, test-isolation): EditMode tests never read or write the machine's real data folder.
//
// One assembly-wide rule instead of 15 hand-pinned fixtures: every test runs with Paths.Data pointed at a fresh temp
// folder, with UserSettings, LiveLook and FfxuKeys reset to their defaults. A test that needs a look or a setting pins
// it explicitly. A save guard fails loudly if a test still reaches the real settings, and the real data folder is
// hashed before and after the run (Unity's own TestResults.xml is the test framework's output, not a test's write).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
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
    private static Dictionary<string, RealDataSnapshot.Entry> _settingsBefore = new();
    private static DateTime _testStartUtc;

    /// <summary>When the run's baseline was taken (UTC), for <see cref="RealDataSnapshot.CheckLivePlayer"/>.</summary>
    internal static DateTime RunStartUtc { get; private set; }

    /// <summary>The real data folder as it was before the run (Unity's own files excluded).</summary>
    internal static Dictionary<string, RealDataSnapshot.Entry> Baseline { get; private set; } = new();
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
        // lane textcore-queue: a FontAsset an earlier test (or runtime code under it) destroyed must not stay in
        // TextCore's atlas/kerning/feature queues, or this test's first text layout throws MissingReferenceException.
        TextCoreTestFonts.PurgeDestroyed();
        ResetRuntime();
        _testStartUtc = DateTime.UtcNow;
        _settingsBefore = RealDataSnapshot.Settings();
        FFXU.Tests.StaticTablesGuard.Arm();
    }

    internal static void AfterTest()
    {
        Dictionary<string, RealDataSnapshot.Entry> after = null;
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
        // lane B363: a test that swapped or changed GameInput's static tables fails here, not 500 tests later
        string tables = FFXU.Tests.StaticTablesGuard.Check();
        if (tables != null) Assert.Fail(tables);
        AssertUnchanged(TestHeadline, TestLiveHeadline, _settingsBefore, after, _testStartUtc);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        Dictionary<string, RealDataSnapshot.Entry> after = null;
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
        AssertUnchanged(RunHeadline, RunLiveHeadline, Baseline, after, RunStartUtc);
    }

    /// <summary>
    /// The mod load budget every EditMode test starts with: a minute (the game's is 100 ms). It is wall-clock time, and
    /// what stretches it is the machine: smart-autobattle loads in about 50 ms, took over the game's 100 ms at a load of
    /// 14 (batch 252, release 273) and over 500 ms at 40 to 58 (release 291), each time failing a test about something
    /// else. So a test's clock never stops a load: a mod that runs away is stopped by its instruction cap
    /// (<see cref="FFXU.Modding.ModBudget.MostInstructions"/>), which counts the mod's own work. A test about the budget
    /// sets its own (<c>ModdingTests.TheClockAloneStopsALoadThatNeverEnds</c>).
    /// </summary>
    internal const double TestLoadBudgetMs = 60_000;

    internal const string TestHeadline ="a test changed the machine's real settings files";
    internal const string TestLiveHeadline = "the real settings changed while a live FFXU player was active on the real "
        + "data folder; the change cannot be told apart from the player's own save";
    internal const string RunHeadline = "the EditMode run changed the machine's real data folder";
    internal const string RunLiveHeadline = "the real data folder changed while a live FFXU player was active on it; "
        + "the change cannot be told apart from the player's own saves";

    /// <summary>Fails when a snapshot changed with no live player on the real folder, else Inconclusive.</summary>
    internal static void AssertUnchanged(string headline, string liveHeadline,
        Dictionary<string, RealDataSnapshot.Entry> before, Dictionary<string, RealDataSnapshot.Entry> after,
        DateTime sinceUtc)
    {
        var verdict = RealDataSnapshot.EvaluateChange(headline, liveHeadline, before, after, sinceUtc);
        if (verdict.Inconclusive) Assert.Inconclusive(verdict.Message);
        if (verdict.Changed) Assert.Fail(verdict.Message);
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
        FFXU.Tests.StaticTablesGuard.Arm();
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
        MenuRepeat.ResetForTest();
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
        FFXU.Runtime.Looks.Flora.FloraHeroes.ResetForTest(); // lane B550
        UpscalerRuntime.SetOverride(null);
        UpscalerRuntime.Apply(new UpscaleSettings());
        UpscalerRuntime.MovieTargetOverride = default;
        AntiAliasingRuntime.SetOverride(null);
        AntiAliasingRuntime.Apply(new UserSettings { AntiAliasing = (int)AntiAliasingMode.Off }, null);
        AmbientOcclusionRuntime.ResetForTest();
        GameStateView.ClearModelBoundsForTest();
        // B463 seam 2: static hold sets (overlay holds, hidden message windows). A test that fails between Hold and
        // Release would leave every later test's overlays or message windows hidden.
        MapLayers.ClearUiOverlayHoldsForTest();
        MessageView.ClearHiddenMessageWindowsForTest();
        // Review of test-hold-resets: the one registry of that class this reset still missed. A mod's registered clip
        // overrides sit in static lists by owner; a test that fails between Register and Clear leaves its clip on
        // every later test's rigs (and AllowInClassic on).
        FFXU.Runtime.Animation.ClipOverrides.ResetForTest();
        Viewport.CutsceneSetting = CutsceneWidth.Sixteen9;
        FFXU.Modding.ModHost.LoadBudgetMs = TestLoadBudgetMs;
        SafeArea.SetLayout(UiLayout.FullWidth);
        SkipFmvButton.ForcedEnabled = null;
        SkipCutsceneButton.ForcedEnabled = null;
        OptionsPanel.SkipFmvArgForTest = null;
        OptionsPanel.EscMusicArgForTest = null;
        OptionsPanel.SkipCutsceneArgForTest = null;
        OptionsPanel.MessageSkipArgForTest = null;
        OptionsPanel.ApShareArgForTest = null;
        OptionsPanel.ApShareFlagForTest = false;
        OptionsPanel.AlwaysSensorArgForTest = null;
        OptionsPanel.AlwaysSensorFlagForTest = false;
        OptionsPanel.BlitzAutoTechCopyArgForTest = null;
        OptionsPanel.BlitzAutoTechCopyFlagForTest = false;
        OptionsPanel.AutoBattleResultsArgForTest = null; // lane B411
        OptionsPanel.MapFogArgForTest = null;
        OptionsPanel.ResetDisplayForTest();
        BackgroundPower.TestUnityFocus = null;
        BackgroundPower.TestProbe = null;
        BackgroundPower.TestCommandLineFullSpeed = null;
        BackgroundPower.TestCommandLinePauseMinimized = null;
        BackgroundPower.TestCommandLineUnfocusedFps = null;
        CameraModes.ForcedTurn = null;
        CameraModes.ResetForTest(); // lane B497: the asked mode, the mode before Free, the battle free camera's override
        // lane B503: the flicker probe's two hooks. TestHide is static and leaked by any test that sets it: every later
        // test's effect draws would be held back. The pin lives on the CameraModes instance, which outlives each test.
        FFXU.Runtime.Effects.EffectDrawView.TestHide = false;
        if (CameraModes.Instance is { } cameraModes) cameraModes.PinOrbitForTest = false;
        ClickToMoveController.Forced = null;
        RagdollDirector.Forced = null;
        SaveLibrary.StepForTest = null;
        SphereGridBackgroundRules.ResetForTest();
        SphereGridView.ResetStopBeforeSkipForTest();
        AutosaveChocobo.ResetForTest();
        SubtitleScale.ResetForTest();
        GameInput.ClearPauseKeyWithholdForTest(); // lane B520 item 2: no pause-key withhold ask stands
        GameInput.SuppressGameMouse = false;
        GameInput.SuppressDirectionalInput = false;
        ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
        BattleCameraBar.ResetForTest();
        BattleSides.ResetForTest(); // lane mp-duel-battle-ui: no duel, nothing announced
        DuelFraming.Reset(); // lane B624
        PartyPickerStage.ResetModelBasesCacheForTest();
        FFXU.Runtime.DebugTools.AeonModelCache.ResetForTests();
        FFXU.Runtime.DebugTools.PartyModelCache.ResetForTests(); // lane B414 review: its staged entries are static too
        ClassicLibrary.Asset.HairWorkerHookForTest = null;
        GameHost.FocusSentForTest = null; // lane B322
        GameHost.PlantNoAutoInput = false;
        BackgroundPower.PlantNoLift = false;
        FFXU.Runtime.EquipmentMarks.EquipmentMarksStore.ResetForTest();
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
    /// settings, saves, thumbnails, reports and mod stores) are read whole and hashed (Unity's own 128-bit hash: a played
    /// folder has half a gigabyte of them, and SHA-256 in Mono took 6 s each time, three times a run); larger files
    /// (such as the gigabyte-scale classic asset cache) are fingerprinted by length and UTC write ticks so every
    /// creation, deletion or write is still caught without hashing gigabytes three times per run.
    /// <para>Unity's own runner/editor files (<c>TestResults*.xml</c>, <c>PerformanceTestResults.json</c>,
    /// <c>Player*.log</c>, <c>prefs</c> and <c>Unity/</c>) are excluded so sibling Unity checks, builds and tmc players
    /// sharing the box do not trip the guard. A concurrent non-isolated process writing directly to FFXU's own real data
    /// files (e.g. a pre-B125 lane) can still trip it. A live player on the default folder (the owner playing a
    /// progress build while a release runs) writes its own saves and settings — sometimes silently with no
    /// <c>Player.log</c> line (e.g. <c>OptionsPanel.FlushSave</c>, <c>ModHost.KeepStore</c>); when a live FFXU player
    /// process targeting the real data folder is running or <c>Player*.log</c> was written during the window, a changed
    /// snapshot is reported Inconclusive with full file and player details instead of a false failure
    /// (<see cref="CheckLivePlayer"/>).</para>
    /// </summary>
    internal static class RealDataSnapshot
    {
        private const long MaxHashBytes = 1024 * 1024;
        private const int MaxListedChanges = 10;
        private static readonly char[] Whitespace = { ' ', '\t' };
        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        // The settings a test could reach through Paths.Data. Hashed around every test (cheap).
        private static readonly string[] SettingsFiles =
        {
            "settings.json",
            "ui-settings.json",
            "setup.json",
            "dev-autosave-copies.json",
            Path.Combine("documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "GameSetting.ini"),
        };
        // Unity's test framework, player logs and Unity-owned session prefs, not a test's writes.
        private static readonly string[] IgnoredTopLevel =
            { "TestResults.xml", "PerformanceTestResults.json", "Player.log", "Player-prev.log", "prefs" };

        internal readonly struct Entry : IEquatable<Entry>
        {
            public readonly bool Exists;
            public readonly bool Unreadable;
            public readonly long Length;
            public readonly DateTime LastWriteUtc;
            public readonly string Fingerprint;

            public Entry(bool exists, bool unreadable, long length, DateTime lastWriteUtc, string fingerprint)
            {
                Exists = exists;
                Unreadable = unreadable;
                Length = length;
                LastWriteUtc = lastWriteUtc;
                Fingerprint = fingerprint ?? "";
            }

            public static Entry Missing => new Entry(false, false, 0, default, "<missing>");
            public static Entry UnreadableEntry => new Entry(true, true, 0, default, "<unreadable>");

            public bool Equals(Entry other) => string.Equals(Fingerprint, other.Fingerprint, StringComparison.Ordinal);
            public override bool Equals(object obj) => obj is Entry other && Equals(other);
            public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Fingerprint ?? "");

            public string Describe()
            {
                if (!Exists) return "<missing>";
                if (Unreadable) return "<unreadable>";
                string time = LastWriteUtc == default
                    ? "unknown time"
                    : FormatUtcWithMs(LastWriteUtc);
                string tag = Fingerprint.StartsWith("stat:", StringComparison.Ordinal)
                    ? Fingerprint
                    : "hash:" + (Fingerprint.Length > 8 ? Fingerprint.Substring(0, 8) : Fingerprint);
                return Length.ToString(CultureInfo.InvariantCulture) + " B, mtime " + time + ", " + tag;
            }
        }

        internal readonly struct Change
        {
            public readonly string RelativePath;
            public readonly Entry Before;
            public readonly Entry After;

            public Change(string relativePath, Entry before, Entry after)
            {
                RelativePath = relativePath;
                Before = before;
                After = after;
            }

            public string Describe() =>
                RelativePath + " (was " + Before.Describe() + "; now " + After.Describe() + ")";
        }

        internal readonly struct LivePlayerProcess
        {
            public readonly int Pid;
            public readonly string Name;
            public readonly DateTime StartUtc;

            public LivePlayerProcess(int pid, string name, DateTime startUtc)
            {
                Pid = pid;
                Name = name ?? "";
                StartUtc = startUtc;
            }
        }

        internal readonly struct LivePlayerReport
        {
            public readonly bool Seen;
            public readonly string Summary;

            public LivePlayerReport(bool seen, string summary)
            {
                Seen = seen;
                Summary = summary ?? "";
            }
        }

        internal readonly struct ChangeVerdict
        {
            public readonly bool Changed;
            public readonly bool Inconclusive;
            public readonly string Message;

            public ChangeVerdict(bool changed, bool inconclusive, string message)
            {
                Changed = changed;
                Inconclusive = inconclusive;
                Message = message ?? "";
            }

            public static ChangeVerdict Unchanged => default;
        }

        public static Dictionary<string, Entry> Settings() => Settings(Paths.RealData);

        internal static Dictionary<string, Entry> Settings(string root)
        {
            var map = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (string name in SettingsFiles) Add(map, root, name);
            return map;
        }

        public static Dictionary<string, Entry> All() => All(Paths.RealData);

        internal static Dictionary<string, Entry> All(string root)
        {
            var map = new Dictionary<string, Entry>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return map;
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(root.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (IsIgnored(relative)) continue;
                Add(map, root, relative);
            }
            return map;
        }

        internal static List<Change> Diff(Dictionary<string, Entry> before, Dictionary<string, Entry> after)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (before != null) foreach (string k in before.Keys) keys.Add(k);
            if (after != null) foreach (string k in after.Keys) keys.Add(k);
            var sorted = new List<string>(keys);
            sorted.Sort(StringComparer.Ordinal);
            var changes = new List<Change>();
            for (int i = 0; i < sorted.Count; i++)
            {
                string key = sorted[i];
                Entry b = before != null && before.TryGetValue(key, out Entry bv) ? bv : Entry.Missing;
                Entry a = after != null && after.TryGetValue(key, out Entry av) ? av : Entry.Missing;
                if (!b.Equals(a)) changes.Add(new Change(key, b, a));
            }
            return changes;
        }

        internal static string DescribeChanges(IReadOnlyList<Change> changes)
        {
            if (changes == null || changes.Count == 0) return "Changed files (0)";
            var sb = new StringBuilder();
            sb.Append("Changed files (").Append(changes.Count.ToString(CultureInfo.InvariantCulture)).Append("):");
            int count = Math.Min(changes.Count, MaxListedChanges);
            for (int i = 0; i < count; i++)
                sb.Append('\n').Append("  - ").Append(changes[i].Describe());
            if (changes.Count > MaxListedChanges)
                sb.Append('\n').Append("  - ... (+")
                    .Append((changes.Count - MaxListedChanges).ToString(CultureInfo.InvariantCulture))
                    .Append(" more)");
            return sb.ToString();
        }

        internal static ChangeVerdict EvaluateChange(
            string failureHeadline,
            string inconclusiveHeadline,
            Dictionary<string, Entry> before,
            Dictionary<string, Entry> after,
            DateTime sinceUtc,
            string dataRoot = null,
            Func<string, IReadOnlyList<LivePlayerProcess>> processProbe = null,
            DateTime? nowOverrideUtc = null)
        {
            var changes = Diff(before, after);
            if (changes.Count == 0) return ChangeVerdict.Unchanged;
            string root = string.IsNullOrEmpty(dataRoot) ? Paths.RealData : dataRoot;
            var live = CheckLivePlayer(root, sinceUtc, changes, processProbe, nowOverrideUtc);
            string headline = live.Seen ? inconclusiveHeadline : failureHeadline;
            string playerLine = "Live player: " + (live.Seen ? "seen — " : "") + live.Summary;
            string message = headline + "\n" + playerLine + "\n" + DescribeChanges(changes);
            return new ChangeVerdict(true, live.Seen, message);
        }

        /// <summary>
        /// Whether a live FFXU player used <paramref name="dataRoot"/> since <paramref name="sinceUtc"/>: a running player
        /// process on that folder started no later than the earliest changed file, or a fresh <c>Player.log</c> or
        /// <c>Player-prev.log</c>. EditMode never writes either log and never spawns a player on the real folder.
        /// </summary>
        internal static LivePlayerReport CheckLivePlayer(
            string dataRoot,
            DateTime sinceUtc,
            IReadOnlyList<Change> changes,
            Func<string, IReadOnlyList<LivePlayerProcess>> processProbe = null,
            DateTime? nowOverrideUtc = null)
        {
            DateTime nowUtc = nowOverrideUtc ?? DateTime.UtcNow;
            DateTime? logWriteUtc = TryLastWriteUtc(Path.Combine(dataRoot, "Player.log"));
            DateTime? prevLogWriteUtc = TryLastWriteUtc(Path.Combine(dataRoot, "Player-prev.log"));
            string logInfo = FormatLogInfo(logWriteUtc);
            if (sinceUtc == default || sinceUtc > nowUtc.AddSeconds(1))
                return new LivePlayerReport(false, "none seen (" + logInfo + ")");

            DateTime? earliestWriteUtc = EarliestChangeWriteUtc(changes);
            DateTime referenceUtc = earliestWriteUtc ?? nowUtc;
            IReadOnlyList<LivePlayerProcess> procs = processProbe != null
                ? processProbe(dataRoot)
                : FindRunningPlayers(dataRoot, nowUtc);
            if (procs != null)
            {
                for (int i = 0; i < procs.Count; i++)
                {
                    var p = procs[i];
                    if (p.StartUtc != default && p.StartUtc > referenceUtc.AddSeconds(1))
                        continue;
                    string started = p.StartUtc != default ? ", started " + FormatUtc(p.StartUtc) : "";
                    string summary = "PID " + p.Pid.ToString(CultureInfo.InvariantCulture)
                        + " (" + p.Name + started + "; " + logInfo + ")";
                    return new LivePlayerReport(true, summary);
                }
            }

            if (logWriteUtc is { } t && t >= sinceUtc.AddSeconds(-1))
                return new LivePlayerReport(true, "Player.log written at " + FormatUtc(t));

            if (prevLogWriteUtc is { } pt && pt >= sinceUtc.AddSeconds(-1))
                return new LivePlayerReport(true,
                    "Player-prev.log written at " + FormatUtc(pt) + " (" + logInfo + ")");

            return new LivePlayerReport(false, "none seen (" + logInfo + ")");
        }

        internal static bool IsFfxuPlayerName(string name) =>
            !string.IsNullOrEmpty(name) && name.StartsWith("FFXUnity", StringComparison.OrdinalIgnoreCase);

        internal static IReadOnlyList<LivePlayerProcess> FindRunningPlayers(string targetDataDir, DateTime nowUtc)
        {
            int selfPid = CurrentPid();
            if (Directory.Exists("/proc"))
            {
                string myUid = ReadRealUid("/proc/self/status");
                long bootSeconds = ReadBootTimeSeconds("/proc/stat");
                return FindRunningPlayersInProc("/proc", selfPid, myUid, bootSeconds, Paths.RealData, targetDataDir, nowUtc);
            }
            return FindRunningPlayersFallback(selfPid, Paths.RealData, targetDataDir);
        }

        /// <summary>
        /// Scans a Linux <c>/proc</c>-shaped tree for FFXU player processes owned by <paramref name="myUid"/> whose
        /// effective data folder (<c>--data-dir=</c>, else <c>FFXU_DATA_DIR</c>, else <paramref name="defaultDataDir"/>)
        /// matches <paramref name="targetDataDir"/>. Non-FFXUnity processes are skipped after checking <c>comm</c>; other
        /// users' processes are skipped after checking <c>Uid:</c> in <c>status</c>, without reading their <c>cmdline</c>
        /// or <c>environ</c>.
        /// </summary>
        internal static List<LivePlayerProcess> FindRunningPlayersInProc(
            string procRoot,
            int selfPid,
            string myUid,
            long bootUnixSeconds,
            string defaultDataDir,
            string targetDataDir,
            DateTime nowUtc)
        {
            var found = new List<LivePlayerProcess>();
            // Without our own UID we can't tell whose processes these are: read nobody's cmdline or environ.
            if (string.IsNullOrEmpty(procRoot) || !Directory.Exists(procRoot) || string.IsNullOrEmpty(targetDataDir)
                || string.IsNullOrEmpty(myUid))
                return found;
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(procRoot))
                {
                    string leaf = Path.GetFileName(dir);
                    if (!int.TryParse(leaf, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) || pid == selfPid)
                        continue;
                    try
                    {
                        string comm = ReadTrimmedText(Path.Combine(dir, "comm"));
                        if (!IsFfxuPlayerName(comm)) continue;

                        string uid = ReadRealUid(Path.Combine(dir, "status"));
                        if (!string.Equals(uid, myUid, StringComparison.Ordinal)) continue;

                        string[] args = ReadNullSeparated(Path.Combine(dir, "cmdline"));
                        if (args == null || args.Length == 0) continue; // kernel thread or zombie

                        string explicitDir = FindLastArg(args, "data-dir");
                        if (string.IsNullOrEmpty(explicitDir))
                            explicitDir = ReadEnvVar(Path.Combine(dir, "environ"), "FFXU_DATA_DIR");

                        string effectiveDir;
                        if (!string.IsNullOrEmpty(explicitDir))
                        {
                            if (!Path.IsPathRooted(explicitDir)) continue;
                            effectiveDir = Path.GetFullPath(explicitDir);
                        }
                        else
                        {
                            effectiveDir = defaultDataDir;
                        }
                        if (string.IsNullOrEmpty(effectiveDir) || !Paths.SameDirectory(effectiveDir, targetDataDir))
                            continue;

                        DateTime startUtc = ReadProcStartUtc(Path.Combine(dir, "stat"), bootUnixSeconds, nowUtc);
                        found.Add(new LivePlayerProcess(pid, comm, startUtc));
                    }
                    catch (Exception)
                    {
                        // Process exited or became inaccessible mid-scan; the guard itself must never throw.
                    }
                }
            }
            catch (Exception) { /* /proc unreadable: fall back to the Player.log checks */ }
            return found;
        }

        private static List<LivePlayerProcess> FindRunningPlayersFallback(int selfPid, string defaultDataDir, string targetDataDir)
        {
            var found = new List<LivePlayerProcess>();
            if (string.IsNullOrEmpty(defaultDataDir) || !Paths.SameDirectory(defaultDataDir, targetDataDir))
                return found;
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch (Exception) { return found; }
            for (int i = 0; i < all.Length; i++)
            {
                using (var p = all[i])
                {
                    try
                    {
                        if (p.Id == selfPid) continue;
                        string name = p.ProcessName;
                        if (!IsFfxuPlayerName(name)) continue;
                        DateTime startUtc = default;
                        try { startUtc = p.StartTime.ToUniversalTime(); } catch (Exception) { }
                        found.Add(new LivePlayerProcess(p.Id, name, startUtc));
                    }
                    catch (Exception) { }
                }
            }
            return found;
        }

        private static int CurrentPid()
        {
            try { using var p = Process.GetCurrentProcess(); return p.Id; }
            catch (Exception) { return -1; }
        }

        private static string ReadTrimmedText(string path)
        {
            if (!File.Exists(path)) return null;
            return File.ReadAllText(path, Encoding.UTF8).Trim();
        }

        private static string ReadRealUid(string statusPath)
        {
            if (!File.Exists(statusPath)) return null;
            foreach (string line in File.ReadLines(statusPath))
            {
                if (!line.StartsWith("Uid:", StringComparison.Ordinal)) continue;
                string[] parts = line.Substring(4).Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
                return parts.Length > 0 ? parts[0] : null;
            }
            return null;
        }

        private static long ReadBootTimeSeconds(string procStatPath)
        {
            try
            {
                if (!File.Exists(procStatPath)) return 0;
                foreach (string line in File.ReadLines(procStatPath))
                {
                    if (!line.StartsWith("btime ", StringComparison.Ordinal)) continue;
                    string rest = line.Substring(6).Trim();
                    return long.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out long btime) ? btime : 0;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return 0;
        }

        private static string[] ReadNullSeparated(string path)
        {
            if (!File.Exists(path)) return null;
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) return Array.Empty<string>();
            var list = new List<string>();
            int start = 0;
            for (int i = 0; i <= bytes.Length; i++)
            {
                if (i < bytes.Length && bytes[i] != 0) continue;
                int len = i - start;
                if (len > 0) list.Add(Encoding.UTF8.GetString(bytes, start, len));
                start = i + 1;
            }
            return list.ToArray();
        }

        private static string FindLastArg(string[] args, string name)
        {
            string prefix = "--" + name + "=";
            for (int i = args.Length - 1; i >= 1; i--)
            {
                if (args[i].StartsWith(prefix, StringComparison.Ordinal))
                    return args[i].Substring(prefix.Length);
            }
            return null;
        }

        private static string ReadEnvVar(string environPath, string key)
        {
            try
            {
                string[] entries = ReadNullSeparated(environPath);
                if (entries == null) return null;
                string prefix = key + "=";
                for (int i = 0; i < entries.Length; i++)
                {
                    if (entries[i].StartsWith(prefix, StringComparison.Ordinal))
                        return entries[i].Substring(prefix.Length);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return null;
        }

        private static DateTime ReadProcStartUtc(string statPath, long bootUnixSeconds, DateTime nowUtc)
        {
            if (bootUnixSeconds <= 0) return default;
            try
            {
                if (!File.Exists(statPath)) return default;
                string stat = File.ReadAllText(statPath, Encoding.UTF8);
                int close = stat.LastIndexOf(')');
                if (close < 0 || close + 2 >= stat.Length) return default;
                string[] fields = stat.Substring(close + 2).Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
                // Field 3 (state) is index 0; field 22 (starttime in clock ticks since boot) is index 19.
                if (fields.Length <= 19) return default;
                if (!long.TryParse(fields[19], NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) || ticks < 0)
                    return default;
                DateTime startUtc = UnixEpochUtc.AddSeconds(bootUnixSeconds + ticks / 100.0);
                return startUtc <= nowUtc.AddMinutes(5) ? startUtc : default;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
            {
                return default;
            }
        }

        private static DateTime? EarliestChangeWriteUtc(IReadOnlyList<Change> changes)
        {
            if (changes == null || changes.Count == 0) return null;
            DateTime? earliest = null;
            for (int i = 0; i < changes.Count; i++)
            {
                var after = changes[i].After;
                if (!after.Exists || after.Unreadable || after.LastWriteUtc == default) continue;
                if (earliest == null || after.LastWriteUtc < earliest.Value) earliest = after.LastWriteUtc;
            }
            return earliest;
        }

        private static DateTime? TryLastWriteUtc(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists ? info.LastWriteTimeUtc : (DateTime?)null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        }

        private static string FormatLogInfo(DateTime? logWriteUtc) =>
            logWriteUtc is { } t ? "Player.log last written " + FormatUtc(t) : "Player.log missing";

        internal static string FormatUtc(DateTime utc) =>
            utc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";

        internal static string FormatUtcWithMs(DateTime utc) =>
            utc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " UTC";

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

        [ThreadStatic] private static byte[] _bytes;

        private static void Add(Dictionary<string, Entry> map, string root, string relative)
        {
            string path = Path.Combine(root, relative);
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) { map[relative] = Entry.Missing; return; }
                DateTime mtimeUtc = info.LastWriteTimeUtc;
                long length = info.Length;
                if (length > MaxHashBytes)
                {
                    map[relative] = new Entry(true, false, length, mtimeUtc, "stat:" + length + ":" + mtimeUtc.Ticks);
                    return;
                }
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 1);
                // one byte more than the limit: a file that grew past it since it was measured reads as another
                var bytes = _bytes ??= new byte[MaxHashBytes + 1];
                int count = 0;
                for (int n; count < bytes.Length && (n = stream.Read(bytes, count, bytes.Length - count)) > 0;) count += n;
                string hash = count == 0 ? "empty" : UnityEngine.Hash128.Compute(bytes, 0, count).ToString();
                map[relative] = new Entry(true, false, count, mtimeUtc, hash);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                map[relative] = Entry.UnreadableEntry;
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
            RealDataIsolation.AssertUnchanged(RealDataIsolation.RunHeadline, RealDataIsolation.RunLiveHeadline,
                RealDataIsolation.Baseline, RealDataSnapshot.All(), RealDataIsolation.RunStartUtc);
        }

        [Test]
        public void NoLivePlayerIsSeenBeforeTheEpochOrInTheFarFuture()
        {
            Assert.That(RealDataSnapshot.CheckLivePlayer(Paths.RealData, default, null).Seen, Is.False);
            Assert.That(RealDataSnapshot.CheckLivePlayer(Paths.RealData, DateTime.UtcNow.AddYears(1), null).Seen,
                Is.False);
        }

        [Test]
        public void FailureMessageNamesFileOldAndNewSizeMtimeAndLivePlayerStatus()
        {
            string fakeDir = Path.Combine(Path.GetTempPath(), "ffxu-guard-msg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fakeDir);
            try
            {
                DateTime now = new DateTime(2026, 12, 13, 12, 10, 0, DateTimeKind.Utc);
                DateTime since = now.AddSeconds(-2);
                DateTime oldMtime = new DateTime(2026, 12, 13, 11, 50, 12, DateTimeKind.Utc);
                DateTime newMtime = new DateTime(2026, 12, 13, 12, 9, 59, DateTimeKind.Utc);
                DateTime staleLogMtime = new DateTime(2026, 12, 13, 11, 55, 30, DateTimeKind.Utc);

                string settingsPath = Path.Combine(fakeDir, "settings.json");
                string logPath = Path.Combine(fakeDir, "Player.log");
                File.WriteAllText(logPath, "old log\n");
                File.SetLastWriteTimeUtc(logPath, staleLogMtime);
                File.WriteAllText(settingsPath, "{\"Speed\":1}");
                File.SetLastWriteTimeUtc(settingsPath, oldMtime);

                var before = RealDataSnapshot.Settings(fakeDir);

                File.WriteAllText(settingsPath, "{\"Speed\":2,\"ShowFps\":true}");
                File.SetLastWriteTimeUtc(settingsPath, newMtime);

                var after = RealDataSnapshot.Settings(fakeDir);

                var verdict = RealDataSnapshot.EvaluateChange(
                    "a test changed the machine's real settings files",
                    "the real settings changed while a live FFXU player was active on the real data folder",
                    before, after, since, fakeDir,
                    _ => Array.Empty<RealDataSnapshot.LivePlayerProcess>(), now);

                Assert.That(verdict.Changed, Is.True);
                Assert.That(verdict.Inconclusive, Is.False, "must stay a hard failure when no live player is active");
                Assert.That(verdict.Message, Does.Contain("settings.json"));
                Assert.That(verdict.Message, Does.Contain("11 B"));
                Assert.That(verdict.Message, Does.Contain("26 B"));
                Assert.That(verdict.Message, Does.Contain("11:50:12"));
                Assert.That(verdict.Message, Does.Contain("12:09:59"));
                Assert.That(verdict.Message, Does.Contain("none seen"));
                Assert.That(verdict.Message, Does.Contain("11:55:30"));
            }
            finally
            {
                if (Directory.Exists(fakeDir)) Directory.Delete(fakeDir, true);
            }
        }

        [Test]
        public void LivePlayerWritingSettingsWithoutFreshLogLineIsDetected()
        {
            string fakeRoot = Path.Combine(Path.GetTempPath(), "ffxu-guard-live-" + Guid.NewGuid().ToString("N"));
            string fakeData = Path.Combine(fakeRoot, "data");
            string fakeProc = Path.Combine(fakeRoot, "proc");
            Directory.CreateDirectory(fakeData);
            Directory.CreateDirectory(fakeProc);
            try
            {
                DateTime bootUtc = new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc);
                long bootSec = (long)(bootUtc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                DateTime playerStart = new DateTime(2026, 12, 13, 11, 30, 0, DateTimeKind.Utc);
                DateTime staleLogMtime = new DateTime(2026, 12, 13, 11, 50, 0, DateTimeKind.Utc);
                DateTime oldMtime = new DateTime(2026, 12, 13, 11, 45, 0, DateTimeKind.Utc);
                DateTime newMtime = new DateTime(2026, 12, 13, 12, 4, 18, DateTimeKind.Utc);
                DateTime since = new DateTime(2026, 12, 13, 12, 4, 17, DateTimeKind.Utc);
                DateTime now = new DateTime(2026, 12, 13, 12, 4, 19, DateTimeKind.Utc);

                string settingsPath = Path.Combine(fakeData, "settings.json");
                string logPath = Path.Combine(fakeData, "Player.log");
                File.WriteAllText(logPath, "old startup line\n");
                File.SetLastWriteTimeUtc(logPath, staleLogMtime);
                File.WriteAllText(settingsPath, "{\"Speed\":1}");
                File.SetLastWriteTimeUtc(settingsPath, oldMtime);

                var before = RealDataSnapshot.Settings(fakeData);

                // Silent settings write (like OptionsPanel.FlushSave): settings.json changes, Player.log stays old.
                File.WriteAllText(settingsPath, "{\"Speed\":4,\"SettingsPage\":2}");
                File.SetLastWriteTimeUtc(settingsPath, newMtime);

                var after = RealDataSnapshot.Settings(fakeData);

                WriteFakeProcEntry(fakeProc, 42420, "FFXUnity.x86_64", "1000",
                    new[] { "./linux64/FFXUnity.x86_64", "--language=en" }, null,
                    (long)((playerStart - bootUtc).TotalSeconds * 100));

                var verdict = RealDataSnapshot.EvaluateChange(
                    "a test changed the machine's real settings files",
                    "the real settings changed while a live FFXU player was active on the real data folder",
                    before, after, since, fakeData,
                    dir => RealDataSnapshot.FindRunningPlayersInProc(fakeProc, 99999, "1000", bootSec, fakeData, dir, now),
                    now);

                Assert.That(verdict.Changed, Is.True);
                Assert.That(verdict.Inconclusive, Is.True,
                    "a live FFXU player targeting this data folder must turn a silent settings write into Inconclusive");
                Assert.That(verdict.Message, Does.Contain("settings.json"));
                Assert.That(verdict.Message, Does.Contain("11 B"));
                Assert.That(verdict.Message, Does.Contain("28 B"));
                Assert.That(verdict.Message, Does.Contain("11:45:00"));
                Assert.That(verdict.Message, Does.Contain("12:04:18"));
                Assert.That(verdict.Message, Does.Contain("PID 42420"));
                Assert.That(verdict.Message, Does.Contain("FFXUnity.x86_64"));
                Assert.That(verdict.Message, Does.Contain("11:30:00"));
                Assert.That(verdict.Message, Does.Contain("11:50:00"));
            }
            finally
            {
                if (Directory.Exists(fakeRoot)) Directory.Delete(fakeRoot, true);
            }
        }

        [Test]
        public void IsolatedOtherUserOrLaterStartedPlayerDoesNotMaskRealSettingsWrite()
        {
            string fakeRoot = Path.Combine(Path.GetTempPath(), "ffxu-guard-neg-" + Guid.NewGuid().ToString("N"));
            string fakeData = Path.Combine(fakeRoot, "data");
            string otherData = Path.Combine(fakeRoot, "isolated-run");
            string fakeProc = Path.Combine(fakeRoot, "proc");
            Directory.CreateDirectory(fakeData);
            Directory.CreateDirectory(otherData);
            Directory.CreateDirectory(fakeProc);
            try
            {
                DateTime bootUtc = new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc);
                long bootSec = (long)(bootUtc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                DateTime oldStart = new DateTime(2026, 12, 13, 11, 30, 0, DateTimeKind.Utc);
                DateTime staleLogMtime = new DateTime(2026, 12, 13, 11, 50, 0, DateTimeKind.Utc);
                DateTime oldMtime = new DateTime(2026, 12, 13, 11, 45, 0, DateTimeKind.Utc);
                DateTime newMtime = new DateTime(2026, 12, 13, 12, 4, 18, DateTimeKind.Utc);
                DateTime laterStart = new DateTime(2026, 12, 13, 12, 4, 25, DateTimeKind.Utc);
                DateTime since = new DateTime(2026, 12, 13, 12, 4, 17, DateTimeKind.Utc);
                DateTime now = new DateTime(2026, 12, 13, 12, 4, 26, DateTimeKind.Utc);

                string settingsPath = Path.Combine(fakeData, "settings.json");
                string logPath = Path.Combine(fakeData, "Player.log");
                File.WriteAllText(logPath, "old log\n");
                File.SetLastWriteTimeUtc(logPath, staleLogMtime);
                File.WriteAllText(settingsPath, "{\"Speed\":1}");
                File.SetLastWriteTimeUtc(settingsPath, oldMtime);

                var before = RealDataSnapshot.Settings(fakeData);

                File.WriteAllText(settingsPath, "{\"Speed\":8}");
                File.SetLastWriteTimeUtc(settingsPath, newMtime);

                var after = RealDataSnapshot.Settings(fakeData);

                // 1) Isolated tmc/xleft player with --data-dir pointing elsewhere.
                WriteFakeProcEntry(fakeProc, 1001, "FFXUnity.x86_64", "1000",
                    new[] { "./FFXUnity.x86_64", "--data-dir=" + otherData }, null,
                    (long)((oldStart - bootUtc).TotalSeconds * 100));
                // 2) Isolated player with FFXU_DATA_DIR in environ pointing elsewhere.
                WriteFakeProcEntry(fakeProc, 1002, "FFXUnity.x86_64", "1000",
                    new[] { "./FFXUnity.x86_64" }, new[] { "FFXU_DATA_DIR=" + otherData },
                    (long)((oldStart - bootUtc).TotalSeconds * 100));
                // 3) Another user's FFXUnity process (different UID: skipped before cmdline/environ).
                WriteFakeProcEntry(fakeProc, 1003, "FFXUnity.x86_64", "2000",
                    new[] { "./FFXUnity.x86_64" }, null,
                    (long)((oldStart - bootUtc).TotalSeconds * 100));
                // 4) Unity Editor (not FFXUnity).
                WriteFakeProcEntry(fakeProc, 1004, "Unity", "1000",
                    new[] { "/opt/Unity", "-batchmode" }, null,
                    (long)((oldStart - bootUtc).TotalSeconds * 100));
                // 5) FFXUnity targeting fakeData, but started AFTER settings.json was written.
                WriteFakeProcEntry(fakeProc, 1005, "FFXUnity.x86_64", "1000",
                    new[] { "./FFXUnity.x86_64" }, null,
                    (long)((laterStart - bootUtc).TotalSeconds * 100));

                var matchedProcs = RealDataSnapshot.FindRunningPlayersInProc(fakeProc, 99999, "1000", bootSec, fakeData, fakeData, now);
                Assert.That(matchedProcs.Count, Is.EqualTo(1),
                    "only PID 1005 targets fakeData; isolated, other-user, and editor processes must be excluded");
                Assert.That(matchedProcs[0].Pid, Is.EqualTo(1005));

                var verdict = RealDataSnapshot.EvaluateChange(
                    "a test changed the machine's real settings files",
                    "the real settings changed while a live FFXU player was active on the real data folder",
                    before, after, since, fakeData,
                    _ => matchedProcs,
                    now);

                Assert.That(verdict.Changed, Is.True);
                Assert.That(verdict.Inconclusive, Is.False,
                    "isolated, other-user, editor, or later-started processes must not mask a real settings write");
                Assert.That(verdict.Message, Does.Contain("none seen"));
            }
            finally
            {
                if (Directory.Exists(fakeRoot)) Directory.Delete(fakeRoot, true);
            }
        }

        [Test]
        public void RotatedPlayerPrevLogInWindowIsDetectedAsLivePlayer()
        {
            string fakeDir = Path.Combine(Path.GetTempPath(), "ffxu-guard-prevlog-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fakeDir);
            try
            {
                DateTime since = new DateTime(2026, 12, 13, 12, 47, 3, DateTimeKind.Utc);
                DateTime prevLogMtime = new DateTime(2026, 12, 13, 12, 47, 4, DateTimeKind.Utc);
                DateTime now = new DateTime(2026, 12, 13, 12, 47, 9, DateTimeKind.Utc);

                string storeDir = Path.Combine(fakeDir, "mod-stores");
                Directory.CreateDirectory(storeDir);
                var before = RealDataSnapshot.All(fakeDir);

                File.WriteAllText(Path.Combine(storeDir, "demo.json"), "{\"k\":1}");
                File.WriteAllText(Path.Combine(fakeDir, "Player-prev.log"), "shutdown\n");
                File.SetLastWriteTimeUtc(Path.Combine(fakeDir, "Player-prev.log"), prevLogMtime);

                var after = RealDataSnapshot.All(fakeDir);
                var verdict = RealDataSnapshot.EvaluateChange(
                    "the EditMode run changed the machine's real data folder",
                    "the real data folder changed while a live FFXU player was active on it",
                    before, after, since, fakeDir,
                    _ => Array.Empty<RealDataSnapshot.LivePlayerProcess>(), now);

                Assert.That(verdict.Changed, Is.True);
                Assert.That(verdict.Inconclusive, Is.True);
                Assert.That(verdict.Message, Does.Contain("Player-prev.log written at"));
                Assert.That(verdict.Message, Does.Contain("12:47:04"));
                Assert.That(verdict.Message, Does.Contain("demo.json"));
                Assert.That(verdict.Message, Does.Contain("7 B"));
            }
            finally
            {
                if (Directory.Exists(fakeDir)) Directory.Delete(fakeDir, true);
            }
        }

        private static void WriteFakeProcEntry(
            string procRoot, int pid, string comm, string uid, string[] cmdline, string[] environ, long startTicks)
        {
            string dir = Path.Combine(procRoot, pid.ToString(CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "comm"), comm + "\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir, "status"), "Name:\t" + comm + "\nUid:\t" + uid + "\t" + uid + "\t" + uid + "\t" + uid + "\n", Encoding.UTF8);
            if (cmdline != null)
            {
                string joined = string.Join("\0", cmdline) + "\0";
                File.WriteAllBytes(Path.Combine(dir, "cmdline"), Encoding.UTF8.GetBytes(joined));
            }
            if (environ != null)
            {
                string joined = string.Join("\0", environ) + "\0";
                File.WriteAllBytes(Path.Combine(dir, "environ"), Encoding.UTF8.GetBytes(joined));
            }
            // /proc/<pid>/stat: pid (comm) state f4..f21 starttime (field 22 = index 19 after ') ')
            var stat = new StringBuilder();
            stat.Append(pid.ToString(CultureInfo.InvariantCulture)).Append(" (").Append(comm).Append(") S");
            for (int f = 4; f <= 21; f++) stat.Append(" 0");
            stat.Append(' ').Append(startTicks.ToString(CultureInfo.InvariantCulture)).Append(" 0\n");
            File.WriteAllText(Path.Combine(dir, "stat"), stat.ToString(), Encoding.UTF8);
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