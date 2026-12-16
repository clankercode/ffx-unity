// FFXU (lane B19, room-animations): a room's own animations, measured frame by frame on the real game.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.Effects;
using FFXU.Runtime.RoomMap;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-room-anim=DIR --devsave=N</c>: walks to a room, then writes what every drawn frame showed, at
    /// each frame rate asked for, so an animation that stands still or flickers can be read from numbers.
    /// <list type="bullet">
    /// <item><c>--room-anim-walk=17,42/84,146</c>: the rooms to walk through, by map number; a step may name
    /// several (<c>/</c>) when the story picks the event. The walk is the room map check's (lane map,
    /// <c>MapSelfTest.Walk</c>): a way over the walk mesh, the arrow keys held towards it.</item>
    /// <item><c>--room-anim-fps=30,144</c>: the frame rate caps to measure at, one after another (0: uncapped).</item>
    /// <item><c>--room-anim-seconds=5</c>: how long each lasts; <c>--room-anim-shots=6</c>: frames in a row kept
    /// as pictures at the end of each (up to 600: at a cap of 60 that is a clip of every rendered frame).</item>
    /// <item><c>--room-anim-expect-frames=N</c>: fail unless some texture animation of the room showed N different
    /// frames within one measurement (the room's animations stand still otherwise), and unless they stand still
    /// while the game is held for 1.5 s and go on when it is let go.</item>
    /// <item><c>--room-anim-shot-scale=N</c>: keep every Nth pixel of the kept pictures each way (a clip of
    /// hundreds of pictures).</item>
    /// <item><c>--room-anim-expect-map=N</c> (with <c>--minimap=on</c>): fail unless the minimap's own materials
    /// took another texture N times within one measurement (an animated surface moves on the minimap too).</item>
    /// <item><c>--room-anim-picture-every=N</c>: read the picture back only every Nth frame (reading every frame
    /// holds the frame rate down; the cells of a frame not read are 0).</item>
    /// </list>
    /// Per frame, in <c>DIR/fps-N.csv</c> (a relative DIR is under the run's data folder): the game's update, the
    /// effect capture shown (its update, draws, vertices and a sum over them), what of it was drawn, the frame each of
    /// the room's texture animations shows (<c>tex_frames</c>) and the picture's mean brightness in a 16 x 9 grid.
    /// Fails when Unity refused a mesh upload on the way (an effect capture drawn with the last capture's vertices).
    /// </summary>
    /// <summary>
    /// Stops a walk that cannot arrive, at once (the owner, 2026-12-04: a walk pressed at a story's gate for
    /// minutes). The walk tells it every frame whether the player has the control and how far is left.
    /// <list type="bullet">
    /// <item>No nearer for <see cref="StallSeconds"/> of the player's own control: stuck. Scenes on the way do
    /// not start the count again, so a guard who turns the player back each time ends the walk too.</item>
    /// <item><see cref="Scenes"/> scenes that take the control with no step nearer between them: turned back.</item>
    /// <item>One scene longer than <see cref="SceneSeconds"/>: not confirmed through.</item>
    /// </list>
    /// </summary>
    internal sealed class WalkGuard
    {
        internal enum Stop { No, Stuck, TurnedBack, SceneTooLong }
        internal const double StallSeconds = 5, SceneSeconds = 60;
        internal const int Scenes = 3;
        // a step nearer is this much of the way; the control held this long between two scenes makes them two
        private const float Step = 1;
        private const double Apart = .25;
        private float _least = float.MaxValue;
        private double _stalled, _scene, _control = Apart;
        private int _scenes;

        /// <summary>A frame of the player's own control, <paramref name="left"/> of the way to go.</summary>
        internal Stop Walking(double dt, float left)
        {
            _control += dt;
            if (left < _least - Step) { _least = left; _stalled = 0; _scenes = 0; }
            else _stalled += dt;
            return _stalled > StallSeconds ? Stop.Stuck : Stop.No;
        }

        /// <summary>A frame in which a scene has the control.</summary>
        internal Stop Scene(double dt)
        {
            if (_control >= Apart)
            {
                _scene = 0;
                if (++_scenes >= Scenes) return Stop.TurnedBack;
            }
            _control = 0;
            _scene += dt;
            return _scene > SceneSeconds ? Stop.SceneTooLong : Stop.No;
        }

        /// <summary>The walk tries another way (the keys the other way round): the count starts again from here.</summary>
        internal void Again(float left) { _least = left; _stalled = 0; }

        internal static string Why(Stop stop) => stop switch
        {
            Stop.Stuck => $"the player is stuck (no nearer for {StallSeconds:F0} s)",
            Stop.TurnedBack => $"the player is turned back ({Scenes} scenes took the control with no step nearer: the story does not let the player through here)",
            Stop.SceneTooLong => $"a scene held the player for {SceneSeconds:F0} s",
            _ => "",
        };
    }

    internal sealed class RoomAnimTest : MonoBehaviour
    {
        private const int Columns = 16, Rows = 9;
        private static readonly Key[] Arrows = { Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow };
        private readonly bool[] _arrows = new bool[4];
        private string _dir = "";
        private string? _error;
        private bool _started, _walkOnly;
        private readonly SelfTestProgress _stall = new("RoomAnim");
        private string _stage = "room-anim start", _stageWait = "the room to settle";
        private double _stageLimit = 60;
        private int _stageVersion;
        private bool _finished;
        /// <summary>Lane B27: why the last walk stopped (null: it arrived).</summary>
        internal string? Error => _error;
        /// <summary>Lane B27: a walker for another check (its <see cref="Walk"/> only; it measures nothing).</summary>
        internal static RoomAnimTest Walker(GameObject on)
        {
            var walker = on.AddComponent<RoomAnimTest>();
            walker._walkOnly = true;
            return walker;
        }
        // Unity's refusals of a mesh upload ("Mesh.vertices is too small..."): an effect capture drawn with the last
        // capture's vertices, which is what made build 011's lamps flicker
        private int _meshWarnings;
        // the room's texture animations (its layers', its 3D map's), and the most frames one of them showed in a measurement
        private readonly List<(string Kind, TextureAnimations Set)> _animations = new();
        private int _mostFrames, _mapChanges;
        private bool _heldOk;

        private void OnEnable() => Application.logMessageReceived += OnLog;
        private void OnDisable() => Application.logMessageReceived -= OnLog;
        private void OnLog(string text, string stack, LogType type)
        {
            if (type != LogType.Log && text.StartsWith("Mesh.", StringComparison.Ordinal)) _meshWarnings++;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-room-anim") is not { Length: > 0 } dir || GameHost.Instance == null) return;
            // a relative folder is the run's own data folder's (a box run's files come back from there)
            new GameObject("Room animation check").AddComponent<RoomAnimTest>()._dir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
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
            if (_walkOnly || _started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            StartCoroutine(WatchStages());
            Stage("room-anim settle", 60, "the field and room to settle");
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !Settled(host)) yield return null;
            // lane B331: --room-anim-warp=MAP[,ENT] jumps directly to the room to measure
            if (GameSettings.Arg("room-anim-warp") is { Length: > 0 } warpArg)
            {
                var wp = warpArg.Split(',');
                int warpEnt = 0;
                if (wp.Length == 0 || !Number(wp[0], out int warpMap) || (wp.Length > 1 && !Number(wp[1], out warpEnt)))
                { Finish(false, $"--room-anim-warp: '{warpArg}' is not MAP[,ENT]"); yield break; }
                // Wait for the initial devsave's loading cover and opening frame to finish before RequestMapJump.
                while (!Late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;
                for (float wt = 0; !Late() && wt < 0.75f; wt += Time.unscaledDeltaTime) yield return null;
                if (host.View.Current?.World.Map != warpMap)
                {
                    Stage($"room-anim warp {warpMap}", 30, $"warp to map {warpMap}");
                    if (host.Game?.RequestMapJump(warpMap, warpEnt) != true)
                    { Finish(false, $"RequestMapJump({warpMap}, {warpEnt}) refused: {host.Game?.LastError}"); yield break; }
                    double warpDeadline = Time.realtimeSinceStartupAsDouble + 25.0;
                    var grace = new WarpWait.ControlOrGrace(3.0);
                    while (!Late() && Time.realtimeSinceStartupAsDouble < warpDeadline
                        && !(grace.Step(host, warpMap, Time.realtimeSinceStartupAsDouble) && StateView3D.Instance is { ModelsPending: 0 }))
                        yield return null;
                    if (Late() || !WarpWait.IsReady(host, warpMap))
                    { Finish(false, $"warp to map {warpMap} timed out: {Where(host)}"); yield break; }
                    Debug.Log($"ffx selftest room-anim: warped to {Where(host)}");
                }
            }
            foreach (var step in (GameSettings.Arg("room-anim-walk") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var targets = new List<int>();
                foreach (var word in step.Split('/'))
                    if (Number(word, out int map)) targets.Add(map);
                if (targets.Count == 0) { Finish(false, $"--room-anim-walk: '{step}' is not a map number"); yield break; }
                if (host.View.Current is { } now && targets.Contains(now.World.Map)) continue;
                Stage($"room-anim walk {step}", 120, "the walk to its target room");
                yield return Walk(host, targets, Late);
                if (_error != null)
                {
                    // where the walk stopped, as a picture (who or what is in the way)
                    yield return new WaitForEndOfFrame();
                    var stopped = ScreenCapture.CaptureScreenshotAsTexture();
                    var rgb = new Texture2D(stopped.width, stopped.height, TextureFormat.RGB24, false);
                    rgb.SetPixels32(stopped.GetPixels32());
                    Directory.CreateDirectory(_dir);
                    File.WriteAllBytes(Path.Combine(_dir, "walk-stopped.png"), rgb.EncodeToPNG());
                    Destroy(rgb); Destroy(stopped);
                    Finish(false, _error);
                    yield break;
                }
            }
            // lane B43: --battle=F,G,N starts that battle where the walk ended and measures in it
            if (GameSettings.Arg("battle") is { } battle)
            {
                Stage("room-anim battle", 60, "the requested battle");
                var parts = battle.Split(',');
                if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); yield break; }
                if (host.Game?.RequestBattle(field, group, formation) != true) { Finish(false, $"could not ask for battle {battle}"); yield break; }
                Debug.Log($"ffx selftest room-anim: battle {battle} asked in {Where(host)}");
                _battle = true;
                while (!Late() && host.View.Current is not { World: { Battle: true } }) yield return null;
                // the battle's opening camera sweep
                for (float t = 0; t < GameSettings.Int("room-anim-battle-wait", 6); t += Time.unscaledDeltaTime) yield return null;
            }
            while (!Late() && (!Settled(host) || StateView3D.Instance?.ModelsPending != 0)) yield return null;
            // the room's texture animations: their frames' textures are read after the room is shown
            _animations.Clear();
            if (StateView3D.Instance is { } world)
            {
                if (world.LayerAnimations is { } layers) _animations.Add(("2D", layers));
                if (world.MapAnimations is { } map) _animations.Add(("3D", map));
            }
            while (!Late() && _animations.Exists(a => a.Set.Loading)) yield return null;
            if (Late()) { Finish(false, $"timed out before the room settled: {Where(host)}"); yield break; }
            foreach (var (kind, set) in _animations)
            {
                var text = new StringBuilder($"ffx selftest room-anim: {kind} texture animations, {set.Loaded} of {set.Total} frame texture(s) read:");
                foreach (var a in set.Animations) text.Append($"\n  {a.Name}: {a.Frames.Length} frames on {a.Materials.Count} material(s), first {a.Frames[0]}");
                Debug.Log(text.ToString());
            }
            foreach (var overlay in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            Directory.CreateDirectory(_dir);
            float seconds = GameSettings.Int("room-anim-seconds", 5);
            Stage("room-anim measurements", Math.Max(30, seconds * 8 + 60), "the room animation measurements");
            // a clip: every rendered frame of the last stretch at a 60 fps cap (their pixels are kept until the end)
            int shots = Mathf.Clamp(GameSettings.Int("room-anim-shots", 6), 0, 600);
            var summary = new StringBuilder();
            // lane B43: --room-anim-speeds=1,4 measures each cap at each game speed (default: the speed it runs at)
            var speeds = new List<double>();
            foreach (var word in (GameSettings.Arg("room-anim-speeds") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0) speeds.Add(v);
            if (speeds.Count == 0) speeds.Add(0);
            _rates.Clear();
            _fallTakenFrames = 0;
            _fallTakenDraws = 0;
            foreach (double speed in speeds)
                foreach (var word in (GameSettings.Arg("room-anim-fps") ?? "30,144").Split(','))
                {
                    if (!int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps)) continue;
                    if (speed > 0) host.Game!.SetSpeed(speed);
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = fps > 0 ? fps : -1;
                    float settle = speeds[0] > 0 ? 2.5f : 1.5f;
                    for (float t = 0; t < settle; t += Time.unscaledDeltaTime) yield return null;
                    yield return Measure(host, fps, seconds, shots, summary, speed);
                }
            if (speeds[0] > 0) host.Game!.SetSpeed(1);
            string? rateError = AlwaysAtOneRates(summary);
            int expect = GameSettings.Int("room-anim-expect-frames", 0);
            if (expect > 0 && _animations.Count > 0)
            {
                Stage("room-anim held", 30, "the texture animations to hold and resume");
                yield return Held(host, summary);
            }
            string why = $"{Where(host)}:{summary} {_meshWarnings} refused mesh upload(s) since the start";
            if (expect > 0 && _mostFrames < expect)
            { Finish(false, $"no texture animation showed {expect} frames (the most was {_mostFrames}); {why}"); yield break; }
            if (expect > 0 && !_heldOk) { Finish(false, $"the texture animations did not stop and go on with the game; {why}"); yield break; }
            int expectMap = GameSettings.Int("room-anim-expect-map", 0);
            if (expectMap > 0 && _mapChanges < expectMap)
            { Finish(false, $"the minimap's materials took another texture {_mapChanges} time(s) at most, not {expectMap} (is --minimap=on, and is an animated surface on the map?); {why}"); yield break; }
            if (rateError != null) { Finish(false, $"{rateError}; {why}"); yield break; }
            Finish(_meshWarnings == 0, why);
        }

        /// <summary>
        /// The texture animations run on the game's clock: with the game held at its frame boundary no frame changes,
        /// and they go on once it is let go.
        /// </summary>
        private IEnumerator Held(GameHost host, StringBuilder summary)
        {
            var all = new List<TextureAnimations.Animation>();
            foreach (var (_, set) in _animations) all.AddRange(set.Animations);
            var last = new int[all.Count];
            bool Changed()
            {
                bool changed = false;
                for (int i = 0; i < all.Count; i++) { changed |= all[i].Shown != last[i]; last[i] = all[i].Shown; }
                return changed;
            }
            static double Now() => Time.realtimeSinceStartupAsDouble;
            host.HoldPause(this, true);
            double from = Now();
            while (host.Game is { IsPaused: false } && Now() - from < 3) yield return null;
            bool parked = host.Game is { IsPaused: true };
            // the park's last update is shown a frame or two later
            for (from = Now(); Now() - from < .3;) yield return null;
            Changed();
            long update = host.View.Current?.Update ?? 0;
            int during = 0;
            for (from = Now(); Now() - from < 1.5;) { yield return null; if (Changed()) during++; }
            long updates = (host.View.Current?.Update ?? 0) - update;
            host.HoldPause(this, false);
            bool again = false;
            for (from = Now(); Now() - from < 5 && !again;) { yield return null; again = Changed(); }
            _heldOk = parked && during == 0 && updates == 0 && again;
            summary.Append($" held for 1.5 s (parked {parked}): {during} change(s) of a frame over {updates} game update(s); let go: ")
                .Append(again ? $"a frame changed after {Now() - from:F2} s;" : "no frame changed in 5 s;");
        }

        // lane B43: per measurement at a speed, the always-1x effects' clock (ticks a wall second) and the game's
        private readonly List<(double Speed, int Fps, double Listed, double Game)> _rates = new();
        // lane B267: listed always-1x draws taken by Remastered falling-water across measurements
        private int _fallTakenFrames, _fallTakenDraws;
        // lane B423 (--room-anim-atone-log): the first measurement where a held light's draw went to the game's clock
        private string? _heldAtGameSpeed;

        /// <summary>
        /// Lane B43: the always-1x list's effects advance 30 game ticks a wall second at every speed (the game's own
        /// clock at 1x), within 10% of the 1x measurement at the same cap, while the game's clock runs at its speed.
        /// Null when it holds or nothing was measured at two speeds.
        /// </summary>
        private string? AlwaysAtOneRates(StringBuilder summary)
        {
            if (_rates.Count == 0)
            {
                if (_fallTakenFrames > 0)
                {
                    summary.Append(FormattableString.Invariant(
                        $" always-1x: {_fallTakenDraws} listed draw(s) across {_fallTakenFrames} frame(s) taken by falling-water (use --falling-water=classic to test the always-1x clock);"));
                    return null;
                }
                return GameSettings.Arg("room-anim-speeds") != null && AlwaysAtOne.On
                    ? "no always-1x effect was drawn in any measurement (is the room's effect on the list?)" : null;
            }
            var text = new StringBuilder(" always-1x:");
            string? error = null;
            foreach (var r in _rates)
            {
                text.Append(FormattableString.Invariant($" x{r.Speed:0.##}@{r.Fps} listed {r.Listed:F1} ticks/s, game {r.Game:F1} ticks/s;"));
                var one = _rates.Find(o => o.Speed == 1 && o.Fps == r.Fps);
                if (one.Speed != 1 || r.Speed == 1 || !AlwaysAtOne.On) continue;
                if (Math.Abs(r.Listed - one.Listed) > .1 * one.Listed)
                    error ??= FormattableString.Invariant($"the always-1x effects advanced {r.Listed:F1} ticks a second at x{r.Speed:0.##} and {one.Listed:F1} at x1 (cap {r.Fps})");
                if (r.Game < (1 + .8 * (r.Speed - 1)) * one.Game)
                    error ??= FormattableString.Invariant($"the game's clock ran {r.Game:F1} ticks a second at x{r.Speed:0.##} (x1: {one.Game:F1}): the speed did not take");
            }
            summary.Append(text);
            return error ?? _heldAtGameSpeed;
        }

        /// <summary>A sum over the game's light values (the scene's colour scale, ambient, fog and character lights): one
        /// that changes while nothing else does is a light animation.</summary>
        private static double LookSum(Api.Look l)
        {
            double sum = l.ColourScale.x + l.ColourScale.y * 3 + l.ColourScale.z * 7 + l.Ambient.x + l.Ambient.y * 3 + l.Ambient.z * 7
                + l.FogColour.x + l.FogColour.y + l.FogColour.z + l.FogNear * 1e-3 + l.FogFar * 1e-3
                + l.CharacterAmbient.x + l.CharacterAmbient.y * 3 + l.CharacterAmbient.z * 7;
            foreach (var light in l.Lights) sum += light.Colour.x * 11 + light.Colour.y * 13 + light.Colour.z * 17 + light.Level * 19;
            return sum;
        }

        /// <summary>The game ticks of snapshot update <paramref name="update"/>, while the native record still has it (NaN: not).</summary>
        private static double TicksAt(GameHost host, long update)
        {
            var s = host.Game?.State;
            if (s == null) return double.NaN;
            for (int i = 0; i < s.SnapshotUpdates.Length && i < s.SnapshotTicks.Length; i++)
                if (s.SnapshotUpdates[i] == update) return s.SnapshotTicks[i];
            return double.NaN;
        }

        private static (int Draws, double Sum) ListedSum(EffectDrawView draw) => draw.AtOneShown();

        /// <summary>The game's logic ticks at the newest snapshot the native record holds.</summary>
        private static double LastTicks(GameHost host)
        {
            var t = host.Game?.State.SnapshotTicks;
            return t is { Length: > 0 } ? t[t.Length - 1] : 0;
        }

        private bool Settled(GameHost host) => host.View.Current is { } s && (s.World.PlayerControl || InBattle(s)) && !s.World.MapChange
            && (s.World.Level.StartsWith("/map/", StringComparison.Ordinal) || InBattle(s) && s.World.Level.StartsWith("/btlmap/", StringComparison.Ordinal))
            && StateView3D.Instance?.MapLevel == s.World.Level;

        // lane B43: --room-anim-battle measures a battle the run starts in (a --loadpack in a battle), --battle=F,G,N one
        // it asks for: no control, no walk
        private static readonly bool BattleOk = GameSettings.Flag("room-anim-battle");
        private bool _battle;
        private bool InBattle(Api.Snapshot s) => (BattleOk || _battle) && s.World.Battle;

        private static string Where(GameHost host) => host.View.Current is { } s
            ? $"map 0x{s.World.Map:x} {s.World.Level} story {s.World.Story} control {s.World.PlayerControl}" : "no snapshot";

        private static bool Number(string text, out int value) => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(text.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
            : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        // ---- the measurement -----------------------------------------------------------------------------------------

        private IEnumerator Measure(GameHost host, int fps, float seconds, int shots, StringBuilder summary, double speed = 0)
        {
            var kept = new List<Texture2D>();
            var cells = new double[Columns * Rows];
            // lane B43: a run at several speeds labels its files by speed too
            string label = speed > 0 ? FormattableString.Invariant($"x{speed:0.##}-fps{fps}") : $"fps-{fps}";
            var csv = new StringBuilder("frame,time,dt,update,decoded,alpha,revision,capture_update,capture_draws,capture_vertices,capture_sum,glow_after,shown_draws,shown_textured,pan,shift_x,shift_y,tex_frames,game_time,look,listed_draws,listed_sum,listed_source,listed_ticks");
            for (int i = 0; i < cells.Length; i++) csv.Append(",c").Append(i);
            csv.Append('\n');
            // per texture animation: the frames it showed, and how often the frame shown changed
            var seen = new List<(TextureAnimations.Animation Animation, HashSet<int> Frames)>();
            foreach (var (_, set) in _animations)
                foreach (var a in set.Animations) seen.Add((a, new HashSet<int>()));
            var last = new int[seen.Count];
            int changes = 0;
            var draw = EffectsRuntime.Instance?.Draw;
            if (draw != null) Describe(draw, fps);
            // a picture read back every frame holds the frame rate down: --room-anim-picture-every=N reads every Nth
            int every = Mathf.Max(GameSettings.Int("room-anim-picture-every", 1), 1);
            // a clip's pictures are kept until the end: every Nth pixel each way keeps hundreds of them small
            int scale = Mathf.Clamp(GameSettings.Int("room-anim-shot-scale", 1), 1, 8);
            int frames = 0, empty = 0, behind = 0, warnings = _meshWarnings;
            // with --minimap=on: how often the minimap's own materials took an animation's frame
            int mapBefore = MapView.Instance?.TextureChanges ?? 0;
            double start = Time.realtimeSinceStartupAsDouble;
            long firstUpdate = host.View.Current?.Update ?? 0;
            // lane B43: the game's clock, its light values, and the always-1x list's effects (what they show and the game
            // ticks they have advanced by, AlwaysAtOne)
            double firstTime = host.View.Current?.GameTime ?? 0, firstTicks = LastTicks(host);
            double lastLook = double.NaN, lastListed = double.NaN;
            int lookChanges = 0, listedChanges = 0, listedFrames = 0, fallTakenFrames = 0, fallTakenDraws = 0;
            double listedFrom = draw?.AtOneTicks ?? 0; long lastSource = draw?.AtOneSource ?? 0;
            int sourceChanges = 0, jumpsFrom = draw?.AtOneJumps ?? 0, prevJumps = jumpsFrom;
            // the source state's game ticks, played forward (steps between consecutive non-jump states, even when a
            // busy headless x4 update folds >10 ticks)
            double sourceTicks = 0, lastSourceTicks = double.NaN;
            bool probe = GameSettings.Flag("room-anim-probe");
            var probeStats = probe ? new Dictionary<string, EffectProbe>(StringComparer.Ordinal) : null;
            uint probeLastUpdate = 0;
            var objIds = ParseObjectIds(GameSettings.Arg("room-anim-objects"));
            var objCsv = objIds.Count > 0 ? new StringBuilder("frame,wall_s,update,alpha,speed,obj_id,mesh,drawn,interp,game_ex,game_ey,game_ez,drawn_ex,drawn_ey,drawn_ez,ang_diff_deg,game_px,game_py,game_pz,drawn_px,drawn_py,drawn_pz,w0,w1,w2,w3,w4,w5,w6,w7,w11\n") : null;
            var camHold = ApplyRoomAnimCam(gameObject);
            var listedTrace = new List<(double T, double Val)>(512);
            // lane B423: --room-anim-atone-log logs once a wall second what the always-1x clock holds
            bool atoneLog = GameSettings.Flag("room-anim-atone-log");
            int atoneSecond = -1, leakFrames = 0, leakDraws = 0;
            while (Time.realtimeSinceStartupAsDouble - start < seconds || kept.Count < shots)
            {
                yield return new WaitForEndOfFrame();
                bool keep = Time.realtimeSinceStartupAsDouble - start >= seconds;
                if (keep || frames % every == 0)
                {
                    var picture = ScreenCapture.CaptureScreenshotAsTexture();
                    Brightness(picture, cells);
                    if (keep) kept.Add(scale > 1 ? Smaller(picture, scale) : picture);
                    if (!keep || scale > 1) Destroy(picture);
                }
                else Array.Clear(cells, 0, cells.Length);
                var s = host.View.Current;
                var capture = draw?.Capture;
                double sum = 0;
                if (capture != null)
                    for (int i = 0; i < capture.VertexCount; i++)
                        sum += capture.Colours[i].a + capture.Colours[i].r + capture.Positions[i].y * .001;
                if (draw != null && draw.Shown.Draws == 0) empty++;
                if (capture != null && s != null && capture.Update < s.Update) behind++;
                if (probeStats != null && draw != null && capture != null && capture.Update != probeLastUpdate)
                {
                    probeLastUpdate = capture.Update;
                    SampleEffects(draw, capture, Time.realtimeSinceStartupAsDouble - start, probeStats);
                }
                csv.Append(frames).Append(',').Append((Time.realtimeSinceStartupAsDouble - start).ToString("F4", CultureInfo.InvariantCulture))
                    .Append(',').Append(Time.unscaledDeltaTime.ToString("F4", CultureInfo.InvariantCulture))
                    .Append(',').Append(s?.Update ?? 0).Append(',').Append(host.View.Decoded)
                    .Append(',').Append(host.View.Alpha.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(',').Append(draw?.Revision ?? -1).Append(',').Append(capture?.Update ?? 0)
                    .Append(',').Append(capture?.Draws.Count ?? -1).Append(',').Append(capture?.VertexCount ?? -1)
                    .Append(',').Append(sum.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(',').Append(capture?.GlowAfterMain == true ? 1 : 0)
                    .Append(',').Append(draw?.Shown.Draws ?? -1).Append(',').Append(draw?.Shown.Textured ?? -1)
                    .Append(',').Append((s?.Camera.Pan ?? 0).ToString("F5", CultureInfo.InvariantCulture))
                    .Append(',').Append((s?.Camera.ShiftX ?? 0).ToString("F5", CultureInfo.InvariantCulture))
                    .Append(',').Append((s?.Camera.ShiftY ?? 0).ToString("F5", CultureInfo.InvariantCulture)).Append(',');
                // the frame each texture animation's materials show (-1: their own texture), '|' between them
                for (int i = 0; i < seen.Count; i++)
                {
                    int shown = seen[i].Animation.Shown;
                    if (i > 0) csv.Append('|');
                    csv.Append(shown);
                    if (shown >= 0) seen[i].Frames.Add(shown);
                    if (frames > 0 && shown != last[i]) changes++;
                    last[i] = shown;
                }
                double look = s != null ? LookSum(s.Look) : 0;
                if (frames > 0 && look != lastLook) lookChanges++;
                lastLook = look;
                if (atoneLog && draw != null)
                {
                    var hold = draw.AtOneHoldForTest();
                    if (hold.AtGameSpeed > 0) { leakFrames++; leakDraws += hold.AtGameSpeed; }
                    int second = (int)(Time.realtimeSinceStartupAsDouble - start);
                    if (second != atoneSecond)
                    {
                        atoneSecond = second;
                        Debug.Log(FormattableString.Invariant(
                            $"ffx selftest room-anim at-one [{label}] t={second}s: active {draw.AtOneActive}, rule {hold.Rule} effect(s), program places {hold.Places} ({hold.HeldPlaces} held), unowned draws {hold.Unowned} ({hold.UnownedHeldProgs} of a held program, {hold.AtGameSpeed} at game speed); frames so far with a leak {leakFrames} ({leakDraws} draws); clock starts {draw.AtOneRestartsForTest.Starts}, emptied {draw.AtOneRestartsForTest.EmptyResets}, jumps {draw.AtOneJumps}"));
                    }
                }
                var (listedDraws, listedSum) = draw != null ? ListedSum(draw) : (0, 0.0);
                if (listedDraws > 0)
                {
                    listedFrames++;
                    listedTrace.Add((Time.realtimeSinceStartupAsDouble - start, listedSum));
                }
                int fallTaken = draw != null ? draw.AtOneFallTaken() : 0;
                if (fallTaken > 0) { fallTakenFrames++; fallTakenDraws += fallTaken; }
                if (frames > 0 && listedSum != lastListed) listedChanges++;
                lastListed = listedSum;
                long source = draw?.AtOneSource ?? 0;
                if (frames > 0 && source != lastSource) sourceChanges++;
                double st = draw?.AtOneSourceTicks ?? double.NaN;
                int curJumps = draw?.AtOneJumps ?? prevJumps;
                if (!double.IsNaN(st) && !double.IsNaN(lastSourceTicks) && curJumps == prevJumps && st > lastSourceTicks && st - lastSourceTicks <= 30) sourceTicks += st - lastSourceTicks;
                prevJumps = curJumps;
                if (!double.IsNaN(st)) lastSourceTicks = st;
                lastSource = source;
                csv.Append(',').Append((s?.GameTime ?? 0).ToString("F4", CultureInfo.InvariantCulture))
                    .Append(',').Append(look.ToString("R", CultureInfo.InvariantCulture))
                    .Append(',').Append(listedDraws).Append(',').Append(listedSum.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(',').Append(source).Append(',').Append(draw?.AtOneTicks ?? 0);
                foreach (double c in cells) csv.Append(',').Append(c.ToString("F2", CultureInfo.InvariantCulture));
                csv.Append('\n');
                if (objCsv != null && s != null && StateView3D.Instance is { } sv)
                    SampleObjects(objCsv, frames, Time.realtimeSinceStartupAsDouble - start, s, host.View.Alpha, speed, sv, objIds);
                frames++;
            }
            if (camHold != null) camHold.Hold = null;
            if (objCsv != null) File.WriteAllText(Path.Combine(_dir, $"{label}-objects.csv"), objCsv.ToString());
            double elapsed = Time.realtimeSinceStartupAsDouble - start;
            long updates = (host.View.Current?.Update ?? 0) - firstUpdate;
            File.WriteAllText(Path.Combine(_dir, $"{label}.csv"), csv.ToString());
            for (int i = 0; i < kept.Count; i++)
            {
                // the classic intermediate alpha is a blend channel, not the picture's transparency
                var rgb = new Texture2D(kept[i].width, kept[i].height, TextureFormat.RGB24, false);
                rgb.SetPixels32(kept[i].GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(Path.Combine(_dir, $"{label}-frame-{i}.png"), rgb.EncodeToPNG());
                Destroy(rgb); Destroy(kept[i]);
            }
            int most = 0;
            foreach (var (_, shownFrames) in seen) most = Mathf.Max(most, shownFrames.Count);
            _mostFrames = Mathf.Max(_mostFrames, most);
            double gameSeconds = (host.View.Current?.GameTime ?? 0) - firstTime, ticks = LastTicks(host) - firstTicks;
            double listedTicks = (draw?.AtOneTicks ?? 0) - listedFrom;
            // the listed effects' clock: game ticks they advanced by per wall second (30 at 1x)
            double listedRate = sourceTicks / elapsed, headRate = listedTicks / elapsed;
            int jumps = (draw?.AtOneJumps ?? 0) - jumpsFrom;
            _fallTakenFrames += fallTakenFrames;
            _fallTakenDraws += fallTakenDraws;
            if (speed > 0 && listedFrames > frames / 2) _rates.Add((speed, fps, listedRate, gameSeconds * 30 / elapsed));
            string takenNote = fallTakenFrames > 0
                ? FormattableString.Invariant($" ({fallTakenDraws} draw(s) in {fallTakenFrames} frame(s) taken by falling-water)")
                : "";
            double flickerPeriod = EstimatePeriodSeconds(listedTrace);
            string periodNote = flickerPeriod > 0
                ? FormattableString.Invariant($" flicker period {flickerPeriod:F2} s ({1.0 / flickerPeriod:F2} Hz),")
                : "";
            // lane B423: a long measurement's period per 10 s window (a lapse a few seconds in shows here), and the
            // frames where an always-1x effect's draw went to the game's clock
            if (atoneLog)
            {
                var windows = new StringBuilder();
                for (double w0 = 0; w0 + 5 <= elapsed; w0 += 10)
                {
                    var part = listedTrace.FindAll(p => p.T >= w0 && p.T < w0 + 10);
                    double p = EstimatePeriodSeconds(part);
                    windows.Append(FormattableString.Invariant($" {w0:F0}-{w0 + 10:F0}s {(p > 0 ? p.ToString("F2", CultureInfo.InvariantCulture) : "-")}"));
                }
                periodNote += FormattableString.Invariant($" period by 10 s:{windows}, frames with an always-1x draw at game speed {leakFrames} ({leakDraws} draws),");
                if (leakFrames > 0)
                    _heldAtGameSpeed ??= FormattableString.Invariant(
                        $"{leakDraws} draw(s) of a held light went to the game's clock in {leakFrames} frame(s) at x{speed:0.##} (cap {fps})");
            }
            string line = FormattableString.Invariant($" {(speed > 0 ? $"x{speed:0.##} " : "")}speed running {host.Game?.RunningSpeed:0.##}, game clock {gameSeconds / elapsed:F2} s a second, {ticks:F0} logic ticks ({(updates > 0 ? ticks / updates : 0):F2} an update), light values changed {lookChanges} time(s), always-1x effects drawn in {listedFrames} frame(s){takenNote},{periodNote} changed {listedChanges} time(s), {sourceChanges} source change(s), the source's game ticks {listedRate:F1} a second (head {headRate:F1}), {jumps} jump(s) to the newest;")
                + $" cap {fps}: {frames} frames in {elapsed:F2} s ({frames / elapsed:F1} fps), {updates} game updates, {empty} frame(s) with no effect drawn, {behind} with a capture older than the update shown, {_meshWarnings - warnings} refused mesh upload(s), "
                + $"{seen.Count} texture animation(s) (the most frames one showed: {most}; {changes} change(s) of a frame);";
            if (MapView.Instance is { Showing: true } map)
            {
                int mapChanges = map.TextureChanges - mapBefore;
                _mapChanges = Mathf.Max(_mapChanges, mapChanges);
                line += $" the minimap's materials took another texture {mapChanges} time(s);";
            }
            summary.Append(line);
            Debug.Log($"ffx selftest room-anim:{line} {Path.Combine(_dir, $"{label}.csv")}");
            if (probeStats != null) LogEffectProbe(label, elapsed, probeStats, seen);
        }

        private sealed class EffectProbe
        {
            public int Samples, MinDraws = int.MaxValue, MaxDraws, MinVerts = int.MaxValue, MaxVerts;
            public int AddDraws, AlphaDraws, SubDraws, PosChanged, UvChanged, ColChanged;
            public bool HasFirst;
            public Vector3 FirstCentroid, LastCentroid;
            public float MaxDrift, MaxCentroidStep, MaxSpanXZ, MaxSpanY;
            public double LastUvSum, LastColSum;
            public readonly List<(double T, double Lum)> Trace = new();
            public readonly HashSet<string> Textures = new(StringComparer.Ordinal);
        }

        private static void SampleEffects(EffectDrawView draw, EffectDrawView.Frame capture, double t, Dictionary<string, EffectProbe> stats)
        {
            var perId = new Dictionary<string, (int Draws, int Verts, int Add, int Alpha, int Sub, Vector3 SumP, Vector3 MinP, Vector3 MaxP, double Lum, double UvSum, double ColSum, HashSet<string> Tex)>(StringComparer.Ordinal);
            int vLimit = Math.Min(capture.Positions.Length, capture.Colours.Length);
            for (int i = 0; i < capture.Draws.Count; i++)
            {
                var d = capture.Draws[i];
                int visible = d.VisibleVertices;
                if (visible <= 0 || d.First < 0) continue;
                string id = draw.IdOf(i) ?? "-";
                if (!perId.TryGetValue(id, out var acc))
                    acc = (0, 0, 0, 0, 0, Vector3.zero, new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), new Vector3(float.MinValue, float.MinValue, float.MinValue), 0, 0, 0, new HashSet<string>(StringComparer.Ordinal));
                var look = EffectDrawView.LookOf(d, capture.Blends);
                bool sub = look.Op == UnityEngine.Rendering.BlendOp.ReverseSubtract || look.Op == UnityEngine.Rendering.BlendOp.Subtract;
                bool add = !sub && ((d.Flags & 2) != 0 || (look.Dst == UnityEngine.Rendering.BlendMode.One && look.Op == UnityEngine.Rendering.BlendOp.Add));
                acc.Draws++;
                if (sub) acc.Sub++; else if (add) acc.Add++; else acc.Alpha++;
                acc.Tex.Add(Path.GetFileName(d.Texture ?? ""));
                int end = Math.Min(d.First + visible, vLimit);
                for (int v = d.First; v < end; v++)
                {
                    var p = capture.Positions[v];
                    var c = capture.Colours[v];
                    if (!EffectDrawView.ValidPoint(p) || EffectDrawView.Unset(c)) continue;
                    acc.Verts++;
                    acc.SumP += p;
                    acc.MinP = Vector3.Min(acc.MinP, p);
                    acc.MaxP = Vector3.Max(acc.MaxP, p);
                    double lum = (0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b) * c.a;
                    acc.Lum += lum;
                    acc.ColSum += c.r + c.g * 2.0 + c.b * 3.0 + c.a * 5.0;
                    if (v < capture.Uvs.Length) acc.UvSum += capture.Uvs[v].x + capture.Uvs[v].y * 7.0;
                }
                perId[id] = acc;
            }
            foreach (var kv in perId)
            {
                if (!stats.TryGetValue(kv.Key, out var st)) stats[kv.Key] = st = new EffectProbe();
                var a = kv.Value;
                st.Samples++;
                if (a.Draws < st.MinDraws) st.MinDraws = a.Draws;
                if (a.Draws > st.MaxDraws) st.MaxDraws = a.Draws;
                if (a.Verts < st.MinVerts) st.MinVerts = a.Verts;
                if (a.Verts > st.MaxVerts) st.MaxVerts = a.Verts;
                st.AddDraws += a.Add; st.AlphaDraws += a.Alpha; st.SubDraws += a.Sub;
                foreach (var tx in a.Tex) st.Textures.Add(tx);
                if (a.Verts > 0)
                {
                    Vector3 c = a.SumP / a.Verts;
                    float sx = a.MaxP.x - a.MinP.x, sy = a.MaxP.y - a.MinP.y, sz = a.MaxP.z - a.MinP.z;
                    float sxz = Mathf.Sqrt(sx * sx + sz * sz);
                    if (sxz > st.MaxSpanXZ) st.MaxSpanXZ = sxz;
                    if (sy > st.MaxSpanY) st.MaxSpanY = sy;
                    if (!st.HasFirst) { st.HasFirst = true; st.FirstCentroid = st.LastCentroid = c; }
                    else
                    {
                        float drift = Vector3.Distance(c, st.FirstCentroid);
                        float step = Vector3.Distance(c, st.LastCentroid);
                        if (drift > st.MaxDrift) st.MaxDrift = drift;
                        if (step > st.MaxCentroidStep) st.MaxCentroidStep = step;
                        if (step > 0.01f) st.PosChanged++;
                        st.LastCentroid = c;
                    }
                }
                if (st.Samples > 1)
                {
                    if (Math.Abs(a.UvSum - st.LastUvSum) > 1e-3) st.UvChanged++;
                    if (Math.Abs(a.ColSum - st.LastColSum) > 1e-3) st.ColChanged++;
                }
                st.LastUvSum = a.UvSum;
                st.LastColSum = a.ColSum;
                st.Trace.Add((t, a.Lum));
            }
        }

        private static void LogEffectProbe(string label, double elapsed, Dictionary<string, EffectProbe> stats,
            List<(TextureAnimations.Animation Animation, HashSet<int> Frames)> texAnims)
        {
            var sb = new StringBuilder();
            sb.Append($"ffx selftest room-anim probe [{label}] ({elapsed:F2}s):");
            foreach (var kv in new SortedDictionary<string, EffectProbe>(stats, StringComparer.Ordinal))
            {
                var st = kv.Value;
                double mean = 0, min = double.MaxValue, max = double.MinValue;
                foreach (var p in st.Trace) { mean += p.Lum; if (p.Lum < min) min = p.Lum; if (p.Lum > max) max = p.Lum; }
                if (st.Trace.Count > 0) mean /= st.Trace.Count;
                double varSum = 0;
                int crossings = 0;
                for (int i = 0; i < st.Trace.Count; i++)
                {
                    double d = st.Trace[i].Lum - mean;
                    varSum += d * d;
                    if (i > 0 && (st.Trace[i - 1].Lum - mean) * d < 0) crossings++;
                }
                double cv = st.Trace.Count > 1 && mean > 1e-6 ? Math.Sqrt(varSum / st.Trace.Count) / mean : 0;
                double hz = elapsed > 0 && crossings >= 2 ? crossings / (2.0 * elapsed) : 0;
                double period = hz > 0 ? 1.0 / hz : 0;
                sb.Append(FormattableString.Invariant(
                    $"\n  fx {kv.Key}: samples={st.Samples} draws={st.MinDraws}..{st.MaxDraws} verts={st.MinVerts}..{st.MaxVerts} add/alp/sub={st.AddDraws}/{st.AlphaDraws}/{st.SubDraws} drift={st.MaxDrift:F2} step={st.MaxCentroidStep:F2} posChg={st.PosChanged} colChg={st.ColChanged} uvChg={st.UvChanged} span=({st.MaxSpanXZ:F1},{st.MaxSpanY:F1}) lum={min:F2}..{max:F2} mean={mean:F2} cv={cv:F3} hz={hz:F2} period={period:F2}s tex=[{string.Join(",", st.Textures)}]"));
            }
            foreach (var (a, frames) in texAnims)
                sb.Append(FormattableString.Invariant($"\n  texanim {a.Name}: frames={a.Frames.Length} playing={a.Playing} shownUnique={frames.Count} rate={a.Rate:F2}/s"));
            Debug.Log(sb.ToString());
        }

        /// <summary>
        /// Lane B331: estimates the fundamental real-time oscillation period (in seconds) of a sampled trace via
        /// uniform-grid autocorrelation over [0.20 s, min(3.5 s, span/2)]. Returns 0 when no periodic oscillation exists.
        /// </summary>
        private static double EstimatePeriodSeconds(List<(double T, double Val)> trace)
        {
            if (trace.Count < 20) return 0;
            double t0 = trace[0].T, t1 = trace[trace.Count - 1].T;
            double span = t1 - t0;
            if (span < 0.8) return 0;
            const double step = 1.0 / 30.0;
            int n = Math.Min((int)(span / step) + 1, 600);
            if (n < 24) return 0;
            var grid = new double[n];
            int src = 0;
            double mean = 0;
            for (int i = 0; i < n; i++)
            {
                double t = t0 + i * step;
                while (src + 1 < trace.Count && trace[src + 1].T < t) src++;
                if (src + 1 < trace.Count && trace[src + 1].T > trace[src].T)
                {
                    double w = (t - trace[src].T) / (trace[src + 1].T - trace[src].T);
                    grid[i] = trace[src].Val + (trace[src + 1].Val - trace[src].Val) * Math.Clamp(w, 0.0, 1.0);
                }
                else grid[i] = trace[src].Val;
                mean += grid[i];
            }
            mean /= n;
            double var0 = 0;
            for (int i = 0; i < n; i++) { grid[i] -= mean; var0 += grid[i] * grid[i]; }
            if (var0 <= 1e-9) return 0;

            int minLag = Math.Max(6, (int)(0.20 / step));
            int maxLag = Math.Min(n / 2, (int)(3.5 / step));
            if (maxLag <= minLag + 2) return 0;
            var ac = new double[maxLag + 1];
            for (int lag = 0; lag <= maxLag; lag++)
            {
                double s = 0, a = 0, b = 0;
                int m = n - lag;
                for (int i = 0; i < m; i++) { s += grid[i] * grid[i + lag]; a += grid[i] * grid[i]; b += grid[i + lag] * grid[i + lag]; }
                ac[lag] = a > 1e-12 && b > 1e-12 ? s / Math.Sqrt(a * b) : 0;
            }
            // Find the first local peak with strong positive correlation after the autocorrelation dips below 0.35.
            bool dipped = false;
            int bestLag = 0;
            double bestVal = 0.35;
            for (int lag = minLag; lag < maxLag; lag++)
            {
                if (ac[lag] < 0.35) dipped = true;
                if (!dipped) continue;
                if (ac[lag] > bestVal && ac[lag] >= ac[lag - 1] && ac[lag] >= ac[lag + 1])
                {
                    bestVal = ac[lag];
                    bestLag = lag;
                    break;
                }
            }
            if (bestLag > 0) return bestLag * step;
            // Fallback: mean-crossing period on a 3-point smoothed trace.
            int crossings = 0;
            double prev = (grid[0] + grid[1] + grid[2]) / 3.0;
            for (int i = 2; i + 1 < n; i++)
            {
                double cur = (grid[i - 1] + grid[i] + grid[i + 1]) / 3.0;
                if (prev * cur < 0) crossings++;
                prev = cur;
            }
            return crossings >= 2 ? (2.0 * span) / crossings : 0;
        }

        /// <summary>Where a screenshot's colours are in a pixel: it is RGB24 or RGBA32 (ARGB32 and BGRA32 put them elsewhere).</summary>
        private static (int R, int G, int B) Channels(TextureFormat format) =>
            format == TextureFormat.ARGB32 ? (1, 2, 3) : format == TextureFormat.BGRA32 ? (2, 1, 0) : (0, 1, 2);

        /// <summary>Every <paramref name="scale"/>th pixel of the picture each way, without its alpha.</summary>
        private static Texture2D Smaller(Texture2D picture, int scale)
        {
            var raw = picture.GetRawTextureData<byte>();
            int width = picture.width, height = picture.height, size = raw.Length / Mathf.Max(width * height, 1);
            var (r, g, b) = Channels(picture.format);
            int w = Mathf.Max(width / scale, 1), h = Mathf.Max(height / scale, 1);
            var bytes = new byte[w * h * 3];
            if (size >= 3)
                for (int y = 0, to = 0; y < h; y++)
                    for (int x = 0, at = y * scale * width * size; x < w; x++, at += scale * size)
                    { bytes[to++] = raw[at + r]; bytes[to++] = raw[at + g]; bytes[to++] = raw[at + b]; }
            var small = new Texture2D(w, h, TextureFormat.RGB24, false);
            // read back from its own memory when it is written out: never uploaded
            small.SetPixelData(bytes, 0);
            return small;
        }

        /// <summary>The picture's mean brightness (0..255) per cell of the grid, from every second pixel each way.</summary>
        private static void Brightness(Texture2D picture, double[] cells)
        {
            var raw = picture.GetRawTextureData<byte>();
            int width = picture.width, height = picture.height, size = raw.Length / Mathf.Max(width * height, 1);
            var (r, g, b) = Channels(picture.format);
            for (int cy = 0; cy < Rows; cy++)
                for (int cx = 0; cx < Columns; cx++)
                {
                    int x0 = cx * width / Columns, x1 = (cx + 1) * width / Columns, y0 = cy * height / Rows, y1 = (cy + 1) * height / Rows;
                    long total = 0;
                    int n = 0;
                    if (size >= 3)
                        for (int y = y0; y < y1; y += 2)
                            for (int x = x0, at = (y * width + x0) * size; x < x1; x += 2, at += 2 * size, n++)
                                total += raw[at + r] * 2 + raw[at + g] * 5 + raw[at + b];
                    // rows are stored bottom first: cell 0 is the picture's top left
                    cells[(Rows - 1 - cy) * Columns + cx] = n > 0 ? total / (8.0 * n) : 0;
                }
        }

        /// <summary>What the capture shown holds, once per frame rate: each draw's texture, size and place on the screen.</summary>
        private static void Describe(EffectDrawView draw, int fps)
        {
            var capture = draw.Capture;
            var camera = StateView3D.ClassicCamera;
            var text = new StringBuilder($"ffx selftest room-anim: cap {fps}: capture {capture.Update} has {capture.Draws.Count} draw(s), {draw.Shown.Draws} drawn:");
            // lane B43: the effects by id first (draws, vertices, textures), then the first 80 draws
            var ids = new SortedDictionary<string, (int Draws, int Vertices, HashSet<string> Textures)>(StringComparer.Ordinal);
            for (int i = 0; i < capture.Draws.Count; i++)
            {
                string id = draw.IdOf(i) ?? "-";
                if (!ids.TryGetValue(id, out var e)) e = (0, 0, new HashSet<string>());
                e.Textures.Add(Path.GetFileName(capture.Draws[i].Texture ?? ""));
                ids[id] = (e.Draws + 1, e.Vertices + capture.Draws[i].VisibleVertices, e.Textures);
            }
            foreach (var kv in ids)
                text.Append($"\n  id {kv.Key}: {kv.Value.Draws} draw(s), {kv.Value.Vertices} vertices, on the always-1x list {AlwaysAtOne.Effect(kv.Key)}, flicker rule {draw.IsFlickerRuleMatch(kv.Key)}, textures {string.Join(" ", kv.Value.Textures)}");
            for (int i = 0; i < capture.Draws.Count && i < 80; i++)
            {
                var d = capture.Draws[i];
                int visible = d.VisibleVertices;
                Vector2 low = new(float.MaxValue, float.MaxValue), high = new(float.MinValue, float.MinValue);
                float alpha = 0;
                for (int k = d.First; k < d.First + visible; k++)
                {
                    alpha += capture.Colours[k].a;
                    if (camera == null) continue;
                    var p = camera.WorldToScreenPoint(capture.Positions[k]);
                    if (p.z <= 0) continue;
                    low = Vector2.Min(low, new Vector2(p.x, Screen.height - p.y)); high = Vector2.Max(high, new Vector2(p.x, Screen.height - p.y));
                }
                text.Append($"\n  {i}: {draw.IdOf(i) ?? "-"} pass {d.Pass} flags 0x{d.Flags:x} {visible} vertices, mean alpha {(visible > 0 ? alpha / visible : 0):F3}, "
                    + $"x {low.x:F0}..{high.x:F0} y {low.y:F0}..{high.y:F0}, {d.Texture}");
            }
            Debug.Log(text.ToString());
        }

        // ---- walking to another room (after lane map's MapSelfTest.Walk) -----------------------------------------------

        private static Vector3? Player(GameHost host)
        {
            foreach (var actor in host.View.Actors())
                if (actor.Actor.Player) return actor.Root.Origin;
            return null;
        }

        internal IEnumerator Walk(GameHost host, List<int> targets, Func<bool> late)
        {
            _error = null;
            while (!late() && (!Settled(host) || Player(host) == null)) yield return null;
            if (late() || host.View.Current is not { } here || host.Game is not { } game) { _error = $"timed out before the walk: {Where(host)}"; yield break; }
            string from = here.World.Level;
            var data = MapData.Parse(game.ClassicMapGameData(from), here.World.Map);
            MapExit? found = null;
            var leads = new List<string>();
            if (data != null)
                foreach (var e in data.Exits)
                {
                    leads.Add(string.Join("/", e.Maps));
                    if (found == null && Array.Exists(e.Maps, targets.Contains)) found = e;
                }
            if (data?.Walk == null || found is not { } door)
            { _error = $"{from} has no exit to map {string.Join("/", targets)} (its exits lead to {string.Join(", ", leads)})"; yield break; }
            var at = Player(host)!.Value;
            var way = MapRoute.Find(data.Walk, at, door.Middle);
            if (way.Count == 0) { _error = $"no open floor joins the player at {at:F0} to the exit at {door.Middle:F0} in {from}"; yield break; }
            // the trigger is a line to cross: keep going past it
            var through = Flat(door.Middle - (way.Count > 1 ? way[way.Count - 2] : at));
            way.Add(door.Middle + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40);
            Debug.Log($"ffx selftest room-anim: walking {way.Count} step(s) in {from} from {at:F0} to the exit to map {string.Join("/", targets)} at {door.Middle:F0}");
            host.Capture(this, true);
            float side = 1, best = float.MaxValue, dodge = 0;
            double progressed = Time.realtimeSinceStartupAsDouble, tapped = 0, moved = progressed, dodgeUntil = 0, told = 0;
            var last = at;
            int flips = 0, dodges = 0;
            // the walk never presses on at something it cannot pass (a story gate, a person)
            var guard = new WalkGuard();
            string towardsMaps = string.Join("/", targets);
            while (!late() && host.View.Current is { } s && s.World.Level == from && !s.World.MapChange)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.PlayerControl || Player(host) is not { } p)
                {
                    var held = guard.Scene(Time.unscaledDeltaTime);
                    if (held != WalkGuard.Stop.No)
                    { _error = $"{WalkGuard.Why(held)} at {last:F0} in {from} on the way to map {towardsMaps}: {Where(host)}"; break; }
                    // someone speaks on the way: let go, and confirm until control comes back
                    Steer(host, Vector3.zero, side);
                    if (now - tapped > .6 && SelfTestInput.TapIfIdle(host, 0x1c, 2)) tapped = now;
                    progressed = moved = now;
                    yield return null;
                    continue;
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
                if (left < best - 1) { best = left; progressed = now; }
                var stuck = guard.Walking(Time.unscaledDeltaTime, left);
                if (stuck != WalkGuard.Stop.No)
                { _error = $"{WalkGuard.Why(stuck)} at {p:F0} in {from}, step {aim} of {way.Count} on the way to map {towardsMaps}: {Where(host)}"; break; }
                if (Flat(p - last).sqrMagnitude > 1) { last = p; moved = now; }
                if (now >= dodgeUntil && now - moved > .7)
                {
                    // held up by a person or a prop the walk mesh does not know: step round it, one side then the other
                    dodges++;
                    dodge = (dodges % 2 == 1 ? 1 : -1) * Mathf.Min(55 + 10 * (dodges / 2), 110);
                    dodgeUntil = now + .5 + .15 * (dodges / 2);
                    moved = now;
                }
                else if (now - progressed > 2 && flips == 0)
                {
                    // no nearer for two seconds: the keys' left and right may be the other way round here. Tried
                    // once, and the stall guard counts again from where that left the player.
                    flips = 1; side = -side; best = float.MaxValue; progressed = now;
                    guard.Again(left);
                }
                if (now - told > 3) { told = now; Debug.Log($"ffx selftest room-anim: at {p:F0}, step {aim} of {way.Count}, {towards.magnitude:F0} to it, {dodges} step(s) round something"); }
                Steer(host, now < dodgeUntil ? Quaternion.Euler(0, dodge, 0) * towards : towards, side);
                yield return null;
            }
            Steer(host, Vector3.zero, side);
            host.Capture(this, false);
            if (_error != null) yield break;
            double arrive = Time.realtimeSinceStartupAsDouble, since = arrive;
            (string Level, int Story) seen = ("", -1);
            while (!late() && !(Settled(host) && host.View.Current!.World.Level != from))
            {
                // a scene on the way in may go through rooms and story points; one that stands still does not end
                if (host.View.Current is { } w && (w.World.Level, (int)w.World.Story) != seen)
                { seen = (w.World.Level, (int)w.World.Story); since = Time.realtimeSinceStartupAsDouble; }
                if (Time.realtimeSinceStartupAsDouble - since > WalkGuard.SceneSeconds)
                { _error = $"the scene after {from} stood still for {WalkGuard.SceneSeconds:F0} s: {Where(host)}"; yield break; }
                // a scene on the way in: confirm its lines
                if (host.View.Current is { } s && !s.World.MapChange && !s.World.PlayerControl && Time.realtimeSinceStartupAsDouble - arrive > .6
                    && SelfTestInput.TapIfIdle(host, 0x1c, 2))
                { arrive = Time.realtimeSinceStartupAsDouble; }
                yield return null;
            }
            if (late()) _error = $"the walk from {from} to map {string.Join("/", targets)} did not arrive: {Where(host)}";
            else Debug.Log($"ffx selftest room-anim: walked from {from} to {Where(host)}");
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

        private static HashSet<uint> ParseObjectIds(string? spec)
        {
            var set = new HashSet<uint>();
            if (string.IsNullOrEmpty(spec)) return set;
            foreach (var w in spec!.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (uint.TryParse(w.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id))
                    set.Add(id);
            return set;
        }

        private static Looks.Foliage.FoliageViewCamera? ApplyRoomAnimCam(GameObject go)
        {
            var spec = GameSettings.Arg("room-anim-cam");
            if (string.IsNullOrEmpty(spec)) return null;
            var p = spec!.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 6) return null;
            if (!float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float ex)
                || !float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float ey)
                || !float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float ez)
                || !float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float tx)
                || !float.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float ty)
                || !float.TryParse(p[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float tz))
                return null;
            float fov = 37.2f;
            if (p.Length >= 7) float.TryParse(p[6], NumberStyles.Float, CultureInfo.InvariantCulture, out fov);
            var holder = go.GetComponent<Looks.Foliage.FoliageViewCamera>() ?? go.AddComponent<Looks.Foliage.FoliageViewCamera>();
            holder.Hold = new Looks.Foliage.FoliageView { Name = "room-anim", Eye = new Vector3(ex, ey, ez), Target = new Vector3(tx, ty, tz), Fov = fov };
            return holder;
        }

        private static void SampleObjects(StringBuilder csv, int frame, double wallS, FFXU.Api.Snapshot s, float alpha, double speed, StateView3D sv, HashSet<uint> ids)
        {
            var ci = CultureInfo.InvariantCulture;
            for (int oi = 0; oi < s.Objects.Count; oi++)
            {
                var obj = s.Objects[oi];
                if (!ids.Contains(obj.Id)) continue;
                for (int k = 0; k < obj.Meshes.Count; k++)
                {
                    var m = obj.Meshes[k];
                    var gamePose = StateView3D.ObjectMatrix(m.World);
                    var ge = gamePose.Rotation.eulerAngles;
                    sv.TryGetObjectTransform(obj.Id, k, out var tr, out bool enabled, out bool interp);
                    var dr = tr != null ? tr.rotation : Quaternion.identity;
                    var dp = tr != null ? tr.position : Vector3.zero;
                    var de = dr.eulerAngles;
                    float diff = tr != null && gamePose.Solid ? Quaternion.Angle(gamePose.Rotation, dr) : -1f;
                    csv.Append(frame).Append(',').Append(wallS.ToString("F4", ci))
                        .Append(',').Append(s.Update).Append(',').Append(alpha.ToString("F3", ci))
                        .Append(',').Append(speed.ToString("F1", ci)).Append(',').Append(obj.Id).Append(',').Append(k)
                        .Append(',').Append(m.Drawn ? 1 : 0).Append(enabled ? "/1" : "/0")
                        .Append(',').Append(interp ? 1 : 0)
                        .Append(',').Append(ge.x.ToString("F2", ci)).Append(',').Append(ge.y.ToString("F2", ci)).Append(',').Append(ge.z.ToString("F2", ci))
                        .Append(',').Append(de.x.ToString("F2", ci)).Append(',').Append(de.y.ToString("F2", ci)).Append(',').Append(de.z.ToString("F2", ci))
                        .Append(',').Append(diff.ToString("F3", ci))
                        .Append(',').Append(gamePose.Position.x.ToString("F2", ci)).Append(',').Append(gamePose.Position.y.ToString("F2", ci)).Append(',').Append(gamePose.Position.z.ToString("F2", ci))
                        .Append(',').Append(dp.x.ToString("F2", ci)).Append(',').Append(dp.y.ToString("F2", ci)).Append(',').Append(dp.z.ToString("F2", ci))
                        .Append(',').Append(m.World[0].ToString("F4", ci)).Append(',').Append(m.World[1].ToString("F4", ci)).Append(',').Append(m.World[2].ToString("F4", ci))
                        .Append(',').Append(m.World[3].ToString("F4", ci)).Append(',').Append(m.World[4].ToString("F4", ci)).Append(',').Append(m.World[5].ToString("F4", ci))
                        .Append(',').Append(m.World[6].ToString("F4", ci)).Append(',').Append(m.World[7].ToString("F4", ci)).Append(',').Append(m.World[11].ToString("F4", ci))
                        .Append('\n');
                }
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_finished) return;
            _finished = true;
            if (GameHost.Instance is { } host) { Steer(host, Vector3.zero, 1); host.Capture(this, false); }
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (room-anim: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
