// FFXU (lane B68, atel-view): automated player self-test (--selftest-atel-view).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.UI;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// <c>--selftest-atel-view --devsave=7 --assume-focus [--battle=F,G,N] [--atel-shots=DIR] [--atel-cost=S]
    /// [--atel-step-until-moved=N]</c>.
    /// Waits for field control (or active battle when <c>--battle</c> is set), opens the debug launcher with <c>~</c>,
    /// chooses "Atel scripts", checks the workers list and disassembly (or clear battle notice), pauses at the frame
    /// boundary, steps 1 update and verifies a PC change or wait state, resumes, closes with Esc, checks control
    /// and updates are back, and optionally captures pictures at every step and measures closed vs open frame work.
    /// </summary>
    [DefaultExecutionOrder(1112)]
    internal sealed class AtelViewSelfTest : MonoBehaviour
    {
        private const double StepLimit = 5.0;

        private Keyboard? _keys;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-atel-view"))
                new GameObject("Atel view self-test").AddComponent<AtelViewSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private static void Say(string what) => Debug.Log($"ffx selftest atel-view: {what}");

        private void Press(params Key[] keys)
        {
            if (_keys == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _keys = InputSystem.AddDevice<Keyboard>();
            }
            _keys.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(keys));
        }

        private IEnumerator Tap(Key key)
        {
            Press(key);
            for (int i = 0; i < 3; i++) yield return null;
            Press();
            for (int i = 0; i < 3; i++) yield return null;
        }

        private static bool Ready(bool expectBattle)
        {
            if (GameHost.Instance is not { Started: true } host || host.StartupPackPending) return false;
            if (host.View.Current is not { } s) return false;
            if (Ui.Instance is not { Pause: { Warm: true } }) return false;
            if (s.World.MapChange) return false;
            return expectBattle ? s.World.Battle : (s.World.PlayerControl && !s.World.Battle);
        }

        private IEnumerator Shot(string? dir, string name)
        {
            if (dir == null) yield break;
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name);
            double meanLuma = 0.0;
            int w = 0, h = 0, byteLen = 0;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                for (int i = 0; i < (attempt == 0 ? 8 : 14); i++) yield return null;
                if (File.Exists(file)) File.Delete(file);
                ScreenCapture.CaptureScreenshot(file);

                double waitStart = Time.realtimeSinceStartupAsDouble;
                long lastLen = -1;
                while (Time.realtimeSinceStartupAsDouble - waitStart < 4.0)
                {
                    yield return null;
                    if (File.Exists(file))
                    {
                        long len = new FileInfo(file).Length;
                        if (len > 0 && len == lastLen) break;
                        lastLen = len;
                    }
                }
                if (!File.Exists(file) || new FileInfo(file).Length == 0) continue;

                byte[] png = File.ReadAllBytes(file);
                byteLen = png.Length;
                var probe = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                meanLuma = 0.0;
                if (ImageConversion.LoadImage(probe, png))
                {
                    w = probe.width;
                    h = probe.height;
                    var px = probe.GetPixels32();
                    long sum = 0;
                    int step = Math.Max(1, px.Length / 4096);
                    int sampled = 0;
                    for (int i = 0; i < px.Length; i += step)
                    {
                        sum += px[i].r + px[i].g + px[i].b;
                        sampled++;
                    }
                    meanLuma = sampled > 0 ? (double)sum / (sampled * 3.0) : 0.0;
                }
                Destroy(probe);
                if (meanLuma >= 5.0) break;
                Say($"picture {name} read back blank (attempt {attempt + 1}, meanLuma={meanLuma:F1}); retrying");
            }
            if (!File.Exists(file) || byteLen == 0)
            {
                Finish(false, $"screenshot {name} was not written");
                yield break;
            }
            Say($"picture {file} ({w}x{h}, {byteLen} bytes, meanLuma={meanLuma:F1})");
            if (meanLuma < 5.0) Finish(false, $"captured picture {name} appears blank (meanLuma={meanLuma:F1})");
        }

        private IEnumerator Run()
        {
            string? battleArg = GameSettings.Arg("battle");
            bool expectBattle = !string.IsNullOrEmpty(battleArg);
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);

            // Wait for field ready first (needed before RequestBattle when --battle=F,G,N is specified).
            double readySince = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    Finish(false, "field with player control never came");
                    yield break;
                }
                if (GameHost.Instance is { Error: { Length: > 0 } error })
                {
                    Finish(false, $"the game failed: {error}");
                    yield break;
                }
                if (Ready(expectBattle: false))
                {
                    if (readySince < 0) readySince = now;
                }
                else
                {
                    readySince = -1;
                }
                if (readySince >= 0 && now - readySince > 1.2) break;
                yield return null;
            }

            var host = GameHost.Instance!;
            var game = host.Game!;

            // If --battle=F,G,N was passed, queue the battle now and wait for it to start.
            if (expectBattle)
            {
                string[] parts = battleArg!.Split(',');
                if (parts.Length != 3
                    || !int.TryParse(parts[0], out int field)
                    || !int.TryParse(parts[1], out int group)
                    || !int.TryParse(parts[2], out int formation))
                {
                    Finish(false, $"invalid --battle={battleArg} (expected FIELD,GROUP,FORMATION)");
                    yield break;
                }
                Say($"requesting battle {field},{group},{formation}");
                if (!game.RequestBattle(field, group, formation))
                {
                    Finish(false, "RequestBattle failed: " + game.LastError);
                    yield break;
                }
                double battleReadySince = -1;
                while (true)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (now > deadline)
                    {
                        Finish(false, $"battle {battleArg} never started");
                        yield break;
                    }
                    if (host.Error is { Length: > 0 } err)
                    {
                        Finish(false, $"the game failed entering battle: {err}");
                        yield break;
                    }
                    if (Ready(expectBattle: true))
                    {
                        if (battleReadySince < 0) battleReadySince = now;
                    }
                    else
                    {
                        battleReadySince = -1;
                    }
                    if (battleReadySince >= 0 && now - battleReadySince > 2.0) break;
                    yield return null;
                }
            }

            var snap0 = host.View.Current!;
            string? shots = GameSettings.Arg("atel-shots") is { Length: > 0 } d
                ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d))
                : null;

            if (DebugLauncher.Instance is not { } launcher)
            {
                Finish(false, "DebugLauncher is not installed (not a dev build?)");
                yield break;
            }
            if (AtelView.Instance is not { } view)
            {
                Finish(false, "AtelView is not installed");
                yield break;
            }

            // 1. Open debug launcher with ~.
            Say($"ready (map={snap0.World.Map}, event={snap0.World.Event}, battle={snap0.World.Battle}, {Screen.width}x{Screen.height}); opening launcher");
            yield return Tap(Key.Backquote);
            double began = Time.realtimeSinceStartupAsDouble;
            while (!launcher.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "~ did not open debug launcher"); yield break; }
                yield return null;
            }
            if (LauncherEntries.Find("atel-view") == null) { Finish(false, "launcher has no 'atel-view' entry"); yield break; }
            yield return Shot(shots, "01-launcher.png");
            if (_finished) yield break;

            // 2. Choose "Atel scripts" and verify it opens and captures input.
            if (!launcher.Choose("atel-view")) { Finish(false, "could not choose 'atel-view' entry"); yield break; }
            began = Time.realtimeSinceStartupAsDouble;
            while (!view.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Atel scripts view did not open"); yield break; }
                yield return null;
            }
            if (!host.Captured) { Finish(false, "Atel view is open but did not capture game input"); yield break; }

            // Wait briefly for live worker samples from the frame-boundary sampler.
            began = Time.realtimeSinceStartupAsDouble;
            while (view.LastLiveWorkers.Count == 0 && Time.realtimeSinceStartupAsDouble - began < 2.0)
                yield return null;

            var script = view.Script;
            if (script == null) { Finish(false, "Atel view has null script model"); yield break; }

            int totalInsns = 0;
            int namedNatives = 0;
            for (int i = 0; i < script.Workers.Length; i++)
            {
                var w = script.Workers[i];
                totalInsns += w.Instructions.Length;
                for (int j = 0; j < w.Instructions.Length; j++)
                {
                    if (!string.IsNullOrEmpty(w.Instructions[j].NativeName)) namedNatives++;
                }
            }
            if (host.Game is { } g)
            {
                long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
                int jsonChars = g.AtelDisasm(null).Length;
                double cachedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - c0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                Say($"disassembly JSON {jsonChars} chars; a cached fetch took {cachedMs:F1} ms");
            }
            Say($"opened: ready={script.Ready} battle={script.Battle} ctrl={script.Controller} ctrls={script.Controllers.Length} " +
                $"workers={script.Workers.Length} insns={totalInsns} natives={namedNatives} live={view.LastLiveWorkers.Count} source={script.Source}" +
                (string.IsNullOrEmpty(script.Reason) ? "" : $" reason=\"{script.Reason}\""));

            if (expectBattle)
            {
                if (!script.Ready && (!view.NoticeVisible || string.IsNullOrWhiteSpace(view.NoticeText)))
                {
                    Finish(false, "in battle with !script.Ready, view must show a clear notice");
                    yield break;
                }
            }
            else
            {
                if (!script.Ready || script.Workers.Length == 0 || totalInsns == 0)
                {
                    Finish(false, $"field room missing disassembly (ready={script.Ready}, workers={script.Workers.Length}, insns={totalInsns}, reason={script.Reason})");
                    yield break;
                }
                if (namedNatives == 0)
                {
                    Finish(false, "field room disassembly had zero named native functions");
                    yield break;
                }
                // Pick a worker that has a live PC so the open/paused/stepped pictures highlight a live PC line.
                for (int i = 0; i < script.Workers.Length; i++)
                {
                    if (view.State.CurrentPcLineIndex(i) >= 0)
                    {
                        view.SelectWorker(i);
                        break;
                    }
                }
            }
            yield return Shot(shots, "02-open.png");
            if (_finished) yield break;

            // Exercise search when disassembly is available, timing the worst search over the whole script.
            if (script.Ready && totalInsns > 0)
            {
                double worstSearchMs = 0.0;
                string worstQuery = "";
                foreach (string q in new[] { "f", "func", "jmp", "0x1", "zzzz-no-match" })
                {
                    long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    view.SetSearchText(q);
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - s0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    Say($"search '{q}': {view.State.Matches.Count} matches in {ms:F2} ms");
                    if (ms > worstSearchMs) { worstSearchMs = ms; worstQuery = q; }
                }
                Say($"search worst: '{worstQuery}' {worstSearchMs:F2} ms over {totalInsns} instructions");
                view.SetSearchText("func");
                int matches = view.State.Matches.Count;
                Say($"search 'func': {matches} matches");
                if (matches > 0) view.NextSearchMatch();
                view.SetSearchText("");
                // Restore a worker with a live PC for the pause/step pictures.
                for (int i = 0; i < script.Workers.Length; i++)
                {
                    if (view.State.CurrentPcLineIndex(i) >= 0)
                    {
                        view.SelectWorker(i);
                        break;
                    }
                }
            }

            // 3. Pause via the view's GameHost.HoldPause owner.
            if (!view.SetPause(true)) { Finish(false, "SetPause(true) failed: " + view.StatusText); yield break; }
            began = Time.realtimeSinceStartupAsDouble;
            while (!game.IsPaused)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "game did not park after Pause"); yield break; }
                yield return null;
            }
            for (int i = 0; i < 3; i++) yield return null;
            Say($"paused (update={host.View.Current?.Update}, seq={view.LastSeq})");
            yield return Shot(shots, "03-paused.png");
            if (_finished) yield break;

            // Snapshot worker PCs before stepping.
            ulong seqBefore = view.LastSeq;
            long updateBefore = host.View.Current?.Update ?? 0;
            var pcBefore = new Dictionary<long, uint>();
            for (int i = 0; i < view.LastLiveWorkers.Count; i++)
            {
                var lw = view.LastLiveWorkers[i];
                pcBefore[((long)lw.Controller << 16) | lw.Index] = lw.Pc;
            }

            // 4. Step 1 update and check for a PC change or a wait.
            if (!view.StepOne()) { Finish(false, "StepOne() failed: " + view.StatusText); yield break; }
            began = Time.realtimeSinceStartupAsDouble;
            while (view.LastSeq == seqBefore)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit)
                {
                    Finish(false, $"Step 1 did not advance live worker seq (stayed at {seqBefore}, update {updateBefore} -> {host.View.Current?.Update})");
                    yield break;
                }
                yield return null;
            }
            // Wait for game to park again after the single step.
            began = Time.realtimeSinceStartupAsDouble;
            while (!game.IsPaused)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "game did not re-park after Step 1"); yield break; }
                yield return null;
            }
            for (int i = 0; i < 3; i++) yield return null;

            int movedCount = 0;
            int waitCount = 0;
            int activePcCount = 0;
            for (int i = 0; i < view.LastLiveWorkers.Count; i++)
            {
                var lw = view.LastLiveWorkers[i];
                long key = ((long)lw.Controller << 16) | lw.Index;
                bool pcChanged = lw.PcMoved || (pcBefore.TryGetValue(key, out uint oldPc) && oldPc != lw.Pc);
                if (pcChanged) movedCount++;
                if (lw.IsWaiting) waitCount++;
                if (lw.Pc != 0) activePcCount++;
            }
            Say($"stepped 1 update (update {updateBefore} -> {host.View.Current?.Update}, seq {seqBefore} -> {view.LastSeq}): " +
                $"live={view.LastLiveWorkers.Count}, activePc={activePcCount}, moved={movedCount}, waiting={waitCount}");
            if (movedCount == 0 && waitCount == 0 && !expectBattle)
            {
                Finish(false, "after Step 1, saw neither a PC change nor a waiting worker");
                yield break;
            }
            yield return Shot(shots, "04-stepped.png");
            if (_finished) yield break;

            // 4b. Optional (--atel-step-until-moved=N): the default check passes on a waiting worker alone, so it never
            // proves the view shows a moved PC. Step one update at a time, up to N, until a worker of the shown
            // controller reports PcMoved; select it and take a picture of the lit row and its new PC line.
            int stepLimit = GameSettings.Int("atel-step-until-moved", 0);
            if (stepLimit > 0)
            {
                int foundWorker = -1, steps = 0;
                uint movedFrom = 0, movedTo = 0;
                var pcPrev = new Dictionary<int, uint>();
                for (int i = 0; i < view.LastLiveWorkers.Count; i++)
                    if (view.LastLiveWorkers[i].Controller == script.Controller) pcPrev[view.LastLiveWorkers[i].Index] = view.LastLiveWorkers[i].PcOffset;
                while (foundWorker < 0 && steps < stepLimit)
                {
                    ulong seqAt = view.LastSeq;
                    if (!view.StepOne()) { Finish(false, "StepOne() failed while looking for a move: " + view.StatusText); yield break; }
                    steps++;
                    began = Time.realtimeSinceStartupAsDouble;
                    while (view.LastSeq == seqAt || !game.IsPaused)
                    {
                        if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, $"step {steps} did not advance and re-park"); yield break; }
                        yield return null;
                    }
                    for (int i = 0; i < view.LastLiveWorkers.Count; i++)
                    {
                        var lw = view.LastLiveWorkers[i];
                        if (lw.Controller != script.Controller) continue;
                        if (lw.PcMoved && foundWorker < 0)
                        {
                            foundWorker = lw.Index;
                            movedFrom = pcPrev.TryGetValue(lw.Index, out uint was) ? was : uint.MaxValue;
                            movedTo = lw.PcOffset;
                        }
                        pcPrev[lw.Index] = lw.PcOffset;
                    }
                }
                if (foundWorker < 0) { Finish(false, $"no worker of controller {script.Controller} moved its PC in {steps} steps"); yield break; }
                view.SelectWorker(foundWorker);
                for (int i = 0; i < 3; i++) yield return null;
                int pcLine = view.State.CurrentPcLineIndex(foundWorker);
                bool lit = view.State.TryGetLiveWorker(foundWorker, out var shown) && shown.PcMoved;
                Say($"moved PC after {steps} more step(s): worker #{foundWorker} 0x{movedFrom:x4} -> 0x{movedTo:x4}, " +
                    $"shown line {pcLine}, row lit={lit}, selected={view.SelectedWorker}");
                if (pcLine < 0 || !lit) { Finish(false, $"moved worker #{foundWorker} not shown as moved (line {pcLine}, lit {lit})"); yield break; }
                yield return Shot(shots, "04b-moved.png");
                if (_finished) yield break;
            }

            // 5. Resume via the view.
            if (!view.SetPause(false)) { Finish(false, "SetPause(false) failed: " + view.StatusText); yield break; }
            long updateAtResume = host.View.Current?.Update ?? 0;
            began = Time.realtimeSinceStartupAsDouble;
            while (game.IsPaused || (host.View.Current?.Update ?? 0) <= updateAtResume + 2)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "game did not resume after Resume"); yield break; }
                yield return null;
            }
            Say($"resumed (update {updateAtResume} -> {host.View.Current?.Update})");
            yield return Shot(shots, "05-resumed.png");
            if (_finished) yield break;

            // 6. Close with Esc and verify control & pause holds are released.
            yield return Tap(Key.Escape);
            began = Time.realtimeSinceStartupAsDouble;
            while (view.IsOpen || AtelView.Open)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Esc did not close Atel view / release input"); yield break; }
                yield return null;
            }
            if (host.Captured) { Finish(false, "game input remained captured after closing Atel view"); yield break; }
            if (view.IsPauseHeld || host.PauseHolds.Held) { Finish(false, "pause hold remained active after closing Atel view"); yield break; }

            long updateAfterClose = host.View.Current?.Update ?? 0;
            began = Time.realtimeSinceStartupAsDouble;
            while ((host.View.Current?.Update ?? 0) <= updateAfterClose + 3)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "game updates stopped after closing Atel view"); yield break; }
                yield return null;
            }
            if (!expectBattle && host.View.Current is { } snapAfter && !snapAfter.World.PlayerControl)
            {
                Finish(false, "player control was not back after closing Atel view");
                yield break;
            }
            // Confirm zero native polls occur while closed across 30 frames.
            long pollsAtClose = view.NativePollCount;
            for (int i = 0; i < 30; i++) yield return null;
            if (view.NativePollCount != pollsAtClose)
            {
                Finish(false, $"AtelView polled native workers while closed ({pollsAtClose} -> {view.NativePollCount})");
                yield break;
            }
            Say("closed check ok: 0 native polls over 30 closed frames");
            yield return Shot(shots, "06-closed.png");
            if (_finished) yield break;

            // 7. Optional closed vs open frame-work cost measurement (--atel-cost=S).
            int costSeconds = GameSettings.Int("atel-cost", 0);
            if (costSeconds > 0)
            {
                yield return RunCost(host, view, costSeconds);
                if (_finished) yield break;
            }

            Finish(true, $"map={snap0.World.Map} battle={expectBattle} workers={script.Workers.Length} insns={totalInsns} natives={namedNatives} moved={movedCount} wait={waitCount} control=ok");
        }

        private IEnumerator RunCost(GameHost host, AtelView view, int seconds)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");

            string[] phaseNames = new[] { "closed_before", "open", "closed_after" };
            for (int p = 0; p < phaseNames.Length; p++)
            {
                bool openPhase = p == 1;
                if (openPhase) view.Show(host);
                else view.Close();

                // 1.0s warmup
                for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.0;)
                    yield return null;

                var mainWork = new List<double>(2048);
                var frameGap = new List<double>(2048);
                var renderMs = new List<double>(2048);
                var gpuMs = new List<double>(2048);
                var pollMs = new List<double>(2048);
                var syncMs = new List<double>(2048);

                double start = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    yield return null;
                    frameGap.Add(Time.unscaledDeltaTime * 1000.0);
                    if (recMain.Valid && recMain.LastValue > 0)
                    {
                        double main = recMain.LastValue * 1e-6;
                        double waitP = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0.0;
                        double waitF = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0.0;
                        mainWork.Add(Math.Max(0.0, main - waitP - waitF));
                    }
                    if (recRender.Valid && recRender.LastValue > 0) renderMs.Add(recRender.LastValue * 1e-6);
                    if (recGpu.Valid && recGpu.LastValue > 0) gpuMs.Add(recGpu.LastValue * 1e-6);
                    if (openPhase)
                    {
                        pollMs.Add(view.LastPollWorkersMs);
                        syncMs.Add(view.LastUiSyncMs);
                    }
                }

                Stats(mainWork, out double mMean, out double mP95, out double mP99);
                Stats(renderMs, out double rMean, out double rP95, out double _);
                Stats(gpuMs, out double gMean, out double gP95, out double _);
                Stats(frameGap, out double fMean, out double fP95, out double _);
                Stats(pollMs, out double pMean, out double pP95, out double _);
                Stats(syncMs, out double sMean, out double sP95, out double _);

                Say(string.Format(CultureInfo.InvariantCulture,
                    "cost phase={0} frames={1} {2}x{3} main_work mean={4:F3}ms p95={5:F3}ms p99={6:F3}ms | " +
                    "render mean={7:F3}ms p95={8:F3}ms | gpu mean={9:F3}ms p95={10:F3}ms | " +
                    "frame_gap mean={11:F3}ms p95={12:F3}ms | poll_workers mean={13:F3}ms p95={14:F3}ms ui_sync mean={15:F3}ms p95={16:F3}ms",
                    phaseNames[p], frameGap.Count, Screen.width, Screen.height,
                    mMean, mP95, mP99, rMean, rP95, gMean, gP95, fMean, fP95, pMean, pP95, sMean, sP95));
            }
            view.Close();
        }

        private static void Stats(List<double> v, out double mean, out double p95, out double p99)
        {
            if (v.Count == 0) { mean = p95 = p99 = -1; return; }
            double sum = 0;
            for (int i = 0; i < v.Count; i++) sum += v[i];
            mean = sum / v.Count;
            var copy = new List<double>(v);
            copy.Sort();
            p95 = copy[Mathf.Clamp((int)Math.Ceiling(copy.Count * 0.95) - 1, 0, copy.Count - 1)];
            p99 = copy[Mathf.Clamp((int)Math.Ceiling(copy.Count * 0.99) - 1, 0, copy.Count - 1)];
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            if (pass) Debug.Log($"ffx selftest atel-view PASS: {detail}");
            else Debug.LogError($"ffx selftest atel-view FAIL: {detail}");
#if !UNITY_EDITOR
            Application.Quit(pass ? 0 : 1);
#endif
        }
    }
}
