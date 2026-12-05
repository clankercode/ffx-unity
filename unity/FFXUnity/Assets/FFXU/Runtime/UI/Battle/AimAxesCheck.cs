#nullable enable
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
    /// clicked: a fiend on the first turn, a party member on the second (a click swaps the side). The action that
    /// runs must hold the one clicked. It fails within 5 s of no progress, saying where.
    /// </summary>
    internal sealed class AimAxesCheck
    {
        private const int Confirm = 0x1c;
        private const double Stuck = 5;
        private enum Step { Top, Opening, Hover, HoverWait, OtherHover, OtherWait, Click, Acting, Done }

        private Step _step = Step.Top;
        private readonly BattleWalkCheck _mouse;
        private readonly List<int> _plan = new();
        private int _turn, _planAt, _want = -1, _side = -1, _hovers, _clicks, _lastActor = -1;
        private double _stepAt, _progressAt;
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
            if (now - _progressAt > Stuck) return Fail($"stuck for {Stuck} s at step {_step}, want {_want}");
            var t = s.Menus.BattleTarget;
            var view = ui.Battle;
            var list = BattleData.Shared.View.List;
            int layout = BattleData.Shared.View.CursorType;
            switch (_step)
            {
                case Step.Top:
                    // Attack: the first top command, at the start of a turn (others' turns run meanwhile)
                    if (!list.Open || list.Depth != 0) _progressAt = now;
                    if (t.Open || !list.Open || list.Depth != 0 || now - _stepAt < 0.8) return 0;
                    if (list.Cursor != 0) { host.TapUpdates(CommandList.Up, 2); _stepAt = now; return 0; }
                    host.TapUpdates(Confirm, 2); Go(Step.Opening, now); return 0;
                case Step.Opening:
                    if (!t.Open || !view.TargetOpen || now - _stepAt < 1.0 || view.Bodies.Count == 0) return 0;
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
                    _planAt = 0;
                    Go(_plan.Count > 0 ? Step.Hover : Step.OtherHover, now); return 0;
                case Step.Hover:
                    if (_planAt >= _plan.Count) { Go(Step.OtherHover, now); return 0; }
                    _want = _plan[_planAt];
                    if (Box(view.Bodies, _want) is not { } box) { _planAt++; return 0; }
                    _mouse.Move(view, box.center);
                    Go(Step.HoverWait, now); return 0;
                case Step.HoverWait:
                    if (t.Side != _side) return Fail($"a hover over {_want} swapped the side to {t.Side}");
                    if (t.Character != _want) return 0;
                    _hovers++; _planAt++;
                    Go(Step.Hover, now); return 0;
                case Step.OtherHover:
                    if (view.OtherBodies.Count == 0) { Go(Step.Click, now); return 0; }
                    _want = view.OtherBodies[0].Actor;
                    _mouse.Move(view, view.OtherBodies[0].Box.center);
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
                    var pick = bodies[0];
                    foreach (var b in bodies) if (b.Actor != t.Character) { pick = b; break; }
                    _want = pick.Actor;
                    _mouse.Click(view, pick.Box.center);
                    _log.Append($", clicked {_want} with the cursor on {t.Character}");
                    Go(Step.Acting, now); return 0;
                }
                case Step.Acting:
                {
                    var v = BattleData.Shared.View;
                    if (t.Open) { if (t.Character != _lastActor) { _lastActor = t.Character; _progressAt = now; } return 0; }
                    if (v.ActingActor == BattleView.NoActor) { _progressAt = now; return now - _stepAt > 15 ? Fail($"no action ran after the click on {_want}") : 0; }
                    if (_want >= 32 || (v.ActingTargets & 1u << _want) == 0)
                        return Fail($"the click on {_want} ran on 0x{v.ActingTargets:x}");
                    _clicks++;
                    _log.Append($" → acting on 0x{v.ActingTargets:x}");
                    if (++_turn >= 2) { _mouse.Release(); Go(Step.Done, now); return 1; }
                    Go(Step.Top, now); return 0;
                }
                default:
                    return 1;
            }
        }

        private static Rect? Box(IReadOnlyList<(int Actor, Rect Box)> bodies, int actor)
        {
            foreach (var (a, box) in bodies) if (a == actor) return box;
            return null;
        }
    }
}
