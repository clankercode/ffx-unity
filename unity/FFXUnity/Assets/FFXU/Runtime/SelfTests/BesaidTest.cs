// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/DebugView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: LateUpdate readiness and end-of-frame PNG.
#nullable enable
using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime
{
    internal sealed class BesaidTest
    {
        private readonly StateView3D _world;
        private readonly string? _shot;
        private readonly bool _besaid, _hold;
        private readonly double _deadline;
        private readonly long _absoluteHold;
        private bool _pauseRequested;
        private long _holdAt = -1;
        private double _heldSince = -1;
        private bool _slowed, _done;
        private BesaidTest(StateView3D world, string? shot, bool besaid)
        {
            _world = world; _shot = shot; _besaid = besaid;
            _hold = shot != null && GameSettings.Flag("hold-shot");
            _absoluteHold = _hold && long.TryParse(GameSettings.Arg("hold-update"), out var update) ? update : -1;
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
        }
        internal static bool WantsShot => GameSettings.Arg("shot") != null;
        internal static BesaidTest? Create(StateView3D world)
        {
            var shot = GameSettings.Arg("shot"); bool test = GameSettings.Flag("selftest-besaid");
            return shot != null || test ? new BesaidTest(world,shot,test) : null;
        }
        internal static bool CanStartHold(long target, int modelsPending) => target >= 0 || modelsPending == 0;

        internal void Tick(GameHost host)
        {
            if (_done) return;
            double time = Time.realtimeSinceStartupAsDouble;
            if (time >= _deadline)
            {
                Finish(false, $"timed out (level={_world.MapLevel}, models={_world.Posed.Models}, posed={_world.Posed.PosedBones}, objects={_world.ObjectsPlaced})");
                return;
            }
            if (host.View.Current is not { } s) return;
            if (_absoluteHold >= 0 && CanStartHold(_absoluteHold, _world.ModelsPending) && !HoldExact(host, s.Update, time)) return;
            if (!MapPrefetch.IsMapLevel(s.World.Level) || _world.MapLevel != s.World.Level) return;
            if (_besaid && (s.World.Map != 70 || !s.World.PlayerControl || _world.Posed.PosedBones <= 40 || _world.ObjectsPlaced == 0 || _world.Morphed.Meshes == 0)) return;
            if (!CanStartHold(-1, _world.ModelsPending)) return;
            if (_hold)
            {
                if (_heldSince < 0)
                {
                    if (_holdAt < 0) _holdAt = s.Update + 150;
                    if (s.Update < _holdAt)
                    {
                        if (!_slowed && s.Update >= _holdAt - 30) { _slowed = true; host.Game?.SetSpeed(.25); }
                        return;
                    }
                    host.View.HoldAtCurrent();
                    if (_slowed) host.Game?.SetSpeed(1);
                    _heldSince = time;
                    Debug.Log($"ffx selftest: hold: held at update {s.Update}");
                }
                if (time < _heldSince + .5) return;
            }
            string note = $"{s.World.Level} shown, {_world.Posed.Models} character model(s) posed ({_world.Posed.PosedBones} bones), "
                + $"{_world.ObjectsPlaced} object mesh(es) placed by the game ({_world.ObjectsUnmatched} without a mesh), "
                + $"{_world.Morphed.Meshes} morphing mesh(es) ({_world.Morphed.Moved} with a weight)";
            if (_shot == null) Finish(true,note);
            else { _done = true; _world.StartCoroutine(Capture(_shot,note)); }
        }
        // Model imports run in the renderer. Park the native game before the
        // absolute target, then step the exact remainder even if Unity skips frames.
        private bool HoldExact(GameHost host, long update, double time)
        {
            if (_heldSince >= 0) return true;
            if (host.Game is not { } game || update < _absoluteHold - 30) return false;
            if (!_pauseRequested)
            {
                host.HoldPause(this, true);
                _pauseRequested = true;
            }
            if (!game.IsPaused || game.SnapshotUpdate != update) return false;
            if (update > _absoluteHold)
            {
                Finish(false, $"missed hold update {_absoluteHold} (parked at {update})");
                return false;
            }
            if (update < _absoluteHold)
            {
                if (!game.Step((uint)(_absoluteHold - update))) Finish(false, "could not step to hold update");
                return false;
            }
            host.View.HoldAtCurrent();
            _heldSince = time;
            Debug.Log($"ffx selftest: hold: held at update {update}");
            return true;
        }

        /// <summary>
        /// Lane B67: runs at the held update before the picture is taken (the live-look check presses F7 there and
        /// takes its own pictures); null in every other run.
        /// </summary>
        internal static Func<IEnumerator>? BeforeCapture;

        private IEnumerator Capture(string path, string note)
        {
            if (BeforeCapture != null) yield return BeforeCapture();
            yield return new WaitForEndOfFrame();
            Texture2D? texture = null, rgb = null;
            try
            {
                path = Path.GetFullPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                texture = ScreenCapture.CaptureScreenshotAsTexture();
                // The classic intermediate alpha is a blend channel, not screenshot transparency.
                rgb = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(texture.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest: picture {path}");
                if (Looks.LiveLook.Classic)
                {
                    // World/post currently have only the Classic path. Check that the Classic
                    // camera and effects runtime actually exist for the captured frame.
                    string look = StateView3D.ClassicCamera != null ? "classic" : "unavailable";
                    string effects = Effects.EffectsRuntime.Instance is not { } runtime ? "unavailable"
                        : runtime.HasActiveReplacement ? "remastered" : "classic";
                    Debug.Log($"ffxu classic checkpoint: look={look} effects={effects}");
                    if (look != "classic" || effects != "classic")
                    {
                        Finish(false, "Classic capture requires the Classic world and Classic effects");
                        yield break;
                    }
                }
                Finish(true,note);
            }
            catch (Exception e) { Finish(false,e.Message); }
            finally
            {
                if (texture != null) UnityEngine.Object.Destroy(texture);
                if (rgb != null) UnityEngine.Object.Destroy(rgb);
            }
        }
        private void Finish(bool success, string note)
        {
            _done = true;
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} ({note})");
            Application.Quit(success ? 0 : 1);
        }
    }
}
