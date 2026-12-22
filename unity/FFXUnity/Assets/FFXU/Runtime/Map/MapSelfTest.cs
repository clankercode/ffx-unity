#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>
    /// The map's player checks. <c>--map-shots=DIR</c> takes the pictures (the minimap, the opening as frames, the
    /// room map, an orbited view) and checks that the game is held while the room map is open and runs after.
    /// <c>--map-bench=FILE</c> measures what the map costs on the GPU and the main thread. Both end the player.
    /// <c>--map-jump=MAP,ENTRANCE</c> moves to another room first (decimal or 0x numbers).
    /// <c>--map-walk=MAP</c> walks the player through the room's exit to that map first (the arrow keys, steered
    /// over the walk mesh), for rooms no developer save starts in; <c>MAP/MAP/...</c> walks room after room (into a
    /// room and back out). Every check but the bench turns random encounters off first. <c>--map-layers=off</c> draws the room without
    /// its blended layers, for a before-and-after pair. <c>--map-name=TEXT</c> shows that name as the place's
    /// (a long one, to see that the caption and the title hold it).
    /// </summary>
    internal sealed class MapSelfTest : MonoBehaviour
    {
        private static readonly float[] OpeningSteps = { 0, .14f, .28f, .42f, .56f, .7f, .85f, 1 };
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };
        private readonly bool[] _arrows = new bool[4];
        private string? _shots, _bench, _chestCheck, _primerCheck, _fogCheck, _fogClip, _fogWalls, _walkError;
        private bool _started;

        /// <summary>Every <c>--map-</c> flag that installs this self-test. MapView.Awake consults this list, so a flag
        /// missing here means its check never runs: the player just waits out its deadline with no FAIL line (the
        /// B501 bug: <c>--map-fog-walls</c> was absent and six runs hung silently). MapSelfTestArgsTests pins the
        /// known checks against it; <see cref="UnknownArgError"/> refuses any <c>--map-</c> flag outside these two
        /// lists at startup.</summary>
        internal static readonly string[] CheckArgs = { "map-shots", "map-bench", "map-chest-check", "map-primer-check", "map-fog-check", "map-fog-clip", "map-fog-walls" };

        /// <summary><c>--map-</c> flags that modify a check without installing it. They still need a
        /// <see cref="CheckArgs"/> flag (or <c>--selftest-minimap-dev</c>) or nothing consumes them.</summary>
        internal static readonly string[] ModifierArgs = { "map-bench-seconds", "map-chest-index", "map-chest-worker", "map-fog-instant", "map-fog-paint", "map-fog-settings", "map-fog-tag", "map-jump", "map-layers", "map-name", "map-primer-worker", "map-settle", "map-walk" };

        /// <summary>The startup fail-fast for map flags: an unknown <c>--map-</c> flag, or a modifier with no check
        /// to attach to, returns the FAIL line to log and quit on instead of waiting out the run's deadline.
        /// <c>--minimap-*</c> overrides are the map settings', not this self-test's, and are left alone.</summary>
        internal static string? UnknownArgError(string[] args)
        {
            bool installs = Array.IndexOf(args, "--selftest-minimap-dev") >= 0;
            string firstUnknown = "";
            foreach (var arg in args)
            {
                if (!arg.StartsWith("--map-", StringComparison.Ordinal)) continue;
                var name = arg.TrimStart('-');
                int eq = name.IndexOf('=');
                if (eq >= 0) name = name[..eq];
                if (Array.IndexOf(CheckArgs, name) >= 0) { installs = true; continue; }
                if (Array.IndexOf(ModifierArgs, name) >= 0) continue;
                if (firstUnknown == "") firstUnknown = "--" + name;
            }
            if (firstUnknown != "") return $"ffx map: FAIL {firstUnknown} is not a known map self-test flag; add it to MapSelfTest.CheckArgs (it installs the check) or ModifierArgs (it modifies one), or fix the spelling";
            bool anyMap = Array.FindIndex(args, a => a.StartsWith("--map-", StringComparison.Ordinal)) >= 0;
            if (anyMap && !installs) return "ffx map: FAIL a --map- modifier without a --map-<check> flag (or --selftest-minimap-dev): MapView.Awake would never install MapSelfTest and the run would wait for its whole timeout with no FAIL line";
            return null;
        }

        private void Awake()
        {
            _shots = GameSettings.Arg("map-shots");
            _bench = GameSettings.Arg("map-bench");
            _chestCheck = GameSettings.Arg("map-chest-check");
            _primerCheck = GameSettings.Arg("map-primer-check");
            _fogCheck = GameSettings.Arg("map-fog-check");
            _fogClip = GameSettings.Arg("map-fog-clip");
            _fogWalls = GameSettings.Arg("map-fog-walls");
            MapRenderer.SkipLayers = GameSettings.Arg("map-layers") == "off";
            MapRenderer.InstantFogForChecks = GameSettings.Flag("map-fog-instant");
            MapView.FogPaintRadiusForChecks = float.TryParse(GameSettings.Arg("map-fog-paint"), NumberStyles.Float, CultureInfo.InvariantCulture, out var paint) ? paint : 0f;
        }

        private void Update()
        {
            if (_started || MapView.Instance == null || GameHost.Instance is not { Started: true }) return;
            _started = true;
            StartCoroutine(Run(MapView.Instance, GameHost.Instance));
        }

        private IEnumerator Run(MapView map, GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            // the developer save, then the room and the player's control. Lane B539: not the title's room
            // (/map/titl/titl02/ reports control while paused, before the save loads); the encounter taps below used to
            // cover that, but the bench skips them, so its --map-jump was refused, or taken and then undone by the save
            while (!Late() && (host.View.Current is not { } s || !s.World.PlayerControl || !s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                || s.World.Level.StartsWith("/map/titl/", StringComparison.Ordinal))) yield return null;
            // a random battle would end a walk and unload the room (bika02 and azit03 have them): tap F3, the encounter
            // booster, until it reads none, as the sphere-load check does; the bench and drawer replay stand still, so keep them
            if (_bench == null && GameSettings.Arg("selftest-minimap-dev") == null)
            {
                for (int tries = 0; tries < 8 && host.View.Current is { } b && b.Boosters.Encounters != 0; tries++)
                {
                    SelfTestInput.TapIfIdle(host, 0x3d, 3);
                    double until = Time.realtimeSinceStartupAsDouble + .6;
                    while (Time.realtimeSinceStartupAsDouble < until) yield return null;
                }
                if (host.View.Current is { } e && e.Boosters.Encounters != 0) { Finish(false, $"the encounter booster stayed at {e.Boosters.Encounters}"); yield break; }
            }
            if (GameSettings.Arg("map-jump") is { } jump && !Late())
            {
                var parts = jump.Split(',');
                if (parts.Length != 2 || !Number(parts[0], out int target) || !Number(parts[1], out int entrance)) { Finish(false, "--map-jump takes MAP,ENTRANCE"); yield break; }
                // lane B539: the save's room may still hold the game paused a moment after control shows (its opening):
                // ask the pre-check again while its answer is only "not yet" (checking, paused, a fade or other live
                // gate), up to 60 s; a target refusal (a bad room or entrance) fails at once
                double askUntil = Time.realtimeSinceStartupAsDouble + 60;
                string? refusal = host.Game!.MapJumpRefusal(target, entrance);
                while (JumpRefusalIsTemporary(refusal) && !Late() && Time.realtimeSinceStartupAsDouble < askUntil)
                { yield return null; refusal = host.Game.MapJumpRefusal(target, entrance); }
                if (!string.IsNullOrEmpty(refusal)) { Finish(false, $"the game refused the jump to map 0x{target:x}: {refusal}"); yield break; }
                if (!host.Game.RequestMapJump(target, entrance)) { Finish(false, $"the game refused the jump to map 0x{target:x}: {host.Game.LastError}"); yield break; }
                while (!Late() && !WarpWait.IsReady(host, target, requireControl: true)) yield return null;
            }
            if (GameSettings.Arg("map-walk") is { } walk && !Late())
            {
                // MAP or MAP/MAP/...: each leg walks through this room's exit to the next map (lane B297: into a room and
                // back out, to see the map come back in the room left to)
                foreach (string leg in walk.Split('/'))
                {
                    if (!Number(leg, out int target)) { Finish(false, "--map-walk takes map numbers (MAP or MAP/MAP/...)"); yield break; }
                    yield return Walk(map, host, target, Late);
                    if (_walkError != null) { Finish(false, _walkError); yield break; }
                    Debug.Log($"ffx map: walked to map {target}: shown {map.Showing}, level {host.View.Current?.World.Level}");
                }
            }
            map.NameForChecks = GameSettings.Arg("map-name");
            while (!Late() && !map.Showing) yield return null;
            if (Late())
            {
                // the shared gate: name the first FieldAllows input that is stuck, not just "it never showed"
                var s = host.View.Current;
                Finish(false, $"the minimap never showed: level {s?.World.Level}, map 0x{s?.World.Map:x}, control {s?.World.PlayerControl}, room ready {map.RoomReady}, shown level {StateView3D.Instance?.MapLevel}"
                    + $", menu {s?.Menus.EscMenu}, paused {s?.World.Paused}, map change {s?.World.MapChange}, scene loading {s?.World.SceneLoading}"
                    + $", main mask {s?.Menus.MainMask:x}, save screen {UI.SaveLoadView.MachineShowsScreen(s?.Menus.SaveState ?? default)}, sphere grid {s?.SphereGrid.Open}, fog enabled {map.FogOfWarEnabled}");
                yield break;
            }
            // the room's people and props load a moment after the room
            double settle = Time.realtimeSinceStartupAsDouble + (double.TryParse(GameSettings.Arg("map-settle"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : 4);
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            if (BuildFlavor.IsDev && GameSettings.Arg("selftest-minimap-dev") is { } dev) yield return CheckDrawer(map, host, dev, Late);
            else if (_bench != null) yield return Bench(map, host, _bench);
            else if (_chestCheck != null) yield return ChestCheck(map, host, _chestCheck, Late);
            else if (_primerCheck != null) yield return PrimerCheck(map, host, _primerCheck, Late);
            else if (_fogCheck != null) yield return FogCheck(map, host, _fogCheck, Late);
            else if (_fogClip != null) yield return FogClip(map, host, _fogClip, Late);
            else if (_fogWalls != null) yield return FogWalls(map, host, _fogWalls, Late);
            else yield return Shots(map, host, _shots!);
        }

        private IEnumerator CheckDrawer(MapView map, GameHost host, string dir, Func<bool> late)
        {
            var keys = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            void Press(Key key) => InputSystem.QueueStateEvent(keys, new KeyboardState(key));
            void Release() => InputSystem.QueueStateEvent(keys, new KeyboardState());
            void Point(Vector2 at, bool down) => InputSystem.QueueStateEvent(mouse,
                new MouseState { position = map.DevScreen(at) }.WithButton(MouseButton.Left, down));
            var end = new WaitForEndOfFrame();
            IEnumerator Sample(string phase)
            {
                map.Cost = default; map.Measure = true;
                for (int i = 0; i < 90; i++) yield return null;
                map.Measure = false;
                var c = map.Cost;
                Debug.Log($"map tools {phase} {c.Frames} frames: {c.Ticks * 1e6 / System.Diagnostics.Stopwatch.Frequency / c.Frames:F2} us, {c.Bytes} B total");
            }
            Press(Key.M); yield return null; Release();
            double until = Time.realtimeSinceStartupAsDouble + 5;
            while (map.State.Current != MapOpenState.Phase.Open && Time.realtimeSinceStartupAsDouble < until) yield return null;
            if (!map.HoldsPause || !map.ArrowOnPanel.HasValue) { Finish(false, "map failed to open"); yield break; }
            yield return Sample("warmup");
            yield return Sample("closed");
            var clip = new UI.Battle.Overdrive.FrameClip(Path.Combine(Paths.Data, dir), 360);
            IEnumerator Take(int n)
            {
                for (int i = 0; i < n; i++) { yield return end; clip.Frame(host.View.Current!.Update); }
            }
            Vector2 from = map.DevArrow, target = default, miss = default;
            Vector3 expected = default;
            bool moved = false, refused = false;
            var room = host.View.Current!.World.Map;
            try
            {
                yield return Take(12);
                Press(Key.Backquote); yield return Take(1); Release(); yield return Take(36);
                if (map.Drawer is not { } d || !d.Motion.HoldsGame || d.Enabled || d.Nav == null)
                { Finish(false, $"drawer failed: held {map.HoldsPause}, paused {host.Game!.IsPaused}, messages {host.View.Current!.Messages.Count}"); yield break; }
                Press(Key.Enter); yield return Take(1); Release(); yield return Take(23);
                if (!d.Enabled) { Finish(false, "switch off"); yield break; }
                float best = float.MaxValue, nearestMiss = float.MaxValue;
                for (int y = 120; y < map.DevSize.y - 100; y += 14)
                    for (int x = 130; x < map.DevSize.x - 130; x += 14)
                    {
                        var at = new Vector2(x,y);
                        float score = Mathf.Abs(Vector2.Distance(from, at) - 180);
                        if (score < best && map.DevHit(at, out var hit) && Vector3.Distance(map.PlayerAt, hit.Point) > 14 &&
                            map.DevHit(at + Vector2.one * 3, out _) && map.DevHit(at - Vector2.one * 3, out _))
                        { best = score; target = at; expected = hit.Point; }
                    }
                for (int y = 140; y < map.DevSize.y - 100; y += 18)
                    for (int x = 290; x < map.DevSize.x - 290; x += 18)
                    {
                        var at = new Vector2(x,y);
                        float score = Mathf.Abs(Vector2.Distance(target, at) - 210);
                        if (score < nearestMiss && !map.DevHit(at, out _) && !map.DevHit(at + Vector2.one * 6, out _) && !map.DevHit(at - Vector2.one * 6, out _))
                        { nearestMiss = score; miss = at; }
                    }
                if (target == default || miss == default) { Finish(false, "no test targets"); yield break; }
                Debug.Log($"map tools {room} {Screen.width}x{Screen.height}: {from} -> {target} ({expected}), miss {miss}");
                IEnumerator Drag(Vector2 a, Vector2 b)
                {
                    Point(a, false); yield return Take(12);
                    for (int i = 0; i <= 48; i++)
                    {
                        Point(Vector2.Lerp(a, b, Mathf.SmoothStep(0, 1, i / 48f)), true);
                        yield return end; clip.Frame(host.View.Current!.Update);
                    }
                    yield return Take(14);
                    Debug.Log($"map tools dragging {d.Dragging} cursor {d.Cursor}, valid {d.Valid}, triangle {d.Hit.Triangle}, point {d.Hit.Point}");
                    Point(b, false); yield return Take(18);
                }
                yield return Drag(from, target);
                moved = d.Valid && !d.Dragging && Vector3.Distance(map.PlayerAt, expected) < 2;
                if (moved) expected = map.PlayerAt;
                yield return Drag(map.DevArrow, miss);
                refused = !d.Valid && !d.Dragging && d.Pulse > 0 && map.PlayerAt == expected;
                Press(Key.Backquote); yield return Take(1); Release(); yield return Take(40);
                Debug.Log($"map tools closed {!d.Motion.Active}, map {map.State.Current}, moved {moved}, refused {refused}, clip {clip.Frames} skipped {clip.Skipped}");
                while (clip.Pending > 0 && !late()) yield return null;
                if (d.Motion.Active || !map.HoldsPause || !moved || !refused || late()) { Finish(false, "drawer sequence"); yield break; }
            }
            finally { clip.Close(); InputSystem.RemoveDevice(keys); InputSystem.RemoveDevice(mouse); }
            // Keep the measured stationary window out of the uninterrupted 60 Hz capture.
            var probe = InputSystem.AddDevice<Keyboard>();
            InputSystem.QueueStateEvent(probe, new KeyboardState(Key.Backquote));
            yield return null;
            InputSystem.QueueStateEvent(probe, new KeyboardState());
            yield return new WaitForSecondsRealtime(.5f);
            if (map.Drawer?.Motion.Current != MapOpenState.Phase.Open || !map.Drawer.Enabled)
            { InputSystem.RemoveDevice(probe); Finish(false, "reopen lost switch"); yield break; }
            yield return Sample("open");
            InputSystem.RemoveDevice(probe);
            uint update = host.View.Current!.Update;
            map.State.Close();
            while (!late() && (map.State.Active || host.View.Current!.Update < update + 5)) yield return null;
            foreach (var actor in host.View.Current!.Actors)
                if (actor.Player)
                {
                    var actual = GameStateView.FieldPoint(actor.Position);
                    Finish(!late() && host.View.Current.World.Map == room && Vector3.Distance(actual, expected) < 2,
                        $"map tools resumed: actual {actual}, expected {expected}");
                    yield break;
                }
            Finish(false, "no resumed player");
        }

        private static bool Number(string text, out int value) => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(text.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
            : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        // ---- walking to another room ---------------------------------------------------------------------------------

        /// <summary>
        /// Walks the player through the exit that leads to <paramref name="target"/>: a way over the walk mesh, the
        /// arrow keys held towards the point two steps ahead (the game moves the player relative to its camera).
        /// </summary>
        private IEnumerator Walk(MapView map, GameHost host, int target, Func<bool> late)
        {
            while (!late() && !map.Showing) yield return null;
            var data = map.RoomData;
            string from = map.Level;
            MapExit? found = null;
            if (data != null)
                foreach (var e in data.Exits)
                    if (Array.IndexOf(e.Maps, target) >= 0) { found = e; break; }
            if (data?.Walk == null || found is not { } door)
            {
                var leads = new List<string>();
                if (data != null)
                    foreach (var e in data.Exits) leads.Add(string.Join("/", e.Maps));
                _walkError = $"{from} has no exit to map {target} (its exits lead to {string.Join(", ", leads)})";
                yield break;
            }
            var way = MapRoute.Find(data.Walk, map.PlayerAt, door.Middle);
            if (way.Count == 0) { _walkError = $"no open floor joins the player to the exit to map {target}"; yield break; }
            // the trigger is a line to cross: keep going past it
            var before = way.Count > 1 ? way[way.Count - 2] : map.PlayerAt;
            var through = door.Middle - before;
            through.y = 0;
            way.Add(door.Middle + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40);
            Debug.Log($"ffx map: walking {way.Count} step(s) from {map.PlayerAt:F0} to the exit to map {target} at {door.Middle:F0}");
            host.Capture(this, true);
            float side = 1, best = float.MaxValue, dodge = 0;
            double start = Time.realtimeSinceStartupAsDouble, progressed = start, tapped = 0, moved = start, dodgeUntil = 0, told = 0;
            var last = map.PlayerAt;
            int flips = 0, dodges = 0;
            long firstUpdate = host.View.Current?.Update ?? 0;
            while (!late() && host.View.Current is { } s && s.World.Level == from && !s.World.MapChange)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl)
                {
                    // someone speaks on the way: let go, and confirm until control comes back
                    Steer(host, Vector3.zero, side);
                    if (now - tapped > .6) { host.TapUpdates(0x1c, 2); tapped = now; }
                    progressed = moved = now;
                    yield return null;
                    continue;
                }
                var p = map.PlayerAt;
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                // towards the first point of the way that is a few steps ahead of the player
                int aim = Mathf.Min(near + 1, way.Count - 1);
                while (aim < way.Count - 1 && Flat(way[aim] - p).sqrMagnitude < 36) aim++;
                var towards = Flat(way[aim] - p);
                float left = towards.magnitude + (way.Count - 1 - aim) * 1000f;
                if (left < best - 1) { best = left; progressed = now; flips = 0; }
                if (Flat(p - last).sqrMagnitude > 1) { last = p; moved = now; }
                if (now >= dodgeUntil && now - moved > .7)
                {
                    // held up by a person or a prop the walk mesh does not know: step round it, one side then the other, further each time
                    dodges++;
                    dodge = (dodges % 2 == 1 ? 1 : -1) * Mathf.Min(55 + 10 * (dodges / 2), 110);
                    dodgeUntil = now + .5 + .15 * (dodges / 2);
                    moved = now;
                    Debug.Log($"ffx map: held at {p:F0} on the way to step {aim} of {way.Count} {way[aim]:F0}; stepping round ({dodge:F0} deg)");
                }
                else if (now - progressed > 9)
                {
                    // no nearer for nine seconds: the keys' left and right are the other way round here
                    if (++flips > 2) { _walkError = $"the player is stuck at {p:F0}, step {aim} of {way.Count}"; break; }
                    side = -side; best = float.MaxValue; progressed = now;
                    Debug.Log($"ffx map: no nearer at {p:F0}; steering mirrored ({side})");
                }
                if (now - told > 2) { told = now; Debug.Log($"ffx map: at {p:F0}, step {aim} of {way.Count}, {towards.magnitude:F0} to it"); }
                Steer(host, now < dodgeUntil ? Quaternion.Euler(0, dodge, 0) * towards : towards, side);
                yield return null;
            }
            Debug.Log($"ffx map: the walk took {(host.View.Current?.Update ?? 0) - firstUpdate} game update(s), {Time.realtimeSinceStartupAsDouble - start:F1} s, {dodges} step(s) round something");
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            if (_walkError != null) yield break;
            // the room may start a battle on the way in (Home's rooms do while it is attacked): supercharge (F2) and
            // auto-battle (F4) win it, then confirm through its end until the field is back with the player's control
            double nudged = 0;
            while (!late() && (host.View.Current is not { } s || s.World.Level == from || !s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                || !s.World.PlayerControl || s.World.MapChange))
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.View.Current is { } b && now - nudged > .6 && (b.World.Battle || !b.World.PlayerControl))
                {
                    nudged = now;
                    if (b.World.Battle && !b.Boosters.Powerup) host.TapUpdates(0x3c, 3);
                    else if (b.World.Battle && !b.Boosters.AutoBattle) host.TapUpdates(0x3e, 3);
                    else host.TapUpdates(0x1c, 2);
                }
                yield return null;
            }
            if (late()) _walkError = $"the walk from {from} to map {target} did not arrive (level {host.View.Current?.World.Level}, control {host.View.Current?.World.PlayerControl})";
            else Debug.Log($"ffx map: walked from {from} to {host.View.Current!.World.Level} (map 0x{host.View.Current.World.Map:x})");
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        /// <summary>Holds the arrow keys for a direction on the ground, as the game's camera sees it (zero: lets go).</summary>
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

        // ---- pictures ----------------------------------------------------------------------------------------------

        private IEnumerator Shots(MapView map, GameHost host, string dir)
        {
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            yield return Shot(dir, "minimap");
            string minimap = map.Summary;
            long before = host.View.Current!.Update;
            for (int i = 0; i < OpeningSteps.Length; i++)
            {
                map.ForcedProgress = OpeningSteps[i];
                for (int k = 0; k < 3; k++) yield return null;
                yield return Shot(dir, $"open-{i}");
            }
            // open: the game must hold
            for (float t = 0; t < .8f; t += Time.unscaledDeltaTime) yield return null;
            long held = host.View.Current!.Update;
            bool paused = host.Game!.IsPaused, claimed = map.HoldsPause;
            for (float t = 0; t < 1.2f; t += Time.unscaledDeltaTime) yield return null;
            long still = host.View.Current!.Update;
            yield return Shot(dir, "room");
            map.Orbit(140, 36, .55f);
            for (int k = 0; k < 4; k++) yield return null;
            yield return Shot(dir, "room-orbit");
            map.Orbit(-50, 74, 1);
            for (int k = 0; k < 4; k++) yield return null;
            yield return Shot(dir, "room-above");
            // the player slid under the compass, as a right-drag can: the tag keeps off it, and no marker shows through it
            float scale = Screen.height / 720f;
            map.Orbit(-50, 74, .16f); // as near as it goes: the slide is kept within the room, and only then reaches the panel's corner
            for (int k = 0; k < 4; k++) yield return null;
            for (int round = 0; round < 6; round++)
            {
                if (map.ArrowOnPanel is not { } arrow) break;
                var off = map.CompassOnPanel(scale) + new Vector2(0, 14 * scale) - arrow;
                if (off.magnitude < 2) break;
                map.Slide(-off);
                for (int k = 0; k < 4; k++) yield return null;
            }
            Debug.Log($"ffx map: the arrow slid to {map.ArrowOnPanel?.ToString("F0") ?? "nowhere"} for the compass at {map.CompassOnPanel(scale):F0}, its tag on side {map.TagSideForChecks}");
            yield return Shot(dir, "room-compass");
            // closed: the game must run again
            map.ForcedProgress = null;
            map.State.Close();
            // the closing takes a third of a second of the map's own clock, which a slow software renderer stretches:
            // count frames, not seconds (it must be shut within 120 frames), then give the game time to move
            int frames = 0;
            while (map.State.Active && frames++ < 120) yield return null;
            bool shut = !map.State.Active;
            double until = Time.realtimeSinceStartupAsDouble + 6;
            while (host.View.Current!.Update <= still && Time.realtimeSinceStartupAsDouble < until) yield return null;
            for (int k = 0; k < 3; k++) yield return null;
            long after = host.View.Current!.Update;
            bool ok = paused && claimed && still == held && after > still && !host.Game.IsPaused && shut;
            Finish(ok, $"{minimap}; opened at update {before}, turned {map.Turned:F0} deg; held {held} -> {still} (parked {paused}, the map's own pause {claimed}); "
                + $"shut {shut} after {frames} frame(s) and ran on to {after} (parked {host.Game.IsPaused})");
        }

        /// <summary>
        /// Lane B58 (map-chests): <c>--map-chest-check=DIR [--map-chest-worker=16]</c>. Captures the minimap and room
        /// map before opening a chest, opens it, captures both after, quick-saves and reloads, and captures both again,
        /// verifying the chest transitions from closed (<c>MarkerKind.Chest</c>) to opened (<c>MarkerKind.OpenedChest</c>)
        /// and stays opened after reload.
        /// </summary>
        private IEnumerator ChestCheck(MapView map, GameHost host, string dir, Func<bool> late)
        {
            if (!Path.IsPathRooted(dir)) dir = Path.Combine(Paths.Data, dir);
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            int worker = GameSettings.Int("map-chest-worker", 16);
            var game = host.Game!;
            var ui = UI.Ui.Instance;
            if (ui == null) { Finish(false, "no UI host for chest check"); yield break; }

            void LogChests(string stage)
            {
                var actors = host.View.Actors();
                var sb = new StringBuilder($"ffx map chest ({stage}): player={map.PlayerAt:F1}, summary=[{map.Summary}]");
                for (int i = 0; i < actors.Count; i++)
                {
                    var a = actors[i].Actor;
                    if (a.Kind != 5 || a.Model != "f002" && a.Model != "f170") continue;
                    var kind = MapMarkers.Classify(a.Kind, a.Model, a.Player, a.Motion);
                    float dist = Vector3.Distance(map.PlayerAt, actors[i].Root.Origin);
                    sb.Append($" | slot={a.Slot} model={a.Model} motion=0x{a.Motion:x8} kind={kind} hidden=0x{a.Hidden:x} dist={dist:F1} pos={actors[i].Root.Origin:F1}");
                }
                Debug.Log(sb.ToString());
            }

            (int Closed, int Opened) CountLiveChests()
            {
                int closed = 0, opened = 0;
                var actors = host.View.Actors();
                for (int i = 0; i < actors.Count; i++)
                {
                    var a = actors[i].Actor;
                    if (!MapMarkers.Present(a)) continue;
                    var kind = MapMarkers.Classify(a.Kind, a.Model, a.Player, a.Motion);
                    if (kind == MarkerKind.Chest) closed++;
                    else if (kind == MarkerKind.OpenedChest) opened++;
                }
                return (closed, opened);
            }

            Vector3? FindChestPos(int index)
            {
                var actors = host.View.Actors();
                int seen = 0;
                for (int i = 0; i < actors.Count; i++)
                {
                    var a = actors[i].Actor;
                    if (a.Kind != 5 || a.Model != "f002" && a.Model != "f170" || !MapMarkers.Present(a)) continue;
                    if (seen++ == index) return actors[i].Root.Origin;
                }
                return null;
            }

            // Walk near the target chest (slot 12 = index 1 on Besaid beach for worker 16) so it is inside the minimap circle.
            int chestIndex = GameSettings.Int("map-chest-index", 1);
            if (FindChestPos(chestIndex) is { } targetPos) yield return WalkNear(map, host, late, targetPos, 55f);

            LogChests("before");
            var before = CountLiveChests();
            if (before.Closed < 1) { Finish(false, $"no closed chest before opening (closed={before.Closed}, opened={before.Opened})"); yield break; }
            yield return CapturePair(map, dir, "before");

            // Open the chest through its talk trigger (same path as PickupSelfTest).
            if (!game.PickupTestTalk(worker)) { Finish(false, $"talk request to worker {worker} refused: {game.LastError}"); yield break; }
            double startedOpen = Time.realtimeSinceStartupAsDouble, lastProgress = startedOpen;
            uint lastUpdate = host.View.Current?.Update ?? 0, pressedAt = 0;
            bool sawOpenMotion = false;
            while (!late())
            {
                var s = host.View.Current;
                double now = Time.realtimeSinceStartupAsDouble;
                if (s != null && s.Update != lastUpdate) { lastUpdate = s.Update; lastProgress = now; }
                else if (now - lastProgress > 5) { Finish(false, $"stalled opening worker {worker} at update {lastUpdate}"); yield break; }
                if (s != null)
                {
                    // Press confirm if a classic reward window is shown.
                    for (int i = 0; i < s.Messages.Count; i++)
                        if (s.Messages[i].State == 2 && (pressedAt == 0 || s.Update >= pressedAt + 10))
                        {
                            pressedAt = s.Update;
                            host.TapUpdates(0x2e, 2);
                            break;
                        }
                    var nowCounts = CountLiveChests();
                    if (nowCounts.Opened > before.Opened) sawOpenMotion = true;
                    bool free = s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && s.Menus.MainMask == 0;
                    if (sawOpenMotion && free && s.Messages.Count == 0 && now - startedOpen > 2.2) break;
                }
                if (now - startedOpen > 15) { Finish(false, $"timed out waiting for worker {worker} to open (sawOpenMotion={sawOpenMotion})"); yield break; }
                yield return null;
            }
            if (late()) { Finish(false, "timed out after opening chest"); yield break; }
            // Wait for the opening animation to settle onto the open stand (0x50021002) and map to show.
            double afterSettle = Time.realtimeSinceStartupAsDouble + 1.8;
            while (Time.realtimeSinceStartupAsDouble < afterSettle) yield return null;
            while (!late() && !map.Showing) yield return null;
            if (late()) { Finish(false, "timed out waiting for map to show after opening chest"); yield break; }

            LogChests("after");
            var after = CountLiveChests();
            if (after.Opened != before.Opened + 1 || after.Closed != before.Closed - 1)
            {
                Finish(false, $"after open expected closed={before.Closed - 1} opened={before.Opened + 1}, got closed={after.Closed} opened={after.Opened}");
                yield break;
            }
            yield return CapturePair(map, dir, "after");

            // Quick-save in the isolated run directory, then reload it and confirm the chest stays opened.
            double waitSave = Time.realtimeSinceStartupAsDouble;
            while (!late() && (game.SaveAvailability != 1 || ui.SaveBusy))
            {
                if (Time.realtimeSinceStartupAsDouble - waitSave > 5) { Finish(false, $"save not available (avail={game.SaveAvailability}, busy={ui.SaveBusy})"); yield break; }
                yield return null;
            }
            if (late()) { Finish(false, "timed out waiting for save availability"); yield break; }
            ui.SaveHere(game);
            if (!ui.SaveBusy) { Finish(false, $"quick save did not start: {game.LastError}"); yield break; }
            double savingSince = Time.realtimeSinceStartupAsDouble;
            while (!late() && ui.SaveBusy)
            {
                if (Time.realtimeSinceStartupAsDouble - savingSince > 15) { Finish(false, "quick save timed out"); yield break; }
                yield return null;
            }
            if (late()) { Finish(false, "timed out during quick save"); yield break; }
            var entry = ui.SaveLibrary.Read().Find(e => !e.Stock);
            if (entry == null || !ui.LoadSave(entry)) { Finish(false, "quick save not listed or load refused"); yield break; }
            double loadSince = Time.realtimeSinceStartupAsDouble;
            // Wait for reload to settle back into field control with the map showing.
            bool leftControl = false;
            while (!late())
            {
                var s = host.View.Current;
                double now = Time.realtimeSinceStartupAsDouble;
                bool free = s != null && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && !s.World.MapChange && !ui.SaveBusy;
                if (!free) leftControl = true;
                if (free && map.Showing && (leftControl || now - loadSince > 3.0)) break;
                if (now - loadSince > 30) { Finish(false, $"reload timed out (free={free}, showing={map.Showing}, busy={ui.SaveBusy})"); yield break; }
                yield return null;
            }
            if (late()) { Finish(false, "timed out waiting for save reload"); yield break; }
            double reloadSettle = Time.realtimeSinceStartupAsDouble + 4.0;
            while (Time.realtimeSinceStartupAsDouble < reloadSettle) yield return null;
            if (FindChestPos(chestIndex) is { } reloadTarget) yield return WalkNear(map, host, late, reloadTarget, 55f);

            LogChests("reload");
            var reloaded = CountLiveChests();
            if (reloaded.Opened != after.Opened || reloaded.Closed != after.Closed)
            {
                Finish(false, $"after reload expected closed={after.Closed} opened={after.Opened}, got closed={reloaded.Closed} opened={reloaded.Opened}");
                yield break;
            }
            yield return CapturePair(map, dir, "reload");
            Finish(true, $"before closed={before.Closed} opened={before.Opened}; after closed={after.Closed} opened={after.Opened}; reload closed={reloaded.Closed} opened={reloaded.Opened}; pictures in {dir}");
        }

        /// <summary>The minimap, then the room map, as two pictures in <paramref name="dir"/> (lanes B58, B297).</summary>
        private static IEnumerator CapturePair(MapView map, string dir, string prefix)
        {
            map.ForcedProgress = null;
            if (map.State.Active) map.State.Close();
            int wait = 0;
            while (map.State.Active && wait++ < 120) yield return null;
            for (int k = 0; k < 5; k++) yield return null;
            yield return Shot(dir, prefix + "-minimap");
            map.ForcedProgress = 1f;
            for (int k = 0; k < 6; k++) yield return null;
            yield return Shot(dir, prefix + "-room");
            map.ForcedProgress = null;
            map.State.Close();
            wait = 0;
            while (map.State.Active && wait++ < 120) yield return null;
            for (int k = 0; k < 4; k++) yield return null;
        }

        /// <summary>Steers the leader over the walk mesh until within <paramref name="stopDist"/> of the target.</summary>
        private IEnumerator WalkNear(MapView map, GameHost host, Func<bool> late, Vector3 target, float stopDist)
        {
            if (Flat(target - map.PlayerAt).magnitude <= stopDist) yield break;
            var walkMesh = map.RoomData?.Walk;
            if (walkMesh == null) yield break;
            var way = MapRoute.Find(walkMesh, map.PlayerAt, target);
            if (way.Count == 0) yield break;
            host.Capture(this, true);
            float side = 1, best = float.MaxValue, dodge = 0;
            double start = Time.realtimeSinceStartupAsDouble, progressed = start, moved = start, dodgeUntil = 0;
            var last = map.PlayerAt;
            int flips = 0, dodges = 0;
            while (!late() && Flat(target - map.PlayerAt).magnitude > stopDist)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                var s = host.View.Current;
                if (s == null || !s.World.PlayerControl) { Steer(host, Vector3.zero, side); progressed = moved = now; yield return null; continue; }
                var p = map.PlayerAt;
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
                if (left < best - 1) { best = left; progressed = now; flips = 0; }
                if (Flat(p - last).sqrMagnitude > 1) { last = p; moved = now; }
                if (now >= dodgeUntil && now - moved > .7)
                {
                    dodges++;
                    dodge = (dodges % 2 == 1 ? 1 : -1) * Mathf.Min(55 + 10 * (dodges / 2), 110);
                    dodgeUntil = now + .5 + .15 * (dodges / 2);
                    moved = now;
                }
                else if (now - progressed > 5)
                {
                    if (++flips > 2) { Debug.LogWarning($"ffx map: WalkNear stopped stuck at {p:F1} (dist {Flat(target - p).magnitude:F1} to {target:F1})"); break; }
                    side = -side; best = float.MaxValue; progressed = now;
                }
                Steer(host, now < dodgeUntil ? Quaternion.Euler(0, dodge, 0) * towards : towards, side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            for (int k = 0; k < 8; k++) yield return null;
        }

        /// <summary>
        /// Lane B297 (minimap-fixes): <c>--map-primer-check=DIR [--map-primer-worker=14]</c> on a developer save in a
        /// primer's room (devsave 64, bika02). Walks to the untaken primer, captures the minimap and room map, takes the
        /// primer through its talk trigger, captures both again, quick-saves and reloads, and captures both a third time.
        /// Passes when the primer is marked before, and left out after taking it and after the reload: the game hides
        /// a taken primer with the event hide bit, from its own primer flag on every room load.
        /// </summary>
        private IEnumerator PrimerCheck(MapView map, GameHost host, string dir, Func<bool> late)
        {
            if (!Path.IsPathRooted(dir)) dir = Path.Combine(Paths.Data, dir);
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            int worker = GameSettings.Int("map-primer-worker", 14);
            var game = host.Game!;
            var ui = UI.Ui.Instance;
            if (ui == null) { Finish(false, "no UI host for primer check"); yield break; }

            int CountPrimers(string stage)
            {
                var actors = host.View.Actors();
                var sb = new StringBuilder($"ffx map primer ({stage}): player={map.PlayerAt:F1}, summary=[{map.Summary}]");
                int marked = 0;
                for (int i = 0; i < actors.Count; i++)
                {
                    var a = actors[i].Actor;
                    if (a.Kind != 5 || a.Model != MapMarkers.PrimerModel) continue;
                    var kind = MapMarkers.Classify(a.Kind, a.Model, a.Player, a.Motion);
                    bool present = MapMarkers.Present(a);
                    if (present && kind == MarkerKind.Primer) marked++;
                    sb.Append($" | slot={a.Slot} motion=0x{a.Motion:x8} kind={kind} hidden=0x{a.Hidden:x} present={present} pos={actors[i].Root.Origin:F1}");
                }
                Debug.Log(sb.Append($" => marked={marked}").ToString());
                return marked;
            }

            Vector3? FirstPrimer()
            {
                var actors = host.View.Actors();
                for (int i = 0; i < actors.Count; i++)
                {
                    var a = actors[i].Actor;
                    if (MapMarkers.Present(a) && MapMarkers.Classify(a.Kind, a.Model, a.Player, a.Motion) == MarkerKind.Primer) return actors[i].Root.Origin;
                }
                return null;
            }

            if (FirstPrimer() is { } at) yield return WalkNear(map, host, late, at, 40f);
            int before = CountPrimers("before");
            if (before < 1) { Finish(false, "no untaken primer marked before taking it"); yield break; }
            yield return CapturePair(map, dir, "before");

            if (!game.PickupTestTalk(worker)) { Finish(false, $"talk request to worker {worker} refused: {game.LastError}"); yield break; }
            double started = Time.realtimeSinceStartupAsDouble, lastProgress = started;
            uint lastUpdate = host.View.Current?.Update ?? 0, pressedAt = 0;
            bool left = false, taken = false;
            while (!late())
            {
                var s = host.View.Current;
                double now = Time.realtimeSinceStartupAsDouble;
                if (s != null && s.Update != lastUpdate) { lastUpdate = s.Update; lastProgress = now; }
                else if (now - lastProgress > 5) { Finish(false, $"stalled taking primer worker {worker} at update {lastUpdate}"); yield break; }
                if (s != null)
                {
                    for (int i = 0; i < s.Messages.Count; i++)
                        if (s.Messages[i].State == 2 && (pressedAt == 0 || s.Update >= pressedAt + 10))
                        {
                            pressedAt = s.Update;
                            host.TapUpdates(0x2e, 2);
                            break;
                        }
                    bool free = s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && s.Menus.MainMask == 0;
                    if (!free) left = true;
                    if (CountPrimersQuiet() < before) taken = true;
                    if (taken && left && free && s.Messages.Count == 0) break;
                }
                if (now - started > 20) { Finish(false, $"timed out taking primer worker {worker} (taken={taken}, left control={left})"); yield break; }
                yield return null;
            }
            if (late()) { Finish(false, "timed out after taking the primer"); yield break; }
            double settle = Time.realtimeSinceStartupAsDouble + 1.5;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            while (!late() && !map.Showing) yield return null;
            if (late()) { Finish(false, "the minimap did not come back after the primer"); yield break; }
            int after = CountPrimers("after");
            if (after != before - 1) { Finish(false, $"after taking it expected {before - 1} primer(s) marked, got {after}"); yield break; }
            yield return CapturePair(map, dir, "after");

            double waitSave = Time.realtimeSinceStartupAsDouble;
            while (!late() && (game.SaveAvailability != 1 || ui.SaveBusy))
            {
                if (Time.realtimeSinceStartupAsDouble - waitSave > 5) { Finish(false, $"save not available (avail={game.SaveAvailability}, busy={ui.SaveBusy})"); yield break; }
                yield return null;
            }
            ui.SaveHere(game);
            if (!ui.SaveBusy) { Finish(false, $"quick save did not start: {game.LastError}"); yield break; }
            double savingSince = Time.realtimeSinceStartupAsDouble;
            while (!late() && ui.SaveBusy)
            {
                if (Time.realtimeSinceStartupAsDouble - savingSince > 15) { Finish(false, "quick save timed out"); yield break; }
                yield return null;
            }
            var entry = ui.SaveLibrary.Read().Find(e => !e.Stock);
            if (entry == null || !ui.LoadSave(entry)) { Finish(false, "quick save not listed or load refused"); yield break; }
            double loadSince = Time.realtimeSinceStartupAsDouble;
            bool leftControl = false;
            while (!late())
            {
                var s = host.View.Current;
                double now = Time.realtimeSinceStartupAsDouble;
                bool free = s != null && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && !s.World.MapChange && !ui.SaveBusy;
                if (!free) leftControl = true;
                if (free && map.Showing && (leftControl || now - loadSince > 3.0)) break;
                if (now - loadSince > 30) { Finish(false, $"reload timed out (free={free}, showing={map.Showing})"); yield break; }
                yield return null;
            }
            if (late()) { Finish(false, "timed out waiting for the reload"); yield break; }
            double reloadSettle = Time.realtimeSinceStartupAsDouble + 4.0;
            while (Time.realtimeSinceStartupAsDouble < reloadSettle) yield return null;
            int reloaded = CountPrimers("reload");
            if (reloaded != after) { Finish(false, $"after the reload expected {after} primer(s) marked, got {reloaded}"); yield break; }
            yield return CapturePair(map, dir, "reload");
            Finish(true, $"primers marked before={before} after={after} reload={reloaded}; pictures in {dir}");

            int CountPrimersQuiet()
            {
                int n = 0;
                var actors = host.View.Actors();
                for (int i = 0; i < actors.Count; i++)
                {
                    var a = actors[i].Actor;
                    if (MapMarkers.Present(a) && MapMarkers.Classify(a.Kind, a.Model, a.Player, a.Motion) == MarkerKind.Primer) n++;
                }
                return n;
            }
        }

        /// <summary>
        /// Lane B371 (map-fog): <c>--map-fog-check=DIR</c> in a fogged room (e.g. devsave 109 <c>sins02</c>, or
        /// <c>--map-jump=0x102,0</c> for <c>omeg00</c>). Captures minimap, room map and Esc-menu map before and after
        /// walking in both Remastered and Classic looks; verifies fog bits keep filling while the minimap is hidden;
        /// verifies the Fog of war toggle off shows all; saves and reloads and verifies revealed fog survives.
        /// </summary>
        private IEnumerator FogCheck(MapView map, GameHost host, string dir, Func<bool> late)
        {
            if (!Path.IsPathRooted(dir)) dir = Path.Combine(Paths.Data, dir);
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            var game = host.Game!;
            var ui = UI.Ui.Instance;
            if (ui == null) { Finish(false, "no UI host for fog check"); yield break; }

            map.PollFog(game);
            Debug.Log($"ffx map fog (start): level={map.Level} player={map.PlayerAt:F1} {map.FogSummary}");
            if (!map.FogRoomActive) { Finish(false, $"expected fog active in {map.Level}, got {map.FogSummary}"); yield break; }
            if (!map.FogMaskingNow) { Finish(false, $"expected fog masking enabled in {map.Level}, got {map.FogSummary}"); yield break; }
            int beforeBits = map.FogRevealedBits;
            if (beforeBits <= 0) { Finish(false, $"expected >0 revealed bits around player at start, got {beforeBits}"); yield break; }

            IEnumerator CaptureTriple(string prefix, bool classic)
            {
                Looks.LiveLook.Set(classic, "fog-check");
                map.PollFog(game);
                double animWait = Time.realtimeSinceStartupAsDouble + 1.5;
                while (map.FogAnimating && Time.realtimeSinceStartupAsDouble < animWait) yield return null;
                for (int k = 0; k < 6; k++) yield return null;
                yield return CapturePair(map, dir, prefix);
                ui.Pause.Open(host, game, false);
                for (int k = 0; k < 10; k++) yield return null;
                yield return Shot(dir, prefix + "-esc");
                ui.Pause.Resume();
                for (int k = 0; k < 6; k++) yield return null;
                while (!late() && !map.Showing) yield return null;
            }

            Vector3? PickWalkGoal(Vector3 origin, float minDist, float maxDist)
            {
                var walk = map.RoomData?.Walk;
                if (walk == null || walk.Vertices.Length < 3) return null;
                Vector3? best = null;
                float bestScore = -1f;
                int vertexCount = walk.Vertices.Length / 3;
                int stride = Math.Max(1, vertexCount / 300);
                for (int i = 0; i < vertexCount; i += stride)
                {
                    int b = i * 3;
                    var v = MapData.World(walk.Vertices[b], walk.Vertices[b + 1], walk.Vertices[b + 2]);
                    float d = Flat(v - origin).magnitude;
                    if (d < minDist || d > maxDist) continue;
                    var path = MapRoute.Find(walk, origin, v);
                    if (path.Count < 2) continue;
                    float score = d + (map.IsFogRevealed(v) ? 0f : 10000f);
                    if (score > bestScore) { bestScore = score; best = v; }
                }
                return best;
            }

            yield return CaptureTriple("before-remastered", false);
            yield return CaptureTriple("before-classic", true);
            Looks.LiveLook.Set(false, "fog-check");
            map.PollFog(game);
            for (int k = 0; k < 4; k++) yield return null;

            // 1. Walk with minimap visible and confirm more fog cells are revealed.
            var startPos = map.PlayerAt;
            var goal1 = PickWalkGoal(startPos, 150f, 340f) ?? PickWalkGoal(startPos, 90f, 500f);
            if (goal1 == null) { Finish(false, $"could not find a reachable walk goal from {startPos:F1}"); yield break; }
            Debug.Log($"ffx map fog (walk1): from {startPos:F1} toward {goal1.Value:F1}");
            yield return WalkNear(map, host, late, goal1.Value, 32f);
            for (int k = 0; k < 6; k++) yield return null;
            map.PollFog(game);
            int afterWalkBits = map.FogRevealedBits;
            Debug.Log($"ffx map fog (after walk1): player={map.PlayerAt:F1} {map.FogSummary}");
            if (afterWalkBits <= beforeBits) { Finish(false, $"walking did not reveal new fog cells: before={beforeBits} after={afterWalkBits}"); yield break; }

            // 2. Hide FFXU's minimap and walk further: the game's Guide_RevealFog must keep filling the bits.
            bool savedMinimapEnabled = UserSettings.Current.Minimap.Enabled;
            UserSettings.Current.Minimap.Enabled = false;
            double hideWait = Time.realtimeSinceStartupAsDouble + 1.0;
            while (MapView.MinimapShown && Time.realtimeSinceStartupAsDouble < hideWait) yield return null;
            if (MapView.MinimapShown) { UserSettings.Current.Minimap.Enabled = savedMinimapEnabled; Finish(false, "minimap stayed shown after disabling"); yield break; }
            var pos2 = map.PlayerAt;
            var goal2 = PickWalkGoal(pos2, 130f, 320f) ?? PickWalkGoal(pos2, 80f, 450f);
            if (goal2 == null) { UserSettings.Current.Minimap.Enabled = savedMinimapEnabled; Finish(false, $"could not find second walk goal from {pos2:F1}"); yield break; }
            Debug.Log($"ffx map fog (walk2 hidden minimap): from {pos2:F1} toward {goal2.Value:F1}");
            yield return WalkNear(map, host, late, goal2.Value, 32f);
            for (int k = 0; k < 6; k++) yield return null;
            UserSettings.Current.Minimap.Enabled = savedMinimapEnabled;
            while (!late() && !map.Showing) yield return null;
            map.PollFog(game);
            int afterHiddenBits = map.FogRevealedBits;
            Debug.Log($"ffx map fog (after hidden walk2): player={map.PlayerAt:F1} {map.FogSummary}");
            if (afterHiddenBits <= afterWalkBits) { Finish(false, $"walking with hidden minimap did not reveal new fog cells: walk1={afterWalkBits} hiddenWalk2={afterHiddenBits}"); yield break; }

            // 3. After-walk captures in both looks.
            yield return CaptureTriple("after-remastered", false);
            yield return CaptureTriple("after-classic", true);
            Looks.LiveLook.Set(false, "fog-check");
            map.PollFog(game);
            for (int k = 0; k < 4; k++) yield return null;

            // 4. Toggle Fog of war OFF -> verify pass is skipped and whole room shows, then restore ON.
            UserSettings.Current.Minimap.FogOfWar = false;
            map.NotifyFogSettingChanged();
            for (int k = 0; k < 6; k++) yield return null;
            bool passWhenOff = map.FogPassActive;
            map.ForcedProgress = 1f;
            for (int k = 0; k < 6; k++) yield return null;
            yield return Shot(dir, "toggle-off-remastered-room");
            map.ForcedProgress = null;
            UserSettings.Current.Minimap.FogOfWar = true;
            map.NotifyFogSettingChanged();
            for (int k = 0; k < 6; k++) yield return null;
            bool passWhenOn = map.FogPassActive;
            Debug.Log($"ffx map fog (toggle): passWhenOff={passWhenOff} passWhenOn={passWhenOn}");
            if (passWhenOff) { Finish(false, "FogPassActive stayed true when Fog of war was toggled off"); yield break; }
            if (!passWhenOn) { Finish(false, "FogPassActive did not return to true when Fog of war was toggled back on"); yield break; }

            // 5. Save and reload: revealed fog lives in the save and must survive.
            double waitSave = Time.realtimeSinceStartupAsDouble;
            while (!late() && (game.SaveAvailability != 1 || ui.SaveBusy))
            {
                if (Time.realtimeSinceStartupAsDouble - waitSave > 5) { Finish(false, $"save not available (avail={game.SaveAvailability}, busy={ui.SaveBusy})"); yield break; }
                yield return null;
            }
            ui.SaveHere(game);
            if (!ui.SaveBusy) { Finish(false, $"quick save did not start: {game.LastError}"); yield break; }
            double savingSince = Time.realtimeSinceStartupAsDouble;
            while (!late() && ui.SaveBusy)
            {
                if (Time.realtimeSinceStartupAsDouble - savingSince > 15) { Finish(false, "quick save timed out"); yield break; }
                yield return null;
            }
            var entry = ui.SaveLibrary.Read().Find(e => !e.Stock);
            if (entry == null || !ui.LoadSave(entry)) { Finish(false, "quick save not listed or load refused"); yield break; }
            double loadSince = Time.realtimeSinceStartupAsDouble;
            bool leftControl = false;
            while (!late())
            {
                var s = host.View.Current;
                double now = Time.realtimeSinceStartupAsDouble;
                bool free = s != null && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && !s.World.MapChange && !ui.SaveBusy;
                if (!free) leftControl = true;
                if (free && map.Showing && (leftControl || now - loadSince > 3.0)) break;
                if (now - loadSince > 30) { Finish(false, $"reload timed out (free={free}, showing={map.Showing})"); yield break; }
                yield return null;
            }
            if (late()) { Finish(false, "timed out waiting for reload"); yield break; }
            double reloadSettle = Time.realtimeSinceStartupAsDouble + 3.0;
            while (Time.realtimeSinceStartupAsDouble < reloadSettle) yield return null;
            map.PollFog(game);
            int reloadBits = map.FogRevealedBits;
            Debug.Log($"ffx map fog (reload): player={map.PlayerAt:F1} {map.FogSummary}");
            if (!map.FogRoomActive || reloadBits < afterHiddenBits)
            {
                Finish(false, $"fog did not survive reload: active={map.FogRoomActive} reloadBits={reloadBits} expected>={afterHiddenBits}");
                yield break;
            }
            yield return CaptureTriple("reload-remastered", false);
            Finish(true, $"level={map.Level} before={beforeBits} walk1={afterWalkBits} hiddenWalk2={afterHiddenBits} reload={reloadBits} share={map.FogRevealedShare:F3}; pictures in {dir}");
        }

        /// <summary>
        /// Lane B501 (map-fog-walls): <c>--map-fog-walls=DIR</c> in a fogged room. Takes the minimap and the room map
        /// at the default tilt, at the steepest tilt (24°, plus a second yaw there), and top-down (88°) in both looks;
        /// and runs the fog census at the steepest and top-down tilts, both directions: a census pass draws every
        /// room fragment and marks the unrevealed ones magenta, then the normal render must hide all of those
        /// pixels behind the fog volume (leaks, limit 0), and every revealed fragment the baseline drew must still
        /// show at least half strength in the normal render (hidden, limit 0) — the corridor under YOU must
        /// survive the fog volume.
        /// </summary>
        private sealed class CensusResult
        {
            public int Baseline, Leaks, Revealed, Hidden, Shaped;
            /// <summary>Lane B593: how readable the unexplored ground's layout is in the finished room picture.</summary>
            public FogLegibility Legibility;
            public string? SaveMask;
            // lane B501 diagnosis: the census's own ground-crossing map — every pixel painted by the reveal its
            // ray-plane crossing sampled (R) and that crossing's 40-unit cell fracs (G/B), the same encoding the
            // -diag fog tint uses, so shader-vs-census ground disagreement is visible pixel for pixel
            public string? SaveCross;
            public bool Diag;
        }

        private IEnumerator FogWalls(MapView map, GameHost host, string dir, Func<bool> late)
        {
            if (!Path.IsPathRooted(dir)) dir = Path.Combine(Paths.Data, dir);
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            // lane B501: the label suffix "-diag" skips the census and tints the fog volume by what its own
            // ground lookup saw (the shader's _MapFogDiag), so the pose pictures show shader-vs-census
            // disagreement directly: green = the shader says this fog is invisible, blue = unrevealed ground
            bool diag = Path.GetFileName(dir).EndsWith("-diag", StringComparison.Ordinal);
            if (map.RendererForChecks is { } diagRenderer) diagRenderer.FogDiagnose = diag;
            MapRenderer.FogStateRecording = true; // the census's mask-state ring (off in normal play)
            var game = host.Game!;
            map.PollFog(game);
            Debug.Log($"ffx map fog walls (start): level={map.Level} player={map.PlayerAt:F1} {map.FogSummary}");
            if (!map.FogRoomActive) { Finish(false, $"expected fog active in {map.Level}, got {map.FogSummary}"); yield break; }
            if (!map.FogMaskingNow) { Finish(false, $"expected fog masking on in {map.Level}, got {map.FogSummary}"); yield break; }
            // lane B539: --map-fog-paint=RADIUS reveals the walkable cells near the player in the view's copy, so the
            // look is judged on a half-explored room
            if (MapView.FogPaintRadiusForChecks > 0f) Debug.Log($"ffx map fog paint: {map.PaintFogForChecks()} cell(s) within {MapView.FogPaintRadiusForChecks:F0}: {map.FogSummary}");

            var poses = new (string Name, float Yaw, float Pitch, float Zoom)[]
            {
                ("room", 0f, 52f, 1f), ("steep", 0f, 24f, 1f), ("steep-side", 60f, 24f, 1f), ("mid", 35f, 45f, 1f), ("top", 0f, 88f, 1f)
            };
            bool ok = true;
            var censusNotes = new StringBuilder();
            // the brief's target is 0 in both directions: every unrevealed-geometry pixel must be behind the fog
            // volume, and every revealed fragment must still show (no AA margin — the census pixel sets come from
            // the same targets, so edges line up exactly)
            const int LeakLimit = 0;
            const int HiddenLimit = 0;
            // lane B539: at least this share of the visible unexplored geometry must keep its shape (B501's slab: ~0)
            const float ShapeMin = .35f;
            var failed = new List<string>();
            foreach (bool classic in new[] { false, true })
            {
                string look = classic ? "classic" : "remastered";
                Looks.LiveLook.Set(classic, "fog-walls");
                map.PollFog(game);
                double animWait = Time.realtimeSinceStartupAsDouble + 1.5;
                while (map.FogAnimating && Time.realtimeSinceStartupAsDouble < animWait) yield return null;
                for (int k = 0; k < 6; k++) yield return null;

                map.ForcedProgress = null;
                for (int k = 0; k < 5; k++) yield return null;
                yield return Shot(dir, $"{look}-minimap");
                foreach (var pose in poses)
                {
                    map.ForcedProgress = 1f;
                    map.Orbit(pose.Yaw, pose.Pitch, pose.Zoom);
                    for (int k = 0; k < 8; k++) yield return null;
                    yield return Shot(dir, $"{look}-{pose.Name}");
                    // lane B501: diag still runs the census — its leak mask (green = census-revealed ground
                    // under fog w ≤ -.5) is the comparison target for the shader's own reveal tint
                    // lane B539: the owner's 45° view is censused too, not only pictured
                    if (pose.Name != "steep" && pose.Name != "mid" && pose.Name != "top") continue;
                    var census = new CensusResult
                    {
                        SaveMask = $"{dir}/{look}-{pose.Pitch:F0}-leakmask.png",
                        // not just -diag runs: the writer diagnosis needs the NORMAL pass's aux (a -diag
                        // frame's walls never discard, so they would trivially answer "wall wrote w=-1")
                        SaveCross = $"{dir}/{look}-{pose.Pitch:F0}-cross.png",
                        // -diag aux r/g carry the shader's own reveal/fogVis (see MapFog.shader), so a diag
                        // cross puts them in G/B instead of the ground-cell fracs
                        Diag = dir.EndsWith("-diag"),
                    };
                    yield return FogCensus(map, census, late);
                    float share = census.Baseline > 0 ? (float)census.Leaks / census.Baseline : -1f;
                    float shapeShare = census.Baseline > 0 ? (float)census.Shaped / census.Baseline : 0f;
                    Debug.Log($"ffx map fog census: look={look} pitch={pose.Pitch:F0} baseline={census.Baseline} leaks={census.Leaks} share={share:F6} limit={LeakLimit} revealed={census.Revealed} hidden={census.Hidden} hlimit={HiddenLimit} shaped={census.Shaped} shapeShare={shapeShare:F3} smin={ShapeMin:F2}");
                    var leg = census.Legibility;
                    bool legible = !LegibilityPasses(leg, out var legWhy);
                    Debug.Log($"ffx map fog legibility: look={look} pitch={pose.Pitch:F0} strength={map.FogStrength:F2} {leg} gapMax={LegibilityGapMax:F1} edgeMax={LegibilityEdgeMax:F2} silhouetteMax={LegibilitySilhouetteMax:F1} {(legible ? "FAIL " + legWhy : "PASS")}");
                    censusNotes.Append($" {look}@{pose.Pitch:F0}:{census.Baseline}/{census.Leaks}/{census.Hidden}/{shapeShare:F2}"
                        + $"/g{(leg.GapJudged ? leg.Gap.ToString("F1", CultureInfo.InvariantCulture) : "-")}"
                        + $"/e{(leg.EdgeJudged ? leg.EdgeRatio.ToString("F2", CultureInfo.InvariantCulture) : "-")}"
                        + $"/s{(leg.SilhouetteJudged ? leg.Silhouette.ToString("F1", CultureInfo.InvariantCulture) : "-")}");
                    if (census.Baseline <= 0) { ok = false; failed.Add($"{look}@{pose.Pitch:F0} no census baseline"); }
                    else if (census.Leaks > LeakLimit) { ok = false; failed.Add($"{look}@{pose.Pitch:F0} leaks={census.Leaks}/{census.Baseline} (share {share:F4})"); }
                    else if (census.Hidden > HiddenLimit) { ok = false; failed.Add($"{look}@{pose.Pitch:F0} hidden={census.Hidden}/{census.Revealed} revealed fragments covered by the fog volume"); }
                    else if (shapeShare < ShapeMin) { ok = false; failed.Add($"{look}@{pose.Pitch:F0} shapeShare={shapeShare:F3} < {ShapeMin:F2}: unexplored geometry lost its shape"); }
                    else if (legible) { ok = false; failed.Add($"{look}@{pose.Pitch:F0} unexplored layout legible: {legWhy}"); }
                }
                map.ForcedProgress = null;
                for (int k = 0; k < 4; k++) yield return null;
            }
            Looks.LiveLook.Set(false, "fog-walls");
            map.PollFog(game);
            Finish(ok, $"level={map.Level} bits={map.FogRevealedBits} census({censusNotes}) limits leak={LeakLimit} hidden={HiddenLimit} shape>={ShapeMin:F2} gap<={LegibilityGapMax:F1} edge<={LegibilityEdgeMax:F2} silhouette<={LegibilitySilhouetteMax:F1} strength={map.FogStrength:F2}"
                + (failed.Count > 0 ? " FAILED: " + string.Join("; ", failed) : $"; pictures in {dir}"));
        }

        /// <summary>
        /// The fog census verdict, on one census-marked pixel, testable: hidden when the normal render's nearest
        /// surface is the fog volume itself (<paramref name="fogAlpha"/> is the winning fragment's aux w — the
        /// fog writes NEGATIVE mist strength, so any negative means the fog stood in front), or when something
        /// revealed is nearer than the census fragment's depth. A leak only when the unrevealed
        /// fragment itself still drew at its own depth with at least half the map surface's visibility — the aux
        /// alpha IS that visibility ((1-fade) · fogVis, the pixel's colour is lerp(fogBack, col, fogVis) faded by
        /// the same fade), so the census's magenta band (fogVis &lt; .5) can never produce an alpha of .5 or more:
        /// anything below .5 is the reveal's own soft edge, not hidden geometry. "Nothing drew" (the map's dark
        /// background shows, aux holding a clear/far value past every fragment) is not a leak.
        /// </summary>
        internal static bool CensusLeaks(float fogAlpha, float depth, float censusDepth)
        {
            float tol = Mathf.Max(.5f, censusDepth * .003f);
            return !(fogAlpha < .5f || depth < censusDepth - tol) && depth <= censusDepth + tol;
        }

        /// <summary>
        /// The opposite census direction, testable: a baseline fragment that is REVEALED (non-magenta, finite aux
        /// depth — the corridor under YOU, not the dark background) must not be covered by the FOG at more than
        /// half strength. The aux w is the winning fragment's presence: the map surface writes its own visibility
        /// ((1-fade) · fogVis ≥ 0), the fog volume writes NEGATIVE mist strength (top -(1-fogVis)·.85, walls -1).
        /// Hidden ⇔ w &lt; -.5. Nearer room geometry over the corridor (a trench wall at an oblique pose, w ≥ 0)
        /// is legitimate depth, and the reveal's thin mist (strength ≤ .5) is the old veil's soft edge — neither
        /// buries the corridor. This is the census gap that let B501's wall faces bury the revealed corridor
        /// without a single leak, and that an unconditional fog w = -1 turned into a false burial under thin mist.
        /// </summary>
        internal static bool CensusShows(float fogW) => fogW >= -.5f;

        /// <summary>
        /// Lane B501 round 2, testable: when the fog stands in front of a revealed fragment
        /// (<paramref name="fogW"/> &lt; -.5), it is a burial only if the pixel's OWN ground xz is revealed
        /// (<paramref name="groundReveal"/> &gt; <see cref="MapFog.WallClearVisibility"/>, the shader's wall discard).
        /// A fog wall over ground that is still unrevealed legitimately hides the geometry behind it at an
        /// oblique pose: the fragment sits behind the fog's trench wall, which is exactly what the fog is
        /// for. Any w ≥ -.5 (depth, thin mist) is never a burial.
        /// </summary>
        internal static bool CensusBuried(float fogW, float groundReveal) => fogW < -.5f && groundReveal > MapFog.WallClearVisibility;

        /// <summary>
        /// Lane B539 review, testable: the hidden direction now that nothing writes a negative w. A revealed fragment
        /// that won the normal render at its own depth is buried by the mist when its presence (<paramref name="w"/>)
        /// fell under half its mist-free presence (<paramref name="censusW"/>: the census pass writes presence without
        /// the mist term). MapFog.MistRevealedCap keeps explored ground above that by design, so a change that lets the
        /// mist bury explored ground fails here. A different fragment winning (nearer geometry) is depth, not mist.
        /// </summary>
        internal static bool CensusMistBuried(float w, float depth, float censusW, float censusDepth)
        {
            float tol = Mathf.Max(.5f, censusDepth * .003f);
            return Mathf.Abs(depth - censusDepth) <= tol && censusW > .02f && w < .5f * censusW;
        }

        /// <summary>Lane B539 review, testable: the --map-jump pre-check answers worth asking again (the gate not read
        /// yet, the game paused, or any live-gate refusal: a fade, a room change, a cutscene); a target refusal (a bad
        /// room or entrance) is real and fails the check at once.</summary>
        internal static bool JumpRefusalIsTemporary(string? refusal)
            => refusal != null && (refusal == FFXU.Interop.FfxGame.MapJumpChecking || refusal == FFXU.Interop.FfxGame.MapJumpPaused
                || System.Array.IndexOf(FFXU.Interop.FfxGame.MapJumpLiveRefusals, refusal) >= 0);

        /// <summary>
        /// Lane B539, testable: a census pixel is unrevealed geometry only when it is magenta AND the census pass's
        /// aux winner is the magenta fragment itself (it writes w = 0). A faint revealed layer (a decal, a ground
        /// mix) blends only a little colour over a magenta fragment but writes its own aux whole (w = its presence),
        /// so the pixel stays magenta-ish while its depth and ink are the revealed layer's: counted, it is a false
        /// leak (sins02 Classic@24, one pixel, census w 1.0, both before and after this lane).
        /// </summary>
        internal static bool CensusMarked(byte r, byte g, byte b, float censusW) => r >= 200 && g <= 60 && b >= 200 && censusW < .5f;

        /// <summary>
        /// Lane B593 (map-fog-strength): the census's fourth measure, how much of the unexplored ground's layout the
        /// finished room picture (after the ink pass) gives away. The owner's report on B539: unwalked corridors,
        /// ledges and cliffs all stayed readable. Two numbers, from deep-unexplored pixels only (the census fragment
        /// itself won the normal render, its visibility under .05 and the map does not fade it out):
        /// <list type="bullet">
        /// <item><see cref="Gap"/>: the brightness gap (8-bit luma levels) between unexplored walkable floor and the
        /// unexplored surfaces beside it. B539's pale ground mist drew every unwalked corridor as a band.</item>
        /// <item><see cref="EdgeRatio"/>: the detail (mean luma step between neighbouring pixels) inside deep
        /// unexplored ground over the detail of the explored room in the same picture. Relief and ink lines make
        /// cliffs and edges readable; a haze has almost none.</item>
        /// </list>
        /// </summary>
        internal struct FogLegibility
        {
            public int Floor, Off, Deep, Explored, Back;
            public double FloorSum, OffSum, BackSum, DeepEdgeSum, ExploredEdgeSum;
            public int DeepEdges, ExploredEdges;
            public float FloorMean => Floor > 0 ? (float)(FloorSum / Floor) : 0f;
            public float OffMean => Off > 0 ? (float)(OffSum / Off) : 0f;
            /// <summary>Whether both sides have enough pixels to judge the floor gap.</summary>
            public bool GapJudged => Floor >= LegibilityMinPixels && Off >= LegibilityMinPixels;
            public float Gap => GapJudged ? Mathf.Abs(FloorMean - OffMean) : 0f;
            public bool EdgeJudged => DeepEdges >= LegibilityMinPixels && ExploredEdges >= LegibilityMinPixels;
            public float DeepEdge => DeepEdges > 0 ? (float)(DeepEdgeSum / DeepEdges) : 0f;
            public float ExploredEdge => ExploredEdges > 0 ? (float)(ExploredEdgeSum / ExploredEdges) : 0f;
            public float EdgeRatio => EdgeJudged && ExploredEdge > 1e-3f ? DeepEdge / ExploredEdge : 0f;
            public float DeepMean => Deep > 0 ? (float)((FloorSum + OffSum) / Deep) : 0f;
            public float BackMean => Back > 0 ? (float)(BackSum / Back) : 0f;
            /// <summary>Whether there is enough unexplored ground and empty backdrop to judge the silhouette.</summary>
            public bool SilhouetteJudged => Deep >= LegibilityMinPixels && Back >= LegibilityMinPixels;
            /// <summary>How far unexplored ground stands out from the empty backdrop (luma levels): the room's outline.</summary>
            public float Silhouette => SilhouetteJudged ? Mathf.Abs(DeepMean - BackMean) : 0f;
            public override string ToString()
                => $"floor={Floor}@{FloorMean:F1} off={Off}@{OffMean:F1} gap={(GapJudged ? Gap.ToString("F1", CultureInfo.InvariantCulture) : "n/a")}"
                    + $" edge={DeepEdge:F2}/{ExploredEdge:F2} ratio={(EdgeJudged ? EdgeRatio.ToString("F3", CultureInfo.InvariantCulture) : "n/a")}"
                    + $" back={Back}@{BackMean:F1} silhouette={(SilhouetteJudged ? Silhouette.ToString("F1", CultureInfo.InvariantCulture) : "n/a")}";
        }

        /// <summary>Lane B593: the fewest pixels (or neighbour pairs) a legibility number is judged on.</summary>
        internal const int LegibilityMinPixels = 200;
        /// <summary>Lane B593: the most brightness gap (8-bit luma levels) unexplored floor may keep from the
        /// unexplored ground beside it. Set from the census (REPORT.md): B539 (strength 0) is over it at the
        /// owner's angles, the veil well under.</summary>
        internal const float LegibilityGapMax = 6f;
        /// <summary>Lane B593: the most of the explored room's detail deep unexplored ground may keep.</summary>
        internal const float LegibilityEdgeMax = .30f;
        /// <summary>Lane B593: the most brightness (8-bit luma levels) deep unexplored ground may keep over the empty
        /// backdrop. Over it, the room's silhouette draws its whole layout however flat its inside is (the first
        /// veil round: a pale even haze 20-40 levels over the backdrop still showed every corridor).</summary>
        internal const float LegibilitySilhouetteMax = 10f;

        /// <summary>Lane B593, testable: the zone the census pass wrote in a marked pixel's aux w (MapFogCensusZone):
        /// 0 walkable floor, 1 off it, 2 faded out by the map.</summary>
        internal static int CensusZone(float censusW) => Mathf.Clamp((int)(censusW * 5f + .001f), 0, 2);
        /// <summary>Lane B593, testable: the reveal visibility the census pass wrote beside the zone.</summary>
        internal static float CensusZoneVisibility(float censusW) => Mathf.Max(0f, censusW - CensusZone(censusW) * .2f) * 10f;
        /// <summary>Lane B593: luma of an 8-bit pixel as read back (levels, 0..255).</summary>
        internal static float Luma(Color32 c) => .299f * c.r + .587f * c.g + .114f * c.b;

        /// <summary>Lane B593, testable: whether a room picture's legibility passes (a number with too few pixels to
        /// judge passes; the census's other checks catch an empty picture).</summary>
        internal static bool LegibilityPasses(in FogLegibility l, out string why)
        {
            why = "";
            if (l.GapJudged && l.Gap > LegibilityGapMax) why = $"floor gap {l.Gap:F1} > {LegibilityGapMax:F1}";
            else if (l.EdgeJudged && l.EdgeRatio > LegibilityEdgeMax) why = $"edge ratio {l.EdgeRatio:F3} > {LegibilityEdgeMax:F2}";
            else if (l.SilhouetteJudged && l.Silhouette > LegibilitySilhouetteMax) why = $"silhouette {l.Silhouette:F1} > {LegibilitySilhouetteMax:F1}";
            return why.Length == 0;
        }

        /// <summary>
        /// Lane B593, testable: the legibility numbers of one pose. <paramref name="census"/> is the census pass's
        /// scene (magenta = unexplored), <paramref name="censusAux"/> its aux (w = zone, z = depth),
        /// <paramref name="normalAux"/> the normal render's aux and <paramref name="picture"/> the finished room
        /// picture, all the same size and row order.
        /// </summary>
        internal static FogLegibility CensusLegibility(Color32[] census, Color[] censusAux, Color[] normalAux, Color32[] picture, int width, int height)
        {
            var l = new FogLegibility();
            int n = width * height;
            if (census.Length < n || censusAux.Length < n || normalAux.Length < n || picture.Length < n) return l;
            // 0 = not judged, 1 = deep unexplored (own fragment drawn), 2 = explored room
            var kind = new byte[n];
            for (int i = 0; i < n; i++)
            {
                var c = census[i];
                float w0 = censusAux[i].a, d0 = censusAux[i].b;
                if (CensusMarked(c.r, c.g, c.b, w0))
                {
                    float tol = Mathf.Max(.5f, d0 * .003f);
                    if (Mathf.Abs(normalAux[i].b - d0) > tol) continue; // something nearer won: not this surface
                    int zone = CensusZone(w0);
                    if (zone == 2 || CensusZoneVisibility(w0) >= .05f) continue;
                    kind[i] = 1;
                    float luma = Luma(picture[i]);
                    l.Deep++;
                    if (zone == 0) { l.Floor++; l.FloorSum += luma; }
                    else { l.Off++; l.OffSum += luma; }
                }
                else if (d0 < 50000f && normalAux[i].a > .5f)
                {
                    kind[i] = 2;
                    l.Explored++;
                }
                else if (d0 >= 50000f && normalAux[i].b >= 50000f)
                {
                    // nothing drawn in either pass: the empty backdrop the room's silhouette stands against
                    l.Back++;
                    l.BackSum += Luma(picture[i]);
                }
            }
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    byte k = kind[i];
                    if (k == 0) continue;
                    float luma = Luma(picture[i]);
                    if (x + 1 < width && kind[i + 1] == k) Add(ref l, k, Mathf.Abs(luma - Luma(picture[i + 1])));
                    if (y + 1 < height && kind[i + width] == k) Add(ref l, k, Mathf.Abs(luma - Luma(picture[i + width])));
                }
            }
            return l;

            static void Add(ref FogLegibility l, byte k, float step)
            {
                if (k == 1) { l.DeepEdgeSum += step; l.DeepEdges++; }
                else { l.ExploredEdgeSum += step; l.ExploredEdges++; }
            }
        }

        /// <summary>
        /// Lane B539 (map-fog-angles), testable: the census's third direction. The owner's report on B501 was that
        /// unexplored space was a box over the room ("only looks okay from the top"): the leak rule alone passed a
        /// slab that hid the room's shape. Unexplored geometry must now stay legible as a faint shape: the census
        /// pixel's own fragment drew at its own depth in the normal render, with some ink presence but under half
        /// (MapFog.ShapePresence caps it there). The room's shape-kept share is this count over the baseline.
        /// </summary>
        internal static bool CensusShapeKept(float w, float depth, float censusDepth)
        {
            float tol = Mathf.Max(.5f, censusDepth * .003f);
            return w > .02f && w < .5f && Mathf.Abs(depth - censusDepth) <= tol;
        }

        /// <summary>
        /// The fog census at the current pose: a census pass (every room fragment drawn, unrevealed ones magenta)
        /// gives the visible unrevealed-geometry pixels and their depths; the normal render must then show something
        /// nearer at every one of those pixels (the fog volume, or geometry in front of it). Both passes read the same
        /// targets at the same pose, so pixel indexes line up without knowing the target's row order.
        /// </summary>
        private IEnumerator FogCensus(MapView map, CensusResult result, Func<bool> late)
        {
            result.Baseline = result.Leaks = 0;
            result.Revealed = result.Hidden = result.Shaped = 0;
            var renderer = map.RendererForChecks;
            if (renderer == null || !renderer.FogPassActive) yield break;
            renderer.FogCensus = true;
            for (int k = 0; k < 8 && !late(); k++) yield return null; // the base redraws once the flag invalidates it
            var scene = ReadBackRoom(renderer, aux: false);
            var auxBase = ReadBackRoom(renderer, aux: true);
            renderer.FogCensus = false;
            for (int k = 0; k < 8 && !late(); k++) yield return null;
            var auxNow = ReadBackRoom(renderer, aux: true);
            var picture = ReadBackRoom(renderer.LiveBaseForChecks, aux: false); // lane B593: the finished picture
            try
            {
                if (scene == null || auxBase == null || auxNow == null
                    || auxBase.width != scene.width || auxBase.height != scene.height
                    || auxNow.width != auxBase.width || auxNow.height != auxBase.height)
                {
                    Debug.Log("ffx map fog census: read-back failed (missing or resized targets)");
                    yield break;
                }
                var px = scene.GetPixels32();
                var a0 = auxBase.GetPixels();
                var a1 = auxNow.GetPixels();
                Color32[]? mask = result.SaveMask != null ? new Color32[px.Length] : null;
                List<int>? leakIdx = null; // only on the first leak, so the passing path allocates nothing
                int baseline = 0, leaks = 0, revealed = 0, hidden = 0, shaped = 0;
                // CPU-side twin of MapCommon.hlsl's MapFogReveal: the same saturate + clamp sample the GPU
                // does, so a census pixel's reveal can be compared against what its lookup returned
                static float CensusRevealSample(byte[]? mask, int n, bool bilinear, Vector4 rect, float wx, float wz)
                {
                    if (mask == null || n <= 0) return -1f;
                    float u = Mathf.Clamp01((wx - rect.x) * rect.z), v = Mathf.Clamp01((rect.y - wz) * rect.z);
                    if (!bilinear)
                        return mask[Mathf.Clamp((int)(v * n), 0, n - 1) * n + Mathf.Clamp((int)(u * n), 0, n - 1)] / 255f;
                    float fx = Mathf.Clamp(u * n - .5f, 0f, n - 1f), fy = Mathf.Clamp(v * n - .5f, 0f, n - 1f);
                    int x0 = (int)fx, y0 = (int)fy, x1 = Mathf.Min(x0 + 1, n - 1), y1 = Mathf.Min(y0 + 1, n - 1);
                    float tx = fx - x0, ty = fy - y0;
                    return (Mathf.Lerp(mask[y0 * n + x0], mask[y0 * n + x1], tx) * (1f - ty)
                        + Mathf.Lerp(mask[y1 * n + x0], mask[y1 * n + x1], tx) * ty) / 255f;
                }
                // lane B501 round 2: the hidden direction judges a fog-covered revealed fragment by the pixel's
                // OWN ground xz, exactly like the fog shader does — unproject the pixel through the census
                // camera onto the fog volume's ground plane (the same PlaneToClip the fog pass set) and sample
                // the reveal there. A fog wall over ground that is still unrevealed legitimately hides the
                // geometry behind it (that is what the fog is for); only fog standing over revealed ground
                // buries the corridor. Ground-revealed pixels stay green in the leak mask, legitimate fog teal
                bool groundReady = false;
                byte[]? groundMask = null; int groundN = 0; bool groundBilinear = false;
                Vector4 groundRect = default; Rect groundViewport = default;
                Matrix4x4 clipToGround = Matrix4x4.identity;
                Color32[]? crossMask = null;
                if (renderer.TryGetCensusCamera(out var gView, out var gProj, out groundViewport, out _))
                {
                    var (gSmooth, gClassic, gMaskRect, gClassicLook) = renderer.FogMaskForChecks;
                    groundMask = gClassicLook ? gClassic : gSmooth;
                    groundN = gClassicLook ? MapFog.GridSize : MapFog.SmoothSize;
                    groundBilinear = !gClassicLook;
                    groundRect = gMaskRect;
                    if (groundMask != null)
                    {
                        clipToGround = MapRenderer.PlaneToClip(gProj * gView, renderer.FogGroundYForChecks).inverse;
                        groundReady = true;
                        if (result.SaveCross != null) crossMask = new Color32[px.Length];
                    }
                }
                // one unprojection shared by the cross map and the burial branch, so both can never diverge
                // (and the same FogGroundNdc/FogGroundPoint pair the fog volume's shader and the headless
                // contract test run — see MapRenderer)
                float CrossReveal(int i, out float gx, out float gy)
                {
                    int x = i % scene.width, y = i / scene.width;
                    var g = MapRenderer.FogGroundPoint(MapRenderer.FogGroundNdc(x, y, groundViewport), clipToGround);
                    gx = g.x; gy = g.y;
                    return CensusRevealSample(groundMask, groundN, groundBilinear, groundRect, gx, gy);
                }
                // lane B501 diagnosis 2: the cross PNG's alpha carries the normal-pass aux w (0 = -1, 255 = 0+),
                // so the writer of a buried pixel (wall's -1 vs the top's -(1-fogVis)*.85 vs room >= 0) is readable
                int greenLogged = 0; int wNeg1 = 0, wTop = 0, wOther = 0;
                float lastGr = -1f, lastGwx = 0f, lastGwy = 0f;
                for (int i = 0; i < px.Length; i++)
                {
                    var c = px[i];
                    if (!CensusMarked(c.r, c.g, c.b, a0[i].a))
                    {
                        // not census-marked: a revealed fragment if it has a finite depth (the aux clear writes
                        // 60000), i.e. the corridor under YOU — it must still show at least half strength
                        if (a0[i].b < 50000)
                        {
                            revealed++;
                            if (CensusMistBuried(a1[i].a, a1[i].b, a0[i].a, a0[i].b))
                            {
                                hidden++;
                                if (mask != null) mask[i] = new Color32(0, 255, 0, 255);
                                if (greenLogged < 12)
                                {
                                    greenLogged++;
                                    Debug.Log($"ffx map fog census: misted ({i % scene.width},{i / scene.width}) w={a1[i].a:0.000} censusW={a0[i].a:0.000} depth={a1[i].b:0}");
                                }
                            }
                            else if (!CensusShows(a1[i].a))
                            {
                                // fog stands in front — burial only when this pixel's own ground is revealed
                                bool buried = true;
                                if (groundReady)
                                {
                                    float gr = CrossReveal(i, out var gwx, out var gwy);
                                    buried = CensusBuried(a1[i].a, gr);
                                    lastGr = gr; lastGwx = gwx; lastGwy = gwy;
                                }
                                if (buried)
                                {
                                    hidden++;
                                    if (mask != null) mask[i] = new Color32(0, 255, 0, 255);
                                    float w = a1[i].a;
                                    if (w <= -.95f) wNeg1++;
                                    else if (w <= -.5f) wTop++;
                                    else wOther++;
                                    if (greenLogged < 12)
                                    {
                                        greenLogged++;
                                        int gx = i % scene.width, gy = i / scene.width;
                                        // a -diag run's aux r/g carry the shader's own interpolated ndc (a normal
                                        // run's are the oct normal — noise here); unproject it through the SAME
                                        // clipToGround the CPU twin uses, so a ground disagreement is the ndc's
                                        string shaderGround = "";
                                        if (groundReady)
                                        {
                                            var cn = MapRenderer.FogGroundNdc(gx, gy, groundViewport);
                                            var sg = MapRenderer.FogGroundPoint(new Vector2(a1[i].r, a1[i].g), clipToGround);
                                            shaderGround = $" shaderNdc=({a1[i].r:F4},{a1[i].g:F4}) censusNdc=({cn.x:F4},{cn.y:F4})"
                                                + $" shaderGround=({sg.x:F1},{sg.y:F1})";
                                        }
                                        Debug.Log($"ffx map fog census: green ({gx},{gy}) w={w:0.000} depth={a1[i].b:0} censusDepth={a0[i].b:0}"
                                            + $" ground=({lastGwx:F1},{lastGwy:F1}) gr={lastGr:F3}{shaderGround}");
                                    }
                                }
                                else if (mask != null) mask[i] = new Color32(0, 200, 200, 255); // fog over unrevealed ground: legitimate
                            }
                            else if (mask != null) mask[i] = new Color32(0, 96, 255, 255); // revealed and shown
                        }
                        continue;
                    }
                    baseline++;
                    float d0 = a0[i].b; // the aux z (view depth) in the Colour's blue, the aux w in its alpha
                    if (CensusShapeKept(a1[i].a, a1[i].b, d0)) shaped++;
                    if (CensusLeaks(a1[i].a, a1[i].b, d0))
                    {
                        leaks++;
                        if (leaks <= 64) (leakIdx ??= new List<int>()).Add(i);
                        if (mask != null) mask[i] = new Color32(255, 0, 0, 255);
                    }
                    else if (mask != null) mask[i] = new Color32(0, 0, 0, 255);
                }
                // lane B501: name where the leaks are — unproject each leaked pixel through the census camera
                // at its census depth, so a failing room reports the world position of the geometry that leaked
                static Vector3 CensusOctDecode(Color32 px) // port of MapCommon.hlsl's MapOctDecode
                {
                    float ex = px.r * 2f / 255f - 1f, ey = px.g * 2f / 255f - 1f;
                    var n = new Vector3(ex, 1f - Mathf.Abs(ex) - Mathf.Abs(ey), ey);
                    if (n.y < 0)
                    {
                        float nx = (1f - Mathf.Abs(n.z)) * (n.x >= 0 ? 1f : -1f); // simultaneous swizzle, as in HLSL
                        n.z = (1f - Mathf.Abs(n.x)) * (n.z >= 0 ? 1f : -1f);
                        n.x = nx;
                    }
                    return n.normalized;
                }
                if (leaks > 0 && leakIdx != null && renderer.TryGetCensusCamera(out var cView, out var cProj, out var cViewport, out var cRect))
                {
                    var invView = cView.inverse;
                    var fogRange = renderer.FogRangeForChecks;
                    var (smoothMask, classicMask, maskRect, classicLook) = renderer.FogMaskForChecks;
                    var names = new StringBuilder();
                    byte[]? revealMask = classicLook ? classicMask : smoothMask;
                    int revealN = classicLook ? MapFog.GridSize : MapFog.SmoothSize;
                    // is there any reveal in the mask at all, and how close does it come to each candidate's
                    // sample point (±4 texels): separates "the lookup clamped to a revealed edge" from
                    // "the nonzero reveal cannot have come from this mask"
                    static float CensusMaskNearMax(byte[]? mask, int n, float u, float v)
                    {
                        if (mask == null) return -1f;
                        int cx = Mathf.Clamp((int)(u * n), 0, n - 1), cy = Mathf.Clamp((int)(v * n), 0, n - 1);
                        int r = 4;
                        float max = 0;
                        for (int y = Mathf.Max(0, cy - r); y <= Mathf.Min(n - 1, cy + r); y++)
                            for (int x = Mathf.Max(0, cx - r); x <= Mathf.Min(n - 1, cx + r); x++)
                                max = Mathf.Max(max, mask[y * n + x] / 255f);
                        return max;
                    }
                    float maskMaxAll = -1f;
                    int argX = -1, argY = -1; float argWx = 0f, argWz = 0f;
                    if (revealMask != null)
                    {
                        maskMaxAll = 0;
                        for (int ty = 0; ty < revealN; ty++)
                            for (int tx = 0; tx < revealN; tx++)
                            {
                                float b = revealMask[ty * revealN + tx] / 255f;
                                if (b > maskMaxAll)
                                {
                                    maskMaxAll = b;
                                    argX = tx; argY = ty;
                                    argWx = maskRect.x + (tx + .5f) / revealN / maskRect.z;
                                    argWz = maskRect.y - (ty + .5f) / revealN / maskRect.z;
                                }
                            }
                    }
                    // the clamped row: uv.y out of the grid saturates to v=0, i.e. texel row 0 — if that row is
                    // all zero, the nonzero GPU sample cannot have come from a clamp against these bytes
                    float row0Max = -1f;
                    if (revealMask != null)
                    {
                        row0Max = 0;
                        for (int tx = 0; tx < revealN; tx++) row0Max = Mathf.Max(row0Max, revealMask[tx] / 255f);
                    }
                    // which unprojection candidate is in front of the census camera: the mirror ambiguity makes
                    // both land on the pixel, but only one can have been rasterised
                    var camEye = new Vector3(invView.m03, invView.m13, invView.m23);
                    var camFwd = -new Vector3(invView.m02, invView.m12, invView.m22);
                    for (int k = 0; k < leakIdx.Count; k++)
                    {
                        int i = leakIdx[k];
                        int x = i % scene.width, y = i / scene.width; // GetPixels rows run bottom-up, like the viewport rect
                        float vx = (x + .5f - cViewport.x) / cViewport.width, vy = (y + .5f - cViewport.y) / cViewport.height;
                        float d0 = a0[i].b, w0 = Mathf.Max(d0, 1e-3f);
                        // two sign conventions: the stored CPU projection and its z-negated GPU form — the one that
                        // lands inside the room is the truth (they mirror the point through the camera's eye)
                        var pos = new Vector4((2f * vx - 1f) * w0 / cProj.m00, (2f * vy - 1f) * w0 / cProj.m11, w0, 1f);
                        var wp = invView * pos;
                        var wpAlt = invView * new Vector4(-pos.x, -pos.y, -w0, 1f);
                        // walk the CPU reveal along the whole pixel ray, both mirror halves: if the sampled
                        // nonzero reveal lives elsewhere on this ray, the depth-pinned candidates were not
                        // where the GPU's fragment actually was (mapping error, not a texture mismatch)
                        float rayMaxP = -1f, rayMaxN = -1f, rayWP = 0f, rayWN = 0f;
                        Vector3 rayWpP = Vector3.zero, rayWpN = Vector3.zero;
                        for (int s = 0; s <= 32; s++)
                        {
                            float w = Mathf.Lerp(w0 * .15f, w0 * 1.6f, s / 32f);
                            var rp = invView * new Vector4((2f * vx - 1f) * w / cProj.m00, (2f * vy - 1f) * w / cProj.m11, w, 1f);
                            float rv = CensusRevealSample(revealMask, revealN, !classicLook, maskRect, rp.x, rp.z);
                            if (rv > rayMaxP) { rayMaxP = rv; rayWP = w; rayWpP = rp; }
                            var rn = invView * new Vector4(-(2f * vx - 1f) * w / cProj.m00, -(2f * vy - 1f) * w / cProj.m11, w, 1f);
                            float rvn = CensusRevealSample(revealMask, revealN, !classicLook, maskRect, rn.x, rn.z);
                            if (rvn > rayMaxN) { rayMaxN = rvn; rayWN = w; rayWpN = rn; }
                        }
                        // the census fragment's own normal (oct-encoded in the aux rg), for surface orientation
                        var nrm = CensusOctDecode(a0[i]);
                        names.Append($"\n  leak px=({x},{y}) depth={d0:F1} world=({wp.x:F1},{wp.y:F1},{wp.z:F1})"
                            + $" alt=({wpAlt.x:F1},{wpAlt.y:F1},{wpAlt.z:F1}) n=({nrm.x:F2},{nrm.y:F2},{nrm.z:F2})"
                            + $" fogY=[{fogRange.Bottom:F1},{fogRange.Top:F1}]"
                            + $" part={renderer.CensusPartAt(wp) ?? renderer.CensusPartAt(wpAlt) ?? "none"}"
                            + $" near={renderer.CensusNearestPart(wp) ?? renderer.CensusNearestPart(wpAlt) ?? "none"}"
                            + $" fogRect=({cRect.x:F1},{cRect.y:F1})"
                            + $" fogA={a1[i].a:F3} curd={a1[i].b:F1} cA={a0[i].a:F3}"
                            + $" front={(Vector3.Dot((Vector3)wp - camEye, camFwd) > 0f ? "W" : "-")}{(Vector3.Dot((Vector3)wpAlt - camEye, camFwd) > 0f ? "A" : "-")}"
                            + $" rev=({CensusRevealSample(revealMask, revealN, !classicLook, maskRect, wp.x, wp.z):F3}"
                            + $"/{CensusRevealSample(revealMask, revealN, !classicLook, maskRect, wpAlt.x, wpAlt.z):F3})"
                            + $" near=({CensusMaskNearMax(revealMask, revealN, (wp.x - maskRect.x) * maskRect.z, (maskRect.y - wp.z) * maskRect.z):F3}"
                            + $"/{CensusMaskNearMax(revealMask, revealN, (wpAlt.x - maskRect.x) * maskRect.z, (maskRect.y - wpAlt.z) * maskRect.z):F3})"
                            + $" row0={row0Max:F3}"
                            + $" ray=({rayMaxP:F3}@{rayWP:F0}({rayWpP.x:F0},{rayWpP.z:F0})/{rayMaxN:F3}@{rayWN:F0}({rayWpN.x:F0},{rayWpN.z:F0}))"
                            + $" maskAt=({argX},{argY}@({argWx:F0},{argWz:F0})) maskmax={maskMaxAll:F3}");
                    }
                    Debug.Log($"ffx map fog census: {leaks} leak(s) at:{names}\n  bounds: {renderer.CensusBoundsReport()}");
                    // the fog state each mask build and each scene render used, oldest first, plus the
                    // current smooth bytes' hash — separates "the two passes sampled different mask
                    // states" from "one pass sampled a mask the CPU twin cannot explain"
                    var hist = MapRenderer.FogStateHistoryForChecks;
                    var next = MapRenderer.FogStateNextForChecks;
                    uint nowHash = 0;
                    if (smoothMask != null)
                    {
                        nowHash = 2166136261;
                        for (int b = 0; b < smoothMask.Length; b++) nowHash = (nowHash ^ smoothMask[b]) * 16777619;
                    }
                    var st = new StringBuilder();
                    for (int h = 0; h < hist.Length; h++)
                    {
                        var e = hist[(next + h) % hist.Length];
                        if (e.Version == 0 && e.Hash == 0) continue;
                        st.Append($"\n  fog[{h}] {e.Kind} rect=({e.Rect.x:F1},{e.Rect.y:F1},{e.Rect.z:F6}) classic={e.Classic} on={e.Active} v={e.Version} hash={e.Hash:X8}");
                    }
                    Debug.Log($"ffx map fog census state:{st}\n  current smooth hash={nowHash:X8}");
                }
                result.Baseline = baseline;
                result.Leaks = leaks;
                result.Revealed = revealed;
                result.Hidden = hidden;
                result.Shaped = shaped;
                if (picture != null && picture.width == scene.width && picture.height == scene.height)
                    result.Legibility = CensusLegibility(px, a0, a1, picture.GetPixels32(), scene.width, scene.height);
                else Debug.Log("ffx map fog census: legibility read-back failed (missing or resized room picture)");
                if (mask != null && (leaks > 0 || hidden > 0))
                {
                    var mtex = new Texture2D(scene.width, scene.height, TextureFormat.RGBA32, false, true)
                    { name = "Map fog census leak mask", hideFlags = HideFlags.HideAndDontSave };
                    try
                    {
                        mtex.SetPixels32(mask);
                        mtex.Apply(false, false);
                        File.WriteAllBytes(result.SaveMask, mtex.EncodeToPNG());
                    }
                    finally { Destroy(mtex); }
                }
                if (crossMask != null)
                {
                    Debug.Log($"ffx map fog census: buried w writer: w=-1 (wall) {wNeg1}, w in (-.95,-.5] (top) {wTop}, other {wOther} of {hidden}");
                    if (hidden > 0 && leaks == 0)
                    {
                        // the same mask-state ring the leak path dumps: the census pass and the normal pass
                        // must have sampled the same mask build (version + hash) for the burial check to mean
                        // "the shader read the same mask the CPU twin read"
                        var (hSmooth, _, _, _) = renderer.FogMaskForChecks;
                        uint hNow = 0;
                        if (hSmooth != null) { hNow = 2166136261; for (int b = 0; b < hSmooth.Length; b++) hNow = (hNow ^ hSmooth[b]) * 16777619; }
                        var hHist = MapRenderer.FogStateHistoryForChecks;
                        var hNext = MapRenderer.FogStateNextForChecks;
                        var hSt = new StringBuilder();
                        for (int h = 0; h < hHist.Length; h++)
                        {
                            var e = hHist[(hNext + h) % hHist.Length];
                            if (e.Version == 0 && e.Hash == 0) continue;
                            hSt.Append($"\n  fog[{h}] {e.Kind} rect=({e.Rect.x:F1},{e.Rect.y:F1},{e.Rect.z:F6}) classic={e.Classic} on={e.Active} v={e.Version} hash={e.Hash:X8}");
                        }
                        Debug.Log($"ffx map fog census state (hidden):{hSt}\n  current smooth hash={hNow:X8}");
                    }
                    for (int i = 0; i < crossMask.Length; i++)
                    {
                        float gr = CrossReveal(i, out var gx, out var gy);
                        if (result.Diag)
                        {
                            // the diag frame's aux r/g are the shader's own ground-point mask uv at the
                            // winning fragment (MapFog.shader), so R = CPU gr, G/B = shader ground uv,
                            // A = the pass's w line up per pixel
                            crossMask[i] = new Color32(
                                (byte)(Mathf.Clamp01(gr) * 255f),
                                (byte)(a1[i].r * 255f),
                                (byte)(a1[i].g * 255f),
                                (byte)(Mathf.Clamp01((a1[i].a + 1f) * .5f) * 255f));
                            continue;
                        }
                        float fx = gx * .025f, fy = -gy * .025f;
                        crossMask[i] = new Color32(
                            (byte)(Mathf.Clamp01(gr) * 255f),
                            (byte)((fx - Mathf.Floor(fx)) * 255f),
                            (byte)((fy - Mathf.Floor(fy)) * 255f),
                            (byte)(Mathf.Clamp01((a1[i].a + 1f) * .5f) * 255f));
                    }
                    var ctex = new Texture2D(scene.width, scene.height, TextureFormat.RGBA32, false, true)
                    { name = "Map fog census cross", hideFlags = HideFlags.HideAndDontSave };
                    try
                    {
                        ctex.SetPixels32(crossMask);
                        ctex.Apply(false, false);
                        File.WriteAllBytes(result.SaveCross, ctex.EncodeToPNG());
                    }
                    finally { Destroy(ctex); }
                }
            }
            finally
            {
                Destroy(scene); Destroy(auxBase); Destroy(auxNow);
                if (picture != null) Destroy(picture);
            }
        }

        private static Texture2D? ReadBackRoom(MapRenderer renderer, bool aux)
            => ReadBackRoom(aux ? renderer.LiveAuxForChecks : renderer.LiveSceneForChecks, aux);

        private static Texture2D? ReadBackRoom(RenderTexture? rt, bool aux)
        {
            if (rt == null) return null;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, aux ? TextureFormat.RGBAFloat : TextureFormat.RGBA32, false, true)
            { name = "Map fog census read-back", hideFlags = HideFlags.HideAndDontSave };
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
            tex.Apply(false, false);
            RenderTexture.active = prev;
            return tex;
        }

        /// <summary>
        /// Lane B397 (fog-reveal): <c>--map-fog-clip=DIR [--map-fog-tag=NAME] [--map-fog-instant] [--map-fog-settings]</c>.
        /// Captures a 60 fps clip of the minimap while walking into unseen fog cells (and, when <c>--map-fog-settings</c>
        /// is passed, captures Settings › Interface scrolled to "Minimap: fog of war" at the current window size and
        /// <c>--ui-scale</c>).
        /// </summary>
        private IEnumerator FogClip(MapView map, GameHost host, string dir, Func<bool> late)
        {
            if (!Path.IsPathRooted(dir)) dir = Path.Combine(Paths.Data, dir);
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            var game = host.Game!;
            var ui = UI.Ui.Instance;
            if (ui == null) { Finish(false, "no UI host for fog clip"); yield break; }

            string tag = GameSettings.Arg("map-fog-tag") ?? (Looks.LiveLook.Classic ? "classic" : MapRenderer.InstantFogForChecks ? "before-remastered" : "after-remastered");

            if (GameSettings.Flag("map-fog-settings"))
            {
                double warmEnd = Time.realtimeSinceStartupAsDouble + 15.0;
                while (!late() && !ui.Pause.Warm && Time.realtimeSinceStartupAsDouble < warmEnd) yield return null;
                if (!ui.Pause.Warm) { Finish(false, "PauseView did not warm up"); yield break; }
                ui.Pause.Open(host, game, false);
                yield return null;
                ui.Pause.SelectHome(UI.PauseView.HomeRow.Settings);
                ui.Pause.SetCategoryForTest(UI.OptionsPanel.InterfacePage);
                yield return null;
                ui.Pause.Options.FocusAndStepRowForTest(UI.OptionsPanel.InterfacePage, "Minimap: fog of war", 0);
                for (int k = 0; k < 8; k++) yield return null;
                yield return Shot(dir, tag);
                ui.Pause.Resume();
                for (int k = 0; k < 4; k++) yield return null;
                Finish(true, $"settings shot {tag}.png in {dir} ({Screen.width}x{Screen.height}, uiScale={UserSettings.Current.UiScale:0.##})");
                yield break;
            }

            map.PollFog(game);
            if (!map.FogRoomActive || !map.FogMaskingNow)
            {
                Finish(false, $"expected active fog in {map.Level}, got {map.FogSummary}");
                yield break;
            }

            // Pick a reachable unrevealed goal to walk into.
            var walk = map.RoomData?.Walk;
            if (walk == null || walk.Vertices.Length < 3) { Finish(false, "no walk mesh for fog clip"); yield break; }
            var origin = map.PlayerAt;
            Vector3? goal = null;
            float bestScore = -1f;
            int vertexCount = walk.Vertices.Length / 3;
            int stride = Math.Max(1, vertexCount / 300);
            for (int i = 0; i < vertexCount; i += stride)
            {
                int b = i * 3;
                var v = MapData.World(walk.Vertices[b], walk.Vertices[b + 1], walk.Vertices[b + 2]);
                float d = Flat(v - origin).magnitude;
                if (d < 160f || d > 380f) continue;
                var path = MapRoute.Find(walk, origin, v);
                if (path.Count < 2) continue;
                float score = d + (map.IsFogRevealed(v) ? 0f : 10000f);
                if (score > bestScore) { bestScore = score; goal = v; }
            }
            if (goal == null) { Finish(false, $"no walk goal found from {origin:F1}"); yield break; }
            var way = MapRoute.Find(walk, origin, goal.Value);
            if (way.Count == 0) { Finish(false, "no path to walk goal"); yield break; }

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            for (int k = 0; k < 10; k++) yield return null;

            int beforeBits = map.FogRevealedBits;
            string clipDir = Path.Combine(dir, tag);
            var clip = new UI.Battle.Overdrive.FrameClip(clipDir, 300);
            var endOfFrame = new WaitForEndOfFrame();

            // 15 frames standing before walking.
            for (int k = 0; k < 15; k++)
            {
                yield return endOfFrame;
                clip.Frame(host.View.Current?.Update ?? 0);
            }

            // Walk into unseen cells while capturing at 60 fps.
            host.Capture(this, true);
            float side = 1f;
            double walkStart = Time.realtimeSinceStartupAsDouble, lastMove = walkStart;
            var lastPos = map.PlayerAt;
            int animFrames = 0;
            while (!late() && clip.Frames < 240)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                var p = map.PlayerAt;
                if (Flat(p - lastPos).sqrMagnitude > 1f) { lastPos = p; lastMove = now; }
                if (now - lastMove > 5.0) { Steer(host, Vector3.zero, side); host.Capture(this, false); clip.Close(); Finish(false, $"stuck walking in fog clip at {p:F1}"); yield break; }
                if (Flat(goal.Value - p).magnitude <= 30f || now - walkStart >= 3.2) break;
                int near = 0;
                float nearest = float.MaxValue;
                for (int i = 0; i < way.Count; i++)
                {
                    float d = Flat(way[i] - p).sqrMagnitude;
                    if (d < nearest) { nearest = d; near = i; }
                }
                int aim = Mathf.Min(near + 1, way.Count - 1);
                while (aim < way.Count - 1 && Flat(way[aim] - p).sqrMagnitude < 36f) aim++;
                Steer(host, Flat(way[aim] - p), side);
                if (map.FogAnimating) animFrames++;
                yield return endOfFrame;
                clip.Frame(host.View.Current?.Update ?? 0);
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);

            // 48 frames (~0.8 s) standing after stopping so the final reveal fade settles on camera.
            for (int k = 0; k < 48 && clip.Frames < 300; k++)
            {
                if (map.FogAnimating) animFrames++;
                yield return endOfFrame;
                clip.Frame(host.View.Current?.Update ?? 0);
            }

            double drain = Time.realtimeSinceStartupAsDouble + 20.0;
            while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drain) yield return null;
            clip.Close();

            int afterBits = map.FogRevealedBits;
            bool ok = afterBits > beforeBits && clip.Frames >= 60;
            Finish(ok, $"clip={tag} look={(Looks.LiveLook.Classic ? "Classic" : "Remastered")} instant={MapRenderer.InstantFogForChecks} bits={beforeBits}->{afterBits} frames={clip.Frames} skipped={clip.Skipped} animFrames={animFrames} dir={clipDir}");
        }

        private static IEnumerator Shot(string dir, string name)
        {
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(texture.GetPixels32());
            rgb.Apply();
            string file = Path.Combine(dir, name + ".png");
            File.WriteAllBytes(file, rgb.EncodeToPNG());
            Destroy(texture); Destroy(rgb);
            Debug.Log($"ffx map: picture {file}");
        }

        // ---- cost --------------------------------------------------------------------------------------------------

        private static ProfilerRecorder TryRecorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name, 1); }
            catch (ArgumentException) { return default; }
        }

        private IEnumerator Bench(MapView map, GameHost host, string file)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            using var recMain = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Frame Time");
            using var recMainFallback = TryRecorder(ProfilerCategory.Internal, "Main Thread");
            using var recWaitPresent = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            using var recGfxWait = TryRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var recWaitFps = TryRecorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var recRender = TryRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var gpu = TryRecorder(ProfilerCategory.Render, "GPU Frame Time");
            var report = new StringBuilder("{\n");
            report.Append($"  \"gpu\": \"{SystemInfo.graphicsDeviceName}\", \"api\": \"{SystemInfo.graphicsDeviceType}\", \"width\": {Screen.width}, \"height\": {Screen.height},\n");
            report.Append($"  \"room\": \"{map.Summary}\",\n  \"phases\": [\n");
            float seconds = GameSettings.Int("map-bench-seconds", 6);
            // each phase next to its own baseline: the same world, with and without the map
            (string Name, bool Off, float? Progress, bool Redraw, bool Moving)[] phases =
            {
                ("running, no map", true, null, false, false), ("minimap, standing", false, 0f, false, false), ("minimap, walking", false, 0f, false, true),
                ("minimap, room redrawn every frame", false, 0f, true, true),
                ("running, no map (again)", true, null, false, false),
                ("room map", false, 1f, false, false), ("room map, room redrawn every frame", false, 1f, true, true),
                ("held, no map", true, null, false, false)
            };
            double[] gpuMs = new double[phases.Length];
            double perTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var mainWorkSamples = new List<double>(2048);
            var renderSamples = new List<double>(2048);
            var gpuSamples = new List<double>(2048);
            var gapSamples = new List<double>(2048);
            for (int p = 0; p < phases.Length; p++)
            {
                var phase = phases[p];
                bool heldBaseline = phase.Name.StartsWith("held", StringComparison.Ordinal);
                map.ForceOff = phase.Off; map.ForcedProgress = phase.Off ? null : phase.Progress; map.AlwaysRedraw = phase.Redraw; map.Moving = phase.Moving;
                // the map lets go of its own pause a frame after it shuts: hold the baseline only after that
                for (float t = 0; t < .4f; t += Time.unscaledDeltaTime) yield return null;
                if (heldBaseline) host.Game!.SetPaused(true);
                for (float t = 0; t < 1.1f; t += Time.unscaledDeltaTime) yield return null;
                map.Measure = true; map.Cost = default; map.Parts = default;
                mainWorkSamples.Clear(); renderSamples.Clear(); gpuSamples.Clear(); gapSamples.Clear();
                int frames = 0;
                double start = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - start < seconds)
                {
                    yield return null;
                    frames++;
                    gapSamples.Add(Time.unscaledDeltaTime * 1000.0);
                    double main = recMain.Valid && recMain.Count > 0 && recMain.LastValue > 0 ? recMain.LastValue * 1e-6
                        : recMainFallback.Valid && recMainFallback.Count > 0 && recMainFallback.LastValue > 0 ? recMainFallback.LastValue * 1e-6 : -1;
                    if (main > 0)
                    {
                        double waitP = recWaitPresent.Valid && recWaitPresent.Count > 0 && recWaitPresent.LastValue >= 0 ? recWaitPresent.LastValue * 1e-6 : 0.0;
                        double waitG = recGfxWait.Valid && recGfxWait.Count > 0 && recGfxWait.LastValue >= 0 ? recGfxWait.LastValue * 1e-6 : 0.0;
                        double waitF = recWaitFps.Valid && recWaitFps.Count > 0 && recWaitFps.LastValue >= 0 ? recWaitFps.LastValue * 1e-6 : 0.0;
                        mainWorkSamples.Add(Math.Max(0.0, main - (Math.Max(waitP, waitG) + waitF)));
                    }
                    if (recRender.Valid && recRender.Count > 0 && recRender.LastValue > 0) renderSamples.Add(recRender.LastValue * 1e-6);
                    double g = gpu.Valid && gpu.Count > 0 && gpu.LastValue > 0 ? gpu.LastValue * 1e-6 : -1;
                    if (g > 0) gpuSamples.Add(g);
                }
                map.Measure = false;
                if (heldBaseline) host.Game!.SetPaused(false);
                var cost = map.Cost;
                var parts = map.Parts;
                int ticks = Mathf.Max(cost.Frames, 1);
                Stats(mainWorkSamples, out double mMean, out double mP95, out double mP99);
                Stats(renderSamples, out double rMean, out double rP95, out double rP99);
                Stats(gpuSamples, out double gMean, out double gP95, out double gP99);
                Stats(gapSamples, out double fMean, out double fP95, out double fP99);
                gpuMs[p] = gMean;
                double cpu = cost.Frames > 0 ? cost.Ticks * perTick / cost.Frames : 0, bytes = cost.Bytes < 0 ? -1 : cost.Frames > 0 ? (double)cost.Bytes / cost.Frames : 0;
                report.Append(string.Format(CultureInfo.InvariantCulture,
                    "    {{\"phase\": \"{0}\", \"gpu_ms\": {1:F4}, \"gpu_p95_ms\": {11:F4}, \"gpu_p99_ms\": {12:F4}, "
                    + "\"main_work_ms\": {13:F4}, \"main_work_p95_ms\": {14:F4}, \"main_work_p99_ms\": {15:F4}, "
                    + "\"render_ms\": {16:F4}, \"render_p95_ms\": {17:F4}, \"render_p99_ms\": {18:F4}, "
                    + "\"frame_ms\": {2:F4}, \"frame_p95_ms\": {19:F4}, \"frame_p99_ms\": {20:F4}, \"frames\": {3}, \"map_main_thread_ms\": {4:F4}, \"map_bytes_per_frame\": {5:F1}, "
                    + "\"room_ms\": {6:F4}, \"markers_ms\": {7:F4}, \"picture_ms\": {8:F4}, \"rooms_drawn\": {9}, \"pictures_drawn\": {10} }}{21}\n",
                    phase.Name, gMean, fMean, frames, cpu, bytes, parts.Room * perTick / ticks, parts.Mark * perTick / ticks, parts.Picture * perTick / ticks,
                    parts.Rooms, parts.Pictures, gP95, gP99, mMean, mP95, mP99, rMean, rP95, rP99, fP95, fP99, p + 1 < phases.Length ? "," : ""));
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx map bench: {0}: main_work {11:F3}/{12:F3}/{13:F3} ms (mean/p95/p99), render {14:F3}/{15:F3}/{16:F3} ms, "
                    + "GPU {1:F3}/{17:F3}/{18:F3} ms, frame_gap {2:F3}/{19:F3}/{20:F3} ms, map main thread {3:F4} ms "
                    + "(room {5:F4}, markers {6:F4}, picture {7:F4}; {8} room and {9} picture draw(s) in {10} frames), {4:F1} B/frame",
                    phase.Name, gMean, fMean, cpu, bytes, parts.Room * perTick / ticks, parts.Mark * perTick / ticks, parts.Picture * perTick / ticks,
                    parts.Rooms, parts.Pictures, cost.Frames, mMean, mP95, mP99, rMean, rP95, rP99, gP95, gP99, fP95, fP99));
            }
            map.Moving = false;
            report.Append("  ],\n");
            double running = (gpuMs[0] + gpuMs[4]) / 2;
            report.Append(string.Format(CultureInfo.InvariantCulture,
                "  \"minimap_gpu_ms\": {0:F4}, \"minimap_walking_gpu_ms\": {1:F4}, \"minimap_redraw_gpu_ms\": {2:F4}, \"room_map_gpu_ms\": {3:F4}, \"room_map_redraw_gpu_ms\": {4:F4}\n}}\n",
                gpuMs[1] - running, gpuMs[2] - running, gpuMs[3] - running, gpuMs[5] - gpuMs[7], gpuMs[6] - gpuMs[7]));
            file = Path.GetFullPath(file);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, report.ToString());
            bool real = gpuMs[0] > 0 && SystemInfo.graphicsDeviceName.IndexOf("llvmpipe", StringComparison.OrdinalIgnoreCase) < 0;
            Finish(real, $"cost written to {file} ({SystemInfo.graphicsDeviceName})");
        }

        private static void Stats(List<double> samples, out double mean, out double p95, out double p99)
        {
            if (samples.Count == 0) { mean = p95 = p99 = -1; return; }
            double sum = 0;
            for (int i = 0; i < samples.Count; i++) sum += samples[i];
            mean = sum / samples.Count;
            samples.Sort();
            p95 = samples[Mathf.Clamp((int)Math.Ceiling(samples.Count * 0.95) - 1, 0, samples.Count - 1)];
            p99 = samples[Mathf.Clamp((int)Math.Ceiling(samples.Count * 0.99) - 1, 0, samples.Count - 1)];
        }

        private void Finish(bool pass, string why)
        {
            Debug.Log($"ffx map: {(pass ? "PASS" : "FAIL")} ({why})");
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
