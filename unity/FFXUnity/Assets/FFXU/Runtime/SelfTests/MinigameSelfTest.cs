// FFXU (lane B170, minigames-1x): the live check of the mini-game speed hold. Starts a timed mini-game from a
// developer save (talks to its worker and picks the menu rows a player would) or plays on with no mini-game, and
// watches the game's speed and ffxu_minigame_state: a mini-game must drop the speed to x1 while it runs and give the
// player's speed back after it; a walk or a battle with no mini-game must never hold.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-minigame --devsave=N --assume-focus --speed=2 [--minigame-talk=MAP:WORKER|MAP@X;Y;Z]
    /// [--minigame-leave=MAP,ENT] [--minigame-rows=R,R,...] [--minigame-warp=MAP,ENT] [--minigame-expect=REASON|none] [--minigame-seconds=S]
    /// [--minigame-battle=F,G,N] [--minigame-walk] [--minigame-confirm-any]</c>. Logs one line a second of the map, the speed and the
    /// mini-game state. With a talk, it walks to the worker and talks to it, then answers each choice window with the
    /// next of <c>--minigame-rows</c> (the row to pick, 0 first) and every other waiting window with Confirm.
    /// <c>--minigame-expect=REASON</c> passes once that reason dropped the speed to x1 and the speed came back to the
    /// player's after the game ended; <c>none</c> passes after <c>--minigame-seconds</c> (default 30) with no hold and
    /// the speed never below the player's. <c>--minigame-battle</c> asks for that battle and turns the game's auto-battle
    /// on; <c>--minigame-walk</c> walks the room back and forth with click-to-move.
    /// </summary>
    internal sealed class MinigameSelfTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c, DownScan = 0xd0, UpScan = 0xc8;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-minigame"))
                new GameObject("Minigame self-test").AddComponent<MinigameSelfTest>();
        }

        /// <summary>Parses <c>R,R,...</c> (rows, 0 first); bad entries are skipped.</summary>
        internal static List<int> ParseRows(string? arg)
        {
            var rows = new List<int>();
            if (string.IsNullOrWhiteSpace(arg)) return rows;
            foreach (var one in arg!.Split(','))
                if (int.TryParse(one, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) && r >= 0) rows.Add(r);
            return rows;
        }

        /// <summary>The reason named by <c>--minigame-expect</c>: a number, or <c>none</c> (0); -1 when absent.</summary>
        internal static int ParseExpect(string? arg)
        {
            if (string.IsNullOrWhiteSpace(arg)) return -1;
            if (string.Equals(arg, "none", StringComparison.OrdinalIgnoreCase)) return 0;
            return int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) && r >= 0 ? r : -1;
        }

        private bool _done;
        private int _expect = -1;
        private double _seconds = 30;
        private readonly List<int> _rows = new();
        private int _rowAt;
        private int _talkMap = -1, _talkWorker = -1, _warpMap = -1, _warpEntrance, _leaveMap = -1, _leaveEntrance;
        private Vector3? _talkPoint;
        private int[]? _battle;
        private bool _walk, _confirmAny;

        private void Start()
        {
            _expect = ParseExpect(GameSettings.Arg("minigame-expect"));
            _seconds = Math.Max(5, GameSettings.Int("minigame-seconds", 30));
            _rows.AddRange(ParseRows(GameSettings.Arg("minigame-rows")));
            // --minigame-talk=MAP:WORKER (a talk target) or MAP@X;Y;Z (walk to that game point and Confirm there)
            var talks = BlitzSelfTest.ParseTalks(GameSettings.Arg("minigame-talk"));
            if (talks.Count == 1)
            {
                _talkMap = talks[0].Map;
                if (talks[0].IsPoint) _talkPoint = talks[0].Game;
                else _talkWorker = talks[0].Worker;
            }
            BlitzSelfTest.ParseWarp(GameSettings.Arg("minigame-warp"), out _warpMap, out _warpEntrance);
            BlitzSelfTest.ParseWarp(GameSettings.Arg("minigame-leave"), out _leaveMap, out _leaveEntrance);
            if (GameSettings.Arg("minigame-battle") is { } b)
            {
                var p = b.Split(',');
                if (p.Length == 3 && int.TryParse(p[0], out int f) && int.TryParse(p[1], out int g) && int.TryParse(p[2], out int n))
                    _battle = new[] { f, g, n };
            }
            _walk = GameSettings.Flag("minigame-walk");
            // --minigame-confirm-any: Confirm every waiting window, not only those that wait for a key (mode 0x10);
            // Bevelle's conveyor sign waits for the confirm press with a plain window
            _confirmAny = GameSettings.Flag("minigame-confirm-any");
            if (_expect < 0) { Finish(false, "--minigame-expect=REASON|none is required"); return; }
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 150;
            GameHost? host = null;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                host = GameHost.Instance;
                if (host is { Error: { Length: > 0 } err }) { Finish(false, $"host error: {err}"); yield break; }
                if (host is { Started: true } && host.View.Current is { } s && s.World.PlayerControl
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)) break;
                yield return null;
            }
            if (host?.View.Current is not { } first || host.Game == null) { Finish(false, "no field control within 150 s"); yield break; }
            var game = host.Game;
            double player = game.Speed;
            Log($"start: map {first.World.Map} story {first.World.Story} speed x{player:0.##}");
            if (_expect > 0 && player <= 1 + 1e-6) { Finish(false, "run with --speed above 1 to see the drop"); yield break; }

            if (_warpMap >= 0)
            {
                // a save can open paused for a moment (a scene's hold): try again for up to 30 s, as the leave does
                bool ok = false;
                for (int tries = 0; tries < 30 && !ok; tries++)
                {
                    ok = game.RequestMapJump(_warpMap, _warpEntrance);
                    Log($"warp to {_warpMap},{_warpEntrance} {(ok ? "accepted" : "refused: " + game.LastError)}");
                    if (!ok) yield return new WaitForSeconds(1f);
                }
                if (!ok) { Finish(false, "warp refused"); yield break; }
            }
            if (_battle != null)
            {
                bool ok = game.RequestBattle(_battle[0], _battle[1], _battle[2]);
                Log($"battle {_battle[0]},{_battle[1]},{_battle[2]} {(ok ? "requested" : "refused: " + game.LastError)}");
                if (!ok) { Finish(false, "battle refused"); yield break; }
            }

            bool talked = _talkMap < 0, dropped = false, restored = false, walkOut = true;
            int heldReason = 0, maxReason = 0;
            double start = Time.realtimeSinceStartupAsDouble, end = start + _seconds, nextLine = 0, dropAt = 0;
            double minSpeed = player;
            uint lastTap = 0;
            Vector3 walkFrom = default;
            bool walkFromSet = false;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                if (host.Error.Length != 0) { Finish(false, $"host error: {host.Error}"); yield break; }
                if (host.View.Current is not { } s) continue;
                uint state = game.MinigameState();
                // lane B248: the dodge's own setting decides whether its reason (10) is a hold
                int reason = MinigameSpeed.Effective((int)(state & 0xff), MinigameSpeed.LightningAtOne);
                double speed = game.Speed;
                if (reason > maxReason) maxReason = reason;
                minSpeed = Math.Min(minSpeed, speed);
                if (now >= nextLine)
                {
                    nextLine = now + 1;
                    Log($"tick u{s.Update} map {s.World.Map} ev {s.World.Event} battle {s.World.Battle} ctl {s.World.PlayerControl}"
                        + $" msgs {s.Messages.Count}{FirstWindow(s)} speed x{speed:0.##} state 0x{state:x8} ({MinigameSpeed.ReasonName(reason)})");
                }
                if (_expect == 0)
                {
                    if (reason != 0) { Finish(false, $"false hold: {MinigameSpeed.ReasonName(reason)} (state 0x{state:x8}) in map {s.World.Map}"); yield break; }
                    if (speed < player - 1e-6) { Finish(false, $"speed fell to x{speed:0.##} with no mini-game in map {s.World.Map}"); yield break; }
                }
                else
                {
                    if (!dropped && reason == _expect && Math.Abs(speed - 1) <= 1e-6)
                    {
                        dropped = true;
                        dropAt = now;
                        heldReason = reason;
                        Log($"dropped: x1 for {MinigameSpeed.ReasonName(reason)} (state 0x{state:x8}) in map {s.World.Map}");
                        // the game must run the rest at x1 now; give it as long again to end
                        end = Math.Max(end, now + _seconds);
                        // --minigame-leave: end the mini-game by leaving its room (a match is too long for a run)
                        if (_leaveMap >= 0) StartCoroutine(Leave(game, now + 5));
                    }
                    if (dropped && !restored && reason == 0 && Math.Abs(speed - player) <= 1e-6)
                    {
                        restored = true;
                        Log($"restored: x{speed:0.##} after {now - dropAt:F1} s at x1 in map {s.World.Map}");
                        Finish(true, $"{MinigameSpeed.ReasonName(heldReason)} ran at x1 and the speed came back to x{player:0.##}");
                        yield break;
                    }
                }

                // the battle: the game's auto-battle fights it (F4)
                if (_battle != null && s.World.Battle && !s.Boosters.AutoBattle && unchecked(s.Update - lastTap) >= 30)
                {
                    lastTap = s.Update;
                    host.Tap(0x3e);
                }
                // the walk: back and forth across the room
                if (_walk && s.World.PlayerControl && !s.World.Battle && s.Messages.Count == 0 && ClickToMoveController.Instance is { } walker)
                {
                    if (!walkFromSet && LeaderPosition(host) is { } p0) { walkFrom = p0; walkFromSet = true; }
                    if (walkFromSet && !walker.IsWalking)
                    {
                        walker.WarmUpNow();
                        Vector3 goal = walkOut ? walkFrom + new Vector3(12f, 0, 12f) : walkFrom;
                        if (!walker.StartWalkToWorldPoint(goal) && walkOut) walker.StartWalkToWorldPoint(walkFrom + new Vector3(-12f, 0, -12f));
                        walkOut = !walkOut;
                    }
                }
                // the talk, once the room is in control
                if (!talked && s.World.Map == _talkMap && s.World.PlayerControl && s.Messages.Count == 0 && !s.World.Fading)
                {
                    talked = true;
                    if (_talkPoint is { } point) yield return TalkAt(host, s, point);
                    else yield return Talk(host, s, _talkWorker);
                    continue;
                }
                // the windows: the next row on a choice, Confirm on any other waiting window
                if (talked && _talkMap >= 0 && unchecked(s.Update - lastTap) >= 20)
                {
                    int scan = KeyFor(s);
                    if (scan != 0) { lastTap = s.Update; host.TapUpdates(scan, 2); }
                }
            }
            if (_expect == 0)
                Finish(true, $"{_seconds:F0} s with no hold, speed never below x{player:0.##} (min x{minSpeed:0.##})");
            else
                Finish(false, $"time out: dropped {dropped}, restored {restored}, highest reason seen {maxReason}");
        }

        private int KeyFor(Snapshot s)
        {
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                int rows = (int)(m.Flags >> 8);
                if (m.Choice >= 0 && rows > 0)
                {
                    int target = _rowAt < _rows.Count ? Math.Min(_rows[_rowAt], rows - 1) : 0;
                    if (m.Choice < target) return DownScan;
                    if (m.Choice > target) return UpScan;
                    Log($"choice: row {target} of {rows} (pick {_rowAt + 1})");
                    _rowAt++;
                    return ConfirmScan;
                }
                if ((m.Mode & 0x10) != 0 || _confirmAny) return ConfirmScan;
            }
            return 0;
        }

        /// <summary>The first open window's state, mode, flags and choice (a log aid: which window holds the run).</summary>
        private static string FirstWindow(Snapshot s)
        {
            if (s.Messages.Count == 0) return "";
            var m = s.Messages[0];
            return $" (w{m.Window} st {m.State} mode 0x{m.Mode:x2} flags 0x{m.Flags:x4} choice {m.Choice})";
        }

        private static Vector3? LeaderPosition(GameHost host)
        {
            foreach (var f in host.View.Actors())
                if (f.Actor.Player) return f.Root.Origin;
            return null;
        }

        private static IEnumerator Talk(GameHost host, Snapshot s0, int worker)
        {
            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) { Log("talk: no click-to-move"); yield break; }
            ctrl.WarmUpNow();
            double until = Time.realtimeSinceStartupAsDouble + 10;
            while (!ctrl.HasNav && Time.realtimeSinceStartupAsDouble < until) { yield return null; ctrl.WarmUpNow(); }
            FFXU.Interop.TalkTargetInfo target = default;
            bool found = false;
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                if (t.WorkerId == worker) { target = t; found = true; break; }
            }
            if (!found)
            {
                var ids = new System.Text.StringBuilder();
                for (int i = 0; i < ctrl.TalkTargetCount; i++) ids.Append(' ').Append(ctrl.GetTalkTarget(i).WorkerId);
                Log($"talk {s0.World.Map}:{worker}: not a talk target now (targets:{ids})");
                yield break;
            }
            bool started = ctrl.StartWalkToTalkTarget(target);
            Log($"talk {s0.World.Map}:{worker}: walk {(started ? "started" : "refused")} reach {target.Reach:F1}");
            if (!started) yield break;
            until = Time.realtimeSinceStartupAsDouble + 60;
            while (ctrl.IsWalking && Time.realtimeSinceStartupAsDouble < until) yield return null;
            if (ctrl.IsWalking) ctrl.StopWalk(WalkCancelReason.Stuck);
            Log($"talk {s0.World.Map}:{worker}: walk ended {ctrl.LastStopReason} confirms {ctrl.ConfirmsSent}");
            yield return new WaitForSeconds(1f);
            if (host.View.Current is { } s1 && s1.World.PlayerControl && s1.Messages.Count == 0)
            {
                host.TapUpdates(ConfirmScan, 2);
                Log($"talk {s0.World.Map}:{worker}: Confirm");
            }
        }

        private IEnumerator Leave(FFXU.Interop.FfxGame game, double at)
        {
            while (Time.realtimeSinceStartupAsDouble < at) yield return null;
            for (int tries = 0; tries < 30 && !_done; tries++)
            {
                if (game.RequestMapJump(_leaveMap, _leaveEntrance)) { Log($"leave: warp to {_leaveMap},{_leaveEntrance} accepted"); yield break; }
                Log($"leave: warp refused: {game.LastError}");
                yield return new WaitForSeconds(2f);
            }
        }

        /// <summary>Walks to a point in game space (the talk worker's own position) and presses Confirm there. A walk
        /// the game interrupts (a scene takes control) is tried again once control is back, up to four rounds.</summary>
        private static IEnumerator TalkAt(GameHost host, Snapshot s0, Vector3 gamePoint)
        {
            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) { Log("talk: no click-to-move"); yield break; }
            Vector3 goal = FFXU.Runtime.RoomMap.MapData.World(gamePoint.x, gamePoint.y, gamePoint.z);
            string name = string.Format(CultureInfo.InvariantCulture, "{0}@{1:F1};{2:F1};{3:F1}", s0.World.Map, gamePoint.x, gamePoint.y, gamePoint.z);
            for (int round = 1; round <= 4; round++)
            {
                // wait for control (a scene may hold it), at most 30 s
                double until = Time.realtimeSinceStartupAsDouble + 30;
                while (Time.realtimeSinceStartupAsDouble < until
                       && !(host.View.Current is { } c && c.World.PlayerControl && c.Messages.Count == 0)) yield return null;
                if (host.View.Current is not { } s1 || s1.World.Map != s0.World.Map) yield break;
                if (!s1.World.PlayerControl || s1.Messages.Count > 0) yield break; // a scene or window: the caller answers it
                ctrl.WarmUpNow();
                until = Time.realtimeSinceStartupAsDouble + 10;
                while (!ctrl.HasNav && Time.realtimeSinceStartupAsDouble < until) { yield return null; ctrl.WarmUpNow(); }
                bool started = ctrl.StartWalkToWorldPoint(goal);
                Log($"talk {name}: round {round} walk {(started ? "started" : "refused")}");
                if (started)
                {
                    until = Time.realtimeSinceStartupAsDouble + 40;
                    while (ctrl.IsWalking && Time.realtimeSinceStartupAsDouble < until) yield return null;
                    if (ctrl.IsWalking) ctrl.StopWalk(WalkCancelReason.Stuck);
                    Log($"talk {name}: round {round} walk ended {ctrl.LastStopReason}");
                    if (ctrl.LastStopReason == WalkCancelReason.ControlLost) continue;
                }
                for (int i = 0; i < 4; i++)
                {
                    if (host.View.Current is not { } s2 || !s2.World.PlayerControl || s2.Messages.Count > 0) yield break;
                    SelfTestInput.TapIfIdle(host, ConfirmScan, 2);
                    Log($"talk {name}: Confirm {i + 1}");
                    yield return new WaitForSeconds(1f);
                }
            }
        }

        private static void Log(string line) => Debug.Log("ffx selftest minigame: " + line);

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Log($"{(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
