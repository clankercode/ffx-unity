// FFXU (lane B67, live-look): --selftest-live-look: the proof pictures (F7 at a held update) and the switch frame's cost.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Fire;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Dev builds. Two modes, both pressing F7 through a virtual keyboard (the player's own path):
    /// <list type="bullet">
    /// <item><b>Proof</b> (<c>--selftest-live-look=DIR</c> with the sweep's <c>--devsave=N --shot=... --hold-shot
    /// --hold-update=U --hide-actors</c>): at the held update it takes <c>start.png</c>, presses F7 and takes the press
    /// frame (<c>press.png</c>) and the second frame after it (<c>after2.png</c>), then F7 again (<c>back-press.png</c>,
    /// <c>back2.png</c>). Run it three times, unpinned, <c>--look=classic</c> and <c>--look=remastered</c>: in the
    /// pinned runs F7 must change nothing, so their pictures are the yardsticks for the unpinned run's.</item>
    /// <item><b>Cost</b> (<c>--live-look-cost=N</c>, no hold): in the field (or the opening campfire with
    /// <c>--live-look-campfire</c>), uncapped, N presses a second apart; per frame the main thread's work minus its waits,
    /// the render thread and the GPU, for each look and for the frames of each press (<c>cost.txt</c>).
    /// <c>--live-look-steady=S</c> instead holds the start look S seconds with no press (pinned or not; an unpinned run
    /// starts in <c>--live-look-start=classic|remastered</c>), with the memory in use at the end: what keeping the
    /// Remastered parts resident costs in Classic.</item>
    /// </list>
    /// </summary>
    internal sealed class LiveLookSelfTest : MonoBehaviour
    {
        internal static string? Dir => GameSettings.Arg("selftest-live-look");
        internal static bool Wanted => BuildFlavor.IsDev && Dir != null;
        private static int CostPresses => GameSettings.Int("live-look-cost", 0);
        /// <summary><c>--live-look-steady=S</c>: no presses, S seconds of the start look (the resident parts' cost).</summary>
        private static int SteadySeconds => GameSettings.Int("live-look-steady", 0);

        private string _dir = "";
        private Keyboard? _keys;
        private bool _done;
        private double _deadline;

        private static void Say(string what) => Debug.Log($"ffx selftest live-look: {what}");

        private void Start()
        {
            _dir = Path.GetFullPath(Path.Combine(Paths.Data, Dir ?? "live-look"));
            Directory.CreateDirectory(_dir);
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            Say($"look {LiveLook.Label}, {(LiveLook.Pinned ? "pinned by --look" : "switchable")}; pictures in {_dir}");
            if (GameSettings.Flag("live-look-awkward")) StartCoroutine(Awkward());
            else if (CostPresses > 0 || SteadySeconds > 0) StartCoroutine(Cost(CostPresses));
            else BesaidTest.BeforeCapture = Proof;
        }

        private void Update()
        {
            if (!_done && Time.realtimeSinceStartupAsDouble > _deadline) Finish(false, "timed out");
        }

        private void OnDestroy()
        {
            if (_keys != null) InputSystem.RemoveDevice(_keys);
            BesaidTest.BeforeCapture = null;
        }

        private void Press(params Key[] keys)
        {
            if (_keys == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _keys = InputSystem.AddDevice<Keyboard>();
            }
            _keys.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(keys));
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (live-look: {why})");
            Application.Quit(pass ? 0 : 1);
        }

        // ---- proof ---------------------------------------------------------------------------------------------------

        /// <summary>Runs inside BesaidTest at the held update, before its own picture (which then shows the start look).</summary>
        private IEnumerator Proof()
        {
            BesaidTest.BeforeCapture = null;
            // the held frame settles: the Remastered parts' first frame (grass, moss textures) are done in every run alike
            double until = Time.realtimeSinceStartupAsDouble + 1.0;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
            bool start = LiveLook.Classic, pinned = LiveLook.Pinned;
            var problems = new List<string>();
            var shots = new Dictionary<string, Texture2D>();
            try
            {
                yield return Shot("start", shots);
                foreach (var (press, after, want) in new[] { ("press", "after2", !start), ("back-press", "back2", start) })
                {
                    Press(Key.F7);
                    yield return null; // the frame the key went down: the look switched in its Update
                    int frame = Time.frameCount;
                    yield return Shot(press, shots);
                    Press();
                    bool expected = pinned ? start : want;
                    if (LiveLook.Classic != expected)
                        problems.Add($"{press}: look {LiveLook.Label}, expected {(expected ? "Classic" : "Remastered")}");
                    if (!pinned && LiveLook.ChangedFrame != frame)
                        problems.Add($"{press}: the look changed at frame {LiveLook.ChangedFrame}, the press frame was {frame}");
                    yield return null;
                    yield return Shot(after, shots);
                    for (int i = 0; i < 3; i++) yield return null;
                }
                double switched = Mean(shots["start"], shots["press"]), settled = Mean(shots["press"], shots["after2"]);
                double back = Mean(shots["start"], shots["back2"]);
                Say(FormattableString.Invariant(
                    $"mean RGB start→press {switched:F3}, press→after2 {settled:F3}, start→back2 {back:F3} (0-255)"));
                if (pinned && switched > 0.5) problems.Add($"pinned, yet F7 changed the picture ({switched:F3})");
                if (!pinned && switched < 0.05) problems.Add($"the two looks drew the same picture ({switched:F3}): nothing switched");
                if (settled > 0.5) problems.Add($"the press frame and the second frame after it differ ({settled:F3}): not done in one frame");
                if (back > 0.5) problems.Add($"back to the start look, the picture differs ({back:F3}): something was not restored");
            }
            finally
            {
                foreach (var t in shots.Values) if (t != null) Destroy(t);
            }
            if (problems.Count > 0)
            {
                Finish(false, string.Join("; ", problems));
                while (true) yield return null; // BesaidTest must not go on to its own PASS
            }
            Say("PASS: " + (pinned ? "pinned: F7 changed nothing" : "switched on the press frame and back"));
        }

        private IEnumerator Shot(string name, Dictionary<string, Texture2D> into)
        {
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(texture.GetPixels32());
            rgb.Apply();
            Destroy(texture);
            var path = Path.Combine(_dir, name + ".png");
            File.WriteAllBytes(path, rgb.EncodeToPNG());
            into[name] = rgb;
            Say($"picture {name} {LiveLook.Label} frame {Time.frameCount}: {path}");
        }

        /// <summary>The mean absolute RGB difference of two pictures, 0-255 (as tools/compare-refs.py).</summary>
        internal static double Mean(Texture2D a, Texture2D b)
        {
            if (a.width != b.width || a.height != b.height) return 255;
            var pa = a.GetPixels32(); var pb = b.GetPixels32();
            long sum = 0;
            for (int i = 0; i < pa.Length; i++)
                sum += Math.Abs(pa[i].r - pb[i].r) + Math.Abs(pa[i].g - pb[i].g) + Math.Abs(pa[i].b - pb[i].b);
            return pa.Length == 0 ? 0 : sum / (3.0 * pa.Length);
        }

        // ---- cost ----------------------------------------------------------------------------------------------------

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name, 64); }
            catch (ArgumentException) { return default; }
        }

        private struct Sample { public int Frame; public bool Classic; public double Main, Wait, Loop, Render, Gpu, Gap; }

        private IEnumerator Cost(int presses)
        {
            while (!Late() && !FieldReady()) yield return null;
            if (Late()) { Finish(false, "the field never came"); yield break; }
            var host = GameHost.Instance!;
            if (GameSettings.Flag("live-look-campfire"))
            {
                var effects = EffectsRuntime.Instance; var fire = FireRuntime.Instance;
                if (effects == null || fire == null) { Finish(false, "no effects or fire runtime"); yield break; }
                yield return IntroFireSelfTest.EnterNewGameCampfire(host, effects, fire, Late);
                while (!Late() && !IntroFireSelfTest.CampfireInFrame(fire, out _)) yield return null;
                if (Late()) { Finish(false, "the campfire never came into view"); yield break; }
            }
            if (presses > 0 && LiveLook.Pinned) { Finish(false, "the press run needs a switchable look (no --look=)"); yield break; }
            var startLook = LiveLook.Parse(GameSettings.Arg("live-look-start"));
            if (startLook.HasValue && !LiveLook.Pinned) LiveLook.Set(startLook.Value, "cost start");
            string room = StateView3D.Instance?.MapLevel ?? "";
            // settle: the room's Remastered parts are built (grass, flora) before the first press
            double settle = Time.realtimeSinceStartupAsDouble + 4;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            // the player loop's own work (every update, the render submission, GC): what the bench calls main-thread work;
            // the frame time minus the named waits still holds the unnamed ones (Vulkan acquire, the compositor)
            var loop = Recorder(ProfilerCategory.Internal, "Main Thread");
            var present = Recorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var fpsWait = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            var render = Recorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            var samples = new List<Sample>(presses * 120);
            var pressFrames = new List<(int Frame, bool ToClassic)>();
            var timings = new FrameTiming[1];
            // --live-look-markers (diagnosis): every main-thread time marker, read on the frames near a press
            var markers = GameSettings.Flag("live-look-markers") ? Markers() : new List<(string Name, ProfilerRecorder R)>();
            var markerLines = new List<string>();
            string beforeMem = Memory(), beforeObjs = Objects();
            try
            {
                for (int i = 0; i <= presses && !Late(); i++)
                {
                    double next = Time.realtimeSinceStartupAsDouble + (presses == 0 ? SteadySeconds : 1.0);
                    while (Time.realtimeSinceStartupAsDouble < next)
                    {
                        yield return null;
                        // the recorders hold the frame before this one
                        double m = Last(main), w = Math.Max(Last(present), Last(gfxWait)) + Last(fpsWait);
                        double g = Last(gpu);
                        if (g <= 0)
                        {
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timings) > 0) g = timings[0].gpuFrameTime;
                        }
                        samples.Add(new Sample
                        {
                            Frame = Time.frameCount - 1, Classic = LiveLook.Classic, Main = m, Wait = w, Loop = Last(loop),
                            Render = Last(render), Gpu = g, Gap = Time.unscaledDeltaTime * 1000.0,
                        });
                        if (markers.Count > 0 && m - w > 12 && pressFrames.Count > 0 && Time.frameCount - 1 - pressFrames[pressFrames.Count - 1].Frame <= 6)
                            markerLines.Add(TopMarkers(markers, Time.frameCount - 1 - pressFrames[pressFrames.Count - 1].Frame, m - w));
                    }
                    if (i == presses) break;
                    Press(Key.F7);
                    yield return null;
                    pressFrames.Add((Time.frameCount, LiveLook.Classic));
                    Press();
                }
            }
            finally
            {
                foreach (var r in new[] { main, present, gfxWait, fpsWait, loop, render, gpu }) if (r.Valid) r.Dispose();
                foreach (var (_, r) in markers) if (r.Valid) r.Dispose();
                Application.targetFrameRate = 60;
            }
            var lines = new List<string>
            {
                $"room {room}, {Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName}, " +
                $"{pressFrames.Count} presses, uncapped, look {LiveLook.Label} {(LiveLook.Pinned ? "pinned" : "switchable")}",
                "before " + beforeMem,
                "after  " + Memory(),
                "before " + beforeObjs,
                "after  " + Objects(),
            };
            bool over = false;
            foreach (bool classic in new[] { false, true })
            {
                var steady = samples.FindAll(x => x.Classic == classic && !NearPress(x.Frame, pressFrames));
                lines.Add($"{(classic ? "Classic" : "Remastered")} steady: {Row(steady)}");
            }
            foreach (bool toClassic in new[] { true, false })
            {
                // the press frame's own work (main, render), and the GPU's over the press frame and the three after it
                // (its timings arrive a few frames late)
                var press = new List<Sample>();
                var window = new List<Sample>();
                foreach (var (frame, to) in pressFrames)
                {
                    if (to != toClassic) continue;
                    press.AddRange(samples.FindAll(x => x.Frame == frame));
                    var w = samples.FindAll(x => x.Frame >= frame && x.Frame <= frame + 3);
                    if (w.Count > 0) window.Add(MaxOf(w));
                }
                lines.Add($"press to {(toClassic ? "Classic" : "Remastered")}: frame {Row(press)}; worst of 4 frames {Row(window)}");
                foreach (var s in window) over |= s.Loop > 16 || s.Render > 16 || s.Gpu > 16;
            }
            // every frame over 16 ms, with its distance from the nearest press: a press's own cost or the scene's
            int slow = 0, slowSteady = 0, steadyCount = 0, workSlow = 0, workSlowSteady = 0;
            foreach (var x in samples)
            {
                bool near = NearPress(x.Frame, pressFrames);
                if (!near) steadyCount++;
                if (x.Loop <= 16 && x.Main - x.Wait <= 16 && x.Render <= 16 && x.Gpu <= 16) continue;
                if (!near) slowSteady++;
                if (x.Loop > 16 || x.Render > 16 || x.Gpu > 16) { workSlow++; if (!near) workSlowSteady++; }
                if (++slow > 40) continue;
                string at = "no press near";
                foreach (var (frame, to) in pressFrames)
                    if (Math.Abs(x.Frame - frame) <= 5) { at = $"press to {(to ? "Classic" : "Remastered")} {x.Frame - frame:+0;-0;+0}"; break; }
                lines.Add(FormattableString.Invariant(
                    $"slow frame {x.Frame} ({at}, {(x.Classic ? "Classic" : "Remastered")}): player loop {x.Loop:F3}, main minus named waits {x.Main - x.Wait:F3}, render {x.Render:F3}, GPU {x.Gpu:F3} ms"));
            }
            lines.Add($"frames over 16 ms of work (player loop, render, GPU): {workSlow} of {samples.Count}; away from presses {workSlowSteady} of {steadyCount}");
            lines.Add($"frames over 16 ms by any measure (also main minus named waits): {slow} of {samples.Count}; away from presses {slowSteady} of {steadyCount}");
            lines.AddRange(markerLines);
            File.WriteAllLines(Path.Combine(_dir, "cost.txt"), lines);
            foreach (var l in lines) Debug.Log("ffxu look cost: " + l);
            Finish(true, over ? "measured; a press window went over 16 ms (see cost.txt)" : "measured; every press window under 16 ms");
        }

        private static List<(string Name, ProfilerRecorder R)> Markers()
        {
            var list = new List<(string, ProfilerRecorder)>();
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            foreach (var h in handles)
            {
                var d = ProfilerRecorderHandle.GetDescription(h);
                if (d.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds) continue;
                var r = ProfilerRecorder.StartNew(d.Category, d.Name, 1,
                    ProfilerRecorderOptions.Default | ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
                if (r.Valid) list.Add((d.Name, r));
            }
            Say($"markers: {list.Count} main-thread time markers recorded");
            return list;
        }

        private static string TopMarkers(List<(string Name, ProfilerRecorder R)> markers, int after, double work)
        {
            var top = new List<(double Ms, string Name)>();
            foreach (var (name, r) in markers)
            {
                double ms = r.LastValue * 1e-6;
                if (ms >= 0.5) top.Add((ms, name));
            }
            top.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            var sb = new System.Text.StringBuilder(FormattableString.Invariant($"markers press +{after} (work {work:F1} ms):"));
            for (int i = 0; i < top.Count && i < 14; i++) sb.Append(FormattableString.Invariant($" {top[i].Name} {top[i].Ms:F2};"));
            return sb.ToString();
        }

        /// <summary>The memory in use now: the process's resident set, Unity's own and the graphics driver's.</summary>
        private static string Memory()
        {
            long rss = 0;
            try
            {
                foreach (var line in File.ReadAllLines("/proc/self/status"))
                    if (line.StartsWith("VmRSS:", StringComparison.Ordinal))
                        rss = long.Parse(line.Substring(6).Trim().Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture) * 1024;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }
            double Mb(long b) => b / (1024.0 * 1024.0);
            double unity = Mb(UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong());
            double driver = Mb(UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver());
            double managed = Mb(GC.GetTotalMemory(false));
            return FormattableString.Invariant(
                $"memory: process {Mb(rss):F1} MB resident, Unity allocated {unity:F1} MB, graphics driver {driver:F1} MB, managed {managed:F1} MB");
        }

        private static string Objects() =>
            $"objects: GameObjects {FindObjectsByType<GameObject>(FindObjectsSortMode.None).Length}, " +
            $"Materials {Resources.FindObjectsOfTypeAll<Material>().Length}, " +
            $"Meshes {Resources.FindObjectsOfTypeAll<Mesh>().Length}, LookPasses {LookPasses.Count}";

        // ---- awkward moments (review) --------------------------------------------------------------------------------

        private IEnumerator Awkward()
        {
            var problems = new List<string>();
            var errors = new List<string>();
            void OnLog(string msg, string stack, LogType type)
            {
                if (type is LogType.Exception or LogType.Error) errors.Add($"{type}: {msg}");
            }
            Application.logMessageReceived += OnLog;
            var shots = new Dictionary<string, Texture2D>();
            try
            {
                if (GameSettings.Arg("battle") is { } battleArg)
                {
                    while (!Late() && !(FieldReady() && GameHost.Instance?.View.Current is { World: { PlayerControl: true } })) yield return null;
                    if (Late()) { Finish(false, "field never gave control for battle"); yield break; }
                    var bp = battleArg.Split(',');
                    int f = int.Parse(bp[0], System.Globalization.CultureInfo.InvariantCulture);
                    int g = bp.Length > 1 ? int.Parse(bp[1], System.Globalization.CultureInfo.InvariantCulture) : 0;
                    int fm = bp.Length > 2 ? int.Parse(bp[2], System.Globalization.CultureInfo.InvariantCulture) : 0;
                    if (GameHost.Instance?.Game?.RequestBattle(f, g, fm) != true) { Finish(false, $"battle {battleArg} refused"); yield break; }
                    while (!Late() && !(GameHost.Instance is { Started: true } h && h.View.Current is { World: { Battle: true } }
                        && UI.Ui.Instance is { BattleHudShown: true })) yield return null;
                    if (Late()) { Finish(false, "battle never started"); yield break; }
                    double settle = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
                    Say("awkward battle: pressing F7 4 times mid-battle");
                    for (int i = 0; i < 4; i++)
                    {
                        bool before = LiveLook.Classic;
                        Press(Key.F7); yield return null; Press();
                        if (LiveLook.Classic == before) problems.Add($"battle press {i}: look did not flip");
                        for (int k = 0; k < 5; k++) yield return null;
                        if (i == 0) yield return Shot("awkward-battle-classic", shots);
                        if (i == 1) yield return Shot("awkward-battle-remastered", shots);
                    }
                }
                else
                {
                    while (!Late() && !(FieldReady() && UI.Ui.Instance?.Pause is { Warm: true }
                        && GameHost.Instance?.View.Current is { World: { PlayerControl: true } })) yield return null;
                    if (Late()) { Finish(false, "field never became ready"); yield break; }
                    double settle = Time.realtimeSinceStartupAsDouble + 1.0;
                    while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
                    var ui = UI.Ui.Instance!;

                    // 1) Esc menu (Settings > Graphics)
                    Press(Key.F10); yield return null; Press();
                    double wait = Time.realtimeSinceStartupAsDouble + 5.0;
                    while (!ui.Pause.Blocking && Time.realtimeSinceStartupAsDouble < wait) yield return null;
                    if (!ui.Pause.Blocking) problems.Add("F10 did not open Settings");
                    else
                    {
                        ui.Pause.Options.SetCategory(UI.OptionsPanel.GraphicsPage);
                        for (int k = 0; k < 5; k++) yield return null;
                        Press(Key.F7); yield return null; Press();
                        if (!LiveLook.Classic) problems.Add("Esc/Settings: F7 did not switch to Classic");
                        if (!ui.Pause.Options.TryRowTextForTest(UI.OptionsPanel.GraphicsPage, "Look", out string txt1) || !txt1.Contains("Classic"))
                            problems.Add($"Esc/Settings: Look row did not update to Classic ({txt1})");
                        for (int k = 0; k < 4; k++) yield return null;
                        yield return Shot("awkward-esc-classic", shots);

                        Press(Key.F7); yield return null; Press();
                        if (LiveLook.Classic) problems.Add("Esc/Settings: second F7 did not switch back to Remastered");
                        if (!ui.Pause.Options.TryRowTextForTest(UI.OptionsPanel.GraphicsPage, "Look", out string txt2) || !txt2.Contains("Remastered"))
                            problems.Add($"Esc/Settings: Look row did not update to Remastered ({txt2})");
                        for (int k = 0; k < 4; k++) yield return null;
                        yield return Shot("awkward-esc-remastered", shots);

                        Press(Key.Escape); yield return null; Press();
                        wait = Time.realtimeSinceStartupAsDouble + 5.0;
                        while (ui.Pause.Blocking && Time.realtimeSinceStartupAsDouble < wait) yield return null;
                        if (ui.Pause.Blocking) problems.Add("Esc did not close Settings");
                    }

                    // 2) Field menu (Triangle = V; hold long enough for the 30 Hz game to sample)
                    double pauseAfterEsc = Time.realtimeSinceStartupAsDouble + 0.3;
                    while (Time.realtimeSinceStartupAsDouble < pauseAfterEsc) yield return null;
                    Press(Key.V);
                    double holdV = Time.realtimeSinceStartupAsDouble + 0.25;
                    while (Time.realtimeSinceStartupAsDouble < holdV) yield return null;
                    Press();
                    wait = Time.realtimeSinceStartupAsDouble + 5.0;
                    while (!ui.FieldBackdropOpen && Time.realtimeSinceStartupAsDouble < wait) yield return null;
                    if (!ui.FieldBackdropOpen) problems.Add("V did not open field menu backdrop");
                    else
                    {
                        double glassSettle = Time.realtimeSinceStartupAsDouble + 0.35;
                        while (Time.realtimeSinceStartupAsDouble < glassSettle) yield return null;
                        Press(Key.F7); yield return null; Press();
                        yield return new WaitForEndOfFrame(); // let Ui.LateUpdate tick FieldMenuBackdrop on the press frame
                        if (!LiveLook.Classic) problems.Add("field menu: F7 did not switch to Classic");
                        if (ui.FieldBackdropOpen) problems.Add("field menu: backdrop stayed open in Classic");
                        for (int k = 0; k < 3; k++) yield return null;
                        yield return Shot("awkward-fieldmenu-classic", shots);

                        Press(Key.F7); yield return null; Press();
                        yield return new WaitForEndOfFrame();
                        if (LiveLook.Classic) problems.Add("field menu: second F7 did not switch back to Remastered");
                        if (!ui.FieldBackdropOpen) problems.Add("field menu: backdrop did not return in Remastered");
                        double backSettle = Time.realtimeSinceStartupAsDouble + 0.35;
                        while (Time.realtimeSinceStartupAsDouble < backSettle) yield return null;
                        yield return Shot("awkward-fieldmenu-remastered", shots);
                    }
                }
                if (errors.Count > 0) problems.Add($"errors/exceptions: {string.Join(" | ", errors)}");
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                foreach (var t in shots.Values) if (t != null) Destroy(t);
            }
            Finish(problems.Count == 0, problems.Count == 0 ? "awkward moments ok" : string.Join("; ", problems));
        }

        private bool Late() => Time.realtimeSinceStartupAsDouble > _deadline - 5;

        private static bool FieldReady()
        {
            var host = GameHost.Instance; var world = StateView3D.Instance;
            return host is { Started: true } && host.View.Current is { } s && world != null && !s.World.MapChange
                && MapPrefetch.IsMapLevel(s.World.Level) && world.MapLevel == s.World.Level && world.ModelsPending == 0
                // a dev save loads behind the title's own rooms: wait for its room (the campfire run starts there)
                && (GameSettings.Flag("live-look-campfire") || !s.World.Level.Contains("/titl/"));
        }

        private static double Last(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : 0;

        private static bool NearPress(int frame, List<(int Frame, bool ToClassic)> presses)
        {
            foreach (var p in presses) if (frame >= p.Frame - 1 && frame <= p.Frame + 5) return true;
            return false;
        }

        private static Sample MaxOf(List<Sample> w)
        {
            var m = new Sample { Frame = w[0].Frame, Classic = w[0].Classic };
            foreach (var s in w)
            {
                if (s.Main - s.Wait > m.Main - m.Wait) { m.Main = s.Main; m.Wait = s.Wait; }
                m.Loop = Math.Max(m.Loop, s.Loop);
                m.Render = Math.Max(m.Render, s.Render); m.Gpu = Math.Max(m.Gpu, s.Gpu); m.Gap = Math.Max(m.Gap, s.Gap);
            }
            return m;
        }

        private static string Row(List<Sample> s) =>
            $"player loop {Stat(s, x => x.Loop)}, main minus named waits {Stat(s, x => x.Main - x.Wait)}, render {Stat(s, x => x.Render)}, GPU {Stat(s, x => x.Gpu)}, " +
            $"between frames {Stat(s, x => x.Gap)}";

        private static string Stat(List<Sample> samples, Func<Sample, double> pick)
        {
            var v = new List<double>(samples.Count);
            foreach (var s in samples) { double x = pick(s); if (x > 0) v.Add(x); }
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0; foreach (var x in v) sum += x;
            double P(double q) => v[Math.Min(v.Count - 1, (int)(v.Count * q))];
            return FormattableString.Invariant($"mean {sum / v.Count:F3} / p95 {P(.95):F3} / p99 {P(.99):F3} / max {v[v.Count - 1]:F3} ms (n={v.Count})");
        }
    }
}
