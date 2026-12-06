#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B21's walk (<c>--selftest-battle-ui --battle-ui-walk</c>): opens each top command in turn and, in every list
    /// the game lays out in columns (Item, Magic, Skill), picks the 1st, 2nd, 3rd and last entries by key and by
    /// pointer and checks that the game's own cursor lands on each. Keys go to the game as a player's would (a Down
    /// must move its cursor a whole line of entries); a pointer pick goes through the window's rows (a hover walks the
    /// game's cursor there without confirming). Then a pointer held still over a row while the keys move the cursor
    /// away must not pick it again. Every shown row is checked on the way: empty cells blank, the window's highlight
    /// on the game's cursor. Nothing is used up: every list is left with Cancel. It fails within about 5 s of no
    /// progress, saying where.
    /// </summary>
    internal sealed class BattleWalkCheck
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, MaxTop = 10;
        private const double Stuck = 5;
        private enum Step { Top, Opening, Back, Walk, Home, Done }
        private enum Kind { Key, Pointer, Still }

        private Step _step = Step.Top;
        private readonly List<(int Goal, Kind Kind, bool Counted)> _plan = new();
        private int _topRow, _planAt, _taps, _lastCursor = -2, _lastDepth = -2, _changes, _expected = -1, _downOld = -1;
        private int _lists, _keyPicks, _pointerPicks, _stills, _downs, _downsLine, _wrongWays, _cellsChecked, _counted;
        /// <summary>The gap between the walk's key taps: short for the check, longer for a clip a person can follow.</summary>
        internal double TapGap = 0.22;
        /// <summary>Set by the check for one frame when a list in columns opens (the caller's picture of it).</summary>
        internal bool Picture;
        private double _stepAt, _progressAt, _nextTap, _cursorAt, _pointerAt = -1;
        private Mouse? _mouse;
        private InputSettings.BackgroundBehavior _background;
        private Rect _panelMin, _panelMax;
        private float _panelDrift;
        private readonly StringBuilder _log = new();

        internal string Why { get; private set; } = "";
        internal string Summary => $"{_lists} list(s) in columns walked: {_keyPicks} pick(s) by key, {_pointerPicks} by pointer, "
            + $"{_stills} still-pointer check(s); {_downsLine} of {_downs} Down tap(s) moved a whole line; "
            + $"{_cellsChecked} shown cell(s) checked ({_counted} with the game's count); panel drift {_panelDrift:F1} px; {_log}";

        /// <summary>Lane B28: no walk, only the mouse for <see cref="Click"/> (the battle check's target click).</summary>
        internal bool Skip;

        /// <summary>
        /// A click at <paramref name="at"/> (panel points) with the check's mouse: moved there, pressed and released over
        /// the next frames, as a hand would.
        /// </summary>
        internal void Click(BattleMenuView? view, Vector2 at)
        {
            if (_mouse == null)
            {
                _background = InputSystem.settings.backgroundBehavior;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _mouse = InputSystem.AddDevice<Mouse>();
            }
            // no view: only the mouse, added ahead of the first click (events queued on a device added that frame are lost)
            if (view?.Panel.panel == null) return;
            var root = view.Panel.panel.visualTree.worldBound;
            var screen = new Vector2(at.x * Screen.width / root.width, Screen.height - at.y * Screen.height / root.height);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }, InputState.currentTime + .05);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(MouseButton.Left, true), InputState.currentTime + .10);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }, InputState.currentTime + .16);
        }

        /// <summary>Lane B28: the check's mouse moved to <paramref name="at"/> (panel points) in two steps, no button.</summary>
        internal void Move(BattleMenuView view, Vector2 at)
        {
            if (_mouse == null || view.Panel.panel == null) return;
            var root = view.Panel.panel.visualTree.worldBound;
            var screen = new Vector2(at.x * Screen.width / root.width, Screen.height - at.y * Screen.height / root.height);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen - new Vector2(6, 0) });
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }, InputState.currentTime + .05);
        }

        /// <summary>
        /// Lane B85 (part 1): immediate pointer move to <paramref name="at"/> (panel points), no button — for rapid
        /// post-click sweeps across other targets.
        /// </summary>
        internal void MoveNow(BattleMenuView view, Vector2 at)
        {
            if (_mouse == null || view.Panel.panel == null) return;
            var root = view.Panel.panel.visualTree.worldBound;
            var screen = new Vector2(at.x * Screen.width / root.width, Screen.height - at.y * Screen.height / root.height);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
        }

        /// <summary>
        /// Lane B85 (part 1): presses left mouse button on <paramref name="from"/>, drifts while held onto
        /// <paramref name="to"/>, and releases over <paramref name="to"/> (panel points).
        /// </summary>
        internal void PressDriftRelease(BattleMenuView view, Vector2 from, Vector2 to)
        {
            if (_mouse == null || view.Panel.panel == null) return;
            var root = view.Panel.panel.visualTree.worldBound;
            var s0 = new Vector2(from.x * Screen.width / root.width, Screen.height - from.y * Screen.height / root.height);
            var s1 = new Vector2(to.x * Screen.width / root.width, Screen.height - to.y * Screen.height / root.height);
            var mid = Vector2.Lerp(s0, s1, 0.5f);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = s0 });
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = s0 }.WithButton(MouseButton.Left, true), InputState.currentTime + .03);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = mid }.WithButton(MouseButton.Left, true), InputState.currentTime + .06);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = s1 }.WithButton(MouseButton.Left, true), InputState.currentTime + .09);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = s1 }, InputState.currentTime + .12);
        }

        /// <summary>One frame: 0 still walking, 1 done, -1 failed (<see cref="Why"/>).</summary>
        internal int Tick(Api.Snapshot s, Ui ui, GameHost host, double now)
        {
            if (Skip) return 1;
            if (_mouse == null)
            {
                // A desktop run can lose focus to another window; Unity then disables a plain mouse and drops the
                // check's pointer. Only while the check runs, input keeps flowing without focus (restored on release).
                _background = InputSystem.settings.backgroundBehavior;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _mouse = InputSystem.AddDevice<Mouse>(); _stepAt = _progressAt = now;
            }
            var m = s.Menus;
            var list = BattleData.Shared.View.List;
            var view = ui.Battle;
            int cursor = list.Open ? list.Cursor : -1, depth = list.Open ? list.Depth : -1;
            if (cursor != _lastCursor || depth != _lastDepth)
            {
                if (_step == Step.Walk && depth == _lastDepth) Moved(list, _lastCursor, cursor);
                _lastCursor = cursor; _lastDepth = depth; _cursorAt = _progressAt = now;
            }
            if (now - _progressAt > Stuck) return Fail($"stuck for {Stuck} s at {Where(m, list)}");
            bool settled = now - _cursorAt > 0.35 && now - _stepAt > 0.45;
            switch (_step)
            {
                case Step.Top:
                    if (m.BattleTarget.Open || !list.Open || list.Depth != 0 || !settled) return 0;
                    if (_topRow >= Math.Min(list.Count, MaxTop))
                    {
                        if (_lists == 0) return Fail($"no top command opened a list laid out in columns ({_log})");
                        Go(Step.Home, now); return 0;
                    }
                    if (list.Cells[_topRow].Blank || list.Cells[_topRow].Locked) { _topRow++; return 0; }
                    if (cursor != _topRow) { TapToward(host, cursor, _topRow, 1, now); return 0; }
                    Tap(host, Confirm, now); Go(Step.Opening, now); return 0;
                case Step.Opening:
                    if (m.BattleTarget.Open) { Tap(host, Cancel, now); Go(Step.Back, now); return 0; }
                    if (list.Open && list.Depth >= 1 && list.Depth == m.BattleDepth && now - _stepAt > 0.9 && settled)
                    {
                        int usable = 0;
                        for (int i = 0; i < list.Count; i++) if (!list.Cells[i].Blank) usable++;
                        _log.Append(_log.Length == 0 ? "" : "; ").Append($"top row {_topRow}: {list.Count} cell(s) in {list.Columns} column(s), {usable} shown");
                        if (list.Columns >= 2 && usable >= 2) { Plan(list); Go(Step.Walk, now); _panelMin = _panelMax = view.Panel.worldBound; Picture = true; return 0; }
                        Tap(host, Cancel, now); Go(Step.Back, now); return 0;
                    }
                    // a row that opens nothing (or the window still opening): retried from the top
                    if (now - _stepAt > 4 && list.Open && list.Depth == 0) { _topRow++; Go(Step.Top, now); }
                    return 0;
                case Step.Back:
                    if (list.Open && list.Depth == 0 && !m.BattleTarget.Open)
                    {
                        if (!settled) return 0;
                        _topRow++; Go(Step.Top, now); return 0;
                    }
                    if (now >= _nextTap + 0.8) Tap(host, Cancel, now);
                    return 0;
                case Step.Walk:
                    if (!list.Open || list.Depth != _lastDepth || m.BattleTarget.Open) return Fail($"the list closed during the walk ({Where(m, list)})");
                    if (!Check(view, list, out string bad)) return Fail(bad);
                    return WalkStep(view, list, host, cursor, settled, now);
                case Step.Home:
                    if (!list.Open || list.Depth != 0 || !settled) return 0;
                    if (cursor != 0) { TapToward(host, cursor, 0, 1, now); return 0; }
                    Release();
                    Go(Step.Done, now);
                    Debug.Log($"ffx battle-ui: walk: {Summary}");
                    return 1;
                default:
                    return 1;
            }
        }

        private int WalkStep(BattleMenuView view, CommandList list, GameHost host, int cursor, bool settled, double now)
        {
            if (_planAt >= _plan.Count)
            {
                Release(false);
                _lists++;
                Tap(host, Cancel, now); Go(Step.Back, now); return 0;
            }
            var (goal, kind, counted) = _plan[_planAt];
            switch (kind)
            {
                case Kind.Key:
                    if (cursor == goal)
                    {
                        if (!settled) return 0;
                        if (view.Commands.Cursor + view.Top != goal)
                            return Fail($"the window highlights entry {view.Commands.Cursor + view.Top}, the game's cursor is on {goal}");
                        if (counted) _keyPicks++;
                        NextPlan(now); return 0;
                    }
                    int need = CommandList.Distance(_planCursor, goal, list.Columns);
                    if (_taps > 2 * need + 4) return Fail($"{_taps} key taps did not take the game's cursor from {_planCursor} to {goal} in {list.Columns} columns (it is on {cursor})");
                    if (now >= _nextTap && now - _cursorAt > 0.12) TapToward(host, cursor, goal, list.Columns, now);
                    return 0;
                case Kind.Pointer:
                    int row = goal - view.Top;
                    if (row < 0 || row >= view.Commands.ShownRows) return Fail($"entry {goal} is not shown for the pointer (rows {view.Top}..{view.Top + view.Commands.ShownRows - 1})");
                    if (_pointerAt < 0)
                    {
                        // into the row from its left edge, then to its middle: the pointer moves inside it
                        var box = view.Commands.RowBound(row);
                        Point(view, new Vector2(box.xMin + 4, box.center.y));
                        _pointerAt = now; _changes = 0; _wrongWays = view.Commands.WrongWays;
                        return 0;
                    }
                    if (now - _pointerAt < 0.05 * TapGap / 0.22) return 0;
                    if (now - _pointerAt < 0.1 * TapGap / 0.22) { Point(view, view.Commands.RowBound(row).center); return 0; }
                    // a pointer the game's cursor hasn't followed yet: wiggled inside the row, as a hand would
                    if (cursor == _planCursor && now - _pointerAt > 1.5 && now - _wiggleAt > 0.5)
                    {
                        var box = view.Commands.RowBound(row);
                        Point(view, new Vector2(box.center.x + (_wiggle ^= 1) * 6, box.center.y));
                        _wiggleAt = now;
                    }
                    if (cursor != goal || !settled || now - _pointerAt < 0.6 * TapGap / 0.22) return 0;
                    int least = CommandList.Distance(_planCursor, goal, list.Columns);
                    if (view.Commands.WrongWays != _wrongWays) return Fail($"the pointer walk to entry {goal} went the wrong way");
                    if (_changes > least) return Fail($"the pointer walk from {_planCursor} to {goal} moved the game's cursor {_changes} time(s), {least} needed: it swung");
                    if (counted) _pointerPicks++;
                    NextPlan(now); return 0;
                default:
                    // the pointer rests on the row it picked; the keys move the cursor away and it must stay away
                    if (_expected < 0)
                    {
                        _expected = goal + 1 < list.Count && !list.Cells[goal + 1].Blank ? goal + 1 : goal - 1;
                        Tap(host, _expected > goal ? CommandList.Right : CommandList.Left, now);
                        return 0;
                    }
                    if (cursor == goal && now - _stepAt > 0.8 && now >= _nextTap) Tap(host, _expected > goal ? CommandList.Right : CommandList.Left, now);
                    if (cursor != _expected) return 0;
                    if (now - _cursorAt < 1.2) return 0;
                    _stills++; _expected = -1;
                    NextPlan(now); return 0;
            }
        }

        private int _planCursor, _wiggle;
        private double _wiggleAt;

        private void NextPlan(double now)
        {
            _planAt++; _taps = 0; _pointerAt = -1; _stepAt = now; _progressAt = now;
            _planCursor = _lastCursor;
        }

        /// <summary>Taps the cursor moved by: a Down must move it a whole line (the game's <c>dpad_move</c>).</summary>
        private void Moved(CommandList list, int from, int to)
        {
            _changes++;
            if (_downOld >= 0 && from == _downOld)
            {
                _downs++;
                if (to - from == list.Columns || from + list.Columns >= list.Count) _downsLine++;
                _downOld = -1;
            }
        }

        private void Plan(CommandList list)
        {
            _plan.Clear(); _planAt = 0; _taps = 0; _pointerAt = -1; _expected = -1;
            var shown = new List<int>();
            for (int i = 0; i < list.Count; i++) if (!list.Cells[i].Blank) shown.Add(i);
            int first = shown[0], second = shown[Math.Min(1, shown.Count - 1)], third = shown[Math.Min(2, shown.Count - 1)], last = shown[shown.Count - 1];
            int beforeLast = shown[Math.Max(0, shown.Count - 2)];
            _plan.Add((first, Kind.Key, true)); _plan.Add((second, Kind.Key, true)); _plan.Add((third, Kind.Key, true)); _plan.Add((last, Kind.Key, true));
            _plan.Add((beforeLast, Kind.Key, false)); _plan.Add((last, Kind.Pointer, true));
            _plan.Add((first, Kind.Key, false));
            _plan.Add((second, Kind.Pointer, true)); _plan.Add((third, Kind.Pointer, true)); _plan.Add((first, Kind.Pointer, true));
            _plan.Add((first, Kind.Still, true));
            _planCursor = list.Cursor;
        }

        /// <summary>The window as shown against the game's list: empty cells blank, the highlight on the game's cursor.</summary>
        private bool Check(BattleMenuView view, CommandList list, out string bad)
        {
            bad = "";
            var rows = view.Commands;
            if (rows.Columns != list.Columns) { bad = $"the window lays the list out in {rows.Columns} column(s), the game in {list.Columns}"; return false; }
            for (int i = 0; i < rows.ShownRows; i++)
            {
                int at = view.Top + i;
                if (at >= list.Count) continue;
                string text = rows.RowText(i);
                _cellsChecked++;
                if (list.Cells[at].Blank && (text.Length > 0 || rows.RowActive(i))) { bad = $"empty cell {at} reads \"{text}\" (active {rows.RowActive(i)})"; return false; }
                if (text.StartsWith("0x", StringComparison.Ordinal) && !BuildFlavor.IsDev) { bad = $"cell {at} reads {text}"; return false; }
                // an item the game counts shows its count at the row's right
                string count = rows.RowCount(i);
                var cell = list.Cells[at];
                string want = !cell.Blank && cell.HasValue ? cell.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
                if (count != want) { bad = $"cell {at} ({text}) shows the count \"{count}\", the game draws \"{want}\""; return false; }
                if (want.Length > 0) _counted++;
            }
            var box = view.Panel.worldBound;
            _panelMin = new Rect(Math.Min(_panelMin.x, box.x), Math.Min(_panelMin.y, box.y), Math.Min(_panelMin.width, box.width), Math.Min(_panelMin.height, box.height));
            _panelMax = new Rect(Math.Max(_panelMax.x, box.x), Math.Max(_panelMax.y, box.y), Math.Max(_panelMax.width, box.width), Math.Max(_panelMax.height, box.height));
            _panelDrift = Math.Max(_panelDrift, Math.Max(Math.Max(_panelMax.x - _panelMin.x, _panelMax.y - _panelMin.y), Math.Max(_panelMax.width - _panelMin.width, _panelMax.height - _panelMin.height)));
            return true;
        }

        /// <summary>The largest change of the command window's box seen while a list was walked, in panel units.</summary>
        internal float PanelDrift => _panelDrift;

        private void TapToward(GameHost host, int from, int to, int columns, double now)
        {
            if (now < _nextTap) return;
            int scan = CommandList.Step(from, to, columns, BattleData.Shared.View.List.Count);
            if (scan == 0) return;
            if (scan == CommandList.Down && _step == Step.Walk) _downOld = from;
            Tap(host, scan, now);
            _taps++;
        }

        private void Tap(GameHost host, int scan, double now)
        {
            host.TapUpdates(scan, 2);
            _nextTap = now + TapGap;
        }

        private void Point(BattleMenuView view, Vector2 at)
        {
            if (_mouse == null || view.Panel.panel == null) return;
            var root = view.Panel.panel.visualTree.worldBound;
            var screen = new Vector2(at.x * Screen.width / root.width, Screen.height - at.y * Screen.height / root.height);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
        }

        private void Go(Step step, double now) { _step = step; _stepAt = now; _progressAt = now; }

        /// <summary>Moves the pointer off the window (and with <paramref name="remove"/> removes the check's mouse).</summary>
        internal void Release(bool remove = true)
        {
            if (_mouse == null) return;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(2, 2) });
            if (remove)
            {
                InputSystem.RemoveDevice(_mouse); _mouse = null;
                InputSystem.settings.backgroundBehavior = _background;
            }
        }

        private int Fail(string why)
        {
            Why = "walk: " + why;
            Release();
            return -1;
        }

        private string Where(Api.Menus m, CommandList list) =>
            $"step {_step}, plan {_planAt}/{_plan.Count}, top row {_topRow}, level {m.BattleDepth}, list {(list.Open ? $"level {list.Depth} cursor {list.Cursor} of {list.Count} in {list.Columns} column(s)" : "closed")}, target {m.BattleTarget.Open}";
    }
}
