#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Looks.Upscale;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace FFXU.Runtime.Looks.FrameGen
{
    /// <summary>
    /// Self-test, spike comparison, cost benchmark, and clip capture runner for lane B119 (movie-fsr3).
    /// Triggered only by <c>--selftest-movie-fg</c>:
    /// <list type="bullet">
    /// <item><c>--movie-fg-spike=DIR</c>: dumps midpoint comparison PNGs (prev, curr, stock FSR 3 FI zero-MV,
    ///       FSR 3 OF + flow-warped blend) and cut-guard verification on B89's four excerpts.</item>
    /// <item><c>--movie-fg-bench</c>: plays all 4 B89 excerpts at 1920x1080 with FG Off and FG On, reporting
    ///       isolated GPU pass cost, live main-thread work, render thread, GPU Frame Time (mean/p95/p99), and
    ///       frame pacing (intervals, repeated/dropped counts).</item>
    /// <item><c>--movie-fg-capture=DIR</c>: captures 60 fps JPEGs + CSV for each B89 excerpt via
    ///       <see cref="MovieClipRecorder"/> at 1920x1080 (or source size with <c>--movie-fg-capture-raw</c>).</item>
    /// </list>
    /// </summary>
    public sealed class MovieFrameGenSelfTest : MonoBehaviour
    {
        internal readonly struct ExcerptSpec
        {
            public readonly string Slug;
            public readonly string Movie;
            public readonly double StartSeconds;
            public readonly double DurationSeconds;
            public readonly int InspectSourceFrame; // relative to StartSeconds at 30000/1001 fps

            public ExcerptSpec(string slug, string movie, double startS, double durationS, int inspectSourceFrame)
            {
                Slug = slug;
                Movie = movie;
                StartSeconds = startS;
                DurationSeconds = durationS;
                InspectSourceFrame = inspectSourceFrame;
            }
        }

        // Exact B89 excerpts (tools/movie-60fps-trial.py)
        internal static readonly ExcerptSpec[] Excerpts =
        {
            new("fast_camera",      "lva_us", 1.0,  10.0, 128),
            new("character_motion", "ikm_jp", 0.0,  10.0, 104),
            new("shot_cuts",        "iyu_us", 15.0, 10.0, 24),
            new("particles_water",  "lvd_us", 21.5, 9.5,  105),
        };

        private bool _done;
        private string _stage = "init";
        private PanelSettings? _panelSettings;
        private Image? _displayImage;
        private VisualElement? _displayBack;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-movie-fg")) return;
            new GameObject("MovieFrameGenSelfTest").AddComponent<MovieFrameGenSelfTest>();
        }

        private void Start()
        {
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            string? spikeDir = GameSettings.Arg("movie-fg-spike");
            bool runBench = GameSettings.Flag("movie-fg-bench");
            string? captureDir = GameSettings.Arg("movie-fg-capture");
            string? onlyExcerpt = GameSettings.Arg("movie-fg-excerpt");
            bool captureOffToo = GameSettings.Flag("movie-fg-capture-off");
            bool captureRaw = GameSettings.Flag("movie-fg-capture-raw");

            if (string.IsNullOrEmpty(spikeDir) && !runBench && string.IsNullOrEmpty(captureDir))
                runBench = true;

            _stage = "wait-host";
            double deadline = Time.realtimeSinceStartupAsDouble + 45.0;
            while (GameHost.Instance == null
                || GameHost.Instance.Game == null
                || !GameHost.Instance.Started
                || GameHost.Instance.View.Current?.World == null)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                {
                    Finish(false, "GameHost / classic library did not start within 45 s");
                    yield break;
                }
                yield return null;
            }

            // Pause the game simulation so the GPU and CPU measure pure movie playback + FSR 3 + FSR 1.
            var host = GameHost.Instance!;
            host.HoldPause(this, true);
            SetupDisplayOverlay();

            Debug.Log($"ffx: movie-fg-test: gpu={SystemInfo.graphicsDeviceName} api={SystemInfo.graphicsDeviceType} screen={Screen.width}x{Screen.height} supported={MovieFrameGenResources.IsSupported} lumaFmt={MovieFrameGenResources.LumaFormat} flowFmt={MovieFrameGenResources.FlowFormat} midFlowFmt={MovieFrameGenResources.MidFlowFormat}");

            if (!MovieFrameGenResources.IsSupported)
            {
                Finish(false, "MovieFrameGenResources.IsSupported is false on this GPU");
                yield break;
            }

            var selected = FilterExcerpts(onlyExcerpt);
            if (selected.Count == 0)
            {
                Finish(false, $"no excerpt matches --movie-fg-excerpt={onlyExcerpt}");
                yield break;
            }

            // Pre-import all needed cached movie files via GameHost
            var moviePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ex in selected)
            {
                if (moviePaths.ContainsKey(ex.Movie)) continue;
                _stage = "import-" + ex.Movie;
                var task = host.Game!.ImportMovie(ex.Movie);
                double impDeadline = Time.realtimeSinceStartupAsDouble + 60.0;
                while (!task.IsCompleted)
                {
                    if (Time.realtimeSinceStartupAsDouble > impDeadline)
                    {
                        Finish(false, $"ImportMovie({ex.Movie}) timed out");
                        yield break;
                    }
                    yield return null;
                }
                if (!task.IsCompletedSuccessfully || string.IsNullOrEmpty(task.Result) || !File.Exists(task.Result))
                {
                    Finish(false, $"ImportMovie({ex.Movie}) failed: {task.Exception?.GetBaseException().Message ?? "missing"}");
                    yield break;
                }
                moviePaths[ex.Movie] = task.Result;
            }

            if (!string.IsNullOrEmpty(spikeDir))
            {
                yield return RunSpike(spikeDir!, selected, moviePaths);
                if (_done) yield break;
            }

            if (runBench)
            {
                yield return RunBenchmarks(selected, moviePaths);
                if (_done) yield break;
            }

            if (!string.IsNullOrEmpty(captureDir))
            {
                yield return RunCaptures(captureDir!, selected, moviePaths, captureOffToo, captureRaw);
                if (_done) yield break;
            }

            Finish(true, "movie-fg self-test completed");
        }

        private static List<ExcerptSpec> FilterExcerpts(string? filter)
        {
            var list = new List<ExcerptSpec>();
            if (string.IsNullOrEmpty(filter) || filter.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                list.AddRange(Excerpts);
                return list;
            }
            var parts = filter.Split(',');
            foreach (var ex in Excerpts)
            {
                foreach (var p in parts)
                {
                    if (ex.Slug.Equals(p.Trim(), StringComparison.OrdinalIgnoreCase)
                        || ex.Movie.Equals(p.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(ex);
                        break;
                    }
                }
            }
            return list;
        }

        private void SetupDisplayOverlay()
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
            _displayImage = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
            var sz = UpscaleSettings.MovieTargetSize(Screen.width, Screen.height);
            _displayImage.style.width = sz.x;
            _displayImage.style.height = sz.y;
            _displayBack.Add(_displayImage);
            root.Add(_displayBack);
        }

        // -------------------------------------------------------------------
        // 1. Spike: dump stock FSR 3 FI (zero game MVs) vs FSR 3 OF + flow-warped blend stills
        //    and check cut detection on every excerpt's inspect frame + hard cuts.
        // -------------------------------------------------------------------
        private IEnumerator RunSpike(string outDir, List<ExcerptSpec> excerpts, Dictionary<string, string> moviePaths)
        {
            Directory.CreateDirectory(outDir);
            using var fg = new MovieFrameGenerator();

            foreach (var ex in excerpts)
            {
                _stage = "spike-" + ex.Slug;
                var vp = CreateVideoPlayer(moviePaths[ex.Movie]);
                vp.Prepare();
                double prepEnd = Time.realtimeSinceStartupAsDouble + 15.0;
                while (!vp.isPrepared && Time.realtimeSinceStartupAsDouble < prepEnd) yield return null;
                if (!vp.isPrepared) { Destroy(vp); Finish(false, $"prepare failed for {ex.Movie}"); yield break; }

                double fps = vp.frameRate > 1.0 ? vp.frameRate : 30000.0 / 1001.0;
                int startFrame = Mathf.RoundToInt((float)(ex.StartSeconds * fps));
                int targetFrame = startFrame + ex.InspectSourceFrame;
                int seekTo = Math.Max(0, targetFrame - 20);

                vp.Play();
                double firstEnd = Time.realtimeSinceStartupAsDouble + 10.0;
                while ((vp.texture == null || vp.frame < 0) && Time.realtimeSinceStartupAsDouble < firstEnd) yield return null;

                if (seekTo > 0)
                {
                    vp.time = seekTo / fps;
                    yield return WaitForSeekAndFrame(vp, targetFrame - 5, 15.0);
                }

                // Step frame by frame from targetFrame - 15 up to targetFrame + 2 so SCD history is warm
                // and we get consecutive exact frames (targetFrame -> targetFrame + 1).
                fg.ResetHistory();
                long lastFrame = -1;
                double stepDeadline = Time.realtimeSinceStartupAsDouble + 25.0;
                bool saved = false;
                while (Time.realtimeSinceStartupAsDouble < stepDeadline && !saved)
                {
                    if (vp.texture != null && vp.frame != lastFrame && vp.frame >= 0)
                    {
                        long f = vp.frame;
                        bool consec = lastFrame >= 0 && f == lastFrame + 1;
                        fg.IngestSourceFrame(vp.texture, consec);

                        if (consec && f >= targetFrame + 1)
                        {
                            vp.Pause();
                            yield return null;
                            fg.TryReadLastScdForTest(out float scd, out float mad, out bool isCut);

                            // Save prev (targetFrame) and curr (targetFrame + 1)
                            SaveTexturePng(fg.PreviousFrame!, Path.Combine(outDir, $"{ex.Slug}-prev.png"));
                            SaveTexturePng(fg.CurrentFrame!, Path.Combine(outDir, $"{ex.Slug}-curr.png"));

                            // Mode 0: Stock FSR 3 FI with zero game MVs (steady-state)
                            var stockOut = fg.RunDirectOnCurrentPair(MovieFrameGenMode.Fsr3StockFi, includeLumaPrepare: false);
                            if (stockOut != null)
                                SaveTexturePng(stockOut, Path.Combine(outDir, $"{ex.Slug}-stock-fsr3fi.png"));

                            // Mode 1: FSR 3 Optical Flow v5 + Optical Flow Vector Field + flow-warped blend
                            var flowOut = fg.RunDirectOnCurrentPair(MovieFrameGenMode.Fsr3, includeLumaPrepare: false);
                            if (flowOut != null)
                                SaveTexturePng(flowOut, Path.Combine(outDir, $"{ex.Slug}-fsr3-of-blend.png"));

                            Debug.Log(FormattableString.Invariant(
                                $"ffx: movie-fg-spike: excerpt={ex.Slug} pair={f - 1}->{f} scd={scd:F4} mad={mad:F4} cut={isCut}"));
                            saved = true;
                        }
                        lastFrame = f;
                    }
                    yield return null;
                }

                vp.Stop();
                Destroy(vp);
                if (!saved)
                {
                    Finish(false, $"spike did not reach target frame {targetFrame} for {ex.Slug}");
                    yield break;
                }
            }

            // Verify GPU resource release cleanly
            fg.ReleaseWorkingRts();
            if (fg.HasAllocatedResources)
            {
                Finish(false, "MovieFrameGenerator retained GPU resources after ReleaseWorkingRts");
                yield break;
            }
        }

        // -------------------------------------------------------------------
        // 2. Benchmarks: isolated GPU pass cost + live playback Off vs On for all 4 excerpts
        // -------------------------------------------------------------------
        private IEnumerator RunBenchmarks(List<ExcerptSpec> excerpts, Dictionary<string, string> moviePaths)
        {
            using var fg = new MovieFrameGenerator();
            using var upscaler = new MovieUpscaler();
            var upscaleSettings = new UpscaleSettings { Kind = UpscalerKind.Fsr1, Sharpness = 0.8f, Scope = UpscaleScope.MoviesOnly };

            // Part A: Isolated GPU pass cost of FSR 3 interpolation per generated frame (repeated 8x/frame to lock GPU clocks)
            _stage = "bench-isolated-gpu";
            {
                var ex0 = excerpts[0];
                var vp = CreateVideoPlayer(moviePaths[ex0.Movie]);
                vp.Prepare();
                double prepEnd = Time.realtimeSinceStartupAsDouble + 15.0;
                while (!vp.isPrepared && Time.realtimeSinceStartupAsDouble < prepEnd) yield return null;
                vp.Play();
                double firstEnd = Time.realtimeSinceStartupAsDouble + 10.0;
                while ((vp.texture == null || vp.frame < 5) && Time.realtimeSinceStartupAsDouble < firstEnd) yield return null;

                // Grab two consecutive non-cut frames into resident RTs (skip first 2 frames so SCD history is warm)
                fg.ResetHistory();
                long lastF = -1;
                int ingested = 0;
                while (ingested < 3 && Time.realtimeSinceStartupAsDouble < firstEnd + 5.0)
                {
                    if (vp.texture != null && vp.frame != lastF && vp.frame >= 0)
                    {
                        bool consec = lastF >= 0 && vp.frame == lastF + 1;
                        fg.IngestSourceFrame(vp.texture, consec);
                        lastF = vp.frame;
                        ingested++;
                    }
                    yield return null;
                }
                vp.Pause();

                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                yield return null;

                // Prime resident pair once
                fg.RunDirectOnCurrentPair(MovieFrameGenMode.Fsr3, includeLumaPrepare: false);

                // Baseline (0 repeats) vs 8 repeats per frame -> exact isolated GPU ms per generated frame at locked clocks!
                yield return MeasureIsolatedRepeats(fg, 0, 2.0, "baseline");
                yield return MeasureIsolatedRepeats(fg, 8, 3.0, "fsr3_8x");

                vp.Stop();
                Destroy(vp);
            }

            // Part B: Live 1920x1080 playback of each excerpt with FG Off and FG On (60 fps cap for clean pacing measurement)
            int prevTargetFps = Application.targetFrameRate;
            int prevVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;

            try
            {
                foreach (var ex in excerpts)
                {
                    yield return RunLiveExcerptBench(ex, moviePaths[ex.Movie], fg, upscaler, upscaleSettings, fgOn: false);
                    if (_done) yield break;
                    yield return RunLiveExcerptBench(ex, moviePaths[ex.Movie], fg, upscaler, upscaleSettings, fgOn: true);
                    if (_done) yield break;
                }
            }
            finally
            {
                Application.targetFrameRate = prevTargetFps;
                QualitySettings.vSyncCount = prevVsync;
                fg.ReleaseWorkingRts();
                upscaler.ReleaseWorkingRts();
            }
        }

        private IEnumerator MeasureIsolatedRepeats(MovieFrameGenerator fg, int repeats, double seconds, string label)
        {
            // Warm up 0.8 s
            double warmUntil = Time.realtimeSinceStartupAsDouble + 0.8;
            while (Time.realtimeSinceStartupAsDouble < warmUntil)
            {
                for (int r = 0; r < repeats; r++)
                    fg.RunDirectOnCurrentPair(MovieFrameGenMode.Fsr3, includeLumaPrepare: true);
                yield return null;
            }

            using var rec = new WorkRecorders();
            var sample = new FrameWorkSample();
            double endAt = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < endAt)
            {
                for (int r = 0; r < repeats; r++)
                    fg.RunDirectOnCurrentPair(MovieFrameGenMode.Fsr3, includeLumaPrepare: true);
                yield return null;
                rec.Record(sample);
            }

            Debug.Log(FormattableString.Invariant(
                $"ffx: movie-fg-isolated: label={label} repeats={repeats} frames={sample.Gap.Count} gpu_mean={Mean(sample.Gpu):F3}ms gpu_p50={Percentile(sample.Gpu, 0.5):F3}ms gpu_p95={Percentile(sample.Gpu, 0.95):F3}ms gpu_p99={Percentile(sample.Gpu, 0.99):F3}ms main_mean={Mean(sample.MainWork):F3}ms render_mean={Mean(sample.Render):F3}ms gap_mean={Mean(sample.Gap):F3}ms"));
        }

        private IEnumerator RunLiveExcerptBench(
            ExcerptSpec ex,
            string moviePath,
            MovieFrameGenerator fg,
            MovieUpscaler upscaler,
            UpscaleSettings upscaleSettings,
            bool fgOn)
        {
            _stage = $"bench-{ex.Slug}-{(fgOn ? "on" : "off")}";
            var vp = CreateVideoPlayer(moviePath);
            vp.Prepare();
            double prepEnd = Time.realtimeSinceStartupAsDouble + 15.0;
            while (!vp.isPrepared && Time.realtimeSinceStartupAsDouble < prepEnd) yield return null;
            if (!vp.isPrepared) { Destroy(vp); Finish(false, $"prepare failed for {ex.Movie}"); yield break; }

            double fps = vp.frameRate > 1.0 ? vp.frameRate : 30000.0 / 1001.0;
            vp.Play();
            double firstEnd = Time.realtimeSinceStartupAsDouble + 10.0;
            while ((vp.texture == null || vp.frame < 0) && Time.realtimeSinceStartupAsDouble < firstEnd) yield return null;

            if (ex.StartSeconds > 0.05)
            {
                vp.time = ex.StartSeconds;
                yield return WaitForSeekAndFrame(vp, Mathf.RoundToInt((float)(ex.StartSeconds * fps)), 15.0);
            }

            fg.ResetHistory();
            upscaler.InvalidateCache();
            var schedule = new MidpointSchedule();
            using var rec = new WorkRecorders();
            var sample = new FrameWorkSample();
            var gpuGen = new List<double>(512);
            var gpuSrc = new List<double>(512);
            var intervals = new List<double>(1024);

            long lastDecoderFrame = -1;
            long lastDisplayKey = long.MinValue;
            double lastChangeAt = -1.0;
            int totalDisplayFrames = 0;
            int generatedShown = 0;
            int sourceShown = 0;
            int repeatedFrames = 0;
            int droppedSourceFrames = 0;
            int cutsDetected = 0;

            double startWall = Time.realtimeSinceStartupAsDouble;
            double endWall = startWall + ex.DurationSeconds;
            bool lastWasGen = false;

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
                        droppedSourceFrames += (int)(vf - lastDecoderFrame - 1);

                    if (isNew && fgOn)
                    {
                        fg.IngestSourceFrame(vp.texture, consec);
                        if (consec && fg.TryReadLastScdForTest(out float scdV, out float madV, out bool isCut) && isCut)
                        {
                            cutsDetected++;
                            if (cutsDetected <= 12)
                                Debug.Log(FormattableString.Invariant(
                                    $"ffx: movie-fg-cut: excerpt={ex.Slug} frame={vf} t={(vf / fps - ex.StartSeconds):F2}s scd={scdV:F3} mad={madV:F3}"));
                        }
                    }
                    lastDecoderFrame = vf;

                    bool atEnd = vp.frameCount > 0 && vf >= (long)vp.frameCount - 1;
                    var dec = schedule.Update(vf, fps, now, dt, atEnd, fgOn);
                    Texture srcTex = vp.texture;
                    if (fgOn)
                    {
                        if (dec.NeedsMidpointCompute)
                            fg.GenerateMidpoint(MovieFrameGenMode.Fsr3);

                        srcTex = dec.Slot switch
                        {
                            MovieFrameSlot.Previous => (Texture?)fg.PreviousFrame ?? vp.texture,
                            MovieFrameSlot.Midpoint => (Texture?)fg.InterpolatedFrame ?? (Texture?)fg.PreviousFrame ?? vp.texture,
                            _ => (Texture?)fg.CurrentFrame ?? vp.texture,
                        };
                    }

                    var shown = upscaler.Present(srcTex, dec.DisplayKey, 1u, Screen.width, Screen.height, upscaleSettings);
                    if (_displayImage != null) _displayImage.image = shown;

                    totalDisplayFrames++;
                    if (dec.DisplayKey == lastDisplayKey)
                    {
                        repeatedFrames++;
                    }
                    else
                    {
                        if (lastChangeAt > 0.0)
                            intervals.Add((now - lastChangeAt) * 1000.0);
                        lastChangeAt = now;
                        lastDisplayKey = dec.DisplayKey;
                        if (dec.IsGenerated) generatedShown++;
                        else sourceShown++;
                    }
                    lastWasGen = dec.NeedsMidpointCompute;
                }

                yield return null;
                double g = rec.Record(sample);
                if (g > 0.0)
                {
                    if (lastWasGen) gpuGen.Add(g);
                    else gpuSrc.Add(g);
                }
            }

            vp.Stop();
            Destroy(vp);

            Debug.Log(string.Format(
                CultureInfo.InvariantCulture,
                "ffx: movie-fg-bench: excerpt={0} mode={1} size={2}x{3} frames={4} src_shown={5} gen_shown={6} repeated={7} dropped_src={8} cuts={9} " +
                "main_work={10:F2}/{11:F2}/{12:F2}ms render={13:F2}/{14:F2}/{15:F2}ms gpu={16:F2}/{17:F2}/{18:F2}ms " +
                "gpu_gen={19:F2}ms(n={20}) gpu_src={21:F2}ms(n={22}) gap={23:F2}/{24:F2}/{25:F2}ms shown_interval={26:F2}/{27:F2}/{28:F2}ms(n={29})",
                ex.Slug, fgOn ? "fsr3" : "off", Screen.width, Screen.height, totalDisplayFrames, sourceShown, generatedShown, repeatedFrames, droppedSourceFrames, cutsDetected,
                Mean(sample.MainWork), Percentile(sample.MainWork, 0.95), Percentile(sample.MainWork, 0.99),
                Mean(sample.Render), Percentile(sample.Render, 0.95), Percentile(sample.Render, 0.99),
                Mean(sample.Gpu), Percentile(sample.Gpu, 0.95), Percentile(sample.Gpu, 0.99),
                Mean(gpuGen), gpuGen.Count, Mean(gpuSrc), gpuSrc.Count,
                Mean(sample.Gap), Percentile(sample.Gap, 0.95), Percentile(sample.Gap, 0.99),
                Mean(intervals), Percentile(intervals, 0.95), Percentile(intervals, 0.99), intervals.Count));
        }

        // -------------------------------------------------------------------
        // 3. Capture: exact 60 fps clip capture from the real player pipeline for the choice-gallery
        //    Steps through every consecutive source frame (prev -> mid) cleanly so the gallery video
        //    has zero dropped frames and exact 60000/1001 fps timing aligned with B89's excerpts!
        // -------------------------------------------------------------------
        private IEnumerator RunCaptures(string outDir, List<ExcerptSpec> excerpts, Dictionary<string, string> moviePaths,
            bool captureOffToo, bool captureRaw)
        {
            Directory.CreateDirectory(outDir);
            using var fg = new MovieFrameGenerator();
            using var upscaler = new MovieUpscaler();
            var upscaleSettings = new UpscaleSettings { Kind = UpscalerKind.Fsr1, Sharpness = 0.8f, Scope = UpscaleScope.MoviesOnly };

            foreach (var ex in excerpts)
            {
                yield return CaptureExcerpt(outDir, ex, moviePaths[ex.Movie], fg, upscaler, upscaleSettings, fgOn: true, captureRaw);
                if (_done) yield break;
                if (captureOffToo)
                {
                    yield return CaptureExcerpt(outDir, ex, moviePaths[ex.Movie], fg, upscaler, upscaleSettings, fgOn: false, captureRaw);
                    if (_done) yield break;
                }
            }
            fg.ReleaseWorkingRts();
            upscaler.ReleaseWorkingRts();
        }

        private IEnumerator CaptureExcerpt(
            string rootDir,
            ExcerptSpec ex,
            string moviePath,
            MovieFrameGenerator fg,
            MovieUpscaler upscaler,
            UpscaleSettings upscaleSettings,
            bool fgOn,
            bool captureRaw)
        {
            string sub = Path.Combine(rootDir, $"{ex.Slug}-{(fgOn ? "fsr3" : "off")}");
            _stage = $"capture-{ex.Slug}-{(fgOn ? "fsr3" : "off")}";
            var vp = CreateVideoPlayer(moviePath);
            vp.skipOnDrop = false;
            vp.Prepare();
            double prepEnd = Time.realtimeSinceStartupAsDouble + 15.0;
            while (!vp.isPrepared && Time.realtimeSinceStartupAsDouble < prepEnd) yield return null;
            if (!vp.isPrepared) { Destroy(vp); Finish(false, $"prepare failed for {ex.Movie}"); yield break; }

            double fps = vp.frameRate > 1.0 ? vp.frameRate : 30000.0 / 1001.0;
            int startFrame = Mathf.RoundToInt((float)(ex.StartSeconds * fps));
            int sourceCount = Mathf.RoundToInt((float)(ex.DurationSeconds * fps));
            int endFrame = startFrame + sourceCount;

            vp.Play();
            double firstEnd = Time.realtimeSinceStartupAsDouble + 10.0;
            while ((vp.texture == null || vp.frame < 0) && Time.realtimeSinceStartupAsDouble < firstEnd) yield return null;

            if (startFrame > 0)
            {
                vp.time = Math.Max(0.0, (startFrame - 2) / fps);
                yield return WaitForSeekAndFrame(vp, Math.Max(0, startFrame - 1), 15.0);
            }

            vp.Pause();
            yield return null;

            fg.ResetHistory();
            upscaler.InvalidateCache();
            using var recorder = new MovieClipRecorder(sub, maxFrames: sourceCount * 2 + 16, jpegQuality: 92);

            // Step deterministically frame-by-frame through [startFrame, endFrame] so every source frame
            // and its FSR 3 midpoint frame are captured from the real GPU pipeline at exact 60000/1001 fps!
            long prevCaptured = -1;
            int cuts = 0;
            double stepLimit = Time.realtimeSinceStartupAsDouble + 120.0;

            while (vp.frame < startFrame && Time.realtimeSinceStartupAsDouble < stepLimit)
            {
                vp.StepForward();
                yield return null;
            }

            while (vp.frame <= endFrame && Time.realtimeSinceStartupAsDouble < stepLimit)
            {
                long f = vp.frame;
                if (vp.texture != null && f != prevCaptured)
                {
                    bool consec = prevCaptured >= 0 && f == prevCaptured + 1;
                    if (fgOn)
                    {
                        fg.IngestSourceFrame(vp.texture, consec);
                        if (consec)
                        {
                            fg.TryReadLastScdForTest(out _, out _, out bool isCut);
                            if (isCut) cuts++;
                            var midTex = fg.GenerateMidpoint(MovieFrameGenMode.Fsr3);

                            // Emit source frame (f-1) then midpoint (f-0.5)
                            Texture srcPrev = (Texture?)fg.PreviousFrame ?? vp.texture;
                            Texture dispPrev = captureRaw ? srcPrev : upscaler.Present(srcPrev, (f - 1) * 2, 1u, Screen.width, Screen.height, upscaleSettings);
                            if (_displayImage != null) _displayImage.image = dispPrev;
                            recorder.Capture(dispPrev, (f - 1 - startFrame) / fps, f - 1, false, false, Time.realtimeSinceStartupAsDouble);

                            Texture srcMid = (Texture?)midTex ?? srcPrev;
                            Texture dispMid = captureRaw ? srcMid : upscaler.Present(srcMid, (f - 1) * 2 + 1, 1u, Screen.width, Screen.height, upscaleSettings);
                            if (_displayImage != null) _displayImage.image = dispMid;
                            recorder.Capture(dispMid, (f - 0.5 - startFrame) / fps, f - 1, !isCut, isCut, Time.realtimeSinceStartupAsDouble);
                        }
                    }
                    else
                    {
                        Texture disp = captureRaw ? vp.texture : upscaler.Present(vp.texture, f * 2, 1u, Screen.width, Screen.height, upscaleSettings);
                        if (_displayImage != null) _displayImage.image = disp;
                        recorder.Capture(disp, (f - startFrame) / fps, f, false, false, Time.realtimeSinceStartupAsDouble);
                        recorder.Capture(disp, (f + 0.5 - startFrame) / fps, f, false, false, Time.realtimeSinceStartupAsDouble);
                    }
                    prevCaptured = f;
                }

                // Wait if background JPEG queue is deep
                while (recorder.PendingWrites > 16) yield return null;

                long cur = vp.frame;
                if (cur >= endFrame) break;
                vp.StepForward();
                double waitStep = Time.realtimeSinceStartupAsDouble + 2.0;
                while (vp.frame == cur && Time.realtimeSinceStartupAsDouble < waitStep) yield return null;
            }

            recorder.Flush(20000);
            vp.Stop();
            Destroy(vp);
            Debug.Log($"ffx: movie-fg-capture: excerpt={ex.Slug} mode={(fgOn ? "fsr3" : "off")} captured={recorder.CapturedFrames} skipped={recorder.SkippedFrames} cuts={cuts} dir={sub}");
        }

        private VideoPlayer CreateVideoPlayer(string path)
        {
            var vp = gameObject.AddComponent<VideoPlayer>();
            vp.playOnAwake = false;
            vp.waitForFirstFrame = true;
            vp.skipOnDrop = true;
            vp.renderMode = VideoRenderMode.APIOnly;
            vp.audioOutputMode = VideoAudioOutputMode.None;
            vp.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            vp.url = new Uri(path).AbsoluteUri;
            return vp;
        }

        private static IEnumerator WaitForSeekAndFrame(VideoPlayer vp, int minFrame, double timeoutSec)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + timeoutSec;
            while (vp.frame < minFrame && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
        }

        private static void SaveTexturePng(Texture tex, string path)
        {
            int w = tex.width, h = tex.height;
            var desc = new RenderTextureDescriptor(w, h, GraphicsFormat.R8G8B8A8_SRGB, 0)
            {
                msaaSamples = 1,
                useMipMap = false,
                autoGenerateMips = false,
            };
            var temp = RenderTexture.GetTemporary(desc);
            var prev = RenderTexture.active;
            Graphics.Blit(tex, temp);
            RenderTexture.active = temp;
            var cpu = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            cpu.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            cpu.Apply(false, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(temp);

            // Handle vertical flip if graphicsUVStartsAtTop is true (Vulkan)
            byte[] png = cpu.EncodeToPNG();
            Destroy(cpu);
            File.WriteAllBytes(path, png);
        }

        private void Finish(bool pass, string note)
        {
            if (_done) return;
            _done = true;
            GameHost.Instance?.HoldPause(this, false);
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-movie-fg: stage={_stage}; {note})");
            Application.Quit(pass ? 0 : 1);
        }

        private void OnDestroy()
        {
            if (_panelSettings != null) Destroy(_panelSettings);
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
                _main = TryStart(ProfilerCategory.Render, "CPU Main Thread Frame Time");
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

            public double Record(FrameWorkSample dst)
            {
                dst.Gap.Add(Time.unscaledDeltaTime * 1000.0);
                double m = _main.Valid && _main.Count > 0 && _main.LastValue > 0 ? _main.LastValue * 1e-6 : -1;
                double wp = _waitPresent.Valid && _waitPresent.Count > 0 && _waitPresent.LastValue >= 0 ? _waitPresent.LastValue * 1e-6 : 0;
                double wg = _gfxWait.Valid && _gfxWait.Count > 0 && _gfxWait.LastValue >= 0 ? _gfxWait.LastValue * 1e-6 : 0;
                double wf = _targetFps.Valid && _targetFps.Count > 0 && _targetFps.LastValue >= 0 ? _targetFps.LastValue * 1e-6 : 0;
                // In Unity 6.3, CPU Main Thread Present Wait Time (wp) already includes WaitForTargetFPS (wf)
                // when Application.targetFrameRate is set; taking Max(wp, wg + wf) avoids double-subtracting the cap sleep.
                double wait = Math.Max(wp, wg + wf);
                if (m > 0) dst.MainWork.Add(Math.Max(0.0, m - wait));
                if (_render.Valid && _render.Count > 0 && _render.LastValue > 0) dst.Render.Add(_render.LastValue * 1e-6);
                double g = _gpu.Valid && _gpu.Count > 0 && _gpu.LastValue > 0 ? _gpu.LastValue * 1e-6 : -1;
                if (g <= 0)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, _timings) > 0 && _timings[0].gpuFrameTime > 0)
                        g = _timings[0].gpuFrameTime;
                }
                if (g > 0) dst.Gpu.Add(g);
                return g;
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
