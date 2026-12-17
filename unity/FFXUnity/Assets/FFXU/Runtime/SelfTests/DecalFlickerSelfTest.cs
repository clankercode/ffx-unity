// FFXU (lane B503 decal-flicker): counts z-fighting around a coplanar decal as flickering pixels, while a camera
// pans over it. Dev builds only. The owner saw a wall glyph flicker in Omega Ruins' Third camera and not under the
// game's; this probe measures the same thing numerically (a pixel counts as flickering when it moves more than
// 8/255 in a channel between consecutive frames, inside a square crop centred on the decal point).
//
//   --selftest-decal-flicker=DIR            (under the data folder) where the files go
//   --flicker-warp=MAP[:ENT]                jump there first (a map number or room code, e.g. omeg00)
//   --flicker-at=x,y,z                      the decal point, Unity scene space
//                                           (omeg00's glyph wall: -608,-323,492)
//   --flicker-mode=third|closeup|boom       third pans FFXU's own Third camera (the own-mode near rule); closeup
//                                           holds StateView3D.CloseUp at exact distances (which draws through the
//                                           game camera, the game-near rule); boom sweeps the Third camera at its
//                                           tightest zoom and First person in a narrow room, recording each frame
//                                           how close the nearest scenery sits to the camera against the near plane
//                                           (the boom-clipping check) — one run each
//   --flicker-dists=7,15,27                 the closeup sweep distances
//   --flicker-seconds=S                     seconds per half-sweep (default 3)
//   --flicker-zoom=F                        the third camera's zoom (default 1)
//
// DIR/counts.tsv: one row per frame (clip, frame, game update, near and far plane of the drawn camera, the drawn
// mode, the decal point's viewport position and view distance, flickering pixels in the crop). DIR/crops/ keeps
// every 20th crop as a jpg. DIR/summary.tsv: per clip the frames counted, the mean and peak flickering pixels, and
// the near planes seen. boom instead writes DIR/booms.tsv (per frame the camera's distance to the leader's chest and
// to the nearest scenery ray hit, and whether either sits inside the near plane) and full frames to DIR/shots. It
// passes only when every clip counted the frames it asked for — a clip the deadline or a camera-mode wait cut
// short is a FAIL, never a PASS over 1-frame numbers (B503: the omeg00 runs ate a 240 s deadline and still said PASS).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Looks.Fire;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Collections;

namespace FFXU.Runtime
{
    internal sealed class DecalFlickerSelfTest : MonoBehaviour
    {
        private const int CropHalf = 96;
        private const int DiffThreshold = 8;
        private const int CropSize = CropHalf * 2;

