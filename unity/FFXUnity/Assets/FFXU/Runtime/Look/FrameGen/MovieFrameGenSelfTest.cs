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
            bool runStress = GameSettings.Flag("movie-fg-stress");
            string? captureDir = GameSettings.Arg("movie-fg-capture");
            string? onlyExcerpt = GameSettings.Arg("movie-fg-excerpt");
            bool captureOffToo = GameSettings.Flag("movie-fg-capture-off");
            bool captureRaw = GameSettings.Flag("movie-fg-capture-raw");

            if (string.IsNullOrEmpty(spikeDir) && !runBench && !runStress && string.IsNullOrEmpty(captureDir))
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

            if (runStress)
            {
                yield return RunStressAndEdgeCases(selected, moviePaths);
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
        // 1b. Stress & edge cases: odd sizes, 640x480, 1920x1080, letterboxed cut guard,
        //     and 20 consecutive movie create/ingest/generate/release cycles with flat memory.
        // -------------------------------------------------------------------
        private IEnumerator RunStressAndEdgeCases(List<ExcerptSpec> excerpts, Dictionary<string, string> moviePaths)
        {
            _stage = "stress-odd-sizes";
            var sizes = new[] { (853, 481), (1281, 721), (640, 480), (1920, 1080) };
            using (var fg = new MovieFrameGenerator())
            {
                foreach (var (w, h) in sizes)
                {
                    var t0 = MakeSyntheticFrame(w, h, shiftX: 0, bright: false, letterboxed: false);
                    var t1 = MakeSyntheticFrame(w, h, shiftX: 6, bright: false, letterboxed: false);
                    var tCut = MakeSyntheticFrame(w, h, shiftX: 0, bright: true, letterboxed: false);
                    try
                    {
                        if (!fg.IngestSourceFrame(t0, isConsecutive: false))
                        {
                            Finish(false, $"IngestSourceFrame failed on {w}x{h} frame 0");
                            yield break;
                        }
                        if (!fg.IngestSourceFrame(t1, isConsecutive: true))
                        {
                            Finish(false, $"IngestSourceFrame failed on {w}x{h} frame 1");
                            yield break;
                        }
                        fg.TryReadLastScdForTest(out float scdMotion, out float madMotion, out bool cutMotion);
                        var mid = fg.GenerateMidpoint(MovieFrameGenMode.Fsr3);
                        if (mid == null || mid.width != w || mid.height != h)
                        {
                            Finish(false, $"GenerateMidpoint produced wrong output for {w}x{h}");
                            yield break;
                        }
                        if (cutMotion)
                        {
                            Finish(false, $"False-positive cut on gentle motion at {w}x{h} (scd={scdMotion:F3} mad={madMotion:F3})");
                            yield break;
                        }
                        // Hard cut: must trip SCD/MAD guard and repeat prev cleanly
                        fg.IngestSourceFrame(tCut, isConsecutive: true);
                        fg.TryReadLastScdForTest(out float scdCut, out float madCut, out bool cutFlag);
                        fg.GenerateMidpoint(MovieFrameGenMode.Fsr3);
                        if (!cutFlag)
                        {
                            Finish(false, $"Hard cut missed at {w}x{h} (scd={scdCut:F3} mad={madCut:F3})");
                            yield break;
                        }
                        Debug.Log(FormattableString.Invariant(
                            $"ffx: movie-fg-stress-size: {w}x{h} motion=(scd={scdMotion:F3},mad={madMotion:F3},cut={cutMotion}) cut=(scd={scdCut:F3},mad={madCut:F3},cut={cutFlag})"));
                    }
                    finally
                    {
                        Destroy(t0);
                        Destroy(t1);
                        Destroy(tCut);
                    }
                    yield return null;
                }

                // Letterboxed 2.35:1 inside 1280x720: verify hard cut still detected
                var lb0 = MakeSyntheticFrame(1280, 720, shiftX: 0, bright: false, letterboxed: true);
                var lbCut = MakeSyntheticFrame(1280, 720, shiftX: 0, bright: true, letterboxed: true);
                try
                {
                    fg.IngestSourceFrame(lb0, isConsecutive: false);
                    fg.IngestSourceFrame(lbCut, isConsecutive: true);
                    fg.TryReadLastScdForTest(out float lbScd, out float lbMad, out bool lbIsCut);
                    fg.GenerateMidpoint(MovieFrameGenMode.Fsr3);
                    Debug.Log(FormattableString.Invariant(
                        $"ffx: movie-fg-stress-letterbox: scd={lbScd:F3} mad={lbMad:F3} cut={lbIsCut}"));
                    if (!lbIsCut)
                    {
                        Finish(false, $"Letterboxed hard cut missed (scd={lbScd:F3} mad={lbMad:F3})");
                        yield break;
                    }
                }
                finally
                {
                    Destroy(lb0);
                    Destroy(lbCut);
                }
                fg.ReleaseWorkingRts();
                if (fg.HasAllocatedResources)
                {
                    Finish(false, "HasAllocatedResources true after odd-size stress release");
                    yield break;
                }
            }

            // 20 movies in a row: allocate, play several real consecutive pairs, release, and check Unity GPU/native memory stays flat
            _stage = "stress-20-movies";
            GC.Collect();
            yield return Resources.UnloadUnusedAssets();
            yield return null;
            long memBeforeRtCount = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            long memBeforeBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            long memAfter5Bytes = 0;

            using var cycleFg = new MovieFrameGenerator();
            for (int cycle = 0; cycle < 20; cycle++)
            {
                var ex = excerpts[cycle % excerpts.Count];
                var vp = CreateVideoPlayer(moviePaths[ex.Movie]);
                vp.Prepare();
                double prepEnd = Time.realtimeSinceStartupAsDouble + 15.0;
                while (!vp.isPrepared && Time.realtimeSinceStartupAsDouble < prepEnd) yield return null;
                if (!vp.isPrepared) { Destroy(vp); Finish(false, $"stress cycle {cycle} prepare failed"); yield break; }

                vp.Play();
                long lastF = -1;
                int genCount = 0;
                double endT = Time.realtimeSinceStartupAsDouble + 8.0;
                while (genCount < 3 && Time.realtimeSinceStartupAsDouble < endT)
                {
                    if (vp.texture != null && vp.frame >= 0 && vp.frame != lastF)
                    {
                        bool consec = lastF >= 0 && vp.frame == lastF + 1;
                        cycleFg.IngestSourceFrame(vp.texture, consec);
                        if (consec && cycleFg.GenerateMidpoint(MovieFrameGenMode.Fsr3) != null)
                            genCount++;
                        lastF = vp.frame;
                    }
                    yield return null;
                }
                vp.Stop();
                Destroy(vp);
                cycleFg.ReleaseWorkingRts();
                if (cycleFg.HasAllocatedResources)
                {
                    Finish(false, $"stress cycle {cycle} retained resources after release");
                    yield break;
                }
                if (cycle == 4)
                {
                    GC.Collect();
                    yield return null;
                    memAfter5Bytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                }
            }

            GC.Collect();
            yield return Resources.UnloadUnusedAssets();
            yield return null;
            long memAfter20RtCount = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            long memAfter20Bytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            double delta5to20Mb = (memAfter20Bytes - memAfter5Bytes) / (1024.0 * 1024.0);
            Debug.Log(FormattableString.Invariant(
                $"ffx: movie-fg-stress-20: rt_before={memBeforeRtCount} rt_after={memAfter20RtCount} alloc_before={memBeforeBytes / (1024.0 * 1024.0):F1}MB alloc_after5={memAfter5Bytes / (1024.0 * 1024.0):F1}MB alloc_after20={memAfter20Bytes / (1024.0 * 1024.0):F1}MB delta_5_to_20={delta5to20Mb:F2}MB"));
            if (memAfter20RtCount > memBeforeRtCount + 2)
            {
                Finish(false, $"RenderTexture leak over 20 movies: {memBeforeRtCount} -> {memAfter20RtCount}");
                yield break;
            }
            if (delta5to20Mb > 16.0)
            {
                Finish(false, $"Memory grew by {delta5to20Mb:F1} MB between movie 5 and movie 20");
                yield break;
            }
        }

        private static Texture2D MakeSyntheticFrame(int w, int h, int shiftX, bool bright, bool letterboxed)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            var px = new Color32[w * h];
            int bar = letterboxed ? h / 7 : 0;
            for (int y = 0; y < h; y++)
            {
                bool inBar = y < bar || y >= h - bar;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (inBar)
                    {
                        px[row + x] = new Color32(0, 0, 0, 255);
                        continue;
                    }
                    if (bright)
                    {
                        byte v = (byte)(210 + ((x + y) & 31));
                        px[row + x] = new Color32(v, (byte)(v - 10), (byte)(v - 20), 255);
                    }
                    else
                    {
                        int sx = x - shiftX;
                        bool stripe = ((sx / 32) & 1) == 0;
                        byte r = stripe ? (byte)64 : (byte)28;
                        byte g = stripe ? (byte)80 : (byte)36;
                        byte b = stripe ? (byte)96 : (byte)48;
                        px[row + x] = new Color32(r, g, b, 255);
                    }
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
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

                // Grab a consecutive non-cut frame pair into resident RTs (wait until PreviousFrame is populated and SCD warm)
                fg.ResetHistory();
                long lastF = -1;
                int consecCount = 0;
                double grabEnd = Time.realtimeSinceStartupAsDouble + 10.0;
                while ((fg.PreviousFrame == null || consecCount < 2) && Time.realtimeSinceStartupAsDouble < grabEnd)
                {
                    if (vp.texture != null && vp.frame != lastF && vp.frame >= 0)
                    {
                        bool consec = lastF >= 0 && vp.frame == lastF + 1;
                        fg.IngestSourceFrame(vp.texture, consec);
                        lastF = vp.frame;
                        consecCount = consec ? consecCount + 1 : 0;
                    }
                    yield return null;
                }
                vp.Pause();
                if (fg.PreviousFrame == null || fg.CurrentFrame == null)
                {
                    vp.Stop();
                    Destroy(vp);
                    Finish(false, "isolated benchmark failed to capture a consecutive frame pair");
                    yield break;
                }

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

                    bool logCuts = GameSettings.Flag("movie-fg-log-cuts");
                    if (isNew && fgOn)
                    {
                        fg.IngestSourceFrame(vp.texture, consec);
                        if (logCuts && consec && fg.TryReadLastScdForTest(out float scdV, out float madV, out bool isCut) && isCut)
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
                vp.time = Math.Max(0.0, (startFrame - 8) / fps);
                yield return WaitForSeekAndFrame(vp, Math.Max(0, startFrame - 6), 15.0);
            }

            // Use real-time playback (VideoPlayer.StepForward is a no-op on Linux VP8).
            // Run at 0.5x playback speed while capturing so background JPEG encoding keeps up with zero drops.
            if (vp.canSetPlaybackSpeed)
                vp.playbackSpeed = 0.5f;

            fg.ResetHistory();
            upscaler.InvalidateCache();
            using var recorder = new MovieClipRecorder(sub, maxFrames: sourceCount * 2 + 16, jpegQuality: 92);

            long prevCaptured = -1;
            int cuts = 0;
            double captureDeadline = Time.realtimeSinceStartupAsDouble + ex.DurationSeconds * 3.0 + 20.0;

            while (Time.realtimeSinceStartupAsDouble < captureDeadline)
            {
                long f = vp.frame;
                if (vp.texture != null && f >= startFrame && f != prevCaptured)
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
                    if (f >= endFrame) break;
                }
                yield return null;
            }

            vp.Pause();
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
            SelfTestExit.Quit(pass ? 0 : 1);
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

            public double Record(FrameWorkSample dst)
            {
                dst.Gap.Add(Time.unscaledDeltaTime * 1000.0);
                double m = _main.Valid && _main.Count > 0 && _main.LastValue > 0 ? _main.LastValue * 1e-6 : -1;
                double wg = _gfxWait.Valid && _gfxWait.Count > 0 && _gfxWait.LastValue >= 0 ? _gfxWait.LastValue * 1e-6 : 0;
                double wf = _targetFps.Valid && _targetFps.Count > 0 && _targetFps.LastValue >= 0 ? _targetFps.LastValue * 1e-6 : 0;
                if (m > 0) dst.MainWork.Add(Math.Max(0.0, m - wg - wf));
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
