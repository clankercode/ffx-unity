// FFXU (lane no-pop-in): a room's characters draw on the room's first frame, and the loading screen's model does too.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.Setup;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-popin</c> (with <c>--devsave=7</c>, <c>--language=en</c>, <c>--assume-focus</c>): enters a Besaid
    /// hut and a temple side room, and fails if any character the game has placed draws a frame later than the room's
    /// first frame. It also fails when a long load's screen comes up without its showcase model already drawn.
    /// Pictures of each entry (one per frame, at a 60 fps cap) and the screen's first frame go to <c>--popin-dir</c>
    /// (a relative path is under the run's data folder). <c>--no-hold</c> and <c>--no-showcase-spare</c> are the old
    /// behaviour, for the before clip. A walk that does not move for 5 s fails at once.
    /// </summary>
    internal sealed class PopInTest : MonoBehaviour
    {
        private const double Stuck = 5;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };
        private readonly bool[] _arrows = new bool[4];
        private string _dir = "";
        private string? _error;
        private bool _started;
        private bool _sawScreen, _screenHadModel;
        private string _screenModel = "";
        private readonly SelfTestProgress _stall = new("PopIn");
        private string _stage = "popin start", _stageWait = "the field to settle";
        private double _stageLimit = 60;
        private int _stageVersion;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-popin") || GameHost.Instance == null) return;
            var dir = GameSettings.Arg("popin-dir") ?? "popin";
            new GameObject("Pop-in check").AddComponent<PopInTest>()._dir =
                Path.GetFullPath(Path.Combine(Paths.Data, dir));
        }

        private void Stage(string stage, double limit, string waiting)
        {
            _stage = stage;
            _stageLimit = limit;
            _stageWait = waiting;
            _stageVersion++;
        }

        private IEnumerator WatchStages()
        {
            while (!_finished)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, _stage, _stageVersion, _stageLimit, _stageWait))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            StartCoroutine(WatchStages());
            Stage("popin settle", 60, "the field to settle");
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !Settled(host)) yield return null;
            if (Late()) { Finish(false, "the field never settled"); yield break; }
            Directory.CreateDirectory(_dir);
            Stage("popin play measurement", 15, "the play frame-time measurement");
            yield return Measure(host, "play", 2.5f);
            var screen = LoadingScreen.Instance;
            for (double until = Time.realtimeSinceStartupAsDouble + 6; Time.realtimeSinceStartupAsDouble < until && screen?.SpareReady.Length == 0;)
                yield return null;
            Debug.Log($"ffx popin: spare '{screen?.SpareReady}' staged in {screen?.SpareMs:F1} ms, "
                + $"memory {((screen?.SpareBytes ?? 0) / 1048576.0):F1} MB (delta {((screen?.SpareDelta ?? 0) / 1048576.0):F1} MB)");
            Stage("popin after-spare measurement", 15, "the second frame-time measurement");
            yield return Measure(host, "play-after-spare", 3f);
            // Map jumps are refused. Developer save 8 is the lodge. The classic walk mesh (the room-animation
            // check's) leaves it for the village, a hut, then a temple side room (42/84, then 146).
            Debug.Log($"ffx popin: settled in {host.View.Current?.World.Level} (map {host.View.Current?.World.Map})");
            StateView3D.Instance?.PopIns.Clear();
            Stage("popin walk hut", 90, "the walk to the hut");
            yield return WalkTo(host, "hut", level => level.Contains("/bsvr/") && !level.Contains("bsvr00") && !level.Contains("bsvr02"), Late);
            if (_error != null) { Finish(false, _error); yield break; }
            Stage("popin walk temple", 90, "the walk to the temple");
            yield return WalkTo(host, "temple", level => level.Contains("/bsyt/") && !level.Contains("bsyt00"), Late);
            if (_error != null) { Finish(false, _error); yield break; }
            // A developer save far from Besaid (not a map jump, which the game refuses): the loading screen comes up,
            // and its first frame must already show the model staged during play.
            bool screenOk = true;
            string screenWhy = "the loading screen did not come up";
            string left = host.View.Current?.World.Level ?? "";
            if (host.Game!.RequestDevSave(33))
            {
                Stage("popin loading screen", 60, "the loading screen's first frame");
                yield return Watch(host, left, "loading", Late, false);
                if (_error != null) { Finish(false, _error); yield break; }
                screenOk = _sawScreen && _screenHadModel && _screenModel.Length > 0;
                screenWhy = _sawScreen ? $"first frame model {(_screenHadModel ? "drawn" : "missing")} ('{_screenModel}')" : "the screen never came up";
            }
            else screenWhy = "developer save 33 was refused: " + host.Game.LastError;
            var world = StateView3D.Instance;
            bool rooms = world != null && world.PopIns.Count == 0;
            Finish(rooms && screenOk, $"{(rooms ? "rooms drew their characters on the first frame" : string.Join("; ", world?.PopIns ?? new List<string>()))}; {screenWhy}");
        }

        private static bool IsHut(string level) => level.Contains("/bsvr/") && !level.Contains("bsvr00") && !level.Contains("bsvr02");
        private static bool IsTemple(string level) => level.Contains("/bsyt/") && !level.Contains("bsyt00");

        private static bool Settled(GameHost host) => host.View.Current is { } s && s.World.PlayerControl && !s.World.MapChange
            && !s.World.SceneLoading && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
            && StateView3D.Instance?.MapLevel == s.World.Level;

        private IEnumerator Measure(GameHost host, string name, float seconds)
        {
            int was = Application.targetFrameRate;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            float worst = 0, sum = 0;
            int n = 0;
            for (double until = Time.realtimeSinceStartupAsDouble + seconds; Time.realtimeSinceStartupAsDouble < until;)
            {
                yield return null;
                float ms = Time.unscaledDeltaTime * 1000f;
                if (n > 3) { worst = Mathf.Max(worst, ms); sum += ms; }
                n++;
            }
            Application.targetFrameRate = was;
            float mean = n > 4 ? sum / (n - 4) : 0;
            Debug.Log($"ffx popin: frame times during {name}: mean {mean:F2} ms ({(mean > 0 ? 1000 / mean : 0):F0} fps), worst {worst:F2} ms");
        }

        /// <summary>
        /// Walks the classic map's exits until <paramref name="want"/> matches. The minimap's room data has no door
        /// out of the lodge; the room-animation check leaves it on this mesh. No movement for 5 s fails, including
        /// while a line of dialog is up (confirming does not count as progress).
        /// </summary>
        private IEnumerator WalkTo(GameHost host, string name, Func<string, bool> want, Func<bool> late)
        {
            double walkDeadline = Time.realtimeSinceStartupAsDouble + 180;
            bool WalkLate() => late() || Time.realtimeSinceStartupAsDouble > walkDeadline;
            for (int steps = 0; steps < 8 && !WalkLate(); steps++)
            {
                var s = host.View.Current;
                if (s == null) { _error = name + ": no snapshot"; yield break; }
                if (want(s.World.Level)) { Debug.Log($"ffx popin: {name} is {s.World.Level}"); yield break; }
                var targets = new List<int>();
                var toward = new List<string>();
                Candidates(host, want, name, targets, toward);
                if (targets.Count == 0) { _error = $"{name}: {s.World.Level} has no exit onward ({string.Join(", ", toward)})"; yield break; }
                string from = s.World.Level;
                string missed = "";
                for (int i = 0; i < targets.Count; i++)
                {
                    Debug.Log($"ffx popin: {name} walking {from} -> {toward[i]} (map {targets[i]})");
                    yield return WalkMesh(host, targets[i], name, WalkLate);
                    if (_error == null) break;
                    // Another door in this room may be the one the mesh can reach.
                    if (host.View.Current?.World.Level != from) break;
                    missed = _error;
                    if (_error.IndexOf("no walk", StringComparison.Ordinal) < 0 && _error.IndexOf("no open floor", StringComparison.Ordinal) < 0)
                        yield break;
                    _error = null;
                }
                if (_error != null) yield break;
                if (missed.Length > 0 && host.View.Current?.World.Level == from)
                { _error = missed; yield break; }
                bool entering = want(host.View.Current?.World.Level ?? "");
                yield return Watch(host, from, entering ? name : name + "-step", WalkLate, true);
                if (_error != null) yield break;
            }
            if (WalkLate()) _error = name + ": timed out walking";
            else if (!want(host.View.Current?.World.Level ?? "")) _error = $"{name}: did not arrive ({host.View.Current?.World.Level})";
        }

        /// <summary>Doors to try: ones <paramref name="want"/> names, else the way toward a hut or the temple.</summary>
        private static void Candidates(GameHost host, Func<string, bool> want, string name, List<int> mapsOut, List<string> whyOut)
        {
            mapsOut.Clear();
            whyOut.Clear();
            if (host.View.Current is not { } s || host.Game?.MapExits(s.World.Map) is not { } exits)
            { whyOut.Add("the exit list is not ready"); return; }
            var maps = exits.Maps;
            var levels = exits.Levels;
            for (int i = 0; i < levels.Length; i++)
                if (want(levels[i])) { mapsOut.Add(maps[i]); whyOut.Add(levels[i]); }
            if (mapsOut.Count > 0) return;
            int[] toward = name == "temple" ? new[] { 146, 84, 42, 17 } : new[] { 17 };
            for (int t = 0; t < toward.Length; t++)
            {
                if (toward[t] == s.World.Map) continue;
                for (int i = 0; i < maps.Length; i++)
                    if (maps[i] == toward[t]) { mapsOut.Add(maps[i]); whyOut.Add(levels[i]); }
            }
            if (mapsOut.Count > 0) return;
            for (int i = 0; i < levels.Length; i++)
                if (levels[i].StartsWith("/map/", StringComparison.Ordinal) && maps[i] != s.World.Map)
                { mapsOut.Add(maps[i]); whyOut.Add(levels[i]); }
            if (mapsOut.Count == 0) whyOut.Add(levels.Length == 0 ? "none" : string.Join(", ", levels));
        }

        private static Vector3? PlayerAt(GameHost host)
        {
            foreach (var actor in host.View.Actors())
                if (actor.Actor.Player) return actor.Root.Origin;
            return null;
        }

        /// <summary>Holds the arrows along the classic walk mesh until the room changes. Stops for <see cref="Watch"/>.</summary>
        private IEnumerator WalkMesh(GameHost host, int target, string name, Func<bool> late)
        {
            if (host.View.Current is not { } here || host.Game is not { } game) { _error = name + ": no snapshot"; yield break; }
            string from = here.World.Level;
            var data = MapData.Parse(game.ClassicMapGameData(from), here.World.Map);
            MapExit? found = null;
            var leads = new List<string>();
            if (data != null)
                foreach (var e in data.Exits)
                {
                    leads.Add(string.Join("/", e.Maps));
                    if (found == null && Array.IndexOf(e.Maps, target) >= 0) found = e;
                }
            if (data?.Walk == null || found is not { } exit || PlayerAt(host) is not { } at)
            {
                _error = $"{name}: {from} has no walk to map {target} (exits lead to {string.Join(", ", leads)})";
                yield break;
            }
            var way = MapRoute.Find(data.Walk, at, exit.Middle);
            if (way.Count == 0)
            {
                _error = $"{name}: no open floor from {at:F0} to the exit at {exit.Middle:F0} in {from}";
                yield break;
            }
            var through = Flat(exit.Middle - (way.Count > 1 ? way[way.Count - 2] : at));
            way.Add(exit.Middle + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40);
            Debug.Log($"ffx popin: {name} mesh {way.Count} step(s) from {at:F0} to map {target} at {exit.Middle:F0}");
            host.Capture(this, true);
            float side = 1, best = float.MaxValue;
            double moved = Time.realtimeSinceStartupAsDouble, tapped = 0, told = 0, nearer = Time.realtimeSinceStartupAsDouble;
            uint lastFrame = here.World.EventFrame;
            var last = at;
            int flips = 0;
            while (!late() && host.View.Current is { } s && s.World.Level == from && !s.World.MapChange)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || PlayerAt(host) is not { } p)
                {
                    Steer(host, Vector3.zero, side);
                    // A line that is not advancing is not progress. Confirming does not reset the clock.
                    if (s.World.EventFrame != lastFrame) { lastFrame = s.World.EventFrame; moved = now; }
                    else if (now - moved > Stuck)
                    {
                        var stood = PlayerAt(host);
                        _error = $"{name}: stuck in a scene at {(stood.HasValue ? stood.Value.ToString("F0") : "?")} in {from} (no progress for {Stuck:F0}s)";
                        break;
                    }
                    if (now - tapped > 0.6 && SelfTestInput.TapIfIdle(host, 0x1c, 2)) tapped = now;
                    yield return null;
                    continue;
                }
                if (Flat(p - last).sqrMagnitude > 1) { last = p; moved = now; }
                else if (now - moved > Stuck)
                {
                    _error = $"{name}: stuck at {p:F0} in {from} on the way to map {target} (no movement for {Stuck:F0}s)";
                    break;
                }
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                int aim = Mathf.Min(near + 1, way.Count - 1);
                while (aim < way.Count - 1 && Flat(way[aim] - p).sqrMagnitude < 36) aim++;
                var towards = Flat(way[aim] - p);
                float left = towards.magnitude + (way.Count - 1 - aim) * 1000f;
                if (left < best - 1) { best = left; flips = 0; nearer = now; }
                else if (now - nearer > 4)
                {
                    // Moving, but no nearer: the camera's left and right are the other way round here.
                    if (++flips > 2) { _error = $"{name}: no nearer than {p:F0} in {from}, step {aim} of {way.Count}"; break; }
                    side = -side; best = float.MaxValue; nearer = now;
                    Debug.Log($"ffx popin: {name} steering mirrored ({side}) at {p:F0}");
                }
                if (now - told > 3) { told = now; Debug.Log($"ffx popin: {name} at {p:F0} in {from}, step {aim} of {way.Count}"); }
                Steer(host, towards, side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            if (_error == null && late()) _error = name + ": timed out walking";
        }

        private IEnumerator Watch(GameHost host, string from, string name, Func<bool> late, bool untilControl)
        {
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            var frames = new List<Texture2D>();
            bool shotScreen = false;
            var placed = new HashSet<string>();
            var lateNames = new List<string>();
            bool noted = false;
            string arrived = "";
            double revealed = -1;
            while (!late())
            {
                var s = host.View.Current;
                var world = StateView3D.Instance;
                bool showing = s != null && world != null && world.MapLevel == s.World.Level && s.World.Level != from;
                if (showing && !noted)
                {
                    noted = true;
                    arrived = s.World.Level;
                    revealed = Time.realtimeSinceStartupAsDouble;
                    int drawn = 0;
                    foreach (var a in s!.Actors)
                    {
                        if (!GameStateView.Drawn(a) || a.Model.Length == 0) continue;
                        drawn++;
                        if (a.Kind == 2) placed.Add($"{a.Model}#{a.Slot}");
                    }
                    Debug.Log($"ffx popin: {name} room {s.World.Level} first frame, {drawn} character(s) placed ({placed.Count} NPC), hold {world!.RevealHoldMs:F0} ms");
                }
                else if (showing && revealed > 0 && Time.realtimeSinceStartupAsDouble - revealed < 0.5)
                {
                    foreach (var a in s!.Actors)
                    {
                        if (a.Kind != 2 || !GameStateView.Drawn(a) || a.Model.Length == 0) continue;
                        if (placed.Add($"{a.Model}#{a.Slot}")) lateNames.Add($"{a.Model}#{a.Slot}");
                    }
                }
                if (!shotScreen && LoadingScreen.Instance is { Shown: true } screen)
                {
                    shotScreen = true;
                    _sawScreen = true;
                    _screenHadModel = screen.ModelOnFirstFrame;
                    _screenModel = screen.ShowcaseShown;
                    yield return Shot(Path.Combine(_dir, $"{name}-loading-first.png"));
                    Debug.Log($"ffx popin: {name} loading screen first frame, model {(screen.ModelOnFirstFrame ? "drawn" : "not drawn")} '{screen.ShowcaseShown}'");
                }
                bool clip = IsHut(arrived) || IsTemple(arrived);
                if (clip && showing && frames.Count < 60)
                {
                    yield return new WaitForEndOfFrame();
                    frames.Add(ScreenCapture.CaptureScreenshotAsTexture());
                }
                else yield return null;
                bool settled = showing && revealed > 0 && Time.realtimeSinceStartupAsDouble - revealed > 0.6
                    && (!untilControl || s!.World.PlayerControl && !s.World.MapChange);
                if (settled && (!clip || frames.Count >= 60)) break;
            }
            Application.targetFrameRate = -1;
            if (late()) { _error = $"{name}: timed out entering (left {from})"; yield break; }
            string label = IsHut(arrived) ? "hut" : IsTemple(arrived) ? "temple" : name;
            if (lateNames.Count > 0)
                StateView3D.Instance?.PopIns.Add($"{label}: {string.Join(", ", lateNames)} placed after the room's first frame");
            for (int i = 0; i < frames.Count; i++)
            {
                var file = Path.Combine(_dir, $"{label}-{i:00}.png");
                File.WriteAllBytes(file, frames[i].EncodeToPNG());
                Destroy(frames[i]);
            }
            Debug.Log($"ffx popin: {label} clip {frames.Count} frame(s) at 60 fps");
        }

        private static IEnumerator Shot(string file)
        {
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(file, texture.EncodeToPNG());
            Destroy(texture);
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

        private void Finish(bool pass, string why)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log($"ffx popin: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
