#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Effects;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime.Looks.Underwater
{
    /// <summary>
    /// Lane R8: <c>--selftest-underwater</c>, the live check of the underwater look.
    /// <list type="bullet">
    /// <item><c>--devsave=N</c>: starts an underwater fight from the field (Besaid's, 3,0,0, from developer save 7; lane
    /// B93: <c>--battle=F,G,N</c> another, e.g. Sinspawn Echuilles, 9,1,0, from developer save 12) and checks it there.</item>
    /// <item><c>--loadpack=SAVE</c> (the owner's save 30): walks forward into Baaj's water (<c>--underwater-walk=MS</c>,
    /// 16 s by default) and checks it there.</item>
    /// </list>
    /// Once under water (the game's overlay drawn) it waits <c>--underwater-settle=MS</c> (1.5 s), then over
    /// <c>--underwater-seconds=S</c> (4 s) checks that:
    /// <list type="bullet">
    /// <item>with the look on (Remastered, <c>--underwater=on</c>), the overlay's draws are left out, the look is at full
    /// strength, and its clock moves with the game: no frame repeats the last one's time while the game advances,
    /// and no frame jumps more than two of the game's updates;</item>
    /// <item>with it off (<c>--underwater=off</c>) or under <c>--look=classic</c>, the overlay draws and the look is
    /// not drawn (<c>--underwater-expect=off</c>);</item>
    /// <item>while the game is paused (half a second, at the end), the look's clock holds still.</item>
    /// </list>
    /// Lane B93: <c>--underwater-dry=MAP</c> (with <c>--devsave=N</c>) warps to a room that must stay dry (Kilika's inn,
    /// map 152, and tavern, 151, whose field flags read wet with nothing of the game's under water drawn) and checks over
    /// <c>--underwater-seconds</c> that the look stays at 0 and no overlay is left out; pictures as below.
    /// <c>--shot-dir=DIR</c> writes <c>--shots=N</c> pictures (default 3) a second apart; <c>--underwater-clip=N</c>
    /// writes N pictures, one per frame at a 60 fps cap (encode them at 60 fps); writing a picture a frame stalls the
    /// frames, so the jump check is reported but not judged then (use <c>--selftest-game-frames</c> for a clip). Stuck for 5 s anywhere: it fails and
    /// says where. <c>--underwater-cost=S</c> then measures the look's cost: S seconds a phase, uncapped, Off, R8's look,
    /// the Clear look, Atmospheric, twice over (lane B93), each phase's work (RULES: the main thread less its waits,
    /// the render thread and the GPU, mean, p95 and p99), with the time between frames beside it (run it with
    /// <c>--exclusive</c>). Exits 0 on PASS.
    /// </summary>
    internal sealed class UnderwaterSelfTest : MonoBehaviour
    {
        internal static bool Wanted => GameSettings.Flag("selftest-underwater");

        private const int Up = 0xc8, Enter = 0x1c, F2 = 0x3c;
        private readonly bool _expectOff = GameSettings.Arg("underwater-expect") == "off" || Looks.LiveLook.Classic;
        private readonly double _walk = GameSettings.Int("underwater-walk", 16000) / 1000.0;
        private readonly double _settle = GameSettings.Int("underwater-settle", 1500) / 1000.0;
        private readonly double _seconds = Mathf.Max(1, GameSettings.Int("underwater-seconds", 4));
        private readonly double _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 200);
        private readonly string? _dir = GameSettings.Arg("shot-dir");
        private readonly int _shots = Mathf.Clamp(GameSettings.Int("shots", 3), 0, 60);
        private readonly int _clip = Mathf.Clamp(GameSettings.Int("underwater-clip", 0), 0, 1200);
        // lane B93: a dry room to warp to (map id), checked for no look at all
        private readonly int _dry = GameSettings.Int("underwater-dry", 0);
        private readonly bool _battle = GameSettings.Int("devsave", 0) > 0 && GameSettings.Int("underwater-dry", 0) <= 0;
        private int _dryFrames, _dryLookFrames, _dryHiddenFrames;
        private string _dryWhy = "";
        // lane B93: the fight to start (field, group, formation); Besaid's by default, on map 70
        private readonly int[]? _battleArg = ParseBattle(GameSettings.Arg("battle"));
        private static int[]? ParseBattle(string? arg)
        {
            var parts = arg?.Split(',');
            if (parts == null || parts.Length != 3) return null;
            var v = new int[3];
            for (int i = 0; i < 3; i++) if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return null;
            return v;
        }
        private readonly int _cost = Mathf.Clamp(GameSettings.Int("underwater-cost", 0), 0, 60);
        private string _costLine = "";

        private int _phase;
        private double _phaseAt, _lastInput, _lastProgressAt;
        private long _lastProgress = -1;
        private bool _held, _done;
        // the measure
        private int _frames, _repeats, _jumps, _hiddenFrames, _shownFrames, _overlayFrames, _fullFrames, _taken;
        private double _lastClock = double.NaN, _maxStep, _pausedDrift;
        private long _lastUpdate = -1;

        private void Start()
        {
            if (_dry > 0) { Debug.Log($"ffx selftest underwater: the dry room {_dry}, expecting no look"); return; }
            if (_clip > 0) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; }
            Debug.Log($"ffx selftest underwater: {(_battle ? "the underwater fight" : "the field walk")}, expecting the look {(_expectOff ? "off" : "on")}");
        }

        private void LateUpdate()
        {
            if (_done) return;
            var host = GameHost.Instance;
            var runtime = UnderwaterRuntime.Instance;
            var s = host?.View?.Current;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now > _deadline) { Finish(false, $"timed out in phase {_phase}"); return; }
            if (host?.Game == null || s == null) return;
            // stuck: the game's update count has not moved for 5 s (except while this test pauses it)
            if (s.Update != _lastProgress) { _lastProgress = s.Update; _lastProgressAt = now; }
            else if (_phase < 3 && now - _lastProgressAt > 5) { Finish(false, $"stuck at update {s.Update} in phase {_phase} (map {s.World.Map}, level {s.World.Level})"); return; }
            var fx = EffectsRuntime.Instance;
            int overlay = fx?.Draw.UnderwaterDraws ?? 0;
            if (_dry > 0) { Dry(host, s, fx, runtime, overlay, now); return; }
            switch (_phase)
            {
                case 0: // get under water
                    if (_battle)
                    {
                        if ((_battleArg == null && s.World.Map != 70) || (!s.World.Battle && !s.World.PlayerControl)) return;
                        if (!s.World.Battle)
                        {
                            if (now - _lastInput > 1)
                            {
                                _lastInput = now;
                                var b = _battleArg ?? new[] { 3, 0, 0 };
                                host.Game.RequestBattle(b[0], b[1], b[2]);
                            }
                            return;
                        }
                        // keep the fight from ending while it is measured: the game's own power-up only, no auto-battle
                        if (!s.Boosters.Powerup && now - _lastInput > .6) { _lastInput = now; host.TapUpdates(F2, 3); }
                    }
                    else
                    {
                        bool hold = now - _phaseAt < _walk && s.World.PlayerControl;
                        if (_phaseAt == 0) _phaseAt = now;
                        if (hold != _held) { _held = hold; host.Game.ScanInput(Up, hold); }
                        if (!s.World.PlayerControl && now - _lastInput > .6) { _lastInput = now; host.TapUpdates(Enter, 2); }
                    }
                    if (overlay == 0) return;
                    Debug.Log($"ffx selftest underwater: under water at update {s.Update} (level {s.World.Level}, {overlay} overlay draw(s), sense {runtime?.Sense.Why ?? "-"})");
                    Next(now);
                    return;
                case 1: // settle
                    if (now - _phaseAt < _settle) return;
                    Next(now);
                    if (_dir != null && (_shots > 0 || _clip > 0)) StartCoroutine(Pictures());
                    return;
                case 2: // measure
                    Measure(s, fx, runtime, overlay);
                    if (now - _phaseAt < _seconds) return;
                    if (!host.Game.SetPaused(true)) { Finish(false, "the game did not pause"); return; }
                    _pausedDrift = 0; _lastClock = runtime?.Clock ?? 0;
                    Next(now);
                    return;
                case 3: // paused: the look holds still (the pause lands at the next update's boundary: 0.2 s to settle)
                    if (now - _phaseAt < .2) { _lastClock = runtime?.Clock ?? 0; return; }
                    if (runtime != null) _pausedDrift = Math.Max(_pausedDrift, Math.Abs(runtime.Clock - _lastClock));
                    if (now - _phaseAt < .7) return;
                    host.Game.SetPaused(false);
                    if (_held) { _held = false; host.Game.ScanInput(Up, false); }
                    if (_cost > 0 && runtime != null && !_expectOff) { Next(now); StartCoroutine(Cost(runtime)); return; }
                    Verdict();
                    return;
                case 4: // the cost (its coroutine ends with the verdict)
                    return;
            }
        }

        private void Next(double now) { _phase++; _phaseAt = now; }

        /// <summary>
        /// Lane B93: the dry room. Phase 0 warps there once the developer save gives the player control; phase 1 waits
        /// for the room and settles; phase 2 measures: the look never drawn, no overlay left out, the sense never wet.
        /// </summary>
        private void Dry(GameHost host, FFXU.Api.Snapshot s, EffectsRuntime? fx, UnderwaterRuntime? runtime, int overlay, double now)
        {
            switch (_phase)
            {
                case 0:
                    if (!s.World.PlayerControl || now - _lastInput < 1) return;
                    _lastInput = now;
                    if (s.World.Map == _dry) { Next(now); return; }
                    string? refusal = host.Game!.MapJumpRefusal(_dry, 0);
                    if (refusal != null && refusal != FFXU.Interop.FfxGame.MapJumpChecking) { Finish(false, $"the jump to {_dry} was refused: {refusal}"); return; }
                    host.Game.RequestMapJump(_dry, 0);
                    return;
                case 1:
                    if (s.World.Map != _dry || !s.World.PlayerControl) { _phaseAt = now; return; }
                    if (now - _phaseAt < _settle) return;
                    Debug.Log($"ffx selftest underwater: in the dry room {_dry} at update {s.Update} (level {s.World.Level}, water bits {runtime?.Sense.Water ?? -1}, 2D layers only {StateView3D.Instance?.LayersOnly})");
                    Next(now);
                    if (_dir != null && _shots > 0) StartCoroutine(Pictures());
                    return;
                case 2:
                    _dryFrames++;
                    if (runtime != null && runtime.Strength > 0) _dryLookFrames++;
                    if (overlay > 0 && UnderwaterRuntime.Replaces) _dryHiddenFrames++;
                    if (runtime != null && runtime.Sense.Why.Length > 0) _dryWhy = runtime.Sense.Why;
                    if (now - _phaseAt < _seconds || (_dir != null && _taken < _shots)) return;
                    string counts = FormattableString.Invariant(
                        $"{_dryFrames} frame(s) in map {s.World.Map} ({s.World.Level}): look drawn in {_dryLookFrames}, overlay left out in {_dryHiddenFrames}; water bits {runtime?.Sense.Water ?? -1}, sense \"{_dryWhy}\", 2D layers only {StateView3D.Instance?.LayersOnly}");
                    Finish(_dryFrames >= 30 && _dryLookFrames == 0 && _dryHiddenFrames == 0 && _dryWhy.Length == 0,
                        (_dryFrames < 30 ? "too few frames: " : _dryLookFrames > 0 || _dryWhy.Length > 0 ? "the look in a dry room: " : "dry: ") + counts);
                    return;
            }
        }

        private void Measure(FFXU.Api.Snapshot s, EffectsRuntime? fx, UnderwaterRuntime? runtime, int overlay)
        {
            _frames++;
            if (overlay > 0) _overlayFrames++;
            if (fx != null && overlay > 0) { if (UnderwaterRuntime.Replaces) _hiddenFrames++; else _shownFrames++; }
            if (runtime == null) return;
            if (runtime.Strength >= .999f) _fullFrames++;
            double clock = runtime.Clock;
            if (!double.IsNaN(_lastClock))
            {
                double step = clock - _lastClock;
                // the game advanced (a new update shown or the frames moved between two) but the look's time did not
                if (step <= 0 && s.Update != _lastUpdate) _repeats++;
                if (step > 2.0 / 30.0) _jumps++;
                _maxStep = Math.Max(_maxStep, step);
            }
            _lastClock = clock; _lastUpdate = s.Update;
        }

        private void Verdict()
        {
            var runtime = UnderwaterRuntime.Instance;
            string counts = FormattableString.Invariant(
                $"{_frames} frame(s): overlay in {_overlayFrames}, left out in {_hiddenFrames}, drawn in {_shownFrames}, look at full strength in {_fullFrames}; ")
                + FormattableString.Invariant(
                $"clock repeats {_repeats}, jumps {_jumps}, largest step {_maxStep * 1000:F1} ms; paused drift {_pausedDrift * 1000:F2} ms; sense {runtime?.Sense.Why ?? "no runtime"}");
            if (_frames < 30) { Finish(false, "too few frames measured: " + counts); return; }
            if (_overlayFrames < _frames * .9) { Finish(false, "the game's overlay was not there most of the time: " + counts); return; }
            if (_expectOff)
            {
                bool ok = _hiddenFrames == 0 && (runtime == null || runtime.Strength == 0) && _fullFrames == 0;
                Finish(ok, "the game's overlay, no look: " + counts);
                return;
            }
            bool on = runtime != null && _shownFrames == 0 && _hiddenFrames == _overlayFrames && _fullFrames >= _frames * .9
                && _repeats == 0 && (_jumps == 0 || _clip > 0) && _pausedDrift < 1e-6;
            Finish(on, "FFXU's look in place of the overlay: " + counts);
        }

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Last(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        /// <summary>
        /// Lane B93: the cost, as RULES asks: the work, not the gap. Per phase (Off, R8's look, Clear, Atmospheric, twice
        /// over), uncapped: the main thread's frame time less its waits (present, the frame limiter), the render
        /// thread's and the GPU's, each mean, p95 and p99; the time between frames beside them, labelled.
        /// </summary>
        private IEnumerator Cost(UnderwaterRuntime runtime)
        {
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            var present = Recorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            var gfxWait = Recorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            var limiter = Recorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            var render = Recorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            var gpu = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            var timings = new FrameTiming[1];
            var phases = new (string Name, UnderwaterLook Look, UnderwaterPreset? Preset)[]
            {
                ("off", UnderwaterLook.Off, null), ("r8", UnderwaterLook.On, UnderwaterPreset.R8),
                ("clear", UnderwaterLook.On, UnderwaterPreset.Clear), ("atmospheric", UnderwaterLook.Atmospheric, UnderwaterPreset.Atmospheric),
            };
            var series = new System.Collections.Generic.Dictionary<string, (BenchSeries Work, BenchSeries Render, BenchSeries Gpu, BenchSeries Gap)>();
            foreach (var p in phases)
                series[p.Name] = (new BenchSeries(65536), new BenchSeries(65536), new BenchSeries(65536), new BenchSeries(65536));
            try
            {
                for (int round = 0; round < 2; round++)
                    foreach (var p in phases)
                    {
                        runtime.Override = p.Look; runtime.PresetOverride = p.Preset;
                        // the ease (a quarter second) and a settle, then S seconds
                        double from = Time.realtimeSinceStartupAsDouble + .6, until = from + _cost;
                        var (work, rend, g, gap) = series[p.Name];
                        while (Time.realtimeSinceStartupAsDouble < until)
                        {
                            yield return null;
                            if (Time.realtimeSinceStartupAsDouble < from) continue;
                            gap.Add(Time.unscaledDeltaTime * 1000);
                            double m = Last(main);
                            double waits = Math.Max(Math.Max(Last(present), 0), Math.Max(Last(gfxWait), 0)) + Math.Max(Last(limiter), 0);
                            if (m > 0) work.Add(Math.Max(0, m - waits));
                            double r = Last(render); if (r > 0) rend.Add(r);
                            double gp = Last(gpu);
                            if (gp <= 0) { FrameTimingManager.CaptureFrameTimings(); if (FrameTimingManager.GetLatestTimings(1, timings) > 0) gp = timings[0].gpuFrameTime; }
                            if (gp > 0) g.Add(gp);
                        }
                    }
            }
            finally
            {
                runtime.Override = null; runtime.PresetOverride = null;
                main.Dispose(); present.Dispose(); gfxWait.Dispose(); limiter.Dispose(); render.Dispose(); gpu.Dispose();
                Application.targetFrameRate = was; QualitySettings.vSyncCount = vsync;
            }
            static string D(BenchSeries v)
            {
                var d = v.Dist();
                return d.samples == 0 ? "n/a" : FormattableString.Invariant($"{d.mean:F3}/{d.p95:F3}/{d.p99:F3}");
            }
            var text = new System.Text.StringBuilder();
            text.Append(FormattableString.Invariant($"; cost ({_cost} s a phase twice, uncapped, {Screen.width}x{Screen.height}, {SystemInfo.graphicsDeviceType}; mean/p95/p99 ms)"));
            foreach (var p in phases)
            {
                var (work, rend, g, gap) = series[p.Name];
                string line = FormattableString.Invariant(
                    $"{p.Name}: main work {D(work)}, render thread {D(rend)}, GPU {D(g)} ({g.Count} frames); time between frames {D(gap)}");
                Debug.Log("ffx selftest underwater: cost " + line);
                text.Append("; ").Append(line);
            }
            _costLine = text.ToString();
            Verdict();
        }

        private IEnumerator Pictures()
        {
            string dir = Path.GetFullPath(_dir!);
            Directory.CreateDirectory(dir);
            string tag = GameSettings.Arg("shot-tag") ?? (_dry > 0 ? "dry" + _dry : _battle ? "fight" : "baaj");
            int count = _clip > 0 ? _clip : _shots;
            for (int i = 0; i < count && !_done; i++)
            {
                if (_clip == 0 && i > 0) yield return new WaitForSecondsRealtime(1);
                yield return new WaitForEndOfFrame();
                var rgba = ScreenCapture.CaptureScreenshotAsTexture();
                try
                {
                    var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
                    rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                    string path = Path.Combine(dir, string.Format(CultureInfo.InvariantCulture, "underwater-{0}-{1:000}.png", tag, i));
                    File.WriteAllBytes(path, _clip > 0 ? rgb.EncodeToJPG(92) : rgb.EncodeToPNG());
                    Destroy(rgb);
                    if (i < 3 || i % 60 == 0) Debug.Log($"ffx selftest underwater: picture {path}");
                }
                finally { Destroy(rgba); }
                _taken++;
            }
        }

        private void Finish(bool pass, string note)
        {
            _done = true;
            var host = GameHost.Instance;
            if (_held && host?.Game != null) host.Game.ScanInput(Up, false);
            Debug.Log($"ffx selftest underwater: {(pass ? "PASS" : "FAIL")} ({note}; {_taken} picture(s){_costLine})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
