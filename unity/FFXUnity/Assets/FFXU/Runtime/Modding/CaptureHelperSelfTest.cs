// FFXU (lane B291, capture-helper): live self-check for mod API 13 and the bundled capture-helper Lua mod.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-capture-helper=capture|no-capture --devsave=N --battle=F,G,N --mods --assume-focus
    /// [--give-capture=CHR[,CHR...]] [--capture-shots=DIR] [--capture-shot-tag=NAME] [--capture-cost=S]</c>: isolates
    /// the bundled <c>capture-helper</c> mod (copied with <c>enabled = true</c>) and checks, in the battle asked for:
    /// <list type="bullet">
    /// <item><c>capture</c>: Capture is put on the weapons of <c>--give-capture</c> (default 0) before the battle (the
    /// native side allows it only in this check). The first three must read ready, and exactly the living enemies that
    /// are arena fiends under 10 captures must show a <c>cap&lt;index&gt;</c> label (picture <c>TAG.png</c>).</item>
    /// <item><c>no-capture</c>: no grant; the first three must read not ready and no label is shown.</item>
    /// <item><c>--capture-cost=S</c> (either mode): S seconds each of the mod off, on, off, on in the battle: the
    /// mods' own time and allocations, main-thread work minus waits, render thread and GPU (mean, p95, p99).</item>
    /// </list>
    /// </summary>
    internal sealed class CaptureHelperSelfTest : MonoBehaviour
    {
        private const string ModId = "capture-helper";
        private const string BossBarsId = "boss-bars";
        private const string EncountersId = "encounters";

        private string _mode = "";
        private string _folder = "", _bundled = "", _stores = "", _shots = "", _shotTag = "";
        private int _costSeconds;
        private bool _withBossBars, _withEncounters, _fieldShot, _forceClassic;
        private bool _started, _finish;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-capture-helper") is not { Length: > 0 } mode) return;
            var test = new GameObject("Capture helper check").AddComponent<CaptureHelperSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._mode = mode.Trim().ToLowerInvariant();
            test._folder = Path.Combine(Paths.Data, "selftest-capture-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-capture-bundled");
            test._stores = Path.Combine(Paths.Data, "selftest-capture-stores");
            string shotsArg = GameSettings.Arg("capture-shots");
            test._shots = string.IsNullOrEmpty(shotsArg)
                ? Path.Combine(Paths.Data, "capture-shots")
                : Path.IsPathRooted(shotsArg) ? shotsArg : Path.Combine(Paths.Data, shotsArg);
            test._shotTag = GameSettings.Arg("capture-shot-tag") ?? "";
            test._costSeconds = GameSettings.Int("capture-cost", 0);
            var cmdArgs = Environment.GetCommandLineArgs();
            test._withBossBars = GameSettings.HasFlag(cmdArgs, "capture-with-boss-bars");
            test._withEncounters = GameSettings.HasFlag(cmdArgs, "capture-with-encounters");
            test._fieldShot = GameSettings.HasFlag(cmdArgs, "capture-field-shot");
            test._forceClassic = GameSettings.HasFlag(cmdArgs, "capture-classic");
            try { test.PrepareFolders(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the capture-helper mod folder: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = test._stores;
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                if (!file.EndsWith(".meta", StringComparison.Ordinal))
                    File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
            foreach (var sub in Directory.GetDirectories(src))
                CopyDir(sub, Path.Combine(dst, Path.GetFileName(sub)));
        }

        private void CopyBundledEnabled(string id, bool requireDisabled)
        {
            string src = Path.Combine(Application.streamingAssetsPath, "mods", id);
            if (!Directory.Exists(src)) throw new IOException($"missing bundled mod folder {src}");
            string dst = Path.Combine(_bundled, id);
            CopyDir(src, dst);
            string toml = Path.Combine(dst, "mod.toml");
            if (File.Exists(toml))
            {
                string text = File.ReadAllText(toml);
                if (requireDisabled && !text.Contains("enabled = false"))
                    throw new IOException($"the bundled {id}'s mod.toml lacks 'enabled = false'");
                if (text.Contains("enabled = false"))
                    File.WriteAllText(toml, text.Replace("enabled = false", "enabled = true"));
            }
        }

        private void PrepareFolders()
        {
            foreach (var dir in new[] { _folder, _bundled, _stores })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shots);
            CopyBundledEnabled(ModId, requireDisabled: true);
            if (_withBossBars) CopyBundledEnabled(BossBarsId, requireDisabled: false);
            if (_withEncounters) CopyBundledEnabled(EncountersId, requireDisabled: false);
        }

        private void Update()
        {
            if (_started || _finish || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private static bool HasCaptureRow(ModWindow w, int arenaId, int index)
        {
            if (w == null) return false;
            string id = arenaId >= 0 ? "a" + arenaId : "i" + index;
            for (int i = 0; i < w.Count; i++)
                if (string.Equals(w.Items[i].Id, id, StringComparison.Ordinal)) return true;
            return false;
        }

        private static string Describe(ModRuntime mods)
        {
            var s = mods.State;
            var cap = mods.Window(ModId, "capture");
            var enemies = new List<string>();
            foreach (var b in s.Battlers)
                if (b.Enemy)
                    enemies.Add($"#{b.Index}(arena={b.ArenaId},captures={b.Captures},dead={b.Dead},row={(HasCaptureRow(cap, b.ArenaId, b.Index) ? "yes" : "no")})");
            return $"battle={s.Battle} known={s.ArenaKnown} ready={s.CaptureReady} members=[{string.Join(",", s.CaptureMembers)}] "
                + $"weapons=[{string.Join(",", s.CaptureWeapons)}] enemies=[{string.Join(", ", enemies)}] shown={mods.WindowsShown}";
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            for (int i = 0; i < 6; i++) yield return null;
            Debug.Log($"ffx selftest capture-helper: picture {name}: {file}");
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            if (_mode != "capture" && _mode != "no-capture") { Finish(false, $"unknown mode '{_mode}' (use capture or no-capture)"); yield break; }
            if (_forceClassic) FFXU.Runtime.Looks.LiveLook.Set(true, "selftest-capture-helper");

            ModRuntime mods = null;
            double modWait = Time.realtimeSinceStartupAsDouble;
            while (mods == null || !mods.On || mods.Host.Find(ModId) == null)
            {
                if (Time.realtimeSinceStartupAsDouble - modWait > 15) { Finish(false, $"capture-helper never loaded (loader on: {mods?.On})"); yield break; }
                yield return null;
                mods = ModRuntime.Instance;
            }
            var mod = mods.Host.Find(ModId);
            if (!mod.Running) { Finish(false, "capture-helper failed: " + mod.Error); yield break; }
            Debug.Log("ffx selftest capture-helper: mod loaded and running");

            if (GameSettings.Arg("battle") is not { Length: > 0 } battleArg) { Finish(false, "--battle=F,G,N is needed"); yield break; }
            string[] parts = battleArg.Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n))
            { Finish(false, $"bad --battle={battleArg}"); yield break; }

            double readySince = -1, fieldWait = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - fieldWait > 120) { Finish(false, "the field never gave control: " + Describe(mods)); yield break; }
                if (host.View.Current is { } fs && fs.World.Map != 0 && !fs.World.MapChange && !fs.World.Battle
                    && fs.World.PlayerControl && !fs.Menus.EscMenu && fs.Messages.Count == 0)
                {
                    if (readySince < 0) readySince = now;
                    if (now - readySince > 1.2) break;
                }
                else readySince = -1;
                yield return null;
            }
            // Outside battle the first three are the front line; no capture weapon on any developer save.
            Debug.Log("ffx selftest capture-helper: field: " + Describe(mods));
            if (FFXU.Interop.FfxGame.MissingNative is { Length: > 0 } missing) { Finish(false, missing); yield break; }
            if (!mods.State.ArenaKnown) { Finish(false, "the arena list was not read in the field: " + Describe(mods)); yield break; }
            if (_fieldShot)
            {
                for (int i = 0; i < 15; i++) yield return null;
                yield return Shot((string.IsNullOrEmpty(_shotTag) ? _mode : _shotTag) + "-field");
            }

            if (_mode == "capture")
            {
                var chrs = new List<byte>();
                foreach (var c in (GameSettings.Arg("give-capture") ?? "0").Split(','))
                {
                    if (!byte.TryParse(c.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte chr) || chr > 17)
                    { Finish(false, $"--give-capture: '{c}' is not a character 0-17"); yield break; }
                    chrs.Add(chr);
                }
                if (!host.Game.SelfCheckGiveCapture(chrs.ToArray()))
                {
                    string why = FFXU.Interop.FfxGame.MissingNative is { Length: > 0 } m ? m : host.Game.LastError;
                    Finish(false, "Capture refused: " + why);
                    yield break;
                }
            }
            if (!host.Game.RequestBattle(f, g, n)) { Finish(false, $"RequestBattle({f},{g},{n}) refused: {host.Game.LastError}"); yield break; }
            Debug.Log($"ffx selftest capture-helper: requested battle {f},{g},{n}");

            double battleStart = Time.realtimeSinceStartupAsDouble;
            while (!(host.View.Current is { } s && s.World.Battle && BattleData.Shared.View.InBattle && s.Menus.BattleWindow != 0))
            {
                if (Time.realtimeSinceStartupAsDouble - battleStart > 60 || Time.realtimeSinceStartupAsDouble > deadline)
                { Finish(false, "the battle never reached its command window: " + Describe(mods)); yield break; }
                yield return null;
            }
            for (int i = 0; i < 20; i++) yield return null;
            foreach (var line in host.Game.RequestResults()) Debug.Log("ffx selftest capture-helper: native: " + line);
            Debug.Log("ffx selftest capture-helper: battle ready: " + Describe(mods));

            if (!_withBossBars && !_withEncounters && (mods.Host.Handles(ModEvent.Update) || mods.Host.Handles(ModEvent.Frame)))
            { Finish(false, "capture-helper still holds an update or frame handler"); yield break; }

            bool wantReady = _mode == "capture";
            if (mods.State.CaptureReady != wantReady)
            { Finish(false, $"expected ready={wantReady}: " + Describe(mods)); yield break; }
            var capWin = mods.Window(ModId, "capture");
            int enemies = 0, labels = 0, arena = 0;
            foreach (var b in mods.State.Battlers)
            {
                if (!b.Enemy) continue;
                enemies++;
                if (b.ArenaId >= 0) arena++;
                bool want = wantReady && !b.Dead && b.ArenaId >= 0 && b.Captures < FFXU.Interop.FfxGame.CaptureMax;
                bool has = HasCaptureRow(capWin, b.ArenaId, b.Index);
                if (want != has) { Finish(false, $"enemy #{b.Index}: capture row {(has ? "shown" : "missing")}: " + Describe(mods)); yield break; }
                if (has) labels++;
            }
            if (enemies == 0) { Finish(false, "no enemies in the battle"); yield break; }
            if (wantReady && (capWin == null || labels == 0)) { Finish(false, "no capture panel shown (no arena fiend under 10 in this battle?): " + Describe(mods)); yield break; }
            if (!wantReady && capWin != null) { Finish(false, "capture panel shown without a capture weapon: " + Describe(mods)); yield break; }
            yield return Shot(string.IsNullOrEmpty(_shotTag) ? _mode : _shotTag);

            var costLines = new List<string>();
            if (_costSeconds > 0)
            {
                yield return MeasureCost(mods, Math.Max(2, _costSeconds), wantReady, costLines);
                if (_finish) yield break;
            }
            Finish(true, $"{_mode} ok ({enemies} enemies, {arena} arena fiends, {labels} labels): {Describe(mods)}"
                + (costLines.Count > 0 ? " | cost " + string.Join(" | ", costLines) : ""));
        }

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator MeasureCost(ModRuntime mods, int seconds, bool labels, List<string> lines)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            try
            {
                // Only this mod goes off and on (the loader and the other mods keep running): the difference is its own.
                foreach (var (name, on) in new[] { ("off-1", false), ("on-1", true), ("off-2", false), ("on-2", true) })
                {
                    mods.Host.SetEnabled(ModId, on);
                    double warm = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                    bool running = mods.Host.Find(ModId) is { Running: true };
                    if (on != running) { Finish(false, $"cost {name}: capture-helper running={running}"); yield break; }
                    if (on && labels && mods.WindowsShown == 0) { Finish(false, $"cost {name}: no label shown: {Describe(mods)}"); yield break; }
                    var gap = new List<double>(8192); var work = new List<double>(8192); var renderMs = new List<double>(8192);
                    var gpuMs = new List<double>(8192); var modMs = new List<double>(8192); var modBytes = new List<double>(8192);
                    var gcBytes = new List<double>(8192);
                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = Ms(main);
                        if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                        double r = Ms(render);
                        if (r > 0) renderMs.Add(r);
                        double gg = Ms(gpu);
                        if (gg > 0) gpuMs.Add(gg);
                        modMs.Add(mods.LastFrameTicks * 1000.0 / Stopwatch.Frequency);
                        if (mods.LastFrameBytes >= 0) modBytes.Add(mods.LastFrameBytes);
                        if (gcKnown)
                        {
                            long gcNow = AllocCounter.TotalBytes();
                            if (gcNow >= gcLast) { gcBytes.Add(gcNow - gcLast); gcLast = gcNow; }
                            else gcKnown = false;
                        }
                    }
                    string line = $"{name} (frames {gap.Count}, labels {mods.WindowsShown}): mods {Stat(modMs, "ms")}, mods alloc {Stat(modBytes, "B")}, "
                        + (gcKnown ? $"frame GC alloc {Stat(gcBytes, "B")}" : AllocCounter.NotMeasurable)
                        + $", mainWork {Stat(work, "ms")}, render {Stat(renderMs, "ms")}, gpu {Stat(gpuMs, "ms")}; gap {Stat(gap, "ms")} "
                        + $"({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})";
                    lines.Add(line);
                    Debug.Log("ffx selftest capture-helper: cost " + line);
                }
            }
            finally
            {
                mods.Host.SetEnabled(ModId, true);
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
                Application.targetFrameRate = 60;
            }
        }

        private static string Stat(List<double> values, string unit)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            foreach (var v in values) sum += v;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * .95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * .99))];
            string f = unit == "ms" ? "F3" : "F0";
            return $"mean {(sum / values.Count).ToString(f, CultureInfo.InvariantCulture)} {unit} / p95 {p95.ToString(f, CultureInfo.InvariantCulture)} / p99 {p99.ToString(f, CultureInfo.InvariantCulture)}";
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-capture-helper: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
