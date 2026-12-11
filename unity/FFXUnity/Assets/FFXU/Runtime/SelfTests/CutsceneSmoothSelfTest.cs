// FFXU (lane B195, cutscene-smooth): per-frame timing, host cadence and stepping census for cutscenes.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime.Effects;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-cutscene-smooth=DIR</c>: measures cutscene smoothness across speeds and rooms.
    /// <list type="bullet">
    /// <item><c>--cutscene-probe=41,42,43</c>: loads each developer save, waits briefly for the map to settle,
    /// logs map/level/story/playerControl/actors/objects/effects/eventFrame, and moves on.</item>
    /// <item><c>--cutscene-plan=ENTRY,...</c>: each entry is <c>save[@speed[@fps[@secs]]]</c> (defaults: speed 2,
    /// fps 60, secs 8; optional <c>:walk=SPEC</c>, <c>:reload</c>, <c>:wait=MS</c>, <c>:forward=MS</c>,
    /// <c>:confirm</c>, <c>:noconfirm</c>, <c>:label=NAME</c>, <c>:battle=F-G-N</c>, <c>:win</c>). Measures Unity
    /// frame work/render/GPU/gap, host cadence/cost, Alpha clamp/stall rate, and stepping (StillShare) for camera
    /// pos/rot/fov, characters, bones, map objects, effects, sky and screen filters.</item>
    /// <item><c>--cutscene-clip=N</c> (with <c>--cutscene-clip-scale=2</c>): keeps the first N rendered frames
    /// of each entry as JPEGs under <c>DIR/&lt;label&gt;/NNNN.jpg</c>.</item>
    /// </list>
    /// </summary>
    internal sealed class CutsceneSmoothSelfTest : MonoBehaviour
    {
        private string _dir = "";
        private bool _started;
        private bool _finished;
        private double _lastInput;
        private readonly SelfTestProgress _stall = new("CutsceneSmooth");
        private string _stage = "init", _stageWait = "cutscene-smooth setup";
        private double _stageLimit = 60;
        private int _stageVersion;
        private readonly FrameTiming[] _timings = new FrameTiming[1];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-cutscene-smooth") is not { Length: > 0 } dir || GameHost.Instance == null) return;
            var go = new GameObject("Cutscene smooth check");
            DontDestroyOnLoad(go);
            go.AddComponent<CutsceneSmoothSelfTest>()._dir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir));
        }

        private void Stage(string stage, double limit, string waiting)
        {
            _stage = stage;
            _stageLimit = limit;
            _stageWait = waiting;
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

        /// <summary>The initial boot stage's limit: a cold data folder can take more than a minute (B205).</summary>
        internal const double InitialBootSeconds = SelfTestProgress.BootStallSeconds;

        private static bool MapSettled(GameHost host) =>
            host.View.Current is { } s
            && !s.World.MapChange
            && !s.World.SceneLoading
            && !s.World.MapLoading
            && s.World.Level.Length > 0
            && !s.World.Level.Contains("/titl/")
            && StateView3D.Instance is { } w
            && w.MapLevel == s.World.Level
            && w.ModelsPending == 0;

        private static IEnumerator WaitSeconds(double seconds, Action? tick = null)
        {
            for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < seconds;)
            {
                tick?.Invoke();
                yield return null;
            }
        }

        private IEnumerator Run(GameHost host)
        {
            StartCoroutine(Watch());
            Directory.CreateDirectory(_dir);
            foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;

            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 280);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;

            if (GameSettings.Arg("cutscene-probe") is { Length: > 0 } probeList)
            {
                yield return RunProbe(host, probeList, Late);
                yield break;
            }

            string plan = GameSettings.Arg("cutscene-plan") ?? "";
            if (plan.Length == 0)
            {
                Finish(false, "provide --cutscene-plan=... or --cutscene-probe=...");
                yield break;
            }

            yield return RunPlan(host, plan, Late);
        }

        private IEnumerator RunProbe(GameHost host, string list, Func<bool> late)
        {
            var game = host.Game!;
            int loaded = GameSettings.Int("devsave", 0);
            var sb = new StringBuilder();
            bool first = true;
            foreach (var raw in list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int save)) continue;
                Stage($"probe save {save}", 45, $"devsave {save} to load");
                game.SetSpeed(1);
                if (!first || save != loaded)
                {
                    // Wait until boot settles enough to accept a devsave request if first load failed.
                    double reqDeadline = Time.realtimeSinceStartupAsDouble + 25;
                    while (!late() && Time.realtimeSinceStartupAsDouble < reqDeadline)
                    {
                        if (game.RequestDevSave(save)) break;
                        yield return WaitSeconds(0.25);
                    }
                    loaded = save;
                    yield return WaitSeconds(1.2);
                }
                first = false;

                double settleEnd = Time.realtimeSinceStartupAsDouble + 30;
                while (!late() && Time.realtimeSinceStartupAsDouble < settleEnd && !MapSettled(host))
                    yield return null;

                // Watch for 2.5 seconds to see whether PlayerControl stays false (cutscene) and if camera/actors move.
                yield return WaitSeconds(0.5);
                var s0 = host.View.Current;
                var cam0 = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera.transform.position : Vector3.zero;
                var fwd0 = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera.transform.forward : Vector3.forward;
                int noCtrlFrames = 0, totalFrames = 0;
                uint minEf = uint.MaxValue, maxEf = 0;
                for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < 2.0;)
                {
                    yield return null;
                    if (host.View.Current is { } sc)
                    {
                        totalFrames++;
                        if (!sc.World.PlayerControl) noCtrlFrames++;
                        if (sc.World.EventFrame < minEf) minEf = sc.World.EventFrame;
                        if (sc.World.EventFrame > maxEf) maxEf = sc.World.EventFrame;
                    }
                }
                var s1 = host.View.Current;
                var cam1 = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera.transform.position : Vector3.zero;
                var fwd1 = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera.transform.forward : Vector3.forward;
                float camMove = Vector3.Distance(cam0, cam1);
                float camTurn = Vector3.Angle(fwd0, fwd1);
                int fxDraws = EffectsRuntime.Instance?.Draw?.Capture?.Draws.Count ?? 0;
                string line = string.Format(CultureInfo.InvariantCulture,
                    "save={0} map={1} level={2} story={3} event={4} ef={5}..{6} ctrl={7} noCtrl={8}/{9} battle={10} actors={11} objs={12} fxDraws={13} camMove={14:F2} camTurn={15:F2}",
                    save, s1?.World.Map ?? -1, s1?.World.Level ?? "?", s1?.World.Story ?? -1,
                    s1?.World.Event ?? "?", minEf, maxEf, s1?.World.PlayerControl, noCtrlFrames, totalFrames,
                    s1?.World.Battle, s1?.Actors.Count ?? 0, s1?.Objects.Count ?? 0, fxDraws, camMove, camTurn);
                if (s1 != null && s1.World.PlayerControl)
                {
                    var ppos = Vector3.zero;
                    foreach (var a in s1.Actors)
                        if (a.Model.StartsWith("c001", StringComparison.Ordinal) || a.Model.StartsWith("c101", StringComparison.Ordinal))
                        { ppos = GameStateView.FieldTransform(a.World).Origin; break; }
                    var near = new StringBuilder();
                    foreach (var a in s1.Actors)
                    {
                        var ap = GameStateView.FieldTransform(a.World).Origin;
                        float dist = Vector3.Distance(ppos, ap);
                        if (dist > 1f && dist < 120f)
                            near.AppendFormat(CultureInfo.InvariantCulture, " {0}@({1:F0},{2:F0},d={3:F0})", a.Model, ap.x - ppos.x, ap.z - ppos.z, dist);
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx cutscene-probe-pos: save={0} player=({1:F1},{2:F1},{3:F1}) camFwd=({4:F2},{5:F2}){6}",
                        save, ppos.x, ppos.y, ppos.z, fwd1.x, fwd1.z, near));
                }
                Debug.Log("ffx cutscene-probe: " + line);
                sb.AppendLine(line);
            }
            File.WriteAllText(Path.Combine(_dir, "probe.txt"), sb.ToString());
            Finish(true, $"probed {list}");
        }

        private sealed class PlanEntry
        {
            public int Save;
            public double Speed = 2.0;
            public int Fps = 60;
            public float Seconds = 8f;
            public float WaitSeconds = 0.75f;
            public float ForwardSeconds;
            public string WalkSpec = "";
            public bool Confirm;
            public bool Reload;
            public string Label = "";
            public (int F, int G, int N)? Battle;
            public bool WinBattle;
        }

        private static PlanEntry? ParseEntry(string raw, int defaultFps, float defaultSecs, bool defaultConfirm)
        {
            var parts = raw.Split(':');
            var core = parts[0].Split('@');
            if (core.Length < 1 || !int.TryParse(core[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int save))
                return null;
            var e = new PlanEntry { Save = save, Fps = defaultFps, Seconds = defaultSecs, Confirm = defaultConfirm };
            if (core.Length >= 2 && double.TryParse(core[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sp)) e.Speed = sp;
            if (core.Length >= 3 && int.TryParse(core[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps)) e.Fps = fps;
            if (core.Length >= 4 && float.TryParse(core[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float sec)) e.Seconds = sec;
            for (int i = 1; i < parts.Length; i++)
            {
                string opt = parts[i];
                if (opt == "confirm") e.Confirm = true;
                else if (opt == "noconfirm") e.Confirm = false;
                else if (opt == "reload") e.Reload = true;
                else if (opt == "win") e.WinBattle = true;
                else if (opt.StartsWith("wait=", StringComparison.Ordinal) && float.TryParse(opt.Substring(5), NumberStyles.Float, CultureInfo.InvariantCulture, out float w)) e.WaitSeconds = w / 1000f;
                else if (opt.StartsWith("forward=", StringComparison.Ordinal) && float.TryParse(opt.Substring(8), NumberStyles.Float, CultureInfo.InvariantCulture, out float fw)) e.ForwardSeconds = fw / 1000f;
                else if (opt.StartsWith("walk=", StringComparison.Ordinal)) e.WalkSpec = opt.Substring(5);
                else if (opt.StartsWith("label=", StringComparison.Ordinal)) e.Label = opt.Substring(6);
                else if (opt.StartsWith("battle=", StringComparison.Ordinal))
                {
                    var bp = opt.Substring(7).Split('-');
                    if (bp.Length == 3
                        && int.TryParse(bp[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)
                        && int.TryParse(bp[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int g)
                        && int.TryParse(bp[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                        e.Battle = (f, g, n);
                }
            }
            if (e.Label.Length == 0)
                e.Label = FormattableString.Invariant($"s{e.Save}-x{e.Speed:0.##}-fps{e.Fps}");
            return e;
        }

        private IEnumerator RunPlan(GameHost host, string plan, Func<bool> late)
        {
            var game = host.Game!;
            int defaultFps = GameSettings.Int("cutscene-fps", 60);
            float defaultSecs = GameSettings.Int("cutscene-seconds", 8);
            bool defaultConfirm = GameSettings.Flag("cutscene-confirm");
            int clipMax = Mathf.Clamp(GameSettings.Int("cutscene-clip", 0), 0, 900);
            int clipScale = Mathf.Clamp(GameSettings.Int("cutscene-clip-scale", 2), 1, 8);
            bool forceReload = GameSettings.Flag("cutscene-reload");

            var entries = new List<PlanEntry>();
            foreach (var raw in plan.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parsed = ParseEntry(raw.Trim(), defaultFps, defaultSecs, defaultConfirm);
                if (parsed == null) { Finish(false, $"bad plan entry: {raw}"); yield break; }
                entries.Add(parsed);
            }

            // Wait for initial save boot: a cold data folder can take more than a minute (B205; 120 s as B128
            // gave the other self-tests' boot waits).
            Stage("initial boot", InitialBootSeconds, "initial developer save to load");
            while (!late() && !MapSettled(host)) yield return null;
            if (late()) { Finish(false, "initial save never settled"); yield break; }

            int loaded = GameSettings.Int("devsave", 0);
            bool firstEntry = true;
            var summary = new StringBuilder();
            var summaryFile = new StringBuilder();

            foreach (var e in entries)
            {
                game.SetSpeed(1);
                bool needLoad = (!firstEntry && (forceReload || e.Reload || e.Save != loaded))
                    || (firstEntry && e.Save != loaded);
                firstEntry = false;

                if (needLoad)
                {
                    Stage($"load {e.Label}", 60, $"devsave {e.Save} to settle");
                    bool reqOk = false;
                    double reqEnd = Time.realtimeSinceStartupAsDouble + 20;
                    while (!late() && Time.realtimeSinceStartupAsDouble < reqEnd)
                    {
                        if (game.RequestDevSave(e.Save)) { reqOk = true; break; }
                        yield return WaitSeconds(0.25);
                    }
                    if (!reqOk)
                    {
                        Finish(false, $"devsave {e.Save} refused: {game.LastError}");
                        yield break;
                    }
                    loaded = e.Save;
                    yield return WaitSeconds(1.2);
                    while (!late() && !MapSettled(host)) yield return null;
                    if (late()) { Finish(false, $"devsave {e.Save} never settled"); yield break; }
                }

                if (e.Battle is { } b)
                {
                    Stage($"battle {e.Label}", 45, "requested battle to start");
                    if (!game.RequestBattle(b.F, b.G, b.N))
                    {
                        Finish(false, $"battle {b.F},{b.G},{b.N} refused: {game.LastError}");
                        yield break;
                    }
                    while (!late() && !(host.View.Current is { World: { Battle: true } } && MapSettled(host))) yield return null;
                    if (late()) { Finish(false, "battle never started"); yield break; }
                    if (e.WinBattle)
                    {
                        yield return WaitSeconds(1.5);
                        game.RequestBattleWin();
                        while (!late() && host.View.Current is { World: { Battle: true } })
                        {
                            TapConfirm(host);
                            yield return null;
                        }
                        yield return WaitSeconds(1.0);
                    }
                }

                if (e.ForwardSeconds > 0f)
                {
                    Stage($"forward {e.Label}", Math.Max(20, e.ForwardSeconds + 10), "walking forward into cutscene");
                    bool held = false;
                    double fStart = Time.realtimeSinceStartupAsDouble;
                    while (!late() && Time.realtimeSinceStartupAsDouble - fStart < e.ForwardSeconds)
                    {
                        bool inCtrl = host.View.Current is { World: { PlayerControl: true } };
                        if (!inCtrl) break;
                        if (!held) { held = true; game.ScanInput(0xc8, true); }
                        yield return null;
                    }
                    if (held) game.ScanInput(0xc8, false);
                }

                if (e.WalkSpec.Length > 0)
                {
                    yield return ExecuteWalk(host, game, e.Label, e.WalkSpec, late);
                }

                game.SetSpeed(e.Speed);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = e.Fps > 0 ? e.Fps : -1;

                if (e.WaitSeconds > 0f)
                {
                    Stage($"wait {e.Label}", Math.Max(20, e.WaitSeconds + 15), "cutscene pre-wait");
                    yield return WaitSeconds(e.WaitSeconds, () => { if (e.Confirm) TapConfirm(host); });
                }

                Stage($"measure {e.Label}", Math.Max(30, e.Seconds + 25), $"measuring {e.Label}");
                var lineBox = new List<string>(1);
                yield return MeasureEntry(host, e, clipMax, clipScale, lineBox);
                if (lineBox.Count == 0) { Finish(false, $"{e.Label}: no frames measured"); yield break; }
                Debug.Log("ffx selftest cutscene-smooth: " + lineBox[0]);
                summary.Append(lineBox[0]).Append(" | ");
                summaryFile.AppendLine(lineBox[0]);
            }

            game.SetSpeed(1);
            File.WriteAllText(Path.Combine(_dir, "summary.txt"), summaryFile.ToString());
            Finish(true, summary.ToString());
        }

        private IEnumerator ExecuteWalk(GameHost host, Interop.FfxGame game, string label, string spec, Func<bool> late)
        {
            // Tokens separated by '+': e.g. r3000+u2000c+p1500 (u/d/l/r/ul/ur/dl/dr/p/w, ms, optional 'c' to tap confirm, 'f' force even without PlayerControl).
            Stage($"walk {label}", 45, $"walking {spec}");
            foreach (var rawTok in spec.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string tok = rawTok.Trim().ToLowerInvariant();
                if (tok.Length == 0) continue;
                bool tapConfirm = false, force = false;
                while (tok.Length > 0 && (tok[tok.Length - 1] == 'c' || tok[tok.Length - 1] == 'f'))
                {
                    if (tok[tok.Length - 1] == 'c') tapConfirm = true;
                    else force = true;
                    tok = tok.Substring(0, tok.Length - 1);
                }
                int idx = 0;
                while (idx < tok.Length && !char.IsDigit(tok[idx])) idx++;
                string dir = tok.Substring(0, idx);
                if (!float.TryParse(tok.Substring(idx), NumberStyles.Float, CultureInfo.InvariantCulture, out float ms)) ms = 1000f;
                int k1 = 0, k2 = 0;
                switch (dir)
                {
                    case "u": k1 = 0xc8; break;
                    case "d": k1 = 0xd0; break;
                    case "l": k1 = 0xcb; break;
                    case "r": k1 = 0xcd; break;
                    case "ul": k1 = 0xc8; k2 = 0xcb; break;
                    case "ur": k1 = 0xc8; k2 = 0xcd; break;
                    case "dl": k1 = 0xd0; k2 = 0xcb; break;
                    case "dr": k1 = 0xd0; k2 = 0xcd; break;
                    case "p": tapConfirm = true; force = true; break;
                    case "w": force = true; break;
                }
                if (k1 != 0) game.ScanInput(k1, true);
                if (k2 != 0) game.ScanInput(k2, true);
                double t0 = Time.realtimeSinceStartupAsDouble;
                double lastTap = -10;
                while (!late() && (Time.realtimeSinceStartupAsDouble - t0) * 1000.0 < ms)
                {
                    var sc = host.View.Current;
                    if (!force && sc != null && !sc.World.PlayerControl) break;
                    if (tapConfirm)
                    {
                        double now = Time.realtimeSinceStartupAsDouble;
                        if (now - lastTap >= 0.30) { lastTap = now; host.TapUpdates(0x1c, 2); }
                    }
                    yield return null;
                }
                if (k1 != 0) game.ScanInput(k1, false);
                if (k2 != 0) game.ScanInput(k2, false);
            }
            var cur = host.View.Current;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx cutscene-walk: {0} done spec={1} ctrl={2} story={3} level={4} actors={5}",
                label, spec, cur?.World.PlayerControl, cur?.World.Story, cur?.World.Level, cur?.Actors.Count));
        }

        private void TapConfirm(GameHost host)
        {
            if (host.View.Current is not { } s) return;
            if (s.World.PlayerControl) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastInput < 0.45) return;
            _lastInput = now;
            host.TapUpdates(0x1c, 2);
        }

        private IEnumerator MeasureEntry(GameHost host, PlanEntry entry, int clipMax, int clipScale, List<string> outLine)
        {
            var game = host.Game!;
            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            using var recUpdate = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Update.ScriptRunBehaviourUpdate");
            using var recLate = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "LateUpdate.ScriptRunBehaviourUpdate");
            using var recCamRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Camera.Render");
            using var recGc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Collect");
            int lastGc0 = GC.CollectionCount(0), lastGc1 = GC.CollectionCount(1), lastGc2 = GC.CollectionCount(2);
            int hitchLogs = 0;

            var workList = new List<double>(1024);
            var renderList = new List<double>(1024);
            var gpuList = new List<double>(1024);
            var gapList = new List<double>(1024);
            var updateMsList = new List<double>(512);
            var camPosTrack = new List<Vector3>(1024);
            var camFwdTrack = new List<Vector3>(1024);
            var camFovTrack = new List<Vector3>(1024);
            var timeTrack = new List<Vector3>(1024);
            var filterTrack = new List<Vector3>(1024);
            var movers = new GameFramesMovers();
            var upfHist = new SortedDictionary<long, int>();

            var csv = new StringBuilder(65536);
            csv.Append("frame,t_s,gap_ms,work_ms,render_ms,gpu_ms,update,prev_update,decoded,alpha,span,cut,ticks,host_updates,host_update_ms,player_ctrl,story,event_frame,cam_x,cam_y,cam_z,cam_fx,cam_fy,cam_fz,cam_fov,ffx_time,fx_update,fx_draws,fx_blended,filter_a\n");

            string clipDir = Path.Combine(_dir, entry.Label);
            ClipEncoder? encoder = null;
            if (clipMax > 0)
            {
                Directory.CreateDirectory(clipDir);
                encoder = new ClipEncoder(clipDir, clipScale);
            }

            // Reset host timing & host_cost windows.
            game.Timing();
            game.HostCost();
            double ticks0 = LastTicks(game);
            long firstUpdate = host.View.Current?.Update ?? 0;
            long lastUpdate = firstUpdate;
            double gameTime0 = host.View.Current?.GameTime ?? 0;
            int clothLate0 = EffectsRuntime.Instance?.Cloth?.Late ?? 0;
            int clothUpdates0 = EffectsRuntime.Instance?.Cloth?.Updates ?? 0;

            int frames = 0, cuts = 0, spanGt1 = 0, alphaClamped = 0, noCtrlFrames = 0;
            int workOver16 = 0, workOver33 = 0, gapOver25 = 0, gapOver50 = 0;
            long lastCutUpdate = -1;
            double updatesTotal = 0, updateSum = 0;
            double start = Time.realtimeSinceStartupAsDouble;
            var endOfFrame = new WaitForEndOfFrame();

            while (Time.realtimeSinceStartupAsDouble - start < entry.Seconds)
            {
                if (entry.Confirm) TapConfirm(host);
                yield return endOfFrame;

                var view = host.View;
                var s = view.Current;
                if (s == null) continue;

                movers.Frame(view, StateView3D.Instance, EffectsRuntime.Instance?.Draw);

                double gapMs = Time.unscaledDeltaTime * 1000.0;
                gapList.Add(gapMs);
                if (gapMs > 25.0) gapOver25++;
                if (gapMs > 50.0) gapOver50++;

                double presentMs = RecMs(recPresent);
                double fpsWaitMs = RecMs(recFps);
                double workMs = recMain.Valid && recMain.LastValue > 0
                    ? Math.Max(0.0, recMain.LastValue * 1e-6 - presentMs - fpsWaitMs) : 0.0;
                double renderMs = RecMs(recRender);
                double gpuMs = RecMs(recGpu);
                if (renderMs <= 0.0 || gpuMs <= 0.0)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, _timings) > 0)
                    {
                        if (renderMs <= 0.0 && _timings[0].cpuRenderThreadFrameTime > 0) renderMs = _timings[0].cpuRenderThreadFrameTime;
                        if (gpuMs <= 0.0 && _timings[0].gpuFrameTime > 0) gpuMs = _timings[0].gpuFrameTime;
                    }
                }
                if (workMs > 0.0)
                {
                    workList.Add(workMs);
                    if (workMs > 16.7) workOver16++;
                    if (workMs > 33.3) workOver33++;
                    int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                    if (workMs > 20.0 && hitchLogs < 15)
                    {
                        hitchLogs++;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx cutscene-hitch: {0} f={1} work={2:F1}ms (upd={3:F1} late={4:F1} cam={5:F1} gc={6:F1} pose={7:F1}) render={8:F1} gpu={9:F1} gcDelta={10}/{11}/{12} upd={13} actors={14} pending={15} fxDraws={16} story={17}",
                            entry.Label, frames, workMs, RecMs(recUpdate), RecMs(recLate), RecMs(recCamRender), RecMs(recGc),
                            StateView3D.Instance?.PoseMs ?? 0.0, renderMs, gpuMs, g0 - lastGc0, g1 - lastGc1, g2 - lastGc2,
                            s.Update, s.Actors.Count, StateView3D.Instance?.ModelsPending ?? 0,
                            EffectsRuntime.Instance?.Draw?.Capture?.Draws.Count ?? 0, s.World.Story));
                    }
                    lastGc0 = g0; lastGc1 = g1; lastGc2 = g2;
                }
                if (renderMs > 0.0) renderList.Add(renderMs);
                if (gpuMs > 0.0) gpuList.Add(gpuMs);

                double frameHostUpdates = 0, frameHostUpdateMs = -1;
                if (game.Timing() is { } win && HostCostTest.Field(win, "updates") is double n && n > 0)
                {
                    frameHostUpdates = n;
                    if (HostCostTest.Field(win, "update_ms") is double cost)
                    {
                        frameHostUpdateMs = cost;
                        updateMsList.Add(cost);
                        updateSum += cost * n;
                    }
                    updatesTotal += n;
                }

                long upd = s.Update;
                long du = upd - lastUpdate;
                lastUpdate = upd;
                upfHist[du] = upfHist.TryGetValue(du, out int c) ? c + 1 : 1;

                if (view.Cut && upd != lastCutUpdate) { cuts++; lastCutUpdate = upd; }
                if (view.Span > 1.01f) spanGt1++;
                if (!view.Cut && view.Alpha >= 0.999f) alphaClamped++;
                if (!s.World.PlayerControl) noCtrlFrames++;

                var cam = StateView3D.ClassicCamera;
                Vector3 cpos = cam != null ? cam.transform.position : Vector3.zero;
                Vector3 cfwd = cam != null ? cam.transform.forward : Vector3.forward;
                float cfov = cam != null ? cam.fieldOfView : 0f;
                float ffxTime = Shader.GetGlobalFloat("_ffx_time");
                float filterA = 0f;
                if (EffectsRuntime.Instance?.Filter is { } filt)
                    for (int k = 0; k < filt.Shown.Length; k++)
                        filterA += filt.Shown[k].Colour.a;

                camPosTrack.Add(cpos);
                camFwdTrack.Add(cfwd);
                camFovTrack.Add(new Vector3(cfov, 0f, 0f));
                timeTrack.Add(new Vector3(ffxTime, 0f, 0f));
                filterTrack.Add(new Vector3(filterA, 0f, 0f));

                var fxDraw = EffectsRuntime.Instance?.Draw;
                double tNow = Time.realtimeSinceStartupAsDouble - start;
                double curTicks = LastTicks(game);

                csv.Append(frames).Append(',')
                    .Append(F(tNow)).Append(',')
                    .Append(F(gapMs)).Append(',')
                    .Append(F(workMs)).Append(',')
                    .Append(F(renderMs)).Append(',')
                    .Append(F(gpuMs)).Append(',')
                    .Append(upd).Append(',')
                    .Append(view.Previous?.Update ?? 0).Append(',')
                    .Append(view.Decoded).Append(',')
                    .Append(F(view.Alpha)).Append(',')
                    .Append(F(view.Span)).Append(',')
                    .Append(view.Cut ? 1 : 0).Append(',')
                    .Append(F(curTicks)).Append(',')
                    .Append(F(frameHostUpdates)).Append(',')
                    .Append(frameHostUpdateMs >= 0 ? F(frameHostUpdateMs) : "").Append(',')
                    .Append(s.World.PlayerControl ? 1 : 0).Append(',')
                    .Append(s.World.Story).Append(',')
                    .Append(s.World.EventFrame).Append(',')
                    .Append(F(cpos.x)).Append(',').Append(F(cpos.y)).Append(',').Append(F(cpos.z)).Append(',')
                    .Append(F(cfwd.x)).Append(',').Append(F(cfwd.y)).Append(',').Append(F(cfwd.z)).Append(',')
                    .Append(F(cfov)).Append(',')
                    .Append(F(ffxTime)).Append(',')
                    .Append(fxDraw?.Capture?.Update ?? 0).Append(',')
                    .Append(fxDraw?.Capture?.Draws.Count ?? 0).Append(',')
                    .Append(fxDraw?.Blended ?? 0).Append(',')
                    .Append(F(filterA)).Append('\n');

                if (encoder != null && frames < clipMax)
                    encoder.Capture(frames);

                frames++;
            }

            if (encoder != null)
            {
                for (double t = Time.realtimeSinceStartupAsDouble; encoder.Pending > 0 && Time.realtimeSinceStartupAsDouble - t < 20;)
                    yield return null;
                encoder.Dispose();
            }

            double elapsed = Time.realtimeSinceStartupAsDouble - start;
            string hostCostLine = game.HostCost(entry.Label);
            double ticks = LastTicks(game) - ticks0;
            long snapUpdates = lastUpdate - firstUpdate;
            double gameTime = (host.View.Current?.GameTime ?? 0) - gameTime0;
            int clothLate = (EffectsRuntime.Instance?.Cloth?.Late ?? 0) - clothLate0;
            int clothUpdates = (EffectsRuntime.Instance?.Cloth?.Updates ?? 0) - clothUpdates0;

            File.WriteAllText(Path.Combine(_dir, entry.Label + ".csv"), csv.ToString());
            string moversSummary = movers.Write(_dir, entry.Label);

            var (camPosS, camPosM) = GameFramesTest.StillShare(camPosTrack, 1e-4f);
            var (camFwdS, camFwdM) = GameFramesTest.StillShare(camFwdTrack, 1e-5f);
            var (camFovS, camFovM) = GameFramesTest.StillShare(camFovTrack, 1e-4f);
            var (timeS, timeM) = GameFramesTest.StillShare(timeTrack, 1e-4f);
            var (filtS, filtM) = GameFramesTest.StillShare(filterTrack, 1e-4f);

            var hist = new StringBuilder();
            foreach (var kv in upfHist) hist.Append(hist.Length > 0 ? " " : "").Append(kv.Key).Append(':').Append(kv.Value);

            var (wMean, wP95, wP99, wMax) = Stats(workList);
            var (rMean, rP95, rP99, _) = Stats(renderList);
            var (gMean, gP95, gP99, _) = Stats(gpuList);
            var (dMean, dP95, dP99, dMax) = Stats(gapList);
            var (uMean, uP95, _, uMax) = Stats(updateMsList);
            if (updatesTotal > 0) uMean = updateSum / updatesTotal;

            string level = host.View.Current?.World.Level ?? "?";
            int story = host.View.Current?.World.Story ?? -1;

            string line = string.Format(CultureInfo.InvariantCulture,
                "{0} ({1} story={2} noCtrl={3}/{4}): {5}f/{6:F2}s ({7:F1}fps) | " +
                "work {8:F2}/{9:F2}/{10:F2}/max{11:F1} (>16.7:{12} >33.3:{13}) " +
                "render {14:F2}/{15:F2}/{16:F2} gpu {17:F2}/{18:F2}/{19:F2} " +
                "gap {20:F2}/{21:F2}/{22:F2}/max{23:F1} (>25:{24} >50:{25}) | " +
                "host upd={26} ({27:F1}/s) ticks={28:F0} ({29:F1}/s, {30:F2}/upd) " +
                "gt={31:F2}x upd_ms={32:F1}/p95={33:F1}/max={34:F1} " +
                "upf={{{35}}} cuts={36} span>1={37} alpha=1:{38}/{4} ({39:F0}%) clothLate={40}/{41} | " +
                "still: camPos={42} camRot={43} camFov={44} time={45} filter={46}{47}{48}",
                entry.Label, level, story, noCtrlFrames, frames, frames, elapsed, frames / Math.Max(elapsed, 1e-3),
                wMean, wP95, wP99, wMax, workOver16, workOver33,
                rMean, rP95, rP99, gMean, gP95, gP99,
                dMean, dP95, dP99, dMax, gapOver25, gapOver50,
                snapUpdates, snapUpdates / Math.Max(elapsed, 1e-3), ticks, ticks / Math.Max(elapsed, 1e-3),
                snapUpdates > 0 ? ticks / snapUpdates : 0,
                gameTime / Math.Max(elapsed, 1e-3), uMean, uP95, uMax,
                hist, cuts, spanGt1, alphaClamped, frames > 0 ? 100.0 * alphaClamped / frames : 0, clothLate, clothUpdates,
                Pct(camPosS, camPosM), Pct(camFwdS, camFwdM), Pct(camFovS, camFovM), Pct(timeS, timeM), Pct(filtS, filtM),
                moversSummary, hostCostLine.Length > 0 ? " | host_cost: " + hostCostLine : "");
            outLine.Add(line);
        }

        private static string Pct(int s, int m) => m > 0 ? FormattableString.Invariant($"{s}/{m}({100.0 * s / m:F0}%)") : "0/0";

        private static (double Mean, double P95, double P99, double Max) Stats(List<double> xs)
        {
            if (xs.Count == 0) return (0, 0, 0, 0);
            xs.Sort();
            double sum = 0;
            for (int i = 0; i < xs.Count; i++) sum += xs[i];
            int p95i = Math.Min(xs.Count - 1, (int)(xs.Count * 0.95));
            int p99i = Math.Min(xs.Count - 1, (int)(xs.Count * 0.99));
            return (sum / xs.Count, xs[p95i], xs[p99i], xs[xs.Count - 1]);
        }

        private static double RecMs(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? r.LastValue * 1e-6 : 0.0;

        private static double LastTicks(Interop.FfxGame game)
        {
            var t = game.State.SnapshotTicks;
            return t is { Length: > 0 } ? t[t.Length - 1] : 0;
        }

        private static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        private void Finish(bool pass, string why)
        {
            _finished = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (cutscene-smooth: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private sealed class ClipEncoder : IDisposable
        {
            private readonly string _dir;
            private readonly int _scale;
            private readonly bool _flip = SystemInfo.graphicsUVStartsAtTop;
            private RenderTexture? _rt, _small;
            private int _pending;
            public int Pending => Volatile.Read(ref _pending);

            public ClipEncoder(string dir, int scale) { _dir = dir; _scale = scale; }

            public void Capture(int frame)
            {
                if (Pending > 24) return;
                int w = Screen.width, h = Screen.height;
                if (_rt == null || _rt.width != w || _rt.height != h)
                {
                    if (_rt != null) { _rt.Release(); UnityEngine.Object.Destroy(_rt); }
                    if (_small != null) { _small.Release(); UnityEngine.Object.Destroy(_small); }
                    _rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                    _small = new RenderTexture(Mathf.Max(w / _scale, 1), Mathf.Max(h / _scale, 1), 0, RenderTextureFormat.ARGB32);
                }
                ScreenCapture.CaptureScreenshotIntoRenderTexture(_rt);
                Graphics.Blit(_rt, _small);
                string path = Path.Combine(_dir, $"{frame:0000}.jpg");
                int sw = _small.width, sh = _small.height;
                Interlocked.Increment(ref _pending);
                AsyncGPUReadback.Request(_small, 0, TextureFormat.RGBA32, req =>
                {
                    if (req.hasError) { Interlocked.Decrement(ref _pending); return; }
                    var bytes = req.GetData<byte>().ToArray();
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            if (_flip) GameFramesTest.FlipRows(bytes, sw * 4, sh);
                            var jpg = ImageConversion.EncodeArrayToJPG(bytes, GraphicsFormat.R8G8B8A8_UNorm, (uint)sw, (uint)sh, 0, 90);
                            File.WriteAllBytes(path, jpg);
                        }
                        finally { Interlocked.Decrement(ref _pending); }
                    });
                });
            }

            public void Dispose()
            {
                if (_rt != null) { _rt.Release(); UnityEngine.Object.Destroy(_rt); _rt = null; }
                if (_small != null) { _small.Release(); UnityEngine.Object.Destroy(_small); _small = null; }
            }
        }
    }
}
