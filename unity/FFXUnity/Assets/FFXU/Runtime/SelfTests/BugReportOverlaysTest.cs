// FFXU (lane B183, minimap-2): live self-test verifying Insert opens and Ctrl+Enter files a bug report
// over every overlay (minimap, enlarged room map, room graph, Esc menu, game field menu).
#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-bug-report-overlays --devsave=7 --assume-focus</c>. Drives real virtual InputSystem keys
    /// (<c>Insert</c>, text input, <c>Esc</c>, <c>Ctrl+Enter</c>) over:
    /// <list type="number">
    /// <item>Field with minimap shown,</item>
    /// <item>Enlarged room map (<c>M</c>) — checks <c>Esc</c> cancels the box without closing the map, then files a report,</item>
    /// <item>Room graph (<c>~</c> › Room graph) — checks <c>pc-report-layer</c> paints above <c>room-graph-layer</c>, then files a report,</item>
    /// <item>Esc menu (PC pause menu) — checks box opens and files a report while menu stays open,</item>
    /// <item>Game field menu (Triangle) — checks box opens and files a report.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1118)]
    internal sealed class BugReportOverlaysTest : MonoBehaviour
    {
        private const double StepLimit = 10.0;
        private const double LoadLimit = 30.0;

        private readonly SelfTestInput _input = new SelfTestInput();
        private readonly SelfTestProgress _stall = new("BugReportOverlays");
        private bool _finished;
        private int _waitSerial;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-bug-report-overlays"))
                new GameObject("Bug report overlays self-test").AddComponent<BugReportOverlaysTest>();
        }

        private void Start()
        {
            BugReports.AllowKeyForSelfTest = true;
            StartCoroutine(Run());
        }

        private void OnDestroy()
        {
            BugReports.AllowKeyForSelfTest = false;
            _input.Dispose();
        }

        private static void Say(string what) => Debug.Log($"ffx selftest bug-report-overlays: {what}");

        private IEnumerator Tap(Key key) => _input.Tap(key);

        private IEnumerator PressChord(params Key[] keys)
        {
            _input.Press(keys);
            yield return _input.WaitSeconds(SelfTestInput.DefaultHoldSeconds);
            _input.ReleaseKeys();
            yield return _input.WaitSeconds(SelfTestInput.DefaultReleaseSeconds);
        }

        private IEnumerator TypeText(string text)
        {
            var kb = _input.EnsureKeyboard();
            kb.MakeCurrent();
            var focused = Ui.Instance?.GetComponent<UIDocument>()?.rootVisualElement?.panel?.focusController?.focusedElement as VisualElement;
            if (focused == null)
            {
                Finish(false, "bug report input did not hold keyboard focus");
                yield break;
            }
            var target = focused.Q<TextElement>() ?? focused;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                var im = new UnityEngine.Event { type = EventType.KeyDown, character = ch, keyCode = KeyCode.None };
                using (var evt = KeyDownEvent.GetPooled(im))
                {
                    evt.target = target;
                    target.SendEvent(evt);
                }
            }
            yield return null;
        }

        private IEnumerator WaitUntil(Func<bool> condition, string step, double limit = StepLimit)
        {
            int serial = ++_waitSerial;
            while (!condition())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, step, serial, limit, $"{step} to complete"))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                yield return null;
            }
        }

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading
            && Ui.Instance is { Pause: { Warm: true } }
            && MapView.Instance is { Showing: true }
            && BugReports.Instance != null;

        private IEnumerator OpenAndFile(BugReports reports, string label, string note, Func<bool> overlayStillOpen, VisualElement? overlayLayer)
        {
            int before = reports.ReportCount;
            yield return Tap(Key.Insert);
            yield return WaitUntil(() => reports.Shown, $"{label}: Insert to open bug report box");
            if (_finished) yield break;

            if (!overlayStillOpen())
            {
                Finish(false, $"{label}: overlay closed when Insert opened the bug report box");
                yield break;
            }
            if (reports.LayerForTest is not { parent: { } parent } reportLayer)
            {
                Finish(false, $"{label}: bug report layer missing from UI root");
                yield break;
            }
            if (overlayLayer != null && overlayLayer.parent == parent && parent.IndexOf(reportLayer) <= parent.IndexOf(overlayLayer))
            {
                Finish(false, $"{label}: pc-report-layer ({parent.IndexOf(reportLayer)}) is behind {overlayLayer.name} ({parent.IndexOf(overlayLayer)})");
                yield break;
            }

            yield return TypeText(note);
            if (_finished) yield break;
            if (reports.TypedText != note)
            {
                Finish(false, $"{label}: typed text mismatch (expected '{note}', got '{reports.TypedText}')");
                yield break;
            }

            // Wait for map picture task to trigger on frame +3 before filing, then submit via Ctrl+Enter.
            for (int i = 0; i < 6; i++) yield return null;
            yield return PressChord(Key.LeftCtrl, Key.Enter);
            yield return WaitUntil(() => reports.ReportCount > before && !reports.Busy, $"{label}: Ctrl+Enter to file bug report", 20.0);
            if (_finished) yield break;

            if (reports.LastError.Length != 0)
            {
                Finish(false, $"{label}: report failed: {reports.LastError}");
                yield break;
            }
            string folder = reports.LastFolder;
            if (string.IsNullOrEmpty(folder)
                || !File.Exists(Path.Combine(folder, BugReportFiles.MarkdownFile))
                || !File.Exists(Path.Combine(folder, BugReportFiles.ScreenshotFile))
                || !File.Exists(Path.Combine(folder, BugReportFiles.SnapshotFile)))
            {
                Finish(false, $"{label}: report files missing in '{folder}'");
                yield break;
            }
            string md = File.ReadAllText(Path.Combine(folder, BugReportFiles.MarkdownFile));
            if (!md.Contains(note, StringComparison.Ordinal))
            {
                Finish(false, $"{label}: report.md did not contain typed note");
                yield break;
            }
            if (!overlayStillOpen())
            {
                Finish(false, $"{label}: Ctrl+Enter closed the underlying overlay");
                yield break;
            }
            Say($"ok   {label}: filed {BugReportFiles.Shown(Paths.Data, folder)}");
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            double readySince = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "the field with minimap never settled"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, $"the game failed: {error}"); yield break; }
                if (_stall.Check(now, "boot", 0, SelfTestProgress.BootStallSeconds, "field + minimap ready"))
                { Finish(false, _stall.Message); yield break; }
                if (Ready()) { if (readySince < 0) readySince = now; } else readySince = -1;
                if (readySince >= 0 && now - readySince > 2.0) break;
                yield return null;
            }

            var host = GameHost.Instance!;
            var ui = Ui.Instance!;
            var map = MapView.Instance!;
            var reports = BugReports.Instance!;

            // 1. Minimap normal (small corner minimap).
            yield return OpenAndFile(reports, "minimap-small", "overlay test: minimap small", () => !MapView.Active, null);
            if (_finished) yield break;

            // 2. Enlarged room map (M): verify Esc cancels bug report without closing map, then Ctrl+Enter files report.
            yield return Tap(Key.M);
            yield return WaitUntil(() => map.State.Current == MapOpenState.Phase.Open && MapView.Active, "M to enlarge room map");
            if (_finished) yield break;
            yield return Tap(Key.Insert);
            yield return WaitUntil(() => reports.Shown, "enlarged-map: Insert to open bug report box");
            if (_finished) yield break;
            yield return Tap(Key.Escape);
            yield return WaitUntil(() => !reports.Open && !BugReports.Active, "enlarged-map: Esc to cancel bug report box");
            if (_finished) yield break;
            for (int i = 0; i < 3; i++) yield return null;
            if (!MapView.Active || map.State.Current != MapOpenState.Phase.Open)
            { Finish(false, "enlarged-map: Esc on bug report box leaked and closed the enlarged map"); yield break; }
            Say("ok   enlarged-map: Esc cancelled box while keeping map enlarged");

            yield return OpenAndFile(reports, "map-enlarged", "overlay test: map enlarged",
                () => MapView.Active && map.State.Current == MapOpenState.Phase.Open,
                ui.OverlayRoot?.Q("map"));
            if (_finished) yield break;

            // Close enlarged room map with Esc.
            yield return Tap(Key.Escape);
            yield return WaitUntil(() => !MapView.Active && !host.Captured, "Esc to close enlarged room map");
            if (_finished) yield break;

            // 3. Room graph (~ -> Room graph).
            if (DebugLauncher.Instance is not { } launcher || RoomGraphView.Instance is not { } graph)
            { Finish(false, "DebugLauncher or RoomGraphView not installed"); yield break; }
            yield return Tap(Key.Backquote);
            yield return WaitUntil(() => launcher.IsOpen, "~ to open debug launcher");
            if (_finished) yield break;
            int entries = LauncherEntries.Entries.Count;
            for (int step = 0; step <= entries && (uint)launcher.Cursor < (uint)entries && LauncherEntries.Entries[launcher.Cursor].Id != "room-graph"; step++)
                yield return Tap(Key.DownArrow);
            if ((uint)launcher.Cursor >= (uint)entries || LauncherEntries.Entries[launcher.Cursor].Id != "room-graph")
            { Finish(false, "could not select room-graph in debug launcher"); yield break; }
            yield return Tap(Key.Enter);
            yield return WaitUntil(() => graph.IsOpen, "Enter to open room graph");
            if (_finished) yield break;
            yield return WaitUntil(() => !string.IsNullOrEmpty(graph.LoadError) || (!graph.IsLoading && graph.Model != null),
                "room graph to load", LoadLimit);
            if (_finished) yield break;
            if (!string.IsNullOrEmpty(graph.LoadError)) { Finish(false, $"room graph load error: {graph.LoadError}"); yield break; }

            yield return OpenAndFile(reports, "room-graph", "overlay test: room graph",
                () => graph.IsOpen,
                ui.OverlayRoot?.Q("room-graph-layer"));
            if (_finished) yield break;

            // Close room graph with Esc.
            yield return Tap(Key.Escape);
            yield return WaitUntil(() => !graph.IsOpen && !RoomGraphView.Open && !host.Captured, "Esc to close room graph");
            if (_finished) yield break;

            // 4. Esc menu (PC pause menu).
            yield return Tap(Key.Escape);
            yield return WaitUntil(() => ui.Pause.Blocking, "Esc to open PC pause menu");
            if (_finished) yield break;
            yield return OpenAndFile(reports, "esc-menu", "overlay test: esc menu",
                () => ui.Pause.Blocking,
                ui.Pause.Layer);
            if (_finished) yield break;
            yield return Tap(Key.Escape);
            yield return WaitUntil(() => !ui.Pause.Blocking, "Esc to close PC pause menu");
            if (_finished) yield break;

            // 5. Game field menu (Triangle).
            for (int attempt = 0; attempt < 4 && (host.View.Current?.Menus.MainMask ?? 0) == 0; attempt++)
            {
                SelfTestInput.TapIfIdle(host, GameInput.TriangleAction, 2);
                yield return _input.WaitSeconds(0.6);
            }
            yield return WaitUntil(() => (host.View.Current?.Menus.MainMask ?? 0) != 0, "Triangle to open game field menu");
            if (_finished) yield break;
            yield return _input.WaitSeconds(0.4);
            yield return OpenAndFile(reports, "game-menu", "overlay test: game menu",
                () => (host.View.Current?.Menus.MainMask ?? 0) != 0,
                null);
            if (_finished) yield break;

            Finish(true, "filed 5 reports via Insert/Ctrl+Enter over minimap, enlarged room map, room graph, Esc menu, and game field menu");
        }

        private void Finish(bool pass, string why)
        {
            if (_finished) return;
            _finished = true;
            BugReports.AllowKeyForSelfTest = false;
            _input.Dispose();
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-bug-report-overlays: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(0.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
