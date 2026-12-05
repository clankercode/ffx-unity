#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Video;

namespace FFXU.Runtime.Looks.Upscale
{
    /// <summary>
    /// Self-check, comparison capture, and GPU cost benchmark for lane B45 (upscalers):
    /// - --selftest-upscalers: plays a movie (e.g. --devsave=22) through every upscaler, verifies output texture
    ///   presence, exact target size, non-black/non-flat pixels, color fidelity against bilinear, and once-per-movie-frame
    ///   execution; fails loudly within ~5 s if stuck.
    /// - --upscaler-shots=DIR: saves identical paused movie frame(s) through every upscaler at --upscaler-target=WxH.
    /// - --upscaler-clip=DIR: captures --upscaler-clip-frames=N consecutive decoded movie frames through every upscaler.
    /// - --upscaler-game-shots=DIR: on Besaid (--devsave=7), captures Render scale 100%, 75%, 50% through every upscaler.
    /// - --upscaler-cost=S: measures uncapped per-frame wall and GPU cost for each upscaler at 1080p and 1440p.
    /// </summary>
    [DefaultExecutionOrder(350)]
    internal sealed class UpscalerSelfTest : MonoBehaviour
    {
        private readonly struct ModeSpec
        {
            public readonly string Slug;
            public readonly UpscaleSettings Settings;
            public ModeSpec(string slug, UpscalerKind kind, float sharpness = 0.8f, Anime4kVariant variant = Anime4kVariant.Fast)
            {
                Slug = slug;
                Settings = new UpscaleSettings
                {
                    Kind = kind,
                    Sharpness = sharpness,
                    Anime4kQuality = variant,
                    Scope = UpscaleScope.MoviesAndGame,
                };
            }
        }

        private static readonly ModeSpec[] AllModes =
        {
            new ModeSpec("bilinear", UpscalerKind.Off),
            new ModeSpec("lanczos", UpscalerKind.Lanczos),
            new ModeSpec("fsr1", UpscalerKind.Fsr1, 0.80f),
            new ModeSpec("nis", UpscalerKind.Nis, 0.50f),
            new ModeSpec("anime4k-s", UpscalerKind.Anime4k, 0.80f, Anime4kVariant.Fast),
            new ModeSpec("anime4k-m", UpscalerKind.Anime4k, 0.80f, Anime4kVariant.Quality),
        };

        private bool _done;
        private double _startedAt;
        private double _lastProgressAt;
        private long _lastMovieFrame = -1;
        private string _stage = "init";
        private double _timeoutSec = 240;

        private string? _shotsDir;
        private string? _clipDir;
        private string? _gameShotsDir;
        private float _costSeconds;
        private int _clipFrames = 90;
        private int[] _shotFrames = { 120 };
        private Vector2Int _targetSize;

        private readonly FrameTiming[] _timings = new FrameTiming[1];
        private RenderTexture? _readbackRt;
        private Texture2D? _readbackTex;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            bool enabled = GameSettings.Flag("selftest-upscalers")
                || GameSettings.Arg("upscaler-shots") != null
                || GameSettings.Arg("upscaler-clip") != null
                || GameSettings.Arg("upscaler-game-shots") != null
                || GameSettings.Arg("upscaler-cost") != null;
            if (!enabled) return;

            var go = new GameObject("UpscalerSelfTest");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<UpscalerSelfTest>();
            t._shotsDir = ResolveDir(GameSettings.Arg("upscaler-shots"));
            t._clipDir = ResolveDir(GameSettings.Arg("upscaler-clip"));
            t._gameShotsDir = ResolveDir(GameSettings.Arg("upscaler-game-shots"));
            t._costSeconds = ParseFloat(GameSettings.Arg("upscaler-cost"), 0f);
            t._clipFrames = Math.Max(10, GameSettings.Int("upscaler-clip-frames", 90));
            t._timeoutSec = Math.Max(30, GameSettings.Int("selftest-timeout", 240));
            t._shotFrames = ParseFrames(GameSettings.Arg("upscaler-frames"), GameSettings.Int("upscaler-frame", 120));
            t._targetSize = ParseSize(GameSettings.Arg("upscaler-target"));
            t._startedAt = t._lastProgressAt = Time.realtimeSinceStartupAsDouble;
        }

