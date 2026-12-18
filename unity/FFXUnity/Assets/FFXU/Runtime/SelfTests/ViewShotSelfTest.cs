// FFXU (lane B552, remiem-door-emblems): pictures of one moment of a room from a chosen camera, in both looks.
// Dev builds only.
//   --selftest-view-shot=DIR                         where the pictures go (under Paths.Data, or an absolute path)
//   --view-pose=NAME,EX,EY,EZ,TX,TY,TZ[;NAME2,...]   free-camera poses, eye and look-at in scene coordinates; with
//                                                     --shot --hold-shot, runs at the held update
//   --view-fov=F                                      the free camera's vertical field of view (its own 60 degrees without)
//   --view-wait-camera=EX,EY,EZ,RADIUS                instead of --shot: let the game run until the game camera is within
//                                                     RADIUS of that point, hold the view there, take both looks
//   --view-wait-seconds=N                             how long that wait may last (90 without, 240 after a jump)
//   --view-wait-event=EVENT,FRAME                     with --view-wait-camera or alone: wait until that event runs at that
//                                                     frame or later (e.g. lm/lmyt0000,223)
//   --view-jump=MAP,ENTRANCE[;MAP,ENTRANCE]           once in the field, ask the game to jump to that map and entrance
//                                                     (a map number, decimal or 0x..) and wait for that room; several
//                                                     jumps are taken one after the other
//   --view-walk=X,Z[;X,Z]                              after the jumps, walk the leader through those points with the game's
//                                                     stick (field x and z, each passed within 1.5); the walk ends when
//                                                     the last point is reached or the game takes the control
//   --view-after=UPDATES                               when the walk ends because the game took the control, hold that many game
//                                                     updates later (0 without)
//   --view-pose with a wait: the poses are taken at the held moment too, after the game camera's pictures
//   --view-draws=FILE                                 at the held moment, write the effects capture's draws (texture, flags,
//                                                     depth test, blend, position box) as a tab-separated file
//   --view-objects=FILE                               at the held moment, write the room's map objects (drawn, layer, morph,
//                                                     place, material) as a tab-separated file
//   --view-workers=FILE                              at the held moment, write the event's live workers (worker, entry,
//                                                     waiting, opcode) as a tab-separated file
//   --view-walk-seconds=N                            how long the walk may take before it gives up (90 without)
//   --view-walk-keys                                 walk with the arrow keys on a virtual keyboard (the way a keyboard
//                                                     player walks) instead of the game's stick
//   --view-probe=FILE                                at the held moment, for every effect draw that is a flat card (one
//                                                     axis under a centimetre), how far the room's own surface lies
//                                                     from the card at a 9 x 9 grid of points on it, seen from the
//                                                     camera's side: positive is a surface behind the card (the card
//                                                     is drawn there), negative one in front of it (the card is cut)
//   --view-depth                                      after every picture, write the depth buffer the effects draw
//                                                     into next to it as raw 32-bit floats (NAME-depth.f32, its bottom
//                                                     row first) with the camera's matrices (NAME-depth.txt): what the
//                                                     rasteriser put in the depth buffer, against where the surfaces
//                                                     really are
//   --view-depth-cards                                with --view-depth: the overlays write depth too, so that the dump
//                                                     shows their own rasterised depth where they are in front
// Without a pose and without a wait the run only logs the scene's cameras and takes no picture.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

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
        private bool _waitCamera;
        private string? _waitEvent;
        private uint _waitFrame;
        private readonly List<(int Map, int Entrance)> _jumps = new();
        private int _jumpAt, _jumpState;
        private double _fieldSince = -1, _jumpRetry;
        private int _refusals;
        private int _lastLog;
        private readonly List<Vector2> _walkTo = new();
        private int _walkAt;
        private bool _walkWanted, _walkBegun, _walkDone, _walkKeys, _keysDown;
        private double _walkBegan = -1, _walkLogAt;
        private int _afterUpdates;
        private long _controlLostAt = -1;

        private static void Say(string what) => Debug.Log($"ffx selftest view-shot: {what}");

        private void Start()
        {
            _dir = Path.GetFullPath(Path.IsPathRooted(Dir) ? Dir! : Path.Combine(Paths.Data, Dir!));
            Directory.CreateDirectory(_dir);
            if (WaitCamera(out _waitAt, out _waitRadius)) { _waiting = true; _waitCamera = true; }
            if (WaitEvent(out _waitEvent, out _waitFrame)) _waiting = true;
            if (Jumps(_jumps)) _waiting = true;
            if (WalkTo(_walkTo)) { _walkWanted = true; _waiting = true; _walkKeys = GameSettings.Flag("view-walk-keys"); }
            _afterUpdates = Math.Max(0, GameSettings.Int("view-after", 0));
            if (_waiting)
                _waitUntil = Time.realtimeSinceStartupAsDouble + GameSettings.Float("view-wait-seconds", _jumps.Count > 0 ? 240 : 90);
            else if (GameSettings.Arg("shot") != null) BesaidTest.BeforeCapture = Run;
        }

        private void OnDestroy()
        {
            StopKeys();
            _input.Dispose();
            BesaidTest.BeforeCapture = null;
        }

        /// <summary>Lets go of the arrow keys the walk holds on the virtual keyboard.</summary>
        private void StopKeys()
        {
            if (!_keysDown) return;
            _keysDown = false;
            _input.ReleaseKeys();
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

        private static bool WaitEvent(out string? name, out uint frame)
        {
            name = null; frame = 0;
            if (GameSettings.Arg("view-wait-event") is not { Length: > 0 } text) return false;
            int comma = text.LastIndexOf(',');
            if (comma <= 0 || !uint.TryParse(text.Substring(comma + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out frame)) return false;
            name = text.Substring(0, comma);
            return true;
        }

        /// <summary>One or more jumps, `MAP,ENTRANCE;MAP,ENTRANCE`: taken one after the other.</summary>
        private static bool Jumps(List<(int Map, int Entrance)> into)
        {
            if (GameSettings.Arg("view-jump") is not { Length: > 0 } text) return false;
            foreach (var one in text.Split(';'))
            {
                var parts = one.Split(',');
                if (parts.Length != 2) return false;
                var style = NumberStyles.Integer;
                if (parts[0].StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { style = NumberStyles.HexNumber; parts[0] = parts[0].Substring(2); }
                if (!int.TryParse(parts[0], style, CultureInfo.InvariantCulture, out int map)
                    || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int entrance)) return false;
                into.Add((map, entrance));
            }
            return into.Count > 0;
        }

        /// <summary>Where the leader walks, `--view-walk=X,Z;X,Z` (field x and z), one point after the other.</summary>
        private static bool WalkTo(List<Vector2> into)
        {
            if (GameSettings.Arg("view-walk") is not { Length: > 0 } text) return false;
            foreach (var one in text.Split(';'))
            {
                var parts = one.Split(',');
                if (parts.Length != 2
                    || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                    || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)) return false;
                into.Add(new Vector2(x, z));
            }
            return into.Count > 0;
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
            double now = Time.realtimeSinceStartupAsDouble;
            if (now >= _waitUntil)
            {
                _finished = true;
                Fail($"the wait ended without the moment: map {s.World.Map} event {s.World.Event} frame {s.World.EventFrame} story {s.World.Story}, "
                    + $"game camera at ({at.x:F2} {at.y:F2} {at.z:F2}), {Vector3.Distance(at, _waitAt):F1} from the wanted point, update {s.Update}");
                return;
            }
            if (_jumpAt < _jumps.Count)
            {
                var (wantMap, wantEntrance) = _jumps[_jumpAt];
                if (_jumpState == 0)
                {
                    // the save must be in the field first: on the title or opening maps the game refuses every jump
                    if (s.World.Map != wantMap && (IsSystemMap(s.World.Map) || s.World.MapChange || s.World.SceneLoading)) return;
                    if (s.World.Map == wantMap) _jumpState = 2;
                    else
                    {
                        // a room that opens in a cutscene never gives control: go on after ten seconds in the field
                        if (_fieldSince < 0) _fieldSince = now;
                        if (!s.World.PlayerControl && now - _fieldSince < 10) return;
                        if (now < _jumpRetry) return;
                        if (!host.Game!.RequestMapJump(wantMap, wantEntrance))
                        {
                            // the game refuses while a fade, a pause or a dialog is still on: ask again a second later
                            _jumpRetry = now + 1;
                            _refusals++;
                            Say($"the jump to map {wantMap} entrance {wantEntrance} was refused from map {s.World.Map}: {host.Game.LastError}");
                            return;
                        }
                        _jumpState = 1;
                        Say($"asked for map {wantMap} entrance {wantEntrance} from map {s.World.Map} at update {s.Update} after {_refusals} refusal(s)");
                        return;
                    }
                }
                if (s.World.Map != wantMap || s.World.MapChange || s.World.SceneLoading)
                {
                    if (Time.frameCount - _lastLog >= 30)
                    {
                        _lastLog = Time.frameCount;
                        Say(string.Format(CultureInfo.InvariantCulture,
                            "jumping: map {0} event {1} frame {2} story {3}, update {4}",
                            s.World.Map, s.World.Event, s.World.EventFrame, s.World.Story, s.Update));
                    }
                    return;
                }
                Say($"arrived in map {s.World.Map} entrance {s.World.Entrance} at update {s.Update}, story {s.World.Story}");
                _jumpAt++; _jumpState = 0; _fieldSince = -1; _jumpRetry = 0;
                if (_jumpAt < _jumps.Count) return;
            }
            if (_walkWanted && !_walkDone)
            {
                Vector3 leader = Vector3.zero;
                foreach (var f in host.View.Actors()) if (f.Actor.Player) { leader = f.Root.Origin; break; }
                if (!s.World.PlayerControl)
                {
                    GameInput.SyntheticStick = Vector2.zero;
                    StopKeys();
                    if (!_walkBegun)
                    {
                        // the room opened in a cutscene: wait for the control, then walk
                        if (_walkBegan < 0) _walkBegan = now;
                        if (now - _walkBegan > 20)
                        {
                            _walkDone = true;
                            Say("walk: the game never gave the control; going on without walking");
                        }
                        return;
                    }
                    if (_controlLostAt < 0)
                    {
                        _controlLostAt = s.Update;
                        Say($"walk: the game took the control at update {s.Update} (event {s.World.Event} frame {s.World.EventFrame}), "
                            + $"the leader at ({leader.x:F2} {leader.y:F2} {leader.z:F2})");
                    }
                    if (s.Update - _controlLostAt < _afterUpdates) return;
                    _walkDone = true;
                }
                else
                {
                    if (_walkBegan < 0) _walkBegan = now;
                    float dx = _walkTo[_walkAt].x - leader.x, dz = _walkTo[_walkAt].y - leader.z, dist = Mathf.Sqrt(dx * dx + dz * dz);
                    if (dist < 1.5f)
                    {
                        _walkAt++;
                        if (_walkAt < _walkTo.Count) { Say($"walk: at ({leader.x:F1} {leader.z:F1}), next point {_walkAt}"); return; }
                        _walkDone = true;
                        GameInput.SyntheticStick = Vector2.zero;
                        StopKeys();
                        Say($"walk: arrived at ({leader.x:F2} {leader.y:F2} {leader.z:F2})");
                    }
                    else if (now - _walkBegan > Math.Max(5, GameSettings.Int("view-walk-seconds", 90)))
                    {
                        _walkDone = true;
                        GameInput.SyntheticStick = Vector2.zero;
                        StopKeys();
                        Say($"walk: gave up, {dist:F1} short");
                    }
                    else
                    {
                        _walkBegun = true;
                        // the goal's direction in the game camera's frame
                        Vector2 forward = CameraMath.Flat(camera.transform.forward), right = CameraMath.Flat(camera.transform.right);
                        if (forward != Vector2.zero) forward = forward.normalized;
                        if (right != Vector2.zero) right = right.normalized;
                        var want = new Vector2(dx / dist, dz / dist);
                        string keys = "-";
                        if (forward != Vector2.zero && right != Vector2.zero)
                        {
                            if (_walkKeys)
                            {
                                // the arrow keys a keyboard player holds, in the game camera's frame (eight directions)
                                float ahead = Vector2.Dot(want, forward), side = Vector2.Dot(want, right);
                                var held = new List<Key>();
                                if (ahead > 0.38f) held.Add(Key.UpArrow); else if (ahead < -0.38f) held.Add(Key.DownArrow);
                                if (side > 0.38f) held.Add(Key.RightArrow); else if (side < -0.38f) held.Add(Key.LeftArrow);
                                GameInput.SyntheticStick = Vector2.zero;
                                _input.Press(held.ToArray());
                                _keysDown = true;
                                keys = held.Count == 0 ? "none" : string.Join("+", held);
                            }
                            else
                                GameInput.SyntheticStick = ClickToMoveMath.StickForDirection(want, dist, forward, right, false);
                        }
                        if (now >= _walkLogAt)
                        {
                            _walkLogAt = now + 5;
                            var click = ClickToMoveController.Instance;
                            Say($"walk: at ({leader.x:F1} {leader.y:F1} {leader.z:F1}), {dist:F1} to go, update {s.Update}, "
                                + $"stick ({GameInput.SyntheticStick.x:F2} {GameInput.SyntheticStick.y:F2}), keys {keys}, "
                                + $"synthetic pad packets {GameInput.SyntheticPadPackets}, pads {Gamepad.all.Count}, "
                                + $"real stick {GameInput.LastPollHadRealStick}, real button {GameInput.LastPollHadRealPadButton}, "
                                + $"captured {host.Captured}, hold all {GameInput.HoldAll}, "
                                + $"control {s.World.PlayerControl}, click-to-move {(click == null ? "none" : click.IsWalking ? "walking" : "idle")}"
                                + $"{(click != null && click.HasNav ? " with nav" : "")}, camera fwd ({camera.transform.forward.x:F2} {camera.transform.forward.z:F2}), "
                                + $"{host.InputState()}");
                        }
                        return;
                    }
                }
            }
            float d = Vector3.Distance(at, _waitAt);
            bool cameraOk = !_waitCamera || d <= _waitRadius;
            bool eventOk = _waitEvent == null || (s.World.Event == _waitEvent && s.World.EventFrame >= _waitFrame);
            if (Time.frameCount - _lastLog >= 30)
            {
                _lastLog = Time.frameCount;
                Say(string.Format(CultureInfo.InvariantCulture,
                    "waiting: map {0} event {1} frame {2} story {3} camera ({4:F2} {5:F2} {6:F2}) {7:F1} from the wanted point, update {8}",
                    s.World.Map, s.World.Event, s.World.EventFrame, s.World.Story, at.x, at.y, at.z, d, s.Update));
            }
            if (!cameraOk || !eventOk) return;
            _waiting = false; _finished = true;
            host.View.HoldAtCurrent();
            Say(string.Format(CultureInfo.InvariantCulture,
                "held at update {0}: event {1} frame {2}, the game camera is at ({3:F2} {4:F2} {5:F2}), {6:F2} from the wanted point, fov {7:F2}",
                s.Update, s.World.Event, s.World.EventFrame, at.x, at.y, at.z, d, camera.fieldOfView));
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
            DumpDraws();
            DumpObjects();
            DumpWorkers();
            ProbeCards();
            if (Poses().Count > 0) yield return Run();
            Debug.Log($"ffx selftest: PASS (the wanted moment was reached; pictures in {_dir})");
            SelfTestExit.Quit(0);
        }

        // ---- the effects capture's draws at the held moment ---------------------------------------------------

        private void DumpDraws()
        {
            if (GameSettings.Arg("view-draws") is not { Length: > 0 } file) return;
            var view = EffectsRuntime.Instance?.Draw;
            if (view == null) { Say("no effect draws to write"); return; }
            var capture = view.Capture;
            var lines = new List<string>
            {
                "index\tid\ttexture\tflags\tvertices\tindices\tpass\ttechnique\tform\ttest\twrite\tsrc\tdst\top\tcx\tcy\tcz\tsx\tsy\tsz\tminx\tmaxx\tminy\tmaxy\tminz\tmaxz"
            };
            for (int i = 0; i < capture.Draws.Count; i++)
            {
                var d = capture.Draws[i];
                var look = EffectDrawView.LookOf(d, capture.Blends);
                int n = Math.Max(0, Math.Min(d.VisibleVertices, capture.Positions.Length - d.First));
                Vector3 sum = Vector3.zero, lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), hi = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int v = 0; v < n; v++)
                {
                    var p = capture.Positions[d.First + v];
                    sum += p;
                    lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                }
                var c = n > 0 ? sum / n : Vector3.zero;
                var s = n > 0 ? hi - lo : Vector3.zero;
                lines.Add(string.Join("\t", i.ToString(CultureInfo.InvariantCulture), view.IdOf(i) ?? "", d.Texture,
                    "0x" + d.Flags.ToString("x8"), d.VisibleVertices.ToString(CultureInfo.InvariantCulture),
                    d.IndexCount.ToString(CultureInfo.InvariantCulture), d.Pass.ToString(CultureInfo.InvariantCulture),
                    d.Technique.ToString(CultureInfo.InvariantCulture), look.Form.ToString(CultureInfo.InvariantCulture),
                    look.Test.ToString(), look.Write ? "1" : "0", look.Src.ToString(), look.Dst.ToString(), look.Op.ToString(),
                    F(c.x), F(c.y), F(c.z), F(s.x), F(s.y), F(s.z), F(lo.x), F(hi.x), F(lo.y), F(hi.y), F(lo.z), F(hi.z)));
            }
            string path = Path.GetFullPath(Path.IsPathRooted(file) ? file : Path.Combine(_dir, file));
            File.WriteAllLines(path, lines);
            Say($"wrote {capture.Draws.Count} effect draws to {path}");
        }

        // ---- what the room's own surface does to a flat effect card at the held moment ------------------------

        /// <summary>
        /// `--view-probe=FILE`: for every effect draw that is a flat card (one axis under a centimetre), how far the
        /// room's own surface lies from the card at a 9 x 9 grid of points on it, looked at from the camera's side:
        /// a positive distance is a surface behind the card (the card is drawn there), a negative one a surface in
        /// front of it (the card is cut there by the depth test).
        /// </summary>
        private void ProbeCards()
        {
            if (GameSettings.Arg("view-probe") is not { Length: > 0 } file) return;
            var view = EffectsRuntime.Instance?.Draw;
            var world = StateView3D.Instance;
            var camera = StateView3D.ClassicCamera;
            if (view == null || world == null || camera == null) { Say("no effect draws, room or camera to probe"); return; }
            var capture = view.Capture;
            var parts = new List<(int Number, Vector3[] Vertices, int[] Triangles, Vector3 Lo, Vector3 Hi)>();
            for (int i = 0; i < world.MapParts.Count; i++)
            {
                var p = world.MapParts[i];
                if (p.Mesh == null || !p.Mesh.isReadable || p.Renderer == null || p.Renderer is SkinnedMeshRenderer) continue;
                var toWorld = p.Renderer.transform.localToWorldMatrix;
                var vertices = p.Mesh.vertices;
                var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var hi = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int v = 0; v < vertices.Length; v++)
                {
                    vertices[v] = toWorld.MultiplyPoint3x4(vertices[v]);
                    lo = Vector3.Min(lo, vertices[v]); hi = Vector3.Max(hi, vertices[v]);
                }
                parts.Add((p.Number, vertices, p.Mesh.triangles, lo, hi));
            }
            const int grid = 9;
            const float reach = 5f;
            Vector3 eye = camera.transform.position;
            var lines = new List<string> { "index\tid\ttexture\tpart\tpoint x\tpoint y\tpoint z\tsurface\tbehind" };
            int cards = 0;
            for (int i = 0; i < capture.Draws.Count; i++)
            {
                var d = capture.Draws[i];
                int count = Math.Max(0, Math.Min(d.VisibleVertices, capture.Positions.Length - d.First));
                if (count == 0) continue;
                var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var hi = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int v = 0; v < count; v++)
                {
                    var p = capture.Positions[d.First + v];
                    lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                }
                var size = hi - lo;
                int axis = size.x < 0.01f ? 0 : size.y < 0.01f ? 1 : size.z < 0.01f ? 2 : -1;
                if (axis < 0) continue;
                cards++;
                int ua = (axis + 1) % 3, va = (axis + 2) % 3;
                float plane = (lo[axis] + hi[axis]) * 0.5f;
                float away = eye[axis] < plane ? 1f : -1f;
                float start = plane - away * reach;
                float from = Mathf.Min(start, start + away * 2f * reach), to = Mathf.Max(start, start + away * 2f * reach);
                int covered = 0;
                for (int a = 0; a < grid; a++)
                for (int b = 0; b < grid; b++)
                {
                    var point = Vector3.zero;
                    point[axis] = plane;
                    point[ua] = Mathf.Lerp(lo[ua], hi[ua], (a + 0.5f) / grid);
                    point[va] = Mathf.Lerp(lo[va], hi[va], (b + 0.5f) / grid);
                    float best = float.MaxValue;
                    int hit = -1;
                    foreach (var part in parts)
                    {
                        if (point[ua] < part.Lo[ua] || point[ua] > part.Hi[ua] || point[va] < part.Lo[va] || point[va] > part.Hi[va]) continue;
                        if (part.Hi[axis] < from || part.Lo[axis] > to) continue;
                        var verts = part.Vertices;
                        var tris = part.Triangles;
                        float pu = point[ua], pv = point[va];
                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            Vector3 A = verts[tris[t]], B = verts[tris[t + 1]], C = verts[tris[t + 2]];
                            float au = A[ua], av = A[va], bu = B[ua], bv = B[va], cu = C[ua], cv = C[va];
                            float det = (bv - cv) * (au - cu) + (cu - bu) * (av - cv);
                            if (Mathf.Abs(det) < 1e-9f) continue;
                            float w0 = ((bv - cv) * (pu - cu) + (cu - bu) * (pv - cv)) / det;
                            float w1 = ((cv - av) * (pu - cu) + (au - cu) * (pv - cv)) / det;
                            float w2 = 1f - w0 - w1;
                            if (w0 < -1e-5f || w1 < -1e-5f || w2 < -1e-5f) continue;
                            float along = (w0 * A[axis] + w1 * B[axis] + w2 * C[axis] - start) * away;
                            if (along < 0f || along > 2f * reach || along >= best) continue;
                            best = along;
                            hit = part.Number;
                        }
                    }
                    string surface = "none", behind = "none";
                    if (hit >= 0)
                    {
                        float at = start + away * best;
                        float gap = (at - plane) * away;
                        surface = F5(at);
                        behind = F5(gap);
                        if (gap < 0f) covered++;
                    }
                    lines.Add(string.Join("\t", i.ToString(CultureInfo.InvariantCulture), view.IdOf(i) ?? "", d.Texture,
                        hit.ToString(CultureInfo.InvariantCulture), F(point.x), F(point.y), F(point.z), surface, behind));
                }
                Say($"probe: draw {i} ({view.IdOf(i)}): the room's surface is in front of the card at {covered} of {grid * grid} points");
            }
            string path = Path.GetFullPath(Path.IsPathRooted(file) ? file : Path.Combine(_dir, file));
            File.WriteAllLines(path, lines);
            Say($"probed {cards} flat effect card(s) against {parts.Count} room part(s) into {path}");
        }

        // ---- the room's map objects at the held moment --------------------------------------------------------

        private void DumpObjects()
        {
            if (GameSettings.Arg("view-objects") is not { Length: > 0 } file) return;
            if (GameHost.Instance?.View.Current is not { } s) { Say("no snapshot to read the map objects from"); return; }
            var world = StateView3D.Instance;
            var lines = new List<string>
            {
                "id\tmesh\tdobj\tdrawn\tlayer\tmorph\tmorphv\tgame x\tgame y\tgame z\tenabled\tpos x\tpos y\tpos z\tscale x\tscale y\tscale z\tmaterial"
            };
            foreach (var obj in s.Objects)
            {
                for (int k = 0; k < obj.Meshes.Count; k++)
                {
                    var mesh = obj.Meshes[k];
                    string enabled = "", pos = "", scale = "", material = "";
                    if (world != null && world.TryGetObjectTransform(obj.Id, k, out var t, out bool on, out _))
                    {
                        enabled = on ? "1" : "0";
                        var p = t.position;
                        var sc = t.lossyScale;
                        pos = $"{F(p.x)} {F(p.y)} {F(p.z)}";
                        scale = $"{F(sc.x)} {F(sc.y)} {F(sc.z)}";
                        if (t.GetComponent<Renderer>() is { } r)
                        {
                            var names = new List<string>();
                            foreach (var m in r.sharedMaterials) names.Add(m == null ? "" : m.name);
                            material = string.Join("|", names);
                        }
                    }
                    lines.Add(string.Join("\t", obj.Id.ToString(CultureInfo.InvariantCulture), k.ToString(CultureInfo.InvariantCulture),
                        obj.Dobj ? "1" : "0", mesh.Drawn ? "1" : "0", mesh.Layer.ToString(CultureInfo.InvariantCulture),
                        F(obj.Morph), F(obj.MorphV), F(mesh.World[3]), F(mesh.World[7]), F(mesh.World[11]),
                        enabled, pos, scale, material));
                }
            }
            string path = Path.GetFullPath(Path.IsPathRooted(file) ? file : Path.Combine(_dir, file));
            File.WriteAllLines(path, lines);
            Say($"wrote {s.Objects.Count} map objects to {path}");
        }

        // ---- the event's live workers at the held moment -------------------------------------------------------

        private void DumpWorkers()
        {
            if (GameSettings.Arg("view-workers") is not { Length: > 0 } file) return;
            if (GameHost.Instance?.Game is not { } game) { Say("no game to read the event's workers from"); return; }
            byte[] buffer = Array.Empty<byte>();
            int length = game.AtelWorkersInto(ref buffer);
            var rows = new List<AtelLiveWorker>();
            if (length <= 0 || !AtelWorkersCodec.Decode(buffer, length, rows, out _)) { Say("no live workers to write"); return; }
            var lines = new List<string> { "controller\tlevel\tindex\tentry\tpc\tpcOffset\twait\tflags\topcode\toperand\taddress" };
            foreach (var w in rows)
                lines.Add(string.Join("\t", w.Controller.ToString(CultureInfo.InvariantCulture), w.Level.ToString(CultureInfo.InvariantCulture),
                    w.Index.ToString(CultureInfo.InvariantCulture), w.Entry.ToString(CultureInfo.InvariantCulture),
                    w.Pc.ToString(CultureInfo.InvariantCulture), w.PcOffset.ToString(CultureInfo.InvariantCulture),
                    w.Wait.ToString(CultureInfo.InvariantCulture), "0x" + w.Flags.ToString("x2"),
                    "0x" + w.Opcode.ToString("x2"), w.Operand.ToString(CultureInfo.InvariantCulture),
                    "0x" + w.Address.ToString("x8")));
            string path = Path.GetFullPath(Path.IsPathRooted(file) ? file : Path.Combine(_dir, file));
            File.WriteAllLines(path, lines);
            Say($"wrote {rows.Count} live workers to {path}");
        }

        /// <summary>The title, the opening logos and the attract loop: not a room a jump can start from.</summary>
        private static bool IsSystemMap(int map) => map is 0x17 or 0x15c or 0x15d;

        private static string F(float v) => v.ToString("F2", CultureInfo.InvariantCulture);
        /// <summary>Five decimals: how far a surface lies from a card, to a hundredth of a millimetre.</summary>
        private static string F5(float v) => v.ToString("F5", CultureInfo.InvariantCulture);

        private static void Fail(string why)
        {
            Debug.Log($"ffx selftest: FAIL ({why})");
            SelfTestExit.Quit(1);
        }

        // ---- the free-camera poses at a held update -------------------------------------------------------------

        private IEnumerator Run()
        {
            BesaidTest.BeforeCapture = null;
            if (GameSettings.Flag("view-depth")) DepthFacts();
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
            yield return Depth(name);
        }

        // ---- the depth buffer at a picture ----------------------------------------------------------------------

        /// <summary>
        /// Dev only, with <c>--view-depth</c>: what the depth buffer is on this machine (the format Unity picks for a
        /// depth-stencil target, whether its Z is reversed, the multisample count), and after every picture the
        /// depth buffer the effects draw into read back as raw 32-bit floats (<c>NAME-depth.f32</c>, the texture's
        /// bottom row first) with the camera's matrices (<c>NAME-depth.txt</c>). A depth-tested overlay laid on a wall
        /// lives or dies by the first and by what the rasteriser put in the second.
        /// </summary>
        private IEnumerator Depth(string name)
        {
            if (!GameSettings.Flag("view-depth")) yield break;
            var camera = StateView3D.ClassicCamera;
            var texture = EffectOverlay.DepthDumpTarget;
            if (camera == null || texture == null) { Say("depth: no camera or no depth dump to read"); yield break; }
            Say(FormattableString.Invariant(
                $"depth dump {texture.width}x{texture.height} {texture.graphicsFormat} (screen {Screen.width}x{Screen.height}, camera {camera.pixelWidth}x{camera.pixelHeight})"));
            if (!SystemInfo.supportsAsyncGPUReadback) { Say("depth: this machine has no asynchronous readback"); yield break; }
            var request = AsyncGPUReadback.Request(texture, 0, TextureFormat.RFloat);
            for (int i = 0; i < 120 && !request.done; i++) yield return null;
            if (!request.done || request.hasError) { Say("depth: the readback did not finish or failed"); yield break; }
            var data = request.GetData<float>();
            var bytes = new byte[data.Length * sizeof(float)];
            Buffer.BlockCopy(data.ToArray(), 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(Path.Combine(_dir, name + "-depth.f32"), bytes);
            var lines = new List<string>
            {
                FormattableString.Invariant($"size\t{texture.width}\t{texture.height}"),
                FormattableString.Invariant($"screen\t{Screen.width}\t{Screen.height}"),
                FormattableString.Invariant($"pixelRect\t{camera.pixelRect.x}\t{camera.pixelRect.y}\t{camera.pixelRect.width}\t{camera.pixelRect.height}"),
                FormattableString.Invariant($"device\t{SystemInfo.graphicsDeviceType}\treversedZ\t{SystemInfo.usesReversedZBuffer}"),
                "projection\t" + Row(camera.projectionMatrix),
                "view\t" + Row(camera.worldToCameraMatrix),
            };
            File.WriteAllLines(Path.Combine(_dir, name + "-depth.txt"), lines);
            Say($"depth: wrote {data.Length} values for {name} ({texture.width}x{texture.height})");
        }

        /// <summary>A matrix as sixteen round-trip numbers, a row at a time.</summary>
        private static string Row(Matrix4x4 m)
        {
            var cells = new string[16];
            int i = 0;
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++) cells[i++] = m[r, c].ToString("R", CultureInfo.InvariantCulture);
            return string.Join("\t", cells);
        }

        /// <summary>Dev only, with <c>--view-depth</c>: the depth buffer's kind on this machine.</summary>
        private static void DepthFacts()
        {
            Say(string.Format(CultureInfo.InvariantCulture,
                "depth facts: api {0} shader level {1} reversedZ {2} default depth-stencil {3} d32s8 {4} d24s8 {5} d16 {6} msaa {7} async readback {8}",
                SystemInfo.graphicsDeviceType, SystemInfo.graphicsShaderLevel, SystemInfo.usesReversedZBuffer,
                SystemInfo.GetGraphicsFormat(DefaultFormat.DepthStencil),
                SystemInfo.IsFormatSupported(GraphicsFormat.D32_SFloat_S8_UInt, FormatUsage.Render),
                SystemInfo.IsFormatSupported(GraphicsFormat.D24_UNorm_S8_UInt, FormatUsage.Render),
                SystemInfo.IsFormatSupported(GraphicsFormat.D16_UNorm, FormatUsage.Render),
                QualitySettings.antiAliasing, SystemInfo.supportsAsyncGPUReadback));
        }
    }
}