        private string _dir = "";
        private Vector3 _at = new(-608f, -323f, 492f); // omeg00's glyph wall (owner report 2026-12-17, scene space)
        private Vector3 _eye = new(-575.34f, -321.07f, 549.24f); // the owner's game eye, for the closeup direction
        private string _warp = "";
        private int _warpEnt;
        private bool _closeup, _boom;
        private float[] _dists = { 7f, 15f, 27f };
        private float _seconds = 3f;
        private float _zoom = 1f;
        private double _deadline;
        private bool _done;
        private readonly StringBuilder _rows = new(), _summary = new(), _booms = new();
        private Texture2D? _tex, _shotTex;
        private Color32[]? _previous, _current;
        private GameHost? _host;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? dir = GameSettings.Arg("selftest-decal-flicker");
            if (!BuildFlavor.IsDev || string.IsNullOrEmpty(dir)) return;
            var t = new GameObject("Decal flicker self-test").AddComponent<DecalFlickerSelfTest>();
            t._dir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
            t._warp = GameSettings.Arg("flicker-warp") ?? "";
            var warpParts = t._warp.Split(':');
            if (warpParts.Length >= 2 && int.TryParse(warpParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int e)) t._warpEnt = e;
            t._warp = warpParts[0];
            if (GameSettings.Arg("flicker-at") is { } at && !ReadPoint(at, out t._at)) { Debug.Log("ffx selftest decal-flicker: FAIL (--flicker-at)"); return; }
            if (GameSettings.Arg("flicker-eye") is { } eye && !ReadPoint(eye, out t._eye)) { Debug.Log("ffx selftest decal-flicker: FAIL (--flicker-eye)"); return; }
            string mode = GameSettings.Arg("flicker-mode") ?? "";
            t._closeup = string.Equals(mode, "closeup", StringComparison.OrdinalIgnoreCase);
            t._boom = string.Equals(mode, "boom", StringComparison.OrdinalIgnoreCase);
            if (GameSettings.Arg("flicker-dists") is { } ds)
            {
                var list = ds.Split(',').Select(s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float d) && d >= 1f ? d : 0f).Where(d => d > 0f).ToArray();
                if (list.Length > 0) t._dists = list;
            }
            if (float.TryParse(GameSettings.Arg("flicker-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out float s) && s >= 1f) t._seconds = s;
            if (float.TryParse(GameSettings.Arg("flicker-zoom"), NumberStyles.Float, CultureInfo.InvariantCulture, out float z) && z >= .45f) t._zoom = z;
            t._tex = new Texture2D(CropSize, CropSize, TextureFormat.RGBA32, false);
            t._current = new Color32[CropSize * CropSize];
            t._previous = new Color32[CropSize * CropSize];
        }

        private static bool ReadPoint(string arg, out Vector3 v)
        {
            v = default;
            var p = arg.Split(',');
            if (p.Length != 3) return false;
            var f = new float[3];
            for (int i = 0; i < 3; i++)
                if (!float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i])) return false;
            v = new Vector3(f[0], f[1], f[2]);
            return true;
        }

        private bool Late() => Time.realtimeSinceStartupAsDouble > _deadline;
        private static void Log(string s) => Debug.Log("ffx selftest decal-flicker: " + s);

