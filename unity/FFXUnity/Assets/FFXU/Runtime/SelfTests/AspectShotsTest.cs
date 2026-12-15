// FFXU (lane B11, viewport): pictures of one scene at every window shape.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
    /// <c>--selftest-aspects --assume-focus --aspect-scene=field|battle|esc|movie|cutscene [--devsave=N] [--battle=F,G,N]
    /// [--aspect-sizes=WxH,...] [--aspect-shots=DIR]</c>: waits for the scene, then sets each window size in turn (by
    /// default 4:3, 16:9, 21:9, 32:9, 1:2 and 9:16, at most 1920×1080) and saves a picture at each
    /// (<c>SCENE-WxH.png</c>). For each size it logs the viewport frame (<see cref="Viewport.Current"/>), the UI safe
    /// area and the cutscene cap's strength (<c>ffx aspects:</c> lines). The game is held for field, battle and Esc
    /// pictures, so every shape shows the same moment; a movie and a cutscene play on. The first size waits for a picture
    /// that isn't black (a movie's dark opening, a room's fade-in). FAIL: the scene never came or never showed a picture
    /// (the waits give up after 90 s), a size wasn't reached in 3 s, or a picture is black.
    /// <c>--aspect-cost=S</c> also measures S seconds at each size, held and uncapped (VSync off): main-thread work minus
    /// the present and frame-cap waits, the render thread and the GPU, mean/p95/p99 (<c>ffx aspects: cost</c> lines; run
    /// it on an <c>--exclusive</c> test-box GPU run). The time between frames is logged beside it. With <c>esc</c>, a
