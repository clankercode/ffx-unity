// FFXU (lane B463b round 2, airship-map-design): the live board run of our airship screen (--selftest-airship-ui-board
// with --airship-map-board --airship-ui=<take>). Boots a field save, jumps to the NavMap room (382) and opens the game's
// own destination list; the board host takes it over and runs our screen (AirshipUiBoardScreen) in the core view's
// place. Checks, against the running game: the screen's rows are the game's own list in its order, and it opens on the
// row the game's cursor is on; a pick made on it (the keys for list rows, the pointer for a marked place) brings the
// game's own cursor to that destination and the game asks its own question (answered No each time, so nothing
// travels); while the board drives the game's cursor the screen holds still on the pick; after No the screen opens again
// on the game's row with nothing chosen; Back un-chooses a choice, and with nothing chosen leaves the game's list.
// The extras too: the recent destinations (seeded in memory for the run: the player's own airship-ui.json is never
// read into the check or written) show in the game's list order of flights and pick by key 1-5 and by pointer; the
// game's airship is tagged on the map; a hover moves the cursor and the course runs from the ship to it; the look switch
// (V) cross-fades to the other look on the same row with the same choice, lets the old one go, and switches back.
// --airship-ui-shots=DIR takes stills and a 60 fps clip (a key pick and a pointer pick, each to the game's question) into the run's
// own folder; nothing read from the game is kept anywhere else.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.AirshipMap;
using UnityEngine;
using Overdrive = FFXU.Runtime.UI.Battle.Overdrive;

namespace FFXU.Runtime.AirshipMapLooks
{
    [DefaultExecutionOrder(1132)]
    internal sealed class AirshipUiBoardSelfTest : MonoBehaviour
    {
        /// <summary>The longest any one step waits (the game's list to open, a question to go).</summary>
        private const double StepLimit = 25.0;
        /// <summary>Seconds between key steps, as a held key repeats: the clip shows the cursor travel.</summary>
        private const double KeyGap = 0.12;
        /// <summary>The longest clip (frames at 60 fps).</summary>
        private const int ClipMax = 1800;

        private bool _finished, _clipOn;
        private string? _exception;
        private string _size = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-airship-ui-board"))
                new GameObject("Airship UI board self-test").AddComponent<AirshipUiBoardSelfTest>();
        }

        private void Start()
        {
            Application.logMessageReceived += OnLog;
            // the steps run under SelfTestSteps: a throw is a FAIL line at once, and the run ends within its time. The
            // 60 fps recorder (Clip) and the quit after it stay coroutines of their own: they run beside the steps, and
            // the steps never wait on them (a recorder that stops early leaves a short clip, not a stuck run).
            SelfTestSteps.Start(this, Run(), GameSettings.Int("selftest-timeout", 240), detail => Finish(false, detail));
        }

        private void OnDestroy() => Application.logMessageReceived -= OnLog;

        private void OnLog(string message, string stack, LogType type)
        {
            if (_finished || _exception != null || type != LogType.Exception) return;
            if (stack.Contains("AirshipUi") || stack.Contains("AirshipMap")) _exception = message;
        }

        private void Update()
        {
            if (_exception != null && !_finished) Finish(false, "exception: " + _exception);
        }

        private static void Say(string what) => Debug.Log("ffx selftest airship-ui-board: " + what);

        private static double Now => Time.realtimeSinceStartupAsDouble;

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange;

        private static Snapshot? Cur() => GameHost.Instance?.View.Current;

        private static BoardFacts Facts() => AirshipMapBoardHost.FactsOf(Cur(), AirshipMapBoardHost.NavMapReader);

        private static NavMapRead Read() => AirshipMapBoardHost.NavMapReader?.Invoke() ?? default;

        private IEnumerator Pause(double seconds)
        {
            double until = Now + seconds;
            while (Now < until) yield return null;
        }

