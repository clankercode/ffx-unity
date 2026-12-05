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
    /// <item><c>--devsave=7</c>: starts Besaid's underwater fight (formation 3, 0, 0) and checks it there.</item>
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
    /// <c>--shot-dir=DIR</c> writes <c>--shots=N</c> pictures (default 3) a second apart; <c>--underwater-clip=N</c>
    /// writes N pictures, one per frame at a 60 fps cap (encode them at 60 fps); writing a picture a frame stalls the
    /// frames, so the jump check is reported but not judged then (use <c>--selftest-game-frames</c> for a clip). Stuck for 5 s anywhere: it fails and
    /// says where. <c>--underwater-cost=S</c> then measures the look's cost: S seconds a phase, Off/On/Off/On, uncapped,
    /// the GPU and frame time (mean and p95) of each (run it with <c>--exclusive</c>). Exits 0 on PASS.
    /// </summary>
    internal sealed class UnderwaterSelfTest : MonoBehaviour
    {
        internal static bool Wanted => GameSettings.Flag("selftest-underwater");

        private const int Up = 0xc8, Enter = 0x1c, F2 = 0x3c;
        private readonly bool _expectOff = GameSettings.Arg("underwater-expect") == "off" || GameSettings.ForceClassic;
        private readonly double _walk = GameSettings.Int("underwater-walk", 16000) / 1000.0;
        private readonly double _settle = GameSettings.Int("underwater-settle", 1500) / 1000.0;
        private readonly double _seconds = Mathf.Max(1, GameSettings.Int("underwater-seconds", 4));
        private readonly double _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 200);
        private readonly string? _dir = GameSettings.Arg("shot-dir");
        private readonly int _shots = Mathf.Clamp(GameSettings.Int("shots", 3), 0, 60);
        private readonly int _clip = Mathf.Clamp(GameSettings.Int("underwater-clip", 0), 0, 1200);
        private readonly bool _battle = GameSettings.Int("devsave", 0) > 0;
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
            switch (_phase)
            {
                case 0: // get under water
                    if (_battle)
                    {
                        if (s.World.Map != 70 || !s.World.PlayerControl) return;
                        if (!s.World.Battle) { if (now - _lastInput > 1) { _lastInput = now; host.Game.RequestBattle(3, 0, 0); } return; }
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

        private IEnumerator Cost(UnderwaterRuntime runtime)
        {
            int was = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            ProfilerRecorder gpu = default;
            try { gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time"); } catch (ArgumentException) { }
            var timings = new FrameTiming[1];
            var frames = new[] { new System.Collections.Generic.List<double>(), new System.Collections.Generic.List<double>() };
            var gpus = new[] { new System.Collections.Generic.List<double>(), new System.Collections.Generic.List<double>() };
            for (int phase = 0; phase < 4; phase++)
            {
                int k = phase % 2;
                runtime.Override = k == 1 ? UnderwaterLook.On : UnderwaterLook.Off;
                // the ease (a quarter second) and a settle, then S seconds
                double from = Time.realtimeSinceStartupAsDouble + .6, until = from + _cost;
                while (Time.realtimeSinceStartupAsDouble < until)
                {
                    yield return null;
                    if (Time.realtimeSinceStartupAsDouble < from) continue;
                    double g = gpu.Valid && gpu.LastValue > 0 ? gpu.LastValue * 1e-6 : 0;
                    if (g <= 0) { FrameTimingManager.CaptureFrameTimings(); if (FrameTimingManager.GetLatestTimings(1, timings) > 0) g = timings[0].gpuFrameTime; }
                    frames[k].Add(Time.unscaledDeltaTime * 1000); if (g > 0) gpus[k].Add(g);
                }
            }
            runtime.Override = null;
            gpu.Dispose();
            Application.targetFrameRate = was; QualitySettings.vSyncCount = vsync;
            static (double mean, double p95) Stats(System.Collections.Generic.List<double> v)
            {
                if (v.Count == 0) return (0, 0);
                double sum = 0; foreach (var x in v) sum += x;
                v.Sort();
                return (sum / v.Count, v[Math.Min(v.Count - 1, (int)(v.Count * .95))]);
            }
            var (f0, f0p) = Stats(frames[0]); var (f1, f1p) = Stats(frames[1]);
            var (g0, g0p) = Stats(gpus[0]); var (g1, g1p) = Stats(gpus[1]);
            _costLine = FormattableString.Invariant(
                $"; cost ({_cost} s a phase, uncapped, {Screen.width}x{Screen.height}, {frames[0].Count}/{frames[1].Count} frames): GPU mean {g0:F3} -> {g1:F3} ms (+{g1 - g0:F3}), p95 {g0p:F3} -> {g1p:F3}; frame mean {f0:F3} -> {f1:F3} ms (+{f1 - f0:F3}), p95 {f0p:F3} -> {f1p:F3}");
            Debug.Log("ffx selftest underwater: cost" + _costLine);
            Verdict();
        }

        private IEnumerator Pictures()
        {
            string dir = Path.GetFullPath(_dir!);
            Directory.CreateDirectory(dir);
            string tag = GameSettings.Arg("shot-tag") ?? (_battle ? "fight" : "baaj");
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
            Application.Quit(pass ? 0 : 1);
        }
    }
}
