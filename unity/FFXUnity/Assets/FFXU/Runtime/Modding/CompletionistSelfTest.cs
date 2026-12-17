// FFXU (lane B400, completionist): live self-check for the bundled completionist mod: its Esc › Mods action opens
// the checklist over the Esc menu (the title reads the save's done count), a click unfolds a group row (the members
// appear), the drawn title is logged for a reviewer who cannot read the pictures, and the cost of a second with
// the window open (main-thread work minus waits, render thread, GPU). Pictures 01-checklist-folded and
// 02-checklist-open go to <data>/completionist-shots (or --completionist-shots=DIR). The NavMap window's pictures
// come from --selftest-airship-lang --airship-rows (no overrides there, so the bundled mod loads as shipped).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    internal sealed class CompletionistSelfTest : MonoBehaviour
    {
        private const string ModId = "completionist";
        private const double StallSeconds = 6.0;

        private string _shots = "";
        private bool _started;
        private int _costSeconds;
        private Mouse _mouse;
        private readonly SelfTestInput _input = new SelfTestInput("FFXU virtual completionist keyboard");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-completionist")) return;
            var test = new GameObject("Completionist check").AddComponent<CompletionistSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            string shots = GameSettings.Arg("completionist-shots");
            test._shots = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "completionist-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            test._costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("completionist-cost", 0)));
            Directory.CreateDirectory(test._shots);
        }

        private void OnDestroy()
        {
            _input.Dispose();
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; }
        }

        private void Update()
        {
            // One run only (the ModsSelfTest guard): an unguarded start would run a new flow every frame, and the
            // parallel flows' open/close action toggles would fight each other.
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);

            // 1. The field, and the bundled mod running with its action published.
            double since = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "no field control"); yield break; }
                bool ready = Ui.Instance is { Pause: { Warm: true } } && host.View.Current is { } s && s.Save.Valid
                    && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu
                    && ModRuntime.Instance is { } rt && rt.Host.Find(ModId) is { Running: true };
                if (ready) { if (since < 0) since = now; if (now - since > 1.0) break; }
                else since = -1;
                yield return null;
            }
            var mods = ModRuntime.Instance;
            Log($"field ready: map {host.View.Current.World.Map:x}, screen {Screen.width}x{Screen.height}, "
                + $"look={(Runtime.Looks.LiveLook.Classic ? "classic" : "remastered")}");

            // 2. FFXU's Esc menu opens first: the checklist is a "pc_menu" window (API 35), at home over the Esc menu
            //    alone (the same home as jecht-spheres' checklist; over the field it stays hidden by design). The
            //    action itself is the Mods page's own call path (a click on its row runs the same action; B290).
            yield return _input.TapAndWait(Key.Escape, () => Ui.Instance is { Pause: { Blocking: true } }, 5.0);
            if (Ui.Instance is not { Pause: { Blocking: true } }) { Finish(false, "Escape did not open the menu"); yield break; }
            string err = mods.Host.RunAction(ModId, "checklist");
            if (err != null) { Finish(false, $"Esc › Mods 'Checklist' refused: {err}"); yield break; }
            yield return Wait(() => mods.IsWindowShown(ModId, ModId), StallSeconds);
            if (!mods.IsWindowShown(ModId, ModId)) { Finish(false, "the checklist window did not open"); yield break; }
            yield return WaitSeconds(0.7);
            Log($"checklist folded: title '{mods.DrawnTitle(ModId, ModId)}'");
            yield return Shot("01-checklist-folded");

            // 3. A click on the first row (the Al Bhed Primers group header) unfolds it; the members appear. The
            //    unfold is the list's on_select (a click on a row, not a title fold mark: this window has none),
            //    and the mod logs it — the same evidence style as its NavMap region lines.
            var win = mods.Window(ModId, ModId);
            if (!mods.ScreenPoint(win, 0, 1, out var at))
            { Finish(false, "the checklist's first row is not on screen"); yield break; }
            yield return Click(at);
            var unfolded = false;
            yield return Wait(() => unfolded = mods.Logs.Exists(s => s.Contains("checklist group 1 unfolded")), StallSeconds);
            if (!unfolded)
            { Finish(false, $"the click did not unfold the first group (picked: {mods.PickedAt(at)})"); yield break; }
            yield return WaitSeconds(0.4);
            Log("checklist open: first row unfolded");
            yield return Shot("02-checklist-open");

            // 4. The cost of a second with the window open (main-thread work minus waits, render, GPU).
            string cost = "";
            if (_costSeconds > 0) { yield return MeasureCost(_costSeconds, s => cost = s); if (cost.StartsWith("fail:", StringComparison.Ordinal)) { Finish(false, cost[5..]); yield break; } }

            // 5. The action shuts the window again (a player's second press).
            err = mods.Host.RunAction(ModId, "checklist");
            if (err != null) { Finish(false, $"Esc › Mods 'Close the checklist' refused: {err}"); yield break; }
            yield return Wait(() => !mods.IsWindowShown(ModId, ModId), StallSeconds);
            if (mods.IsWindowShown(ModId, ModId)) { Finish(false, "the action did not close the checklist"); yield break; }

            Finish(true, "checklist opens, folds, closes" + (cost.Length > 0 ? "; cost: " + cost : ""));
        }

        /// <summary>One left click at <paramref name="at"/> with a virtual mouse (the ModsSelfTest pattern).</summary>
        private IEnumerator Click(Vector2 at)
        {
            if (_mouse == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _mouse = InputSystem.AddDevice<Mouse>("FFXU virtual completionist mouse");
                for (int i = 0; i < 3; i++) yield return null;
            }
            _mouse.MakeCurrent();
            for (int k = 3; k >= 0; k--)
            {
                InputSystem.QueueStateEvent(_mouse, new MouseState { position = at + new Vector2(k * 10, 0), delta = new Vector2(-10, 0) });
                for (int i = 0; i < 2; i++) yield return null;
            }
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at }.WithButton(MouseButton.Left, true));
            for (int i = 0; i < 4; i++) yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at });
            for (int i = 0; i < 2; i++) yield return null;
        }

        /// <summary>S seconds with the window open: the frame's main-thread work minus waits (the gap reported beside
        /// it), render thread and GPU, mean + p95 (the rule: cite work, not the gap).</summary>
        private IEnumerator MeasureCost(int seconds, Action<string> done)
        {
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            try
            {
                double warm = Time.realtimeSinceStartupAsDouble + 1.5;
                while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                var work = new List<double>(4096); var renderMs = new List<double>(4096); var gpuMs = new List<double>(4096);
                var gap = new List<double>(4096);
                double end = Time.realtimeSinceStartupAsDouble + seconds;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    yield return null;
                    gap.Add(Time.unscaledDeltaTime * 1000.0);
                    double m = Ms(main);
                    if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                    double r = Ms(render); if (r > 0) renderMs.Add(r);
                    double g = Ms(gpu); if (g > 0) gpuMs.Add(g);
                }
                string line = $"window open {seconds}s ({gap.Count} frames): mainWork {Stat(work, "ms")}, "
                    + $"render {Stat(renderMs, "ms")}, gpu {Stat(gpuMs, "ms")}; gap {Stat(gap, "ms")}";
                Log("cost " + line);
                done(line);
            }
            finally
            {
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
            }
        }

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private static string Stat(List<double> values, string unit)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            foreach (var v in values) sum += v;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * .95))];
            string f = unit == "ms" ? "F3" : "F0";
            return $"mean {(sum / values.Count).ToString(f, CultureInfo.InvariantCulture)} {unit} / p95 {p95.ToString(f, CultureInfo.InvariantCulture)} {unit}";
        }

        private IEnumerator Shot(string name)
        {
            yield return WaitFrames(3);
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            yield return WaitFrames(4);
            Log($"picture {name}: {file}");
        }

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private static IEnumerator Wait(Func<bool> done, double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (!done() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private static void Log(string text) => Debug.Log("ffx selftest completionist: " + text);

        private void Finish(bool ok, string why)
        {
            Debug.Log($"ffx selftest completionist: {(ok ? "PASS" : "FAIL")}: {why}");
            enabled = false;
            // The player stops itself (the ModsSelfTest/AirshipHelperSelfTest rule): without the quit, the wrapper's
            // 300 s cap would be the exit path and the step's own result would be lost in a timeout.
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