        private IEnumerator Run()
        {
            double deadline = Now + GameSettings.Int("selftest-timeout", 150);
            double readySince = -1;
            while (true)
            {
                if (Now > deadline) { Finish(false, "the field with player control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, "the game failed: " + error); yield break; }
                if (Ready()) { if (readySince < 0) readySince = Now; } else readySince = -1;
                if (readySince >= 0 && Now - readySince > 1.2) break;
                yield return null;
            }
            var board = AirshipMapBoardHost.Instance;
            var ours = AirshipUiBoardScreen.Instance;
            if (board == null) { Finish(false, "--selftest-airship-ui-board needs --airship-map-board"); yield break; }
            if (ours == null) { Finish(false, "--selftest-airship-ui-board needs --airship-ui=glass|readout"); yield break; }
            if (!ReferenceEquals(AirshipMapBoardHost.Screen(), ours)) { Finish(false, "the board does not run our screen"); yield break; }
            ours.ReadDevices = false;
            ours.ShowPointer = true;

            int map = AirshipMapData.NavMapRoom;
            var host = GameHost.Instance!;
            var game = host.Game!;
            if (!game.RequestMapJump(map, 0)) { Finish(false, $"jump to {map} refused: {game.LastError}"); yield break; }
            double settledSince = -1, warpDeadline = Now + 60.0;
            while (true)
            {
                if (Now > warpDeadline) { Finish(false, $"map {map} never settled after the jump"); yield break; }
                var cur = host.View.Current;
                var stage = StateView3D.Instance;
                bool there = cur != null && cur.World.Map == map && !cur.World.MapChange && !cur.World.SceneLoading
                    && stage != null && stage.MapLevel == cur.World.Level && stage.ModelsPending == 0;
                if (there) { if (settledSince < 0) settledSince = Now; } else settledSince = -1;
                if (settledSince >= 0 && Now - settledSince > 2.0) break;
                yield return null;
            }
            AirshipUiSelfTest.HideOverlays();
            _size = Screen.width + "x" + Screen.height;
            string take = AirshipUiSelfTest.Name(ours.Take);
            string? shots = GameSettings.Arg("airship-ui-shots") is { Length: > 0 } d
                ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d)) : null;
            var flow = board.Flow;

            // The NavMap's main screen first (its window 1 up), as the game shows it after the jump.
            double until = Now + 20.0;
            while (!WindowOneUp(Cur()) && Now < until) yield return null;
            yield return Pause(0.7);

            if (shots != null) StartCoroutine(Clip(Path.Combine(shots, $"{take}-board-clip-{_size}")));
            yield return OpenBoard(host, ours, flow, "the first time");
            if (_finished) yield break;
            var s = ours.Screen!;

            // 1. The rows are the game's own list, in its order.
            var buffer = new byte[AirshipMapBoardHost.ListMax];
            int listed = AirshipMapBoardHost.NavMapListReader?.Invoke(buffer) ?? 0;
            if (listed <= 0) { Finish(false, "the game's list read gave no rows (a native library without ffxu_completion_navmap_list?)"); yield break; }
            var ids = new List<int>(listed);
            for (int i = 0; i < listed; i++) if (buffer[i] >= 1 && buffer[i] <= NavMapDestinations.Count) ids.Add(buffer[i]);
            if (s.Rows.Length != ids.Count) { Finish(false, $"the screen lists {s.Rows.Length} rows, the game's list {ids.Count}"); yield break; }
            for (int i = 0; i < ids.Count; i++)
                if (s.Rows[i].DestId != ids[i]) { Finish(false, $"row {i} is destination {s.Rows[i].DestId}, the game's list has {ids[i]}"); yield break; }
            Say($"{take}: rows = the game's list ({ids.Count}: {string.Join(",", ids)}); marked places {s.Places.Length}");

            // 1b. The recent destinations (in memory only from here on) and the airship's tag.
            var seed = new List<int>(3);
            int gameDest = Read().DestId;
            foreach (int at in new[] { ids.Count - 1, ids.Count / 2, 1, 0 })
                if (at >= 0 && at < ids.Count && ids[at] != gameDest && !seed.Contains(ids[at]) && seed.Count < 3) seed.Add(ids[at]);
            if (seed.Count == 0) { Finish(false, "the game's list has no destination to keep as recent"); yield break; }
            AirshipUiPrefs.SeedForSelfTest(seed);
            double recentUntil = Now + 3.0;
            while (s.RecentCount != seed.Count && Now < recentUntil) yield return null;
            if (s.RecentCount != seed.Count) { Finish(false, $"the recent list shows {s.RecentCount} rows, {seed.Count} were kept"); yield break; }
            for (int i = 0; i < seed.Count; i++)
                if (s.Rows[s.RecentRow(i)].DestId != seed[i])
                { Finish(false, $"recent row {i} is destination {s.Rows[s.RecentRow(i)].DestId}, the kept list has {seed[i]}"); yield break; }
            bool shipModel = AirshipUiShip.Find(Cur()?.Actors, out _, out _);
            double shipUntil = Now + 4.0;
            while (!s.ShipShown && Now < shipUntil) yield return null;
            if (!shipModel) { Finish(false, $"the game's airship ({AirshipUiShip.Model}) is not among the NavMap room's actors"); yield break; }
            if (!s.ShipShown) { Finish(false, $"the airship is not tagged on the map (its point {s.ShipAt})"); yield break; }
            Say($"{take}: recent destinations {string.Join(",", seed)} shown in order; the airship is tagged at {s.ShipAt}");

            // 2. It opens on the game's own row, with nothing chosen.
            if (!OnGameRow(s, "the first open")) yield break;
            yield return Pause(0.8); // the recent panel's fade and the ship's pulse
            if (!s.LabelsClear(out string openWhy)) { Finish(false, "the first open: " + openWhy); yield break; }
            yield return AirshipUiSelfTest.ShotTo(shots, $"{take}-board-open-{_size}.png");

            // 2b. Hover, the recent picks and the look switch.
            bool courseSeen = false;
            int hoverRow = -1;
            for (int k = 0; k < s.Rows.Length && hoverRow < 0; k++)
            {
                int r = (s.Cursor.Index + 2 + k) % s.Rows.Length;
                if (r != s.Cursor.Index && s.Rows[r].HasUv && r >= s.Cursor.Top && r < s.Cursor.Top + s.Cursor.Visible) hoverRow = r;
            }
            if (hoverRow >= 0)
            {
                Vector2 to = s.RowCentre(hoverRow) + new Vector2(-60f, 1f), from = to + new Vector2(320f, 90f);
                yield return PointTo(s, from, to, 1.0);
                if (s.Cursor.Index != hoverRow) { Finish(false, $"the pointer on row {hoverRow} left the cursor on row {s.Cursor.Index}"); yield break; }
                courseSeen |= s.CourseShown;
                yield return AirshipUiSelfTest.ShotTo(shots, $"{take}-board-hover-{_size}.png");
            }
            s.RecentKey(0);
            yield return Pause(0.5);
            if (s.Cursor.Chosen != s.RecentRow(0)) { Finish(false, $"key 1 chose row {s.Cursor.Chosen}, the first recent is row {s.RecentRow(0)}"); yield break; }
            courseSeen |= s.CourseShown;
            // V with a choice up: the other look on the same row with the same choice; the old one fades and is let go
            var takeWas = ours.Take;
            var oldScreen = s;
            int keptIndex = s.Cursor.Index, keptChosen = s.Cursor.Chosen;
            s.SwitchKey();
            yield return null;
            if (ours.Take == takeWas || ReferenceEquals(ours.Screen, oldScreen)) { Finish(false, "V did not switch the look"); yield break; }
            s = ours.Screen!;
            if (s.Cursor.Index != keptIndex || s.Cursor.Chosen != keptChosen)
            { Finish(false, $"the switch lost the place: row {s.Cursor.Index} chosen {s.Cursor.Chosen}, was {keptIndex}/{keptChosen}"); yield break; }
            yield return Pause(0.8);
            string other = AirshipUiSelfTest.Name(ours.Take);
            yield return AirshipUiSelfTest.ShotTo(shots, $"{other}-board-switched-{_size}.png");
            double goneUntil = Now + 3.0;
            while (oldScreen != null && Now < goneUntil) yield return null;
            if (oldScreen != null) { Finish(false, "the old look was not let go after the cross-fade"); yield break; }
            s.BackKey();
            yield return Pause(0.3);
            if (s.Cursor.Chosen >= 0) { Finish(false, $"Back after the switch left row {s.Cursor.Chosen} chosen"); yield break; }
            int pointerRecent = s.RecentCount >= 2 ? 1 : 0;
            Vector2 recentAt = s.RecentRect(pointerRecent).center;
            yield return PointTo(s, recentAt + new Vector2(-260f, 120f), recentAt, 0.3);
            s.Click(recentAt);
            yield return Pause(0.5);
            if (s.Cursor.Chosen != s.RecentRow(pointerRecent))
            { Finish(false, $"a click on recent {pointerRecent} at {recentAt} chose row {s.Cursor.Chosen}, not {s.RecentRow(pointerRecent)}"); yield break; }
            courseSeen |= s.CourseShown;
            s.BackKey();
            yield return Pause(0.3);
            s.SwitchKey();
            yield return null;
            if (ours.Take != takeWas) { Finish(false, "V did not switch back"); yield break; }
            s = ours.Screen!;
            yield return Pause(0.8);
            Say($"{take}: hover row {hoverRow}; recent picks by key and pointer; look {take} -> {other} -> {take} kept row and choice");

            // 3. Picks: every marked place with the pointer, the first and last rows with the keys.
            var picks = new List<(int row, int place)>();
            for (int k = 0; k < s.Places.Length; k++) picks.Add((s.Places[k].Row, k));
            if (!picks.Exists(p => p.row == 0)) picks.Insert(0, (0, -1));
            int last = s.Rows.Length - 1;
            if (!picks.Exists(p => p.row == last)) picks.Add((last, -1));
            // the clip shows the keys first (the pick furthest from the game's row: the list scrolls), then a pointer pick
            int startRow = s.Cursor.Index, keyFirst = -1;
            for (int i = 0; i < picks.Count; i++)
                if (picks[i].place < 0 && (keyFirst < 0 || Math.Abs(picks[i].row - startRow) > Math.Abs(picks[keyFirst].row - startRow)))
                    keyFirst = i;
            if (keyFirst > 0) { var p0 = picks[keyFirst]; picks.RemoveAt(keyFirst); picks.Insert(0, p0); }
            int pointerFirst = picks.FindIndex(p => p.place >= 0);
            if (pointerFirst > 1) { var p1 = picks[pointerFirst]; picks.RemoveAt(pointerFirst); picks.Insert(1, p1); }
            // the last pointer pick always goes on its row in the list, so a click on a row is tested in every run, not
            // only when the camera happens to leave a mark under a panel (board5: every mark was in the open)
            int firstPointer = picks.FindIndex(p => p.place >= 0), rowPick = picks.FindLastIndex(p => p.place >= 0);
            if (rowPick == firstPointer) rowPick = -1;

            int asked = 0, lockedSeen = 0, markPicks = 0, listPicks = 0, pickNo = -1;
            bool shotAsk = false, shotChosen = false;
            var first = Read();
            foreach (var (row, place) in picks)
            {
                pickNo++;
                if (flow.Phase != BoardPhase.Board || !ours.IsOpen)
                {
                    yield return OpenBoard(host, ours, flow, "before row " + row);
                    if (_finished) yield break;
                }
                s = ours.Screen!;
                if (row >= s.Rows.Length) continue;
                int dest = s.Rows[row].DestId;
                string name = s.Rows[row].Name;
                yield return Pause(0.35); // the open's fade

                if (place >= 0)
                {
                    // The marks ride the game's 3D map, and its camera follows the game's cursor (after a question it
                    // is framed on the last pick): wait until the mark holds still. A mark in the open is pointed at
                    // and clicked; one the camera left under a panel (marks are drawn under the panels) or off screen
                    // is picked as a player would, on its row in the list (the wheel first if the row is scrolled
                    // away). Either way: come in from elsewhere (following the target), click to choose, click again
                    // to fly.
                    yield return MarkSettles(s, place);
                    // the camera has settled: every label has found a pose clear of the edges, panels and each other
                    yield return Pause(AirshipUiScreen.LabelSwap + 0.1);
                    if (!s.LabelsClear(out string why)) { Finish(false, $"before {name}: {why}"); yield break; }
                    var aim = new Vector2(3f, 2f);
                    bool onMark = false;
                    Vector2 Target() => onMark ? s.MarkAt(place) + aim : s.RowCentre(row) + new Vector2(-60f, 1f);
                    string where = "";
                    Vector2 at = default;
                    int under = -1;
                    // Two tries at most: a mark at a panel's edge can still be carried under it by the camera's last ease
                    // while the pointer comes in (board4: Sanubia Sands at x 476, the readout's list cover ends at 468 + the
                    // diamond's pad). The mark then fades and takes no click, so the player picks it on its row instead.
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        onMark = attempt == 0 && pickNo != rowPick && s.MarkClear(place) && s.RowAt(s.MarkAt(place) + aim) == row;
                        if (!onMark)
                        {
                            for (int guard = 0; guard < 64 && (row < s.Cursor.Top || row >= s.Cursor.Top + s.Cursor.Visible); guard++)
                            {
                                s.Wheel(row < s.Cursor.Top ? -1 : 1);
                                yield return Pause(KeyGap);
                            }
                            yield return Pause(0.3); // the list's scroll eases
                        }
                        Vector2 from = Target() + (onMark ? new Vector2(260f, -150f) : new Vector2(320f, 90f));
                        for (int f = 0; f <= 30; f++)
                        {
                            float t = f / 30f, e = 1f - (1f - t) * (1f - t) * (1f - t);
                            s.PointerMove(Vector2.Lerp(from, Target(), e));
                            yield return null;
                        }
                        double hold = Now + 0.3;
                        while (Now < hold) { s.PointerMove(Target()); yield return null; }
                        where = onMark ? "mark" : "row in the list";
                        at = Target();
                        under = s.RowAt(at);
                        if (under == row || !onMark) break;
                        Say(string.Format(CultureInfo.InvariantCulture,
                            "{0}: {1}'s mark went under a panel on the way in (at {2:F0},{3:F0}); picked on its row instead",
                            take, name, at.x, at.y));
                    }
                    if (s.Cursor.Index != row) { Finish(false, $"the pointer on {name}'s {where} left the cursor on row {s.Cursor.Index}, not {row}"); yield break; }
                    s.Click(at);
                    yield return Pause(0.45);
                    if (s.Cursor.Chosen != row)
                    {
                        Finish(false, string.Format(CultureInfo.InvariantCulture,
                            "the click on {0}'s {1} at ({2:F0},{3:F0}) chose row {4}, not {5} (row under the click {6})",
                            name, where, at.x, at.y, s.Cursor.Chosen, row, under));
                        yield break;
                    }
                    if (onMark) markPicks++; else listPicks++;
                    courseSeen |= s.CourseShown;
                    if (!shotChosen && onMark) { shotChosen = true; yield return AirshipUiSelfTest.ShotTo(shots, $"{take}-board-chosen-{_size}.png"); }
                    s.Click(Target());
                }
                else
                {
                    // the keys: step to the row as a held key does, confirm to choose, confirm again to fly
                    while (s.Cursor.Index != row)
                    {
                        int before = s.Cursor.Index;
                        s.Step(row > before ? 1 : -1);
                        if (s.Cursor.Index == before) { Finish(false, $"the keys stuck on row {before} on the way to {row}"); yield break; }
                        yield return Pause(KeyGap);
                    }
                    yield return Pause(0.25);
                    s.ConfirmKey();
                    yield return Pause(0.45);
                    if (s.Cursor.Chosen != row) { Finish(false, $"confirm on row {row} chose {s.Cursor.Chosen}"); yield break; }
                    courseSeen |= s.CourseShown;
                    s.ConfirmKey();
                }
                double picked = Now;
                var steps = AirshipCursorSteps.Now(host.Game);
                if (flow.Phase != BoardPhase.Driving && flow.Phase != BoardPhase.GameAsks)
                {
                    Finish(false, $"the board refused the pick of {name} (dest {dest}): phase={flow.Phase} {flow.LastRefusal}");
                    yield break;
                }
                if (flow.TargetDest != dest) { Finish(false, $"the board drives to destination {flow.TargetDest}, the pick was {dest}"); yield break; }

                // the drive: the screen holds still on the pick (a step does nothing), and the game asks about that row.
                // The row Confirm went in on is the one the game's question is about (its own variable; the list's cursor
                // never shows it when the selection and the Confirm are one step).
                double limit = Now + NavMapBoardFlow.DriveBoundSeconds(first.LastRow) + NavMapBoardFlow.AskWaitSeconds + 3.0;
                bool lockChecked = false;
                while (Now < limit && !(flow.Phase == BoardPhase.GameAsks && Facts().AskShown)
                       && !(flow.Phase != BoardPhase.Driving && flow.Phase != BoardPhase.GameAsks))
                {
                    yield return null;
                    if (!lockChecked && flow.Phase == BoardPhase.Driving && ours.IsOpen)
                    {
                        lockChecked = true;
                        if (!s.Locked) { Finish(false, "the screen takes input while the board drives the game's cursor"); yield break; }
                        s.Step(row > 0 ? -1 : 1);
                        if (s.Cursor.Index != row || s.Cursor.Chosen != row) { Finish(false, "a key step moved the pick while the board drove"); yield break; }
                        lockedSeen++;
                    }
                }
                if (!(flow.Phase == BoardPhase.GameAsks && Facts().AskShown))
                {
                    Finish(false, $"{name} (dest {dest}): the game never asked; phase={flow.Phase} refusal='{flow.LastRefusal}'");
                    yield break;
                }
                double took = Now - picked;
                string wrong = steps.Wrong(host.Game, row, out string counted);
                if (wrong.Length > 0) { Finish(false, $"{name} (dest {dest}): {wrong}"); yield break; }
                if (ours.IsOpen) { Finish(false, "our screen stayed open over the game's question"); yield break; }
                Say(string.Format(CultureInfo.InvariantCulture, "{0}: {1} (row {2}, dest {3}, {4}) asked after {5:F2}s; {6}",
                    take, name, row, dest, place >= 0 ? "pointer" : "keys", took, counted));
                asked++;
                if (!shotAsk)
                {
                    shotAsk = true;
                    yield return Pause(0.4);
                    yield return AirshipUiSelfTest.ShotTo(shots, $"{take}-board-asks-{_size}.png");
                }
                else if (asked == 2)
                {
                    yield return Pause(0.6);
                    _clipOn = false; // the clip: a key pick and a pointer pick, each to the game's question
                }

                // No: Cancel until the question goes; the board takes the list back and our screen opens on that row
                double askUntil = Now + 6.0, nextTap = Now;
                while (Facts().AskShown)
                {
                    if (Now > askUntil) { Finish(false, "the game's question did not go after Cancel"); yield break; }
                    if (Now >= nextTap && SelfTestInput.TapIfIdle(host, NavMapBoardFlow.CancelScan, 2)) nextTap = Now + 0.65;
                    yield return null;
                }
                double reopen = Now + 8.0;
                while (!(flow.Phase == BoardPhase.Board && ours.IsOpen) && Now < reopen) yield return null;
                if (flow.Phase == BoardPhase.Board && ours.IsOpen)
                {
                    s = ours.Screen!;
                    if (!OnGameRow(s, "the open after No")) yield break;
                    if (s.Rows[s.Cursor.Index].DestId != dest) { Finish(false, $"after No the screen opened on row {s.Cursor.Index}, not {name}'s"); yield break; }
                }
            }

