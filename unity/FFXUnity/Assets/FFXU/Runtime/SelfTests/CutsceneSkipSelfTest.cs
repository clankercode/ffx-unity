#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Media;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// Cutscene skip self-check:
    /// <list type="bullet">
    /// <item><c>--selftest-cutscene-skip [--skip-walk=MAP] [--skip-shot=PATH]</c>: reaches a cutscene, verifies
    /// start, "Skipping…" notice, speed 8×, cancel + restore to 1.5×, restart, and automatic stop with speed
    /// restoration when control returns.</item>
    /// <item><c>--selftest-cutscene-skip=natural [--skip-walk=MAP]</c>: plays the same scene naturally at 1×
    /// confirming plain dialogue, logging the same final state line (map, story, party) for comparison.</item>
    /// <item><c>--selftest-cutscene-skip=movie</c>: triggers the skip chord during a playing movie and verifies
    /// <see cref="MovieView.Skip"/> ends it without starting fast-forward.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class CutsceneSkipSelfTest : MonoBehaviour
    {
        private enum Mode { Skip, Natural, Movie }
        private const int Confirm = CutsceneSkip.ConfirmScan;
        private const double TestBaseSpeed = 1.5;
        private const double StallSeconds = 5.0;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };

        private Mode _mode;
        private int _walkTarget;
        private string? _shotPath;
        private bool _shotTaken;
        private bool _walking, _walked, _finish;
        private string? _walkError;
        private int _phase;
        private double _started, _sceneStarted, _nextTap, _movieSince = -1, _movieSkipAt = -1;
        private bool _hasControlSince;
        private uint _controlSinceUpdate;
        private uint _lastTapUpdate;
        private int _naturalTaps;
        private uint _lastProgressUpdate;
        private double _progressAt = -1;
        private double _waitSceneAt = -1;
        private readonly bool[] _arrows = new bool[4];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-cutscene-skip") || GameSettings.Arg("selftest-cutscene-skip") != null)
                new GameObject("Cutscene skip check").AddComponent<CutsceneSkipSelfTest>();
        }

        private void Awake()
        {
            string? arg = GameSettings.Arg("selftest-cutscene-skip");
            _mode = string.Equals(arg, "natural", StringComparison.OrdinalIgnoreCase) ? Mode.Natural
                : string.Equals(arg, "movie", StringComparison.OrdinalIgnoreCase) ? Mode.Movie
                : Mode.Skip;
            _walkTarget = GameSettings.Int("skip-walk", 0);
            _shotPath = GameSettings.Arg("skip-shot");
            if (_shotPath != null) _shotPath = Path.GetFullPath(_shotPath);
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (_finish || GameHost.Instance is not { } host || Ui.Instance is not { } ui) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            var s = host.View.Current;
            if (now - _started > GameSettings.Int("selftest-timeout", 180))
            {
                Finish(false, $"timed out in phase {_phase} (map={s?.World.Map}, level={s?.World.Level}, control={s?.World.PlayerControl}, skipping={ui.Pause.Skipping})");
                return;
            }
            if (host.StartupPackPending || host.Game is not { } game || s == null) return;
            if (_walkError != null) { Finish(false, _walkError); return; }
            if (_walking) return;

            if (_mode == Mode.Movie) { TickMovie(host, game, ui, now); return; }

            if (_walkTarget > 0 && !_walked)
            {
                if (!FieldReady(s)) return;
                _walking = true;
                StartCoroutine(Walk(host, _walkTarget));
                return;
            }

            if (_mode == Mode.Natural) { TickNatural(host, game, s, now); return; }
            TickSkip(host, game, ui, s, now);
        }

        private bool CheckUpdateStall(Snapshot s, double now, string where)
        {
            if (_progressAt < 0 || s.Update != _lastProgressUpdate)
            {
                _lastProgressUpdate = s.Update;
                _progressAt = now;
                return false;
            }
            if (now - _progressAt <= StallSeconds) return false;
            Finish(false, $"stalled for {StallSeconds:F0}s in {where} at update {s.Update} (map={s.World.Map}, level={s.World.Level}, control={s.World.PlayerControl})");
            return true;
        }

        private void TickMovie(GameHost host, Interop.FfxGame game, Ui ui, double now)
        {
            var movie = MovieView.Instance;
            if (_phase == 0)
            {
                if (movie == null || !movie.IsActive || !movie.Playback.playing || movie.Playback.ended) return;
                if (_movieSince < 0) { _movieSince = now; return; }
                if (now - _movieSince < 0.5) return;
                var result = ui.Pause.TriggerCutsceneSkipForTest(host, game);
                if (result != CutsceneSkip.TriggerResult.SkippedMovie || ui.Pause.Skipping)
                { Finish(false, $"movie chord returned {result}, skipping={ui.Pause.Skipping}"); return; }
                _movieSkipAt = now;
                _phase = 1;
                return;
            }
            if (movie == null || !movie.IsActive)
            {
                Finish(true, $"movie skipped via MovieView.Skip() in {now - _movieSkipAt:F2}s");
                return;
            }
            if (now - _movieSkipAt > StallSeconds)
                Finish(false, $"movie still active {StallSeconds:F0}s after Skip() (playing={movie.Playback.playing}, ended={movie.Playback.ended})");
        }

        private void TickSkip(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            switch (_phase)
            {
                case 0:
                    if (s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading || !ui.Pause.Warm)
                    {
                        if (_walked && s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
                        {
                            if (_waitSceneAt < 0) _waitSceneAt = now;
                            else if (now - _waitSceneAt > StallSeconds)
                                Finish(false, $"no cutscene started {StallSeconds:F0}s after walk (map={s.World.Map}, level={s.World.Level})");
                        }
                        return;
                    }
                    _waitSceneAt = -1;
                    game.SetSpeed(TestBaseSpeed);
                    _sceneStarted = now;
                    var start = ui.Pause.TriggerCutsceneSkipForTest(host, game);
                    if (start != CutsceneSkip.TriggerResult.Started || !ui.Pause.Skipping
                        || !ui.Pause.SkipNoticeShown || ui.Pause.SkipNotice != "Skipping…"
                        || Math.Abs(game.Speed - CutsceneSkip.SkipSpeed) > 1e-6)
                    {
                        Finish(false, $"start failed: result={start} skipping={ui.Pause.Skipping} notice={ui.Pause.SkipNoticeShown}/'{ui.Pause.SkipNotice}' speed={game.Speed}");
                        return;
                    }
                    _phase = 1;
                    break;
                case 1:
                    // Verify cancel + speed restoration, then restart skip.
                    if (!ui.Pause.CancelCutsceneSkipForTest(game))
                    { Finish(false, "cancel returned false while skipping"); return; }
                    if (ui.Pause.Skipping || ui.Pause.SkipNoticeShown || Math.Abs(game.Speed - TestBaseSpeed) > 1e-6)
                    { Finish(false, $"after cancel: skipping={ui.Pause.Skipping} notice={ui.Pause.SkipNoticeShown} speed={game.Speed}"); return; }
                    var restart = ui.Pause.TriggerCutsceneSkipForTest(host, game);
                    if (restart != CutsceneSkip.TriggerResult.Started || !ui.Pause.Skipping
                        || !ui.Pause.SkipNoticeShown || Math.Abs(game.Speed - CutsceneSkip.SkipSpeed) > 1e-6)
                    { Finish(false, $"restart failed: result={restart} skipping={ui.Pause.Skipping} speed={game.Speed}"); return; }
                    _phase = 2;
                    break;
                case 2:
                    if (CheckUpdateStall(s, now, "skip phase 2")) return;
                    if (_shotPath != null && !_shotTaken && ui.Pause.SkipNoticeShown)
                    {
                        _shotTaken = true;
                        StartCoroutine(CaptureShot(_shotPath));
                    }
                    if (ui.Pause.Skipping) return;
                    if (ui.Pause.LastSkipStop != CutsceneSkip.StopReason.Control)
                    { Finish(false, $"stopped for {ui.Pause.LastSkipStop}, expected Control (map={s.World.Map}, story={s.World.Story})"); return; }
                    if (ui.Pause.SkipNoticeShown)
                    { Finish(false, "Skipping… notice stayed visible after stop"); return; }
                    if (Math.Abs(game.Speed - TestBaseSpeed) > 1e-6)
                    { Finish(false, $"speed after stop was {game.Speed}, expected {TestBaseSpeed}"); return; }
                    if (!s.World.PlayerControl)
                    { Finish(false, "player control false after Control stop"); return; }
                    string state = FormatState("skip", s, game.Speed, ui.Pause.SkipTaps, now - _sceneStarted);
                    Debug.Log(state);
                    Finish(true, state);
                    break;
            }
        }

        private void TickNatural(GameHost host, Interop.FfxGame game, Snapshot s, double now)
        {
            if (_phase == 0)
            {
                if (s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading)
                {
                    if (_walked && s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
                    {
                        if (_waitSceneAt < 0) _waitSceneAt = now;
                        else if (now - _waitSceneAt > StallSeconds)
                            Finish(false, $"no cutscene started {StallSeconds:F0}s after walk in natural mode (map={s.World.Map}, level={s.World.Level})");
                    }
                    return;
                }
                _waitSceneAt = -1;
                game.SetSpeed(1.0);
                _sceneStarted = now;
                _phase = 1;
                return;
            }
            if (CheckUpdateStall(s, now, "natural phase 1")) return;
            if (CutsceneSkip.HasChoice(s) || CutsceneSkip.HasBlockingMenu(s))
            {
                Finish(false, $"natural run hit choice/menu (map={s.World.Map}, mainMask={s.Menus.MainMask:x})");
                return;
            }
            if (s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
            {
                if (!_hasControlSince)
                {
                    _hasControlSince = true;
                    _controlSinceUpdate = s.Update;
                }
                else if (unchecked(s.Update - _controlSinceUpdate) >= CutsceneSkip.ControlHoldUpdates)
                {
                    string state = FormatState("natural", s, game.Speed, _naturalTaps, now - _sceneStarted);
                    Debug.Log(state);
                    Finish(true, state);
                }
                return;
            }
            _hasControlSince = false;
            uint hiddenMessages = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
            if (!s.World.MapChange && !s.World.SceneLoading
                && CutsceneSkip.HasPlainOpenMessage(s, hiddenMessages)
                && now >= _nextTap && unchecked(s.Update - _lastTapUpdate) >= CutsceneSkip.TapGapUpdates)
            {
                _nextTap = now + 0.5;
                _lastTapUpdate = s.Update;
                _naturalTaps++;
                host.TapUpdates(Confirm, 2);
            }
        }

        private static string FormatState(string mode, Snapshot s, double speed, int taps, double elapsed)
        {
            var sb = new StringBuilder();
            sb.Append($"ffx selftest cutscene-skip state: mode={mode} map={s.World.Map} level={s.World.Level} story={s.World.Story} party=");
            foreach (byte b in s.Save.Frontline) sb.Append(b.ToString("x2"));
            sb.Append('/');
            foreach (byte b in s.Save.Backline) sb.Append(b.ToString("x2"));
            sb.Append($" gil={s.Save.Gil} speed={speed:0.##} taps={taps} elapsed={elapsed:F2}s");
            return sb.ToString();
        }

        private static bool FieldReady(Snapshot s) =>
            s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && !s.World.SceneLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private IEnumerator CaptureShot(string path)
        {
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest cutscene-skip: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private IEnumerator Walk(GameHost host, int target)
        {
            var s0 = host.View.Current!;
            string from = s0.World.Level;
            var data = MapData.Parse(host.Game!.ClassicMapGameData(from), s0.World.Map);
            MapExit? found = null;
            if (data != null)
                foreach (var e in data.Exits)
                    if (Array.IndexOf(e.Maps, target) >= 0) { found = e; break; }
            if (data?.Walk == null || found is not { } door || !PlayerAt(s0, out var start))
            { _walkError = $"{from} (map {s0.World.Map}) has no exit to map {target}"; _walking = false; yield break; }

            var way = Route(data.Walk, start, door.Middle);
            if (way.Count == 0) { _walkError = $"no walk route to exit {target}"; _walking = false; yield break; }
            var through = Flat(door.Middle - (way.Count > 1 ? way[way.Count - 2] : start));
            way.Add(door.Middle + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40);

            host.Capture(this, true);
            float side = 1, best = float.MaxValue;
            double progressed = Time.realtimeSinceStartupAsDouble;
            bool flipped = false;
            while (!_finish && host.View.Current is { } s && s.World.Level == from && !s.World.MapChange)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || !PlayerAt(s, out var p))
                {
                    Steer(host, Vector3.zero, side);
                    break;
                }
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                float left = Flat(way[way.Count - 1] - p).magnitude + (way.Count - 1 - near) * 1000f;
                if (left < best - 1) { best = left; progressed = now; }
                else if (!flipped && now - progressed > 2.0)
                {
                    flipped = true; side = -side; best = float.MaxValue; progressed = now;
                }
                else if (now - progressed > StallSeconds)
                {
                    _walkError = $"walk stuck for {StallSeconds:F0}s at {p:F0} heading to map {target}";
                    break;
                }
                Steer(host, Flat(way[Mathf.Min(near + 2, way.Count - 1)] - p), side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            _walking = false;
            _walked = true;
        }

        private static bool PlayerAt(Snapshot s, out Vector3 position)
        {
            foreach (var a in s.Actors)
                if (a.Kind == 0 && a.Id == 1) { position = new Vector3(a.Position.x, a.Position.y, -a.Position.z); return true; }
            position = Vector3.zero;
            return false;
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        private void Steer(GameHost host, Vector3 direction, float side)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized) * side;
            }
            Hold(host, 0, ahead > .38f); Hold(host, 1, ahead < -.38f); Hold(host, 2, across < -.38f); Hold(host, 3, across > .38f);
        }

        private void Hold(GameHost host, int arrow, bool down)
        {
            if (_arrows[arrow] == down) return;
            _arrows[arrow] = down;
            host.Game?.ScanInput(ScanCode.Of(Arrows[arrow])!.Value, down);
        }

        private static List<Vector3> Route(WalkMesh mesh, Vector3 from, Vector3 to)
        {
            var way = new List<Vector3>();
            int n = mesh.TriangleCount;
            int start = Nearest(mesh, from), goal = Nearest(mesh, to);
            if (start < 0 || goal < 0) return way;
            var next = new int[n];
            for (int i = 0; i < n; i++) next[i] = -2;
            var queue = new Queue<int>();
            next[goal] = -1;
            queue.Enqueue(goal);
            while (queue.Count > 0 && next[start] == -2)
            {
                int t = queue.Dequeue();
                for (int k = 0; k < 3; k++)
                {
                    int o = mesh.Triangles[t * 7 + 3 + k];
                    if (o < 0 || o >= n || mesh.Blocked(o) || next[o] != -2) continue;
                    next[o] = t;
                    queue.Enqueue(o);
                }
            }
            if (next[start] == -2) return way;
            for (int t = start; t != goal; t = next[t]) way.Add(Between(mesh, t, next[t]));
            way.Add(to);
            return way;
        }

        private static Vector3 Corner(WalkMesh mesh, int triangle, int k)
        {
            int v = mesh.Triangles[triangle * 7 + k] * 3;
            return MapData.World(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]);
        }

        private static Vector3 Between(WalkMesh mesh, int a, int b)
        {
            for (int pass = 0; pass < 2; pass++, (a, b) = (b, a))
                for (int k = 0; k < 3; k++)
                    if (mesh.Triangles[a * 7 + 3 + k] == b) return (Corner(mesh, a, k) + Corner(mesh, a, (k + 1) % 3)) * .5f;
            return (Corner(mesh, b, 0) + Corner(mesh, b, 1) + Corner(mesh, b, 2)) / 3;
        }

        private static int Nearest(WalkMesh mesh, Vector3 p)
        {
            int best = -1, under = -1;
            float bestDistance = float.MaxValue, underHeight = float.MaxValue;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                if (mesh.Blocked(t)) continue;
                Vector3 a = Corner(mesh, t, 0), b = Corner(mesh, t, 1), c = Corner(mesh, t, 2), m = (a + b + c) / 3;
                float d = (m.x - p.x) * (m.x - p.x) + (m.z - p.z) * (m.z - p.z);
                if (d < bestDistance) { bestDistance = d; best = t; }
                float s0 = Side(a, b, p), s1 = Side(b, c, p), s2 = Side(c, a, p);
                bool inside = s0 >= 0 && s1 >= 0 && s2 >= 0 || s0 <= 0 && s1 <= 0 && s2 <= 0;
                if (inside && Mathf.Abs(m.y - p.y) < underHeight) { underHeight = Mathf.Abs(m.y - p.y); under = t; }
            }
            return under >= 0 ? under : best;
        }

        private static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);

        private void Finish(bool pass, string why)
        {
            _finish = true;
            Debug.Log($"ffx selftest cutscene-skip: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            Application.Quit(pass ? 0 : 1);
        }
    }
}