/// <c>--battle</c> opens the menu in that battle (lane B111).
    /// Lane B406 review: with <c>settings</c>, <c>--settings-pages=A,B,...</c> shoots every listed page at every size
    /// (<c>settings-PAGE-WxH.png</c>) and logs an <c>ffx aspects: settings layout</c> line per page and size (rows,
    /// described, the most lines one wraps to, and any description that overlaps or is clipped).
    /// </summary>
    internal sealed class AspectShotsTest : MonoBehaviour
    {
        private static readonly Vector2Int[] DefaultSizes =
        {
            new(1440, 1080), new(1920, 1080), new(1920, 822), new(1920, 540), new(540, 1080), new(608, 1080),
        };
        private string _scene = "field", _dir = "aspect-shots";
        private float _costSeconds;
        private readonly List<Vector2Int> _sizes = new();
        private readonly List<int> _pages = new(); // lane B406 review: --settings-pages=A,B,...
        private Mouse? _mouse;
        private readonly SelfTestProgress _stall = new("AspectShots");
        private string _stage = "aspect start", _stageWait = "the scene";
        private double _stageLimit = 90;
        private int _stageVersion;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-aspects")) new GameObject("Aspect pictures").AddComponent<AspectShotsTest>();
        }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            _scene = GameSettings.Arg("aspect-scene") ?? "field";
            // a relative folder is under the run's data folder (as the bench's JSON)
            _dir = Path.Combine(Paths.Data, GameSettings.Arg("aspect-shots") ?? "aspect-shots");
            Directory.CreateDirectory(_dir);
            if (GameSettings.Arg("aspect-sizes") is { } list)
                foreach (var item in list.Split(','))
                {
                    var p = item.Split('x');
                    if (p.Length == 2 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h)) _sizes.Add(new Vector2Int(w, h));
                }
            if (_sizes.Count == 0) _sizes.AddRange(DefaultSizes);
            // lane B406 review: with the settings scene, every listed page is shot at every size (settings-PAGE-WxH.png)
            if (GameSettings.Arg("settings-pages") is { } pages)
                foreach (var item in pages.Split(','))
                    if (int.TryParse(item, out int page) && page >= 0) _pages.Add(page);
            _costSeconds = GameSettings.Int("aspect-cost", 0);
        }

        private void Stage(string stage, double limit, string waiting)
        {
            _stage = stage;
            _stageLimit = limit;
            _stageWait = waiting;
            _stageVersion++;
        }

        private IEnumerator Watch()
        {
            while (!_finished)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, _stage, _stageVersion, _stageLimit, _stageWait))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator Start()
        {
            StartCoroutine(Watch());
            Stage("aspect field", 90, "the field with player control");
            double deadline = Time.realtimeSinceStartupAsDouble + 90;
            bool TimedOut() => Time.realtimeSinceStartupAsDouble > deadline;
            // the field with the player's control first (every scene starts from a developer save's field, but a movie)
            while (_scene != "movie" && _scene != "cutscene" && !Field())
            {
                if (TimedOut()) { Finish(false, "no field with the player's control"); yield break; }
                yield return null;
            }
            var host = GameHost.Instance!;
            bool hold = true;
            Stage($"aspect {_scene} setup", 90, $"the {_scene} scene");
            switch (_scene)
            {
                case "field":
                    yield return new WaitForSeconds(1.5f);
                    break;
                case "battle":
                    string[] parts = (GameSettings.Arg("battle") ?? "8,0,4").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g)
                        || !int.TryParse(parts[2], out int n) || host.Game?.RequestBattle(f, g, n) != true)
                    { Finish(false, "the battle couldn't be asked for (use --battle=FIELD,GROUP,FORMATION)"); yield break; }
                    Stage("aspect battle menu", 90, "the battle command menu");
                    while (!(host.View.Current is { } s && s.World.Battle && s.Menus.BattleIds.Length >= 2
                             && Ui.Instance is { } u && u.Battle.Commands.Cursor >= 0))
                    {
                        if (TimedOut()) { Finish(false, "the battle's command menu never came"); yield break; }
                        yield return null;
                    }
                    yield return new WaitForSeconds(1);
                    break;
                case "esc":
                case "settings":
                    // lane B111 (pause-info): with --battle=F,G,N the menu is opened in that battle, asked for as for "battle"
                    if (GameSettings.Arg("battle") is { } ask)
                    {
                        string[] askParts = ask.Split(',');
                        if (askParts.Length != 3 || !int.TryParse(askParts[0], out int bf) || !int.TryParse(askParts[1], out int bg)
                            || !int.TryParse(askParts[2], out int bn) || host.Game?.RequestBattle(bf, bg, bn) != true)
                        { Finish(false, "the battle couldn't be asked for (use --battle=FIELD,GROUP,FORMATION)"); yield break; }
                        while (!(host.View.Current is { } bs && bs.World.Battle && bs.Menus.BattleIds.Length >= 2
                                 && Ui.Instance is { } bu && bu.Battle.Commands.Cursor >= 0))
                        {
                            if (TimedOut()) { Finish(false, "the battle's command menu never came"); yield break; }
                            yield return null;
                        }
                        yield return new WaitForSeconds(1);
                    }
                    yield return new WaitForSeconds(1);
                    // lane B84 review: the menu's blur takes its still of the world when it opens, so the room must have
                    // faded in first (devsave 7 can still be dark after 1 s; the menu itself then passes the lit check):
                    // lit, and steady between two looks 0.25 s apart (no fade still running)
                    float lastLit = -100;
                    Stage("aspect esc lit", 90, "the room to be lit and steady");
                    while (true)
                    {
                        yield return new WaitForEndOfFrame();
                        var world = ScreenCapture.CaptureScreenshotAsTexture();
                        float worldLit = Mean(world);
                        Destroy(world);
                        if (worldLit >= 6 && Mathf.Abs(worldLit - lastLit) < 1f) break;
                        lastLit = worldLit;
                        if (TimedOut()) { Finish(false, "the room never showed a picture before the Esc menu"); yield break; }
                        yield return new WaitForSeconds(0.25f);
                    }
                    if (Ui.Instance is not { } ui || host.Game is not { } game) { Finish(false, "no UI"); yield break; }
                    Stage("aspect esc menu", 15, "the Esc menu to open");
                    if (_scene == "settings") ui.Pause.OpenSettings();
                    else ui.Pause.Open(host, game, false);
                    for (int i = 0; i < 30 && !ui.Pause.Blocking; i++) yield return null;
                    if (!ui.Pause.Blocking) { Finish(false, "the Esc menu didn't open"); yield break; }
                    yield return new WaitForSeconds(1);
                    // lane B182: --settings-page=N picks page N, shuts Settings and opens it again: it must come back on N
                    if (_scene == "settings" && GameSettings.Int("settings-page", -1) is int want and >= 0)
                    {
                        ui.Pause.Options.SetCategory(want);
                        yield return new WaitForSeconds(0.3f);
                        ui.Pause.BackForTest();
                        for (int i = 0; i < 60 && ui.Pause.Blocking; i++) yield return null;
                        if (ui.Pause.Blocking) { Finish(false, "Settings didn't close"); yield break; }
                        yield return new WaitForSeconds(0.5f);
                        ui.Pause.OpenSettings();
                        for (int i = 0; i < 30 && !ui.Pause.Blocking; i++) yield return null;
                        yield return new WaitForSeconds(1);
                        Debug.Log($"ffx selftest aspects: settings reopened on page {ui.Pause.Options.Category} (asked {want})");
                        if (ui.Pause.Options.Category != want)
                        { Finish(false, $"Settings reopened on page {ui.Pause.Options.Category}, not {want}"); yield break; }
                    }
                    hold = false; // the menu holds the game itself
                    break;
                case "fieldmenu":
                    yield return new WaitForSeconds(1);
                    host.Tap(0x2f, 0.25); // V (triangle): open the field menu
                    Stage("aspect field menu", 30, "the field menu to open");
                    while (Ui.Instance?.Field.Choices.Shown != true)
                    {
                        if (TimedOut()) { Finish(false, "the field menu didn't open"); yield break; }
                        yield return null;
                    }
                    yield return new WaitForSeconds(1);
                    break;
                case "overlays":
                    yield return new WaitForSeconds(1);
                    FindFirstObjectByType<FpsOverlay>()?.ToggleFrameTimes();
                    FindFirstObjectByType<StateOverlay>()?.ShowCompact(true);
                    Ui.Instance?.ShowNoticeForTest("Saved here.");
                    yield return new WaitForSeconds(0.5f);
                    break;
                case "devpanel":
                    yield return new WaitForSeconds(1);
                    FindFirstObjectByType<StateOverlay>()?.ShowFull(true);
                    yield return new WaitForSeconds(0.5f);
                    break;
                case "devpanel-compact":
                    yield return new WaitForSeconds(1);
                    FindFirstObjectByType<StateOverlay>()?.ShowCompact(true);
                    yield return new WaitForSeconds(0.5f);
                    break;
                case "movie":
                    Stage("aspect movie", 90, "a movie to play");
                    while (MovieView.Instance is not { IsActive: true })
                    {
                        if (TimedOut()) { Finish(false, "no movie (use a save that plays one, e.g. --devsave=22)"); yield break; }
                        yield return null;
                    }
                    yield return new WaitForSeconds(2);
                    hold = false;
                    break;
                case "cutscene":
                    Stage("aspect cutscene", 90, "a cutscene to play");
                    while (!(host.View.Current is { } s && !string.IsNullOrEmpty(s.World.Level)
                             && Viewport.IsCutscene(s.World.PlayerControl, s.World.Battle, s.World.MapChange, s.World.SceneLoading)
                             && MovieView.Instance is not { IsActive: true }))
                    {
                        if (TimedOut()) { Finish(false, "no cutscene"); yield break; }
                        yield return null;
                    }
                    yield return new WaitForSeconds(1);
                    hold = false;
                    break;
                default:
                    Finish(false, $"unknown --aspect-scene={_scene}"); yield break;
            }
            // a scene starts dark (a movie's first seconds, a room's fade-in): wait for a picture before the first size
            deadline = Time.realtimeSinceStartupAsDouble + 90;
            Stage($"aspect {_scene} picture", 90, "the scene to show a lit picture");
            while (true)
            {
                yield return new WaitForEndOfFrame();
                var probe = ScreenCapture.CaptureScreenshotAsTexture();
                float lit = Mean(probe);
                Destroy(probe);
                if (lit >= 6 && StillThere()) break;
                if (TimedOut()) { Finish(false, $"the {_scene} never showed a picture"); yield break; }
                yield return new WaitForSeconds(0.5f);
            }
            if (hold) host.HoldPause(this, true);
            int black = 0, missed = 0, devErrors = 0, layoutErrors = 0;
            // lane B406 review: --settings-pages=A,B,... shoots every listed Settings page at every size
            var shots = new List<(int Page, Vector2Int Size)>();
            if (_pages.Count > 0)
            {
                foreach (int listed in _pages) foreach (var size in _sizes) shots.Add((listed, size));
            }
            else foreach (var size in _sizes) shots.Add((-1, size));
            try
            {
                foreach (var (page, size) in shots)
                {
                    // The menu's own way onto a page, so its title and rail mark follow the body (as the up and down
                    // keys do). Options.SetCategory alone switches the body and leaves both on the old page.
                    if (page >= 0 && Ui.Instance is { Pause: { } pause })
                    {
                        pause.SetCategoryForTest(page);
                        yield return new WaitForSeconds(0.3f);
                    }
                    Stage($"aspect size {size.x}x{size.y}", Math.Max(15, _costSeconds + 15), "the size to settle and its picture");
                    Screen.SetResolution(size.x, size.y, FullScreenMode.Windowed);
                    double since = Time.realtimeSinceStartupAsDouble;
                    bool asked = false;
                    while (Screen.width != size.x || Screen.height != size.y)
                    {
                        double t = Time.realtimeSinceStartupAsDouble - since;
                        // a window manager that ignores the player's own request is asked directly (X11/XWayland)
                        if (!asked && t > 1)
                        {
                            asked = true;
                            using var x = WindowX11.Open();
                            x?.ManagerResize(size.x, size.y);
                        }
                        if (t > 3) break;
                        yield return null;
                    }
                    bool reached = Screen.width == size.x && Screen.height == size.y;
                    if (!reached) missed++;
                    // the layout, the projection and any fade settle (the cutscene cap fades in over 0.25 s)
                    for (int i = 0; i < 20; i++) yield return null;
                    yield return new WaitForSeconds(0.4f);
                    yield return new WaitForEndOfFrame();
                    var picture = ScreenCapture.CaptureScreenshotAsTexture();
                    float mean = Mean(picture);
                    string file = Path.Combine(_dir, $"{(page >= 0 ? _scene + "-p" + page : _scene)}-{Screen.width}x{Screen.height}.png");
                    File.WriteAllBytes(file, picture.EncodeToPNG());
                    Destroy(picture);
                    if (mean < 6) black++;
                    var frame = Viewport.Current;
                    var safe = Ui.Instance?.SafeArea?.layout ?? Rect.zero;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ffx aspects: {0} {1}x{2}{3} aspect {4:F3} scaleY {5:F3} cap {6:F3} capShown {7:F2} uiLayout {8} safe ({9:F0},{10:F0} {11:F0}x{12:F0}) mean {13:F1} -> {14}",
                        _scene, Screen.width, Screen.height, reached ? "" : $" (asked {size.x}x{size.y})", frame.WindowAspect, frame.ScaleY,
                        frame.CapWidth, CutsceneCap.Shown, SafeArea.CurrentLayout, safe.x, safe.y, safe.width, safe.height, mean, file));
                    if (page >= 0) layoutErrors += LogSettingsLayout(page);
                    if (_scene is "devpanel" or "devpanel-compact" or "overlays")
                        yield return CheckDevPanel(e => { devErrors++; Debug.LogError($"ffx aspects: devpanel check failed at {Screen.width}x{Screen.height}: {e}"); });
                    if (_costSeconds > 0) yield return Cost();
                }
            }
            finally
            {
                if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; }
                if (hold) host.HoldPause(this, false);
            }
            Finish(black == 0 && missed == 0 && devErrors == 0 && layoutErrors == 0,
                $"{shots.Count} pictures of {_scene} in {_dir}; {missed} size(s) not reached, {black} black, {devErrors} devpanel error(s), {layoutErrors} settings layout error(s)");
        }

        /// <summary>Lane B101: logs the developer panel's scale and physical card size, checks B11 safe-area containment,
        /// and on <c>devpanel</c> clicks Snapshot and Actors through a virtual mouse at scaled screen coordinates.</summary>
        private IEnumerator CheckDevPanel(Action<string> fail)
        {
            var overlay = FindFirstObjectByType<StateOverlay>();
            if (overlay == null || overlay.PanelRoot is not { } root) { fail("StateOverlay panel not open"); yield break; }
            float scale = overlay.PanelScale;
            var safe = root.Q(UI.SafeArea.Name);
            var card = safe != null && safe.childCount > 0 ? safe[0] : null;
            if (safe == null || card == null) { fail("missing safe area or card"); yield break; }
            var sb = safe.worldBound;
            var cb = card.worldBound;
            bool inside = cb.xMin >= sb.xMin - 1f && cb.yMin >= sb.yMin - 1f && cb.xMax <= sb.xMax + 1f && cb.yMax <= sb.yMax + 1f;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx aspects: devpanel {0}x{1} scale {2:F3} card ({3:F0}x{4:F0} panel, {5:F0}x{6:F0} px) safe ({7:F0},{8:F0} {9:F0}x{10:F0}) inside={11}",
                Screen.width, Screen.height, scale, cb.width, cb.height, cb.width * scale, cb.height * scale, sb.x, sb.y, sb.width, sb.height, inside));
            if (!inside) fail($"card {cb} outside safe area {sb}");
            if (_scene != "devpanel") yield break;

            Button? snap = null, actors = null;
            root.Query<Button>().ForEach(b =>
            {
                if (b.text == "Snapshot") snap = b;
                else if (b.text == "Actors") actors = b;
            });
            if (snap == null || actors == null) { fail("missing Actors/Snapshot buttons"); yield break; }
            var picked = root.panel?.Pick(snap.worldBound.center);
            if (picked == null || (picked != snap && !snap.Contains(picked)))
                fail($"panel.Pick missed Snapshot button (got {picked?.name ?? "null"})");

            if (_mouse == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _mouse = InputSystem.AddDevice<Mouse>();
            }
            yield return ClickButton(snap, scale);
            if (overlay.CurrentPage != "Snapshot") fail($"virtual mouse click on Snapshot left page on '{overlay.CurrentPage}'");
            yield return ClickButton(actors, scale);
            if (overlay.CurrentPage != "Actors") fail($"virtual mouse click on Actors left page on '{overlay.CurrentPage}'");
        }

        private IEnumerator ClickButton(VisualElement button, float scale)
        {
            if (_mouse == null) yield break;
            var center = button.worldBound.center;
            var screen = new Vector2(center.x * scale, Screen.height - center.y * scale);
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
            yield return null;
            yield return null;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen, buttons = 1 });
            for (int i = 0; i < 4; i++) yield return null;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
            yield return null;
            yield return null;
        }

        /// <summary>The cost at the current size (main-thread work minus waits, render thread, GPU; and the frame gap).</summary>
        private IEnumerator Cost()
        {
            int vsync = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            using var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var waitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var waitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var render = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.5;) yield return null;
            var work = new List<double>(8192); var rt = new List<double>(8192); var gp = new List<double>(8192); var gap = new List<double>(8192);
            double start = Time.realtimeSinceStartupAsDouble, last = start;
            while (Time.realtimeSinceStartupAsDouble - start < _costSeconds)
            {
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                gap.Add((now - last) * 1000); last = now;
                if (main.Valid && main.LastValue > 0)
                {
                    double w = main.LastValue * 1e-6;
                    if (waitPresent.Valid && waitPresent.LastValue > 0) w -= waitPresent.LastValue * 1e-6;
                    if (waitFps.Valid && waitFps.LastValue > 0) w -= waitFps.LastValue * 1e-6;
                    work.Add(Math.Max(0, w));
                }
                if (render.Valid && render.LastValue > 0) rt.Add(render.LastValue * 1e-6);
                if (gpu.Valid && gpu.LastValue > 0) gp.Add(gpu.LastValue * 1e-6);
            }
            QualitySettings.vSyncCount = vsync;
            Application.targetFrameRate = target;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx aspects: cost {0} {1}x{2} frames {3} main work {4} render {5} gpu {6} (between frames {7}) ms mean/p95/p99",
                _scene, Screen.width, Screen.height, gap.Count, Stat(work), Stat(rt), Stat(gp), Stat(gap)));
        }

        private static string Stat(List<double> v)
        {
            if (v.Count == 0) return "-";
            v.Sort();
            double sum = 0; foreach (var x in v) sum += x;
            double P(double q) => v[Math.Min(v.Count - 1, (int)(q * v.Count))];
            return string.Format(CultureInfo.InvariantCulture, "{0:F3}/{1:F3}/{2:F3}", sum / v.Count, P(0.95), P(0.99));
        }

        /// <summary>
        /// Lane B406 review: one <c>ffx aspects: settings layout</c> line for a Settings page, and one more per
        /// description label that overlaps its row or the element after it, or whose text is taller than the label
        /// (clipped). Returns the number of bad labels. A label sits under its row in the page's scroll content, so
        /// in panel coordinates (y grows down: yMin is the top edge) its top is at or under its row's bottom, and
        /// what follows starts at or under the label's bottom.
        /// </summary>
        private static int LogSettingsLayout(int page)
        {
            var options = Ui.Instance?.Pause?.Options;
            if (options == null) { Debug.LogError($"ffx aspects: settings layout page {page}: Settings is not open"); return 1; }
            // the menu's title and its rail mark, to see that both follow the page without a picture
            var pause = Ui.Instance.Pause;
            string title = pause.BoxForTest.Query<Label>(className: "pc-heading").First()?.text ?? "?";
            int rows = 0, described = 0, mostLines = 0, bad = 0;
            foreach (var row in options.RowsForTest(page))
            {
                rows++;
                var label = row.Label;
                var element = row.Element;
                if (label == null || element == null || label.parent == null) continue;
                if (label.resolvedStyle.display == DisplayStyle.None || label.layout.width <= 0) continue;
                described++;
                var bounds = label.worldBound;
                float inner = label.layout.width - label.resolvedStyle.paddingLeft - label.resolvedStyle.paddingRight;
                var needed = label.MeasureTextSize(label.text, inner, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined);
                if (float.IsNaN(needed.x) || float.IsInfinity(needed.y)) continue;
                // IResolvedStyle has no line height: one line of this label is measured the same way
                float oneLine = label.MeasureTextSize("Ag", inner, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined).y;
                int lines = oneLine > 0.5f ? Mathf.Max(1, Mathf.RoundToInt(needed.y / oneLine)) : 1;
                mostLines = Mathf.Max(mostLines, lines);
                var problems = new List<string>();
                if (bounds.yMin < element.worldBound.yMax - 0.5f) problems.Add("overlaps its row");
                int next = label.parent.IndexOf(label) + 1;
                var follows = label.parent.childCount > next ? label.parent[next] : null;
                if (follows != null && follows.resolvedStyle.display != DisplayStyle.None && follows.worldBound.yMin < bounds.yMax - 0.5f)
                    problems.Add("overlaps what follows");
                if (needed.y > label.layout.height + 1f) problems.Add($"clipped: text {needed.y:F0} px, label {label.layout.height:F0} px");
                if (needed.x > inner + 1f) problems.Add($"too wide: text {needed.x:F0} px, label {inner:F0} px");
                if (problems.Count > 0)
                {
                    bad++;
                    Debug.LogError($"ffx aspects: settings layout page {page}: \"{row.Name}\": {string.Join("; ", problems)} ({lines} lines)");
                }
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx aspects: settings layout page {0} {1}x{2} scale {3:F3}: rows {4} described {5} mostLines {6} bad {7} title \"{8}\" rail {9}",
                page, Screen.width, Screen.height, InterfaceScale.Current, rows, described, mostLines, bad, title,
                pause == null ? -1 : pause.RailCursorForTest));
            return bad;
        }

        /// <summary>The scene the pictures are of is still showing (a cutscene can end or give way to a movie).</summary>
        private bool StillThere() => _scene switch
        {
            "movie" => MovieView.Instance is { IsActive: true },
            "cutscene" => GameHost.Instance is { } h && h.View.Current is { } s && !string.IsNullOrEmpty(s.World.Level)
                && Viewport.IsCutscene(s.World.PlayerControl, s.World.Battle, s.World.MapChange, s.World.SceneLoading)
                && MovieView.Instance is not { IsActive: true },
            _ => true,
        };

        private static bool Field() =>
            GameHost.Instance is { Started: true } host && host.View.Current is { } s && s.World.PlayerControl && !s.World.Battle;

        private static float Mean(Texture2D t)
        {
            var p = t.GetPixels32();
            long sum = 0;
            for (int i = 0; i < p.Length; i += 7) sum += (p[i].r + p[i].g + p[i].b) / 3;
            return p.Length > 0 ? sum * 7f / p.Length : 0;
        }

        private void Finish(bool ok, string why)
        {
            _finished = true;
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-aspects: {why})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
            enabled = false;
        }
    }
}