            // 4. Back: un-chooses a choice and stays; with nothing chosen it leaves the game's list.
            if (flow.Phase != BoardPhase.Board || !ours.IsOpen)
            {
                yield return OpenBoard(host, ours, flow, "before Back");
                if (_finished) yield break;
            }
            s = ours.Screen!;
            yield return Pause(0.35);
            var orbit = new OrbitCheck();
            yield return HoverSlows(s, take, shots, orbit);
            if (_finished) yield break;
            s.ConfirmKey();
            yield return null;
            if (s.Cursor.Chosen < 0) { Finish(false, "confirm chose nothing before the Back check"); yield break; }
            s.BackKey();
            yield return Pause(0.3);
            if (s.Cursor.Chosen >= 0 || flow.Phase != BoardPhase.Board || !ours.IsOpen)
            { Finish(false, $"Back on a choice did not just un-choose it: chosen={s.Cursor.Chosen} phase={flow.Phase} open={ours.IsOpen}"); yield break; }
            s.BackKey();
            double leave = Now + 6.0;
            while ((flow.Phase != BoardPhase.Off || ours.IsOpen || Facts().ListShown) && Now < leave) yield return null;
            if (flow.Phase != BoardPhase.Off || ours.IsOpen || Facts().ListShown)
            { Finish(false, $"Back with nothing chosen did not leave the game's list: phase={flow.Phase} open={ours.IsOpen} list={Facts().ListShown}"); yield break; }
            yield return Pause(0.5);
            yield return AirshipUiSelfTest.ShotTo(shots, $"{take}-board-left-{_size}.png");

