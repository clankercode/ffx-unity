#nullable enable
using System;
using System.Collections;
using System.IO;
using System.Text;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// Lane B28's Overdrive check: <c>--selftest-overdrive --devsave=7 [--battle=F,G,N]</c> starts that battle, has the
    /// native library fill Tidus's gauge (self-checks only; no developer save has a full one), passes the other
    /// characters' turns with Attack, and gives Tidus his first Overdrive from the game's own left page. On the
    /// Swordplay bar it presses Confirm once well outside the zone (the game must put the marker back at the start:
    /// that press's update gives the input's delay), then once timed with that delay to land inside the zone. It passes
    /// when the game itself scores the hit (its result byte 1, state 5) and closes the window, with FFXU's bar shown
    /// all the while the bar ran. It only presses keys, as a player would: the game reads them and applies the result.
    /// <c>--overdrive-clip=DIR</c> keeps every drawn frame (60 fps) from the Overdrive's choice to 2 s after the window;
    /// <c>--overdrive-cost</c> logs this screen's own time per frame while it shows. Any step without progress for 5 s
    /// fails at once and says where.
    /// </summary>
    internal sealed class OverdriveSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Left = 0xcb, Tidus = 0;
        private const double Stall = 5;
        private enum Step { Field, Turn, Bar, After, Done }
        private Step _step;
        private int _frame;
        private double _started, _readySince = -1, _progressAt, _nextTap, _stepAt;
        private uint _lastUpdate, _tapAt;
        private string _menuSeen = "";
        private bool _finish, _cost;
        private FrameClip? _clip;
        private int _clipTail = -1;
        private readonly StringBuilder _log = new(), _trace = new();
        // the bar
        private int _missAt = -1, _missUpdate = -1, _delay = -1;
        private uint _pressUpdate;
        private bool _missed, _hitPressed, _sawRunning, _sawResult;
        private int _barFrames, _barShown, _offBy, _tries;
        private int _prevMarker = int.MinValue, _prevStep, _marker = int.MinValue, _step0;
        private uint _seenUpdate;
        private short _lastState;
        private int _passed;
        private long _costTicks;
        private int _costFrames;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-overdrive")) return;
            new GameObject("Overdrive check").AddComponent<OverdriveSelfTest>();
        }

        private void Awake()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _cost = GameSettings.Flag("overdrive-cost");
            if (GameSettings.Arg("overdrive-clip") is { } dir)
            {
                _clip = new FrameClip(Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir), 1500);
                StartCoroutine(Clip());
            }
            if (_clip != null || _cost) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; }
        }

        private IEnumerator Clip()
        {
            var end = new WaitForEndOfFrame();
            while (_clipTail != 0)
            {
                yield return end;
                if (_clip != null && (_clipTail > 0 || Application.targetFrameRate != 60)) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; }
                if (GameHost.Instance?.View.Current is not { } s) continue;
                // from Tidus's turn on: his page, the choice, the bar, the hit and the Overdrive
                bool tidus = _step == Step.Turn && s.Menus.BattleCharacter == Tidus && s.Menus.BattleWindow != 0;
                if (!tidus && _step != Step.Bar && _step != Step.After && _clipTail < 0) continue;
                if (_clipTail > 0) _clipTail--;
                _clip!.Frame(s.Update);
            }
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 180)) { Finish(false, $"timed out at {_step}"); return; }
            if (host.Game == null || host.View.Current is not { } s || BattleHudView.Current is not { } hud) return;
            _frame++;
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _progressAt = now; }
            else if (_progressAt > 0 && now - _progressAt > Stall) { Finish(false, $"the game stopped at update {s.Update} at {_step}"); return; }
            var data = BattleData.Shared;
            var screens = hud.Overdrive;
            var w = screens.Window;
            switch (_step)
            {
                case Step.Field when FieldReady(s, now) && _frame > 30:
                    string[] parts = (GameSettings.Arg("battle") ?? "6,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue the battle: " + host.Game.LastError); break; }
                    if (!host.Game.SelfCheckFullGauge(Tidus)) { Finish(false, "the full gauge was refused: " + host.Error); break; }
                    Go(Step.Turn, now);
                    break;
                case Step.Turn:
                    if (w.Kind == OverdriveWindow.Swordplay) { Log($"Swordplay opened at update {s.Update} (state {w.State})"); Go(Step.Bar, now); break; }
                    if (now - _stepAt > 60) { Finish(false, $"Tidus's Overdrive never opened ({Where(s, data)})"); break; }
                    Turn(s, data, host, now);
                    break;
                case Step.Bar:
                    Bar(s, w, screens, host, now);
                    break;
                case Step.After:
                    // the window closes (state 10 hands the result to the game, then 0) and the Overdrive runs
                    if (data.View.ActingActor == Tidus && data.View.ActingCommand != 0xffff && _log.ToString().IndexOf("acting", StringComparison.Ordinal) < 0)
                        Log($"acting command 0x{data.View.ActingCommand:x4}");
                    if (!w.Open && now - _stepAt > 2) { Pass(); break; }
                    if (now - _stepAt > 20) Finish(false, $"the Swordplay window did not close (state {w.State})");
                    break;
            }
            if (_cost && screens.Swordplay.Visible) { _costFrames++; }
        }

        /// <summary>Until Tidus's Overdrive runs: others pass with Attack; Tidus opens his left page and picks the first Overdrive.</summary>
        private void Turn(Snapshot s, BattleData data, GameHost host, double now)
        {
            var m = s.Menus;
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 8) return;
            if (data.View.ActingActor != BattleView.NoActor) return;
            int press = 0;
            var list = data.View.List;
            if (m.BattleTarget.Open) press = Confirm;
            else if (m.BattleWindow == 0 || m.BattleIds.Length < 2 || m.BattleCharacter < 0) return;
            else if (m.BattleCharacter != Tidus) press = m.BattleDepth == 0 && m.BattleCursor != 0 ? CommandList.Up : Confirm;
            else if (m.BattleDepth == 0 && !(list.Open && list.Window == BattleMenuView.SpecialsWindow))
            {
                // the left page opens only when the game says Tidus can pay an Overdrive (MsCheckLeftWindow bit 2)
                if (data.View.Find(Tidus) is not { } t || (t.Left & 2) == 0) return;
                press = Left;
            }
            else if (list.Open)
            {
                int want = -1;
                // on the left page the first Overdrive (it costs the gauge); in a list under it, its first usable entry
                bool page = list.Window == BattleMenuView.SpecialsWindow;
                for (int i = 0; i < list.Count && want < 0; i++)
                    if (!list.Cells[i].Blank && !list.Cells[i].Locked && (!page || list.Cells[i].Overdrive)) want = i;
                if (want < 0) { Finish(false, $"no Overdrive to choose on Tidus's page ({Where(s, data)})"); return; }
                int step = CommandList.Step(list.Cursor, want, list.Columns, list.Count);
                press = step != 0 ? step : Confirm;
            }
            else press = Confirm;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{list.Open}/{list.Cursor}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.45;
            if (press == Confirm && !settled) return;
            if (press == Confirm && m.BattleCharacter != Tidus && m.BattleDepth == 0 && !m.BattleTarget.Open) _passed++;
            host.TapUpdates(press, 1);
            _tapAt = s.Update;
            _progressAt = now;
        }

        /// <summary>
        /// The bar: one press well outside the zone (the game must put the marker back at its start; when it does gives
        /// the input's delay in updates), then one timed with that delay to land inside it.
        /// </summary>
        private void Bar(Snapshot s, OverdriveWindow w, OverdriveScreens screens, GameHost host, double now)
        {
            var view = screens.Swordplay;
            if (w.State == OverdriveWindow.Running)
            {
                _sawRunning = true;
                _barFrames++;
                if (view.Visible) _barShown++;
                // FFXU's marker against the game's: never more than the two steps an update can move it
                float off = Math.Abs(view.MarkerShown - w.Along(w.Marker)) * Math.Max(1, (int)w.Length);
                if (off > 2 * Math.Abs(w.Step) + 1) _offBy++;
            }
            if (w.State != _lastState) { Log($"state {w.State} at update {s.Update} (marker {w.Marker}, step {w.Step}, result {w.Result}, left {w.Left:0.00} s)"); _lastState = w.State; }
            if (w.Result == 1 && !_sawResult)
            {
                _sawResult = true;
                Log($"the game scored the hit at update {s.Update}");
                Go(Step.After, now);
                _clipTail = 300;
                return;
            }
            if (w.State == OverdriveWindow.TimeUp || !w.Open && _sawRunning)
            { Finish(false, $"the bar ended without a hit ({_log})"); return; }
            if (w.State != OverdriveWindow.Running) return;
            if (w.Update != _seenUpdate)
            {
                // the trace: each update seen while the bar runs (the game's marker and step, and the window's own update)
                _trace.Append(' ').Append(s.Update).Append('/').Append(w.Update).Append(':').Append(w.Marker).Append(w.Step > 0 ? '+' : '-');
                _seenUpdate = w.Update;
                _prevMarker = _marker; _prevStep = _step0;
                _marker = w.Marker; _step0 = w.Step;
            }
            else return;
            int start = w.Start, length = w.Length;
            // a press read by the game puts the marker back at its start, one step on, moving forward; the bounce at
            // the start gives the same place only from just above the start moving back
            bool reset = w.Marker == start + Math.Abs(w.Step) && w.Step > 0 && _prevMarker != int.MinValue
                && !(_prevStep < 0 && _prevMarker + _prevStep < start);
            if (!_missed && _missAt < 0)
            {
                // press while the next few positions are all far from the zone
                for (int k = 0; k <= 4; k++)
                {
                    int p = OverdriveWindow.Ahead(w.Marker, w.Step, start, length, k);
                    if (p >= w.ZoneFirst - 2 * Math.Abs(w.Step) && p <= w.ZoneLast + 2 * Math.Abs(w.Step)) return;
                }
                host.TapUpdates(Confirm, 1);
                _trace.Append(" [press]");
                _missAt = w.Marker; _missUpdate = (int)w.Update; _pressUpdate = w.Update;
                Log($"pressed outside the zone at update {w.Update} (marker {w.Marker}, zone {w.ZoneFirst}..{w.ZoneLast})");
                return;
            }
            if (!_missed)
            {
                if (reset)
                {
                    _missed = true;
                    _delay = (int)w.Update - _missUpdate;
                    Log($"the game read that press {_delay} update(s) on (the marker back to {w.Marker})");
                }
                else if (unchecked(w.Update - (uint)_missUpdate) > 10) Finish(false, $"the press outside the zone did not put the marker back ({_log})");
                return;
            }
            if (_hitPressed)
            {
                // aimed but missed (the game put the marker back): aim again while there is time
                if (reset && unchecked(w.Update - _pressUpdate) <= 10) { _hitPressed = false; Log($"the aimed press at update {_pressUpdate} missed"); }
                else return;
            }
            if (_tries >= 4) { Finish(false, $"four aimed presses missed ({_log})"); return; }
            // the press is read _delay updates on, against the marker before that update's step
            int at = OverdriveWindow.Ahead(w.Marker, w.Step, start, length, Math.Max(0, _delay - 1));
            if (!w.InZone(at)) return;
            host.TapUpdates(Confirm, 1);
            _trace.Append(" [press]");
            _tries++;
            _hitPressed = true; _pressUpdate = w.Update;
            Log($"pressed for the zone at update {w.Update} (marker {w.Marker}, read at {at})");
        }

        private void Pass()
        {
            if (_barShown == 0) { Finish(false, "FFXU's Swordplay bar was never shown"); return; }
            if (_barShown < _barFrames) { Finish(false, $"FFXU's bar was hidden on {_barFrames - _barShown} of {_barFrames} running frames"); return; }
            if (_offBy > 0) { Finish(false, $"FFXU's marker was more than a step from the game's on {_offBy} frame(s)"); return; }
            string cost = "";
            if (_cost)
            {
                double ms = _costFrames == 0 ? 0 : OverdriveScreens.Ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _costFrames;
                cost = $"; COST: the screen's own code {ms:F4} ms a frame over {_costFrames} frame(s) shown";
            }
            Finish(true, $"Swordplay: {_passed} turn(s) passed, the bar shown on {_barShown}/{_barFrames} running frames; {_log}{cost}"
                + (_clip != null ? $"; clip {_clip.Frames} frame(s)" : ""));
        }

        private string Where(Snapshot s, BattleData data)
        {
            var m = s.Menus; var l = data.View.List;
            return $"character {m.BattleCharacter}, level {m.BattleDepth}, cursor {m.BattleCursor}, window 0x{m.BattleWindow:x}, target {m.BattleTarget.Open}, list {(l.Open ? $"0x{l.Window:x} level {l.Depth} cursor {l.Cursor}/{l.Count}" : "closed")}, Tidus {(data.View.Find(Tidus) is { } t ? $"gauge {t.Limit}/{t.LimitMax} left {t.Left}" : "absent")}";
        }

        private void Log(string line)
        {
            if (_log.Length > 0) _log.Append("; ");
            _log.Append(line);
            Debug.Log($"ffx overdrive: {line}");
        }

        private void Go(Step step, double now)
        {
            _step = step; _stepAt = now; _progressAt = now;
            if (step == Step.Bar) OverdriveScreens.Measure = _cost;
        }

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.World.PlayerControl && !s.World.Battle && StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.Posed.Models > 0;
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.4;
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            if (_trace.Length > 0) Debug.Log($"ffx overdrive: trace (seen/window:marker step){_trace}");
            OverdriveScreens.Measure = false;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private IEnumerator Exit(bool pass)
        {
            if (_clip != null)
            {
                if (_clipTail < 0) _clipTail = 60;
                double until = Time.realtimeSinceStartupAsDouble + 10;
                while ((_clipTail > 0 || _clip.Pending > 0) && Time.realtimeSinceStartupAsDouble < until) yield return null;
                _clipTail = 0;
                Debug.Log($"ffx overdrive: clip of {_clip.Frames} frame(s), {_clip.Skipped} skipped");
                _clip.Close();
            }
            yield return null;
            Application.Quit(pass ? 0 : 1);
        }
    }
}
