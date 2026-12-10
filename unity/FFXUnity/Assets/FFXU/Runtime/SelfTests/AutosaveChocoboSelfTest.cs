// FFXU (lane B217, autosave-chocobo): automated player self-test (--selftest-autosave-chocobo).
// Covers live verification, stills (chocobo / chocobo+label / text / off / settings), 60 fps clips, real room-change
// autosave trigger, and main/render/GPU cost measurement (hidden vs shown).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle.Overdrive;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    [DefaultExecutionOrder(260)]
    internal sealed class AutosaveChocoboSelfTest : MonoBehaviour
    {
        private string _mode = "verify";
        private string _shotDir = "";
        private string _tag = "autosave";
        private int _warpMap = -1, _warpEnt;
        private int _costSeconds = 4;
        private bool _checkMenu, _checkReal, _done;
        private double _started, _timeout;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-autosave-chocobo") && GameSettings.Arg("selftest-autosave-chocobo") == null)
                return;
            var go = new GameObject("AutosaveChocoboSelfTest");
            DontDestroyOnLoad(go);
            go.AddComponent<AutosaveChocoboSelfTest>();
        }

        private void Start()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _timeout = GameSettings.Int("selftest-timeout", 180);
            _mode = (GameSettings.Arg("selftest-autosave-chocobo") ?? "verify").Trim().ToLowerInvariant();
            if (_mode.Length == 0) _mode = "verify";

            string? dir = GameSettings.Arg("autosave-shots") ?? GameSettings.Arg("shot-dir");
            if (!string.IsNullOrEmpty(dir))
                _shotDir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);

            string? tag = GameSettings.Arg("autosave-tag");
            if (!string.IsNullOrEmpty(tag)) _tag = tag;

            if (GameSettings.Arg("autosave-warp") is { Length: > 0 } warp)
            {
                string[] parts = warp.Split(',');
                if (parts.Length >= 1 && ParseInt(parts[0], out int m))
                {
                    _warpMap = m;
                    _warpEnt = parts.Length >= 2 && ParseInt(parts[1], out int e) ? e : 0;
                }
            }

            _costSeconds = Mathf.Clamp(GameSettings.Int("autosave-cost-s", 4), 2, 15);
            _checkMenu = GameSettings.Flag("autosave-check-menu");
            _checkReal = GameSettings.Flag("autosave-check-real");

            StartCoroutine(Run());
        }

        private static bool ParseInt(string s, out int value)
        {
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private bool Late() => Time.realtimeSinceStartupAsDouble - _started > _timeout;

        private static bool WorldReady(GameHost host) =>
            host.View.Current is { } s && !s.World.MapLoading && s.World.PlayerControl
            && StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.Posed.Models > 0;

        private IEnumerator WaitForField(GameHost host, int? wantMap = null, double maxWait = 45.0)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + maxWait;
            double readySince = -1;
            while (Time.realtimeSinceStartupAsDouble < deadline && !Late())
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                bool ok = WorldReady(host) && (!wantMap.HasValue || host.View.Current!.World.Map == wantMap.Value);
                if (ok)
                {
                    if (readySince < 0) readySince = Time.realtimeSinceStartupAsDouble;
                    if (Time.realtimeSinceStartupAsDouble - readySince >= 0.8) yield break;
                }
                else readySince = -1;
                yield return null;
            }
            Finish(false, $"timed out waiting for field (map={host.View.Current?.World.Map}, level={host.View.Current?.World.Level})");
        }

        private IEnumerator Run()
        {
            while ((GameHost.Instance is not { Started: true, Game: { } } || Ui.Instance == null) && !Late())
                yield return null;
            if (Late() || GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui)
            { Finish(false, "game host or UI did not start"); yield break; }

            game.SetFocus(true);
            yield return WaitForField(host);
            if (_done) yield break;

            if (_warpMap >= 0 && host.View.Current?.World.Map != _warpMap)
            {
                if (!game.RequestMapJump(_warpMap, _warpEnt))
                { Finish(false, $"RequestMapJump({_warpMap},{_warpEnt}) refused: {game.LastError}"); yield break; }
                yield return WaitForField(host, _warpMap, 30.0);
                if (_done) yield break;
            }

            if (ui.Autosave == null) { Finish(false, "Ui.Autosave is null"); yield break; }

            switch (_mode)
            {
                case "clip":
                    yield return RunClip(host, ui);
                    break;
                case "cost":
                    yield return RunCost(ui);
                    break;
                default:
                    yield return RunVerify(host, ui);
                    break;
            }
        }

        private IEnumerator RunVerify(GameHost host, Ui ui)
        {
            var auto = ui.Autosave!;
            var s = host.View.Current!;
            string look = LiveLook.Classic ? "Classic" : "Remastered";

            // 1. Chocobo mode without "Saving" label.
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            AutosaveChocobo.LabelOverrideForTest = false;
            ui.Flash.AutosaveUntil = Time.realtimeSinceStartupAsDouble + 12.0;

            double waitEnd = Time.realtimeSinceStartupAsDouble + 3.0;
            while (!auto.FullyVisible && Time.realtimeSinceStartupAsDouble < waitEnd) yield return null;
            if (!auto.FullyVisible) { Finish(false, $"chocobo did not fade in (visible={auto.Visible}, alpha={auto.Alpha:F2})"); yield break; }

            // Let a few run-cycle frames tick so layout and animation are settled.
            int startFrame = auto.Frame;
            double animWait = Time.realtimeSinceStartupAsDouble + 0.35;
            bool animated = false;
            while (Time.realtimeSinceStartupAsDouble < animWait)
            {
                if (auto.Frame != startFrame) animated = true;
                yield return null;
            }
            if (!animated) { Finish(false, "chocobo run-cycle frame did not advance"); yield break; }

            var wb = auto.WorldBound;
            float panelScale = ui.PanelScale;
            float pxW = wb.width * panelScale;
            float pxH = wb.height * panelScale;
            Say($"size panel={wb.width:F1}x{wb.height:F1} px={pxW:F1}x{pxH:F1} scale={panelScale:F3} screen={Screen.width}x{Screen.height} look={look} map={s.World.Map} level={s.World.Level}");

            if (Screen.width == 1920 && Screen.height == 1080 && Mathf.Approximately(UserSettings.Current.UiScale, 1f))
            {
                if (pxH < 48f || pxH > 64f)
                { Finish(false, $"chocobo height {pxH:F1} px at 1920x1080 outside expected 48-64 px range"); yield break; }
            }

            if (_shotDir.Length > 0) yield return CapturePng($"{_tag}-chocobo.png");

            // 2. Chocobo mode WITH small "Saving" text beside it (comparison picture).
            AutosaveChocobo.LabelOverrideForTest = true;
            ui.Flash.AutosaveUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            yield return null;
            yield return null;
            if (_shotDir.Length > 0) yield return CapturePng($"{_tag}-chocobo-label.png");

            // 3. Text mode ("Autosaving…").
            AutosaveChocobo.LabelOverrideForTest = null;
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Text;
            ui.Flash.AutosaveUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            yield return null;
            yield return null;
            if (_shotDir.Length > 0) yield return CapturePng($"{_tag}-text.png");

            // 4. Off mode: must hide even while AutosaveUntil is in the future.
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Off;
            ui.Flash.AutosaveUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            yield return null;
            yield return null;
            if (auto.Visible || auto.Root.style.display.value != DisplayStyle.None)
            { Finish(false, "Off mode did not hide autosave indicator"); yield break; }
            if (_shotDir.Length > 0) yield return CapturePng($"{_tag}-off.png");

            // 5. Optional: Esc menu layering + Settings › Interface row check.
            if (_checkMenu)
            {
                AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
                ui.Flash.AutosaveUntil = Time.realtimeSinceStartupAsDouble + 12.0;
                double t0 = Time.realtimeSinceStartupAsDouble;
                while (!auto.FullyVisible && Time.realtimeSinceStartupAsDouble - t0 < 2.0) yield return null;

                // Wait for PauseView warm-up, then open Home -> Settings -> Interface.
                double warmEnd = Time.realtimeSinceStartupAsDouble + 15.0;
                while (!ui.Pause.Warm && Time.realtimeSinceStartupAsDouble < warmEnd) yield return null;
                if (!ui.Pause.Warm) { Finish(false, "PauseView did not warm up"); yield break; }

                // Check visual tree draw order: Pause.Layer must be after SafeArea.
                var root = ui.OverlayRoot;
                if (root != null)
                {
                    int safeIdx = root.IndexOf(ui.SafeArea);
                    int pauseIdx = root.IndexOf(ui.Pause.Layer);
                    if (safeIdx < 0 || pauseIdx <= safeIdx)
                    { Finish(false, $"draw order broken: SafeArea={safeIdx}, Pause.Layer={pauseIdx}"); yield break; }
                    Say($"draw_order ok SafeArea={safeIdx} < Pause.Layer={pauseIdx}");
                }

                // Open Settings › Interface and take a picture of the new setting row.
                ui.Pause.OpenForTest();
                yield return null;
                ui.Pause.SelectHome(PauseView.HomeRow.Settings);
                ui.Pause.SetCategoryForTest(OptionsPanel.InterfacePage);
                yield return new WaitForSecondsRealtime(0.2f);
                if (_shotDir.Length > 0) yield return CapturePng($"{_tag}-settings-interface.png");
                ui.Pause.Resume();
                yield return null;
            }

            // 6. Optional: real game-triggered autosave on a room change.
            if (_checkReal)
            {
                AutosaveChocobo.ModeOverrideForTest = null;
                AutosaveChocobo.LabelOverrideForTest = null;
                ui.Flash.AutosaveUntil = 0;
                yield return null;
                int beforeSeq = ui.Flash.AutosaveSeq;
                int curMap = host.View.Current!.World.Map;
                int targetMap = curMap == 70 ? 67 : 70;
                int targetEnt = targetMap == 67 ? 3 : 2;
                if (!host.Game!.RequestMapJump(targetMap, targetEnt))
                { Finish(false, $"real-autosave RequestMapJump({targetMap},{targetEnt}) refused"); yield break; }

                double deadline = Time.realtimeSinceStartupAsDouble + 25.0;
                bool sawSeq = false, sawVisible = false;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    if (ui.Flash.AutosaveSeq > beforeSeq) sawSeq = true;
                    if (sawSeq && auto.Visible) { sawVisible = true; break; }
                    yield return null;
                }
                Say($"real_autosave map={curMap}->{targetMap} seq={beforeSeq}->{ui.Flash.AutosaveSeq} visible={sawVisible}");
                if (!sawSeq || !sawVisible)
                { Finish(false, $"real room-change autosave did not trigger indicator (seq {beforeSeq}->{ui.Flash.AutosaveSeq}, vis={sawVisible})"); yield break; }
                // Wait for full fade-in and capture the real room-change autosave picture!
                double fadeWait = Time.realtimeSinceStartupAsDouble + 1.0;
                while (!auto.FullyVisible && Time.realtimeSinceStartupAsDouble < fadeWait) yield return null;
                if (_shotDir.Length > 0) yield return CapturePng($"{_tag}-real-autosave.png");
            }

            AutosaveChocobo.ResetForTest();
            ui.Flash.AutosaveUntil = 0;
            Finish(true, $"verify ok ({Screen.width}x{Screen.height}, {look}, px={pxW:F1}x{pxH:F1}, map={s.World.Map})");
        }

        private IEnumerator RunClip(GameHost host, Ui ui)
        {
            if (_shotDir.Length == 0) { Finish(false, "clip mode requires --autosave-shots=DIR"); yield break; }
            var auto = ui.Autosave!;
            string look = LiveLook.Classic ? "Classic" : "Remastered";

            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            AutosaveChocobo.LabelOverrideForTest = null;
            ui.Flash.AutosaveUntil = 0;
            yield return null;
            yield return null;

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            yield return new WaitForSecondsRealtime(0.25f);

            string clipDir = Path.Combine(_shotDir, _tag);
            var clip = new FrameClip(clipDir, 300);
            var endOfFrame = new WaitForEndOfFrame();

            // 12 frames (~0.2 s) hidden before autosave starts.
            for (int i = 0; i < 12; i++)
            {
                yield return endOfFrame;
                clip.Frame(host.View.Current?.Update ?? 0);
            }

            // Full 3.0 s real autosave window (0.2 s fade-in, 2.6 s run, 0.2 s fade-out).
            double start = Time.realtimeSinceStartupAsDouble;
            double until = start + 3.0;
            ui.Flash.AutosaveUntil = until;

            int postFrames = 0;
            while (clip.Frames < 260 && Time.realtimeSinceStartupAsDouble - start < 4.5)
            {
                yield return endOfFrame;
                clip.Frame(host.View.Current?.Update ?? 0);
                if (Time.realtimeSinceStartupAsDouble >= until && !auto.Visible)
                {
                    postFrames++;
                    if (postFrames >= 12) break;
                }
            }

            double drainEnd = Time.realtimeSinceStartupAsDouble + 15.0;
            while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drainEnd) yield return null;
            clip.Close();
            AutosaveChocobo.ResetForTest();

            Say($"clip dir={clipDir} frames={clip.Frames} skipped={clip.Skipped} size={Screen.width}x{Screen.height} look={look}");
            if (clip.Frames < 100) { Finish(false, $"clip captured too few frames ({clip.Frames})"); yield break; }
            Finish(true, $"clip ok: {clip.Frames} frames ({clip.Skipped} skipped) at {Screen.width}x{Screen.height} ({look})");
        }

        private IEnumerator RunCost(Ui ui)
        {
            var auto = ui.Autosave!;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            AutosaveChocobo.ModeOverrideForTest = AutosaveIndicatorMode.Chocobo;
            AutosaveChocobo.LabelOverrideForTest = null;

            using var recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var recGpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");

            double hiddenMainMean = 0, hiddenRenderMean = 0, hiddenGpuMean = 0;
            double shownMainMean = 0, shownRenderMean = 0, shownGpuMean = 0;
            double hidden2MainMean = 0, hidden2RenderMean = 0, hidden2GpuMean = 0;

            IEnumerator Measure(string phase, bool keepShown, Action<double, double, double> record)
            {
                double warmEnd = Time.realtimeSinceStartupAsDouble + 0.8;
                while (Time.realtimeSinceStartupAsDouble < warmEnd)
                {
                    ui.Flash.AutosaveUntil = keepShown ? Time.realtimeSinceStartupAsDouble + 3.0 : 0;
                    yield return null;
                }

                var mainWork = new List<double>(1024);
                var renderMs = new List<double>(1024);
                var gpuMs = new List<double>(1024);
                var frameGap = new List<double>(1024);

                double start = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - start < _costSeconds)
                {
                    ui.Flash.AutosaveUntil = keepShown ? Time.realtimeSinceStartupAsDouble + 3.0 : 0;
                    yield return null;
                    frameGap.Add(Time.unscaledDeltaTime * 1000.0);
                    if (recMain.Valid && recMain.LastValue > 0)
                    {
                        double main = recMain.LastValue * 1e-6;
                        double wp = recWaitPresent.Valid && recWaitPresent.LastValue > 0 ? recWaitPresent.LastValue * 1e-6 : 0.0;
                        double wf = recWaitFps.Valid && recWaitFps.LastValue > 0 ? recWaitFps.LastValue * 1e-6 : 0.0;
                        mainWork.Add(Math.Max(0.0, main - wp - wf));
                    }
                    if (recRender.Valid && recRender.LastValue > 0) renderMs.Add(recRender.LastValue * 1e-6);
                    if (recGpu.Valid && recGpu.LastValue > 0) gpuMs.Add(recGpu.LastValue * 1e-6);
                }

                double mMean = Mean(mainWork), rMean = Mean(renderMs), gMean = Mean(gpuMs);
                double gapMean = Mean(frameGap);
                double fps = gapMean > 0.01 ? 1000.0 / gapMean : 0.0;
                record(mMean, rMean, gMean);
                Say(string.Format(CultureInfo.InvariantCulture,
                    "cost phase={0} frames={1} {2}x{3} main_work mean={4:F3}ms p95={5:F3}ms | render mean={6:F3}ms p95={7:F3}ms | gpu mean={8:F3}ms p95={9:F3}ms | frame_gap mean={10:F3}ms ({11:F1} fps) vis={12}",
                    phase, frameGap.Count, Screen.width, Screen.height,
                    mMean, Pct(mainWork, 0.95), rMean, Pct(renderMs, 0.95),
                    gMean, Pct(gpuMs, 0.95), gapMean, fps, auto.Visible));
            }

            yield return Measure("hidden_before", false, (m, r, g) => { hiddenMainMean = m; hiddenRenderMean = r; hiddenGpuMean = g; });
            yield return Measure("shown_chocobo", true, (m, r, g) => { shownMainMean = m; shownRenderMean = r; shownGpuMean = g; });
            yield return Measure("hidden_after", false, (m, r, g) => { hidden2MainMean = m; hidden2RenderMean = r; hidden2GpuMean = g; });

            double baseMain = 0.5 * (hiddenMainMean + hidden2MainMean);
            double baseRender = 0.5 * (hiddenRenderMean + hidden2RenderMean);
            double baseGpu = 0.5 * (hiddenGpuMean + hidden2GpuMean);

            Say(string.Format(CultureInfo.InvariantCulture,
                "cost delta (shown - hidden_avg): main={0:+0.000;-0.000;0.000}ms render={1:+0.000;-0.000;0.000}ms gpu={2:+0.000;-0.000;0.000}ms",
                shownMainMean - baseMain, shownRenderMean - baseRender, shownGpuMean - baseGpu));

            AutosaveChocobo.ResetForTest();
            ui.Flash.AutosaveUntil = 0;
            Finish(true, string.Format(CultureInfo.InvariantCulture,
                "cost ok ({0}x{1}): delta main={2:+0.000;-0.000}ms render={3:+0.000;-0.000}ms gpu={4:+0.000;-0.000}ms",
                Screen.width, Screen.height, shownMainMean - baseMain, shownRenderMean - baseRender, shownGpuMean - baseGpu));
        }

        private IEnumerator CapturePng(string filename)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                Directory.CreateDirectory(_shotDir);
                string path = Path.Combine(_shotDir, filename);
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Say($"picture {path}");
            }
            finally { Destroy(tex); }
        }

        private static double Mean(List<double> v)
        {
            if (v.Count == 0) return 0.0;
            double s = 0;
            for (int i = 0; i < v.Count; i++) s += v[i];
            return s / v.Count;
        }

        private static double Pct(List<double> v, double p)
        {
            if (v.Count == 0) return 0.0;
            var copy = new List<double>(v);
            copy.Sort();
            int idx = Mathf.Clamp((int)Math.Floor(p * (copy.Count - 1)), 0, copy.Count - 1);
            return copy[idx];
        }

        private static void Say(string msg) => Debug.Log($"ffx autosave-chocobo: {msg}");

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (autosave-chocobo: {why})");
            StartCoroutine(QuitSoon(pass));
        }

        private static IEnumerator QuitSoon(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            Application.Quit(pass ? 0 : 1);
        }
    }
}