            // 5. A hidden screen does nothing per frame: once faded out it places no mark, however the game's camera moves.
            double goneBy = Now + 3.0;
            while (!s.Gone && Now < goneBy) yield return null;
            if (!s.Gone) { Finish(false, "the screen had not faded out 3 s after Back left the list"); yield break; }
            int placed = s.Placements;
            var gameCam = StateView3D.ClassicCamera;
            Vector3 camFrom = gameCam != null ? gameCam.transform.position : Vector3.zero;
            yield return Pause(1.0);
            bool camMoved = gameCam != null && (gameCam.transform.position - camFrom).sqrMagnitude > 1e-6f;
            if (s.Placements != placed) { Finish(false, $"the hidden screen placed its marks {s.Placements - placed}x in 1 s"); yield break; }
            string idle = $"hidden: no marks placed in 1 s (the game's camera {(camMoved ? "moved" : "held still")})";

            if (rowPick >= 0 && listPicks == 0) { Finish(false, "no pointer pick went on a row in the list"); yield break; }
            if (!courseSeen) { Finish(false, "the course from the airship never showed (hover, recent picks or choices)"); yield break; }
            Finish(true, $"{take}: rows = the game's list ({ids.Count}); {asked} of {picks.Count} picks brought the game's own cursor "
                + $"to their destination (each asked, each answered No; held still while driven {lockedSeen}x; pointer picks {markPicks} on map marks, "
                + $"{listPicks} on list rows); Back un-chose, then left the list; recents {seed.Count} picked by key and pointer, "
                + $"the airship tagged, the course shown, the look switched to {other} and back keeping row and choice; {orbit.Said}; {idle}");
        }

        private sealed class OrbitCheck
        {
            internal string Said = "";
            internal float Share, Raw, Drift;
        }

        /// <summary>
        /// Lane B615, on the drawn globe: it turns at the idle speed until the pointer comes, slows on a place, is still
        /// slow just before the hold is over, and is back at the idle speed after it.
        /// </summary>
        private IEnumerator HoverSlows(AirshipUiScreen s, string take, string? shots, OrbitCheck o)
        {
            if (AirshipUiCameraHop.Instance is not { } hop || !AirshipUiCameraHop.Enabled) { o.Said = "no view to slow"; yield break; }
            // the pointer was last used on the way to a pick: let that run out
            double idleBy = Now + AirshipOrbitPace.HoldSeconds + 8.0;
            while (hop.OrbitScale != AirshipUiCameraHop.OrbitSpeedScale && Now < idleBy) yield return null;
            int place = -1;
            for (int k = 0; k < s.Places.Length && place < 0; k++)
                if (s.MarkClear(k) && s.OverMap(s.MarkAt(k)) && s.RowAt(s.MarkAt(k)) == s.Places[k].Row) place = k;
            if (place < 0) { Finish(false, "no place on the open map to point at"); yield break; }

            const float Idle = AirshipUiCameraHop.OrbitSpeedScale, Slow = AirshipOrbitPace.Slow;
            yield return TurnFor(s, hop, place, 1.5, false, o);
            float idleDrift = o.Drift;
            if (!Turns(o, Idle, "before the pointer came")) yield break;
            for (int f = 0; f <= 30; f++)
            {
                float t = f / 30f;
                s.PointerMove(Vector2.Lerp(s.MarkAt(place) + new Vector2(200f, -120f), s.MarkAt(place), t));
                yield return null;
            }
            double ease = Now + 1.0;
            while (Now < ease) { s.PointerMove(s.MarkAt(place)); yield return null; }
            yield return TurnFor(s, hop, place, 1.5, true, o);
            float slowDrift = o.Drift;
            if (!Turns(o, Slow, "with the pointer on a place")) yield break;
            yield return AirshipUiSelfTest.ShotTo(shots, $"{take}-board-slowed-{_size}.png");
            s.PointerMove(s.MarkAt(place));
            // the pointer goes (no more of it is reported): slow for the rest of the hold, then idle again
            yield return Pause(AirshipOrbitPace.HoldSeconds - 2.0);
            yield return TurnFor(s, hop, place, 1.5, false, o);
            if (!Turns(o, Slow, "just before the hold was over")) yield break;
            yield return Pause(6.0);
            yield return TurnFor(s, hop, place, 1.5, false, o);
            if (!Turns(o, Idle, "after the hold")) yield break;
            o.Said = string.Format(CultureInfo.InvariantCulture,
                "the globe slowed under the pointer ({0} drifts {1:F1} units/s idle, {2:F1} slowed), held {3:F0} s and came back",
                s.Rows[s.Places[place].Row].Name, idleDrift, slowDrift, AirshipOrbitPace.HoldSeconds);
            Say(take + ": " + o.Said);
        }

        private bool Turns(OrbitCheck o, float want, string when)
        {
            Say(string.Format(CultureInfo.InvariantCulture, "orbit {0}: {1:F3} of the game's {2:F2} deg/s", when, o.Share, o.Raw));
            if (Mathf.Abs(o.Raw) > 0.2f && Mathf.Abs(o.Share - want) < 0.03f) return true;
            Finish(false, string.Format(CultureInfo.InvariantCulture,
                "the globe turned at {0:F3} of the game's {1:F2} deg/s {2}, not {3:F2}", o.Share, o.Raw, when, want));
            return false;
        }

        /// <summary>The globe's drawn speed over <paramref name="seconds"/> as a share of the game's own, and how fast
        /// the place's mark crosses the screen; the pointer stays on the mark if <paramref name="point"/>.</summary>
        private static IEnumerator TurnFor(AirshipUiScreen s, AirshipUiCameraHop hop, int place, double seconds, bool point, OrbitCheck o)
        {
            float raw = 0f, drawn = 0f, rawWas = hop.OrbitRawYaw, drawnWas = hop.OrbitDrawnYaw;
            Vector2 from = s.MarkAt(place);
            double start = Now;
            while (Now < start + seconds)
            {
                if (point) s.PointerMove(s.MarkAt(place));
                yield return null;
                raw += Mathf.DeltaAngle(rawWas, hop.OrbitRawYaw);
                drawn += Mathf.DeltaAngle(drawnWas, hop.OrbitDrawnYaw);
                rawWas = hop.OrbitRawYaw;
                drawnWas = hop.OrbitDrawnYaw;
            }
            float took = (float)(Now - start);
            o.Raw = raw / took;
            o.Share = Mathf.Abs(raw) > 1e-3f ? drawn / raw : 0f;
            o.Drift = (s.MarkAt(place) - from).magnitude / took;
        }

        /// <summary>The pointer glides from <paramref name="from"/> to <paramref name="to"/> (eased, half a second) and
        /// rests there <paramref name="hold"/> seconds.</summary>
        private static IEnumerator PointTo(AirshipUiScreen s, Vector2 from, Vector2 to, double hold)
        {
            for (int f = 0; f <= 30; f++)
            {
                float t = f / 30f, e = 1f - (1f - t) * (1f - t) * (1f - t);
                s.PointerMove(Vector2.Lerp(from, to, e));
                yield return null;
            }
            double until = Now + hold;
            while (Now < until) { s.PointerMove(to); yield return null; }
        }

        /// <summary>Waits (at most 6 s) until place <paramref name="place"/>'s mark has stayed within half a panel unit of
        /// one spot for 20 frames running: the game's camera has finished easing. The drift is measured from that spot,
        /// not frame to frame: the ease's slow tail moves under half a unit a frame and still carried a mark several units
        /// (board4, readout).</summary>
        private static IEnumerator MarkSettles(AirshipUiScreen s, int place)
        {
            double until = Now + 6.0;
            Vector2 anchor = s.MarkAt(place);
            int still = 0;
            while (still < 20 && Now < until)
            {
                yield return null;
                Vector2 at = s.MarkAt(place);
                if ((at - anchor).sqrMagnitude < 0.25f) still++;
                else { still = 0; anchor = at; }
            }
        }

        /// <summary>The cursor is on the row the game's own cursor is on, nothing chosen.</summary>
        private bool OnGameRow(AirshipUiScreen s, string when)
        {
            var read = Read();
            int want = AirshipUiBoardScreen.RowOfDest(s.Rows, read.DestId);
            if (want < 0) { Finish(false, $"{when}: the game's cursor is on destination {read.DestId}, which the screen does not list"); return false; }
            if (s.Cursor.Index != want || s.Cursor.Chosen >= 0)
            {
                Finish(false, $"{when}: the screen's cursor is on row {s.Cursor.Index} (chosen {s.Cursor.Chosen}), the game's on row {want}");
                return false;
            }
            return true;
        }

        /// <summary>Taps the game's Confirm (spaced, never while its list or question is up) until the board has the list
        /// and our screen is open.</summary>
        private IEnumerator OpenBoard(GameHost host, AirshipUiBoardScreen ours, NavMapBoardFlow flow, string when)
        {
            double until = Now + StepLimit, nextTap = Now;
            while (!(flow.Phase == BoardPhase.Board && ours.IsOpen))
            {
                var f = Facts();
                if (Now > until)
                {
                    var r = Read();
                    Finish(false, $"the board never took the game's list ({when}): list={f.ListShown} ask={f.AskShown} "
                        + $"phase={flow.Phase} open={ours.IsOpen} read active={r.Active} row={r.Row} dest={r.DestId}");
                    yield break;
                }
                if (f.AskShown)
                {
                    if (Now >= nextTap && SelfTestInput.TapIfIdle(host, NavMapBoardFlow.CancelScan, 2)) nextTap = Now + 0.65;
                }
                else if (!f.ListShown && Now >= nextTap && SelfTestInput.TapIfIdle(host, NavMapBoardFlow.ConfirmScan, 2))
                    nextTap = Now + 0.65;
                yield return null;
            }
        }

        /// <summary>A 60 fps clip from the list opening until the first question has been shot (or <see cref="ClipMax"/>).</summary>
        private IEnumerator Clip(string dir)
        {
            _clipOn = true;
            var clip = new Overdrive.FrameClip(dir, ClipMax);
            int wasRate = Application.targetFrameRate, wasVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            var end = new WaitForEndOfFrame();
            while (_clipOn && !_finished && clip.Frames < ClipMax)
            {
                yield return end;
                clip.Frame((uint)Time.frameCount);
                double waitEnd = Now + 5.0;
                while (clip.Pending > 8 && Now < waitEnd) yield return null;
            }
            double drainEnd = Now + 25.0;
            while (clip.Pending > 0 && Now < drainEnd) yield return null;
            clip.Close();
            Application.targetFrameRate = wasRate;
            QualitySettings.vSyncCount = wasVsync;
            Say($"clip {dir}: frames={clip.Frames} skipped={clip.Skipped} refused={clip.Refused}");
        }

        private static bool WindowOneUp(Snapshot? s)
        {
            if (s == null) return false;
            foreach (var m in s.Messages)
                if (m.State == 2 && m.Window == 1 && m.Text.Length > 0) return true;
            return false;
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            _clipOn = false;
            if (pass) Debug.Log("ffx selftest airship-ui-board PASS: " + detail);
            else Debug.LogError("ffx selftest airship-ui-board FAIL: " + detail);
#if !UNITY_EDITOR
            StartCoroutine(QuitAfterClip(pass));
#endif
        }

#if !UNITY_EDITOR
        // the clip's last frames are still being written: give them a moment before the player quits
        private IEnumerator QuitAfterClip(bool pass)
        {
            double until = Now + 3.0;
            while (Now < until) yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
#endif
    }
}
