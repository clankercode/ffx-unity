// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/Remaster/EffectsTest.cs and DebugView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: verify classic effects and cloth and capture battle FX.
using System;
using System.IO;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Effects;
using UnityEngine;
using System.Collections;

namespace FFXU.Runtime
{
    internal sealed class EffectsTest
    {
        private readonly EffectsRuntime _runtime;
        private readonly bool _battle = GameSettings.Flag("selftest-effects-battle");
        private readonly string _shot = GameSettings.Arg("shot");
        private readonly int _shots = Mathf.Clamp(GameSettings.Int("shots", 3), 1, 30);
        private readonly string _glow = GameSettings.Arg("effect-id") ?? "bsil00-fp15";
        private readonly double _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
        private int _captured, _phase, _samples, _allocFrames;
        private bool _done, _busy;
        private uint _lastShotUpdate;
        private double _lastInput, _effectMs, _clothMs;
        private long _allocated;
private bool _allocKnown = true;
        private readonly SelfTestProgress _stall = new("Effects");
        private EffectsTest(EffectsRuntime runtime) => _runtime = runtime;
        internal static EffectsTest Create(EffectsRuntime runtime) =>
            GameSettings.Flag("selftest-effects") || GameSettings.Flag("selftest-effects-battle") ? new EffectsTest(runtime) : null;

        internal void Tick(GameHost host, StateView3D world)
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now > _deadline) { Finish(false, "timed out: " + Summary()); return; }
            var s = host.View.Current;
            if (_battle)
            {
                if (_stall.Check(now, $"effects battle phase {_phase} captured {_captured}", 0, _phase == 0 ? SelfTestProgress.BootStallSeconds : 30, _phase == 0 ? "the field, then the battle" : "the battle effect and its picture"))
                { Finish(false, _stall.Message); return; }
                if (_phase == 0 && (s.World.Battle || (s.World.Map == 70 && s.World.PlayerControl && world.Posed.Models > 0 && host.Game.RequestBattle(3, 0, 0))))
                    _phase = 1;
                if (_phase == 0 || !s.World.Battle || !world.MapLevel.StartsWith("/btlmap/", StringComparison.Ordinal) || world.Posed.Models < 2) return;
                if (!_busy && s.Menus.BattleCursor >= 0 && now - _lastInput > 0.55)
                { host.Tap(0x1c); _lastInput = now; }
                if (_busy || _runtime.Draw.Shown.Draws == 0 || _runtime.Effects.Started == 0 || s.Update < _lastShotUpdate + 4) return;
                _lastShotUpdate = s.Update;
                if (_shot == null) { Finish(true, $"battle {world.MapLevel}: {Summary()}"); return; }
                _busy = true;
                _runtime.StartCoroutine(Capture(world.MapLevel));
                return;
            }
            if (s.World.Map != 70 || !s.World.PlayerControl || world.ModelsPending != 0 || _runtime.Draw.Shown.Textured == 0 ||
                !_runtime.Draw.Ids.Contains(_glow) || _runtime.Cloth.TidusMovingUpdates < 3 || _runtime.Cloth.Shown.Unmatched != 0) return;
            if (_stall.Check(now, $"effects beach sample {_samples}", 0, 30, "the beach effect sample to advance"))
            { Finish(false, _stall.Message); return; }
            // Wait for the F3 rolling window to fill with the live Besaid sample.
            if (++_samples < 240) return;
            long bytes = _runtime.AllocatedBytes;
            if (bytes > 0) { _allocFrames++; _allocated += bytes; }
            else if (bytes < 0) _allocKnown = false;
            _effectMs += _runtime.EffectCpu.Mean;
            _clothMs += _runtime.ClothCpu.Mean;
            if (_samples < 360) return;
            Finish(true, $"beach {world.MapLevel} shown, {Summary()}; F3 CPU effects {_effectMs/121:F3} ms, cloth {_clothMs/121:F3} ms, "
                + (_allocKnown ? $"{_allocFrames}/121 allocating ticks ({_allocated} bytes)" : AllocCounter.NotMeasurable));
        }

        private string Summary()
        {
            var fx = _runtime.Draw;
            var cl = _runtime.Cloth;
            return $"{fx.Shown.Draws} effect draws ({fx.Shown.Textured} textured, {fx.TextureCount} textures), {fx.Ids.Count} by id [{string.Join(", ", fx.Ids)}]; " +
                $"cloth: {cl.Shown.Characters} character(s), {cl.Shown.Segments} segment(s), {cl.Shown.Vertices} vertices, {cl.Shown.Weighted} weighted, " +
                $"{cl.Shown.Moving} moving (up to {cl.Shown.MostMoved:F4}), {cl.Shown.Unmatched} without a surface " +
                $"({cl.MovingUpdates} update(s) with moving cloth, {cl.TidusMovingUpdates} on Tidus, {cl.Late} of {cl.Updates} frame(s) after their snapshot)";
        }
        private IEnumerator Capture(string level)
        {
            yield return new WaitForEndOfFrame();
            var path = Path.GetFullPath(_shot);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (_captured != 0) path = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + $"-{_captured}" + Path.GetExtension(path));
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
            try
            {
                rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest: picture {path} at update {_lastShotUpdate}");
            }
            finally { UnityEngine.Object.Destroy(rgba); UnityEngine.Object.Destroy(rgb); }
            _busy = false;
            if (++_captured >= _shots) Finish(true, $"battle {level}: {Summary()}");
        }
        private void Finish(bool success, string note)
        {
            _done = true;
            Debug.Log($"ffx selftest effects: {(success ? "PASS" : "FAIL")} ({note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
