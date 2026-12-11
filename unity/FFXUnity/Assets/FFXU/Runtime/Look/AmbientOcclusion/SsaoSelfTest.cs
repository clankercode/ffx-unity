// FFXU (lane B124, ssao-normals): diagnostic, picture, depth/normals probe, and cost self-test (--selftest-ssao).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.AmbientOcclusion
{
    /// <summary>
    /// Lane B124 self-test (<c>--selftest-ssao</c>):
    /// <list type="bullet">
    /// <item><c>--ssao-probe</c>: inspects URP's <see cref="ScreenSpaceAmbientOcclusion"/> settings and samples
    /// <c>_CameraDepthTexture</c>, <c>_CameraNormalsTexture</c>, <c>activeDepthTexture</c>, and
    /// <c>_ScreenSpaceOcclusionTexture</c> on the GPU.</item>
    /// <item><c>--ssao-shots=s7,w42,b7</c>: captures paired Remastered (SSAO on/off + 8x diff) and Classic stills in
    /// each room (<c>--ssao-raw-toggle</c> toggles the URP feature directly for before-state baselines).</item>
    /// <item><c>--ssao-source=depth|depthnormals</c>: overrides the shipped SSAO normal source for this run (lane B143
    /// before/after: <c>depth</c> is the old per-triangle normal rebuilt from depth).</item>
    /// <item><c>--ssao-cost=S</c> (<c>--ssao-cost-rooms=s7,w42</c>): uncapped frame-work cost (main work, render thread,
    /// GPU, gap; mean/p95/p99) and URP profiler markers for SSAO off/on/off/on.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class SsaoSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 15;
        private string _dir = "";
        private string _where = "starting";
        private double _progress;
        private bool _finish;
        private ProbePass? _probePass;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-ssao"))
                new GameObject("FFXU SSAO self-test").AddComponent<SsaoSelfTest>();
        }

        private void Start()
        {
            string dir = GameSettings.Arg("ssao-out") ?? "ssao-selftest";
            _dir = Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir));
            Directory.CreateDirectory(_dir);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void OnDestroy()
        {
            DetachProbe();
            GameHost.Instance?.HoldPause(this, false);
        }

        private static void Log(string line) => Debug.Log("ffx ssao-test: " + line);
        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 120;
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

        private IEnumerator WaitFrames(int count, string where)
        {
            for (int i = 0; i < count; i++) { Progress(where); yield return null; }
        }

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private IEnumerator WaitBoot(double limitSeconds = 60)
        {
            double end = Time.realtimeSinceStartupAsDouble + limitSeconds;
            while (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null)
            {
                if (Time.realtimeSinceStartupAsDouble > end) yield break;
                Progress("waiting for boot");
                yield return null;
            }
        }

        private IEnumerator WaitRoomSettled(double maxSeconds)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            double end = start + maxSeconds;
            double readySince = -1;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                Progress("waiting for room settle");
                var host = GameHost.Instance;
                var world = StateView3D.Instance;
                var s = host?.View.Current;
                bool mapReady = s != null && world != null
                    && !s.World.MapChange && !s.World.SceneLoading
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                    && world.MapLevel == s.World.Level
                    && world.ModelsPending == 0;
                bool ctrlOk = s != null && (s.World.PlayerControl || (Time.realtimeSinceStartupAsDouble - start > 4.0));
                if (mapReady && ctrlOk)
                {
                    if (readySince < 0) readySince = Time.realtimeSinceStartupAsDouble;
                    if (Time.realtimeSinceStartupAsDouble - readySince >= 0.5) yield break;
                }
                else readySince = -1;
                yield return null;
            }
        }

        private IEnumerator LoadDevSave(int save, double waitSeconds = 8.0)
        {
            var game = Host.Game;
            if (game == null) yield break;
            string prevLevel = Host.View.Current?.World.Level ?? "";
            long prevUpdates = Host.View.Decoded;
            Progress($"loading devsave {save}");
            if (!game.RequestDevSave(save))
            {
                Log($"devsave {save} refused: {game.LastError}");
                yield break;
            }
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < 2.5)
            {
                Progress($"starting devsave {save}");
                var s = Host.View.Current;
                if (s != null && (s.World.MapChange || s.World.SceneLoading || s.World.Level != prevLevel || Host.View.Decoded > prevUpdates + 4))
                    break;
                yield return null;
            }
            yield return WaitRoomSettled(waitSeconds);
        }

        private IEnumerator WarpTo(int map, int entrance = 0, double waitSeconds = 8.0)
        {
            var game = Host.Game;
            if (game == null) yield break;
            Progress($"warping to map {map}");
            if (!game.RequestMapJump(map, entrance))
            {
                Log($"warp map {map} refused: {game.LastError}");
                yield break;
            }
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < 4.0)
            {
                Progress($"entering map {map}");
                var s = Host.View.Current;
                if (s != null && (s.World.Map == map || s.World.MapChange || s.World.SceneLoading)) break;
                yield return null;
            }
            yield return WaitRoomSettled(waitSeconds);
        }

        private IEnumerator EnterBattle(int field, int group, int formation)
        {
            var game = Host.Game;
            if (game == null) yield break;
            Progress($"requesting battle {field},{group},{formation}");
            if (!game.RequestBattle(field, group, formation))
            {
                Log($"battle {field},{group},{formation} refused: {game.LastError}");
                yield break;
            }
            double end = Time.realtimeSinceStartupAsDouble + 18.0;
            double readySince = -1;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                Progress("waiting for battle");
                var s = Host.View.Current;
                var w = StateView3D.Instance;
                bool ok = s != null && w != null && s.World.Battle && !s.World.SceneLoading && !s.World.MapChange && w.ModelsPending == 0;
                if (ok)
                {
                    if (readySince < 0) readySince = Time.realtimeSinceStartupAsDouble;
                    if (Time.realtimeSinceStartupAsDouble - readySince >= 4.5) yield break;
                }
                else readySince = -1;
                yield return null;
            }
        }

        private IEnumerator LoadSpec(string spec)
        {
            spec = spec.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(spec)) yield break;
            if (spec.StartsWith("b", StringComparison.Ordinal))
            {
                string body = spec.Substring(1);
                int field = 3, group = 0, formation = 0;
                int colon = body.IndexOf(':');
                if (colon >= 0)
                {
                    var parts = body.Substring(colon + 1).Split('-');
                    if (parts.Length == 3)
                    {
                        int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out field);
                        int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out group);
                        int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out formation);
                    }
                    body = body.Substring(0, colon);
                }
                int save = int.TryParse(body, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sv) ? sv : 7;
                yield return LoadDevSave(save);
                yield return EnterBattle(field, group, formation);
                yield break;
            }
            int wIdx = spec.IndexOf('w');
            if (spec.StartsWith("s", StringComparison.Ordinal) && wIdx > 0)
            {
                int save = int.Parse(spec.Substring(1, wIdx - 1), CultureInfo.InvariantCulture);
                int map = int.Parse(spec.Substring(wIdx + 1), CultureInfo.InvariantCulture);
                yield return LoadDevSave(save);
                yield return WarpTo(map);
                yield break;
            }
            if (spec.StartsWith("s", StringComparison.Ordinal))
            {
                int save = int.Parse(spec.Substring(1), CultureInfo.InvariantCulture);
                yield return LoadDevSave(save);
                yield break;
            }
            if (spec.StartsWith("w", StringComparison.Ordinal))
            {
                int map = int.Parse(spec.Substring(1), CultureInfo.InvariantCulture);
                yield return LoadDevSave(7);
                yield return WarpTo(map);
                yield break;
            }
        }

        private static ScreenSpaceAmbientOcclusion? FindSsao()
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset asset) return null;
            foreach (var data in asset.rendererDataList)
            {
                if (data == null) continue;
                foreach (var f in data.rendererFeatures)
                    if (f is ScreenSpaceAmbientOcclusion ssao) return ssao;
            }
            return null;
        }

        private static string DescribeSsao(ScreenSpaceAmbientOcclusion? ssao)
        {
            if (ssao == null) return "SSAO feature: NOT FOUND";
            var sb = new StringBuilder();
            sb.Append("SSAO feature: active=").Append(ssao.isActive);
            var settingsField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Settings", BindingFlags.NonPublic | BindingFlags.Instance);
            var settings = settingsField?.GetValue(ssao);
            if (settings != null)
            {
                var t = settings.GetType();
                foreach (string name in new[] { "Source", "AfterOpaque", "AOMethod", "Downsample", "NormalSamples", "Intensity", "DirectLightingStrength", "Radius", "Samples", "BlurQuality", "Falloff" })
                {
                    var f = t.GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                    if (f != null) sb.Append(' ').Append(name).Append('=').Append(f.GetValue(settings));
                }
            }
            return sb.ToString();
        }

        private IEnumerator Run()
        {
            yield return WaitBoot();
            if (GameHost.Instance == null || !GameHost.Instance.Started)
            {
                Finish(false, "game did not boot");
                yield break;
            }
            yield return WaitRoomSettled(10.0);

            var ssao = FindSsao();
            ApplySourceArg(ssao, Log);
            Log(DescribeSsao(ssao));

            bool rawToggle = GameSettings.Flag("ssao-raw-toggle");
            bool doProbe = GameSettings.Flag("ssao-probe");
            string? shotsArg = GameSettings.Arg("ssao-shots");
            int costSeconds = GameSettings.Int("ssao-cost", 0);
            string tag = GameSettings.Arg("ssao-tag") ?? "run";

            if (doProbe)
            {
                yield return RunProbe(ssao, "initial");
            }

            if (!string.IsNullOrEmpty(shotsArg))
            {
                string[] specs = shotsArg!.Split(',', StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < specs.Length; i++)
                {
                    string spec = specs[i].Trim();
                    yield return LoadSpec(spec);
                    string level = StateView3D.Instance?.MapLevel ?? "unknown";
                    string room = Path.GetFileName(level.TrimEnd('/'));
                    if (string.IsNullOrEmpty(room)) room = "room";
                    if (Host.View.Current?.World.Battle == true) room += "_battle";
                    Log($"room [{spec}] -> {level} ({room})");

                    Host.HoldPause(this, true);
                    yield return WaitFrames(6, $"settle-{spec}");

                    if (doProbe && ssao != null)
                    {
                        if (rawToggle) ssao.SetActive(true);
                        yield return WaitFrames(3, $"probe-{spec}");
                        yield return RunProbe(ssao, $"{spec}_{room}");
                    }

                    // Remastered: SSAO On vs Off
                    if (!LiveLook.Pinned) LiveLook.Set(false, "ssao-selftest");
                    yield return WaitFrames(4, $"rem-settle-{spec}");

                    Texture2D? remOn = null, remOff = null;
                    if (ssao != null)
                    {
                        if (rawToggle) ssao.SetActive(true);
                        else AmbientOcclusionRuntime.SetOverride(true);
                        yield return WaitFrames(4, $"rem-on-{spec}");
                        if (!ssao.isActive)
                        {
                            Finish(false, $"SSAO feature stayed inactive in Remastered at {spec}");
                            yield break;
                        }
                        yield return Capture($"{tag}_{spec}_{room}_remastered_ssao_on.png", t => remOn = t);

                        if (rawToggle) ssao.SetActive(false);
                        else AmbientOcclusionRuntime.SetOverride(false);
                        yield return WaitFrames(4, $"rem-off-{spec}");
                        if (ssao.isActive)
                        {
                            Finish(false, $"SSAO feature stayed active when toggled off at {spec}");
                            yield break;
                        }
                        yield return Capture($"{tag}_{spec}_{room}_remastered_ssao_off.png", t => remOff = t);

                        if (rawToggle) ssao.SetActive(true);
                        else AmbientOcclusionRuntime.SetOverride(null);
                    }
                    else
                    {
                        yield return WaitFrames(4, $"rem-cur-{spec}");
                        yield return Capture($"{tag}_{spec}_{room}_remastered.png", t => remOn = t);
                    }

                    if (remOn != null && remOff != null)
                    {
                        LogDiff($"remastered {spec} ({room}) on-vs-off", remOn, remOff,
                            Path.Combine(_dir, $"{tag}_{spec}_{room}_remastered_diff8x.png"));
                    }
                    if (GameSettings.Flag("ssao-tune") && ssao != null && remOff != null)
                    {
                        yield return RunTuneGrid(ssao, $"{tag}_{spec}_{room}", remOff);
                    }
                    if (remOn != null) Destroy(remOn);
                    if (remOff != null) Destroy(remOff);

                    // Classic
                    if (!LiveLook.Pinned)
                    {
                        LiveLook.Set(true, "ssao-selftest");
                        yield return WaitFrames(4, $"cls-settle-{spec}");
                        if (rawToggle && ssao != null)
                        {
                            Texture2D? clsOn = null, clsOff = null;
                            ssao.SetActive(true);
                            yield return WaitFrames(4, $"cls-on-{spec}");
                            yield return Capture($"{tag}_{spec}_{room}_classic_ssao_on.png", t => clsOn = t);

                            ssao.SetActive(false);
                            yield return WaitFrames(4, $"cls-off-{spec}");
                            yield return Capture($"{tag}_{spec}_{room}_classic_ssao_off.png", t => clsOff = t);

                            ssao.SetActive(true);
                            if (clsOn != null && clsOff != null)
                                LogDiff($"classic {spec} ({room}) on-vs-off", clsOn, clsOff, null);
                            if (clsOn != null) Destroy(clsOn);
                            if (clsOff != null) Destroy(clsOff);
                        }
                        else
                        {
                            Texture2D? cls = null;
                            yield return WaitFrames(4, $"cls-{spec}");
                            if (ssao != null && ssao.isActive)
                            {
                                Finish(false, $"Classic look left SSAO feature active at {spec}");
                                yield break;
                            }
                            yield return Capture($"{tag}_{spec}_{room}_classic.png", t => cls = t);
                            if (cls != null) Destroy(cls);
                        }
                        LiveLook.Set(false, "ssao-selftest");
                    }

                    Host.HoldPause(this, false);
                    yield return WaitFrames(2, $"resume-{spec}");
                }
            }

            if (costSeconds > 0 && ssao != null)
            {
                string costRoomsArg = GameSettings.Arg("ssao-cost-rooms") ?? "s7";
                string[] specs = costRoomsArg.Split(',', StringSplitOptions.RemoveEmptyEntries);
                var allLines = new List<string>();
                for (int i = 0; i < specs.Length; i++)
                {
                    string spec = specs[i].Trim();
                    yield return LoadSpec(spec);
                    string level = StateView3D.Instance?.MapLevel ?? "unknown";
                    string room = Path.GetFileName(level.TrimEnd('/'));
                    if (string.IsNullOrEmpty(room)) room = "room";
                    if (!LiveLook.Pinned) LiveLook.Set(false, "ssao-selftest-cost");
                    Host.HoldPause(this, true);
                    yield return WaitFrames(6, $"cost-settle-{spec}");
                    yield return MeasureCost(ssao, $"{spec}_{room}", costSeconds, allLines);
                    Host.HoldPause(this, false);
                }
                File.WriteAllLines(Path.Combine(_dir, $"{tag}_cost.txt"), allLines);
            }

            Finish(true, "ssao self-test complete");
        }

        /// <summary>
        /// <c>--ssao-source=depth</c> puts back the pre-B143 normals (rebuilt from depth, one per triangle) for this
        /// run, for before/after shots and cost (also read by the model-detail self-test); no argument, no change.
        /// </summary>
        internal static void ApplySourceArg(ScreenSpaceAmbientOcclusion? ssao, Action<string> log)
        {
            string? arg = GameSettings.Arg("ssao-source");
            if (string.IsNullOrEmpty(arg)) return;
            var s = TuneSettings(ssao, out string? why);
            if (s == null) { log($"--ssao-source skipped: {why}"); return; }
            bool depth = string.Equals(arg, "depth", StringComparison.OrdinalIgnoreCase);
            SetField(s, "Source", depth ? 0 : 1);
            log($"--ssao-source: {(depth ? "Depth" : "DepthNormals")}");
        }

        private static void SetField(object target, string name, object value)
        {
            var f = target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            if (f != null) f.SetValue(target, f.FieldType.IsEnum ? Enum.ToObject(f.FieldType, value) : value);
        }

        /// <summary>The tune grid's fields on URP's SSAO settings (internal to URP, so reached by reflection only).</summary>
        internal static readonly string[] TuneFields = { "Intensity", "Radius", "Falloff", "Downsample", "BlurQuality" };

        /// <summary>
        /// URP's private SSAO settings object, or null with the reason (lane B130). The settings are internal to URP:
        /// an IL2CPP build keeps them through <c>Assets/link.xml</c>, and if a URP update renames them the grid says
        /// "tune grid skipped" instead of quietly measuring nothing.
        /// </summary>
        internal static object? TuneSettings(ScreenSpaceAmbientOcclusion? ssao, out string? why)
        {
            why = null;
            if (ssao == null) { why = "no SSAO feature"; return null; }
            var sf = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Settings", BindingFlags.NonPublic | BindingFlags.Instance);
            if (sf == null) { why = "no m_Settings"; return null; }
            var s = sf.GetValue(ssao);
            if (s == null) { why = "m_Settings is null"; return null; }
            var missing = new List<string>();
            foreach (var name in TuneFields)
                if (s.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance) == null) missing.Add(name);
            if (missing.Count > 0) { why = "no " + string.Join(", ", missing); return null; }
            return s;
        }

        private IEnumerator RunTuneGrid(ScreenSpaceAmbientOcclusion ssao, string prefix, Texture2D offTex)
        {
            var s = TuneSettings(ssao, out string? why);
            if (s == null)
            {
                Log($"tune grid skipped: {why} (URP's private SSAO settings; IL2CPP keeps them through Assets/link.xml)");
                yield break;
            }
            var presets = new (string Name, float Intensity, float Radius, float Falloff, bool Downsample, int BlurQuality)[]
            {
                ("subtle_r3_i05", 0.50f, 3.0f, 550f, false, 0),
                ("med_r4_i065", 0.65f, 4.0f, 550f, false, 0),
                ("strong_r5_i085", 0.85f, 5.0f, 550f, false, 0),
                ("low_ds_gauss_r4_i065", 0.65f, 4.0f, 550f, true, 1),
                ("low_ds_bilat_r4_i065", 0.65f, 4.0f, 550f, true, 0),
            };
            bool wasActive = ssao.isActive;
            ssao.SetActive(true);
            for (int i = 0; i < presets.Length; i++)
            {
                var p = presets[i];
                SetField(s, "Intensity", p.Intensity);
                SetField(s, "Radius", p.Radius);
                SetField(s, "Falloff", p.Falloff);
                SetField(s, "Downsample", p.Downsample);
                SetField(s, "BlurQuality", p.BlurQuality);
                yield return WaitFrames(4, $"tune-{p.Name}");
                Texture2D? tex = null;
                yield return Capture($"{prefix}_tune_{p.Name}.png", t => tex = t);
                if (tex != null)
                {
                    LogDiff($"tune {prefix} {p.Name} vs off", tex, offTex, Path.Combine(_dir, $"{prefix}_tune_{p.Name}_diff8x.png"));
                    Destroy(tex);
                }
            }
            // Restore default preset
            SetField(s, "Intensity", 0.65f);
            SetField(s, "Radius", 4.0f);
            SetField(s, "Falloff", 550f);
            SetField(s, "Downsample", false);
            SetField(s, "BlurQuality", 0);
            ssao.SetActive(wasActive);
        }

        private IEnumerator Capture(string filename, Action<Texture2D> onCaptured)
        {
            yield return new WaitForEndOfFrame();
            var raw = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(raw.width, raw.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(raw.GetPixels32());
            rgb.Apply(false, false);
            Destroy(raw);
            File.WriteAllBytes(Path.Combine(_dir, filename), rgb.EncodeToPNG());
            onCaptured(rgb);
        }

        private static void LogDiff(string label, Texture2D a, Texture2D b, string? diffPngPath)
        {
            var pa = a.GetPixels32();
            var pb = b.GetPixels32();
            int n = Math.Min(pa.Length, pb.Length);
            double sum = 0;
            int maxD = 0, changed1 = 0, changed4 = 0, darker = 0, brighter = 0;
            Color32[]? diffPx = diffPngPath != null ? new Color32[n] : null;
            for (int i = 0; i < n; i++)
            {
                int dr = pa[i].r - pb[i].r;
                int dg = pa[i].g - pb[i].g;
                int db = pa[i].b - pb[i].b;
                int ad = (Math.Abs(dr) + Math.Abs(dg) + Math.Abs(db));
                int md = Math.Max(Math.Abs(dr), Math.Max(Math.Abs(dg), Math.Abs(db)));
                sum += ad / 3.0;
                if (md > maxD) maxD = md;
                if (md > 1) changed1++;
                if (md >= 4) changed4++;
                int lumDiff = (dr + dg + db);
                if (lumDiff <= -6) darker++;
                else if (lumDiff >= 6) brighter++;
                if (diffPx != null)
                {
                    byte r = (byte)Math.Min(255, Math.Abs(dr) * 8);
                    byte g = (byte)Math.Min(255, Math.Abs(dg) * 8);
                    byte bl = (byte)Math.Min(255, Math.Abs(db) * 8);
                    diffPx[i] = new Color32(r, g, bl, 255);
                }
            }
            Log(FormattableString.Invariant(
                $"diff [{label}]: meanRgb={sum / Math.Max(1, n):F4} maxRgb={maxD} changed(>1)={changed1 * 100.0 / Math.Max(1, n):F3}% changed(>=4)={changed4 * 100.0 / Math.Max(1, n):F3}% darker={darker} brighter={brighter}"));
            if (diffPngPath != null && diffPx != null)
            {
                var dt = new Texture2D(a.width, a.height, TextureFormat.RGB24, false);
                dt.SetPixels32(diffPx);
                dt.Apply(false, false);
                File.WriteAllBytes(diffPngPath, dt.EncodeToPNG());
                Destroy(dt);
            }
        }

        // ---- GPU buffer probe (cameraDepthTexture, cameraNormalsTexture, activeDepthTexture, ssaoTexture) ----

        private void AttachProbe()
        {
            if (_probePass != null) return;
            _probePass = new ProbePass();
            RenderPipelineManager.beginCameraRendering += OnBeginCameraProbe;
        }

        private void DetachProbe()
        {
            if (_probePass == null) return;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraProbe;
            _probePass.Dispose();
            _probePass = null;
        }

        private void OnBeginCameraProbe(ScriptableRenderContext ctx, Camera cam)
        {
            if (_probePass != null && _probePass.Armed && cam == StateView3D.ClassicCamera)
                cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(_probePass);
        }

        private IEnumerator RunProbe(ScreenSpaceAmbientOcclusion? ssao, string label)
        {
            AttachProbe();
            _probePass!.Arm();
            for (int f = 0; f < 10 && !_probePass.Captured; f++)
            {
                Progress($"probe-{label}");
                yield return null;
            }
            yield return new WaitForEndOfFrame();
            string summary = _probePass.Summarize();
            Log($"probe [{label}] ({DescribeSsao(ssao)}): {summary}");
        }

        private sealed class ProbePass : ScriptableRenderPass
        {
            private const int W = 128, H = 72;
            private RenderTexture? _camDepthRt, _camNormRt, _actDepthRt, _ssaoRt;
            public bool Armed { get; private set; }
            public bool Captured { get; private set; }
            private bool _hasCamDepth, _hasCamNorm, _hasActDepth, _hasSsao;

            public ProbePass()
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                requiresIntermediateTexture = true;
                _camDepthRt = MakeRt("ProbeCamDepth");
                _camNormRt = MakeRt("ProbeCamNorm");
                _actDepthRt = MakeRt("ProbeActDepth");
                _ssaoRt = MakeRt("ProbeSsao");
            }

            private static RenderTexture MakeRt(string name)
            {
                var rt = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBFloat) { name = name, filterMode = FilterMode.Point };
                rt.Create();
                return rt;
            }

            public void Arm()
            {
                Armed = true;
                Captured = false;
                _hasCamDepth = _hasCamNorm = _hasActDepth = _hasSsao = false;
            }

            public void Dispose()
            {
                if (_camDepthRt != null) _camDepthRt.Release();
                if (_camNormRt != null) _camNormRt.Release();
                if (_actDepthRt != null) _actDepthRt.Release();
                if (_ssaoRt != null) _ssaoRt.Release();
                _camDepthRt = _camNormRt = _actDepthRt = _ssaoRt = null;
            }

            private sealed class Data
            {
                public ProbePass Owner = null!;
                public TextureHandle CamDepth, CamNorm, ActDepth, Ssao;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                if (!Armed) return;
                Armed = false;
                var res = frameData.Get<UniversalResourceData>();
                using var builder = graph.AddUnsafePass<Data>("FFXU SSAO Probe", out var d);
                d.Owner = this;
                d.CamDepth = res.cameraDepthTexture;
                d.CamNorm = res.cameraNormalsTexture;
                d.ActDepth = res.activeDepthTexture;
                d.Ssao = res.ssaoTexture;
                if (d.CamDepth.IsValid()) { _hasCamDepth = true; builder.UseTexture(d.CamDepth, AccessFlags.Read); }
                if (d.CamNorm.IsValid()) { _hasCamNorm = true; builder.UseTexture(d.CamNorm, AccessFlags.Read); }
                if (d.ActDepth.IsValid()) { _hasActDepth = true; builder.UseTexture(d.ActDepth, AccessFlags.Read); }
                if (d.Ssao.IsValid()) { _hasSsao = true; builder.UseTexture(d.Ssao, AccessFlags.Read); }
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data p, UnsafeGraphContext ctx) =>
                {
                    var cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                    BlitOne(cmd, p.CamDepth, p.Owner._camDepthRt);
                    BlitOne(cmd, p.CamNorm, p.Owner._camNormRt);
                    BlitOne(cmd, p.ActDepth, p.Owner._actDepthRt);
                    BlitOne(cmd, p.Ssao, p.Owner._ssaoRt);
                    p.Owner.Captured = true;
                });
            }

            private static void BlitOne(CommandBuffer cmd, TextureHandle src, RenderTexture? dst)
            {
                if (!src.IsValid() || dst == null) return;
                RTHandle h = src;
                if (h == null || h.rt == null) return;
                CoreUtils.SetRenderTarget(cmd, dst, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
                Blitter.BlitTexture(cmd, h, new Vector4(1, 1, 0, 0), 0, false);
            }

            public string Summarize()
            {
                if (!Captured) return "not captured";
                var sb = new StringBuilder();
                sb.Append("camDepth=").Append(_hasCamDepth ? ReadDepth(_camDepthRt!) : "invalid");
                sb.Append(" | camNorm=").Append(_hasCamNorm ? ReadNorm(_camNormRt!) : "invalid");
                sb.Append(" | actDepth=").Append(_hasActDepth ? ReadDepth(_actDepthRt!) : "invalid");
                sb.Append(" | ssaoTex=").Append(_hasSsao ? ReadSsao(_ssaoRt!) : "invalid");
                return sb.ToString();
            }

            private static Color[] ReadBack(RenderTexture rt)
            {
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                tex.Apply(false, false);
                var px = tex.GetPixels();
                RenderTexture.active = prev;
                Destroy(tex);
                return px;
            }

            private static string ReadDepth(RenderTexture rt)
            {
                var px = ReadBack(rt);
                int nonSky = 0;
                float minD = 1f, maxD = 0f;
                for (int i = 0; i < px.Length; i++)
                {
                    float d = px[i].r;
                    if (d < minD) minD = d;
                    if (d > maxD) maxD = d;
                    if (d > 1e-5f && d < 1f - 1e-5f) nonSky++;
                }
                return FormattableString.Invariant($"{nonSky}/{px.Length} ({nonSky * 100.0 / px.Length:F1}%, range {minD:F4}..{maxD:F4})");
            }

            private static string ReadNorm(RenderTexture rt)
            {
                var px = ReadBack(rt);
                int nonZero = 0;
                for (int i = 0; i < px.Length; i++)
                {
                    if (Mathf.Abs(px[i].r) + Mathf.Abs(px[i].g) + Mathf.Abs(px[i].b) > 1e-4f) nonZero++;
                }
                return FormattableString.Invariant($"{nonZero}/{px.Length} ({nonZero * 100.0 / px.Length:F1}%)");
            }

            private static string ReadSsao(RenderTexture rt)
            {
                var px = ReadBack(rt);
                int occluded = 0;
                double sum = 0;
                float minV = 1f;
                for (int i = 0; i < px.Length; i++)
                {
                    float v = px[i].r;
                    sum += v;
                    if (v < minV) minV = v;
                    if (v < 0.995f) occluded++;
                }
                return FormattableString.Invariant($"occluded={occluded}/{px.Length} ({occluded * 100.0 / px.Length:F1}%, min={minV:F3}, mean={sum / px.Length:F4})");
            }
        }

        // ---- Uncapped frame-work cost benchmark ----

        private static ProfilerRecorder StartRec(ProfilerCategory cat, string name)
        {
            try { return ProfilerRecorder.StartNew(cat, name); }
            catch (ArgumentException) { return default; }
        }

        private static double RecMs(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private static string Stat(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            var s = new double[values.Count];
            values.CopyTo(s);
            Array.Sort(s);
            double sum = 0;
            for (int i = 0; i < s.Length; i++) sum += s[i];
            double mean = sum / s.Length;
            double p95 = s[Math.Min(s.Length - 1, (int)Math.Ceiling(0.95 * s.Length) - 1)];
            double p99 = s[Math.Min(s.Length - 1, (int)Math.Ceiling(0.99 * s.Length) - 1)];
            return FormattableString.Invariant($"mean {mean:F3} / p95 {p95:F3} / p99 {p99:F3} ms");
        }

        private IEnumerator MeasureCost(ScreenSpaceAmbientOcclusion ssao, string roomTag, int seconds, List<string> allLines)
        {
            int wasCap = Application.targetFrameRate, wasVsync = QualitySettings.vSyncCount;
            bool wasActive = ssao.isActive;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            var main = StartRec(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var present = StartRec(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWait = StartRec(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var fpsWait = StartRec(ProfilerCategory.Internal, "WaitForTargetFPS");
            var render = StartRec(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpu = StartRec(ProfilerCategory.Render, "GPU Frame Time");
            var recSsao = StartRec(ProfilerCategory.Render, "SSAO");
            var recBlitSsao = StartRec(ProfilerCategory.Render, "Blit SSAO");
            var recDepthNorm = StartRec(ProfilerCategory.Render, "DrawDepthNormalPrepass");
            var recCopyDepth = StartRec(ProfilerCategory.Render, "CopyDepth");
            var timings = new FrameTiming[1];

            var phases = new (string Name, bool Active)[]
            {
                ("off_1", false),
                ("on_1", true),
                ("off_2", false),
                ("on_2", true),
            };

            try
            {
                for (int p = 0; p < phases.Length; p++)
                {
                    var phase = phases[p];
                    if (GameSettings.Flag("ssao-raw-toggle")) ssao.SetActive(phase.Active);
                    else AmbientOcclusionRuntime.SetOverride(phase.Active);
                    yield return Seconds(1.5, $"cost-{roomTag}-{phase.Name}-warm");

                    var work = new List<double>(8192);
                    var renderMs = new List<double>(8192);
                    var gpuMs = new List<double>(8192);
                    var gap = new List<double>(8192);
                    var mSsao = new List<double>(8192);
                    var mBlitSsao = new List<double>(8192);
                    var mDepthNorm = new List<double>(8192);
                    var mCopyDepth = new List<double>(8192);

                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = RecMs(main);
                        double waits = Math.Max(Math.Max(RecMs(present), 0), Math.Max(RecMs(gfxWait), 0)) + Math.Max(RecMs(fpsWait), 0);
                        if (m > 0) work.Add(Math.Max(0, m - waits));
                        double rt = RecMs(render);
                        if (rt > 0) renderMs.Add(rt);
                        double g = RecMs(gpu);
                        if (g <= 0)
                        {
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0) g = timings[0].gpuFrameTime;
                        }
                        if (g > 0) gpuMs.Add(g);
                        double v;
                        if ((v = RecMs(recSsao)) > 0) mSsao.Add(v);
                        if ((v = RecMs(recBlitSsao)) > 0) mBlitSsao.Add(v);
                        if ((v = RecMs(recDepthNorm)) > 0) mDepthNorm.Add(v);
                        if ((v = RecMs(recCopyDepth)) > 0) mCopyDepth.Add(v);
                        Progress($"cost-{roomTag}-{phase.Name}");
                    }

                    string line = FormattableString.Invariant(
                        $"{roomTag} {phase.Name} (active={phase.Active}, frames={gap.Count}): mainWork {Stat(work)}; render {Stat(renderMs)}; gpu {Stat(gpuMs)}; gap {Stat(gap)} | markers SSAO={Stat(mSsao)} BlitSSAO={Stat(mBlitSsao)} DepthNorm={Stat(mDepthNorm)} CopyDepth={Stat(mCopyDepth)} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})");
                    allLines.Add(line);
                    Log("cost: " + line);
                }
            }
            finally
            {
                main.Dispose(); present.Dispose(); gfxWait.Dispose(); fpsWait.Dispose();
                render.Dispose(); gpu.Dispose();
                recSsao.Dispose(); recBlitSsao.Dispose(); recDepthNorm.Dispose(); recCopyDepth.Dispose();
                if (GameSettings.Flag("ssao-raw-toggle")) ssao.SetActive(wasActive);
                else AmbientOcclusionRuntime.SetOverride(null);
                QualitySettings.vSyncCount = wasVsync;
                Application.targetFrameRate = wasCap;
            }
        }

        private void Finish(bool pass, string reason)
        {
            if (_finish) return;
            _finish = true;
            DetachProbe();
            GameHost.Instance?.HoldPause(this, false);
            Debug.Log($"FFXU ssao self-test: {(pass ? "PASS" : "FAIL")} ({reason})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
