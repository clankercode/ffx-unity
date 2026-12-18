// FFXU (lane B552, remiem-door-emblems): pictures of one moment of a room from a chosen camera, in both looks.
// Dev builds only.
//   --selftest-view-shot=DIR                         where the pictures go (under Paths.Data, or an absolute path)
//   --view-pose=NAME,EX,EY,EZ,TX,TY,TZ[;NAME2,...]   free-camera poses, eye and look-at in scene coordinates; with
//                                                     --shot --hold-shot, runs at the held update
//   --view-fov=F                                      the free camera's vertical field of view (its own 60 degrees without)
//   --view-wait-camera=EX,EY,EZ,RADIUS                instead of --shot: let the game run until the game camera is within
//                                                     RADIUS of that point, hold the view there, take both looks
//   --view-wait-seconds=N                             how long that wait may last (90 without)
// Without a pose and without a wait the run only logs the scene's cameras and takes no picture.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Looks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    internal sealed class ViewShotSelfTest : MonoBehaviour
    {
        internal static string? Dir => GameSettings.Arg("selftest-view-shot");
        internal static bool Wanted => BuildFlavor.IsDev && Dir != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Wanted) new GameObject("View shot check").AddComponent<ViewShotSelfTest>();
        }

        private readonly SelfTestInput _input = new SelfTestInput();
        private string _dir = "";
        private bool _waiting, _finished;
        private double _waitUntil;
        private Vector3 _waitAt;
        private float _waitRadius;
        private int _lastLog;

        private static void Say(string what) => Debug.Log($"ffx selftest view-shot: {what}");

        private void Start()
        {
            _dir = Path.GetFullPath(Path.IsPathRooted(Dir) ? Dir! : Path.Combine(Paths.Data, Dir!));
            Directory.CreateDirectory(_dir);
            if (WaitCamera(out _waitAt, out _waitRadius))
            {
                _waiting = true;
                _waitUntil = Time.realtimeSinceStartupAsDouble + GameSettings.Float("view-wait-seconds", 90);
            }
            else if (GameSettings.Arg("shot") != null) BesaidTest.BeforeCapture = Run;
        }

        private void OnDestroy()
        {
            _input.Dispose();
            BesaidTest.BeforeCapture = null;
        }

        private static bool Numbers(string text, int count, out float[] v)
        {
            v = new float[count];
            var parts = text.Split(',');
            if (parts.Length != count) return false;
            for (int i = 0; i < count; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return false;
            return true;
        }

        private static bool WaitCamera(out Vector3 at, out float radius)
        {
            at = default; radius = 0;
            if (GameSettings.Arg("view-wait-camera") is not { Length: > 0 } text || !Numbers(text, 4, out var v)) return false;
            at = new Vector3(v[0], v[1], v[2]); radius = v[3];
            return true;
        }

        private static List<(string Name, Vector3 Eye, Vector3 Look)> Poses()
        {
            var list = new List<(string, Vector3, Vector3)>();
            if (GameSettings.Arg("view-pose") is not { Length: > 0 } text) return list;
            foreach (var one in text.Split(';'))
            {
                var parts = one.Split(',');
                if (parts.Length != 7 || !Numbers(string.Join(",", parts, 1, 6), 6, out var v)) continue;
                list.Add((parts[0], new Vector3(v[0], v[1], v[2]), new Vector3(v[3], v[4], v[5])));
            }
            return list;
        }

        // ---- the wait for the game camera -----------------------------------------------------------------------

        private void Update()
        {
            if (!_waiting || _finished) return;
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            var camera = StateView3D.ClassicCamera;
            if (host == null || world == null || camera == null || host.View.Current is not { } s
                || world.MapLevel != s.World.Level || world.ModelsPending != 0) return;
            var at = camera.transform.position;
            float d = Vector3.Distance(at, _waitAt);
            double now = Time.realtimeSinceStartupAsDouble;
            if (now >= _waitUntil)
            {
                _finished = true;
                Fail($"the game camera never came within {_waitRadius:F1} of ({_waitAt.x:F2} {_waitAt.y:F2} {_waitAt.z:F2}): "
                    + $"last at ({at.x:F2} {at.y:F2} {at.z:F2}), {d:F1} away, update {s.Update}");
                return;
            }
            if (Time.frameCount - _lastLog >= 30)
            {
                _lastLog = Time.frameCount;
                Say(FormattableString.Invariant($"waiting: game camera ({at.x:F2} {at.y:F2} {at.z:F2}) {d:F1} from the target, update {s.Update}"));
            }
            if (d > _waitRadius) return;
            _waiting = false; _finished = true;
            host.View.HoldAtCurrent();
            Say(string.Format(CultureInfo.InvariantCulture,
                "held at update {0}: the game camera is at ({1:F2} {2:F2} {3:F2}), {4:F2} from the target, fov {5:F2}",
                s.Update, at.x, at.y, at.z, d, camera.fieldOfView));
            StartCoroutine(GameShots());
        }

        private IEnumerator GameShots()
        {
            for (int i = 0; i < 12; i++) yield return null;
            yield return Shot("game-remastered");
            if (LiveLook.Switchable)
            {
                yield return PressF7();
                yield return Shot("game-classic");
                yield return PressF7();
            }
            Debug.Log($"ffx selftest: PASS (the game camera reached the wanted point; pictures in {_dir})");
            SelfTestExit.Quit(0);
        }

        private static void Fail(string why)
        {
            Debug.Log($"ffx selftest: FAIL ({why})");
            SelfTestExit.Quit(1);
        }

        // ---- the free-camera poses at a held update -------------------------------------------------------------

        private IEnumerator Run()
        {
            BesaidTest.BeforeCapture = null;
            foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
            {
                var t = c.transform;
                Say(string.Format(CultureInfo.InvariantCulture,
                    "camera {0} tag {1} enabled {2} pos ({3:F2} {4:F2} {5:F2}) fwd ({6:F3} {7:F3} {8:F3}) fov {9:F2} near {10:F3} far {11:F1}",
                    c.name, c.tag, c.enabled, t.position.x, t.position.y, t.position.z,
                    t.forward.x, t.forward.y, t.forward.z, c.fieldOfView, c.nearClipPlane, c.farClipPlane));
            }
            var poses = Poses();
            if (poses.Count == 0) yield break;
            var modes = CameraModes.Instance;
            if (modes == null) { Say("no camera modes"); yield break; }
            modes.Ask(CameraMode.Free);
            double until = Time.realtimeSinceStartupAsDouble + 5;
            while (modes.Drawn != CameraMode.Free && Time.realtimeSinceStartupAsDouble < until) yield return null;
            if (modes.Drawn != CameraMode.Free) { Say("the free camera was not drawn"); yield break; }
            float fov = 0;
            bool fovGiven = GameSettings.Arg("view-fov") is { Length: > 0 } fovText
                && float.TryParse(fovText, NumberStyles.Float, CultureInfo.InvariantCulture, out fov);
            foreach (var (name, eyeAt, lookAt) in poses)
            {
                if (fovGiven) modes.SetFreeFovForTest(fov);
                modes.PlaceFreeForTest(eyeAt, lookAt);
                for (int i = 0; i < 12; i++) yield return null;
                Say(FormattableString.Invariant($"pose {name}: eye ({eyeAt.x:F2} {eyeAt.y:F2} {eyeAt.z:F2}) target ({lookAt.x:F2} {lookAt.y:F2} {lookAt.z:F2})"));
                yield return Shot(name + "-remastered");
                if (LiveLook.Switchable)
                {
                    yield return PressF7();
                    yield return Shot(name + "-classic");
                    yield return PressF7();
                }
            }
            modes.Ask(CameraMode.Game);
            until = Time.realtimeSinceStartupAsDouble + 5;
            while (modes.Drawn != CameraMode.Game && Time.realtimeSinceStartupAsDouble < until) yield return null;
            for (int i = 0; i < 6; i++) yield return null;
        }

        private IEnumerator PressF7()
        {
            _input.Press(Key.F7);
            yield return null;
            _input.Press();
            for (int i = 0; i < 4; i++) yield return null;
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(texture.GetPixels32());
            rgb.Apply();
            Destroy(texture);
            var path = Path.Combine(_dir, name + ".png");
            File.WriteAllBytes(path, rgb.EncodeToPNG());
            Destroy(rgb);
            float fov = StateView3D.ClassicCamera?.fieldOfView ?? 0;
            Say($"picture {name} {LiveLook.Label} frame {Time.frameCount} fov {fov:F2}: {path}");
        }
    }
}
