// FFXU (lane B26, ops-cameras): the operations menu and the camera modes, checked on the real game.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Operations;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using Unity.Collections;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-ops-cameras --devsave=7 --assume-focus</c> (Besaid, an open 3D map): each part of lane B26 on the
    /// real game, through a virtual keyboard so the keys take the player's path.
    /// <list type="number">
    /// <item>One tap of <c>\</c> reaches the game (one more press of DIK 0x2b sent) and opens nothing.</item>
    /// <item>A double tap opens the menu and sends the game nothing more; an arrow and Enter while it is open reach
    /// the game neither; a double tap closes it.</item>
    /// <item>Free: the camera moves (W held) while the game's update number stays put; leaving it, the game runs on.</item>
    /// <item>Third and First person: the leader walks (the forward key held), stays within a set distance of the
    /// camera, and walks away from the camera: the angle between its path and the view's forward is measured, with
    /// the orbit turned 90° from the game's view so the input turn is what makes it right.</item>
    /// <item>First person turns the leader (lane B39): standing, a view turned 90° and 180° turns him to face it,
    /// without a step; a talk in front of the view starts and one behind doesn't; after a walk he keeps the view's
    /// heading in Game and Third person; with the setting off he doesn't turn; a clip shows the turn from Third person.
    /// <c>--ops-no-turn</c> leaves this part out.</item>
    /// <item>A battle (<c>--battle=F,G,N</c>, default 3,0,0) suspends Third person to Game; running from it (or its end)
    /// brings Third person back in the field.</item>
    /// </list>
    /// Any step without progress for <see cref="StallSeconds"/> fails at once and says where. <c>--ops-clip=DIR</c> keeps
    /// every rendered frame (60 fps cap) of each mode as JPEGs; <c>--ops-cost=S</c> measures the modes' cost per frame
    /// over S seconds in each mode.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class OpsCamerasTest : MonoBehaviour
    {
        private const double StallSeconds = 5;
        // the boom is ThirdBoomHeights leader heights at the default zoom, plus the smoothing's lag while walking; first
        // person is at the head
        private const float ThirdFollowLimit = Cameras.CameraModes.ThirdBoomHeights + 1.3f, FirstFollowLimit = 1f, WalkAngleLimit = 30;
        private const int FrameRate = 60;
        private readonly SelfTestInput _input = new SelfTestInput();
        private string? _clipDir;
        private int _costSeconds;
        private bool _finish;
        private string _where = "starting";
        private int _progressVersion;
        private bool _progressSeen;
        private readonly SelfTestProgress _stall = new("OpsCameras");
        private readonly StringBuilder _report = new StringBuilder();
        private ClipWriter? _clip;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-ops-cameras")) new GameObject("Operations and cameras check").AddComponent<OpsCamerasTest>();
        }

        private void Start()
        {
            // lane B41: the virtual mouse is there from the start, as a real one is. Input flows without the focus first:
            // a windowed run loses it for a moment at start, and a device disabled then stays disabled (its wheel read 0)
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _mouse = InputSystem.AddDevice<Mouse>();
            _clipDir = GameSettings.Arg("ops-clip") is { } dir ? (Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir)) : null;
            _costSeconds = GameSettings.Int("ops-cost", 0);
            // lane B41: --ops-pull-in checks the old way ("Scenery in the way: pull the camera in")
            if (GameSettings.Flag("ops-pull-in")) CameraModes.PullInAtScenery = true;
            SelfTestInput.ApplyFrameCap(FrameRate);
            if (_clipDir != null) { _clip = new ClipWriter(Path.GetFullPath(_clipDir)); StartCoroutine(ClipFrames()); }
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void OnDestroy() => _input.Dispose();

        private void Progress(string where) { _where = where; _progressVersion++; _progressSeen = true; }

        /// <summary>The stall rule: no progress for the configured limit fails the check where it stands.</summary>
        private IEnumerator Watch()
        {
            while (!_finish)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                bool stalled = _progressSeen
                    ? _stall.Check(now, _where, _progressVersion, "the operations/camera step to advance")
                    : _stall.Check(now, "boot", 0, SelfTestProgress.BootStallSeconds, "the developer save and the field");
                if (stalled) { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator ClipFrames()
        {
            var end = new WaitForEndOfFrame();
            while (!_finish)
            {
                yield return end;
                if (GameHost.Instance?.View is { Current: { } s } view) _clip!.Frame(s, view);
            }
        }

        private static GameHost Host => GameHost.Instance!;
        private static Api.Snapshot? State => GameHost.Instance?.View.Current;

        private void Press(params Key[] keys) => _input.Press(keys);

        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private IEnumerator Seconds(double seconds, string where) =>
            _input.WaitSeconds(seconds, () => Progress(where));

        private IEnumerator Tap(Key key, double holdSeconds = SelfTestInput.DefaultHoldSeconds) =>
            _input.Tap(key, holdSeconds, SelfTestInput.DefaultReleaseSeconds);

        private static Vector3? Leader(Api.Snapshot s)
        {
            foreach (var f in GameHost.Instance!.View.Actors())
                if (f.Actor.Player && f.Shown) return f.Root.Origin;
            return null;
        }

        private void Verdict(bool ok, string what)
        {
            string line = $"{(ok ? "ok  " : "FAIL")} {what}";
            _report.AppendLine(line);
            Debug.Log($"ffx selftest ops-cameras: {line}");
            if (!ok) Finish(false, what);
        }

        private IEnumerator Run()
        {
            // ---- the developer save, settled ----
            _where = "waiting for developer save 7 in the field";
            double settleFrom = -1;
            bool anyRoom = GameSettings.Flag("ops-see-through") || GameSettings.Arg("ops-see-shots") != null;
            while (!_finish)
            {
                var s = State;
                bool ready = s != null && (s.World.Level.Contains("bsil") || anyRoom) && s.World.PlayerControl && !s.World.Battle && Leader(s) != null
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0 && OperationsMenu.Instance != null
                    && UI.Ui.Instance?.Pause.Warm == true;
                if (ready && settleFrom < 0) settleFrom = Time.realtimeSinceStartupAsDouble;
                if (!ready) settleFrom = -1;
                if (settleFrom >= 0 && Time.realtimeSinceStartupAsDouble - settleFrom > 1.5) break;
                yield return null;
            }
            if (_finish) yield break;
            var modes = CameraModes.Instance!;
            var menu = OperationsMenu.Instance!;
            Progress("in the field");
            Debug.Log($"ffx selftest ops-cameras: in the field at {State!.World.Level} map {State.World.Map}, update {State.Update}");
            if (GameSettings.Arg("ops-see-shots") is { } shotArg)
            {
                yield return SeeThroughShots(modes, shotArg);
                if (_finish) yield break;
                Finish(true, "see-through pictures captured");
                yield break;
            }
            // lane B41: --ops-see-through runs the see-through stage alone (any save: the village is developer save 8),
            // then a walk in Third person with every frame kept (--ops-clip) and its cost (--ops-cost)
            if (GameSettings.Flag("ops-see-through"))
            {
                yield return SeeThrough(modes);
                if (_finish) yield break;
                yield return Walk(modes, CameraMode.Third, "third");
                if (_finish) yield break;
                Finish(true, "lane B41's see-through and a Third person walk");
                yield break;
            }

            // ---- 1. one tap reaches the game ----
            int before = GameInput.PressesSent[OperationsMenu.BackslashScan];
            yield return Tap(Key.Backslash);
            yield return Seconds(.6, "one tap of \\"); // past the double-tap window
            int after = GameInput.PressesSent[OperationsMenu.BackslashScan];
            Verdict(after == before + 1 && !OperationsMenu.Open, $"one tap of \\ reached the game ({after - before} press sent) and opened nothing (menu open: {OperationsMenu.Open})");

            // ---- 2. a double tap opens; the arrows and Enter stay the menu's; a double tap closes ----
            before = GameInput.PressesSent[OperationsMenu.BackslashScan];
            yield return _input.DoubleTapAndWait(Key.Backslash, () => OperationsMenu.Open, StallSeconds,
                onFrame: () => Progress("opening the operations menu"));
            int sentByDouble = GameInput.PressesSent[OperationsMenu.BackslashScan] - before;
            Verdict(OperationsMenu.Open, $"a double tap of \\ opened the menu (the first press went to the game as a single tap does: {sentByDouble} press sent, the second withheld)");
            Verdict(sentByDouble == 1, $"the double tap's second press was kept from the game ({sentByDouble} of 2 presses sent)");
            int downs = GameInput.PressesSent[0xd0], enters = GameInput.PressesSent[0x1c];
            int row = menu.Cursor;
            yield return Tap(Key.DownArrow);
            int moved = menu.Cursor;
            yield return Tap(Key.UpArrow);
            Verdict(GameInput.PressesSent[0xd0] == downs && moved != row, $"Down moved the menu's cursor ({row} to {moved}) and not the game's (Down presses sent: {GameInput.PressesSent[0xd0] - downs})");
            // Up from the first row comes round to the last (the state overlay's toggle): Enter flips it, twice
            var overlay = Host.GetComponent<StateOverlay>();
            bool shown = overlay != null && overlay.CompactShown;
            yield return Tap(Key.UpArrow);
            int last = menu.Cursor;
            yield return Tap(Key.Enter);
            bool flipped = overlay != null && overlay.CompactShown != shown;
            Shot("menu");
            yield return Tap(Key.Enter);
            yield return Tap(Key.DownArrow);
            Verdict(flipped && overlay!.CompactShown == shown, $"Enter applied the menu's row {last} (the state overlay shown, then hidden again)");
            yield return Seconds(.6, "menu open, past the double-tap window");
            yield return _input.DoubleTapAndWait(Key.Backslash, () => !OperationsMenu.Open && !Host.Captured, StallSeconds,
                onFrame: () => Progress("closing the operations menu"));
            Verdict(!OperationsMenu.Open && GameInput.PressesSent[0x1c] == enters, $"a second double tap closed it (open: {OperationsMenu.Open}); no Enter reached the game ({GameInput.PressesSent[0x1c] - enters})");
            yield return Seconds(.6, "after closing");

            // ---- 3. Free: the camera moves, the game is held ----
            _clip?.Start("free", 240);
            modes.Ask(CameraMode.Free);
            yield return _input.WaitUntil(() => modes.Drawn == CameraMode.Free && Host.Game!.IsPaused, StallSeconds,
                () => Progress("waiting for Free camera and game pause"));
            long held = State!.Update;
            var cam = StateView3D.ClassicCamera!;
            var from = cam.transform.position;
            Press(Key.W);
            yield return Seconds(1.5, "free camera, W held");
            Press(Key.W, Key.E);
            yield return Seconds(.7, "free camera, W and E held");
            Press();
            yield return Frames(4);
            float flown = (cam.transform.position - from).magnitude;
            long still = State!.Update;
            Verdict(modes.Drawn == CameraMode.Free && Host.Game!.IsPaused, $"Free is drawn and the game is held (paused: {Host.Game.IsPaused})");
            Verdict(flown > 20 && still - held <= 1, $"Free moved the camera {flown:F0} units while the game's update stayed at {held} (now {still})");
            yield return FreeFov(cam);
            yield return Cost(modes, "free");
            modes.Ask(CameraMode.Game);
            // counted in the game's updates, not wall time: a busy box (83-97% CPU) ran 6-10 updates in 1 s (lane B41)
            double backBy = Time.realtimeSinceStartupAsDouble + 5;
            while (State!.Update <= still + 10 && Time.realtimeSinceStartupAsDouble < backBy) { Progress("back to Game from Free, the game's updates"); yield return null; }
            Verdict(State!.Update > still + 10 && !Host.Game!.IsPaused, $"leaving Free, the game runs on from update {still} (now {State.Update})");

            // ---- lane B41: E/Q/R, Tab's camera lock at a talk with a choice (the save sphere next to the start) ----
            yield return LockAndKeys(modes);
            if (_finish) yield break;

            // ---- 4. Third and First person: follow, and forward walks away from the camera ----
            yield return Walk(modes, CameraMode.Third, "third");
            if (_finish) yield break;
            if (!CameraModes.PullInAtScenery) yield return SeeThrough(modes);
            if (_finish) yield break;
            yield return Walk(modes, CameraMode.First, "first");
            if (_finish) yield break;

            // ---- 4b. First person turns the leader (lane B39) ----
            if (!GameSettings.Flag("ops-no-turn"))
            {
                yield return Turn(modes);
                if (_finish) yield break;
            }

            // ---- 5. a battle suspends Third person to Game, and its end brings it back ----
            modes.Ask(CameraMode.Third);
            yield return Seconds(1, "third person before the battle");
            Verdict(modes.Drawn == CameraMode.Third, $"Third person is drawn before the battle ({modes.Drawn}, waiting on: {modes.Suspended})");
            var parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
            if (!Host.Game!.RequestBattle(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture)))
            { Finish(false, $"the battle was refused: {Host.Game.LastError}"); yield break; }
            bool suspended = false, battleSeen = false;
            double since = Time.realtimeSinceStartupAsDouble;
            while (!_finish)
            {
                var s = State!;
                // this coroutine runs before the cameras' LateUpdate: what they drew answers the state of the frame before
                if (s.World.Battle && battleSeen) { Progress("in the battle"); if (modes.Drawn != CameraMode.Game) { Verdict(false, $"Third person drawn in the battle ({modes.Drawn})"); yield break; } suspended = true; }
                else if (!suspended) Progress($"waiting for the battle ({Time.realtimeSinceStartupAsDouble - since:F0} s)");
                battleSeen |= s.World.Battle;
                // judged once the battle is drawn: its map and models in, its first command window up
                if (suspended && s.Menus.BattleWindow != 0 && StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.ModelsPending == 0) break;
                if (!suspended && Time.realtimeSinceStartupAsDouble - since > 30) { Finish(false, "no battle within 30 s"); yield break; }
                yield return null;
            }
            Verdict(suspended && modes.Suspended.Length > 0, $"the battle suspended Third person to Game ({modes.Suspended})");
            _clip?.Start("battle", 120);
            yield return Seconds(1, "the battle drawn with the game's camera");
            Shot("battle");
            bool returning = false;
            // end it: Supercharge and Auto battle (the game's own boosters), confirming the turns and the results
            double nextTap = 0;
            while (!_finish)
            {
                var s = State!;
                double now = Time.realtimeSinceStartupAsDouble;
                if (!s.World.Battle && s.World.PlayerControl && modes.Drawn == CameraMode.Third) break;
                if (!returning && !s.World.Battle) { returning = true; _clip?.Start("return", 300); }
                if (s.World.Battle || !s.World.PlayerControl || s.Menus.BattleEnd.Open || s.World.MapChange) Progress($"ending the battle (battle {s.World.Battle}, results {s.Menus.BattleEnd.Open}, drawn {modes.Drawn}, waiting on {modes.Suspended})");
                if (now >= nextTap)
                {
                    if (s.World.Battle && !s.Boosters.Powerup) { Host.Tap(0x3c); nextTap = now + .5; }
                    else if (s.World.Battle && !s.Boosters.AutoBattle) { Host.Tap(0x3e); nextTap = now + .5; }
                    else if (SelfTestInput.TapIfIdle(Host, 0x1c, 2)) nextTap = now + .5;
                }
                yield return null;
            }
            Verdict(modes.Drawn == CameraMode.Third, "after the battle, Third person came back in the field");
            Shot("after-battle");
            yield return Seconds(1, "third person after the battle");
            modes.Ask(CameraMode.Game);
            yield return Frames(4);
            Verdict(GameInput.Turn == GameInput.TurnIdentity && modes.HiddenRenderers == 0, "back in Game: no input turn, nothing hidden");
            Finish(true, "the operations menu, Free, Third and First person, and the battle's suspend");
        }

        /// <summary>
        /// A mode that follows the leader: the orbit turned 90° from the game's view (so a missing input turn would walk
        /// the leader sideways on the screen), the forward key held for 2.5 s, then the leader's path against the view.
        /// </summary>
        private IEnumerator Walk(CameraModes modes, CameraMode mode, string tag)
        {
            // out of the entrance first, with the game's own camera: the leader starts where little floor is open
            modes.Ask(CameraMode.Game);
            yield return Frames(3);
            Press(Key.UpArrow);
            yield return Seconds(1.5, $"{tag}: walking into the open with the game's camera");
            Press();
            yield return Seconds(.5, $"{tag}: stopped");
            modes.Ask(mode);
            yield return Seconds(1, $"{tag}: settling");
            // a room change or a scene on the way (the last walk may have reached an exit) holds the mode: wait for it
            double drawnBy = Time.realtimeSinceStartupAsDouble + 30;
            while (modes.Drawn != mode && Time.realtimeSinceStartupAsDouble < drawnBy && !_finish)
            {
                if (State is { } w && !w.World.PlayerControl && Time.realtimeSinceStartupAsDouble % 1 < .02) SelfTestInput.TapIfIdle(Host, 0x1c, 2);
                Progress($"{tag}: waiting to be drawn ({modes.Suspended})");
                yield return null;
            }
            Verdict(modes.Drawn == mode, $"{CameraMath.Names[(int)mode]} is drawn ({modes.Drawn}, waiting on: {modes.Suspended})");
            if (_finish) yield break;
            var cam = StateView3D.ClassicCamera!;
            var game = modes.GameForward;
            // turn the view away from the game's (90° or more, so a missing input turn would walk the leader off the
            // view's forward), towards the longest run of open floor, so the walk is not stopped by a wall
            var here = Leader(State!)!.Value;
            float gameYaw = Mathf.Atan2(game.x, game.y) * Mathf.Rad2Deg, bestYaw = gameYaw + 90, bestRun = -2;
            double waitWalls = Time.realtimeSinceStartupAsDouble + 4.5;
            while (!modes.HasWalls && Time.realtimeSinceStartupAsDouble < waitWalls) { Progress($"{tag}: reading the room's walk mesh"); yield return null; }
            foreach (float offset in new[] { 90f, -90f, 135f, -135f, 180f })
            {
                float yaw = gameYaw + offset;
                var dir = new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad));
                float run = modes.OpenRun(here, dir, 200);
                Debug.Log($"ffx selftest ops-cameras: {tag}: open floor {run:F0} units at {offset:F0}° from the game's view");
                if (run > bestRun + (bestRun < 0 ? 0 : 10)) { bestRun = run; bestYaw = yaw; }
            }
            Debug.Log($"ffx selftest ops-cameras: {tag}: view turned {Mathf.DeltaAngle(gameYaw, bestYaw):F0}° from the game's, open floor {bestRun:F0} units ahead (leader height {modes.LeaderHeight:F1})");
            if (mode == CameraMode.Third)
            {
                // look all around the leader first: the room's plants and rocks pull the camera in front of them
                double waitRoom = Time.realtimeSinceStartupAsDouble + 4.5;
                while (!modes.RoomCollidersReady && Time.realtimeSinceStartupAsDouble < waitRoom) { Progress($"{tag}: baking the room's colliders"); yield return null; }
                Verdict(modes.RoomCollidersReady, $"{tag}: the room's triangles stand in the camera's way");
                if (_finish) yield break;
                _clip?.Start(tag + "-around", 300);
                int blocked = 0;
                float mostIn = 0;
                for (int i = 0; i < 8 && !_finish; i++)
                {
                    modes.OrbitYaw = gameYaw + i * 45;
                    yield return Seconds(.6, $"{tag}: looking around ({i * 45}°)");
                    bool hidden = modes.SceneryInTheWay(cam);
                    if (hidden) blocked++;
                    mostIn = Mathf.Max(mostIn, modes.BoomPulledIn);
                    Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: {0}: around at {1}°: boom pulled in {2:F0} units, scenery in the way: {3}", tag, i * 45, modes.BoomPulledIn, hidden));
                }
                // lane B41: with "Scenery in the way: see through" (the default) the room may stand in the way, faded;
                // the see-through stage judges that. Pulled in, it must never stand there.
                if (CameraModes.PullInAtScenery)
                    Verdict(blocked == 0, $"{tag}: looking all around, the room never stood between the camera and the leader ({blocked} of 8 directions blocked; the boom pulled in up to {mostIn:F0} units)");
                else
                    Debug.Log($"ffx selftest ops-cameras: {tag}: looking all around, see-through: the room stood in the way in {blocked} of 8 directions (faded, judged by the see-through stage); the boom pulled in up to {mostIn:F0} units");
            }
            modes.OrbitYaw = bestYaw;
            _clip?.Start(tag, 240);
            yield return Seconds(.6, $"{tag}: turned a quarter");
            Shot(tag + "-turned");
            var start = Leader(State!)!.Value;
            var viewForward = cam.transform.forward;
            var turnAtStart = GameInput.Turn;
            float worst = 0;
            Press(Key.UpArrow);
            double end = Time.realtimeSinceStartupAsDouble + 1.5;
            var last = start;
            var stop = start;
            Vector3? early = null;
            string level = State!.World.Level;
            double lastMoved = Time.realtimeSinceStartupAsDouble;
            string ended = "the time was up";
            while (Time.realtimeSinceStartupAsDouble < end && !_finish)
            {
                yield return null;
                if (State is not { } s || Leader(s) is not { } p) continue;
                // measured only while the mode is drawn in the same room: an exit on the way ends the walk there
                if (s.World.Level != level || s.World.MapChange) { ended = "the room changed"; break; }
                if (modes.Drawn != mode) { ended = $"the mode was suspended ({modes.Suspended})"; break; }
                stop = p;
                if (early == null && new Vector2(p.x - start.x, p.z - start.z).magnitude >= 10) early = p;
                if ((p - last).sqrMagnitude > .25f) { last = p; lastMoved = Time.realtimeSinceStartupAsDouble; Progress($"{tag}: walking at {p:F0}"); }
                else if (Time.realtimeSinceStartupAsDouble - lastMoved > StallSeconds) { ended = "the leader stopped"; break; }
                float apart = (cam.transform.position - (p + Vector3.up * modes.LeaderHeight * .5f)).magnitude / Mathf.Max(1, modes.LeaderHeight);
                worst = Mathf.Max(worst, apart);
            }
            Press();
            yield return Frames(6);
            Debug.Log($"ffx selftest ops-cameras: {tag}: the walk ended because {ended}");
            var walked = stop - start;
            // the heading over the first 10 units, before a wall on the way can turn the walk
            float angle = CameraMath.WalkAngle((early ?? stop) - start, viewForward);
            float whole = CameraMath.WalkAngle(walked, viewForward);
            float flat = new Vector2(walked.x, walked.z).magnitude;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest ops-cameras: {0}: walked {1:F1} units from {2:F0} to {3:F0}; view forward {4:F2}; game forward {5:F2}; angle {6:F1}° over the first 10 units ({11:F1}° over the whole walk); turn at the start {10}, at the end {7}; camera at most {8:F2} leader heights away; cost {9:F3} ms",
                tag, flat, start, stop, viewForward, game, angle, GameInput.Turn, worst, modes.CostMs, turnAtStart, whole));
            Verdict(flat > 10, $"{tag}: the leader walked ({flat:F1} units)");
            Verdict(angle < WalkAngleLimit, $"{tag}: forward walked away from the camera (its first 10 units {angle:F1}° from the view's forward, the whole walk {whole:F1}°; limit {WalkAngleLimit}°)");
            float limit = mode == CameraMode.Third ? ThirdFollowLimit : FirstFollowLimit;
            Verdict(worst < limit, $"{tag}: the camera followed within {limit} leader heights (at most {worst:F2})");
            if (mode == CameraMode.First) Verdict(modes.HiddenRenderers > 0, $"first: the leader's model is hidden ({modes.HiddenRenderers} renderers)");
            // the eye at a skinned bone of the head, not above the body (owner, 2026-12-05: a foot too high); the numbers
            // are logged with the eye bone's choice ("ffx cameras: first person eye for ...")
            if (mode == CameraMode.First) Shot("first-eye"); // the First person view from the eye (Besaid beach)
            if (mode == CameraMode.First)
                // (lane B41: the reach now counts only the elements the skin follows, Tidus's about 17 with the eye at 14-16,
                // so the eye stands in the top two fifths of the drawn body and never above it)
                Verdict(modes.EyeAbove > modes.LeaderHeight * .6f && modes.EyeAbove <= modes.LeaderHeight * 1.01f,
                    string.Format(CultureInfo.InvariantCulture, "first: the eye is at head height ({0:F2} units up; the leader's reach {1:F2})", modes.EyeAbove, modes.LeaderHeight));
            yield return Cost(modes, tag);
            modes.Ask(CameraMode.Game);
            yield return Seconds(.8, $"{tag}: back to Game");
            if (mode == CameraMode.First) Verdict(modes.HiddenRenderers == 0, "first: the leader's model shows again in Game");
        }

        // ---- lane B41 ---------------------------------------------------------------------------------------------------

        private Mouse? _mouse;

        /// <summary>Lane B41: in Free, the wheel narrows the view (smoothly, never past the limits) and widens it again.</summary>
        private IEnumerator FreeFov(Camera cam)
        {
            float start = cam.fieldOfView;
            if (!_mouse!.enabled) InputSystem.EnableDevice(_mouse);
            _mouse.MakeCurrent();
            for (int n = 0; n < 40; n++)
            {
                InputSystem.QueueStateEvent(_mouse, new MouseState { scroll = new Vector2(0, 120) });
                yield return Frames(1);
                if (n == 0)
                    Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: b41 free fov: after a notch the virtual mouse reads {0} (enabled {1}, mice {2}, update mode {3}, background {4}, focused {5})",
                        _mouse.scroll.ReadValue(), _mouse.enabled, Mouse.all.Count, InputSystem.settings.updateMode, InputSystem.settings.backgroundBehavior, Application.isFocused));
                InputSystem.QueueStateEvent(_mouse, new MouseState());
                yield return Frames(1);
            }
            // eased: the next frames still move toward the wanted view
            float easing = cam.fieldOfView;
            yield return Seconds(1, "b41 free fov: settling in");
            float narrow = cam.fieldOfView;
            Verdict(narrow < start - 10 && narrow >= ThirdPersonView.MinFov - .01f && easing >= narrow - .01f,
                string.Format(CultureInfo.InvariantCulture, "b41 free fov: the wheel narrows the view from {0:F1}° to {1:F1}° (limit {2}°, eased through {3:F1}°)", start, narrow, ThirdPersonView.MinFov, easing));
            Shot("b41-free-fov-narrow");
            for (int n = 0; n < 60; n++)
            {
                InputSystem.QueueStateEvent(_mouse, new MouseState { scroll = new Vector2(0, -120) });
                yield return Frames(1);
                InputSystem.QueueStateEvent(_mouse, new MouseState());
                yield return Frames(1);
            }
            yield return Seconds(1, "b41 free fov: settling out");
            float wide = cam.fieldOfView;
            Verdict(wide > narrow + 10 && wide <= ThirdPersonView.MaxFov + .01f,
                string.Format(CultureInfo.InvariantCulture, "b41 free fov: the wheel widens it again to {0:F1}° (limit {1}°)", wide, ThirdPersonView.MaxFov));
            Shot("b41-free-fov-wide");
        }
        // (added in Start)

        /// <summary>
        /// Lane B41's keys and the camera lock, at the save sphere developer save 7 starts beside (a plain line, then a
        /// choice): E, Q and R reach the game as its confirm, cancel and triangle actions (and never as E, Q or R); Tab
        /// turns the lock on and the line says so; lock on keeps Third person through the talk with the cursor locked;
        /// lock off gives way to the game's camera and frees the cursor at the choice, which is answered with the mouse.
        /// </summary>
        private IEnumerator LockAndKeys(CameraModes modes)
        {
            modes.Ask(CameraMode.Third);
            yield return Seconds(1.2, "b41: third person before the keys");
            Verdict(modes.Drawn == CameraMode.Third && GameInput.OwnModeKeys, $"b41: Third person drawn, its own keys on ({modes.Drawn}, waiting on {modes.Suspended})");
            if (_finish) yield break;
            // the distance: a third of the old boom, and the row reaches 10×
            float zoom = modes.Zoom;
            modes.Zoom = 1;
            yield return Seconds(.8, "b41: the boom at 1×");
            var cam = StateView3D.ClassicCamera!;
            float boom = (cam.transform.position - modes.Pivot).magnitude / Mathf.Max(1, modes.LeaderHeight);
            Verdict(boom > CameraModes.ThirdBoomHeights * .75f && boom < CameraModes.ThirdBoomHeights + .2f,
                $"b41: the boom at 1× is {boom:F2} leader heights ({CameraModes.ThirdBoomHeights} asked, less where the floor's edge or the floor below holds it)");
            float z = 1;
            for (int i = 0; i < 40; i++) z = ThirdPersonView.StepZoom(z, 1);
            Verdict(z == ThirdPersonView.MaxZoom && ThirdPersonView.MaxZoom == 10, $"b41: the distance row steps up to {z:F2}×");
            modes.Zoom = zoom;
            // E, Q and R in an own mode: the game's confirm, cancel and triangle actions, never the letters' own codes.
            // Pressed while the field has the control: confirm talks to the save sphere (wanted next), cancel and the
            // menu button are tried after the talk.
            var sent = new int[256];
            Array.Copy(GameInput.PressesSent, sent, 256);
            yield return Tap(Key.R, SelfTestInput.GameHoldSeconds);
            yield return Seconds(.6, "b41: R pressed");
            bool menu = State!.Menus.MainMask != 0;
            Verdict(GameInput.PressesSent[GameInput.TriangleAction] > sent[GameInput.TriangleAction] && GameInput.PressesSent[0x13] == sent[0x13],
                $"b41: R reached the game as triangle (V presses {GameInput.PressesSent[GameInput.TriangleAction] - sent[GameInput.TriangleAction]}, R's own {GameInput.PressesSent[0x13] - sent[0x13]}; field menu open: {menu})");
            Shot("b41-r-menu");
            yield return Tap(Key.Q, SelfTestInput.GameHoldSeconds);
            yield return Seconds(1.2, "b41: Q pressed");
            Verdict(GameInput.PressesSent[GameInput.CancelAction] > sent[GameInput.CancelAction] && GameInput.PressesSent[0x10] == sent[0x10],
                $"b41: Q reached the game as cancel (X presses {GameInput.PressesSent[GameInput.CancelAction] - sent[GameInput.CancelAction]}, Q's own {GameInput.PressesSent[0x10] - sent[0x10]}; field menu open after: {State!.Menus.MainMask != 0})");
            // close whatever is left of the menu before the talk
            for (int i = 0; i < 6 && !_finish && State!.Menus.MainMask != 0; i++) { yield return Tap(Key.Q, SelfTestInput.GameHoldSeconds); yield return Seconds(.5, "b41: closing the field menu"); }
            yield return Seconds(1, "b41: back in the field");
            if (_finish) yield break;

            // Tab: the lock on, and the line that says so
            bool lockWas = CameraModes.CameraLocked;
            yield return _input.TapAndWait(Key.Tab, () => CameraModes.CameraLocked != lockWas, StallSeconds,
                onFrame: () => Progress("b41: Tab lock toggle"));
            Verdict(CameraModes.CameraLocked != lockWas && CameraNotice.Shown.Contains(CameraModes.CameraLocked ? "Camera locked" : "Camera follows"),
                $"b41: Tab turned the camera lock {(CameraModes.CameraLocked ? "on" : "off")} and the line says \"{CameraNotice.Shown}\"; no Tab reached the game ({GameInput.PressesSent[0x0f] - sent[0x0f]})");
            if (!CameraModes.CameraLocked) CameraModes.SetLock(true);
            Verdict(GameInput.PressesSent[0x0f] == sent[0x0f], "b41: Tab never reached the game");
            Shot("b41-tab-notice");

            // lock on: E talks to the save sphere; Third person stays through the talk, the cursor locked at its choice
            int confirms = GameInput.PressesSent[GameInput.ConfirmAction];
            yield return Tap(Key.E, SelfTestInput.GameHoldSeconds);
            Verdict(GameInput.PressesSent[GameInput.ConfirmAction] > confirms && GameInput.PressesSent[0x12] == sent[0x12],
                $"b41: E reached the game as confirm (C presses {GameInput.PressesSent[GameInput.ConfirmAction] - confirms}, E's own {GameInput.PressesSent[0x12] - sent[0x12]})");
            bool talked = false, held = true;
            double until = Time.realtimeSinceStartupAsDouble + 8;
            double nextPlainTap = 0;
            while (!_finish && Time.realtimeSinceStartupAsDouble < until)
            {
                Progress("b41 lock on: waiting for the talk's choice");
                var st = State!;
                if (!st.World.PlayerControl) talked = true;
                if (talked && modes.Drawn != CameraMode.Third && !st.World.Battle && !MenuOver(st)) held = false;
                if (UI.Ui.Instance?.Messages?.Choices != null) break;
                // the plain line before the choice: confirm it with E, as a player would
                double now = Time.realtimeSinceStartupAsDouble;
                if (talked && !UI.CutsceneSkip.HasChoice(st) && UI.CutsceneSkip.FindWaitingPlainWindow(st, 0) >= 0 && now >= nextPlainTap)
                {
                    nextPlainTap = now + 0.35;
                    yield return Tap(Key.E, SelfTestInput.GameHoldSeconds);
                }
                yield return null;
            }
            bool choiceUp = UI.Ui.Instance?.Messages?.Choices != null;
            Verdict(talked && choiceUp, $"b41: E talked to the save sphere (talk: {talked}, its choice up: {choiceUp})");
            if (_finish) yield break;
            yield return Frames(3);
            Verdict(held && modes.Drawn == CameraMode.Third, $"b41 lock on: Third person held through the talk ({modes.Drawn}, waiting on: {modes.Suspended})");
            Verdict(Cursor.lockState == CursorLockMode.Locked && !modes.CursorFreed, $"b41 lock on: the cursor stays locked at the choice ({Cursor.lockState})");
            Shot("b41-lock-on-choice");
            // answer with E on the last row (the save sphere's way out without saving), then wait for the control
            var onChoices = UI.Ui.Instance!.Messages!.Choices!;
            int last = Math.Max(0, onChoices.ShownRows - 1);
            Debug.Log($"ffx selftest ops-cameras: b41 lock on: the choice's rows: {string.Join(" | ", Enumerable.Range(0, onChoices.ShownRows).Select(onChoices.RowText))}; the cursor at {onChoices.Cursor}");
            // the arrows keep their own sense at a choice (no input turn while the player has no control)
            Verdict(GameInput.Turn == GameInput.TurnIdentity, $"b41 lock on: no input turn at the choice ({GameInput.Turn})");
            double moveBy = Time.realtimeSinceStartupAsDouble + 4;
            while (!_finish && UI.Ui.Instance?.Messages?.Choices is { } c && c.Cursor != last && Time.realtimeSinceStartupAsDouble < moveBy)
            { Progress("b41 lock on: moving to the last row"); yield return Tap(Key.DownArrow, SelfTestInput.GameHoldSeconds); yield return Seconds(.3, "b41 lock on: moving to the last row"); }
            Verdict(UI.Ui.Instance?.Messages?.Choices?.Cursor == last, $"b41 lock on: Down moved the choice's cursor to its last row ({UI.Ui.Instance?.Messages?.Choices?.Cursor})");
            yield return Tap(Key.E, SelfTestInput.GameHoldSeconds);
            yield return AnswerAndWait(Key.Q, "b41 lock on");
            if (_finish) yield break;

            // lock off: the talk gives way to the game's camera, the choice frees the cursor, the mouse answers it
            yield return _input.TapAndWait(Key.Tab, () => !CameraModes.CameraLocked, StallSeconds,
                onFrame: () => Progress("b41: Tab lock off"));
            Verdict(!CameraModes.CameraLocked, "b41: Tab turned the camera lock off");
            yield return Seconds(1.2, "b41 lock off: settling");
            yield return Tap(Key.E, SelfTestInput.GameHoldSeconds);
            talked = false;
            bool gaveWay = false;
            until = Time.realtimeSinceStartupAsDouble + 8;
            nextPlainTap = 0;
            while (!_finish && Time.realtimeSinceStartupAsDouble < until)
            {
                Progress("b41 lock off: waiting for the talk's choice");
                var st = State!;
                if (!st.World.PlayerControl) talked = true;
                if (talked && modes.Drawn == CameraMode.Game) gaveWay = true;
                if (UI.Ui.Instance?.Messages?.Choices != null) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (talked && !UI.CutsceneSkip.HasChoice(st) && UI.CutsceneSkip.FindWaitingPlainWindow(st, 0) >= 0 && now >= nextPlainTap)
                {
                    nextPlainTap = now + 0.35;
                    yield return Tap(Key.E, SelfTestInput.GameHoldSeconds);
                }
                yield return null;
            }
            var choices = UI.Ui.Instance?.Messages?.Choices;
            Verdict(talked && gaveWay && choices != null, $"b41 lock off: the talk gave way to the game's camera (talk {talked}, gave way {gaveWay}, choice up {choices != null}; drawn {modes.Drawn}: {modes.Suspended})");
            if (_finish || choices == null) yield break;
            yield return Frames(3);
            // the cursor is freed at the choice only while the own mode would have it: with the game's camera drawn the
            // cursor is not locked anyway, so both read "free"
            Verdict(Cursor.lockState == CursorLockMode.None, $"b41 lock off: the cursor is free at the choice ({Cursor.lockState})");
            Shot("b41-lock-off-choice");
            // click the last row with a virtual mouse (the save sphere's last choice leaves without saving)
            int rows = choices.ShownRows, target = Math.Max(0, rows - 1);
            var bound = choices.RowBound(target);
            var root = choices.Root.panel.visualTree.worldBound;
            var at = new Vector2(bound.center.x * Screen.width / root.width, Screen.height - bound.center.y * Screen.height / root.height);
            if (!_mouse!.enabled) InputSystem.EnableDevice(_mouse);
            _mouse.MakeCurrent();
            // the pointer comes in from the side over a few frames (a hover then picks the row), then a click
            for (int k = 4; k >= 0; k--) { InputSystem.QueueStateEvent(_mouse, new MouseState { position = at + new Vector2(k * 12, 0) }); yield return Frames(2); }
            yield return Seconds(.4, "b41 lock off: the pointer over the row");
            Debug.Log($"ffx selftest ops-cameras: b41: hovered: the choice's cursor {choices.Cursor}, pending {choices.Pending}");
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at, buttons = 1 });
            yield return Frames(6);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at });
            yield return Frames(2);
            Debug.Log($"ffx selftest ops-cameras: b41: clicked: the choice's cursor {choices.Cursor}, pending {choices.Pending}");
            Debug.Log($"ffx selftest ops-cameras: b41: clicked row {target} of {rows} (\"{choices.RowText(target)}\") at {at:F0}");
            bool answered = false;
            until = Time.realtimeSinceStartupAsDouble + 8;
            while (!_finish && Time.realtimeSinceStartupAsDouble < until)
            {
                Progress("b41 lock off: waiting for the click to answer the choice");
                if (UI.Ui.Instance?.Messages?.Choices == null) { answered = true; break; }
                yield return null;
            }
            Verdict(answered, "b41 lock off: the mouse answered the choice");
            yield return AnswerAndWait(Key.Q, "b41 lock off");
            if (_finish) yield break;
            yield return Seconds(1.2, "b41: back in the field");
            Verdict(modes.Drawn == CameraMode.Third && Cursor.lockState == CursorLockMode.Locked, $"b41: after the talk Third person is back with the cursor locked ({modes.Drawn}, {Cursor.lockState})");
            modes.Ask(CameraMode.Game);
            yield return Seconds(.6, "b41: back to Game");
            Verdict(!GameInput.OwnModeKeys, "b41: in Game, E/Q/R/Tab are the game's again");
        }

        private static bool MenuOver(Api.Snapshot s) => s.Menus.MainMask != 0 || s.World.MapChange || s.World.SceneLoading;

        /// <summary>Gets out of a talk: <paramref name="key"/> (cancel) on any choice, E on any plain line, until the
        /// player has the control again; fails after a few seconds without it.</summary>
        private IEnumerator AnswerAndWait(Key key, string tag)
        {
            double until = Time.realtimeSinceStartupAsDouble + 15;
            while (!_finish)
            {
                var st = State!;
                Progress($"{tag}: leaving the talk");
                if (st.World.PlayerControl && st.Messages.Count == 0) break;
                if (st.World.PlayerControl && !UI.CutsceneSkip.HasChoice(st) && UI.CutsceneSkip.FindWaitingPlainWindow(st, 0) < 0) break;
                if (Time.realtimeSinceStartupAsDouble > until)
                {
                    var m = st.Messages.Count > 0 ? st.Messages[0] : default;
                    Finish(false, $"{tag}: the talk did not end in 15 s (control {st.World.PlayerControl}, messages {st.Messages.Count}, first state {m?.State} mode 0x{m?.Mode:x} choice {m?.Choice}, menus 0x{st.Menus.MainMask:x}, save state {st.Menus.SaveState}, own save screen {UI.Ui.Instance?.OwnedSaveKind})");
                    yield break;
                }
                yield return Tap(UI.Ui.Instance?.OwnedSaveKind != 0 ? Key.Escape : UI.CutsceneSkip.HasChoice(st) ? key : Key.E, SelfTestInput.GameHoldSeconds);
                yield return Seconds(.4, $"{tag}: leaving the talk");
            }
        }

        /// <summary>
        /// Lane B41's see-through: Third person turned all around the leader; where the room stands between the camera
        /// and the leader's chest the boom is not pulled in, the fade is on, and the chest's pixels differ from the same
        /// frame drawn with the fade off (so the leader shows through what is in the way). Pictures of both, both looks
        /// by the run's <c>--look</c>.
        /// </summary>
        private IEnumerator SeeThrough(CameraModes modes)
        {
            modes.Ask(CameraMode.Third);
            yield return Seconds(1.2, "b41 see-through: third person");
            Verdict(modes.Drawn == CameraMode.Third, $"b41 see-through: Third person drawn ({modes.Drawn}, waiting on: {modes.Suspended})");
            if (_finish) yield break;
            double waitRoom = Time.realtimeSinceStartupAsDouble + 4.5;
            while (!modes.RoomCollidersReady && Time.realtimeSinceStartupAsDouble < waitRoom) { Progress("b41 see-through: baking the room's colliders"); yield return null; }
            var cam = StateView3D.ClassicCamera!;
            float gameYaw = Mathf.Atan2(modes.GameForward.x, modes.GameForward.y) * Mathf.Rad2Deg;
            float zoom = modes.Zoom;
            // farther out, so more of the room comes between
            modes.Zoom = 2.5f;
            int blocked = 0, seen = 0;
            float mostIn = 0;
            float? lastBlockedYaw = null;
            for (int i = 0; i < 16 && !_finish; i++)
            {
                modes.OrbitYaw = gameYaw + i * 22.5f;
                yield return Seconds(.5, $"b41 see-through: around at {i * 22.5f:F0}°");
                mostIn = Mathf.Max(mostIn, modes.BoomPulledIn);
                if (!modes.SceneryHit(cam, out var hit)) continue;
                // judged only where the room stands in the faded span (the margin before the chest stays solid)
                float span = (modes.Chest - cam.transform.position).magnitude - modes.LeaderHeight * ThirdPersonView.SeeMarginHeights;
                if ((hit - cam.transform.position).magnitude > span)
                {
                    Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: b41 see-through: at {0:F0}°: the room at {1:F0} units, within the margin before the chest ({2:F0}): not judged", i * 22.5f, (hit - cam.transform.position).magnitude, span));
                    continue;
                }
                blocked++;
                // the chest on the screen, against the same frame with the fade off
                var chest = cam.WorldToScreenPoint(modes.Chest);
                if (chest.z <= 0) continue;
                var on = Grab(cam, chest);
                SeeThroughFade.Suppressed = true;
                var off = Grab(cam, chest);
                // the collider line can catch what is not drawn there (a frond's edge, an unseen collider): judged only
                // when the fade-off picture really hides the leader (it matches the picture without the leader)
                var leader = LeaderRenderers(modes);
                foreach (var r in leader) r.forceRenderingOff = true;
                var gone = Grab(cam, chest);
                foreach (var r in leader) r.forceRenderingOff = false;
                SeeThroughFade.Suppressed = false;
                float diff = Diff(on, off), shows = Diff(off, gone);
                if (leader.Count > 0 && shows > .02f)
                {
                    blocked--;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: b41 see-through: at {0:F0}°: the room's collider at {1:F0} units is on the line, but the leader shows without the fade ({2:F3}): not judged",
                        i * 22.5f, (hit - cam.transform.position).magnitude, shows));
                    continue;
                }
                lastBlockedYaw = modes.OrbitYaw;
                bool through = diff > .02f;
                if (through) seen++;
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: b41 see-through: at {0:F0}°: the room at {1:F0} units from the camera, boom pulled in {2:F1}, fade {3}, chest pixels differ by {4:F3} with the fade off (leader: {5} renderers, {6:F3} without them; chest at {7:F0},{8:F0})",
                    i * 22.5f, (hit - cam.transform.position).magnitude, modes.BoomPulledIn, SeeThroughFade.On, diff, leader.Count, shows, chest.x, chest.y));
                if (blocked <= 3) { Shot($"b41-see-through-{i * 22.5f:000}"); yield return Frames(2); SeeThroughFade.Suppressed = true; yield return Frames(1); Shot($"b41-see-through-{i * 22.5f:000}-off"); yield return Frames(2); SeeThroughFade.Suppressed = false; }
            }
            // the fade's cost: frame times uncapped in the last blocked view, the fade on against suppressed, alternated
            if (_costSeconds > 0 && blocked > 0)
            {
                if (lastBlockedYaw is float yaw) { modes.OrbitYaw = yaw; yield return Seconds(.5, "b41 see-through cost: settling"); }
                Application.targetFrameRate = -1;
                double onSum = 0, offSum = 0; int onN = 0, offN = 0;
                for (int round = 0; round < 6 && !_finish; round++)
                {
                    bool off = round % 2 == 1;
                    SeeThroughFade.Suppressed = off;
                    yield return Frames(10);
                    double end = Time.realtimeSinceStartupAsDouble + _costSeconds / 6.0;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        Progress("b41 see-through: measuring the cost");
                        yield return null;
                        if (off) { offSum += Time.unscaledDeltaTime; offN++; } else { onSum += Time.unscaledDeltaTime; onN++; }
                    }
                }
                SeeThroughFade.Suppressed = false;
                SelfTestInput.ApplyFrameCap(FrameRate);
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: b41 see-through cost: frame {0:F3} ms with the fade ({1} frames), {2:F3} ms without ({3} frames): {4:+0.000;-0.000} ms",
                    onSum * 1000 / Math.Max(1, onN), onN, offSum * 1000 / Math.Max(1, offN), offN, (onSum / Math.Max(1, onN) - offSum / Math.Max(1, offN)) * 1000));
            }
            modes.Zoom = zoom;
            Verdict(mostIn < .01f, $"b41 see-through: the boom was never pulled in at scenery (at most {mostIn:F2} units)");
            Verdict(blocked == 0 || seen == blocked, $"b41 see-through: the leader's chest shows through the room in every blocked view ({seen} of {blocked} of 16 views blocked)");
            if (blocked == 0) Debug.Log("ffx selftest ops-cameras: b41 see-through: nothing stood in the way here (no view to judge)");
        }

        private static float Diff(Color[] a, Color[] b)
        {
            float d = 0;
            for (int k = 0; k < a.Length; k++) d += Mathf.Abs(a[k].r - b[k].r) + Mathf.Abs(a[k].g - b[k].g) + Mathf.Abs(a[k].b - b[k].b);
            return d / a.Length;
        }

        /// <summary>The leader's drawn renderers (not already hidden), for a picture without the leader.</summary>
        private static List<Renderer> LeaderRenderers(CameraModes modes)
        {
            var list = new List<Renderer>();
            if (modes.LeaderSlot < 0 || StateView3D.Instance?.ActorRoot((ushort)modes.LeaderSlot) is not { } root) return list;
            foreach (var r in root.GetComponentsInChildren<Renderer>()) if (!r.forceRenderingOff) list.Add(r);
            return list;
        }

        /// <summary>A 9×9 block of the world camera's picture around a screen point, rendered now.</summary>
        private static Color[] Grab(Camera cam, Vector3 at)
        {
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
            var was = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = was;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            int x = Mathf.Clamp((int)at.x - 4, 0, rt.width - 9), y = Mathf.Clamp((int)at.y - 4, 0, rt.height - 9);
            var tex = new Texture2D(9, 9, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(x, y, 9, 9), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = tex.GetPixels();
            Destroy(tex);
            return px;
        }

        // ---- lane B39: the leader turned by the first-person view ----------------------------------------------------

        private const float TurnLimit = 6;
        private const int TalkKind = 2;
        private int _suspendedChecks, _staleAsks, _staleWrites;

        private static Api.Actor? LeaderActor()
        {
            foreach (var f in GameHost.Instance!.View.Actors())
                if (f.Actor.Player && f.Shown) return f.Actor;
            return null;
        }

        /// <summary>Waits until the leader's facing is within <see cref="TurnLimit"/>° of <paramref name="heading"/>
        /// (failing when it hasn't come nearer for 5 s), and says how far the leader moved meanwhile.</summary>
        private IEnumerator FaceTo(float heading, string tag, Action<float, float> done)
        {
            var start = Leader(State!)!.Value;
            float best = float.MaxValue, gap = 180;
            double began = Time.realtimeSinceStartupAsDouble, nearer = began;
            while (!_finish)
            {
                if (LeaderActor() is { } a)
                {
                    gap = CameraMath.HeadingGap(a.Yaw, heading);
                    if (gap < best - .5f) { best = gap; nearer = Time.realtimeSinceStartupAsDouble; }
                    Progress($"{tag}: turning, {gap:F1}° to go");
                    if (gap < TurnLimit) break;
                }
                if (Time.realtimeSinceStartupAsDouble - nearer > StallSeconds)
                {
                    var hs = Host.Game!.PlayerHeadingState(out uint w, out uint skip, out float facing, out float dir);
                    Verdict(false, $"{tag}: the leader didn't turn to the view ({gap:F1}° off for {StallSeconds:F0} s; seam {(hs ? $"writes {w}, last skip {skip}, facing {facing:F3}, direction {dir:F3}" : "missing")}; asked {heading:F3})");
                    yield break;
                }
                yield return null;
            }
            yield return Frames(10);
            var end = Leader(State!)!.Value;
            done(gap, new Vector2(end.x - start.x, end.z - start.z).magnitude);
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: {0}: faced the view in {1:F2} s", tag, Time.realtimeSinceStartupAsDouble - began));
        }

        private IEnumerator Turn(CameraModes modes)
        {
            const string tag = "turn";
            if (!Host.Game!.HasPlayerHeading) { Verdict(false, "turn: the plug-in has no ffxu_set_player_heading"); yield break; }
            Cameras.CameraModes.ForcedTurn = true;
            modes.Ask(CameraMode.First);
            double drawnBy = Time.realtimeSinceStartupAsDouble + 30;
            while (modes.Drawn != CameraMode.First && Time.realtimeSinceStartupAsDouble < drawnBy && !_finish)
            {
                if (State is { } w && !w.World.PlayerControl && Time.realtimeSinceStartupAsDouble % 1 < .02) SelfTestInput.TapIfIdle(Host, 0x1c, 2);
                Progress($"{tag}: waiting for First person ({modes.Suspended})");
                yield return null;
            }
            Verdict(modes.Drawn == CameraMode.First, $"turn: First person is drawn ({modes.Drawn}, waiting on: {modes.Suspended})");
            if (_finish) yield break;
            yield return Seconds(.8, $"{tag}: settled");
            var a0 = LeaderActor()!;
            float entered = CameraMath.HeadingGap(a0.Yaw, modes.AskedHeading);
            Verdict(entered < TurnLimit, $"turn: entering First person, the view looks where the leader faces ({entered:F1}°)");

            // standing: a quarter turn, then a half turn, each faced without a step
            float baseYaw = modes.OrbitYaw;
            foreach (float by in new[] { 90f, 180f })
            {
                modes.OrbitYaw = baseYaw + by;
                yield return Frames(2);
                float asked = modes.AskedHeading;
                float gap = 0, moved = 0;
                yield return FaceTo(asked, $"{tag} {by:F0}°", (g, m) => { gap = g; moved = m; });
                if (_finish) yield break;
                Verdict(moved < 1.5f, $"turn: standing, the view turned {by:F0}° turned the leader to face it ({gap:F1}° off) without a step ({moved:F2} units)");
                baseYaw = modes.OrbitYaw;
            }

            // a talk in front of the view starts, one behind doesn't
            yield return Talk(modes);
            if (_finish) yield break;

            // walk, then back to Game and Third: he keeps the view's heading
            yield return Steady(modes, $"{tag}: First person again");
            if (_finish) yield break;
            var here = Leader(State!)!.Value;
            float walkYaw = modes.OrbitYaw, run = -1;
            foreach (float offset in new[] { 0f, 90f, -90f, 180f, 45f, -45f })
            {
                float yaw = modes.OrbitYaw + offset;
                float r = modes.OpenRun(here, new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad)), 120);
                if (r > run + 5) { run = r; walkYaw = yaw; }
            }
            modes.OrbitYaw = walkYaw;
            yield return Frames(2);
            float viewHeading = modes.AskedHeading;
            yield return FaceTo(viewHeading, $"{tag}: before the walk", (g, m) => { });
            if (_finish) yield break;
            var from = Leader(State!)!.Value;
            Press(Key.UpArrow);
            yield return Seconds(1, $"{tag}: walking in First person");
            Press();
            yield return Seconds(.6, $"{tag}: stopped");
            var to = Leader(State!)!.Value;
            var walked = new Vector2(to.x - from.x, to.z - from.z);
            float facingWalk = Vector2.Angle(CameraMath.HeadingDirection(LeaderActor()!.Yaw), walked);
            Verdict(walked.magnitude > 5 && facingWalk < 20, $"turn: walking forward, the leader faces the walk ({facingWalk:F1}° over {walked.magnitude:F1} units: the heading maths match the game's)");
            foreach (var mode in new[] { CameraMode.Game, CameraMode.Third })
            {
                modes.Ask(mode);
                yield return Seconds(1.2, $"{tag}: {CameraMath.Names[(int)mode]} after the walk");
                float kept = CameraMath.HeadingGap(LeaderActor()!.Yaw, viewHeading);
                Verdict(kept < TurnLimit + 4, $"turn: back in {CameraMath.Names[(int)mode]}, the leader faces where the view looked ({kept:F1}°)");
                Shot($"turn-{(mode == CameraMode.Game ? "game" : "third")}-after-walk");
            }

            // the setting off: the view turns, the leader doesn't
            Cameras.CameraModes.ForcedTurn = false;
            modes.Ask(CameraMode.First);
            yield return Seconds(1.2, $"{tag}: First person with the setting off");
            float before = LeaderActor()!.Yaw;
            modes.OrbitYaw += 90;
            yield return Seconds(1.5, $"{tag}: setting off, view turned");
            float stayed = CameraMath.HeadingGap(LeaderActor()!.Yaw, before);
            Verdict(stayed < 2, $"turn: with \"First person turns the leader\" off, the leader kept his heading ({stayed:F1}°)");
            Cameras.CameraModes.ForcedTurn = true;

            // the clip: the same turn seen from Third person (the self-check's own hook asks it there)
            modes.Ask(CameraMode.Third);
            yield return Seconds(1.5, $"{tag}: Third person for the clip");
            float face = LeaderActor()!.Yaw;
            modes.OrbitYaw = CameraMath.ViewYawForHeading(face) + 150; // from behind and to one side
            float zoom = modes.Zoom;
            modes.Zoom = 0; // the boom at its shortest, so the turn shows
            yield return Seconds(.8, $"{tag}: clip framing");
            Shot("turn-third-before");
            _clip?.Start("turn-third", 240);
            modes.TestHeading = CameraMath.WrapRadians(face + Mathf.PI / 2);
            yield return FaceTo(modes.TestHeading, $"{tag}: clip quarter", (g, m) => { });
            modes.TestHeading = CameraMath.WrapRadians(face - Mathf.PI / 2);
            yield return FaceTo(modes.TestHeading, $"{tag}: clip half", (g, m) => { });
            modes.TestHeading = float.NaN;
            yield return Seconds(.6, $"{tag}: clip end");
            Shot("turn-third-after");
            modes.Zoom = zoom;
            Cameras.CameraModes.ForcedTurn = null;
            modes.Ask(CameraMode.Game);
            yield return Seconds(.8, $"{tag}: back to Game");
            Verdict(_suspendedChecks > 0 && _staleAsks == 0 && _staleWrites == 0, $"turn: while First person gave way to the game's scenes, nothing was asked and nothing written ({_suspendedChecks} frames checked, {_staleAsks} asks, {_staleWrites} writes)");
            Host.Game!.PlayerHeadingState(out uint writes, out uint last, out _, out _);
            Debug.Log($"ffx selftest ops-cameras: turn: the seam wrote {writes} times (last skip {last})");
        }

        /// <summary>Waits until the player has had the control, First person drawn and no message up, for 1 s
        /// (confirming through a scene that took it), so a Confirm that follows is judged on its own.</summary>
        private IEnumerator Steady(CameraModes modes, string tag)
        {
            double since = -1, end = Time.realtimeSinceStartupAsDouble + 40, next = 0;
            uint suspendedWrites = uint.MaxValue;
            while (!_finish && Time.realtimeSinceStartupAsDouble < end)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                // while First person gives way (a talk, a scene), nothing is asked and nothing is written
                if (modes.Drawn != CameraMode.First && Host.Game!.PlayerHeadingState(out uint seamWrites, out _, out _, out _))
                {
                    _suspendedChecks++;
                    if (!float.IsNaN(modes.AskedHeading)) _staleAsks++;
                    if (suspendedWrites == uint.MaxValue) suspendedWrites = seamWrites;
                    else if (seamWrites != suspendedWrites) { _staleWrites += (int)(seamWrites - suspendedWrites); suspendedWrites = seamWrites; }
                }
                else suspendedWrites = uint.MaxValue;
                bool ok = State is { } s && s.World.PlayerControl && s.Messages.Count == 0 && modes.Drawn == CameraMode.First;
                if (!ok) { since = -1; if (now >= next && State is { } w && (w.Messages.Count > 0 || !w.World.PlayerControl) && SelfTestInput.TapIfIdle(Host, 0x2e, 2)) { next = now + .6; } }
                else if (since < 0) since = now;
                Progress($"{tag}: waiting for the control ({modes.Suspended})");
                if (since >= 0 && now - since >= 1) yield break;
                yield return null;
            }
            Verdict(false, $"{tag}: the control didn't come back within 40 s");
        }

        /// <summary>
        /// The nearest person: walked to in First person, then Confirm with the view (and so the leader) turned away
        /// (nothing may start) and turned to them (a talk or a check must start). Not run when no one is near enough to
        /// reach (logged).
        /// </summary>
        private IEnumerator Talk(CameraModes modes)
        {
            const string tag = "turn: talk";
            Vector3? target = null;
            int slot = -1;
            float nearest = float.MaxValue;
            var here = Leader(State!)!.Value;
            foreach (var f in Host.View.Actors())
            {
                if (f.Actor.Player || !f.Shown || f.Actor.Kind != TalkKind || f.Actor.Parent >= 0) continue;
                float d = (f.Root.Origin - here).magnitude;
                if (d < nearest) { nearest = d; target = f.Root.Origin; slot = f.Actor.Slot; }
            }
            // the game talks only within touching distance: walk up until the person blocks the walk
            float reach = Mathf.Max(6, modes.LeaderHeight * .6f);
            if (target == null || nearest > modes.LeaderHeight * 25)
            {
                Debug.Log($"ffx selftest ops-cameras: {tag}: no one near enough ({(target == null ? "none shown" : nearest.ToString("F0", CultureInfo.InvariantCulture) + " units")}): the talk check is not run");
                _report.AppendLine("skip turn: talk check not run (no one near)");
                yield break;
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: {0}: slot {1} at {2:F0} units", tag, slot, nearest));
            Vector3 Target() { foreach (var f in Host.View.Actors()) if (f.Actor.Slot == slot) return f.Root.Origin; return target!.Value; }
            float YawTo(Vector3 p, Vector3 t) => Mathf.Atan2(t.x - p.x, t.z - p.z) * Mathf.Rad2Deg;
            // walk up to them (in First person, the view kept on them)
            double lastNearer = Time.realtimeSinceStartupAsDouble;
            float best = nearest;
            Press(Key.UpArrow);
            while (!_finish)
            {
                yield return null;
                if (State is not { } s || Leader(s) is not { } p) continue;
                if (modes.Drawn != CameraMode.First) { Press(); Debug.Log($"ffx selftest ops-cameras: {tag}: walk suspended ({modes.Suspended}): the talk check is not run"); _report.AppendLine("skip turn: talk check not run (walk suspended)"); yield break; }
                var t = Target();
                modes.OrbitYaw = YawTo(p, t);
                float d = new Vector2(t.x - p.x, t.z - p.z).magnitude;
                if (d < best - .3f) { best = d; lastNearer = Time.realtimeSinceStartupAsDouble; }
                Progress($"{tag}: walking up, {d:F0} units");
                if (d < reach) break;
                if (Time.realtimeSinceStartupAsDouble - lastNearer > 1.2) break; // stopped against them or something between
            }
            Press();
            yield return Seconds(.6, $"{tag}: arrived");
            float at = new Vector2(Target().x - Leader(State!)!.Value.x, Target().z - Leader(State!)!.Value.z).magnitude;
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: {0}: stood {1:F1} units from them (reach {2:F1})", tag, at, reach));
            if (at > modes.LeaderHeight * 1.5f)
            {
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: {0}: got no nearer than {1:F0} units: the talk check is not run", tag, at));
                _report.AppendLine("skip turn: talk check not run (couldn't reach)");
                yield break;
            }
            // behind: turn the view away; Confirm must start nothing
            modes.OrbitYaw = YawTo(Leader(State!)!.Value, Target()) + 180;
            yield return Frames(2);
            yield return FaceTo(modes.AskedHeading, $"{tag}: turned away", (g, m) => { });
            if (_finish) yield break;
            yield return Steady(modes, $"{tag}: turned away");
            if (_finish) yield break;
            Shot("turn-talk-away");
            Host.TapUpdates(0x2e, 2);
            bool started = false;
            double until = Time.realtimeSinceStartupAsDouble + 1.5;
            while (Time.realtimeSinceStartupAsDouble < until) { Progress($"{tag}: confirm, turned away"); if (State is { } s && s.Messages.Count > 0) started = true; yield return null; }
            // logged only: each person has its own talk angle (Native_SetTalkAngle, worker +0x3c), and Besaid's
            // blitzers can be talked to from any side; the decisive check is the one in front below
            Debug.Log($"ffx selftest ops-cameras: turn: talk: Confirm with the view turned away {at:F0} units off {(started ? "started a talk (this person's talk angle takes any side)" : "started nothing")}");
            if (started)
            {
                yield return Steady(modes, $"{tag}: after the talk from behind");
                if (_finish) yield break;
                started = false;
            }
            // in front: turn the view to them; Confirm must start a talk
            modes.OrbitYaw = YawTo(Leader(State!)!.Value, Target());
            yield return Frames(2);
            yield return FaceTo(modes.AskedHeading, $"{tag}: turned to them", (g, m) => { });
            if (_finish) yield break;
            yield return Steady(modes, $"{tag}: turned to them");
            if (_finish) yield break;
            // still facing them after any scene (the game may have turned him)
            yield return FaceTo(modes.AskedHeading, $"{tag}: facing them", (g, m) => { });
            if (_finish) yield break;
            Host.TapUpdates(0x2e, 2);
            until = Time.realtimeSinceStartupAsDouble + 3;
            while (Time.realtimeSinceStartupAsDouble < until && !started) { Progress($"{tag}: confirm, facing them"); if (State is { } s && s.Messages.Count > 0) started = true; yield return null; }
            Shot("turn-talk-front");
            Verdict(started, "turn: Confirm with the view turned to the person started a talk");
            if (_finish) yield break;
            // through the talk
            yield return Steady(modes, $"{tag}: through the talk");
            if (_finish) yield break;
            yield return Seconds(.6, $"{tag}: after the talk");
        }

        private IEnumerator Cost(CameraModes modes, string tag)
        {
            if (_costSeconds <= 0) yield break;
            double end = Time.realtimeSinceStartupAsDouble + _costSeconds;
            double sum = 0, worst = 0;
            int frames = 0;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                Progress($"{tag}: measuring the cost");
                yield return null;
                double ms = modes.CostMs;
                sum += ms; worst = Math.Max(worst, ms); frames++;
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: cost {0}: mean {1:F4} ms, worst running mean {2:F4} ms over {3} frames ({4:F1} fps)",
                tag, frames > 0 ? sum / frames : 0, worst, frames, frames / Math.Max(1.0, _costSeconds)));
        }

        /// <summary>A picture at the end of a frame; a hidden run's first read-backs can be blank, so it retries those.</summary>
        private IEnumerator Picture(string file)
        {
            double luma = 0;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                yield return new WaitForEndOfFrame();
                var shot = ScreenCapture.CaptureScreenshotAsTexture();
                var px = shot.GetPixels32();
                long sum = 0; int n = 0;
                for (int i = 0; i < px.Length; i += Math.Max(1, px.Length / 4096)) { sum += px[i].r + px[i].g + px[i].b; n++; }
                luma = n > 0 ? sum / (n * 3.0) : 0;
                if (luma >= 5 || attempt == 5) File.WriteAllBytes(file, shot.EncodeToPNG());
                Destroy(shot);
                if (luma >= 5) break;
                Progress($"picture {Path.GetFileName(file)} blank, retrying");
                yield return Frames(10);
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx selftest ops-cameras: picture {0} (mean luma {1:F1})", file, luma));
        }

        /// <summary>Lane B104: third-person see-through pictures for a room (optional warp, yaw scan or explicit yaws).</summary>
        private IEnumerator SeeThroughShots(CameraModes modes, string dirArg)
        {
            string dir = Path.IsPathRooted(dirArg) ? dirArg : Path.Combine(Paths.Data, dirArg);
            Directory.CreateDirectory(dir);
            int warp = GameSettings.Int("ops-warp", -1);
            if (warp >= 0 && State!.World.Map != warp)
            {
                Progress($"warping to map {warp}");
                if (!Host.Game!.RequestMapJump((ushort)warp, 0))
                {
                    Finish(false, $"RequestMapJump({warp}) refused: {Host.Game.LastError}");
                    yield break;
                }
                double deadline = Time.realtimeSinceStartupAsDouble + 20;
                double settled = -1;
                while (!_finish)
                {
                    var s = State;
                    bool ok = WarpWait.IsReady(Host, warp, requireControl: true) && s != null
                        && !s.World.SceneLoading && Leader(s) != null && StateView3D.Instance is { ModelsPending: 0 };
                    if (ok && settled < 0) settled = Time.realtimeSinceStartupAsDouble;
                    if (!ok) settled = -1;
                    if (settled >= 0 && Time.realtimeSinceStartupAsDouble - settled > 1.2) break;
                    if (Time.realtimeSinceStartupAsDouble > deadline)
                    {
                        Finish(false, $"warp to map {warp} timed out (map={s?.World.Map} level={s?.World.Level} ctrl={s?.World.PlayerControl})");
                        yield break;
                    }
                    Progress($"waiting for map {warp}");
                    yield return null;
                }
                if (_finish) yield break;
                Debug.Log($"ffx selftest ops-cameras: warped to {State!.World.Level} map {State.World.Map} scene3d={State.Camera.Scene3d}");
            }
            modes.Ask(CameraMode.Third);
            yield return Seconds(1.2, "see-shots: entering third person");
            Verdict(modes.Drawn == CameraMode.Third, $"see-shots: Third person drawn ({modes.Drawn}, waiting on: {modes.Suspended})");
            if (_finish) yield break;
            double waitRoom = Time.realtimeSinceStartupAsDouble + 4.5;
            while (!modes.RoomCollidersReady && Time.realtimeSinceStartupAsDouble < waitRoom) { Progress("see-shots: room colliders"); yield return null; }
            var cam = StateView3D.ClassicCamera!;
            string look = Looks.LiveLook.Classic ? "classic" : "remastered";
            float zoom = float.TryParse(GameSettings.Arg("ops-zoom"), NumberStyles.Float, CultureInfo.InvariantCulture, out float zArg) ? zArg : 2.2f;
            modes.Zoom = zoom;
            if (GameSettings.Arg("ops-yaws") is { } yawsArg && yawsArg.Length > 0)
            {
                bool allSizes = GameSettings.Flag("ops-sizes");
                var prevSize = CameraModes.SeeThroughSize;
                foreach (var part in yawsArg.Split(','))
                {
                    if (!float.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float yaw)) continue;
                    modes.OrbitYaw = yaw;
                    yield return Seconds(.5, $"see-shots: yaw {yaw:F0}");
                    string tag = $"m{State!.World.Map}-{look}-y{Mathf.RoundToInt(yaw):000}";
                    if (allSizes)
                    {
                        foreach (var (sz, suffix) in new[] { (SeeThroughSize.Small, "small"), (SeeThroughSize.Normal, "normal"), (SeeThroughSize.Large, "large") })
                        {
                            CameraModes.SeeThroughSize = sz;
                            yield return Frames(3);
                            yield return Picture(Path.Combine(dir, $"{tag}-{suffix}.png"));
                        }
                        CameraModes.SeeThroughSize = prevSize;
                    }
                    else
                    {
                        yield return Picture(Path.Combine(dir, tag + ".png"));
                    }
                    if (GameSettings.Flag("ops-with-off"))
                    {
                        SeeThroughFade.Suppressed = true;
                        yield return Frames(3);
                        yield return Picture(Path.Combine(dir, tag + "-off.png"));
                        SeeThroughFade.Suppressed = false;
                        yield return Frames(2);
                    }
                }
                if (GameSettings.Flag("ops-menu-shot"))
                {
                    yield return _input.DoubleTapAndWait(Key.Backslash, () => OperationsMenu.Open, StallSeconds,
                        onFrame: () => Progress("ops-menu-shot: opening menu"));
                    yield return Frames(4);
                    yield return Picture(Path.Combine(dir, $"menu-{look}.png"));
                    yield return _input.DoubleTapAndWait(Key.Backslash, () => !OperationsMenu.Open && !Host.Captured, StallSeconds,
                        onFrame: () => Progress("ops-menu-shot: closing menu"));
                    yield return Frames(2);
                }
                yield break;
            }
            float gameYaw = Mathf.Atan2(modes.GameForward.x, modes.GameForward.y) * Mathf.Rad2Deg;
            int saved = 0;
            for (int i = 0; i < 16 && !_finish; i++)
            {
                float yaw = Mathf.Repeat(gameYaw + i * 22.5f, 360f);
                modes.OrbitYaw = yaw;
                yield return Seconds(.45, $"see-shots scan {i}/16");
                bool hitOk = modes.SceneryHit(cam, out var hit);
                float hitDist = hitOk ? (hit - cam.transform.position).magnitude : -1f;
                float fullDist = (modes.Chest - cam.transform.position).magnitude;
                float span = fullDist - modes.LeaderHeight * ThirdPersonView.SeeMarginHeights;
                bool inSpan = hitOk && hitDist < span;
                float diff = 0, shows = 0;
                if (inSpan)
                {
                    var chest = cam.WorldToScreenPoint(modes.Chest);
                    if (chest.z > 0)
                    {
                        var on = Grab(cam, chest);
                        SeeThroughFade.Suppressed = true;
                        var off = Grab(cam, chest);
                        var leader = LeaderRenderers(modes);
                        foreach (var r in leader) r.forceRenderingOff = true;
                        var gone = Grab(cam, chest);
                        foreach (var r in leader) r.forceRenderingOff = false;
                        SeeThroughFade.Suppressed = false;
                        diff = Diff(on, off);
                        shows = Diff(off, gone);
                    }
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx selftest ops-cameras: see-shots scan map={0} {1} yaw={2:F1} (rel {3:F1}) hit={4:F1}/{5:F1} inSpan={6} diff={7:F3} shows={8:F3} leaderY={9:F1}",
                    State!.World.Map, look, yaw, i * 22.5f, hitDist, fullDist, inSpan, diff, shows, modes.LeaderPosition.y));
                if (inSpan && shows <= .05f && saved < 6)
                {
                    saved++;
                    string tag = $"scan-m{State.World.Map}-{look}-y{Mathf.RoundToInt(yaw):000}";
                    yield return Picture(Path.Combine(dir, tag + ".png"));
                }
            }
            if (saved == 0)
            {
                // still capture 4 cardinal angles so we can see the room even if the start spot is open
                for (int i = 0; i < 4 && !_finish; i++)
                {
                    float yaw = Mathf.Repeat(gameYaw + i * 90f, 360f);
                    modes.OrbitYaw = yaw;
                    yield return Seconds(.45, $"see-shots fallback {i}/4");
                    yield return Picture(Path.Combine(dir, $"scan-m{State!.World.Map}-{look}-y{Mathf.RoundToInt(yaw):000}.png"));
                }
            }
        }

        private void Shot(string name)
        {
            if (_clipDir == null) return;
            ScreenCapture.CaptureScreenshot(Path.Combine(Path.GetFullPath(_clipDir), name + ".png"));
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            CameraModes.Instance?.Ask(CameraMode.Game);
            _input.Dispose();
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-ops-cameras: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f); // the clip's last frames are written on worker threads
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        /// <summary>Every rendered frame of a part as a JPEG, with the game's update and time (lane R5's writer).</summary>
        private sealed class ClipWriter
        {
            private readonly string _dir;
            private string _tag = "";
            private int _left, _frame, _pending;
            private readonly StreamWriter _csv;
            public ClipWriter(string dir)
            {
                _dir = dir;
                Directory.CreateDirectory(dir);
                _csv = new StreamWriter(Path.Combine(dir, "frames.csv")) { AutoFlush = true };
                _csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}; {SystemInfo.graphicsDeviceType}");
                _csv.WriteLine("clip,frame,update,mode,real_time_s");
            }
            public void Start(string tag, int frames) { _tag = tag; _left = frames; _frame = 0; Directory.CreateDirectory(Path.Combine(_dir, tag)); }
            public void Frame(Api.Snapshot s, GameStateView view)
            {
                if (_left <= 0) return;
                if (_pending > 24) { _csv.WriteLine($"{_tag},skipped,{s.Update},,{Time.realtimeSinceStartupAsDouble:F4}"); return; }
                _left--;
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_dir, _tag, $"{_frame:0000}.jpg");
                _csv.WriteLine($"{_tag},{_frame},{s.Update},{CameraModes.Instance?.Drawn},{Time.realtimeSinceStartupAsDouble:F4}");
                _frame++;
                _pending++;
                int w = rt.width, h = rt.height;
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { System.Threading.Interlocked.Decrement(ref _pending); return; }
                    var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                            File.WriteAllBytes(file, jpg.ToArray());
                            jpg.Dispose();
                        }
                        finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _pending); }
                    });
                });
            }
        }
    }
}
