// FFXU (lane B155, f11-movie-fill): live self-tests for F11 fullscreen toggle (field, Esc menu, movie)
// and movie side-fill GPU/CPU cost + FSR 3 60 fps pacing benchmark (2560x1080 and 1920x1080).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using FFXU.Runtime.Looks.FrameGen;
using FFXU.Runtime.Looks.Upscale;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace FFXU.Runtime.SelfTests
{
    internal sealed class F11MovieFillSelfTest : MonoBehaviour
    {
        private bool _done;
        private string _stage = "init";
        private readonly SelfTestInput _input = new();
        private PanelSettings? _panelSettings;
        private VisualElement? _displayBack;
        private Image? _displayFill;
        private Image? _displayImage;
        private int _pendingReadbacks;
        private int _blackFrames;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-f11-fill")) return;
            new GameObject("F11MovieFillSelfTest").AddComponent<F11MovieFillSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private void OnDestroy()
        {
            _input.Dispose();
            if (_panelSettings != null) Destroy(_panelSettings);
        }

        private IEnumerator Run()
        {
            OptionsPanel.ReleasePrefsOnQuit = true;
            bool runF11Field = GameSettings.Flag("f11-field");
            bool runF11Movie = GameSettings.Flag("f11-movie");
            bool runFillBench = GameSettings.Flag("movie-fill-bench");
            if (!runF11Field && !runF11Movie && !runFillBench)
                runF11Field = true;

            _stage = "wait-host";
            double deadline = Time.realtimeSinceStartupAsDouble + 45.0;
            while (GameHost.Instance == null
                || GameHost.Instance.Game == null
                || !GameHost.Instance.Started
                || GameHost.Instance.View.Current?.World == null)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, "GameHost / classic library did not start within 45 s"); yield break; }
                yield return null;
            }

            if (runF11Field)
            {
                yield return RunF11FieldAndEscMenu();
                if (_done) yield break;
            }

            if (runF11Movie)
            {
                yield return RunF11Movie();
                if (_done) yield break;
            }

            if (runFillBench)
            {
                yield return RunMovieFillBench();
                if (_done) yield break;
            }

            Finish(true, "all requested f11-movie-fill checks passed");
        }

        // ---- 1. F11 in field and Esc menu (Settings > Display + Settings > Controls) ----

        private IEnumerator RunF11FieldAndEscMenu()
        {
            _stage = "f11-field-wait";
            double deadline = Time.realtimeSinceStartupAsDouble + 45.0;
            while (GameHost.Instance?.View.Current is not { } s || !s.World.PlayerControl || Ui.Instance?.Pause is not { Warm: true })
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, "field with player control never arrived (use --devsave=7)"); yield break; }
                yield return null;
            }
            // Wait until Besaid's room/foliage reveal cover lifts (scene mean > 40/255, matching ResizeSelfTest).
            float sceneMean = 0f;
            double brightEnd = Time.realtimeSinceStartupAsDouble + 20.0;
            while (Time.realtimeSinceStartupAsDouble < brightEnd)
            {
                yield return new WaitForEndOfFrame();
                var probe = ScreenCapture.CaptureScreenshotAsTexture();
                var px = probe.GetPixels32();
                Destroy(probe);
                long sum = 0;
                for (int i = 0; i < px.Length; i++) sum += (px[i].r + px[i].g + px[i].b) / 3;
                sceneMean = px.Length > 0 ? sum / (float)px.Length : 0f;
                if (sceneMean > 40f) break;
                yield return new WaitForSeconds(0.25f);
            }
            if (sceneMean <= 40f)
            { Finish(false, $"field stayed dark before F11 (mean {sceneMean:F1}/255)"); yield break; }
            yield return new WaitForSeconds(0.5f);

            int startW = Screen.width, startH = Screen.height;
            var startMode = Screen.fullScreenMode;
            bool startFs = FullscreenToggle.IsFullscreen(startMode);
            Debug.Log($"ffx f11-check: field start={startW}x{startH} mode={startMode} pos={Screen.mainWindowPosition} mon={Screen.mainWindowDisplayInfo.width}x{Screen.mainWindowDisplayInfo.height}");

            // Toggle 1 in field: windowed <-> borderless fullscreen
            _stage = "f11-field-toggle-1";
            yield return TapF11AndVerify(!startFs, checkBlack: true);
            if (_done) yield break;
            int toggledW = Screen.width, toggledH = Screen.height;
            var toggledMode = Screen.fullScreenMode;
            Debug.Log($"ffx f11-check: field after F11 #1={toggledW}x{toggledH} mode={toggledMode} viewportAspect={Viewport.Current.WindowAspect:F3} blackFrames={_blackFrames}");

            // Toggle 2 in field: back to original mode & size
            _stage = "f11-field-toggle-2";
            yield return TapF11AndVerify(startFs, checkBlack: true);
            if (_done) yield break;
            int backW = Screen.width, backH = Screen.height;
            var backMode = Screen.fullScreenMode;
            Debug.Log($"ffx f11-check: field after F11 #2={backW}x{backH} mode={backMode} pos={Screen.mainWindowPosition} blackFrames={_blackFrames}");
            if (!startFs && (Math.Abs(backW - startW) > 4 || Math.Abs(backH - startH) > 4))
            {
                Finish(false, $"windowed size not restored after F11 round-trip: started {startW}x{startH}, returned {backW}x{backH}");
                yield break;
            }

            // Open Esc menu -> Settings -> Display, verify F11 works inside Esc menu and updates Settings row live
            _stage = "f11-esc-open";
            yield return _input.Tap(Key.Escape);
            double escEnd = Time.realtimeSinceStartupAsDouble + 5.0;
            while (Ui.Instance?.Pause is not { Blocking: true } && Time.realtimeSinceStartupAsDouble < escEnd)
                yield return null;
            if (Ui.Instance?.Pause is not { Blocking: true } pause)
            { Finish(false, "Esc menu did not open"); yield break; }

            var options = pause.Options;
            options.Show(GameHost.Instance?.Game, () => { });
            options.SetCategory(OptionsPanel.DisplayPage);
            yield return null;

            // Check Settings > Controls lists F11 Fullscreen as fixed
            bool ctrlEn = false, ctrlGrey = false;
            if (!options.TryRowTextForTest(OptionsPanel.ControlsPage, "Fullscreen", out string ctrlText)
                || !options.TryRowEnabledForTest(OptionsPanel.ControlsPage, "Fullscreen", out ctrlEn, out ctrlGrey)
                || !ctrlText.Contains("F11") || ctrlEn || !ctrlGrey)
            {
                Finish(false, $"Settings > Controls Fullscreen row wrong: text='{ctrlText}' enabled={ctrlEn} grey={ctrlGrey}");
                yield break;
            }

            options.TryRowTextForTest(OptionsPanel.DisplayPage, "Window mode", out string modeBefore);
            Debug.Log($"ffx f11-check: Esc Settings Display before F11: '{modeBefore}'");

            _stage = "f11-esc-toggle-1";
            bool escStartFs = FullscreenToggle.IsFullscreen(Screen.fullScreenMode);
            yield return TapF11AndVerify(!escStartFs, checkBlack: false);
            if (_done) yield break;
            yield return null;
            options.TryRowTextForTest(OptionsPanel.DisplayPage, "Window mode", out string modeAfter1);
            Debug.Log($"ffx f11-check: Esc Settings Display after F11 #1: '{modeAfter1}' (screen={Screen.width}x{Screen.height} {Screen.fullScreenMode})");
            string wantWord1 = !escStartFs ? "Borderless" : "Windowed";
            if (!modeAfter1.Contains(wantWord1))
            {
                Finish(false, $"Settings > Display did not update on F11 #1: expected '{wantWord1}', got '{modeAfter1}'");
                yield break;
            }

            _stage = "f11-esc-toggle-2";
            yield return TapF11AndVerify(escStartFs, checkBlack: false);
            if (_done) yield break;
            yield return null;
            options.TryRowTextForTest(OptionsPanel.DisplayPage, "Window mode", out string modeAfter2);
            Debug.Log($"ffx f11-check: Esc Settings Display after F11 #2: '{modeAfter2}' (screen={Screen.width}x{Screen.height} {Screen.fullScreenMode})");
            string wantWord2 = escStartFs ? "Borderless" : "Windowed";
            if (!modeAfter2.Contains(wantWord2))
            {
                Finish(false, $"Settings > Display did not update on F11 #2: expected '{wantWord2}', got '{modeAfter2}'");
                yield break;
            }

            if (_blackFrames > 0)
            {
                Finish(false, $"detected {_blackFrames} black frame(s) during F11 toggle in field");
                yield break;
            }
        }

        // ---- 2. F11 during a playing movie ----

        private IEnumerator RunF11Movie()
        {
            _stage = "f11-movie-wait";
            double deadline = Time.realtimeSinceStartupAsDouble + 45.0;
            while (MovieView.Instance is not { IsActive: true, PictureVisible: true })
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, "movie never became visible (use --devsave=22)"); yield break; }
                yield return null;
            }

            var movie = MovieView.Instance!;
            var vp = movie.GetComponent<VideoPlayer>();
            double settle = Time.realtimeSinceStartupAsDouble + 1.0;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;

            // Review (B155): --f11-shot=PATH writes one picture of the movie and its fill before the toggles.
            string? shot = GameSettings.Arg("f11-shot");
            if (!string.IsNullOrEmpty(shot))
            {
                // A bare name goes in the run's data folder (ScreenCapture alone would use the player's folder).
                if (!Path.IsPathRooted(shot)) shot = Path.Combine(Paths.Data, shot);
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(shot);
                yield return null;
                yield return null;
                Debug.Log($"ffx f11-movie: shot {Path.GetFileName(shot)} at {Screen.width}x{Screen.height} look={(Looks.LiveLook.Classic ? "classic" : "remastered")}");
            }

            long f0 = vp.frame;
            int w0 = Screen.width, h0 = Screen.height;
            bool startFs = FullscreenToggle.IsFullscreen(Screen.fullScreenMode);
            Debug.Log($"ffx f11-movie: start={w0}x{h0} mode={Screen.fullScreenMode} movie={movie.MovieName} frame={f0} fillAlloc={movie.SideFill.HasAllocatedResources}");

            _stage = "f11-movie-toggle-1";
            yield return TapF11AndVerify(!startFs, checkBlack: true);
            if (_done) yield break;
            yield return new WaitForSeconds(0.5f);
            long f1 = vp.frame;
            Debug.Log($"ffx f11-movie: after F11 #1={Screen.width}x{Screen.height} mode={Screen.fullScreenMode} active={movie.IsActive} visible={movie.PictureVisible} frame={f1} fillAlloc={movie.SideFill.HasAllocatedResources}");
            if (!movie.IsActive || !movie.PictureVisible || f1 <= f0)
            {
                Finish(false, $"movie stopped or froze on F11 #1 (active={movie.IsActive}, visible={movie.PictureVisible}, f0={f0}, f1={f1})");
                yield break;
            }

            _stage = "f11-movie-toggle-2";
            yield return TapF11AndVerify(startFs, checkBlack: true);
            if (_done) yield break;
            yield return new WaitForSeconds(0.5f);
            long f2 = vp.frame;
            Debug.Log($"ffx f11-movie: after F11 #2={Screen.width}x{Screen.height} mode={Screen.fullScreenMode} active={movie.IsActive} visible={movie.PictureVisible} frame={f2} fillAlloc={movie.SideFill.HasAllocatedResources} blackFrames={_blackFrames}");
            if (!movie.IsActive || !movie.PictureVisible || f2 <= f1)
            {
                Finish(false, $"movie stopped or froze on F11 #2 (active={movie.IsActive}, visible={movie.PictureVisible}, f1={f1}, f2={f2})");
                yield break;
            }
            if (_blackFrames > 0)
            {
                Finish(false, $"detected {_blackFrames} black frame(s) during F11 toggle in movie");
                yield break;
            }
        }

        private IEnumerator TapF11AndVerify(bool expectFullscreen, bool checkBlack)
        {
            var small = checkBlack ? new RenderTexture(64, 36, 0, RenderTextureFormat.ARGB32) : null;
            RenderTexture? full = null;
            try
            {
                yield return _input.Tap(Key.F11);
                double endAt = Time.realtimeSinceStartupAsDouble + 4.0;
                int settledFrames = 0;
                while (Time.realtimeSinceStartupAsDouble < endAt)
                {
                    yield return new WaitForEndOfFrame();
                    if (small != null) SampleFrameBlack(small, ref full);
                    if (FullscreenToggle.IsFullscreen(Screen.fullScreenMode) == expectFullscreen)
                    {
                        if (++settledFrames >= 6) break;
                    }
                    else settledFrames = 0;
                }
                if (FullscreenToggle.IsFullscreen(Screen.fullScreenMode) != expectFullscreen)
                {
                    Finish(false, $"F11 did not reach fullscreen={expectFullscreen} within 4 s (mode={Screen.fullScreenMode}, size={Screen.width}x{Screen.height})");
                    yield break;
                }
                double drainEnd = Time.realtimeSinceStartupAsDouble + 2.0;
                while (Volatile.Read(ref _pendingReadbacks) > 0 && Time.realtimeSinceStartupAsDouble < drainEnd)
                    yield return null;
            }
            finally
            {
                if (small != null) { small.Release(); Destroy(small); }
                if (full != null) { full.Release(); Destroy(full); }
            }
        }

        private void SampleFrameBlack(RenderTexture small, ref RenderTexture? full)
        {
            int w = Screen.width, h = Screen.height;
            if (w < 64 || h < 64) return;
            if (full == null || full.width != w || full.height != h)
            {
                if (full != null) { full.Release(); Destroy(full); }
                full = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            }
            ScreenCapture.CaptureScreenshotIntoRenderTexture(full);
            Graphics.Blit(full, small);
            Interlocked.Increment(ref _pendingReadbacks);
            AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, r =>
            {
                Interlocked.Decrement(ref _pendingReadbacks);
                if (r.hasError) return;
                var data = r.GetData<byte>();
                long sum = 0;
                int pixels = data.Length / 4;
                for (int k = 0; k < data.Length; k += 4)
                    sum += Math.Max(data[k], Math.Max(data[k + 1], data[k + 2]));
                if (pixels > 0 && sum / pixels < 8)
                    Interlocked.Increment(ref _blackFrames);
            });
        }

        // ---- 3. Movie side-fill isolated GPU cost + live FSR 3 60 fps playback pacing ----

        private IEnumerator RunMovieFillBench()
        {
            var host = GameHost.Instance!;
            host.HoldPause(this, true);
            SetupBenchOverlay();

            Debug.Log($"ffx: fill-bench: gpu={SystemInfo.graphicsDeviceName} api={SystemInfo.graphicsDeviceType} screen={Screen.width}x{Screen.height} blurShader={MovieSideFill.BlurShaderSupported} fgSupported={MovieFrameGenResources.IsSupported}");

            string excerptName = GameSettings.Arg("fill-bench-movie") ?? "lva_us";
            double excerptStart = 1.0, excerptDur = 8.0;
            if (excerptName == "lvd_us") { excerptStart = 21.5; excerptDur = 8.0; }

            _stage = "bench-import-" + excerptName;
            var task = host.Game!.ImportMovie(excerptName);
            double impEnd = Time.realtimeSinceStartupAsDouble + 60.0;
            while (!task.IsCompleted && Time.realtimeSinceStartupAsDouble < impEnd) yield return null;
            if (!task.IsCompletedSuccessfully || string.IsNullOrEmpty(task.Result) || !File.Exists(task.Result))
            { Finish(false, $"ImportMovie({excerptName}) failed"); yield break; }
            string moviePath = task.Result;

            using var fill = new MovieSideFill();
            using var fg = new MovieFrameGenerator();
            using var upscaler = new MovieUpscaler();
            var upscaleSettings = new UpscaleSettings { Kind = UpscalerKind.Fsr1, Sharpness = 0.8f, Scope = UpscaleScope.MoviesOnly };

            // Part A: Isolated GPU pass cost of fill (0 repeats vs 16x legacy vs 16x blur at 2560x1080)
            _stage = "bench-isolated";
            {
                var vp = CreateVideoPlayer(moviePath);
                vp.Prepare();
                double prepEnd = Time.realtimeSinceStartupAsDouble + 15.0;
                while (!vp.isPrepared && Time.realtimeSinceStartupAsDouble < prepEnd) yield return null;
                vp.Play();
                double firstEnd = Time.realtimeSinceStartupAsDouble + 10.0;
                while ((vp.texture == null || vp.frame < 5) && Time.realtimeSinceStartupAsDouble < firstEnd) yield return null;
                vp.Pause();
                var src = vp.texture;

                int prevTargetFps = Application.targetFrameRate;
                int prevVsync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                yield return null;

                // Prime RTs
                fill.RunDirectForBench(src, 2560, 1080, MovieFillMode.Blur, MovieView.FillTint);
                yield return MeasureIsolatedFill(fill, src, 2560, 1080, MovieFillMode.Off, 0, 2.0, "baseline");
                yield return MeasureIsolatedFill(fill, src, 2560, 1080, MovieFillMode.Legacy, 16, 2.5, "legacy_16x");
                yield return MeasureIsolatedFill(fill, src, 2560, 1080, MovieFillMode.Blur, 16, 2.5, "blur_16x");

                Application.targetFrameRate = prevTargetFps;
                QualitySettings.vSyncCount = prevVsync;
                vp.Stop();
                Destroy(vp);
                fill.ReleaseWorkingRts();
            }

            // Part B: Live playback at current screen size with FSR 3 ON + FSR 1 ON (60 fps cap) across Off / Legacy / Blur
            int savedFps = Application.targetFrameRate;
            int savedVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            try
            {
                foreach (var mode in new[] { MovieFillMode.Off, MovieFillMode.Legacy, MovieFillMode.Blur })
                {
                    yield return RunLiveFillBench(moviePath, excerptName, excerptStart, excerptDur, mode, fill, fg, upscaler, upscaleSettings);
                    if (_done) yield break;
                }
            }
            finally
            {
                Application.targetFrameRate = savedFps;
                QualitySettings.vSyncCount = savedVsync;
                fill.ReleaseWorkingRts();
                fg.ReleaseWorkingRts();
                upscaler.ReleaseWorkingRts();
                host.HoldPause(this, false);
            }
        }

        private IEnumerator MeasureIsolatedFill(MovieSideFill fill, Texture src, int w, int h,
            MovieFillMode mode, int repeats, double seconds, string label)
        {
            double warmUntil = Time.realtimeSinceStartupAsDouble + 0.6;
            while (Time.realtimeSinceStartupAsDouble < warmUntil)
            {
                for (int r = 0; r < repeats; r++)
                    fill.RunDirectForBench(src, w, h, mode, MovieView.FillTint);
                yield return null;
            }
            using var rec = new WorkRecorders();
            var sample = new FrameWorkSample();
            double endAt = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < endAt)
            {
                for (int r = 0; r < repeats; r++)
                    fill.RunDirectForBench(src, w, h, mode, MovieView.FillTint);
                yield return null;
                rec.Record(sample);
            }
            Debug.Log(string.Format(
                CultureInfo.InvariantCulture,
                "ffx: fill-isolated: label={0} repeats={1} frames={2} " +
                "gpu_mean={3:F3}ms gpu_p95={4:F3}ms gpu_p99={5:F3}ms " +
                "main_mean={6:F3}ms main_p95={7:F3}ms " +
                "render_mean={8:F3}ms render_p95={9:F3}ms gap_mean={10:F3}ms",
                label, repeats, sample.Gap.Count,
                Mean(sample.Gpu), Percentile(sample.Gpu, 0.95), Percentile(sample.Gpu, 0.99),
                Mean(sample.MainWork), Percentile(sample.MainWork, 0.95),
                Mean(sample.Render), Percentile(sample.Render, 0.95), Mean(sample.Gap)));
        }

        private IEnumerator RunLiveFillBench(string moviePath, string slug, double startS, double durS,
            MovieFillMode fillMode, MovieSideFill fill, MovieFrameGenerator fg,
            MovieUpscaler upscaler, UpscaleSettings upscaleSettings)
        {
            _stage = $"bench-live-{fillMode}";
            var vp = CreateVideoPlayer(moviePath);
            vp.Prepare();
            double prepEnd = Time.realtimeSinceStartupAsDouble + 15.0;
            while (!vp.isPrepared && Time.realtimeSinceStartupAsDouble < prepEnd) yield return null;
            if (!vp.isPrepared) { Destroy(vp); Finish(false, "prepare failed"); yield break; }

            double fps = vp.frameRate > 1.0 ? vp.frameRate : 30000.0 / 1001.0;
            vp.Play();
            double firstEnd = Time.realtimeSinceStartupAsDouble + 10.0;
            while ((vp.texture == null || vp.frame < 0) && Time.realtimeSinceStartupAsDouble < firstEnd) yield return null;
            if (startS > 0.05)
            {
                vp.time = startS;
                int targetF = Mathf.RoundToInt((float)(startS * fps));
                double seekEnd = Time.realtimeSinceStartupAsDouble + 10.0;
                while ((vp.frame < targetF - 2 || vp.texture == null) && Time.realtimeSinceStartupAsDouble < seekEnd) yield return null;
            }

            fg.ResetHistory();
            upscaler.InvalidateCache();
            fill.ReleaseWorkingRts();
            var schedule = new MidpointSchedule();
            using var rec = new WorkRecorders();
            var sample = new FrameWorkSample();
            var intervals = new List<double>(1024);

            int sw = Screen.width, sh = Screen.height;
            var picSize = UpscaleSettings.MovieTargetSize(sw, sh);
            if (_displayImage != null) { _displayImage.style.width = picSize.x; _displayImage.style.height = picSize.y; }
            bool showFill = fillMode != MovieFillMode.Off && MovieView.NeedsFill(sw, sh, picSize);
            if (_displayFill != null)
            {
                _displayFill.style.display = showFill ? DisplayStyle.Flex : DisplayStyle.None;
                _displayFill.tintColor = fillMode == MovieFillMode.Legacy ? MovieView.FillTint : Color.white;
                if (!showFill) _displayFill.image = null;
            }

            long lastDecoderFrame = -1;
            long lastDisplayKey = long.MinValue;
            double lastChangeAt = -1.0;
            int totalFrames = 0, srcShown = 0, genShown = 0, repeated = 0, droppedSrc = 0;

            double endWall = Time.realtimeSinceStartupAsDouble + durS;
            while (Time.realtimeSinceStartupAsDouble < endWall)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                double dt = Time.unscaledDeltaTime;
                if (vp.texture != null && vp.frame >= 0)
                {
                    long vf = vp.frame;
                    bool isNew = vf != lastDecoderFrame;
                    bool consec = lastDecoderFrame >= 0 && vf == lastDecoderFrame + 1;
                    if (isNew && lastDecoderFrame >= 0 && vf > lastDecoderFrame + 1)
                        droppedSrc += (int)(vf - lastDecoderFrame - 1);
                    if (isNew && MovieFrameGenResources.IsSupported)
                        fg.IngestSourceFrame(vp.texture, consec);
                    lastDecoderFrame = vf;

                    bool atEnd = vp.frameCount > 0 && vf >= (long)vp.frameCount - 1;
                    bool fgOn = MovieFrameGenResources.IsSupported;
                    var dec = schedule.Update(vf, fps, now, dt, atEnd, fgOn);
                    Texture srcTex = vp.texture;
                    if (fgOn)
                    {
                        if (dec.NeedsMidpointCompute) fg.GenerateMidpoint(MovieFrameGenMode.Fsr3);
                        srcTex = dec.Slot switch
                        {
                            MovieFrameSlot.Previous => (Texture?)fg.PreviousFrame ?? vp.texture,
                            MovieFrameSlot.Midpoint => (Texture?)fg.InterpolatedFrame ?? (Texture?)fg.PreviousFrame ?? vp.texture,
                            _ => (Texture?)fg.CurrentFrame ?? vp.texture,
                        };
                    }
                    var shown = upscaler.Present(srcTex, dec.DisplayKey, 1u, sw, sh, upscaleSettings);
                    if (_displayImage != null) _displayImage.image = shown;
                    if (showFill && _displayFill != null)
                        _displayFill.image = fill.Present(srcTex, dec.DisplayKey, sw, sh, fillMode, MovieView.FillTint);

                    totalFrames++;
                    if (dec.DisplayKey == lastDisplayKey) repeated++;
                    else
                    {
                        if (lastChangeAt > 0.0) intervals.Add((now - lastChangeAt) * 1000.0);
                        lastChangeAt = now;
                        lastDisplayKey = dec.DisplayKey;
                        if (dec.IsGenerated) genShown++; else srcShown++;
                    }
                }
                yield return null;
                rec.Record(sample);
            }

            vp.Stop();
            Destroy(vp);

            Debug.Log(string.Format(
                CultureInfo.InvariantCulture,
                "ffx: fill-live: movie={0} fill={1} size={2}x{3} frames={4} src_shown={5} gen_shown={6} repeated={7} dropped_src={8} " +
                "main_work={9:F2}/{10:F2}/{11:F2}ms render={12:F2}/{13:F2}/{14:F2}ms gpu={15:F2}/{16:F2}/{17:F2}ms " +
                "gap={18:F2}/{19:F2}/{20:F2}ms shown_interval={21:F2}/{22:F2}/{23:F2}ms",
                slug, fillMode.ToString().ToLowerInvariant(), sw, sh, totalFrames, srcShown, genShown, repeated, droppedSrc,
                Mean(sample.MainWork), Percentile(sample.MainWork, 0.95), Percentile(sample.MainWork, 0.99),
                Mean(sample.Render), Percentile(sample.Render, 0.95), Percentile(sample.Render, 0.99),
                Mean(sample.Gpu), Percentile(sample.Gpu, 0.95), Percentile(sample.Gpu, 0.99),
                Mean(sample.Gap), Percentile(sample.Gap, 0.95), Percentile(sample.Gap, 0.99),
                Mean(intervals), Percentile(intervals, 0.95), Percentile(intervals, 0.99)));
        }

        private void SetupBenchOverlay()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _panelSettings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _panelSettings.scaleMode = PanelScaleMode.ConstantPixelSize;
            _panelSettings.sortingOrder = 10;
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _panelSettings;
            var root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1;
            _displayBack = new VisualElement { pickingMode = PickingMode.Ignore };
            _displayBack.style.position = Position.Absolute;
            _displayBack.style.left = _displayBack.style.top = _displayBack.style.right = _displayBack.style.bottom = 0;
            _displayBack.style.backgroundColor = Color.black;
            _displayBack.style.alignItems = Align.Center;
            _displayBack.style.justifyContent = Justify.Center;
            _displayFill = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            _displayFill.style.position = Position.Absolute;
            _displayFill.style.left = _displayFill.style.top = _displayFill.style.right = _displayFill.style.bottom = 0;
            _displayFill.style.display = DisplayStyle.None;
            _displayBack.Add(_displayFill);
            _displayImage = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
            _displayBack.Add(_displayImage);
            root.Add(_displayBack);
        }

        private VideoPlayer CreateVideoPlayer(string path)
        {
            var vp = gameObject.AddComponent<VideoPlayer>();
            vp.playOnAwake = false;
            vp.waitForFirstFrame = true;
            vp.skipOnDrop = true;
            vp.renderMode = VideoRenderMode.APIOnly;
            vp.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            vp.audioOutputMode = VideoAudioOutputMode.None;
            vp.source = VideoSource.Url;
            vp.url = new Uri(path).AbsoluteUri;
            vp.isLooping = true;
            return vp;
        }

        private void Finish(bool pass, string note)
        {
            if (_done) return;
            _done = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-f11-fill: stage={_stage}; {note})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private static double Mean(List<double> v)
        {
            if (v.Count == 0) return 0.0;
            double s = 0.0;
            for (int i = 0; i < v.Count; i++) s += v[i];
            return s / v.Count;
        }

        private static double Percentile(List<double> v, double p)
        {
            if (v.Count == 0) return 0.0;
            var copy = new List<double>(v);
            copy.Sort();
            int idx = Math.Min(copy.Count - 1, Math.Max(0, (int)(copy.Count * p)));
            return copy[idx];
        }

        private sealed class FrameWorkSample
        {
            public readonly List<double> MainWork = new(512);
            public readonly List<double> Render = new(512);
            public readonly List<double> Gpu = new(512);
            public readonly List<double> Gap = new(512);
        }

        private sealed class WorkRecorders : IDisposable
        {
            private readonly ProfilerRecorder _main;
            private readonly ProfilerRecorder _waitPresent;
            private readonly ProfilerRecorder _gfxWait;
            private readonly ProfilerRecorder _targetFps;
            private readonly ProfilerRecorder _render;
            private readonly ProfilerRecorder _gpu;
            private readonly FrameTiming[] _timings = new FrameTiming[1];

            public WorkRecorders()
            {
                _main = TryStart(ProfilerCategory.Internal, "Main Thread");
                _waitPresent = TryStart(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
                _gfxWait = TryStart(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
                _targetFps = TryStart(ProfilerCategory.Internal, "WaitForTargetFPS");
                _render = TryStart(ProfilerCategory.Render, "CPU Render Thread Frame Time");
                _gpu = TryStart(ProfilerCategory.Render, "GPU Frame Time");
            }

            private static ProfilerRecorder TryStart(ProfilerCategory cat, string name)
            {
                try { return ProfilerRecorder.StartNew(cat, name, 1); }
                catch { return default; }
            }

            public void Record(FrameWorkSample dst)
            {
                dst.Gap.Add(Time.unscaledDeltaTime * 1000.0);
                double m = _main.Valid && _main.Count > 0 && _main.LastValue > 0 ? _main.LastValue * 1e-6 : -1;
                double wg = _gfxWait.Valid && _gfxWait.Count > 0 && _gfxWait.LastValue >= 0 ? _gfxWait.LastValue * 1e-6 : 0;
                double wp = _waitPresent.Valid && _waitPresent.Count > 0 && _waitPresent.LastValue >= 0 ? _waitPresent.LastValue * 1e-6 : 0;
                double wf = _targetFps.Valid && _targetFps.Count > 0 && _targetFps.LastValue >= 0 ? _targetFps.LastValue * 1e-6 : 0;
                if (m > 0) dst.MainWork.Add(Math.Max(0.0, m - Math.Max(wg, wp) - wf));
                if (_render.Valid && _render.Count > 0 && _render.LastValue > 0) dst.Render.Add(_render.LastValue * 1e-6);
                double g = _gpu.Valid && _gpu.Count > 0 && _gpu.LastValue > 0 ? _gpu.LastValue * 1e-6 : -1;
                if (g <= 0)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, _timings) > 0 && _timings[0].gpuFrameTime > 0)
                        g = _timings[0].gpuFrameTime;
                }
                if (g > 0) dst.Gpu.Add(g);
            }

            public void Dispose()
            {
                if (_main.Valid) _main.Dispose();
                if (_waitPresent.Valid) _waitPresent.Dispose();
                if (_gfxWait.Valid) _gfxWait.Dispose();
                if (_targetFps.Valid) _targetFps.Dispose();
                if (_render.Valid) _render.Dispose();
                if (_gpu.Valid) _gpu.Dispose();
            }
        }
    }
}
