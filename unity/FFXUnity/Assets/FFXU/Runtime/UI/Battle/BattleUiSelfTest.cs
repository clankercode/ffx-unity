#nullable enable
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using FFXU.Api;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// The battle UI's player check: <c>--selftest-battle-ui --devsave=7 [--battle=F,G,N]</c> fights a battle to its
    /// end through the game's own input and checks the turn order bar, the names and the results on the way.
    /// <c>--battle-ui-shots=DIR</c> saves a picture of each stage; <c>--battle-ui-cost</c> measures what the bar and
    /// its avatars cost per frame at 60 frames a second while a target is chosen (the frame's GPU and main-thread
    /// time with the bar against without it, and the time and the allocations of the bar's own code).
    /// <c>--battle-ui-sequence</c> saves the acting battler's avatar over consecutive frames of its action as one
    /// contact sheet, and logs which of those frames redrew it.
    /// </summary>
    internal sealed class BattleUiSelfTest : MonoBehaviour
    {
        private const double Segment = 4;
        private const int Segments = 10;
        private int _phase, _frame, _taps, _shots, _resultState = -1;
        private double _entered, _started, _readySince = -1, _nextTap, _segmentAt;
        private string? _shotDir;
        private bool _finish, _cost, _sequence, _sawCount, _sawLetters, _sawTarget;
        private string _summary = "";
        // the cost measurement
        private int _segment = -1, _n;
        private double _gpuSum, _mainSum, _frameSum;
        private long _allocSum, _ownTicks, _ownAlloc;
        private readonly double[] _gpu = new double[2], _main = new double[2], _frameMs = new double[2], _alloc = new double[2];
        private readonly int[] _segments = new int[2];
        private double _own, _ownBytes;
        private ProfilerRecorder _gpuRecorder, _mainRecorder, _allocRecorder;
        private readonly FrameTiming[] _timings = new FrameTiming[1];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-battle-ui")) return;
            new GameObject("Battle UI check").AddComponent<BattleUiSelfTest>();
        }

        private void Awake()
        {
            _shotDir = GameSettings.Arg("battle-ui-shots");
            _cost = GameSettings.Flag("battle-ui-cost");
            _sequence = GameSettings.Flag("battle-ui-sequence");
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void OnDestroy()
        {
            _gpuRecorder.Dispose(); _mainRecorder.Dispose(); _allocRecorder.Dispose();
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            var data = BattleData.Shared;
            if (now - _started > GameSettings.Int("selftest-timeout", 240))
            { Finish(false, $"timed out in phase {_phase} (battle {host.View.Current?.World.Battle}, results {host.View.Current?.Menus.BattleEnd.Open}, taps {_taps})"); return; }
            if (host.Game == null || host.View.Current is not { } s || BattleHudView.Current is not { } hud) return;
            _frame++;
            var end = s.Menus.BattleEnd;
            if (_sequence && _shotDir != null && !_sheetDone && (_sheet != null || _phase == 3 && data.View.ActingActor != BattleView.NoActor))
                Sequence(hud);
            switch (_phase)
            {
                case 0 when FieldReady(s, now) && _frame > 30:
                    string[] parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue the battle"); break; }
                    Next(now); break;
                // the command window is open: the bar shows the order with the chooser on top
                case 1 when s.World.Battle && WorldReady(s) && ui.Battle.Commands.Cursor >= 0 && hud.Bar.Rows > 0 && hud.Bar.Animating == 0
                    && now - _entered > 1.5 && (hud.Portraits.Pending + hud.Portraits.Settling == 0 || now - _entered > 25):
                    if (!CheckBar(s, ui, hud, data, out string why)) { Finish(false, why); break; }
                    Shot("bar-choosing");
                    Tap(host, now); Next(now); break;
                // the cost is measured while a target is chosen: both live avatars are drawn then
                case 10: Cost(hud, now); break;
                case 11 when now - _entered > 0.5 && hud.Bar.Animating == 0: Tap(host, now); _phase = 3; _entered = now; break;
                // the target is being chosen: its row is marked and its avatar live
                case 2 when s.Menus.BattleTarget.Open && ui.Battle.TargetOpen && hud.Bar.Animating == 0 && now - _entered > 0.8
                    && (hud.Portraits.Pending == 0 || now - _entered > 10):
                    int aimed = 0;
                    for (int k = 0; k < hud.Bar.Model.Count; k++) if (hud.Bar.Model.Rows[k].Target) aimed++;
                    if (aimed == 0) { Finish(false, $"no row is marked as the target ({ui.Battle.Target})"); break; }
                    _sawTarget = true;
                    Debug.Log($"ffx battle-ui: target {ui.Battle.Target}; {aimed} row(s) marked; previewing {hud.Bar.Model.Previewing}");
                    Debug.Log($"ffx battle-ui: avatars: {hud.Portraits.Describe()}");
                    if (_shotDir != null) { Directory.CreateDirectory(_shotDir); hud.Portraits.Save(Path.Combine(_shotDir, "avatars.png")); }
                    Shot("bar-target");
                    if (_cost) { StartCost(); _phase = 10; _entered = now; break; }
                    Tap(host, now); Next(now); break;
                case 2 when s.World.Battle && !s.Menus.BattleTarget.Open && now >= _nextTap && now - _entered > 3:
                    Tap(host, now); break;
                // the action runs: the actor stays on top
                case 3 when data.View.ActingActor != BattleView.NoActor && ui.DamageNumbers > 0 && hud.Bar.Animating == 0:
                    if (hud.Bar.Model.Count == 0 || !hud.Bar.Model.Rows[0].Acting || hud.Bar.Model.Rows[0].Actor != data.View.ActingActor)
                    { Finish(false, "the turn being taken is not the bar's first row"); break; }
                    if (ui.Battle.PanelOpen) { Finish(false, "the command window is open while a command runs"); break; }
                    Debug.Log($"ffx battle-ui: acting {data.Name(s, Text(ui), data.View.ActingActor)} on 0x{data.View.ActingTargets:x}");
                    Shot("bar-acting"); Next(now); break;
                case 3 when end.Open: Next(now); break;
                case 3 when s.World.Battle && now >= _nextTap && now - _entered > 4: Tap(host, now); break;
                // fight on with the first command until the results open
                case 4 when end.Open && data.Results.Open && data.Results.Count > 0 && now - _entered > 0.3:
                    Next(now); break;
                case 4 when s.World.Battle && !end.Open && now >= _nextTap: Tap(host, now); break;
                // the results: the count, then its end, then the pages after it
                case 5:
                    var r = data.Results;
                    if (!end.Open && !s.World.Battle) { Finish(false, "the results closed before they were seen"); break; }
                    if (!_sawCount && !r.Done && now - _entered > 0.35)
                    {
                        _sawCount = true;
                        Debug.Log($"ffx battle-ui: results counting (state {end.State}): {Describe(r)}");
                        Shot("results-count");
                    }
                    // the game waits for Confirm between its counts, as a player would give it
                    if (!r.Done && now - _entered > 2 && now >= _nextTap) { Tap(host, now); _nextTap = now + 1.5; }
                    if (r.Done && now - _entered > 1.2)
                    {
                        if (r.Count == 0) { Finish(false, "the results have no rows"); break; }
                        Debug.Log($"ffx battle-ui: results counted: {Describe(r)}");
                        _summary = Describe(r);
                        Shot("results-done"); Tap(host, now); _resultState = (int)end.State; Next(now);
                    }
                    break;
                case 6 when !end.Open:
                    Finish(true, $"battle UI: the bar ({_rowsSeen} rows, {_portraitsSeen} avatars{(_sawLetters ? ", lettered fiends" : "")}), "
                        + $"{(_sawTarget ? "the target preview, " : "")}the results ({_summary}); {_shots} picture(s)"); break;
                case 6 when (int)end.State != _resultState && now - _entered > 0.7:
                    _resultState = (int)end.State;
                    Debug.Log($"ffx battle-ui: results state {end.State}: {end.Items.Count} item(s), gear full {end.GearFull}");
                    Shot("results-page-" + end.State); _entered = now; break;
                case 6 when now >= _nextTap && now - _entered > 1.2: Tap(host, now); break;
            }
        }

        private int _rowsSeen, _portraitsSeen;

        private static UiText Text(Ui ui) => BattleData.Shared.Text!;

        private bool CheckBar(Snapshot s, Ui ui, BattleHudView hud, BattleData data, out string why)
        {
            why = "";
            var v = data.View;
            var model = hud.Bar.Model;
            if (!data.Available) { why = "the native library gave no battle view"; return false; }
            var text = Text(ui);
            var line = new System.Text.StringBuilder();
            int previous = -1;
            for (int k = 0; k < model.Count; k++)
            {
                var row = model.Rows[k];
                if (row.Ticks < previous) { why = $"row {k} comes sooner ({row.Ticks}) than the row before it ({previous})"; return false; }
                previous = row.Ticks;
                line.Append(k == 0 ? "" : ", ").Append(data.Name(s, text, row.Actor)).Append(' ').Append(row.Ticks);
                if (row.Landing) line.Append(" (lands)");
            }
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var b = v.Battlers[i];
                string name = data.Name(s, text, b.Index);
                if (b.Monster && (name.Length == 0 || name == "?" || name.StartsWith("m", StringComparison.Ordinal) && name.Length == 4 && char.IsDigit(name[1])))
                { why = $"fiend {b.Index} has no name ('{name}')"; return false; }
                if (data.Letter(b.Index).Length > 0) _sawLetters = true;
                Debug.Log($"ffx battle-ui: battler {b.Index}: {name} (ticks per rank {b.Tick}{(b.Haste ? ", haste" : "")}{(b.Slow ? ", slow" : "")}); {BattlePortraits.Where(s, b)}");
            }
            if (model.Count < 3) { why = $"the bar has {model.Count} row(s)"; return false; }
            _rowsSeen = model.Count; _portraitsSeen = hud.Portraits.ReadyCount;
            if (_portraitsSeen == 0) { why = "no avatar was drawn"; return false; }
            Debug.Log($"ffx battle-ui: order {line}; avatars {_portraitsSeen} drawn, {hud.Portraits.Pending} pending; texture {hud.Portraits.Width}x{hud.Portraits.Height}");
            Debug.Log($"ffx battle-ui: avatars: {hud.Portraits.Describe()}");
            Debug.Log($"ffx battle-ui: acting {v.ActingActor}, preview {v.HasPreview} by {v.PreviewActor}, command window for {s.Menus.BattleCharacter}");
            return true;
        }

        private static string Describe(ResultsModel r)
        {
            var line = new System.Text.StringBuilder();
            line.Append("gil ").Append(r.GilCounted).Append('/').Append(r.GilWon).Append(", overkills ").Append(r.Overkills);
            for (int i = 0; i < r.Count; i++)
            {
                var m = r.Members[i];
                line.Append("; character ").Append(m.Character).Append(" +").Append(m.Earned).Append(" AP (").Append(m.Counted)
                    .Append(" counted), S.Lv ").Append(m.Levels).Append(" (+").Append(m.LevelsGained).Append(')');
            }
            return line.ToString();
        }

        // ---- the cost of the bar: frames with it against frames without it, in turns ----

        private void StartCost()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            _gpuRecorder = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            _mainRecorder = Recorder(ProfilerCategory.Internal, "Main Thread");
            _allocRecorder = Recorder(ProfilerCategory.Memory, "GC Allocated In Frame");
            _segment = -1;
            Debug.Log($"ffx battle-ui: cost on {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), {Screen.width}x{Screen.height}");
        }

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private void Cost(BattleHudView hud, double now)
        {
            if (_segment < 0 || now - _segmentAt >= Segment)
            {
                if (_segment >= 0 && _n > 0)
                {
                    int on = _segment % 2 == 0 ? 1 : 0;
                    _gpu[on] += _gpuSum / _n; _main[on] += _mainSum / _n; _frameMs[on] += _frameSum / _n; _alloc[on] += (double)_allocSum / _n;
                    _segments[on]++;
                    if (on == 1) { _own += (double)_ownTicks / Stopwatch.Frequency * 1000 / _n; _ownBytes += (double)_ownAlloc / _n; }
                    Debug.Log($"ffx battle-ui: cost segment {_segment} (bar {(on == 1 ? "on" : "off")}): {_n} frames, GPU {_gpuSum / _n:F3} ms, main thread {_mainSum / _n:F3} ms"
                        + (on == 1 ? $", the bar's own code {(double)_ownTicks / Stopwatch.Frequency * 1000 / _n:F4} ms and {(double)_ownAlloc / _n:F1} B a frame"
                            + $" (rows {Ms(BattleHudView.RenderTicks, _n)}, motion {Ms(BattleHudView.TickTicks, _n)}, avatars {Ms(BattlePortraits.Ticks, _n)} of which the draw hand-over {Ms(BattlePortraits.ExecuteTicks, _n)};"
                            + $" {hud.Portraits.Drawn - _drawnAt} cell(s) drawn)" : ""));
                }
                _segment++;
                if (_segment == Segments)
                {
                    hud.BarEnabled = true; BattleHudView.Measure = BattlePortraits.Measure = false;
                    int a = Math.Max(1, _segments[1]), b = Math.Max(1, _segments[0]);
                    Debug.Log($"ffx battle-ui: COST per frame at 60 fps, {Screen.width}x{Screen.height}: GPU {_gpu[1] / a - _gpu[0] / b:F3} ms (frame {_gpu[1] / a:F3} with, {_gpu[0] / b:F3} without); "
                        + $"main thread {_main[1] / a - _main[0] / b:F3} ms (frame {_main[1] / a:F3} with, {_main[0] / b:F3} without); "
                        + $"the bar's own code {_own / a:F4} ms, {_ownBytes / a:F1} B allocated; frame allocations {_alloc[1] / a:F0} B with, {_alloc[0] / b:F0} B without");
                    Application.targetFrameRate = -1;
                    _phase = 11; _entered = now;
                    return;
                }
                hud.BarEnabled = _segment % 2 == 0;
                BattleHudView.Measure = BattlePortraits.Measure = hud.BarEnabled;
                Zero(hud);
                _segmentAt = now; _n = -30; _gpuSum = _mainSum = _frameSum = 0; _allocSum = 0;
                return;
            }
            // the first half second of a segment settles
            if (++_n <= 0)
            {
                if (_n == 0) { Zero(hud); _gpuSum = _mainSum = _frameSum = 0; _allocSum = 0; }
                return;
            }
            double gpu = _gpuRecorder.Valid && _gpuRecorder.LastValue > 0 ? _gpuRecorder.LastValue * 1e-6 : 0;
            if (gpu <= 0)
            {
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, _timings) > 0) gpu = _timings[0].gpuFrameTime;
            }
            _gpuSum += gpu;
            if (_mainRecorder.Valid) _mainSum += _mainRecorder.LastValue * 1e-6;
            if (_allocRecorder.Valid) _allocSum += _allocRecorder.LastValue;
            _frameSum += Time.unscaledDeltaTime * 1000;
            _ownTicks = BattleHudView.MeasuredTicks + BattlePortraits.Ticks; _ownAlloc = BattleHudView.MeasuredBytes + BattlePortraits.Bytes;
        }

        // ---- the acting battler's avatar over consecutive frames, as a contact sheet ----

        private const int SheetColumns = 12, SheetRows = 4;
        private Texture2D? _sheet;
        private bool _sheetDone;
        private int _sheetFrame, _sheetRate, _sheetSync;
        private double _sheetDrawn, _sheetMs;
        private readonly System.Text.StringBuilder _sheetLog = new();

        private void Sequence(BattleHudView hud)
        {
            var portraits = hud.Portraits;
            if (portraits.Texture == null) return;
            var px = portraits.Pixels(0);
            if (_sheet == null)
            {
                _sheet = new Texture2D(SheetColumns * px.width, SheetRows * px.height, TextureFormat.RGBAFloat, false, true);
                // a steady 60 frames a second: each cell of the sheet is one frame, 1/60 s after the last
                _sheetRate = Application.targetFrameRate; _sheetSync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60;
                _sheetDrawn = portraits.DrawnAt(0);
                return;
            }
            if (px.width * SheetColumns != _sheet.width) { _sheetDone = true; return; }
            var active = RenderTexture.active;
            RenderTexture.active = portraits.Texture;
            _sheet.ReadPixels(new Rect(px.x, px.y, px.width, px.height), _sheetFrame % SheetColumns * px.width,
                (SheetRows - 1 - _sheetFrame / SheetColumns) * px.height, false);
            RenderTexture.active = active;
            double drawn = portraits.DrawnAt(0);
            _sheetLog.Append(drawn != _sheetDrawn ? '1' : '0');
            _sheetDrawn = drawn;
            _sheetMs += Time.unscaledDeltaTime * 1000;
            if (++_sheetFrame < SheetColumns * SheetRows) return;
            _sheetDone = true;
            Application.targetFrameRate = _sheetRate; QualitySettings.vSyncCount = _sheetSync;
            var pixels = _sheet.GetPixels();
            for (int i = 0; i < pixels.Length; i++) { pixels[i] = pixels[i].gamma; pixels[i].a = 1; }
            _sheet.SetPixels(pixels);
            Directory.CreateDirectory(_shotDir!);
            string file = Path.Combine(_shotDir!, "acting-sequence.png");
            File.WriteAllBytes(file, _sheet.EncodeToPNG());
            Destroy(_sheet);
            int redrawn = 0;
            for (int i = 0; i < _sheetLog.Length; i++) if (_sheetLog[i] == '1') redrawn++;
            Debug.Log($"ffx battle-ui: the acting avatar over {_sheetFrame} frames of {_sheetMs / _sheetFrame:F1} ms: redrawn in {redrawn} ({_sheetLog}); "
                + $"{redrawn / (_sheetMs / 1000):F1} pictures a second; sheet {file} ({SheetColumns} frames a row, in reading order)");
        }

        private long _drawnAt;
        private void Zero(BattleHudView hud)
        {
            BattleHudView.MeasuredTicks = BattleHudView.MeasuredBytes = 0;
            BattleHudView.RenderTicks = BattleHudView.TickTicks = 0;
            BattlePortraits.Ticks = BattlePortraits.Bytes = BattlePortraits.ExecuteTicks = 0;
            _drawnAt = hud.Portraits.Drawn;
        }
        private static string Ms(long ticks, int frames) => ((double)ticks / Stopwatch.Frequency * 1000 / frames).ToString("F4");

        // ---- helpers ----

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.World.PlayerControl && !s.World.Battle && WorldReady(s);
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.4;
        }

        private static bool WorldReady(Snapshot s) => StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.Posed.Models > 0;

        private void Tap(GameHost host, double now)
        {
            host.TapUpdates(0x1c, 3);
            _taps++;
            _nextTap = now + 0.58;
        }

        private void Next(double now) { _phase++; _entered = now; }

        private void Shot(string name)
        {
            if (_shotDir == null) return;
            Directory.CreateDirectory(_shotDir);
            string file = Path.Combine(_shotDir, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            _shots++;
            Debug.Log($"ffx battle-ui: picture {file}");
        }

        private void Finish(bool pass, string why)
        {
            _finish = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            Application.Quit(pass ? 0 : 1);
        }
    }
}
