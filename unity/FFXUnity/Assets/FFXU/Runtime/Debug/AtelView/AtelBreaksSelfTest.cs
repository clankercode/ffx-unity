// FFXU (lane B73, atel-breaks): automated player self-test (--selftest-atel-breaks).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.UI;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// <c>--selftest-atel-breaks --devsave=7 --assume-focus --mute [--watch-devsave=N] [--breaks-shots=DIR]
    /// [--breaks-cost=S] [--probe-story-saves=A,B,...]</c>.
    /// Verifies:
    /// 1. Zero per-frame native/break polling when closed and unarmed.
    /// 2. Instruction breakpoint on save 7: records script block checksum, sets a breakpoint on an actively
    ///    executed instruction, waits for hit (paused, banner shown, worker and line selected), captures
    ///    <c>01-bp-hit.png</c>, steps 1 update, clears the breakpoint, proves the script block checksum is
    ///    restored byte-exact, and resumes gameplay.
    /// 3. Story-progress watch on a developer save where progress changes soon after load (<c>--watch-devsave</c>):
    ///    arms "Break when story progress changes", closes the view to prove auto-open on hit, loads the save,
    ///    sees the hit with controller/worker/PC and old-&gt;new values, captures <c>02-watch-hit.png</c>, disarms,
    ///    resumes, closes, and confirms zero polling again.
    /// 4. Optional <c>--breaks-cost=S</c>: measures unarmed closed, watch-armed closed, and watch-armed open
    ///    main-thread work minus waits (mean, p95, p99), render, GPU, and frame gap.
    /// </summary>
    [DefaultExecutionOrder(1113)]
    internal sealed class AtelBreaksSelfTest : MonoBehaviour
    {
        private const double StepLimit = 10.0;
        private const int DefaultWatchDevSave = 6;

        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-atel-breaks"))
                new GameObject("Atel breaks self-test").AddComponent<AtelBreaksSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private static void Say(string what) => Debug.Log($"ffx selftest atel-breaks: {what}");

        private static bool FieldReady()
        {
            if (GameHost.Instance is not { Started: true } host || host.StartupPackPending) return false;
            if (host.View.Current is not { } s) return false;
            if (Ui.Instance is not { Pause: { Warm: true } }) return false;
            return !s.World.MapChange && s.World.PlayerControl && !s.World.Battle;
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
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);

            // Wait for initial save (--devsave=7) field ready.
            double readySince = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "field with player control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } err }) { Finish(false, $"game failed: {err}"); yield break; }
                if (FieldReady())
                {
                    if (readySince < 0) readySince = now;
                }
                else
                {
                    readySince = -1;
                }
                if (readySince >= 0 && now - readySince > 1.0) break;
                yield return null;
            }

            var host = GameHost.Instance!;
            var game = host.Game!;
            if (AtelView.Instance is not { } view)
            {
                Finish(false, "AtelView is not installed (not a dev build?)");
                yield break;
            }

            // Optional discovery mode: --probe-story-saves=1,2,3,6,8,...
            string? probeArg = GameSettings.Arg("probe-story-saves");
            if (!string.IsNullOrEmpty(probeArg))
            {
                yield return ProbeStorySaves(host, view, probeArg!);
                yield break;
            }

            string? shots = GameSettings.Arg("breaks-shots") is { Length: > 0 } d
                ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d))
                : null;

            // 1. Verify zero per-frame work while closed and unarmed.
            long wPolls0 = view.NativePollCount;
            long bPolls0 = view.BreaksSeqPollCount;
            for (int i = 0; i < 30; i++) yield return null;
            if (view.NativePollCount != wPolls0 || view.BreaksSeqPollCount != bPolls0)
            {
                Finish(false, $"unarmed closed view polled native ({wPolls0}->{view.NativePollCount}, seq {bPolls0}->{view.BreaksSeqPollCount})");
                yield break;
            }
            Say("unarmed closed check ok: 0 native polls and 0 break-seq polls over 30 frames");

            // 2. Instruction breakpoint on save 7 (bsil0000).
            view.Show(host);
            double began = Time.realtimeSinceStartupAsDouble;
            while ((!view.IsOpen || view.Script == null || !view.Script.Ready || view.LastLiveWorkers.Count == 0)
                && Time.realtimeSinceStartupAsDouble - began < StepLimit)
            {
                yield return null;
            }
            if (view.Script == null || !view.Script.Ready)
            {
                Finish(false, "Atel view did not disassemble save 7");
                yield break;
            }

            if (!game.AtelBlockChecksum(0, out ulong hashBefore, out uint lenBefore) || lenBefore == 0)
            {
                Finish(false, "AtelBlockChecksum failed before setting breakpoint");
                yield break;
            }
            Say($"save 7 block checksum before BP: 0x{hashBefore:x16} ({lenBefore} bytes)");

            // Sample live workers for ~1.5s to pick an actively executing instruction offset on controller 0
            // (preferring a PC offset observed on a worker that moved, else any active PC seen repeatedly).
            var seenCounts = new Dictionary<uint, int>();
            var movedOffsets = new HashSet<uint>();
            var workerLastPc = new Dictionary<int, uint>();
            double sampleEnd = Time.realtimeSinceStartupAsDouble + 1.5;
            while (Time.realtimeSinceStartupAsDouble < sampleEnd)
            {
                yield return null;
                var live = view.LastLiveWorkers;
                for (int i = 0; i < live.Count; i++)
                {
                    var lw = live[i];
                    if (lw.Controller != 0 || !lw.HasPcOffset || lw.Pc == 0) continue;
                    if (view.State.FindWorkerAndLineForOffset(lw.Index, lw.PcOffset, out _, out _))
                    {
                        seenCounts.TryGetValue(lw.PcOffset, out int cnt);
                        seenCounts[lw.PcOffset] = cnt + 1;
                        if (lw.PcMoved || (workerLastPc.TryGetValue(lw.Index, out uint prev) && prev != lw.PcOffset))
                            movedOffsets.Add(lw.PcOffset);
                        workerLastPc[lw.Index] = lw.PcOffset;
                    }
                }
            }

            uint chosenOffset = uint.MaxValue;
            int bestScore = -1;
            foreach (var kv in seenCounts)
            {
                int score = kv.Value + (movedOffsets.Contains(kv.Key) ? 10000 : 0);
                if (score > bestScore)
                {
                    bestScore = score;
                    chosenOffset = kv.Key;
                }
            }
            if (chosenOffset == uint.MaxValue)
            {
                Finish(false, "could not find an active instruction offset on controller 0");
                yield break;
            }
            Say($"setting instruction breakpoint at ctrl 0 @ 0x{chosenOffset:x4} (moved={movedOffsets.Contains(chosenOffset)}, samples={seenCounts[chosenOffset]})");

            ulong hitSeqBeforeBp = view.ActiveHit?.Seq ?? 0UL;
            if (!view.SetBreakpoint(0, chosenOffset))
            {
                Finish(false, "SetBreakpoint failed: " + view.StatusText);
                yield break;
            }

            // Wait for the breakpoint hit (game pauses at boundary).
            began = Time.realtimeSinceStartupAsDouble;
            bool sawModifiedChecksum = false;
            while (true)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit)
                {
                    Finish(false, $"instruction breakpoint at 0x{chosenOffset:x4} did not hit within {StepLimit}s");
                    yield break;
                }
                if (!sawModifiedChecksum && game.AtelBlockChecksum(0, out ulong hNow, out _) && hNow != hashBefore)
                {
                    sawModifiedChecksum = true;
                    Say($"confirmed 0x40 written to game memory (checksum 0x{hashBefore:x16} -> 0x{hNow:x16})");
                }
                if (view.ActiveHit is { } h && h.Seq != hitSeqBeforeBp && h.IsBreakpoint && game.IsPaused)
                    break;
                yield return null;
            }

            var bpHit = view.ActiveHit!.Value;
            if (!sawModifiedChecksum && game.AtelBlockChecksum(0, out ulong hAtHit, out _) && hAtHit != hashBefore)
            {
                sawModifiedChecksum = true;
                Say($"confirmed 0x40 written to game memory at hit (checksum 0x{hashBefore:x16} -> 0x{hAtHit:x16})");
            }
            if (!sawModifiedChecksum)
            {
                Finish(false, "script block checksum never changed while breakpoint was set");
                yield break;
            }
            if (!view.HitBannerVisible || !view.IsPauseHeld || bpHit.Worker < 0 || bpHit.PcOffset != chosenOffset)
            {
                Finish(false, $"invalid BP hit state: banner={view.HitBannerVisible} pauseHeld={view.IsPauseHeld} hit={bpHit.FormatSummary()}");
                yield break;
            }
            Say($"breakpoint hit verified: {bpHit.FormatSummary()} (selectedWorker={view.SelectedWorker})");
            yield return Shot(shots, "01-bp-hit.png");
            if (_finished) yield break;

            // Step 1 update across the breakpoint (replaced instruction executes once).
            ulong seqBeforeStep = view.LastSeq;
            long updBeforeStep = host.View.Current?.Update ?? 0;
            if (!view.StepOne())
            {
                Finish(false, "StepOne after BP hit failed: " + view.StatusText);
                yield break;
            }
            began = Time.realtimeSinceStartupAsDouble;
            while (view.LastSeq == seqBeforeStep || !game.IsPaused)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit)
                {
                    Finish(false, $"Step 1 after BP hit did not advance and re-park (seq {seqBeforeStep}, upd {updBeforeStep}->{host.View.Current?.Update})");
                    yield break;
                }
                yield return null;
            }
            Say($"stepped 1 update across BP: update {updBeforeStep} -> {host.View.Current?.Update}, seq {seqBeforeStep} -> {view.LastSeq}");

            // Clear the breakpoint while parked and prove script block bytes are back byte-exact!
            if (!view.ClearBreakpoint(0, chosenOffset))
            {
                Finish(false, "ClearBreakpoint returned false");
                yield break;
            }
            if (view.ActiveBreakpointCount != 0)
            {
                Finish(false, $"expected 0 active breakpoints after clear, got {view.ActiveBreakpointCount}");
                yield break;
            }
            if (!game.AtelBlockChecksum(0, out ulong hashAfter, out uint lenAfter))
            {
                Finish(false, "AtelBlockChecksum failed after clearing breakpoint");
                yield break;
            }
            if (hashAfter != hashBefore || lenAfter != lenBefore)
            {
                Finish(false, $"script block NOT restored byte-exact: before=0x{hashBefore:x16}({lenBefore}) after=0x{hashAfter:x16}({lenAfter})");
                yield break;
            }
            Say($"byte-exact restore verified: checksum 0x{hashAfter:x16} == 0x{hashBefore:x16} ({lenAfter} bytes)");

            // Resume and confirm the game plays on cleanly.
            view.DismissHit();
            if (!view.SetPause(false))
            {
                Finish(false, "Resume after BP clear failed");
                yield break;
            }
            long updAfterClear = host.View.Current?.Update ?? 0;
            began = Time.realtimeSinceStartupAsDouble;
            while (game.IsPaused || (host.View.Current?.Update ?? 0) < updAfterClear + 5)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit)
                {
                    Finish(false, "game did not resume after clearing breakpoint");
                    yield break;
                }
                yield return null;
            }
            Say($"game playing cleanly after BP clear (update {updAfterClear} -> {host.View.Current?.Update})");

            // 3. Story-progress watch on a developer save where progress changes soon after load.
            int watchSave = GameSettings.Int("watch-devsave", DefaultWatchDevSave);
            ulong hitSeqBeforeWatch = view.ActiveHit?.Seq ?? bpHit.Seq;
            if (!view.ArmStoryWatch())
            {
                Finish(false, "ArmStoryWatch failed: " + view.StatusText);
                yield break;
            }
            // Close view before requesting the save to prove story watch stays armed and auto-opens on hit.
            view.Close();
            Say($"armed story-progress watch, closed view, requesting devsave {watchSave}");
            if (!game.RequestDevSave(watchSave))
            {
                Finish(false, $"RequestDevSave({watchSave}) failed: " + game.LastError);
                yield break;
            }

            began = Time.realtimeSinceStartupAsDouble;
            double watchLimit = 45.0;
            double lastTap = 0.0;
            game.SetSpeed(4.0);
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - began > watchLimit)
                {
                    game.SetSpeed(1.0);
                    Finish(false, $"story-progress watch on devsave {watchSave} did not hit within {watchLimit}s (story={host.View.Current?.World.Story}, map={host.View.Current?.World.Map})");
                    yield break;
                }
                if (host.Error is { Length: > 0 } err)
                {
                    game.SetSpeed(1.0);
                    Finish(false, $"game failed during story watch: {err}");
                    yield break;
                }
                if (view.ActiveHit is { } wh && wh.Seq != hitSeqBeforeWatch && wh.IsWatch && view.IsOpen && game.IsPaused)
                    break;
                if (!view.IsOpen && now - lastTap > 0.30)
                {
                    host.TapUpdates(0x2e, 2); // Confirm (C) to advance cutscene dialogue
                    lastTap = now;
                }
                yield return null;
            }
            game.SetSpeed(1.0);

            var watchHit = view.ActiveHit!.Value;
            if (!view.HitBannerVisible || !view.IsPauseHeld || watchHit.OldValue == watchHit.NewValue
                || watchHit.Worker < 0 || !watchHit.HasPcOffset)
            {
                Finish(false, $"story watch hit missing details: banner={view.HitBannerVisible} pauseHeld={view.IsPauseHeld} hit={watchHit.FormatSummary()}");
                yield break;
            }
            Say($"story-progress watch hit verified (devsave {watchSave}): {watchHit.FormatSummary()} (selectedWorker={view.SelectedWorker})");
            yield return Shot(shots, "02-watch-hit.png");
            if (_finished) yield break;

            // Disarm watch, resume, close, and verify zero closed polling again.
            view.DisarmWatch();
            view.DismissHit();
            view.SetPause(false);
            long updAfterWatch = host.View.Current?.Update ?? 0;
            began = Time.realtimeSinceStartupAsDouble;
            while (game.IsPaused || (host.View.Current?.Update ?? 0) < updAfterWatch + 5)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit)
                {
                    Finish(false, "game did not resume after story-progress watch hit");
                    yield break;
                }
                yield return null;
            }
            view.Close();
            began = Time.realtimeSinceStartupAsDouble;
            while (view.IsOpen || AtelView.Open)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "view did not close cleanly"); yield break; }
                yield return null;
            }
            if (host.PauseHolds.Held || host.Captured)
            {
                Finish(false, $"pause or input capture leaked after close (pause={host.PauseHolds.Held}, captured={host.Captured})");
                yield break;
            }
            long wPolls1 = view.NativePollCount;
            long bPolls1 = view.BreaksSeqPollCount;
            for (int i = 0; i < 30; i++) yield return null;
            if (view.NativePollCount != wPolls1 || view.BreaksSeqPollCount != bPolls1)
            {
                Finish(false, $"polls continued after disarm+close ({wPolls1}->{view.NativePollCount}, seq {bPolls1}->{view.BreaksSeqPollCount})");
                yield break;
            }
            Say("disarm + close check ok: 0 native polls and 0 break-seq polls over 30 frames");

            // 4. Optional cost benchmark (--breaks-cost=S): reload save 7 steady field and measure.
            int costSeconds = GameSettings.Int("breaks-cost", 0);
            if (costSeconds > 0)
            {
                yield return RunCost(host, view, costSeconds);
                if (_finished) yield break;
            }

            Finish(true, $"bp_off=0x{chosenOffset:x4} bp_restore=exact watch_save={watchSave} story={watchHit.OldValue}->{watchHit.NewValue} w#{watchHit.Worker}@0x{watchHit.PcOffset:x4}");
        }

        private IEnumerator ProbeStorySaves(GameHost host, AtelView view, string list)
        {
            var game = host.Game!;
            string[] parts = list.Split(',');
            foreach (string raw in parts)
            {
                if (!int.TryParse(raw.Trim(), out int saveNum)) continue;
                ulong prevSeq = view.ActiveHit?.Seq ?? 0UL;
                view.ArmStoryWatch();
                view.Close();
                Say($"probe: requesting devsave {saveNum}");
                if (!game.RequestDevSave(saveNum))
                {
                    Say($"probe: devsave {saveNum} request failed: {game.LastError}");
                    continue;
                }
                double t0 = Time.realtimeSinceStartupAsDouble;
                double lastTap = 0.0;
                bool hit = false;
                game.SetSpeed(4.0);
                while (Time.realtimeSinceStartupAsDouble - t0 < 20.0)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (view.ActiveHit is { } h && h.Seq != prevSeq && h.IsWatch)
                    {
                        Say($"probe HIT devsave {saveNum} in {now - t0:F2}s: {h.FormatSummary()} (source={h.Source}, map={host.View.Current?.World.Map})");
                        hit = true;
                        break;
                    }
                    if (!view.IsOpen && now - lastTap > 0.30)
                    {
                        host.TapUpdates(0x2e, 2);
                        lastTap = now;
                    }
                    yield return null;
                }
                game.SetSpeed(1.0);
                if (!hit)
                {
                    Say($"probe NO-HIT devsave {saveNum} (map={host.View.Current?.World.Map}, story={host.View.Current?.World.Story}, ctrl={host.View.Current?.World.PlayerControl})");
                }
                view.DisarmWatch();
                view.DismissHit();
                view.SetPause(false);
                view.Close();
                for (int i = 0; i < 10; i++) yield return null;
            }
            Finish(true, "probe complete");
        }

        private IEnumerator RunCost(GameHost host, AtelView view, int seconds)
        {
            var game = host.Game!;
            Say("cost: reloading devsave 7 for steady-field measurement");
            game.RequestDevSave(7);
            double began = Time.realtimeSinceStartupAsDouble;
            double steadySince = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - began > 30.0) { Finish(false, "devsave 7 did not become ready for cost run"); yield break; }
                if (FieldReady() && host.View.Current?.World.Map == 70)
                {
                    if (steadySince < 0) steadySince = now;
                }
                else
                {
                    steadySince = -1;
                }
                if (steadySince >= 0 && now - steadySince > 1.5) break;
                yield return null;
            }

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");

            string[] phases = new[] { "unarmed_closed", "watch_armed_closed", "watch_armed_open", "unarmed_closed_after" };
            for (int p = 0; p < phases.Length; p++)
            {
                if (p == 0 || p == 3)
                {
                    view.DisarmWatch();
                    view.Close();
                }
                else if (p == 1)
                {
                    view.ArmStoryWatch();
                    view.Close();
                }
                else
                {
                    view.ArmStoryWatch();
                    view.Show(host);
                }

                // 1.0s warmup
                for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.0;)
                    yield return null;

                long pollsStart = view.NativePollCount + view.BreaksSeqPollCount;
                var mainWork = new List<double>(2048);
                var frameGap = new List<double>(2048);
                var renderMs = new List<double>(2048);
                var gpuMs = new List<double>(2048);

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
                }

                long pollsDelta = (view.NativePollCount + view.BreaksSeqPollCount) - pollsStart;
                Stats(mainWork, out double mMean, out double mP95, out double mP99);
                Stats(renderMs, out double rMean, out double rP95, out double _);
                Stats(gpuMs, out double gMean, out double gP95, out double _);
                Stats(frameGap, out double fMean, out double fP95, out double _);

                Say(string.Format(CultureInfo.InvariantCulture,
                    "cost phase={0} frames={1} {2}x{3} polls={4} main_work mean={5:F3}ms p95={6:F3}ms p99={7:F3}ms | " +
                    "render mean={8:F3}ms p95={9:F3}ms | gpu mean={10:F3}ms p95={11:F3}ms | frame_gap mean={12:F3}ms p95={13:F3}ms",
                    phases[p], frameGap.Count, Screen.width, Screen.height, pollsDelta,
                    mMean, mP95, mP99, rMean, rP95, gMean, gP95, fMean, fP95));
            }

            view.DisarmWatch();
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
            if (pass) Debug.Log($"ffx selftest atel-breaks PASS: {detail}");
            else Debug.LogError($"ffx selftest atel-breaks FAIL: {detail}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
