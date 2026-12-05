#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B49's live check (<c>--selftest-battle-ui --battle-ui-aim-axes</c>): in the battle asked for it logs the
    /// game's target window layout (<see cref="BattleView.CursorType"/>), then on the first turn opens Attack and moves
    /// the check's mouse over every body of the side aimed at. The game's cursor must land on each, and the side must
    /// never change. A pointer over a body of the other side must leave the side alone. Then the turn's target is
    /// clicked: a fiend on the first turn, a party member on the second (a click swaps the side). The game's target
    /// bits at the walk's Confirm must hold the one clicked. Hovers and clicks go to a point of the body no smaller
    /// body covers, as a player's pointer would. It fails within 5 s of no progress, saying where.
    /// </summary>
    internal sealed class AimAxesCheck
    {
        private const int Confirm = 0x1c;
        private const double Stuck = 5;
        private enum Step { Top, Opening, Hover, HoverWait, OtherHover, OtherWait, Click, Acting, Done }

        private Step _step = Step.Top;
        private readonly BattleWalkCheck _mouse;
        private readonly List<int> _plan = new();
        private int _parked = -1, _confirms, _turn, _planAt, _want = -1, _side = -1, _hovers, _clicks, _lastActor = -1, _chooser = -1;
        private double _stepAt, _progressAt;
        private Vector2 _hoverAt;
        private bool _judged;
        private readonly StringBuilder _log = new();

        internal AimAxesCheck(BattleWalkCheck mouse) => _mouse = mouse;
        internal string Why { get; private set; } = "";
        internal string Summary => $"aim axes: {_hovers} hover(s) landed, {_clicks} click(s) confirmed; {_log}";

        private int Fail(string why) { Why = "aim axes: " + why + $" ({_log})"; return -1; }
        private void Go(Step s, double now) { _step = s; _stepAt = _progressAt = now; }

        /// <summary>One frame: 0 going on, 1 done (the command window is back for the battle to go on), -1 failed.</summary>
        internal int Tick(Api.Snapshot s, Ui ui, GameHost host, double now)
        {
            if (_stepAt == 0) { _mouse.Click(null, default); _stepAt = _progressAt = now; return 0; }
            var t = s.Menus.BattleTarget;
            var view = ui.Battle;
            if (now - _progressAt > Stuck)
                return Fail($"stuck for {Stuck} s at step {_step}, want {_want}, pointer at {_hoverAt}, hovered {view.BodyHovered}, cursor {t.Character}");
            var list = BattleData.Shared.View.List;
            int layout = BattleData.Shared.View.CursorType;
            switch (_step)
            {
                case Step.Top:
                    // Attack: the first top command, at the start of a turn (others' turns run meanwhile)
                    if (t.Open || !list.Open || list.Depth != 0) _progressAt = now;
                    if (t.Open || !list.Open || list.Depth != 0 || now - _stepAt < 0.8) return 0;
                    if (list.Cursor != 0) { host.TapUpdates(CommandList.Up, 2); _stepAt = now; return 0; }
                    host.TapUpdates(Confirm, 2); Go(Step.Opening, now); return 0;
                case Step.Opening:
                    // the game's own action, a scene or a fiend's turn may come before the pick opens
                    if (!t.Open || !view.TargetOpen) { if (now - _stepAt < 30) _progressAt = now; return 0; }
                    if (now - _stepAt < 1.0 || view.Bodies.Count == 0) return 0;
                    _side = t.Side;
                    _log.Append(_log.Length == 0 ? "" : "; ").Append($"turn {_turn}: layout {layout} ({(AimWalk.WalksUpDown(layout) ? "Up/Down walk" : "Left/Right walk")}), side {t.Side}, switchable {t.Switchable}, "
                        + $"{view.Bodies.Count} body(ies) aimed at, {view.OtherBodies.Count} on the other side");
                    if (layout < 0) return Fail("the battle view doesn't say the layout (an older plug-in?)");
                    _plan.Clear();
                    if (_turn == 0)
                    {
                        // every body of the side, the far end first, so each move walks the cursor
                        for (int i = view.Bodies.Count - 1; i >= 0; i--) _plan.Add(view.Bodies[i].Actor);
                        _plan.Add(view.Bodies[0].Actor);
                    }
                    _planAt = 0; _parked = -1;
                    Go(_plan.Count > 0 ? Step.Hover : Step.OtherHover, now); return 0;
                case Step.Hover:
                    if (_planAt >= _plan.Count) { Go(Step.OtherHover, now); return 0; }
                    _want = _plan[_planAt];
                    // a point of its body no smaller body covers (Sin's fin around its Sinscales), else skip it
                    if (Box(view.Bodies, _want) is not { } box || Visible(view, (_want, box), hover: true) is not { } at) { _planAt++; return 0; }
                    // from another body first, so the move onto this one is a fresh one (a pointer resting on a body aims
                    // once; a boss's box can fill the screen, so a corner isn't off every body)
                    if (_parked != _planAt)
                    {
                        _parked = _planAt; _stepAt = now;
                        foreach (var other in view.Bodies)
                            if (other.Actor != _want && Visible(view, other, hover: true) is { } away) { _mouse.Move(view, away); return 0; }
                        _mouse.Move(view, new Vector2(2, 2)); return 0;
                    }
                    if (now - _stepAt < 0.2) return 0;
                    _mouse.Move(view, at); _hoverAt = at;
                    Go(Step.HoverWait, now); return 0;
                case Step.HoverWait:
                    if (t.Side != _side) return Fail($"a hover over {_want} swapped the side to {t.Side}");
                    if (t.Character != _want) return 0;
                    _hovers++; _planAt++;
                    Go(Step.Hover, now); return 0;
                case Step.OtherHover:
                    if (view.OtherBodies.Count == 0) { Go(Step.Click, now); return 0; }
                    _want = view.OtherBodies[0].Actor;
                    _mouse.Move(view, Visible(view, view.OtherBodies[0], hover: false) ?? view.OtherBodies[0].Box.center);
                    Go(Step.OtherWait, now); return 0;
                case Step.OtherWait:
                    if (t.Side != _side) return Fail($"a pointer over {_want} on the other side swapped the side to {t.Side}");
                    if (now - _stepAt < 1.2) { _progressAt = now; return 0; }
                    Go(Step.Click, now); return 0;
                case Step.Click:
                {
                    // turn 0: a fiend that the cursor isn't on (one hover away); turn 1: a party member (a swap)
                    var bodies = _turn == 0 ? (_side == 1 ? view.Bodies : view.OtherBodies) : (_side == 0 ? view.Bodies : view.OtherBodies);
                    if (bodies.Count == 0) return Fail($"no {(_turn == 0 ? "fiend" : "party member")} body to click");
                    // one the cursor isn't on, at a point of its box no smaller body covers (where a player would click)
                    Vector2? spot = null;
                    foreach (var b in bodies)
                        if (b.Actor != t.Character && Visible(view, b, hover: false) is { } p) { _want = b.Actor; spot = p; break; }
                    if (spot == null)
                        foreach (var b in bodies)
                            if (Visible(view, b, hover: false) is { } p) { _want = b.Actor; spot = p; break; }
                    if (spot == null) return Fail("every body to click is covered by another");
                    _chooser = s.Menus.BattleCharacter; _confirms = BattleMenuView.AimConfirms;
                    _mouse.Click(view, spot.Value);
                    _log.Append($", {_chooser} clicked {_want} with the cursor on {t.Character}");
                    Go(Step.Acting, now); return 0;
                }
                case Step.Acting:
                {
                    // the walk's Confirm went in on the one clicked (the target bits then); some picks stay open a moment
                    if (BattleMenuView.AimConfirms == _confirms)
                    {
                        if (t.Open) { if (t.Character != _lastActor) { _lastActor = t.Character; _progressAt = now; } return 0; }
                        return Fail($"the pick closed without the walk's Confirm (want {_want})");
                    }
                    uint got = BattleMenuView.AimConfirmedMask;
                    if (_want >= 32 || (got & 1u << _want) == 0) return Fail($"the click on {_want} confirmed 0x{got:x}");
                    if (!_judged) { _judged = true; _clicks++; _log.Append($" → confirmed 0x{got:x}"); }
                    // on once the game has taken the pick (the window shut; its action runs meanwhile)
                    if (t.Open) { if (now - _stepAt < 20) _progressAt = now; return 0; }
                    _judged = false;
                    if (++_turn >= 2) { _mouse.Release(); Go(Step.Done, now); return 1; }
                    Go(Step.Top, now); return 0;
                }
                default:
                    return 1;
            }
        }

        /// <summary>
        /// A point of <paramref name="b"/>'s box, on the screen, where the pointer picks it: no smaller body over it
        /// (of the side aimed at for a <paramref name="hover"/>, of both for a click, as the view picks). Null none.
        /// </summary>
        private static Vector2? Visible(BattleMenuView view, (int Actor, Rect Box) b, bool hover)
        {
            var all = new List<(int Actor, Rect Box)>(view.Bodies);
            if (!hover) all.AddRange(view.OtherBodies);
            var screen = view.Panel.panel?.visualTree.worldBound ?? new Rect(0, 0, float.MaxValue, float.MaxValue);
            var box = Rect.MinMaxRect(Math.Max(b.Box.xMin, screen.xMin + 4), Math.Max(b.Box.yMin, screen.yMin + 4),
                Math.Min(b.Box.xMax, screen.xMax - 4), Math.Min(b.Box.yMax, screen.yMax - 4));
            if (box.width <= 0 || box.height <= 0) return null;
            for (int y = 1; y < 8; y++)
                for (int x = 1; x < 8; x++)
                {
                    var p = new Vector2(box.xMin + box.width * x / 8, box.yMin + box.height * y / 8);
                    if (BattleMenuView.BodyAt(all, p) == b.Actor) return p;
                }
            return null;
        }

        private static Rect? Box(IReadOnlyList<(int Actor, Rect Box)> bodies, int actor)
        {
            foreach (var (a, box) in bodies) if (a == actor) return box;
            return null;
        }
    }
}
