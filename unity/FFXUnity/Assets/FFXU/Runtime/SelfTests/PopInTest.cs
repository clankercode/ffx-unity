// FFXU (lane no-pop-in): a room's characters draw on the room's first frame, and the loading screen's model does too.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.Setup;
using Newtonsoft.Json.Linq;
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

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-popin") || GameHost.Instance == null) return;
            var dir = GameSettings.Arg("popin-dir") ?? "popin";
            new GameObject("Pop-in check").AddComponent<PopInTest>()._dir =
                Path.GetFullPath(Path.Combine(Paths.Data, dir));
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !Settled(host)) yield return null;
            if (Late()) { Finish(false, "the field never settled"); yield break; }
            Directory.CreateDirectory(_dir);
            yield return Measure(host, "play", 2.5f);
            var screen = LoadingScreen.Instance;
            for (double until = Time.realtimeSinceStartupAsDouble + 6; Time.realtimeSinceStartupAsDouble < until && screen?.SpareReady.Length == 0;)
                yield return null;
            Debug.Log($"ffx popin: spare '{screen?.SpareReady}' staged in {screen?.SpareMs:F1} ms, "
                + $"memory {((screen?.SpareBytes ?? 0) / 1048576.0):F1} MB (delta {((screen?.SpareDelta ?? 0) / 1048576.0):F1} MB)");
            if (host.Game?.ClassicMapCatalogue("us") is not { Length: > 2 } json) { Finish(false, "no map catalogue"); yield break; }
            JObject cat;
            try { cat = JObject.Parse(json); }
            catch (Exception e) { Finish(false, "the catalogue could not be read: " + e.Message); yield break; }
            if (Find(cat, "bsvr", false) is not { } hut) { Finish(false, "no Besaid hut in the catalogue"); yield break; }
            if (Find(cat, "bsvr", true) is not { } village) { Finish(false, "no Besaid village in the catalogue"); yield break; }
            if (Find(cat, "bsyt", false) is not { } side) { Finish(false, "no temple side room in the catalogue"); yield break; }
            if (Find(cat, "bsyt", true) is not { } temple) { Finish(false, "no temple hall in the catalogue"); yield break; }
            yield return Enter(host, "hut", village, hut, Late);
            if (_error != null) { Finish(false, _error); yield break; }
            yield return Enter(host, "temple", temple, side, Late);
            if (_error != null) { Finish(false, _error); yield break; }
            // A room far from Besaid, so the loading screen comes up, and its first frame must already show the model.
            var far = Find(cat, "luca", true) ?? Find(cat, "mihn", true);
            bool screenOk = true;
            string screenWhy = "the loading screen did not come up (the jump was quicker than its delay)";
            if (far is { } dest)
            {
                yield return Jump(host, dest, Late, "loading", false);
                if (_error != null) { Finish(false, _error); yield break; }
                if (_sawScreen)
                {
                    screenOk = _screenHadModel && _screenModel.Length > 0;
                    screenWhy = $"first frame model {(_screenHadModel ? "drawn" : "missing")} ('{_screenModel}')";
                }
            }
            var world = StateView3D.Instance;
            bool rooms = world != null && world.PopIns.Count == 0;
            Finish(rooms && screenOk, $"{(rooms ? "rooms drew their characters on the first frame" : string.Join("; ", world?.PopIns ?? new List<string>()))}; {screenWhy}");
        }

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

        private readonly struct Room
        {
            public readonly int Map;
            public readonly string Level;
            public Room(int map, string level) { Map = map; Level = level; }
        }

        /// <summary>A Besaid room from the catalogue: the hall (<paramref name="hall"/>, key ending 00) or a side room.</summary>
        private static Room? Find(JObject cat, string code, bool hall)
        {
            if (cat["levels"] is not JArray levels) return null;
            Room? fallback = null;
            foreach (var level in levels)
            {
                string path = (string?)level["level"] ?? "";
                string key = (string?)level["key"] ?? "";
                if (path.IndexOf("/" + code + "/", StringComparison.Ordinal) < 0 && !key.StartsWith(code, StringComparison.Ordinal)) continue;
                if (level["events"] is not JArray events || events.Count == 0 || (int?)events[0]?["map"] is not int map) continue;
                bool isHall = key.EndsWith("00", StringComparison.Ordinal) || path.Contains(code + "00");
                var room = new Room(map, path);
                if (isHall == hall)
                {
                    // prefer the weavers' hut and the monks' chamber, the rooms the owner named
                    if (!hall && (key.Contains("05") || key.Contains("03") || path.Contains("05") || path.Contains("03"))) return room;
                    fallback ??= room;
                }
            }
            return fallback;
        }

        private IEnumerator Enter(GameHost host, string name, Room hall, Room room, Func<bool> late)
        {
            var here = host.View.Current?.World.Level ?? "";
            if (here == room.Level) yield break;
            var map = MapView.Instance;
            bool canWalk = map != null && map.Level == hall.Level && map.RoomData != null && HasExit(map, room.Map);
            if (!canWalk && here != hall.Level)
            {
                yield return Jump(host, hall, late, name + "-hall");
                if (_error != null) yield break;
            }
            map = MapView.Instance;
            for (double until = Time.realtimeSinceStartupAsDouble + 8; !late() && (map == null || !map.RoomReady || map.Level != host.View.Current?.World.Level);)
            {
                yield return null;
                map = MapView.Instance;
            }
            if (map != null && map.RoomData != null && HasExit(map, room.Map))
                yield return Walk(host, map, room.Map, name, late);
            if (_error == null && host.View.Current?.World.Level != room.Level)
                yield return Jump(host, room, late, name);
        }

        private static bool HasExit(MapView map, int target)
        {
            if (map.RoomData == null) return false;
            foreach (var e in map.RoomData.Exits)
                if (Array.IndexOf(e.Maps, target) >= 0) return true;
            return false;
        }

        private IEnumerator Jump(GameHost host, Room room, Func<bool> late, string name, bool untilControl = true)
        {
            string from = host.View.Current?.World.Level ?? "";
            if (from == room.Level) yield break;
            Debug.Log($"ffx popin: jumping to {room.Level} (map {room.Map})");
            if (!host.Game!.RequestMapJump(room.Map, 0)) { _error = $"the game refused the jump to {room.Level}: {host.Game.LastError}"; yield break; }
            yield return Watch(host, from, name, late, untilControl);
        }

        private IEnumerator Walk(GameHost host, MapView map, int target, string name, Func<bool> late)
        {
            string from = map.Level;
            MapExit? door = null;
            foreach (var e in map.RoomData!.Exits)
                if (Array.IndexOf(e.Maps, target) >= 0) { door = e; break; }
            if (door is not { } exit || map.RoomData.Walk == null) { Debug.Log($"ffx popin: {from} has no walk to map {target}; jumping"); yield break; }
            var way = MapRoute.Find(map.RoomData.Walk, map.PlayerAt, exit.Middle);
            if (way.Count == 0) { Debug.Log($"ffx popin: no open floor to map {target}; jumping"); yield break; }
            var before = way.Count > 1 ? way[way.Count - 2] : map.PlayerAt;
            var through = exit.Middle - before;
            through.y = 0;
            way.Add(exit.Middle + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40);
            Debug.Log($"ffx popin: walking to map {target} from {map.PlayerAt:F0}");
            host.Capture(this, true);
            double moved = Time.realtimeSinceStartupAsDouble;
            var last = map.PlayerAt;
            while (!late() && host.View.Current is { } s && s.World.Level == from && !s.World.MapChange)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl)
                {
                    Steer(host, Vector3.zero);
                    if (now - moved > 0.6) host.TapUpdates(0x1c, 2);
                    moved = now;
                    yield return null;
                    continue;
                }
                var p = map.PlayerAt;
                if (Flat(p - last).sqrMagnitude > 1) { last = p; moved = now; }
                else if (now - moved > Stuck)
                {
                    _error = $"stuck at {p:F0} on the way into map {target} (no movement for {Stuck:F0}s)";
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
                Steer(host, Flat(way[aim] - p));
                yield return null;
            }
            Steer(host, Vector3.zero);
            host.Capture(this, false);
            if (_error != null) yield break;
            yield return Watch(host, from, name, late, true);
        }

        private IEnumerator Watch(GameHost host, string from, string name, Func<bool> late, bool untilControl)
        {
            bool clip = name == "hut" || name == "temple";
            if (clip) { Application.targetFrameRate = 60; QualitySettings.vSyncCount = 0; }
            var frames = new List<Texture2D>();
            bool shotScreen = false;
            var placed = new HashSet<string>();
            bool noted = false;
            int lateActors = 0;
            double revealed = -1;
            while (!late())
            {
                var s = host.View.Current;
                var world = StateView3D.Instance;
                bool showing = s != null && world != null && world.MapLevel == s.World.Level && s.World.Level != from;
                if (showing && !noted)
                {
                    noted = true;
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
                        if (placed.Add($"{a.Model}#{a.Slot}")) lateActors++;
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
            if (lateActors > 0)
                StateView3D.Instance?.PopIns.Add($"{name}: {lateActors} character(s) the game placed after the room's first frame");
            for (int i = 0; i < frames.Count; i++)
            {
                var file = Path.Combine(_dir, $"{name}-{i:00}.png");
                File.WriteAllBytes(file, frames[i].EncodeToPNG());
                Destroy(frames[i]);
            }
            Debug.Log($"ffx popin: {name} clip {frames.Count} frame(s) at 60 fps");
        }

        private static IEnumerator Shot(string file)
        {
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(file, texture.EncodeToPNG());
            Destroy(texture);
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        private void Steer(GameHost host, Vector3 direction)
        {
            float ahead = 0, across = 0;
            if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
            {
                direction.Normalize();
                ahead = Vector3.Dot(direction, Flat(camera.transform.forward).normalized);
                across = Vector3.Dot(direction, Flat(camera.transform.right).normalized);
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
            Debug.Log($"ffx popin: {(pass ? "PASS" : "FAIL")} ({why})");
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