        private static string? ResolveDir(string? arg)
        {
            if (string.IsNullOrEmpty(arg)) return null;
            return Path.IsPathRooted(arg) ? arg : Path.Combine(Paths.Data, arg);
        }

        private static float ParseFloat(string? s, float fallback) =>
            s != null && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v)
                ? v : fallback;

        private static int[] ParseFrames(string? list, int single)
        {
            if (string.IsNullOrEmpty(list)) return new[] { Math.Max(10, single) };
            var parts = list.Split(',');
            var result = new List<int>();
            foreach (var p in parts)
                if (int.TryParse(p.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= 0)
                    result.Add(v);
            return result.Count > 0 ? result.ToArray() : new[] { Math.Max(10, single) };
        }

        private static Vector2Int ParseSize(string? s)
        {
            if (string.IsNullOrEmpty(s)) return Vector2Int.zero;
            var parts = s.ToLowerInvariant().Split('x');
            if (parts.Length == 2
                && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h)
                && w >= 320 && h >= 240)
                return new Vector2Int(w, h);
            return Vector2Int.zero;
        }

        private void Start()
        {
            StartCoroutine(Run());
        }

        private void Update()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _startedAt > _timeoutSec)
                Fail($"timed out after {_timeoutSec:F0} s at stage '{_stage}'");
        }

        private IEnumerator Run()
        {
            if (_gameShotsDir != null)
            {
                yield return RunGameShots(_gameShotsDir);
                if (!_done && _costSeconds > 0f && _shotsDir == null && _clipDir == null && !GameSettings.Flag("selftest-upscalers"))
                    yield return RunGameCost(_costSeconds);
                if (!_done) Pass($"game shots saved to {_gameShotsDir}");
                yield break;
            }

            // Movie-based modes: wait for MovieView to start playing a visible movie.
            _stage = "waiting-for-movie";
            double waitStart = Time.realtimeSinceStartupAsDouble;
            VideoPlayer? video = null;
            while (!_done)
            {
                var mv = MovieView.Instance;
                if (mv != null && mv.PictureVisible)
                {
                    video = mv.GetComponent<VideoPlayer>();
                    if (video != null && video.texture != null && video.frame >= 0)
                        break;
                }
                if (Time.realtimeSinceStartupAsDouble - waitStart > 45.0)
                {
                    Fail("no movie became visible within 45 s (pass a movie devsave such as --devsave=22)");
                    yield break;
                }
                yield return null;
            }
            if (_done || video == null) yield break;

            var movie = MovieView.Instance!;
            Debug.Log($"ffx upscalers: movie opened name={movie.MovieName} src={video.texture.width}x{video.texture.height} fmt={video.texture.graphicsFormat} screen={Screen.width}x{Screen.height}");

            // Ensure target size actually upscales the movie (important on 1280x720 headless runs).
            Vector2Int target = _targetSize.x > 0
                ? _targetSize
                : UpscaleSettings.MovieTargetSize(Screen.width, Screen.height);
            if (!UpscaleSettings.ShouldUpscale(video.texture.width, video.texture.height, target.x, target.y))
                target = new Vector2Int(1920, 1080);
            UpscalerRuntime.MovieTargetOverride = target;

            // Advance past initial black fade-in frames, guarding against a stuck decoder (~5 s).
            int targetWaitFrame = _shotsDir != null ? _shotFrames[0] : Math.Max(30, GameSettings.Int("upscaler-wait-frame", 90));
            yield return WaitForMovieFrame(video, targetWaitFrame, "advancing-to-first-frame");
            if (_done) yield break;

            // If still very dark (fade-in), advance up to 120 more frames until bright.
            _stage = "waiting-for-bright-frame";
            double brightStart = Time.realtimeSinceStartupAsDouble;
            while (!_done && MeasureMeanLuma(video.texture) < 0.03f && Time.realtimeSinceStartupAsDouble - brightStart < 5.0)
                yield return null;

            if (GameSettings.Flag("selftest-upscalers"))
            {
                yield return RunMovieSelfTest(movie, video, target);
                if (_done) yield break;
            }

            if (_shotsDir != null)
            {
                yield return RunMovieShots(movie, video, target, _shotsDir);
                if (_done) yield break;
            }

            if (_clipDir != null)
            {
                yield return RunMovieClip(movie, video, target, _clipDir);
                if (_done) yield break;
            }

            if (_costSeconds > 0f)
            {
                yield return RunMovieCost(movie, video, _costSeconds);
                if (_done) yield break;
            }

            Pass($"verified all upscalers on {movie.MovieName} ({video.texture.width}x{video.texture.height} -> {target.x}x{target.y})");
        }

        private IEnumerator WaitForMovieFrame(VideoPlayer video, long targetFrame, string stage)
        {
            _stage = stage;
            _lastMovieFrame = video.frame;
            _lastProgressAt = Time.realtimeSinceStartupAsDouble;
            while (!_done && video.frame < targetFrame)
            {
                long f = video.frame;
                double now = Time.realtimeSinceStartupAsDouble;
                if (f != _lastMovieFrame)
                {
                    _lastMovieFrame = f;
                    _lastProgressAt = now;
                }
                else if (now - _lastProgressAt > 5.0)
                {
                    Fail($"stuck at movie frame {f} for >5 s while {stage} (target frame {targetFrame})");
                    yield break;
                }
                yield return null;
            }
        }

        private IEnumerator RunMovieSelfTest(MovieView movie, VideoPlayer video, Vector2Int target)
        {
            _stage = "selftest-movie-modes";
            var host = GameHost.Instance;
            host?.HoldPause(this, true);
            bool wasPlaying = video.isPlaying;
            video.Pause();
            yield return null;

            try
            {
                Texture src = video.texture;
                long frame = video.frame;
                if (src == null) { Fail("video.texture became null during selftest"); yield break; }

                // Bilinear reference at target size
                var bilinData = CaptureBilinear(src, target.x, target.y, out float bilinMean, out float bilinStd);
                Debug.Log(FormattableString.Invariant(
                    $"ffx upscalers: [bilinear] frame={frame} src={src.width}x{src.height} dst={target.x}x{target.y} mean={bilinMean:F4} std={bilinStd:F4} ok"));
                if (bilinMean < 0.01f || bilinStd < 0.002f)
                {
                    Fail($"source movie frame {frame} is black or flat (mean={bilinMean:F4}, std={bilinStd:F4})");
                    yield break;
                }

                foreach (var mode in AllModes)
                {
                    if (mode.Settings.Kind == UpscalerKind.Off) continue;
                    _stage = "selftest-" + mode.Slug;
                    if (!UpscalerResources.IsSupported(mode.Settings.Kind))
                    {
                        Fail($"{mode.Slug} is not supported on this GPU");
                        yield break;
                    }

                    UpscalerRuntime.SetOverride(mode.Settings);
                    movie.Upscaler.InvalidateCache();
                    int beforeCount = movie.Upscaler.UpscaledFrames;
                    yield return null; // MovieView.LateUpdate runs Present once

                    var rt = movie.Upscaler.Output;
                    if (rt == null)
                    {
                        Fail($"{mode.Slug}: MovieUpscaler.Output is null");
                        yield break;
                    }
                    if (rt.width != target.x || rt.height != target.y)
                    {
                        Fail($"{mode.Slug}: wrong output size {rt.width}x{rt.height}, expected {target.x}x{target.y}");
                        yield break;
                    }
                    if (movie.Upscaler.LastAppliedKind != mode.Settings.Kind)
                    {
                        Fail($"{mode.Slug}: expected LastAppliedKind={mode.Settings.Kind}, got {movie.Upscaler.LastAppliedKind}");
                        yield break;
                    }
                    int afterFirst = movie.Upscaler.UpscaledFrames;
                    if (afterFirst <= beforeCount)
                    {
                        Fail($"{mode.Slug}: UpscaledFrames did not increment ({beforeCount} -> {afterFirst})");
                        yield break;
                    }

                    // Verify once-per-new-movie-frame: 4 Unity frames with paused movie must NOT re-upscale.
                    for (int k = 0; k < 4; k++) yield return null;
                    if (movie.Upscaler.UpscaledFrames != afterFirst)
                    {
                        Fail($"{mode.Slug}: re-upscaled on unchanged movie frame ({afterFirst} -> {movie.Upscaler.UpscaledFrames})");
                        yield break;
                    }

                    // Read back pixels and check brightness, variance, and color fidelity against bilinear.
                    ReadTextureStats(rt, out float mean, out float std, out float madVsBilin, bilinData);
                    bool blackOrFlat = mean < 0.01f || std < 0.002f;
                    bool colorShift = Math.Abs(mean - bilinMean) > 0.08f;
                    bool identicalToBilin = madVsBilin < 0.0002f;
                    Debug.Log(FormattableString.Invariant(
                        $"ffx upscalers: [{mode.Slug}] frame={frame} src={src.width}x{src.height} dst={rt.width}x{rt.height} fmt={rt.graphicsFormat} mean={mean:F4} std={std:F4} dMean={mean - bilinMean:+0.0000;-0.0000} madVsBilin={madVsBilin:F4} {(blackOrFlat || colorShift ? "FAIL" : "ok")}"));

                    if (blackOrFlat)
                    {
                        Fail($"{mode.Slug}: output picture is black or flat (mean={mean:F4}, std={std:F4})");
                        yield break;
                    }
                    if (colorShift)
                    {
                        Fail($"{mode.Slug}: brightness/gamma shifted vs bilinear (mean={mean:F4} vs bilinear={bilinMean:F4})");
                        yield break;
                    }
                    if (identicalToBilin)
                    {
                        Fail($"{mode.Slug}: output is identical to bilinear (mad={madVsBilin:F6}); upscaler pass may not have run");
                        yield break;
                    }
                }
            }
            finally
            {
                UpscalerRuntime.SetOverride(null);
                if (wasPlaying) video.Play();
                host?.HoldPause(this, false);
            }
        }

        private IEnumerator RunMovieShots(MovieView movie, VideoPlayer video, Vector2Int target, string outDir)
        {
            Directory.CreateDirectory(outDir);
            var host = GameHost.Instance;
            foreach (int wantFrame in _shotFrames)
            {
                if (video.frame < wantFrame)
                {
                    yield return WaitForMovieFrame(video, wantFrame, $"seeking-shot-frame-{wantFrame}");
                    if (_done) yield break;
                }

                host?.HoldPause(this, true);
                bool wasPlaying = video.isPlaying;
                video.Pause();
                yield return null;
                try
                {
                    Texture src = video.texture;
                    long actualFrame = video.frame;
                    // Save bilinear reference at exact target size
                    SaveTexturePng(src, target.x, target.y, Path.Combine(outDir, $"{movie.MovieName}-f{actualFrame}-{target.x}x{target.y}-bilinear.png"));
                    foreach (var mode in AllModes)
                    {
                        if (mode.Settings.Kind == UpscalerKind.Off) continue;
                        var rt = movie.Upscaler.RunDirect(src, target.x, target.y, mode.Settings);
                        if (rt == null) { Fail($"shot {mode.Slug} returned null"); yield break; }
                        SaveTexturePng(rt, target.x, target.y, Path.Combine(outDir, $"{movie.MovieName}-f{actualFrame}-{target.x}x{target.y}-{mode.Slug}.png"));
                    }
                    Debug.Log($"ffx upscalers: saved stills for {movie.MovieName} frame={actualFrame} at {target.x}x{target.y} in {outDir}");
                }
                finally
                {
                    if (wasPlaying) video.Play();
                    host?.HoldPause(this, false);
                }
            }
        }

        private IEnumerator RunMovieClip(MovieView movie, VideoPlayer video, Vector2Int target, string outDir)
        {
            _stage = "capturing-movie-clip";
            Directory.CreateDirectory(outDir);
            foreach (var mode in AllModes)
                Directory.CreateDirectory(Path.Combine(outDir, mode.Slug));

            var host = GameHost.Instance;
            var csv = new StringBuilder();
            csv.AppendLine("index,movie_frame,movie_time");

            // Slow the movie to ~0.25x while capturing all 6 modes on EVERY unique movie frame without dropping any!
            // Actually even cleaner: pause game, capture on each advancing video frame while stepping or playing slowly.
            int captured = 0;
            long prevFrame = video.frame;
            double lastAdvAt = Time.realtimeSinceStartupAsDouble;

            while (!_done && captured < _clipFrames)
            {
                long f = video.frame;
                if (f != prevFrame && f >= 0 && video.texture != null)
                {
                    prevFrame = f;
                    lastAdvAt = Time.realtimeSinceStartupAsDouble;
                    host?.HoldPause(this, true);
                    video.Pause();
                    Texture src = video.texture;
                    csv.AppendFormat(CultureInfo.InvariantCulture, "{0},{1},{2:F4}\n", captured, f, video.time);

                    SaveTextureJpg(src, target.x, target.y, Path.Combine(outDir, "bilinear", $"{captured:D4}.jpg"));
                    foreach (var mode in AllModes)
                    {
                        if (mode.Settings.Kind == UpscalerKind.Off) continue;
                        var rt = movie.Upscaler.RunDirect(src, target.x, target.y, mode.Settings);
                        if (rt != null)
                            SaveTextureJpg(rt, target.x, target.y, Path.Combine(outDir, mode.Slug, $"{captured:D4}.jpg"));
                    }
                    captured++;
                    video.Play();
                    host?.HoldPause(this, false);
                }
                else if (Time.realtimeSinceStartupAsDouble - lastAdvAt > 5.0)
                {
                    Debug.LogWarning($"ffx upscalers: movie ended or stalled during clip at {captured}/{_clipFrames} frames");
                    break;
                }
                yield return null;
            }
            File.WriteAllText(Path.Combine(outDir, "frames.csv"), csv.ToString());
            Debug.Log($"ffx upscalers: clip captured {captured} frames of {movie.MovieName} at {target.x}x{target.y} ({video.frameRate:F3} fps) in {outDir}");
        }

        private IEnumerator RunMovieCost(MovieView movie, VideoPlayer video, float secondsPerMode)
        {
            _stage = "benchmark-movie-cost";
            var host = GameHost.Instance;
            host?.HoldPause(this, true);
            video.Pause();
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            yield return null;

            try
            {
                Texture src = video.texture;
                var sizes = new[] { new Vector2Int(1920, 1080), new Vector2Int(2560, 1440) };
                foreach (var sz in sizes)
                {
                    // Repeat count multiplies pass work per frame so GPU pass time rises clearly above frame overhead.
                    const int repeats = 4;
                    foreach (var mode in AllModes)
                    {
                        _stage = $"cost-{sz.x}x{sz.y}-{mode.Slug}";
                        UpscalerRuntime.MovieTargetOverride = sz;
                        UpscalerRuntime.SetOverride(mode.Settings);
                        // Warm-up 1 s
                        double warmUntil = Time.realtimeSinceStartupAsDouble + 1.0;
                        while (Time.realtimeSinceStartupAsDouble < warmUntil)
                        {
                            if (mode.Settings.Kind != UpscalerKind.Off)
                                movie.Upscaler.RunDirect(src, sz.x, sz.y, mode.Settings);
                            yield return null;
                        }

                        var wallMs = new List<double>(512);
                        var gpuMs = new List<double>(512);
                        double endAt = Time.realtimeSinceStartupAsDouble + secondsPerMode;
                        double prevT = Time.realtimeSinceStartupAsDouble;
                        while (Time.realtimeSinceStartupAsDouble < endAt)
                        {
                            if (mode.Settings.Kind != UpscalerKind.Off)
                            {
                                for (int r = 0; r < repeats; r++)
                                    movie.Upscaler.RunDirect(src, sz.x, sz.y, mode.Settings);
                            }
                            yield return null;
                            double now = Time.realtimeSinceStartupAsDouble;
                            wallMs.Add((now - prevT) * 1000.0);
                            prevT = now;
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, _timings) > 0 && _timings[0].gpuFrameTime > 0)
                                gpuMs.Add(_timings[0].gpuFrameTime);
                        }

                        double wMean = Mean(wallMs), wP50 = Percentile(wallMs, 0.5), wP95 = Percentile(wallMs, 0.95);
                        double gMean = Mean(gpuMs), gP50 = Percentile(gpuMs, 0.5);
                        Debug.Log(FormattableString.Invariant(
                            $"ffx upscaler-cost: size={sz.x}x{sz.y} mode={mode.Slug} repeats={(mode.Settings.Kind == UpscalerKind.Off ? 0 : repeats)} frames={wallMs.Count} wall_mean={wMean:F3}ms wall_p50={wP50:F3}ms wall_p95={wP95:F3}ms gpu_mean={gMean:F3}ms gpu_p50={gP50:F3}ms gpu_samples={gpuMs.Count}"));
                    }
                }
            }
            finally
            {
                UpscalerRuntime.SetOverride(null);
                host?.HoldPause(this, false);
            }
        }

        private IEnumerator RunGameShots(string outDir)
        {
            _stage = "waiting-for-besaid";
            Directory.CreateDirectory(outDir);
            double waitStart = Time.realtimeSinceStartupAsDouble;
            while (!_done)
            {
                var world = GameHost.Instance?.View.Current?.World;
                if (world != null && world.Map == 70 && world.PlayerControl) break;
                if (Time.realtimeSinceStartupAsDouble - waitStart > 45.0)
                {
                    Fail("Besaid beach (map 70) not reached within 45 s");
                    yield break;
                }
                yield return null;
            }
            if (_done) yield break;

            // Let models settle for 1.5 s
            double settleUntil = Time.realtimeSinceStartupAsDouble + 1.5;
            while (Time.realtimeSinceStartupAsDouble < settleUntil) yield return null;

            var host = GameHost.Instance;
            host?.HoldPause(this, true);
            try
            {
                // Native 100% reference
                UpscalerRuntime.SetOverride(new UpscaleSettings { Kind = UpscalerKind.Off, Scope = UpscaleScope.MoviesOnly });
                OptionsPanel.SetRenderScaleForTest(1.0f);
                for (int k = 0; k < 5; k++) yield return new WaitForEndOfFrame();
                SaveScreenPng(Path.Combine(outDir, $"besaid-rs100-native-{Screen.width}x{Screen.height}.png"));

                float[] scales = { 0.50f, 0.75f };
                foreach (float scale in scales)
                {
                    int pct = Mathf.RoundToInt(scale * 100);
                    OptionsPanel.SetRenderScaleForTest(scale);
                    foreach (var mode in AllModes)
                    {
                        _stage = $"game-shot-rs{pct}-{mode.Slug}";
                        UpscalerRuntime.SetOverride(mode.Settings);
                        int before = GameUpscalePass.UpscaledFrames;
                        for (int k = 0; k < 5; k++) yield return new WaitForEndOfFrame();

                        if (mode.Settings.Kind != UpscalerKind.Off)
                        {
                            if (GameUpscalePass.UpscaledFrames <= before)
                            {
                                Fail($"game rs{pct} {mode.Slug}: GameUpscalePass did not execute");
                                yield break;
                            }
                            Debug.Log($"ffx upscalers: game rs{pct}% [{mode.Slug}] src={GameUpscalePass.LastSourceSize.x}x{GameUpscalePass.LastSourceSize.y} dst={GameUpscalePass.LastDestinationSize.x}x{GameUpscalePass.LastDestinationSize.y} ok");
                        }
                        SaveScreenPng(Path.Combine(outDir, $"besaid-rs{pct}-{mode.Slug}-{Screen.width}x{Screen.height}.png"));
                    }
                }
            }
            finally
            {
                UpscalerRuntime.SetOverride(null);
                OptionsPanel.SetRenderScaleForTest(1.0f);
                host?.HoldPause(this, false);
            }
        }

        private IEnumerator RunGameCost(float secondsPerMode)
        {
            _stage = "benchmark-game-cost";
            var host = GameHost.Instance;
            host?.HoldPause(this, true);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            try
            {
                float[] scales = { 0.50f, 0.75f };
                foreach (float scale in scales)
                {
                    int pct = Mathf.RoundToInt(scale * 100);
                    OptionsPanel.SetRenderScaleForTest(scale);
                    foreach (var mode in AllModes)
                    {
                        _stage = $"game-cost-rs{pct}-{mode.Slug}";
                        UpscalerRuntime.SetOverride(mode.Settings);
                        double warmUntil = Time.realtimeSinceStartupAsDouble + 1.0;
                        while (Time.realtimeSinceStartupAsDouble < warmUntil) yield return null;

                        var wallMs = new List<double>(512);
                        var gpuMs = new List<double>(512);
                        double endAt = Time.realtimeSinceStartupAsDouble + secondsPerMode;
                        double prevT = Time.realtimeSinceStartupAsDouble;
                        while (Time.realtimeSinceStartupAsDouble < endAt)
                        {
                            yield return null;
                            double now = Time.realtimeSinceStartupAsDouble;
                            wallMs.Add((now - prevT) * 1000.0);
                            prevT = now;
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, _timings) > 0 && _timings[0].gpuFrameTime > 0)
                                gpuMs.Add(_timings[0].gpuFrameTime);
                        }
                        Debug.Log(FormattableString.Invariant(
                            $"ffx upscaler-game-cost: screen={Screen.width}x{Screen.height} rs={pct}% mode={mode.Slug} frames={wallMs.Count} wall_mean={Mean(wallMs):F3}ms wall_p50={Percentile(wallMs, 0.5):F3}ms gpu_mean={Mean(gpuMs):F3}ms gpu_samples={gpuMs.Count}"));
                    }
                }
            }
            finally
            {
                UpscalerRuntime.SetOverride(null);
                OptionsPanel.SetRenderScaleForTest(1.0f);
                host?.HoldPause(this, false);
            }
        }

        private void EnsureReadback(int w, int h, GraphicsFormat format)
        {
            if (_readbackRt == null || _readbackRt.width != w || _readbackRt.height != h || _readbackRt.graphicsFormat != format)
            {
                if (_readbackRt != null) { _readbackRt.Release(); Destroy(_readbackRt); }
                var desc = new RenderTextureDescriptor(w, h, format, 0);
                _readbackRt = new RenderTexture(desc) { hideFlags = HideFlags.HideAndDontSave };
                _readbackRt.Create();
            }
            if (_readbackTex == null || _readbackTex.width != w || _readbackTex.height != h)
            {
                if (_readbackTex != null) Destroy(_readbackTex);
                _readbackTex = new Texture2D(w, h, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.HideAndDontSave };
            }
        }

        private Texture2D BlitAndRead(Texture src, int w, int h)
        {
            GraphicsFormat rtFmt = UpscalerResources.IsLinearSampled(src.graphicsFormat)
                ? GraphicsFormat.R8G8B8A8_SRGB
                : GraphicsFormat.R8G8B8A8_UNorm;
            EnsureReadback(w, h, rtFmt);
            var prev = RenderTexture.active;
            Graphics.Blit(src, _readbackRt);
            RenderTexture.active = _readbackRt;
            _readbackTex!.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            _readbackTex.Apply(false, false);
            RenderTexture.active = prev;
            return _readbackTex;
        }

        private float MeasureMeanLuma(Texture src)
        {
            var tex = BlitAndRead(src, 64, 36);
            var px = tex.GetPixels32();
            double sum = 0;
            for (int i = 0; i < px.Length; i++)
                sum += (0.2126 * px[i].r + 0.7152 * px[i].g + 0.0722 * px[i].b) / 255.0;
            return (float)(sum / Math.Max(1, px.Length));
        }

        private Color32[] CaptureBilinear(Texture src, int w, int h, out float mean, out float std)
        {
            var tex = BlitAndRead(src, w, h);
            var px = tex.GetPixels32();
            ComputeStats(px, null, out mean, out std, out _);
            return px;
        }

        private void ReadTextureStats(Texture src, out float mean, out float std, out float madVsRef, Color32[]? reference)
        {
            var tex = BlitAndRead(src, src.width, src.height);
            var px = tex.GetPixels32();
            ComputeStats(px, reference, out mean, out std, out madVsRef);
        }

        private static void ComputeStats(Color32[] px, Color32[]? reference, out float mean, out float std, out float mad)
        {
            // Stride by 4 pixels to keep verification instantaneous even at 1440p.
            double sum = 0, sum2 = 0, diffSum = 0;
            int count = 0;
            bool hasRef = reference != null && reference.Length == px.Length;
            for (int i = 0; i < px.Length; i += 4)
            {
                double y = (0.2126 * px[i].r + 0.7152 * px[i].g + 0.0722 * px[i].b) / 255.0;
                sum += y;
                sum2 += y * y;
                if (hasRef)
                {
                    diffSum += (Math.Abs(px[i].r - reference![i].r)
                        + Math.Abs(px[i].g - reference[i].g)
                        + Math.Abs(px[i].b - reference[i].b)) / (3.0 * 255.0);
                }
                count++;
            }
            double m = count > 0 ? sum / count : 0;
            double v = count > 0 ? Math.Max(0, sum2 / count - m * m) : 0;
            mean = (float)m;
            std = (float)Math.Sqrt(v);
            mad = hasRef && count > 0 ? (float)(diffSum / count) : 0f;
        }

        private void SaveTexturePng(Texture src, int w, int h, string path)
        {
            var tex = BlitAndRead(src, w, h);
            File.WriteAllBytes(path, tex.EncodeToPNG());
        }

        private void SaveTextureJpg(Texture src, int w, int h, string path)
        {
            var tex = BlitAndRead(src, w, h);
            File.WriteAllBytes(path, tex.EncodeToJPG(92));
        }

        private static void SaveScreenPng(string path)
        {
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            try { File.WriteAllBytes(path, tex.EncodeToPNG()); }
            finally { Destroy(tex); }
        }

        private static double Mean(List<double> xs)
        {
            if (xs.Count == 0) return -1;
            double s = 0;
            for (int i = 0; i < xs.Count; i++) s += xs[i];
            return s / xs.Count;
        }

        private static double Percentile(List<double> xs, double p)
        {
            if (xs.Count == 0) return -1;
            var copy = new List<double>(xs);
            copy.Sort();
            int idx = Mathf.Clamp((int)(copy.Count * p), 0, copy.Count - 1);
            return copy[idx];
        }

        private void Pass(string note)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: PASS (selftest-upscalers: {note})");
            Application.Quit(0);
        }

        private void Fail(string note)
        {
            if (_done) return;
            _done = true;
            Debug.LogError($"ffx selftest: FAIL (selftest-upscalers: {note})");
            Application.Quit(1);
        }

        private void OnDestroy()
        {
            if (_readbackRt != null) { _readbackRt.Release(); Destroy(_readbackRt); }
            if (_readbackTex != null) Destroy(_readbackTex);
        }
    }
}
