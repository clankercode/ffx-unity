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
    /// <item><c>--selftest-cutscene-skip=choice</c>: talks to an NPC / save sphere that displays a plain waiting line
    /// followed by a choice, starts skip on the plain line at 8×, and verifies skip stops with
    /// <see cref="CutsceneSkip.StopReason.Choice"/> with <c>Picked == -1</c> and <c>Choice == InitialChoice</c>.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class CutsceneSkipSelfTest : MonoBehaviour
    {
        private enum Mode { Skip, Natural, Movie, Choice }
        private const int Confirm = CutsceneSkip.ConfirmScan;
        private const int FieldTalkConfirm = 0x2e; // C key: field confirm
        private const double TestBaseSpeed = 1.5;
        private const double StallSeconds = 5.0;
        private const double MovieStartLimitSeconds = 20.0;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };

        private Mode _mode;
        private int _walkTarget;
        private int _choiceWorker = -1;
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
        private ulong _lastProgressKey;
        private double _progressAt = -1;
        private double _waitSceneAt = -1;
        private double _choiceTalkAt = -1;
        private double _choiceVerifyAt = -1;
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
                : string.Equals(arg, "choice", StringComparison.OrdinalIgnoreCase) ? Mode.Choice
                : Mode.Skip;
            _walkTarget = GameSettings.Int("skip-walk", 0);
            _choiceWorker = GameSettings.Int("choice-worker", -1);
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

            if (_mode == Mode.Movie) { TickMovie(host, game, ui, s, now); return; }

            if (_walkTarget > 0 && !_walked)
            {
                if (!FieldReady(s)) return;
                _walking = true;
                StartCoroutine(Walk(host, _walkTarget));
                return;
            }

            if (_mode == Mode.Choice) { TickChoice(host, game, ui, s, now); return; }
            if (_mode == Mode.Natural) { TickNatural(host, game, s, now); return; }
            TickSkip(host, game, ui, s, now);
        }

        private static ulong ProgressKey(Snapshot s)
        {
            ulong h = 14695981039346656037UL;
            h = (h ^ s.World.Map) * 1099511628211UL;
            h = (h ^ s.World.Story) * 1099511628211UL;
            h = (h ^ s.World.EventFrame) * 1099511628211UL;
            h = (h ^ (s.World.PlayerControl ? 1UL : 0UL)) * 1099511628211UL;
            h = (h ^ (s.World.MapChange ? 2UL : 0UL)) * 1099511628211UL;
            h = (h ^ (s.World.SceneLoading ? 4UL : 0UL)) * 1099511628211UL;
            h = (h ^ s.Menus.MainMask) * 1099511628211UL;
            var msgs = s.Messages;
            for (int i = 0; i < msgs.Count; i++)
            {
                var m = msgs[i];
                if (m.State == 0) continue;
                h = (h ^ m.Window) * 1099511628211UL;
                h = (h ^ m.State) * 1099511628211UL;
                h = (h ^ m.Mode) * 1099511628211UL;
                h = (h ^ (ulong)(ushort)m.Choice) * 1099511628211UL;
                h = (h ^ (ulong)(ushort)m.Picked) * 1099511628211UL;
                h = (h ^ (ulong)m.Text.Length) * 1099511628211UL;
                if (m.Text.Length > 0)
                {
                    h = (h ^ m.Text[0]) * 1099511628211UL;
                    h = (h ^ m.Text[m.Text.Length - 1]) * 1099511628211UL;
                }
            }
            return h;
        }

        private bool CheckProgressStall(Snapshot s, double now, string where)
        {
            ulong key = ProgressKey(s);
            if (_progressAt < 0 || key != _lastProgressKey)
            {
                _lastProgressKey = key;
                _progressAt = now;
                return false;
            }
            if (now - _progressAt <= StallSeconds) return false;
            Finish(false, $"no progress for {StallSeconds:F0}s in {where} at update {s.Update} (map={s.World.Map}, level={s.World.Level}, story={s.World.Story}, eventFrame={s.World.EventFrame}, control={s.World.PlayerControl})");
            return true;
        }

        private void TickMovie(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            var movie = MovieView.Instance;
            if (_phase == 0)
            {
                if (movie == null || !movie.IsActive || !movie.Playback.playing || movie.Playback.ended)
                {
                    if (now - _started > MovieStartLimitSeconds)
                        Finish(false, $"no movie started within {MovieStartLimitSeconds:F0}s (map={s.World.Map}, update={s.Update})");
                    return;
                }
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

        private void TickChoice(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            switch (_phase)
            {
                case 0: // wait for field ready, then talk to NPC/object (default field confirm, or --choice-worker=W)
                    if (!FieldReady(s) || !ui.Pause.Warm)
                    {
                        if (CheckProgressStall(s, now, "choice wait field")) return;
                        return;
                    }
                    _progressAt = -1;
                    game.SetSpeed(TestBaseSpeed);
                    if (_choiceWorker >= 0)
                    {
                        if (!game.PickupTestTalk(_choiceWorker))
                        { Finish(false, $"PickupTestTalk({_choiceWorker}) refused: {game.LastError}"); return; }
                    }
                    else
                    {
                        host.TapUpdates(FieldTalkConfirm, 2);
                    }
                    _choiceTalkAt = now;
                    _phase = 1;
                    return;
                case 1: // wait for a plain waiting line and start cutscene skip on it
                    if (CutsceneSkip.HasChoice(s))
                    {
                        Finish(false, $"choice opened before any plain waiting line on map {s.World.Map}");
                        return;
                    }
                    if (!s.World.PlayerControl && CutsceneSkip.FindWaitingPlainWindow(s, 0) >= 0)
                    {
                        _progressAt = -1;
                        var start = ui.Pause.TriggerCutsceneSkipForTest(host, game);
                        if (start != CutsceneSkip.TriggerResult.Started || !ui.Pause.Skipping
                            || Math.Abs(game.Speed - CutsceneSkip.SkipSpeed) > 1e-6)
                        {
                            Finish(false, $"choice mode start failed: result={start} skipping={ui.Pause.Skipping} speed={game.Speed}");
                            return;
                        }
                        _phase = 2;
                        return;
                    }
                    if (now - _choiceTalkAt > StallSeconds)
                    {
                        Finish(false, $"no plain waiting line opened {StallSeconds:F0}s after talk on map {s.World.Map} (worker={_choiceWorker}, control={s.World.PlayerControl})");
                    }
                    return;
                case 2: // skip taps the plain line at 8× and must stop cleanly on the following choice
                    if (CheckProgressStall(s, now, "choice skip phase 2")) return;
                    if (ui.Pause.Skipping) return;
                    if (ui.Pause.LastSkipStop != CutsceneSkip.StopReason.Choice)
                    {
                        Finish(false, $"expected StopReason.Choice, got {ui.Pause.LastSkipStop} (worker={_choiceWorker}, taps={ui.Pause.SkipTaps}, map={s.World.Map})");
                        return;
                    }
                    if (ui.Pause.SkipTaps < 1)
                    {
                        Finish(false, $"choice stop occurred before any plain-line tap (taps={ui.Pause.SkipTaps})");
                        return;
                    }
                    if (Math.Abs(game.Speed - TestBaseSpeed) > 1e-6)
                    {
                        Finish(false, $"speed after Choice stop was {game.Speed}, expected {TestBaseSpeed}");
                        return;
                    }
                    _choiceVerifyAt = now;
                    _phase = 3;
                    return;
                case 3: // hold 0.35s (~10 game updates) to prove no buffered tap leaks into the choice
                    if (now - _choiceVerifyAt < 0.35) return;
                    Message? choice = null;
                    for (int i = 0; i < s.Messages.Count; i++)
                        if (CutsceneSkip.IsChoice(s.Messages[i])) { choice = s.Messages[i]; break; }
                    if (choice == null)
                    {
                        Finish(false, $"choice window closed after Choice stop (a tap leaked into it; taps={ui.Pause.SkipTaps})");
                        return;
                    }
                    if (choice.Picked != -1 || choice.Choice != choice.InitialChoice)
                    {
                        Finish(false, $"choice mutated after Choice stop: picked={choice.Picked} cursor={choice.Choice} initial={choice.InitialChoice}");
                        return;
                    }
                    string line = $"choice-stop map={s.World.Map} level={s.World.Level} worker={_choiceWorker} window={choice.Window} state={choice.State} mode=0x{choice.Mode:x2} flags=0x{choice.Flags:x4} cursor={choice.Choice} initial={choice.InitialChoice} picked={choice.Picked} taps={ui.Pause.SkipTaps} speed={game.Speed:0.##}";
                    Debug.Log($"ffx selftest cutscene-skip: {line}");
                    Finish(true, line);
                    return;
            }
        }

        private void TickSkip(GameHost host, Interop.FfxGame game, Ui ui, Snapshot s, double now)
        {
            switch (_phase)
            {
                case 0:
                    if (s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading || !ui.Pause.Warm)
                    {
                        if (s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading && ui.Pause.Warm)
                        {
                            if (_waitSceneAt < 0) _waitSceneAt = now;
                            else if (now - _waitSceneAt > StallSeconds)
                                Finish(false, $"no cutscene started within {StallSeconds:F0}s (map={s.World.Map}, level={s.World.Level})");
                        }
                        return;
                    }
                    _waitSceneAt = -1;
                    _progressAt = -1;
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
                    _progressAt = -1;
                    _phase = 2;
                    break;
                case 2:
                    if (CheckProgressStall(s, now, "skip phase 2")) return;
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
                    if (s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
                    {
                        if (_waitSceneAt < 0) _waitSceneAt = now;
                        else if (now - _waitSceneAt > StallSeconds)
                            Finish(false, $"no cutscene started within {StallSeconds:F0}s in natural mode (map={s.World.Map}, level={s.World.Level})");
                    }
                    return;
                }
                _waitSceneAt = -1;
                _progressAt = -1;
                game.SetSpeed(1.0);
                _sceneStarted = now;
                _phase = 1;
                return;
            }
            if (CheckProgressStall(s, now, "natural phase 1")) return;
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
                host.TapUpdates(Confirm, 1);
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
