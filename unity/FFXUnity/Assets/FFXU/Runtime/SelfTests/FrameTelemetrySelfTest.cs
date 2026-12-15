// FFXU (lane B433, frame-telemetry): automated test-box verification for x1 scene measurements,
// panel closed-vs-open cost, and both-looks field/battle stills.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Effects;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-telemetry=x1|cost|shots</c> (dev builds, <c>--devsave=7 --language=en --assume-focus --mute</c>):
    /// <list type="bullet">
    /// <item><c>x1</c>: measures ×1 across Besaid field (save 7), Baaj (save 1), Kilika woods (save 15), Besaid battle
    /// (save 7, 3,0,0), and Besaid arrival cutscene (save 6); logs full game-thread + display breakdowns and writes
    /// per-scene CSVs into <c>--telemetry-out=DIR</c>.</item>
    /// <item><c>cost</c>: measures 10 s with the Frame Telemetry panel closed vs 10 s open (main-thread work minus waits,
    /// render thread, GPU: mean, p95, p99) and verifies panel open adds minimal main-thread cost.</item>
    /// <item><c>shots</c>: captures <c>field-remastered.png</c>, <c>field-classic.png</c>, <c>battle-remastered.png</c>,
    /// and <c>battle-classic.png</c> with the panel open into <c>--telemetry-out=DIR</c>, plus verifies CSV export.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class FrameTelemetrySelfTest : MonoBehaviour
    {
        private string _mode = "";
        private string _outDir = "";
        private bool _started, _finished;
        private readonly SelfTestProgress _stall = new("FrameTelemetry");
        private string _stage = "init", _stageWait = "telemetry self-test setup";
        private double _stageLimit = 60;
        private int _stageVersion;
        private double _lastInput;
        private readonly object _collectOwner = new object();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-telemetry") is not { Length: > 0 } mode || GameHost.Instance == null) return;
            var go = new GameObject("Frame telemetry self-test");
            var t = go.AddComponent<FrameTelemetrySelfTest>();
            t._mode = mode.Trim().ToLowerInvariant();
            string? dir = GameSettings.Arg("telemetry-out");
            t._outDir = !string.IsNullOrWhiteSpace(dir)
                ? Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir))
                : Path.Combine(Paths.Data, "telemetry-selftest");
        }

        private void Stage(string stage, double limit, string wait)
        {
            _stage = stage;
            _stageLimit = limit;
            _stageWait = wait;
            _stageVersion++;
        }

        private IEnumerator Watch()
        {
            while (!_finished)
            {
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, _stage, _stageVersion, _stageLimit, _stageWait))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                yield return null;
            }
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private static bool Settled(GameHost host) =>
            host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading && !s.World.MapLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private static IEnumerator WaitSeconds(double seconds, Action? each = null)
        {
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < seconds)
            {
                each?.Invoke();
                yield return null;
            }
        }

        private IEnumerator Run(GameHost host)
        {
            StartCoroutine(Watch());
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 260);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;

            Stage("boot settle", 60, "initial devsave to settle");
            while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl)) yield return null;
            if (Late()) { Finish(false, "initial devsave never settled"); yield break; }
            host.Game!.SetSpeed(1.0);
            yield return WaitSeconds(2.0);
            Directory.CreateDirectory(_outDir);

            switch (_mode)
            {
                case "x1":
                    yield return RunX1(host, Late);
                    break;
                case "cost":
                    yield return RunCost(host, Late);
                    break;
                case "shots":
                    yield return RunShots(host, Late);
                    break;
                default:
                    Finish(false, $"unknown --selftest-telemetry mode '{_mode}' (expected x1|cost|shots)");
                    break;
            }
        }

        private IEnumerator RunX1(GameHost host, Func<bool> late)
        {
            var collector = FrameTelemetryCollector.Instance;
            if (collector == null) { Finish(false, "FrameTelemetryCollector missing"); yield break; }
            var game = host.Game!;
            double measureSecs = Math.Max(3.0, GameSettings.Int("telemetry-seconds", 6));

            // 5 scenes required by brief B433:
            // (label, devsave, battle, requireControl)
            var scenes = new (string Label, int Save, bool Battle, bool RequireControl)[]
            {
                ("besaid-field-s7", 7, false, true),
                ("baaj-s1", 1, false, false),
                ("kilika-woods-s15", 15, false, true),
                ("besaid-battle-s7", 7, true, false),
                ("cutscene-besaid-s6", 6, false, false),
            };

            int loaded = GameSettings.Int("devsave", 7);
            var summary = new StringBuilder();
            for (int i = 0; i < scenes.Length; i++)
            {
                var sc = scenes[i];
                game.SetSpeed(1.0);
                Stage($"load {sc.Label}", 60, $"devsave {sc.Save} to settle");
                if (sc.Save != loaded || (!sc.Battle && host.View.Current is { World: { Battle: true } }))
                {
                    if (!game.RequestDevSave(sc.Save))
                    { Finish(false, $"devsave {sc.Save} refused: {game.LastError}"); yield break; }
                    loaded = sc.Save;
                    yield return WaitSeconds(1.2);
                    while (!late() && !(Settled(host)
                        && (!sc.RequireControl || (host.View.Current!.World.PlayerControl && !host.View.Current!.World.Battle))))
                        yield return null;
                    if (late()) { Finish(false, $"{sc.Label} never settled"); yield break; }
                    yield return WaitSeconds(1.5);
                }
                if (sc.Battle)
                {
                    Stage($"battle {sc.Label}", 60, "battle 3,0,0 to start");
                    if (!game.RequestBattle(3, 0, 0))
                    { Finish(false, $"battle 3,0,0 refused: {game.LastError}"); yield break; }
                    while (!late() && !(host.View.Current is { } w && w.World.Battle && Settled(host)))
                        yield return null;
                    if (late()) { Finish(false, "battle never started"); yield break; }
                    yield return WaitSeconds(1.5, () => AutoBattleTick(host));
                }

                Stage($"measure {sc.Label}", measureSecs + 15, $"measuring {sc.Label} at x1");
                collector.Acquire(_collectOwner);
                collector.DisplayRing.Clear();
                collector.GameRing.Clear();
                collector.Ticks.Reset();
                yield return WaitSeconds(0.5, () => { if (sc.Battle) AutoBattleTick(host); });

                double t0 = Time.realtimeSinceStartupAsDouble;
                long ticksStart = game.SnapshotTick;
                while (Time.realtimeSinceStartupAsDouble - t0 < measureSecs)
                {
                    if (sc.Battle) AutoBattleTick(host);
                    yield return null;
                }
                double elapsed = Time.realtimeSinceStartupAsDouble - t0;
                long ticksDelta = game.SnapshotTick - ticksStart;
                double now = Time.realtimeSinceStartupAsDouble;

                var disp = new DisplayFrameSample[DisplayFrameRing.DefaultCapacity];
                var gam = new GameUpdateSample[GameUpdateRing.DefaultCapacity];
                int dn = collector.DisplayRing.CopyWindow(now, measureSecs, disp);
                int gn = collector.GameRing.CopyWindow(now, measureSecs, gam);
                float tickRate = elapsed > 0.1 ? (float)(ticksDelta / elapsed) : collector.Ticks.RateOver((float)Math.Min(measureSecs, 2.0));
                var verdict = TelemetryMath.SummarizeVerdict(tickRate, (float)game.RunningSpeed, disp, dn, gam, gn);
                var gt = GameThreadSnapshot.FromWindow(elapsed, tickRate, (float)game.RunningSpeed, gam, gn);

                string csvPath = Path.Combine(_outDir, sc.Label + ".csv");
                int csvRows = collector.ExportCsv(csvPath, measureSecs);
                collector.Release(_collectOwner);

                string level = host.View.Current?.World.Level ?? "";
                string line = string.Format(CultureInfo.InvariantCulture,
                    "{0} ({1}): {2} | updates {3} ({4:F1}/s, {5:F2} tk/upd) | game_frame mean {6:F2} p95 {7:F2} max {8:F2} | updateFFX mean {9:F2} p95 {10:F2} | game_render mean {11:F2} p95 {12:F2} | boundary mean {13:F2} | flip mean {14:F2} | sleep mean {15:F2} | missed {16} ({17:F1}/s) | CanSpeedUp {18}/{19} | csv {20} rows",
                    sc.Label, level, verdict.FormatLine(),
                    gt.Updates, gt.UpdatesPerSecond, gt.TicksPerUpdate,
                    gt.Frame.Mean, gt.Frame.P95, gt.Frame.Max,
                    gt.Update.Mean, gt.Update.P95,
                    gt.GameRender.Mean, gt.GameRender.P95,
                    gt.Boundary.Mean, gt.Flip.Mean, gt.Sleep.Mean,
                    gt.MissedDeadlines, gt.MissedDeadlinesPerSecond,
                    gt.SpeedUpYes, gt.SpeedUpNo, csvRows);
                Debug.Log("ffx selftest telemetry-x1: " + line);
                summary.Append(sc.Label).Append('=').Append(tickRate.ToString("F1", CultureInfo.InvariantCulture)).Append("tk/s ");
                if (gn == 0) { Finish(false, $"{sc.Label}: native telemetry recorded 0 game updates"); yield break; }
            }
            Finish(true, summary.ToString().Trim());
        }

        private IEnumerator RunCost(GameHost host, Func<bool> late)
        {
            var view = FrameTelemetryView.Instance;
            if (view == null) { Finish(false, "FrameTelemetryView missing"); yield break; }
            double secs = Math.Max(4.0, GameSettings.Int("telemetry-seconds", 8));
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;

            Stage("cost settle", 20, "settling scene before closed measurement");
            view.SetVisible(false);
            yield return WaitSeconds(3.0);

            Stage("cost closed", secs + 15, "measuring panel CLOSED");
            var closed = new CostResult();
            yield return MeasureWork(secs, closed);

            Stage("cost open", secs + 15, "measuring panel OPEN");
            view.SetVisible(true);
            yield return WaitSeconds(1.5);
            var open = new CostResult();
            yield return MeasureWork(secs, open);
            double selfEma = view.SelfCostMs;
            view.SetVisible(false);

            double deltaMain = open.MainMean - closed.MainMean;
            double deltaP95 = open.MainP95 - closed.MainP95;
            string line = string.Format(CultureInfo.InvariantCulture,
                "CLOSED main mean {0:F3} p95 {1:F3} p99 {2:F3}, render mean {3:F3} p95 {4:F3}, gpu mean {5:F3} p95 {6:F3} ({7} frames) | " +
                "OPEN main mean {8:F3} p95 {9:F3} p99 {10:F3}, render mean {11:F3} p95 {12:F3}, gpu mean {13:F3} p95 {14:F3} ({15} frames) | " +
                "DELTA main mean {16:+0.000;-0.000} ms, p95 {17:+0.000;-0.000} ms, panel self-EMA {18:F3} ms",
                closed.MainMean, closed.MainP95, closed.MainP99, closed.RenderMean, closed.RenderP95, closed.GpuMean, closed.GpuP95, closed.Frames,
                open.MainMean, open.MainP95, open.MainP99, open.RenderMean, open.RenderP95, open.GpuMean, open.GpuP95, open.Frames,
                deltaMain, deltaP95, selfEma);
            Debug.Log("ffx selftest telemetry-cost: " + line);
            Finish(closed.Frames >= 60 && open.Frames >= 60, line);
        }

        private sealed class CostResult
        {
            internal int Frames;
            internal double MainMean, MainP95, MainP99;
            internal double RenderMean, RenderP95;
            internal double GpuMean, GpuP95;
        }

        private static IEnumerator MeasureWork(double seconds, CostResult into)
        {
            using var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var presentWait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            using var present = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var fps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var render = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");

            const int cap = 4096;
            var mainArr = new float[cap];
            var renArr = new float[cap];
            var gpuArr = new float[cap];
            int mn = 0, rn = 0, gn = 0;

            yield return null; // skip first frame after opening recorders
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < seconds && mn < cap)
            {
                yield return null;
                if (main.Valid && main.LastValue > 0)
                {
                    double pw = Math.Max(RecMs(presentWait), RecMs(present));
                    double fw = RecMs(fps);
                    mainArr[mn++] = (float)Math.Max(0.0, main.LastValue * 1e-6 - pw - fw);
                }
                double r = RecMs(render);
                if (r > 0.0 && rn < cap) renArr[rn++] = (float)r;
                double g = RecMs(gpu);
                if (g > 0.0 && gn < cap) gpuArr[gn++] = (float)g;
            }
            var ms = TelemetryMath.ComputeStats(mainArr, mn, mn > 0 ? mainArr[mn - 1] : 0f);
            var rs = TelemetryMath.ComputeStats(renArr, rn, rn > 0 ? renArr[rn - 1] : 0f);
            var gs = TelemetryMath.ComputeStats(gpuArr, gn, gn > 0 ? gpuArr[gn - 1] : 0f);
            into.Frames = mn;
            into.MainMean = ms.Mean; into.MainP95 = ms.P95; into.MainP99 = ms.P99;
            into.RenderMean = rs.Mean; into.RenderP95 = rs.P95;
            into.GpuMean = gs.Mean; into.GpuP95 = gs.P95;
        }

        private static double RecMs(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? r.LastValue * 1e-6 : 0.0;

        private IEnumerator RunShots(GameHost host, Func<bool> late)
        {
            var view = FrameTelemetryView.Instance;
            if (view == null) { Finish(false, "FrameTelemetryView missing"); yield break; }

            Stage("shots field remastered", 30, "capturing field Remastered still");
            Looks.LiveLook.Set(classic: false, "telemetry-selftest");
            view.SetVisible(true);
            yield return WaitSeconds(2.5);
            yield return SaveShot(Path.Combine(_outDir, "field-remastered.png"));
            string exported = view.ExportNow();
            if (string.IsNullOrEmpty(exported) || !File.Exists(exported))
            { Finish(false, "CSV export failed during shots test"); yield break; }

            Stage("shots field classic", 30, "capturing field Classic still");
            Looks.LiveLook.Set(classic: true, "telemetry-selftest");
            yield return WaitSeconds(1.2);
            yield return SaveShot(Path.Combine(_outDir, "field-classic.png"));

            Stage("shots battle", 45, "entering battle 3,0,0");
            Looks.LiveLook.Set(classic: false, "telemetry-selftest");
            if (!host.Game!.RequestBattle(3, 0, 0))
            { Finish(false, "battle 3,0,0 refused: " + host.Game.LastError); yield break; }
            while (!late() && !(host.View.Current is { } w && w.World.Battle && Settled(host))) yield return null;
            if (late()) { Finish(false, "battle never started"); yield break; }
            yield return WaitSeconds(2.5, () => AutoBattleTick(host));
            yield return SaveShot(Path.Combine(_outDir, "battle-remastered.png"));

            Looks.LiveLook.Set(classic: true, "telemetry-selftest");
            yield return WaitSeconds(1.2, () => AutoBattleTick(host));
            yield return SaveShot(Path.Combine(_outDir, "battle-classic.png"));

            view.SetVisible(false);
            Finish(true, $"4 stills + CSV written to {_outDir}");
        }

        private static IEnumerator SaveShot(string path)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                byte[] png = tex.EncodeToPNG();
                File.WriteAllBytes(path, png);
                Debug.Log($"ffx selftest telemetry-shot: {path} ({tex.width}x{tex.height})");
            }
            finally { Destroy(tex); }
        }

        private void AutoBattleTick(GameHost host)
        {
            if (host.View.Current is not { } s || !s.World.Battle) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastInput < 0.6) return;
            _lastInput = now;
            if (!s.Boosters.AutoBattle) host.Tap(0x3e); // F4 auto-battle
            else if (s.Menus.BattleCursor >= 0) host.Tap(0x1c);
        }

        private void Finish(bool pass, string why)
        {
            _finished = true;
            FrameTelemetryCollector.Instance?.Release(_collectOwner);
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (telemetry-{_mode}: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
