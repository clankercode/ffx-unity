// FFXU (lane B63, anti-aliasing): live visual check, comparison shot capture, pass-compatibility check,
// URP post-path comparison, and uncapped per-frame work cost benchmark.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Setup;
using FFXU.Runtime.UI;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.AntiAliasing
{
    /// <summary>
    /// <c>--selftest-aa</c>: verifies anti-aliasing in Classic (always Off) and Remastered (Off, FXAA, SMAA, MSAA 2×,
    /// MSAA 4×), captures comparison screenshots (<c>--aa-shots=DIR</c>, optional <c>--aa-single</c> for one mode per run,
    /// <c>--aa-tag=NAME</c>), tests MSAA with ground shadows / menu glass (<c>--aa-check-passes</c>), measures URP's
    /// built-in post-path delta (<c>--aa-test-urp-post</c>), and benchmarks per-frame work cost (<c>--aa-cost=S</c>).
    /// Fails immediately if any step stalls for 5 s after load.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class AntiAliasingSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 5;
        private static readonly AntiAliasingMode[] AllModes =
        {
            AntiAliasingMode.Off,
            AntiAliasingMode.Fxaa,
            AntiAliasingMode.Smaa,
            AntiAliasingMode.Msaa2x,
            AntiAliasingMode.Msaa4x,
        };

        private string? _shotsDir;
        private string _tag = "scene";
        private string _where = "starting";
        private double _progress;
        private bool _finish;
        private string? _battleArg;
        private readonly List<string> _failures = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-aa"))
                new GameObject("AntiAliasingSelfTest").AddComponent<AntiAliasingSelfTest>();
        }

        private void Start()
        {
            string? dir = GameSettings.Arg("aa-shots");
            if (!string.IsNullOrEmpty(dir))
            {
                _shotsDir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir));
                Directory.CreateDirectory(_shotsDir);
            }
            _battleArg = GameSettings.Arg("battle");
            _tag = GameSettings.Arg("aa-tag") ?? (_battleArg != null ? "battle" : "field");
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private static void Log(string line) => Debug.Log("ffx selftest aa: " + line);
        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 180;
            while (!_finish)
            {
                if (Time.realtimeSinceStartupAsDouble - _progress > StallSeconds)
                {
                    Finish(false, $"stuck {StallSeconds:F0} s at: {_where}");
                    yield break;
                }
                yield return null;
            }
        }

        private static GameHost Host => GameHost.Instance!;

        private static bool FieldSettled()
        {
            if (GameHost.Instance is not { Started: true } h || h.View.Current is not { } s) return false;
            if (s.World.MapChange || s.World.SceneLoading || s.World.MapLoading) return false;
            if (StateView3D.Instance is not { } w || string.IsNullOrEmpty(w.MapLevel) || w.MapLevel != s.World.Level) return false;
            if (w.ModelsPending != 0 || w.Posed.Models == 0) return false;
            if (LoadingScreen.Instance != null && LoadingScreen.Instance.Shown) return false;
            return s.World.PlayerControl && s.World.Level.StartsWith("/map/", StringComparison.Ordinal);
        }

        private static bool BattleSettled()
        {
            if (GameHost.Instance is not { Started: true } h || h.View.Current is not { } s) return false;
            if (s.World.MapChange || s.World.SceneLoading || s.World.MapLoading) return false;
            if (StateView3D.Instance is not { } w || string.IsNullOrEmpty(w.MapLevel) || w.MapLevel != s.World.Level) return false;
            if (w.ModelsPending != 0 || w.Posed.Models == 0) return false;
            if (LoadingScreen.Instance != null && LoadingScreen.Instance.Shown) return false;
            return s.World.Battle && s.Battlers.Count > 0 && w.MapLevel.StartsWith("/btlmap/", StringComparison.Ordinal);
        }

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private IEnumerator WaitFrames(int count, string where)
        {
            for (int i = 0; i < count; i++)
            {
                Progress(where);
                yield return new WaitForEndOfFrame();
            }
        }

        private IEnumerator Run()
        {
            double waitStart = Time.realtimeSinceStartupAsDouble;
            while (!FieldSettled())
            {
                if (Time.realtimeSinceStartupAsDouble - waitStart > 120)
                {
                    Finish(false, "field never settled");
                    yield break;
                }
                Progress("waiting for field");
                yield return null;
            }
            Progress("field settled");

            if (_battleArg != null)
            {
                yield return Seconds(1.0, "settling field before battle");
                string[] parts = _battleArg.Split(',');
                if (parts.Length != 3
                    || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int field)
                    || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int group)
                    || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int formation))
                {
                    Finish(false, "invalid --battle=FIELD,GROUP,FORMATION: " + _battleArg);
                    yield break;
                }
                if (Host.Game == null || !Host.Game.RequestBattle(field, group, formation))
                {
                    Finish(false, "RequestBattle failed for " + _battleArg);
                    yield break;
                }
                Log($"requested battle {field},{group},{formation}");
                double bStart = Time.realtimeSinceStartupAsDouble;
                while (!BattleSettled())
                {
                    if (Time.realtimeSinceStartupAsDouble - bStart > 60)
                    {
                        Finish(false, "battle never settled");
                        yield break;
                    }
                    Progress("waiting for battle");
                    yield return null;
                }
                Progress("battle settled");
                yield return Seconds(2.5, "settling battle camera and HUD");
            }
            else
            {
                yield return Seconds(1.5, "settling fade-in");
            }

            // Wait until the fade-in from black completes.
            double fadeStart = Time.realtimeSinceStartupAsDouble;
            while (!_finish)
            {
                yield return new WaitForEndOfFrame();
                var probe = ScreenCapture.CaptureScreenshotAsTexture();
                ComputeStats(probe, out float mean, out _, out _);
                Destroy(probe);
                if (mean >= 0.05f) break;
                if (Time.realtimeSinceStartupAsDouble - fadeStart > 15)
                {
                    Finish(false, $"screen stayed black after load (mean={mean:F4})");
                    yield break;
                }
                Progress("waiting for bright frame");
            }
            if (_finish) yield break;

            Log($"scene ready level={StateView3D.Instance?.MapLevel} screen={Screen.width}x{Screen.height} api={SystemInfo.graphicsDeviceType} gpu={SystemInfo.graphicsDeviceName} look={(GameSettings.ForceClassic ? "classic" : "remastered")} mode={AntiAliasingRuntime.ActiveMode}");

            if (GameSettings.ForceClassic)
            {
                yield return CheckClassic();
                Finish(_failures.Count == 0, _failures.Count == 0 ? "classic ok" : string.Join("; ", _failures));
                yield break;
            }

            if (GameSettings.Flag("aa-single"))
            {
                yield return CheckSingleMode();
                Finish(_failures.Count == 0, _failures.Count == 0 ? $"single {AntiAliasingRuntime.ActiveMode} ok" : string.Join("; ", _failures));
                yield break;
            }

            bool skipModes = GameSettings.Flag("aa-skip-modes");
            if (!skipModes)
            {
                yield return CheckAllModes();
                if (_finish) yield break;
            }

            if (GameSettings.Flag("aa-check-passes"))
            {
                yield return CheckMsaaPassCompatibility();
                if (_finish) yield break;
            }

            if (GameSettings.Flag("aa-test-urp-post"))
            {
                yield return CheckUrpPostPath();
                if (_finish) yield break;
            }

            int cost = GameSettings.Int("aa-cost", 0);
            if (cost > 0)
            {
                yield return MeasureCost(cost);
                if (_finish) yield break;
            }

            Finish(_failures.Count == 0, _failures.Count == 0 ? "ok" : string.Join("; ", _failures));
        }

        private IEnumerator CheckClassic()
        {
            Host.HoldPause(this, true);
            AntiAliasingPass.ResetCounters();
            yield return WaitFrames(8, "classic check");

            var cam = StateView3D.ClassicCamera;
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            var active = AntiAliasingRuntime.ActiveMode;
            int frames = AntiAliasingPass.FramesApplied;
            bool allowMsaa = cam != null && cam.allowMSAA;
            int samples = urp != null ? urp.msaaSampleCount : -1;

            Log($"classic check: active={active} passFrames={frames} allowMSAA={allowMsaa} urpMsaa={samples}");
            if (active != AntiAliasingMode.Off) _failures.Add($"Classic had active AA mode {active}");
            if (frames != 0) _failures.Add($"Classic ran AntiAliasingPass on {frames} frame(s)");
            if (allowMsaa) _failures.Add("Classic enabled camera.allowMSAA");
            if (samples > 1) _failures.Add($"Classic enabled URP msaaSampleCount={samples}");

            Host.HoldPause(this, false);
        }

        private IEnumerator CheckSingleMode()
        {
            Host.HoldPause(this, true);
            int prevShadows = UserSettings.Effective().Shadows;
            try
            {
                var mode = AntiAliasingRuntime.ActiveMode;
                AntiAliasingPass.ResetCounters();
                yield return WaitFrames(6, $"single-{AntiAliasingSettings.Slug(mode)}");

                var cam = StateView3D.ClassicCamera;
                var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                ComputeStats(tex, out float mean, out float std, out var rgb);
                string slug = AntiAliasingSettings.Slug(mode);
                if (_shotsDir != null)
                {
                    string file = Path.Combine(_shotsDir, $"{_tag}-{slug}-{Screen.width}x{Screen.height}.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    Log($"saved {file}");
                }
                Destroy(tex);

                Log($"single [{slug}]: mean={mean:F4} std={std:F4} rgb=({rgb.x:F3},{rgb.y:F3},{rgb.z:F3}) passFrames={AntiAliasingPass.FramesApplied} allowMSAA={cam?.allowMSAA} urpMsaa={urp?.msaaSampleCount}");

                if (mean < 0.03f || std < 0.005f) _failures.Add($"{slug}: black or flat frame (mean={mean:F4}, std={std:F4})");
                if (AntiAliasingSettings.UsesPostPass(mode) && AntiAliasingPass.FramesApplied <= 0)
                    _failures.Add($"{slug}: AntiAliasingPass did not execute");
                if (AntiAliasingSettings.MsaaSampleCount(mode) > 1)
                {
                    if (cam == null || !cam.allowMSAA) _failures.Add($"{slug}: ClassicCamera.allowMSAA is false");
                    if (urp == null || urp.msaaSampleCount != AntiAliasingSettings.MsaaSampleCount(mode))
                        _failures.Add($"{slug}: urp.msaaSampleCount={urp?.msaaSampleCount}, expected {AntiAliasingSettings.MsaaSampleCount(mode)}");
                }
            }
            finally
            {
                Host.HoldPause(this, false);
            }
        }

        private IEnumerator CheckAllModes()
        {
            Host.HoldPause(this, true);
            Texture2D? baseline = null;
            float baseMean = 0f;
            Vector3 baseRgb = Vector3.zero;

            try
            {
                foreach (var mode in AllModes)
                {
                    bool msaa = AntiAliasingSettings.MsaaSampleCount(mode) > 1;
                    if (msaa && !AntiAliasingSettings.MsaaSupported)
                    {
                        OptionsPanel.ApplyAntiAliasingForTest(mode);
                        if (AntiAliasingRuntime.ActiveMode != AntiAliasingMode.Smaa)
                            _failures.Add($"{mode}: expected SMAA fallback when MSAA unsupported, got {AntiAliasingRuntime.ActiveMode}");
                        Log($"[{AntiAliasingSettings.Slug(mode)}] skipped (MSAA depth resolve unsupported on {SystemInfo.graphicsDeviceType}; resolved to {AntiAliasingRuntime.ActiveMode})");
                        continue;
                    }
                    string slug = AntiAliasingSettings.Slug(mode);
                    Progress($"mode-{slug}");
                    OptionsPanel.ApplyAntiAliasingForTest(mode);
                    AntiAliasingPass.ResetCounters();

                    // Verify immediate switch has no black frame on the very first rendered frame.
                    yield return WaitFrames(1, $"mode-{slug}-first");
                    var first = ScreenCapture.CaptureScreenshotAsTexture();
                    ComputeStats(first, out float firstMean, out _, out _);
                    Destroy(first);
                    if (firstMean < 0.03f)
                        _failures.Add($"{slug}: black frame right after switching (firstMean={firstMean:F4})");

                    yield return WaitFrames(4, $"mode-{slug}-settle");
                    var shot = ScreenCapture.CaptureScreenshotAsTexture();
                    ComputeStats(shot, out float mean, out float std, out var rgb);

                    if (_shotsDir != null)
                    {
                        string file = Path.Combine(_shotsDir, $"{_tag}-{slug}-{Screen.width}x{Screen.height}.png");
                        File.WriteAllBytes(file, shot.EncodeToPNG());
                    }

                    var cam = StateView3D.ClassicCamera;
                    var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

                    if (mode == AntiAliasingMode.Off)
                    {
                        baseline = shot;
                        baseMean = mean;
                        baseRgb = rgb;
                        Log($"[off] mean={mean:F4} std={std:F4} rgb=({rgb.x:F3},{rgb.y:F3},{rgb.z:F3}) passFrames={AntiAliasingPass.FramesApplied} allowMSAA={cam?.allowMSAA} urpMsaa={urp?.msaaSampleCount}");
                        if (AntiAliasingPass.FramesApplied != 0) _failures.Add("off: AntiAliasingPass ran when Off");
                        if (cam != null && cam.allowMSAA) _failures.Add("off: allowMSAA was true");
                        continue;
                    }

                    Compare(baseline!, shot, out int changed3, out float mad, out float maxDiff);
                    Destroy(shot);
                    float dMean = mean - baseMean;
                    Vector3 dRgb = rgb - baseRgb;

                    Log(FormattableString.Invariant(
                        $"[{slug}] mean={mean:F4} (d={dMean:+0.0000;-0.0000}) std={std:F4} dRGB=({dRgb.x:+0.000;-0.000},{dRgb.y:+0.000;-0.000},{dRgb.z:+0.000;-0.000}) changed(>3)={changed3} mad={mad:F5} maxDiff={maxDiff:F3} passFrames={AntiAliasingPass.FramesApplied} allowMSAA={cam?.allowMSAA} urpMsaa={urp?.msaaSampleCount}"));

                    if (mean < 0.03f || std < 0.005f) _failures.Add($"{slug}: black or flat frame");
                    if (Math.Abs(dMean) > 0.02f) _failures.Add($"{slug}: brightness shifted by {dMean:+0.0000;-0.0000}");
                    if (changed3 < 300) _failures.Add($"{slug}: only {changed3} pixels changed vs off (AA may not have run)");

                    if (AntiAliasingSettings.UsesPostPass(mode))
                    {
                        if (AntiAliasingPass.FramesApplied <= 0 || AntiAliasingPass.LastAppliedMode != mode)
                            _failures.Add($"{slug}: AntiAliasingPass did not run (frames={AntiAliasingPass.FramesApplied}, last={AntiAliasingPass.LastAppliedMode})");
                    }
                    else
                    {
                        int wantSamples = AntiAliasingSettings.MsaaSampleCount(mode);
                        if (cam == null || !cam.allowMSAA) _failures.Add($"{slug}: allowMSAA is false");
                        if (urp == null || urp.msaaSampleCount != wantSamples) _failures.Add($"{slug}: urp.msaaSampleCount={urp?.msaaSampleCount}, expected {wantSamples}");
                    }
                }
            }
            finally
            {
                if (baseline != null) Destroy(baseline);
                OptionsPanel.ApplyAntiAliasingForTest(null);
                Host.HoldPause(this, false);
            }
        }

        private IEnumerator CheckMsaaPassCompatibility()
        {
            if (!AntiAliasingSettings.MsaaSupported)
            {
                Log($"msaa4 + ground shadows: skipped (MSAA gated off on {SystemInfo.graphicsDeviceType})");
                yield break;
            }
            Host.HoldPause(this, true);
            int prevShadows = UserSettings.Effective().Shadows;
            try
            {
                // Test MSAA 4x with Shadows Off (enables GroundShadowView reading activeDepthTexture)
                // and with Shadows High (real-time shadow maps + foliage).
                OptionsPanel.ApplyAntiAliasingForTest(AntiAliasingMode.Msaa4x);
                OptionsPanel.ApplyShadowsForRun((int)ShadowLevel.Off);
                GroundShadowView.ForceDisabled = false;
                GroundShadowView.ResetCounters();
                yield return WaitFrames(8, "msaa4-ground-shadows");

                var gsOnShot = ScreenCapture.CaptureScreenshotAsTexture();
                ComputeStats(gsOnShot, out float gsMean, out _, out _);
                long gsBoxes = GroundShadowView.BoxesDrawn;

                GroundShadowView.ForceDisabled = true;
                yield return WaitFrames(5, "msaa4-ground-shadows-off");
                var gsOffShot = ScreenCapture.CaptureScreenshotAsTexture();
                Compare(gsOffShot, gsOnShot, out int gsDiff, out float gsMad, out _);

                if (_shotsDir != null)
                {
                    File.WriteAllBytes(Path.Combine(_shotsDir, $"{_tag}-msaa4-groundshadow-on.png"), gsOnShot.EncodeToPNG());
                    File.WriteAllBytes(Path.Combine(_shotsDir, $"{_tag}-msaa4-groundshadow-off.png"), gsOffShot.EncodeToPNG());
                }
                Destroy(gsOnShot);
                Destroy(gsOffShot);

                Log($"msaa4 + ground shadows: boxes={gsBoxes} diffPixels={gsDiff} mad={gsMad:F5} mean={gsMean:F4}");
                if (gsBoxes > 0 && gsDiff < 100)
                    _failures.Add($"msaa4 + ground shadows: boxes={gsBoxes} but only {gsDiff} pixels changed (depth read broken under MSAA?)");
            }
            finally
            {
                GroundShadowView.ForceDisabled = false;
                OptionsPanel.ApplyShadowsForRun(prevShadows);
                OptionsPanel.ApplyAntiAliasingForTest(null);
                Host.HoldPause(this, false);
            }
        }

        private IEnumerator CheckUrpPostPath()
        {
            Host.HoldPause(this, true);
            var cam = StateView3D.ClassicCamera;
            if (cam == null) { Host.HoldPause(this, false); yield break; }
            var add = cam.GetUniversalAdditionalCameraData();
            bool origPost = add.renderPostProcessing;
            var origAa = add.antialiasing;
            var origMask = add.volumeLayerMask;

            try
            {
                // Baseline: renderPostProcessing = false, AA Off
                OptionsPanel.ApplyAntiAliasingForTest(AntiAliasingMode.Off);
                add.renderPostProcessing = false;
                add.antialiasing = AntialiasingMode.None;
                yield return WaitFrames(5, "urp-post-baseline");
                var baseShot = ScreenCapture.CaptureScreenshotAsTexture();
                ComputeStats(baseShot, out float baseMean, out _, out var baseRgb);

                // 1) renderPostProcessing = true, AA None, default volume untouched (SampleSceneProfile active!)
                add.renderPostProcessing = true;
                add.antialiasing = AntialiasingMode.None;
                yield return WaitFrames(5, "urp-post-default-vol");
                var defShot = ScreenCapture.CaptureScreenshotAsTexture();
                ComputeStats(defShot, out float defMean, out _, out var defRgb);
                Compare(baseShot, defShot, out int defDiff, out float defMad, out float defMax);
                Log(FormattableString.Invariant(
                    $"urp-post (default volume, AA None): changed(>3)={defDiff} mad={defMad:F5} maxDiff={defMax:F3} dMean={defMean - baseMean:+0.0000;-0.0000} dRGB=({defRgb.x - baseRgb.x:+0.000;-0.000},{defRgb.y - baseRgb.y:+0.000;-0.000},{defRgb.z - baseRgb.z:+0.000;-0.000})"));
                if (_shotsDir != null)
                    File.WriteAllBytes(Path.Combine(_shotsDir, $"{_tag}-urp-post-defaultvol.png"), defShot.EncodeToPNG());
                Destroy(defShot);

                // 2) renderPostProcessing = true, AA None, volumeLayerMask = 0 (tries to ignore scene Global Volume,
                //    but PC_RPAsset's own default VolumeProfile is still applied by URP!)
                add.volumeLayerMask = 0;
                yield return WaitFrames(5, "urp-post-nomask");
                var noMaskShot = ScreenCapture.CaptureScreenshotAsTexture();
                ComputeStats(noMaskShot, out float nmMean, out _, out var nmRgb);
                Compare(baseShot, noMaskShot, out int nmDiff, out float nmMad, out float nmMax);
                Log(FormattableString.Invariant(
                    $"urp-post (volumeLayerMask=0, AA None): changed(>3)={nmDiff} mad={nmMad:F5} maxDiff={nmMax:F3} dMean={nmMean - baseMean:+0.0000;-0.0000} dRGB=({nmRgb.x - baseRgb.x:+0.000;-0.000},{nmRgb.y - baseRgb.y:+0.000;-0.000},{nmRgb.z - baseRgb.z:+0.000;-0.000})"));
                Destroy(noMaskShot);
                Destroy(baseShot);
            }
            finally
            {
                add.renderPostProcessing = origPost;
                add.antialiasing = origAa;
                add.volumeLayerMask = origMask;
                OptionsPanel.ApplyAntiAliasingForTest(null);
                Host.HoldPause(this, false);
            }
        }

        // ---- Uncapped per-frame work cost measurement (RULES: main minus waits, render thread, GPU; mean & p95) -----

        private static ProfilerRecorder TryRecorder(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name); }
            catch (ArgumentException) { return default; }
        }

        private IEnumerator MeasureCost(int secondsPerMode)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Host.HoldPause(this, true);

            var mainRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var waitRec = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWaitRec = TryRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var targetFpsRec = TryRecorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            var renderRec = TryRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpuRec = TryRecorder(ProfilerCategory.Render, "GPU Frame Time");
            var timings = new FrameTiming[1];

            var phaseList = new List<(string Name, AntiAliasingMode Mode)>
            {
                ("off-1", AntiAliasingMode.Off),
                ("fxaa", AntiAliasingMode.Fxaa),
                ("smaa", AntiAliasingMode.Smaa),
            };
            if (AntiAliasingSettings.MsaaSupported)
            {
                phaseList.Add(("msaa2", AntiAliasingMode.Msaa2x));
                phaseList.Add(("msaa4", AntiAliasingMode.Msaa4x));
            }
            phaseList.Add(("off-2", AntiAliasingMode.Off));
            var phases = phaseList.ToArray();
            var lines = new List<string>();

            try
            {
                foreach (var p in phases)
                {
                    OptionsPanel.ApplyAntiAliasingForTest(p.Mode);
                    AntiAliasingPass.ResetCounters();
                    yield return Seconds(1.5, $"cost-{p.Name}-warm");
                    AntiAliasingPass.ResetCounters();

                    var gapMs = new List<double>(4096);
                    var mainWorkMs = new List<double>(4096);
                    var mainRawMs = new List<double>(4096);
                    var waitMs = new List<double>(4096);
                    var renderMs = new List<double>(4096);
                    var gpuMs = new List<double>(4096);

                    double end = Time.realtimeSinceStartupAsDouble + secondsPerMode;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gapMs.Add(Time.unscaledDeltaTime * 1000.0);

                        double m = mainRec.Valid && mainRec.Count > 0 && mainRec.LastValue > 0 ? mainRec.LastValue * 1e-6 : -1;
                        double wPresent = waitRec.Valid && waitRec.Count > 0 && waitRec.LastValue >= 0 ? waitRec.LastValue * 1e-6 : 0;
                        double wGfx = gfxWaitRec.Valid && gfxWaitRec.Count > 0 && gfxWaitRec.LastValue >= 0 ? gfxWaitRec.LastValue * 1e-6 : 0;
                        double wFps = targetFpsRec.Valid && targetFpsRec.Count > 0 && targetFpsRec.LastValue >= 0 ? targetFpsRec.LastValue * 1e-6 : 0;
                        double w = Math.Max(wPresent, wGfx) + wFps;
                        if (m > 0)
                        {
                            mainRawMs.Add(m);
                            waitMs.Add(w);
                            mainWorkMs.Add(Math.Max(0.0, m - w));
                        }

                        if (renderRec.Valid && renderRec.Count > 0 && renderRec.LastValue > 0)
                            renderMs.Add(renderRec.LastValue * 1e-6);

                        double g = gpuRec.Valid && gpuRec.Count > 0 && gpuRec.LastValue > 0 ? gpuRec.LastValue * 1e-6 : -1;
                        if (g <= 0)
                        {
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0)
                                g = timings[0].gpuFrameTime;
                        }
                        if (g > 0) gpuMs.Add(g);

                        Progress($"cost-{p.Name}");
                    }

                    string line = FormattableString.Invariant(
                        $"{p.Name} (mode={p.Mode}, passFrames={AntiAliasingPass.FramesApplied}, msaa={AntiAliasingRuntime.MsaaSamples}, frames={gapMs.Count}): mainWork {Stat(mainWorkMs)}, mainRaw {Stat(mainRawMs)}, wait {Stat(waitMs)}, render {Stat(renderMs)}, gpu {Stat(gpuMs)}, gap {Stat(gapMs)} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})");
                    lines.Add(line);
                    Debug.Log("ffx aa-cost: " + line);
                }
            }
            finally
            {
                if (mainRec.Valid) mainRec.Dispose();
                if (waitRec.Valid) waitRec.Dispose();
                if (gfxWaitRec.Valid) gfxWaitRec.Dispose();
                if (targetFpsRec.Valid) targetFpsRec.Dispose();
                if (renderRec.Valid) renderRec.Dispose();
                if (gpuRec.Valid) gpuRec.Dispose();
                OptionsPanel.ApplyAntiAliasingForTest(null);
                Host.HoldPause(this, false);
                Application.targetFrameRate = 60;
            }

            if (_shotsDir != null)
                File.WriteAllLines(Path.Combine(_shotsDir, "cost.txt"), lines);
        }

        private static string Stat(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            double mean = sum / values.Count;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.99))];
            return FormattableString.Invariant($"mean {mean:F3} ms / p95 {p95:F3} ms / p99 {p99:F3} ms (n={values.Count})");
        }

        private static void ComputeStats(Texture2D tex, out float meanLuma, out float stdLuma, out Vector3 meanRgb)
        {
            var pixels = tex.GetPixels32();
            double sum = 0, sumSq = 0, sr = 0, sg = 0, sb = 0;
            int n = pixels.Length;
            for (int i = 0; i < n; i++)
            {
                float r = pixels[i].r / 255f;
                float g = pixels[i].g / 255f;
                float b = pixels[i].b / 255f;
                float y = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                sum += y;
                sumSq += y * y;
                sr += r; sg += g; sb += b;
            }
            if (n == 0) { meanLuma = 0; stdLuma = 0; meanRgb = Vector3.zero; return; }
            double m = sum / n;
            meanLuma = (float)m;
            stdLuma = (float)Math.Sqrt(Math.Max(0.0, sumSq / n - m * m));
            meanRgb = new Vector3((float)(sr / n), (float)(sg / n), (float)(sb / n));
        }

        private static void Compare(Texture2D a, Texture2D b, out int changedOver3, out float mad, out float maxDiff)
        {
            changedOver3 = 0;
            mad = 0;
            maxDiff = 0;
            if (a.width != b.width || a.height != b.height) return;
            var pa = a.GetPixels32();
            var pb = b.GetPixels32();
            double sum = 0;
            int max = 0;
            for (int i = 0; i < pa.Length; i++)
            {
                int dr = Math.Abs(pa[i].r - pb[i].r);
                int dg = Math.Abs(pa[i].g - pb[i].g);
                int db = Math.Abs(pa[i].b - pb[i].b);
                int d = dr + dg + db;
                if (d > 3) changedOver3++;
                int m = Math.Max(dr, Math.Max(dg, db));
                if (m > max) max = m;
                sum += (dr + dg + db) / (3.0 * 255.0);
            }
            mad = pa.Length > 0 ? (float)(sum / pa.Length) : 0f;
            maxDiff = max / 255f;
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            OptionsPanel.ApplyAntiAliasingForTest(null);
            GameHost.Instance?.HoldPause(this, false);
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-aa: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.0f);
            Application.Quit(pass ? 0 : 1);
        }
    }
}
