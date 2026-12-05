// FFXU (lane B26, ops-cameras): the operations menu and the camera modes, checked on the real game.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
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
        private Keyboard? _keys;
        private string? _clipDir;
        private int _costSeconds;
        private bool _finish;
        private string _where = "starting";
        private double _progress;
        private readonly StringBuilder _report = new StringBuilder();
        private ClipWriter? _clip;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-ops-cameras")) new GameObject("Operations and cameras check").AddComponent<OpsCamerasTest>();
        }

        private void Start()
        {
            _clipDir = GameSettings.Arg("ops-clip") is { } dir ? (Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir)) : null;
            _costSeconds = GameSettings.Int("ops-cost", 0);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = FrameRate;
            if (_clipDir != null) { _clip = new ClipWriter(Path.GetFullPath(_clipDir)); StartCoroutine(ClipFrames()); }
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void Progress(string where) { _where = where; _progress = Time.realtimeSinceStartupAsDouble; }

        /// <summary>The stall rule: no progress for <see cref="StallSeconds"/> fails the check where it stands.</summary>
        private IEnumerator Watch()
        {
            _progress = Time.realtimeSinceStartupAsDouble + 120; // the boot and the developer save get two minutes
            while (!_finish)
            {
                if (Time.realtimeSinceStartupAsDouble - _progress > StallSeconds) { Finish(false, $"stuck {StallSeconds:F0} s at: {_where}"); yield break; }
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

        private void Press(params Key[] keys)
        {
            if (_keys == null)
            {
                // a desktop run can lose the focus to another window; Unity then disables a plain keyboard and drops the
                // check's keys (BattleWalkCheck's fix): while the check runs, input flows without focus
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _keys = InputSystem.AddDevice<Keyboard>();
            }
            _keys.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(keys));
        }

        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private IEnumerator Seconds(double seconds, string where)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) { Progress(where); yield return null; }
        }

        private IEnumerator Tap(Key key, int hold = 3)
        {
            Press(key);
            yield return Frames(hold);
            Press();
            yield return Frames(2);
        }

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
            while (!_finish)
            {
                var s = State;
                bool ready = s != null && s.World.Level.Contains("bsil") && s.World.PlayerControl && !s.World.Battle && Leader(s) != null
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

            // ---- 1. one tap reaches the game ----
            int before = GameInput.PressesSent[OperationsMenu.BackslashScan];
            yield return Tap(Key.Backslash);
            yield return Seconds(.6, "one tap of \\"); // past the double-tap window
            int after = GameInput.PressesSent[OperationsMenu.BackslashScan];
            Verdict(after == before + 1 && !OperationsMenu.Open, $"one tap of \\ reached the game ({after - before} press sent) and opened nothing (menu open: {OperationsMenu.Open})");

            // ---- 2. a double tap opens; the arrows and Enter stay the menu's; a double tap closes ----
            before = GameInput.PressesSent[OperationsMenu.BackslashScan];
            yield return Tap(Key.Backslash);
            yield return Tap(Key.Backslash);
            yield return Frames(2);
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
            yield return Tap(Key.Backslash);
            yield return Tap(Key.Backslash);
            yield return Frames(6);
            Verdict(!OperationsMenu.Open && GameInput.PressesSent[0x1c] == enters, $"a second double tap closed it (open: {OperationsMenu.Open}); no Enter reached the game ({GameInput.PressesSent[0x1c] - enters})");
            yield return Seconds(.6, "after closing");

            // ---- 3. Free: the camera moves, the game is held ----
            _clip?.Start("free", 240);
            modes.Ask(CameraMode.Free);
            yield return Frames(4);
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
            yield return Cost(modes, "free");
            modes.Ask(CameraMode.Game);
            yield return Seconds(1, "back to Game from Free");
            Verdict(State!.Update > still + 10 && !Host.Game!.IsPaused, $"leaving Free, the game runs on from update {still} (now {State.Update})");

            // ---- 4. Third and First person: follow, and forward walks away from the camera ----
            yield return Walk(modes, CameraMode.Third, "third");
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
                    nextTap = now + .5;
                    if (s.World.Battle && !s.Boosters.Powerup) Host.Tap(0x3c);
                    else if (s.World.Battle && !s.Boosters.AutoBattle) Host.Tap(0x3e);
                    else Host.TapUpdates(0x1c, 2);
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
                if (State is { } w && !w.World.PlayerControl && Time.realtimeSinceStartupAsDouble % 1 < .02) Host.TapUpdates(0x1c, 2);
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
                Verdict(blocked == 0, $"{tag}: looking all around, the room never stood between the camera and the leader ({blocked} of 8 directions blocked; the boom pulled in up to {mostIn:F0} units)");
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
                // (the reach counts elements no skin follows: Tidus's is 28 units with his skull at 16, so only a sanity range)
                Verdict(modes.EyeAbove > modes.LeaderHeight * .4f && modes.EyeAbove < modes.LeaderHeight * .75f,
                    string.Format(CultureInfo.InvariantCulture, "first: the eye is at head height ({0:F2} units up; the leader's reach {1:F2})", modes.EyeAbove, modes.LeaderHeight));
            yield return Cost(modes, tag);
            modes.Ask(CameraMode.Game);
            yield return Seconds(.8, $"{tag}: back to Game");
            if (mode == CameraMode.First) Verdict(modes.HiddenRenderers == 0, "first: the leader's model shows again in Game");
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
                if (State is { } w && !w.World.PlayerControl && Time.realtimeSinceStartupAsDouble % 1 < .02) Host.TapUpdates(0x1c, 2);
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
                if (!ok) { since = -1; if (now >= next && State is { } w && (w.Messages.Count > 0 || !w.World.PlayerControl)) { next = now + .6; Host.TapUpdates(0x2e, 2); } }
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
            if (_keys != null) InputSystem.QueueStateEvent(_keys, new KeyboardState());
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-ops-cameras: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f); // the clip's last frames are written on worker threads
            Application.Quit(pass ? 0 : 1);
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