        private void Start() { _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300); StartCoroutine(Run()); }

        private static bool Settled(GameHost host)
        {
            var s = host.View.Current;
            var w = StateView3D.Instance;
            return s != null && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0
                && s.World.Level.StartsWith("/map/", StringComparison.Ordinal);
        }

        private IEnumerator Run()
        {
            while (!Late() && (GameHost.Instance is not { Started: true } h0 || h0.View.Current == null)) yield return null;
            var host = GameHost.Instance!;
            _host = host;
            while (!Late() && !(host.View.Current?.World.PlayerControl ?? false)) yield return null;
            if (Late()) { Fail("the first room never gave the control"); yield break; }
            if (_warp.Length > 0)
            {
                int? map = null;
                yield return Room(_warp, Late, m => map = m, why => Fail($"warp lookup: {why}"));
                if (map is not int target) yield break;
                while (!Late())
                {
                    if (host.View.Current is { } cs && cs.World.PlayerControl)
                    {
                        string? refusal = host.Game!.MapJumpRefusal(target, _warpEnt);
                        if (string.IsNullOrEmpty(refusal)) break; // the jump is allowed
                        bool transient = refusal == FFXU.Interop.FfxGame.MapJumpChecking
                            || refusal.IndexOf("paused", StringComparison.OrdinalIgnoreCase) >= 0
                            || refusal.IndexOf("fade", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!transient) { Fail($"warp refused: {refusal}"); yield break; }
                    }
                    yield return null;
                }
                string? err = null;
                yield return FFXU.Runtime.Looks.Fire.FireCensusSelfTest.WarpToMap(host, target, _warpEnt, Late, e => err = e);
                if (err != null) { Fail($"warp: {err}"); yield break; }
                while (!Late() && !(Settled(host) && (host.View.Current?.World.PlayerControl ?? false))) yield return null;
                if (Late()) { Fail("the warped room never settled"); yield break; }
                Log($"warped to {host.View.Current?.World.Level}");
            }
            Directory.CreateDirectory(_dir);
            Directory.CreateDirectory(Path.Combine(_dir, "crops"));
            _rows.AppendLine("clip,frame,update,mode,near,far,drawn,vpx,vpy,view_dist,flicker_px");
            if (_boom) yield return BoomClip();
            else if (_closeup) yield return CloseUpClips();
            else yield return ThirdClip();
            _tex = null;
            // the verdict gate: a clip short of its asked-for frames is a FAIL (deadline-eaten or mode-wait cut)
            var counted = new Dictionary<string, int>();
            foreach (var kv in _acc) counted[kv.Key] = kv.Value.Frames;
            string? short_ = ShortClipVerdict(_expected, counted, _boom ? _boomRows : int.MaxValue, _expectedBoom);
            if (short_ != null) { Fail(short_); yield break; }
            FinishRows();
            File.WriteAllText(Path.Combine(_dir, "counts.tsv"), _rows.ToString());
            File.WriteAllText(Path.Combine(_dir, "summary.tsv"), _summary.ToString());
            if (_boom) File.WriteAllText(Path.Combine(_dir, "booms.tsv"), _booms.ToString());
            Log($"PASS ({_acc.Count} clips); counts in {_dir}");
            yield return QuitSoon(true);
        }

        /// <summary>The third-person clip: FFXU's own camera orbits the leader, sweeping yaw past the decal wall.</summary>
        private IEnumerator ThirdClip()
        {
            var modes = CameraModes.Instance;
            if (modes == null) { Fail("no camera modes"); yield break; }
            modes.Ask(CameraMode.Third);
            double until = Time.realtimeSinceStartupAsDouble + 30;
            while (!Late() && modes.Drawn != CameraMode.Third && Time.realtimeSinceStartupAsDouble < until) yield return null;
            if (modes.Drawn != CameraMode.Third) { Fail("Third never drew"); yield break; }
            modes.Zoom = _zoom;
            for (int i = 0; i < 45 && !Late(); i++) yield return null; // the boom and pivot settle
            var cam = Camera.main;
            float yaw0 = cam != null ? cam.transform.eulerAngles.y : 0f;
            const float span = 25f;
            _expected["third"] = 2 * Mathf.CeilToInt(_seconds * 60f);
            for (int pass = 0; pass < 2 && !Late(); pass++)
            {
                int frames = Mathf.CeilToInt(_seconds * 60f);
                float from = pass == 0 ? yaw0 - span : yaw0 + span, to = pass == 0 ? yaw0 + span : yaw0 - span;
                for (int i = 0; i < frames && !Late(); i++)
                {
                    modes.OrbitYaw = Mathf.Lerp(from, to, i / (float)(frames - 1));
                    yield return new WaitForEndOfFrame();
                    Capture("third", i, "third", cam);
                }
            }
            modes.Ask(CameraMode.Game); // give the room back the game's view
        }

        /// <summary>The closeup clips: exact distances to the decal, drawn through the game camera (the game-near rule).</summary>
        private IEnumerator CloseUpClips()
        {
            var world = StateView3D.Instance;
            if (world == null) { Fail("no 3D view"); yield break; }
            Vector3 dir0 = (_eye - _at);
            if (dir0.sqrMagnitude < 1e-4f) dir0 = new Vector3(.4f, .1f, .9f);
            dir0.Normalize();
            world.CloseUpFov = 30f;
            // hoist the game camera once, like the boom sweep does: the clip must measure with the camera it
            // started with even if the room's entry event changes Camera.main mid-clip (a disabled camera
            // still reports, and the screen still shows the mode's view)
            var cam = Camera.main;
            if (cam == null) { Fail("no game camera for the closeups"); yield break; }
            foreach (float d in _dists)
            {
                const float span = 20f;
                _expected[$"closeup{d:0}"] = 2 * Mathf.CeilToInt(_seconds * 60f);
                for (int pass = 0; pass < 2 && !Late(); pass++)
                {
                    int frames = Mathf.CeilToInt(_seconds * 60f);
                    float from = pass == 0 ? -span : span, to = pass == 0 ? span : -span;
                    for (int i = 0; i < frames && !Late(); i++)
                    {
                        float angle = Mathf.Lerp(from, to, i / (float)(frames - 1));
                        var dir = Quaternion.AngleAxis(angle, Vector3.up) * dir0;
                        world.CloseUp = (_at + dir * d, _at);
                        yield return new WaitForEndOfFrame();
                        Capture($"closeup{d:0}", i, $"closeup{d:0}", cam);
                    }
                }
            }
            world.CloseUp = null;
        }

        /// <summary>The boom clip: Third pulled to the tightest zoom and First person, sweeping yaw in a narrow
        /// room. Each frame casts rays from the drawn camera (centre, the frustum corners and edge midpoints, and
        /// straight down) against the room's scenery colliders — the same meshes the boom clamps against — and
        /// records how close the nearest scenery sits against the near plane, and the camera's distance to the
        /// leader's chest. Full frames land in DIR/shots for the before/after pictures.</summary>
        private IEnumerator BoomClip()
        {
            var modes = CameraModes.Instance;
            if (modes == null) { Fail("no camera modes"); yield break; }
            Directory.CreateDirectory(Path.Combine(_dir, "shots"));
            _booms.AppendLine("clip,frame,near,far,cam_to_chest,min_wall,wall_cut,chest_cut");
            yield return BoomSweep(modes, CameraMode.Third);
            yield return BoomSweep(modes, CameraMode.First);
            modes.Ask(CameraMode.Game); // give the room back the game's view
        }

        private IEnumerator BoomSweep(CameraModes modes, CameraMode mode)
        {
            modes.Ask(mode);
            double until = Time.realtimeSinceStartupAsDouble + 30;
            while (!Late() && modes.Drawn != mode && Time.realtimeSinceStartupAsDouble < until) yield return null;
            if (modes.Drawn != mode) { Fail($"{mode} never drew"); yield break; }
            if (mode == CameraMode.Third) modes.Zoom = Cameras.ThirdPersonView.MinZoom; // the tightest boom: the wall-closing case
            for (int i = 0; i < 45 && !Late(); i++) yield return null; // the boom and pivot settle
            _expectedBoom += 2 * Mathf.CeilToInt(_seconds * 60f);
            var cam = Camera.main;
            float yaw0 = cam != null ? cam.transform.eulerAngles.y : 0f;
            const float span = 25f;
            string tag = mode == CameraMode.Third ? "thirdboom" : "first";
            for (int pass = 0; pass < 2 && !Late(); pass++)
            {
                int frames = Mathf.CeilToInt(_seconds * 60f);
                float from = pass == 0 ? yaw0 - span : yaw0 + span, to = pass == 0 ? yaw0 + span : yaw0 - span;
                for (int i = 0; i < frames && !Late(); i++)
                {
                    modes.OrbitYaw = Mathf.Lerp(from, to, i / (float)(frames - 1));
                    yield return new WaitForEndOfFrame();
                    ProbeClip(tag, i, modes, cam);
                }
            }
        }

        private static readonly Vector2[] ProbePoints =
        {
            new(.5f, .5f), new(0f, 0f), new(1f, 0f), new(0f, 1f), new(1f, 1f),
            new(.5f, 0f), new(.5f, 1f), new(0f, .5f), new(1f, .5f),
        };

        private void ProbeClip(string tag, int frame, CameraModes modes, Camera? cam)
        {
            if (cam == null) return;
            float minWall = float.PositiveInfinity;
            var origin = cam.transform.position;
            foreach (var p in ProbePoints)
            {
                var ray = cam.ViewportPointToRay(p);
                if (Physics.Raycast(ray, out var hit, 500f, Cameras.RoomColliders.Mask, QueryTriggerInteraction.Ignore))
                    minWall = Mathf.Min(minWall, hit.distance);
            }
            if (Physics.Raycast(origin, Vector3.down, out var down, 500f, Cameras.RoomColliders.Mask, QueryTriggerInteraction.Ignore))
                minWall = Mathf.Min(minWall, down.distance);
            float chest = Vector3.Distance(origin, modes.LeaderPosition + Vector3.up * (modes.LeaderHeight * .6f));
            float wall = float.IsFinite(minWall) ? minWall : -1f;
            int wallCut = cam.nearClipPlane >= minWall ? 1 : 0, chestCut = cam.nearClipPlane >= chest ? 1 : 0;
            _boomRows++;
            _booms.AppendLine(FormattableString.Invariant(
                $"{tag},{frame},{cam.nearClipPlane:F3},{cam.farClipPlane:F1},{chest:F2},{wall:F2},{wallCut},{chestCut}"));
            if (frame % 45 != 0) return;
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            var before = RenderTexture.active;
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            RenderTexture.active = rt;
            if (_shotTex == null || _shotTex.width != Screen.width || _shotTex.height != Screen.height)
            {
                if (_shotTex != null) Destroy(_shotTex);
                _shotTex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false);
            }
            _shotTex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            _shotTex.Apply(false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(_dir, "shots", $"{tag}-{frame:0000}.jpg"), _shotTex.EncodeToJPG(90));
        }

        private void Capture(string tag, int frame, string mode, Camera cam)
        {
            if (cam == null || _tex == null || _current == null) return;
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            var before = RenderTexture.active;
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            RenderTexture.active = rt;
            // the capture's rows can run bottom-up (OpenGL): put the decal point in crop space accordingly
            var v = cam.WorldToViewportPoint(_at);
            float py = (SystemInfo.graphicsUVStartsAtTop ? 1f - v.y : v.y) * rt.height;
            int x0 = Mathf.Clamp(Mathf.RoundToInt(v.x * rt.width) - CropHalf, 0, rt.width - CropSize);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(py) - CropHalf, 0, rt.height - CropSize);
            _tex.ReadPixels(new Rect(x0, y0, CropSize, CropSize), 0, 0);
            _tex.Apply(false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            _tex.GetPixelData<Color32>(0).CopyTo(_current);
            int diff = _hasPrev ? CountFlicker(_previous, _current) : 0;
            (_previous, _current) = (_current, _previous);
            _hasPrev = true;
            long update = _host?.View.Current?.Update is { } u ? u : -1;
            _rows.AppendLine(FormattableString.Invariant(
                $"{tag},{frame},{update},{mode},{cam.nearClipPlane:F3},{cam.farClipPlane:F1},{CameraModes.Instance?.Drawn},{v.x:F4},{v.y:F4},{v.z:F2},{diff}"));
            if (frame % 20 == 0)
                File.WriteAllBytes(Path.Combine(_dir, "crops", $"{tag}-{frame:0000}.jpg"), _tex.EncodeToJPG(88));
            Summarize(tag, diff, cam.nearClipPlane);
        }

        private static int CountFlicker(Color32[] a, Color32[] b)
        {
            int n = 0;
            for (int i = 0; i < a.Length; i++)
            {
                var p = a[i]; var q = b[i];
                if (Math.Abs(p.r - q.r) > DiffThreshold || Math.Abs(p.g - q.g) > DiffThreshold || Math.Abs(p.b - q.b) > DiffThreshold) n++;
            }
            return n;
        }

        private bool _hasPrev; // the clip's first capture has no previous frame: its diff is 0, never a diff against the zero buffer
        private readonly Dictionary<string, (int Frames, double Sum, int Peak, float NearMin, float NearMax)> _acc = new();
        private readonly Dictionary<string, int> _expected = new(); // flicker clip -> the frame count it asked for
        private int _expectedBoom; // minimum rows across both boom sweeps
        private int _boomRows;

        /// <summary>The probe's verdict rule, shared with its EditMode tests: null when every expected clip counted at
        /// least the frames it asked for, otherwise the first FAIL reason. A clip cut short by the deadline or a
        /// camera-mode wait must never come back as a PASS over 1-frame numbers (B503: the omeg00 before-run did).
        /// <paramref name="countedBoom"/> of <see cref="int.MaxValue"/> means the run took no boom clip.</summary>
        internal static string? ShortClipVerdict(IReadOnlyDictionary<string, int> expected,
            IReadOnlyDictionary<string, int> counted, int countedBoom, int expectedBoom)
        {
            foreach (var kv in expected)
            {
                counted.TryGetValue(kv.Key, out int n);
                if (n < kv.Value) return $"clip {kv.Key} counted {n} of {kv.Value} frames";
            }
            if (countedBoom < expectedBoom) return $"boom recorded {countedBoom} of {expectedBoom} frames";
            return null;
        }

        private void Summarize(string tag, int diff, float near)
        {
            if (!_acc.TryGetValue(tag, out var a)) a = (0, 0, 0, float.MaxValue, 0);
            _acc[tag] = (a.Frames + 1, a.Sum + diff, Math.Max(a.Peak, diff), Math.Min(a.NearMin, near), Math.Max(a.NearMax, near));
        }

        private void FinishRows()
        {
            _summary.AppendLine("clip,frames,mean_flicker_px,peak_flicker_px,near_min,near_max");
            foreach (var (tag, a) in _acc.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                _summary.AppendLine(FormattableString.Invariant(
                    $"{tag},{a.Frames},{a.Sum / Math.Max(1, a.Frames - 1):F1},{a.Peak},{a.NearMin:F3},{a.NearMax:F3}"));
        }

        /// <summary>A room by the warp argument: a map number, or a room code or level fragment (<c>omeg00</c>) in the
        /// room graph's catalogue.</summary>
        private IEnumerator Room(string arg, Func<bool> late, Action<int> found, Action<string> fail)
        {
            if (int.TryParse(arg, out int map)) { found(map); yield break; }
            var host = GameHost.Instance!;
            if (host.Game is not { } game) { fail("the game is not running"); yield break; }
            string language = host.View.Current is { } snap ? FFXU.Runtime.UI.MessageView.LanguageCode(snap.World.Language) : "us";
            var task = FFXU.Runtime.DebugTools.RoomGraphData.LoadAsync(game, host.GameDirectory ?? Paths.Game, Paths.Data, language);
            while (!task.IsCompleted && !late()) yield return null;
            if (!task.IsCompleted) { fail("timed out"); yield break; }
            FFXU.Runtime.DebugTools.RoomNode? room = null;
            try
            {
                room = task.Result.Model.Rooms.FirstOrDefault(r =>
                    string.Equals(r.Code, arg, StringComparison.OrdinalIgnoreCase)
                    || r.Level.IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            catch (Exception e) { fail(e.Message); yield break; }
            if (room == null) { fail($"no field room is named '{arg}'"); yield break; }
            Log($"warp target {arg}: map {room.Map} ({room.Level})");
            found(room.Map);
        }

        private void Fail(string why)
        {
            if (_done) return;
            _done = true;
            try { FinishRows(); File.WriteAllText(Path.Combine(_dir, "counts.tsv"), _rows.ToString()); File.WriteAllText(Path.Combine(_dir, "summary.tsv"), _summary.ToString()); if (_boom) File.WriteAllText(Path.Combine(_dir, "booms.tsv"), _booms.ToString()); }
            catch { /* the folders may not exist yet */ }
            Log($"FAIL ({why})");
            StartCoroutine(QuitSoon(false));
        }

        private static IEnumerator QuitSoon(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
