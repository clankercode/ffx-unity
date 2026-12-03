// FFXU (lane R1, fx-remaster): the recreated effects' self-tests on the real game.
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
using UnityEngine;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// <c>--selftest-fx-footsteps --devsave=7</c>: walks Tidus up Besaid's beach and checks that each step's classic
    /// effect is replaced. <c>--selftest-fx-pyreflies --devsave=7</c>: starts a battle, wins it with the game's own
    /// boosters (F2, F4) and checks that a fiend's death effect is replaced. Both write pictures to
    /// <c>--shot-dir=</c> (<c>--shots=N</c>, <c>--shot-every-ms=</c> of effect time, <c>--shot-tag=</c>),
    /// cap the frame rate with <c>--fx-fps=N</c> (0: uncapped), and with <c>--fx-expect-classic</c> check the
    /// opposite: the switches are off and the game's own effect is drawn.
    /// </summary>
    internal sealed class FxSelfTest
    {
        private const int Up = 0xc8, Enter = 0x1c, F2 = 0x3c, F4 = 0x3e;
        private readonly RemasterRuntime _runtime;
        private readonly bool _pyreflies = GameSettings.Flag("selftest-fx-pyreflies"), _expectClassic = GameSettings.Flag("fx-expect-classic");
        private readonly string _dir = GameSettings.Arg("shot-dir"), _tag = GameSettings.Arg("shot-tag");
        private readonly int _shots = Mathf.Clamp(GameSettings.Int("shots", 8), 0, 60);
        private readonly float _every;
        private readonly int _wanted;
        private readonly double _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
        private int _phase, _captured, _events, _fired, _frames, _pausedFrames;
        private bool _done, _busy;
        private double _first = -1, _lastInput, _pauseAt = -1, _pausedNow, _pauseDrift, _minDt = double.MaxValue, _maxDt;
        private string Name => _pyreflies ? "fx-pyreflies" : "fx-footsteps";

        private FxSelfTest(RemasterRuntime runtime)
        {
            _runtime = runtime;
            _every = Mathf.Max(GameSettings.Int("shot-every-ms", _pyreflies ? 600 : 450), 20) / 1000f;
            _wanted = Mathf.Max(GameSettings.Int("fx-events", _pyreflies ? 1 : 8), 1);
            if (int.TryParse(GameSettings.Arg("fx-fps"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps))
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = fps > 0 ? fps : -1;
            }
        }
        internal static FxSelfTest Create(RemasterRuntime runtime) =>
            GameSettings.Flag("selftest-fx-pyreflies") || GameSettings.Flag("selftest-fx-footsteps") ? new FxSelfTest(runtime) : null;

        private bool Mine(in FxEvent e) => e.Kind == (_pyreflies ? FxEvent.Death : FxEvent.Footstep);
        internal void Saw(in FxEvent e, Snapshot s)
        {
            if (!Mine(e)) return;
            // under the Classic look nothing is shown by a replacement: the pictures count from the game's first event
            if (_expectClassic && _first < 0) _first = _runtime.Now;
            if (_events++ < 3)
                Debug.Log($"ffx selftest {Name}: event kind {e.Kind} update {e.Update} slot {e.Slot} a {e.A:x} b {e.B:x} c {e.C:x} d {e.D:x} serial {e.Serial} key {EffectReplacements.KeyOf(e, s.World.Level)}");
        }
        internal void Fired(in FxEvent e)
        {
            if (!Mine(e)) return;
            _fired++;
            if (_first < 0) _first = _runtime.Now;
        }

        internal void Tick(GameHost host, StateView3D world, Snapshot s, float dt)
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now > _deadline) { Finish(false, "timed out: " + Summary()); return; }
            if (_phase == 0)
            {
                if (s.World.Map != 70 || !s.World.PlayerControl || world.ModelsPending != 0 || world.Posed.Models == 0) return;
                foreach (var overlay in UnityEngine.Object.FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
                foreach (var overlay in UnityEngine.Object.FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
                if (_pyreflies && !host.Game.RequestBattle(3, 0, 0)) return;
                _phase = 1;
                return;
            }
            if (_phase == 1)
            {
                _frames++;
                if (dt > 0) { _minDt = Math.Min(_minDt, dt); _maxDt = Math.Max(_maxDt, dt); }
                if (_pyreflies) Fight(host, world, s, now);
                else host.Tap(Up, 0.25);
                bool wanted = _expectClassic ? _events >= _wanted : _fired >= _wanted;
                if (_dir != null && _first >= 0 && _captured < _shots)
                {
                    if (!_busy && _runtime.Now >= _first + (_captured + 0.5) * _every)
                    {
                        _busy = true;
                        EffectsRuntime.Instance.StartCoroutine(Capture(s.Update));
                    }
                    return;
                }
                if (!wanted || _busy) return;
                if (_expectClassic)
                {
                    var steps = EffectReplacements.Find(EffectReplacements.FootstepKey(FootSurfaces.Sand));
                    bool classic = _runtime.Taken == 0 && EffectReplacements.SkippedDraws == 0 && !EffectsRuntime.Instance.HasActiveReplacement
                        && (steps == null || steps.Started == 0 && steps.Showing == 0);
                    Finish(classic, $"the game's own effect, effects={EffectReplacements.Describe()}: " + Summary());
                    return;
                }
                // then the game's pause: the effects' clock must stop with it
                if (!host.Game.SetPaused(true)) { Finish(false, "the game did not pause: " + Summary()); return; }
                _phase = 2; _pauseAt = now;
                return;
            }
            if (_phase == 2)
            {
                // the frames first run up to the last update made, then nothing moves
                if (now < _pauseAt + 0.6) { _pausedNow = _runtime.Now; return; }
                _pausedFrames++;
                _pauseDrift = Math.Max(_pauseDrift, Math.Abs(_runtime.Now - _pausedNow));
                if (now < _pauseAt + 1.4) return;
                host.Game.SetPaused(false);
                var handler = EffectReplacements.Find(_pyreflies ? EffectReplacements.DeathKey : EffectReplacements.FootstepKey(FootSurfaces.Sand));
                // a capture shown without its owners may have shown the game's own effect for a frame
                bool ok = _runtime.Taken >= _wanted && EffectReplacements.SkippedDraws > 0 && handler != null && handler.Started >= _wanted
                    && _pausedFrames > 3 && _pauseDrift == 0 && EffectsRuntime.Instance.Draw.FxOwnerMisses == 0
                    && EffectsRuntime.Instance.Draw.FxEarlyDraws == 0;
                Finish(ok, Summary());
            }
        }

        private void Fight(GameHost host, StateView3D world, Snapshot s, double now)
        {
            if (!s.World.Battle || !world.MapLevel.StartsWith("/btlmap/", StringComparison.Ordinal) || world.Posed.Models < 2) return;
            if (now - _lastInput < 0.55) return;
            _lastInput = now;
            // the game's own boosters end the fight quickly and the same way every run
            if (!s.Boosters.Powerup) host.Tap(F2);
            else if (!s.Boosters.AutoBattle) host.Tap(F4);
            else if (s.Menus.BattleCursor >= 0) host.Tap(Enter);
        }

        private string Summary()
        {
            var handler = EffectReplacements.Find(_pyreflies ? EffectReplacements.DeathKey : EffectReplacements.FootstepKey(FootSurfaces.Sand));
            var camera = StateView3D.ClassicCamera;
            return $"{_events} event(s) from the game, {_runtime.Taken} taken, {_fired} shown, {EffectReplacements.SkippedDraws} classic draw(s) skipped, "
                + (camera == null ? "" : $"camera at {camera.transform.position} depth mode {camera.depthTextureMode}, ")
                + $"replacement {(handler == null ? "none" : $"started {handler.Started}, showing {handler.Showing} [{handler.Describe()}]")}, "
                + $"{_captured} picture(s), {_frames} frame(s) with dt {(_maxDt > 0 ? _minDt * 1000 : 0):F2}..{_maxDt * 1000:F2} ms, "
                + $"paused {_pausedFrames} frame(s) with clock drift {_pauseDrift:G3}, "
                + $"{EffectsRuntime.Instance.Draw.FxOwnerRetakes} capture(s) exchanged for one with draw owners, {EffectsRuntime.Instance.Draw.FxOwnerMisses} shown without, {EffectsRuntime.Instance.Draw.FxEarlyDraws} draw(s) shown of an event not yet offered";
        }

        // --fx-list-quads: where the capture's quads are in the picture (pixels from the top left), each draw's
        // quads on their own, so a quad seen in a picture can be named
        private readonly bool _listQuads = GameSettings.Flag("fx-list-quads");
        private void ListQuads(int width, int height)
        {
            var draw = EffectsRuntime.Instance.Draw;
            var camera = StateView3D.ClassicCamera;
            if (camera == null) return;
            var text = new System.Text.StringBuilder($"ffx selftest {Name}: quads of capture {draw.Capture.Update}:");
            int lines = 0;
            for (int i = 0; i < draw.Capture.Draws.Count && lines < 120; i++)
            {
                var d = draw.Capture.Draws[i];
                if (d.Vertices < 4 || d.Vertices > 512 || d.Vertices % 4 != 0) continue;
                string texture = d.Texture ?? "";
                texture = texture.Substring(texture.LastIndexOf('/') + 1);
                for (int q = 0; q < d.Vertices / 4 && lines < 120; q++)
                {
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, depth = float.MaxValue;
                    for (int k = 0; k < 4; k++)
                    {
                        var p = camera.WorldToScreenPoint(draw.Capture.Positions[d.First + 4 * q + k]);
                        float x = p.x * width / camera.pixelWidth, y = height - p.y * height / camera.pixelHeight;
                        x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y); depth = Mathf.Min(depth, p.z);
                    }
                    // only what could be a small square in the picture
                    if (!(depth > 0) || x1 < 0 || y1 < 0 || x0 > width || y0 > height || x1 - x0 > 400 || y1 - y0 > 400 || x1 - x0 < 4) continue;
                    var c = draw.Capture.Colours[d.First + 4 * q];
                    text.Append($"\n  draw {i} quad {q} of {d.Vertices / 4} key {d.Key:x} id {draw.IdOf(i) ?? "-"} owner {draw.FxOwner(i):x} flags {d.Flags:x} pass {d.Pass} "
                        + $"x {x0:F0}..{x1:F0} y {y0:F0}..{y1:F0} depth {depth:F0} colour ({c.r:F2}, {c.g:F2}, {c.b:F2}, {c.a:F2}) texture {texture}");
                    lines++;
                }
            }
            Debug.Log(text.ToString());
        }

        private IEnumerator Capture(uint update)
        {
            yield return new WaitForEndOfFrame();
            Texture2D rgba = null, rgb = null;
            try
            {
                string dir = Path.GetFullPath(_dir);
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, $"{Name}{(_tag == null ? "" : "-" + _tag)}-{_captured:00}.png");
                rgba = ScreenCapture.CaptureScreenshotAsTexture();
                // the classic target's alpha is a blend channel, not the picture's transparency
                rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(rgba.GetPixels32()); rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest {Name}: picture {path} at update {update}, effect time {_runtime.Now - _first:F3} s");
                if (_listQuads) ListQuads(rgba.width, rgba.height);
            }
            finally
            {
                if (rgba != null) UnityEngine.Object.Destroy(rgba);
                if (rgb != null) UnityEngine.Object.Destroy(rgb);
            }
            _captured++; _busy = false;
        }

        private void Finish(bool success, string note)
        {
            _done = true;
            Debug.Log($"ffx selftest {Name}: {(success ? "PASS" : "FAIL")} ({note})");
            Application.Quit(success ? 0 : 1);
        }
    }
}
