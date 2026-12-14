// FFXU (lane B282, subtitle-scale): live picture matrix, layout assertions and steady-state cost check.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-subtitle-scale=field|battle|movie|settings|cost</c>: captures live subtitle pictures across
    /// Subtitle size (50%, 100%, 200%) × Interface scale (100%, 162%) × Classic/Remastered looks (and optional band),
    /// verifies SafeArea containment and clearance of <c>#battle-party</c> and <c>SkipFmvButton</c>, and measures
    /// steady-state frame work and GC allocation.
    /// </summary>
    internal sealed class SubtitleScaleSelfTest : MonoBehaviour
    {
        private string _mode = "";
        private string _shotsDir = "";
        private string _tag = "";
        private int[]? _battle;
        private readonly List<float> _subScales = new();
        private readonly List<float> _uiScales = new();
        private readonly List<bool> _looks = new();
        private bool _skipMovieFirst;
        private bool _wantSpeaker;
        private bool _withBand;
        private bool _revealSkipFmv;
        private double _nextTap;
        private string? _testLine;
        private int _costSeconds = 8;
        private bool _done;
        private readonly List<string> _layoutFailures = new();
        private readonly SelfTestProgress _stall = new("SubtitleScale");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-subtitle-scale") is { Length: > 0 })
                new GameObject("Subtitle scale self-test").AddComponent<SubtitleScaleSelfTest>();
        }

        private void Start()
        {
            _mode = (GameSettings.Arg("selftest-subtitle-scale") ?? "").Trim().ToLowerInvariant();
            string shotsArg = GameSettings.Arg("subtitle-shots") ?? "subtitle-scale-shots";
            _shotsDir = Path.GetFullPath(Path.IsPathRooted(shotsArg) ? shotsArg : Path.Combine(Paths.Data, shotsArg));
            Directory.CreateDirectory(_shotsDir);
            _tag = GameSettings.Arg("subtitle-tag") ?? _mode;
            _skipMovieFirst = GameSettings.Flag("subtitle-skip-movie");
            _wantSpeaker = GameSettings.Flag("subtitle-want-speaker");
            _withBand = GameSettings.Flag("subtitle-with-band");
            _revealSkipFmv = GameSettings.Flag("subtitle-reveal-skip");
            _testLine = GameSettings.Arg("subtitle-test-line");
            _costSeconds = Math.Clamp(GameSettings.Int("subtitle-cost-seconds", 8), 2, 30);

            ParsePercents(GameSettings.Arg("subtitle-scales") ?? "50,100,200", _subScales, SubtitleScale.Clamp);
            ParsePercents(GameSettings.Arg("subtitle-ui-scales") ?? "100,162", _uiScales, InterfaceScale.Clamp);
            string looksArg = (GameSettings.Arg("subtitle-looks") ?? "remastered,classic").ToLowerInvariant();
            foreach (var part in looksArg.Split(','))
            {
                string p = part.Trim();
                if (p == "remastered") _looks.Add(false);
                else if (p == "classic") _looks.Add(true);
            }
            if (_looks.Count == 0) { _looks.Add(false); _looks.Add(true); }

            if (GameSettings.Arg("subtitle-battle") is { Length: > 0 } battleArg)
            {
                var bp = battleArg.Split(',');
                if (bp.Length >= 3
                    && int.TryParse(bp[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)
                    && int.TryParse(bp[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int g)
                    && int.TryParse(bp[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                    _battle = new[] { f, g, n };
            }
            StartCoroutine(Run());
        }

        private static void ParsePercents(string arg, List<float> dst, Func<float, float> clamp)
        {
            dst.Clear();
            foreach (var part in arg.Split(','))
            {
                string s = part.Trim().TrimEnd('%');
                if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v > 0f)
                    dst.Add(clamp(v > 10f ? v / 100f : v));
            }
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 120;
            GameHost? host = null;
            Ui? ui = null;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host is { Error: { Length: > 0 } err }) { Finish(false, "host error: " + err); yield break; }
                if (host is { Started: true } && ui?.Messages != null && host.View.Current is { } s0
                    && s0.World.Level.StartsWith("/map/", StringComparison.Ordinal))
                    break;
                yield return null;
            }
            if (host?.View.Current == null || ui?.Messages == null) { Finish(false, "game did not reach field"); yield break; }

            if (GameSettings.Arg("subtitle-window") is { Length: > 0 } windowArg)
            {
                // Lane B322: --subtitle-window=WxH takes the pictures in a window of that shape (4:3: 960x720). The
                // saved window size beats -screen-width at start-up, as Unity's player reads it first.
                string[] parts = windowArg.ToLowerInvariant().Split('x');
                if (parts.Length != 2 || !int.TryParse(parts[0], out int width) || !int.TryParse(parts[1], out int height)
                    || width < 320 || height < 240)
                { Finish(false, $"--subtitle-window wants WxH, got '{windowArg}'"); yield break; }
                double resized = Time.realtimeSinceStartupAsDouble + 10, askAgain = 0;
                while (Screen.width != width || Screen.height != height)
                {
                    double t = Time.realtimeSinceStartupAsDouble;
                    if (t > resized)
                    { Finish(false, $"--subtitle-window={windowArg}: the window is {Screen.width}x{Screen.height}"); yield break; }
                    // The player's own start-up resize (to the saved size) can land after the first ask: ask again
                    // until it holds.
                    if (t >= askAgain)
                    {
                        Screen.SetResolution(width, height, FullScreenMode.Windowed);
                        askAgain = t + 2;
                    }
                    yield return null;
                }
                for (int i = 0; i < 10; i++) yield return null; // the panels lay themselves out over the next frames
            }

            if (_mode == "settings")
            {
                yield return RunSettings(host, ui);
                yield break;
            }

            if (_mode == "battle" && _battle != null)
            {
                double waitCtl = Time.realtimeSinceStartupAsDouble + 30;
                while (Time.realtimeSinceStartupAsDouble < waitCtl)
                {
                    if (host.View.Current is { } sc && sc.World.PlayerControl && !sc.World.Fading)
                    {
                        if (host.Game!.RequestBattle(_battle[0], _battle[1], _battle[2]))
                        {
                            Log($"battle {_battle[0]},{_battle[1]},{_battle[2]} requested");
                            break;
                        }
                    }
                    yield return null;
                }
            }

            bool movieSkipped = false;
            int shotsTaken = 0;
            double waitUntil = Time.realtimeSinceStartupAsDouble + 90;
            while (Time.realtimeSinceStartupAsDouble < waitUntil)
            {
                yield return null;
                var s = host.View.Current;
                if (s == null) continue;
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, _mode, s.Update, "scene updates"))
                { Finish(false, _stall.Message); yield break; }

                if (_skipMovieFirst && !movieSkipped && MovieView.Instance is { IsActive: true } mvObj)
                {
                    if (mvObj.PictureVisible || mvObj.OpenFor > 1.5)
                    {
                        movieSkipped = mvObj.Skip();
                        Log($"skip-movie: {(movieSkipped ? "accepted" : "waiting")}");
                    }
                    continue;
                }

                if (_testLine != null && !ui.Messages.BareShownForTest()
                    && (_mode == "movie"
                        ? (MovieView.Instance is { PictureVisible: true } mvTest && mvTest.Playback.frame >= 45)
                        : (s.World.PlayerControl && !s.World.Fading)))
                {
                    ui.Messages.ShowForTest(_testLine, 256, 448, bare: true);
                    for (int i = 0; i < 4; i++) yield return null;
                }

                bool ready = _mode switch
                {
                    "movie" => MovieView.Instance is { PictureVisible: true } mvReady
                        && mvReady.Playback.frame >= 45 && ui.Messages.BareShownForTest(),
                    "battle" => s.World.Battle && ui.BattleHudShown && ui.Messages.BareShownForTest(),
                    "cost" => ui.Messages.BareShownForTest(),
                    _ => (MovieView.Instance == null || !MovieView.Instance.IsActive)
                        && ui.Messages.BareShownForTest()
                        && (!_wantSpeaker || HasVisibleSpeaker(ui)),
                };
                if (!ready)
                {
                    if (_wantSpeaker && _mode == "field" && ui.Messages.BareShownForTest()
                        && Time.realtimeSinceStartupAsDouble >= _nextTap
                        && SelfTestInput.TapIfIdle(host, 0x1c, 2)) // advance past non-speaker line
                    {
                        _nextTap = Time.realtimeSinceStartupAsDouble + 1.0;
                    }
                    continue;
                }

                // Reveal Skip FMV if requested during a movie so we verify clearance visually and numerically
                if (_mode == "movie" && _revealSkipFmv && SkipFmvButton.Instance != null)
                    yield return NudgeMouseForSkipFmv();

                if (_mode == "cost")
                {
                    yield return RunCost(host, ui);
                    yield break;
                }

                bool held = host.HoldPause(this, true);
                try
                {
                    yield return null;
                    yield return null;
                    shotsTaken = 0;
                    yield return CaptureMatrix(ui, n => shotsTaken = n);
                }
                finally
                {
                    if (held) host.HoldPause(this, false);
                }
                bool ok = shotsTaken > 0 && _layoutFailures.Count == 0;
                string summary = _layoutFailures.Count > 0
                    ? $"layout failures ({_layoutFailures.Count}): {string.Join("; ", _layoutFailures)}"
                    : $"captured {shotsTaken} picture(s) in {_mode} ({Screen.width}x{Screen.height}), all layout checks ok";
                Finish(ok, summary);
                yield break;
            }
            Finish(false, $"timed out waiting for {_mode} subtitle");
        }

        private static IEnumerator NudgeMouseForSkipFmv()
        {
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                var start = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = start });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = start + new Vector2(36, 12), delta = new Vector2(36, 12) });
                for (int i = 0; i < 4; i++) yield return null;
            }
            finally { InputSystem.RemoveDevice(mouse); }
        }

        private IEnumerator RunSettings(GameHost host, Ui ui)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 45;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (host.View.Current is { } sc && sc.World.PlayerControl && !sc.World.Fading)
                    break;
                yield return null;
            }
            if (host.View.Current is not { } ready || !ready.World.PlayerControl)
            { Finish(false, "field control never arrived before opening Settings"); yield break; }
            for (int i = 0; i < 30; i++) yield return null;

            ui.Pause.OpenSettings();
            for (int i = 0; i < 30 && (!ui.Pause.Blocking || ui.Pause.Screen != "Options"); i++) yield return null;
            if (!ui.Pause.Blocking || ui.Pause.Screen != "Options")
            { Finish(false, $"Settings did not open (blocking={ui.Pause.Blocking}, screen='{ui.Pause.Screen}')"); yield break; }

            ui.Pause.SetCategoryForTest(OptionsPanel.InterfacePage);
            for (int i = 0; i < 8; i++) yield return null;
            ui.Pause.Options.FocusAndStepRowForTest(OptionsPanel.InterfacePage, "Subtitle size", 0);
            for (int i = 0; i < 6; i++) yield return null;
            string path = Path.Combine(_shotsDir, $"{_tag}-settings-{Screen.width}x{Screen.height}.png");
            yield return new WaitForEndOfFrame();
            Shoot(path);
            Log($"settings picture {path} cliPinned={SubtitleScale.CliPinned} setting={SubtitleScale.EffectiveSetting:F2}");
            Finish(true, "settings captured");
        }

        private IEnumerator CaptureMatrix(Ui ui, Action<int> setCount)
        {
            float ui0 = UserSettings.Current.UiScale;
            float sub0 = UserSettings.Current.SubtitleScale;
            bool bg0 = UserSettings.Current.SubtitleBackground;
            bool classic0 = LiveLook.Classic;
            int count = 0;
            try
            {
                bool[] bands = _withBand ? new[] { false, true } : new[] { false };
                foreach (bool band in bands)
                {
                    UserSettings.Current.SubtitleBackground = band;
                    ui.Messages.SyncBands();
                    foreach (bool classic in _looks)
                    {
                        LiveLook.Set(classic, "subtitle-scale self-test");
                        for (int f = 0; f < 6; f++) yield return null;
                        foreach (float uiScale in _uiScales)
                        {
                            UserSettings.Current.UiScale = uiScale;
                            ui.SetScale(uiScale);
                            if (_mode == "movie" && _revealSkipFmv && SkipFmvButton.Instance != null)
                                yield return NudgeMouseForSkipFmv();
                            foreach (float subScale in _subScales)
                            {
                                UserSettings.Current.SubtitleScale = subScale;
                                ui.Messages.SyncSubtitleScale();
                                for (int f = 0; f < 4; f++) yield return null;
                                if (!ui.Messages.BareShownForTest())
                                    Log($"warn: bare subtitle closed during matrix at ui={uiScale} sub={subScale}");
                                string lookName = LiveLook.Classic ? "classic" : "remastered";
                                string bandTag = band ? "-band" : "";
                                int uiPct = Mathf.RoundToInt(uiScale * 100);
                                int subPct = Mathf.RoundToInt(subScale * 100);
                                string boxes = ui.Messages.BareBoxesForTest();
                                string style = ui.Messages.BareStyleForTest();
                                string check = CheckLayout(ui, out bool layoutOk);
                                if (!layoutOk) _layoutFailures.Add($"{_tag} {Screen.width}x{Screen.height} {lookName} ui={uiPct}% sub={subPct}%: {check}");
                                Log($"shot {_tag} {Screen.width}x{Screen.height} {lookName} ui={uiPct}% sub={subPct}%{bandTag} boxes=[{boxes}] {check} {style}");
                                yield return new WaitForEndOfFrame();
                                string file = $"{_tag}-{Screen.width}x{Screen.height}-{lookName}-ui{uiPct}-sub{subPct}{bandTag}.png";
                                if (Shoot(Path.Combine(_shotsDir, file))) count++;
                            }
                        }
                    }
                }
            }
            finally
            {
                UserSettings.Current.UiScale = ui0;
                UserSettings.Current.SubtitleScale = sub0;
                UserSettings.Current.SubtitleBackground = bg0;
                ui.SetScale(ui0);
                ui.Messages.SyncBands();
                ui.Messages.SyncSubtitleScale();
                LiveLook.Set(classic0, "subtitle-scale self-test");
            }
            setCount(count);
        }

        private IEnumerator RunCost(GameHost host, Ui ui)
        {
            bool held = host.HoldPause(this, true);
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            try
            {
                // lane B322: the default 140% next to 100%, so one run shows the default costs what 100% did
                foreach (float sub in new[] { 1f, SubtitleScale.Default, 2f, 0.5f })
                {
                    UserSettings.Current.SubtitleScale = sub;
                    ui.Messages.SyncSubtitleScale();
                    for (int i = 0; i < 30; i++) yield return null;
                    yield return MeasureOne($"sub{Mathf.RoundToInt(sub * 100)}", _costSeconds);
                }
            }
            finally
            {
                Application.targetFrameRate = cap;
                QualitySettings.vSyncCount = vsync;
                if (held) host.HoldPause(this, false);
            }
            Finish(true, "cost measured");
        }

        private IEnumerator MeasureOne(string label, double seconds)
        {
            var work = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 4);
            var wait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var fpsWait = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS", 4);
            var rt = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time", 4);
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes(), gcBytes = 0;
            int frames = 0;
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
            while (Time.realtimeSinceStartupAsDouble < until && !_done)
            {
                yield return null;
                frames++;
                long wNs = (wait.Valid ? wait.LastValue : 0) + (fpsWait.Valid ? fpsWait.LastValue : 0);
                if (main.Valid && main.Count > 0) work.Add(Math.Max(0, main.LastValue - wNs) * 1e-6);
                if (rt.Valid && rt.Count > 0 && rt.LastValue > 0) render.Add(rt.LastValue * 1e-6);
                if (gp.Valid && gp.Count > 0 && gp.LastValue > 0) gpu.Add(gp.LastValue * 1e-6);
                if (gcKnown)
                {
                    long nowAlloc = AllocCounter.TotalBytes();
                    if (nowAlloc >= gcLast) { gcBytes += nowAlloc - gcLast; gcLast = nowAlloc; }
                    else gcKnown = false;
                }
            }
            main.Dispose(); wait.Dispose(); fpsWait.Dispose(); rt.Dispose(); gp.Dispose();
            Log($"cost {label} frames={frames} main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)}"
                + (gcKnown ? $" gc {(frames > 0 ? gcBytes / (double)frames : 0):F1} B/frame ({gcBytes} B)" : " " + AllocCounter.NotMeasurable));
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (double x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} ms (n={3})",
                sum / v.Count, At(0.95), At(0.99), v.Count);
        }

        private static bool HasVisibleSpeaker(Ui ui)
        {
            if (ui.SafeArea == null) return false;
            var spk = ui.SafeArea.Q<Label>(className: "subtitle-speaker");
            return spk != null && spk.style.display.value != DisplayStyle.None && !string.IsNullOrEmpty(spk.text);
        }

        private string CheckLayout(Ui ui, out bool ok)
        {
            ok = true;
            int id = ui.Messages.BoundsForTest(0, out Rect panel, out Vector2 view) ? 0
                : ui.Messages.BoundsForTest(15, out panel, out view) ? 15 : -1;
            if (id < 0 || !(view.x > 0 && view.y > 0)) return "layout=none";
            bool inSafe = panel.xMin >= -1f && panel.yMin >= -1f
                && panel.xMax <= view.x + 1f && panel.yMax <= view.y + 1f;
            if (!inSafe) ok = false;
            string info = $"win={id} safe={(inSafe ? "ok" : "OUT")} panel=({panel.x:F0},{panel.y:F0},{panel.width:F0}x{panel.height:F0})/{view.x:F0}x{view.y:F0}";
            if (_mode == "battle" && ui.SafeArea?.Q("battle-party") is { } partyEl
                && partyEl.style.display.value != DisplayStyle.None)
            {
                var pr = partyEl.layout;
                if (partyEl.parent != null && partyEl.parent != ui.SafeArea)
                {
                    var pp = partyEl.parent.layout;
                    if (float.IsFinite(pp.x + pp.y)) { pr.x += pp.x; pr.y += pp.y; }
                }
                bool hit = pr.width > 0 && pr.height > 0 && panel.Overlaps(pr);
                if (hit) ok = false;
                info += $" party=({pr.x:F0},{pr.y:F0},{pr.width:F0}x{pr.height:F0}) {(hit ? "OVERLAP" : "clear")}";
            }
            if (_mode == "movie" && SkipFmvButton.Instance is { IsVisible: true, ButtonElement: { } skipBtn })
            {
                var sr = skipBtn.layout;
                bool hit = sr.width > 0 && sr.height > 0 && panel.Overlaps(sr);
                if (hit) ok = false;
                info += $" skip=({sr.x:F0},{sr.y:F0},{sr.width:F0}x{sr.height:F0}) {(hit ? "OVERLAP" : "clear")}";
            }
            return info;
        }

        private static bool Shoot(string path)
        {
            Texture2D? tex = null, rgb = null;
            try
            {
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                return true;
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private static void Log(string line) => Debug.Log("ffx selftest subtitle-scale: " + line);

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Log($"{(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
