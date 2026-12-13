#nullable enable
using System;
using System.Collections;
using System.IO;
using System.Text;
using FFXU.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// Lane B28's Overdrive check: <c>--selftest-overdrive[=tidus|auron|lulu|wakka|wakka-element|wakka-attack|wakka-status|wakka-aurochs|wakka-repeat|wakka-underwater|kimahri|yuna|rikku] --devsave=7 [--battle=F,G,N] [--party=HEX]</c>
    /// (Kimahri's, Yuna's and Rikku's are lists FFXU already draws: the check opens the list and compares each row
    /// FFXU draws with the game's cell, then stops without choosing)
    /// starts that battle, has the native library fill the character's gauge (self-checks only; no developer save has a
    /// full one), passes the other characters' turns with Attack, and gives the character their first Overdrive from the
    /// game's own left page. Auron's Bushido: each button the game asks for, pressed in turn, once the game has counted
    /// the one before; it passes when the game scores the whole sequence. Lulu's Fury: Left and Right in turn (the
    /// keyboard's turn), until the time is up; it passes when the game has counted at least two hits and hands them on.
    /// Wakka's Slots (Element, Attack, Status, Aurochs Reels, consecutive repeat rounds, and underwater Layout B): aims and
    /// stops each drum with Confirm, verifies reel kind, title, active reel, strips, HD atlas, ResultHold UI, outcome, and result
    /// hand-off (<c>--wakka-shots=DIR</c> captures spinning, locked, Classic-look, and result frames).
    /// On Tidus's Swordplay bar it presses Confirm once well outside the zone (the game must put the marker back at the start:
    /// that press's update gives the input's delay), then once timed with that delay to land inside the zone. It passes
    /// when the game itself scores the hit (its result byte 1, state 5) and closes the window, with FFXU's bar shown
    /// all the while the bar ran. It only presses keys, as a player would: the game reads them and applies the result.
    /// <c>--overdrive-clip=DIR</c> keeps every drawn frame (60 fps) from the Overdrive's choice to 2 s after the window;
    /// <c>--overdrive-cost</c> logs this screen's own time per frame while it shows. Any step without progress for 5 s
    /// fails at once and says where. <c>weapon</c> and <c>armor</c> (lane B28) open Tidus's gear lists and compare
    /// their rows; then (lane B80) the game's cursor visits the worn piece and another one and the gear comparison pane
    /// is checked against the view and the game's text at each.
    /// </summary>
    internal sealed class OverdriveSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Left = 0xcb, Right = 0xcd;
        private int _actor;
        private byte _kind;
        private string _name = "";
        private const double Stall = 5;
        private enum Step { Field, Turn, Run, After, Done }
        private Step _step;
        private int _frame;
        private double _started, _readySince = -1, _progressAt, _nextTap, _stepAt;
        private uint _lastUpdate, _tapAt;
        private string _menuSeen = "";
        private bool _finish, _cost, _listOnly, _gearList, _tabsMode, _bodyMode;
        // the bodies (lane B85): 0 to target pick, 1 hovered (0 aims sent), 2 first click aims, 3 second click confirms & action runs
        private int _bodyStep, _bodyActor = -1, _bodyBefore = -1, _bodyAims, _bodyConfirms;
        private double _bodyAt, _mainSince = -1;
        private int _sideSwaps;
        // --target-outline-cost: 4 s at the pick, the GPU frame time and the outline's own code
        private readonly bool _costOutline = GameSettings.Flag("target-outline-cost");
        private Unity.Profiling.ProfilerRecorder _gpuRec;
        private double _costFrom = -1, _gpuSum;
        private int _gpuN;
        private long _ticksAt;
        private string _outlineCost = "";

        private bool OutlineCost(double now, BattleMenuView view)
        {
            if (_costFrom < 0)
            {
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60;
                _gpuRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "GPU Frame Time");
                BattleTargetOutline.Measure = true; _ticksAt = BattleTargetOutline.Ticks;
                _costFrom = now; return false;
            }
            if (now - _costFrom < 1) { _gpuSum = 0; _gpuN = 0; _ticksAt = BattleTargetOutline.Ticks; return false; }
            if (_gpuRec.Valid && _gpuRec.LastValue > 0) { _gpuSum += _gpuRec.LastValue * 1e-6; _gpuN++; }
            if (now - _costFrom < 5) return false;
            if (_outlineCost.Length == 0)
            {
                double own = (BattleTargetOutline.Ticks - _ticksAt) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, _gpuN);
                _outlineCost = $"; COST at the pick, {Screen.width}x{Screen.height}, outline {(BattleTargetOutline.Off ? "off" : "on")}: GPU frame {_gpuSum / Math.Max(1, _gpuN):F3} ms over {_gpuN} frames, the outline's own code {own:F4} ms a frame ({view.Outline.Outlined} outlined)";
                Log(_outlineCost.Substring(2));
                BattleTargetOutline.Measure = false; _gpuRec.Dispose(); Application.targetFrameRate = -1;
            }
            return true;
        }
        // the tabs: the clicks in turn (the tab clicked, the page and level the game must be at after it), the mouse
        private static readonly (BattleMenuView.PageTab Click, BattleMenuView.PageTab Then, int Depth, string What)[] TabPlan =
        {
            (BattleMenuView.PageTab.Right, BattleMenuView.PageTab.Right, 1, "Equip opens the right page"),
            (BattleMenuView.PageTab.Left, BattleMenuView.PageTab.Right, 1, "the far tab (two keys away) does nothing"),
            (BattleMenuView.PageTab.Main, BattleMenuView.PageTab.Main, 0, "Commands goes back from the right page"),
            (BattleMenuView.PageTab.Left, BattleMenuView.PageTab.Left, 1, "Overdrive opens the left page"),
            (BattleMenuView.PageTab.Main, BattleMenuView.PageTab.Main, 0, "Commands goes back from the left page"),
        };
        private int _tabAt = -1, _tabClicksBefore, _tabSettled;
        private double _tabClickedAt;
        private string _tabSeen = "";
        private int _pressesBefore;
        private double _tabReadyAt;
        private BattleWalkCheck? _mouse;
        private int _listSettled;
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
        private int _costFrames;
        // Bushido and Fury
        private readonly StringBuilder _seq = new();
        private int _pressedAt = -1, _refused, _turnPresses, _levelSeen = -1;
        // Wakka's Slots
        private string _mode = "";
        private ushort _slotsCmd;
        private bool _unlockWakkaReels, _slotsExpectLayoutB;
        private int _repeatRounds = 1, _round = 1;
        private string? _wakkaShotsDir;
        private bool _slotsAtlasReady, _slotsOutcomeLogged, _slotsResultLogged, _slotsHasPressed;
        private bool _slotsTitleMismatchLogged, _slotsActiveMismatchLogged, _loggedActing, _sawActing;
        private bool _slotsAllReelsHaveTarget, _slotsResultHoldVerified;
        private int _slotsTargetSymbol = -1, _slotsLastActiveReel = -1, _slotsShotSeenReel = -1, _round1AtlasVersion = -1;
        private double _slotsSpinStartedAt = -1, _slotsReelStartedAt = -1, _slotsShotReelAt = -1;
        private ushort _slotsMagicId, _firstMagicId, _secondMagicId;
        private byte _slotsResultKind, _slotsResultHits, _slotsMatched;
        private ushort _slotsResultCommand;
        private byte _slotsFinal0 = SlotsLogic.SymbolEmpty, _slotsFinal1 = SlotsLogic.SymbolEmpty, _slotsFinal2 = SlotsLogic.SymbolEmpty;
        private int _roundBarFrames, _roundBarShown, _round1BarFrames, _round1BarShown, _round2BarFrames, _round2BarShown;
        // --wakka-shots=DIR capture stages (01 spinning, 02 reel1 locked, 03 classic look, 04 result)
        private bool _shot01Taken, _shot02Taken, _shot04Taken, _shotHoldActive;
        private int _shot01Frames, _shot02Frames, _resultShotFrames, _classicShotStage, _classicShotFrames, _slotsShotsTaken;
        private double _classicShotAt, _lastShotAt;
        private bool _classicShotSavedLook, _classicShotChangedLook;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            // the documented --selftest-overdrive=auron|lulu|wakka... alone, as well as the bare flag (the native gate takes both)
            if (!GameSettings.Flag("selftest-overdrive") && GameSettings.Arg("selftest-overdrive") == null) return;
            new GameObject("Overdrive check").AddComponent<OverdriveSelfTest>();
        }

        private void Awake()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _cost = GameSettings.Flag("overdrive-cost");
            string mode = (GameSettings.Arg("selftest-overdrive") ?? "tidus").ToLowerInvariant();
            _mode = mode;
            (_actor, _kind, _name) = mode switch
            {
                "auron" => (2, OverdriveWindow.Bushido, "Bushido"),
                "lulu" => (5, OverdriveWindow.Fury, "Fury"),
                "wakka" or "wakka-element" => (4, OverdriveWindow.Slots, "Element Reels"),
                "wakka-attack" => (4, OverdriveWindow.Slots, "Attack Reels"),
                "wakka-status" => (4, OverdriveWindow.Slots, "Status Reels"),
                "wakka-aurochs" => (4, OverdriveWindow.Slots, "Aurochs Reels"),
                "wakka-repeat" => (4, OverdriveWindow.Slots, "Element Reels (repeat)"),
                "wakka-underwater" => (4, OverdriveWindow.Slots, "Element Reels (underwater)"),
                // lists FFXU already draws (no mini-game window): the check opens the list and compares it
                "kimahri" => (3, OverdriveWindow.None, "Ronso Rage"),
                "yuna" => (1, OverdriveWindow.None, "Grand Summon"),
                "rikku" => (6, OverdriveWindow.None, "Mix"),
                // lane B28: the left page's gear lists (Tidus's), named from the equipment records
                "weapon" => (0, OverdriveWindow.None, "Weapon"),
                "armor" => (0, OverdriveWindow.None, "Armor"),
                // lane B28: the command window's page tabs, clicked with the check's mouse (Tidus, gauge full)
                "tabs" => (0, OverdriveWindow.None, "Tabs"),
                // lane B28 (owner item 4): Attack's target (a foe, warm) and an item's (the party, cool): the outline,
                // then the mouse over a body aims at it and a click confirms it
                "target" => (0, OverdriveWindow.None, "Target"),
                "heal" => (0, OverdriveWindow.None, "Heal"),
                _ => (0, OverdriveWindow.Swordplay, "Swordplay"),
            };
            switch (mode)
            {
                case "wakka":
                case "wakka-element":
                    _slotsCmd = 0x3074;
                    break;
                case "wakka-attack":
                    _slotsCmd = 0x3075;
                    _unlockWakkaReels = true;
                    break;
                case "wakka-status":
                    _slotsCmd = 0x3076;
                    _unlockWakkaReels = true;
                    break;
                case "wakka-aurochs":
                    _slotsCmd = 0x3077;
                    _unlockWakkaReels = true;
                    break;
                case "wakka-repeat":
                    _slotsCmd = 0x3074;
                    _repeatRounds = 2;
                    break;
                case "wakka-underwater":
                    _slotsCmd = 0x3074;
                    _slotsExpectLayoutB = true;
                    break;
            }
            if (GameSettings.Flag("unlock-wakka-reels")) _unlockWakkaReels = true;
            if (GameSettings.Arg("wakka-shots") is { Length: > 0 } shotsDir)
            {
                _wakkaShotsDir = Path.IsPathRooted(shotsDir) ? shotsDir : Path.Combine(Paths.Data, shotsDir);
                Directory.CreateDirectory(_wakkaShotsDir);
            }
            _listOnly = _kind == OverdriveWindow.None;
            _gearList = _name is "Weapon" or "Armor";
            // lane B80: --gear-actor=N runs the gear modes on another party member (3 Kimahri, 4 Wakka...)
            if (_gearList && GameSettings.Int("gear-actor", -1) is int who and >= 0 and < 7) _actor = who;
            // --gear-ui-scale=P (percent, or min/max): the Options Interface scale for this run, not saved (the pane
            // must still keep clear of the party panel when the screen is narrower in panel units)
            if (_gearList && FFXU.Runtime.UI.InterfaceScale.Parse(GameSettings.Arg("gear-ui-scale")) is float gearScale)
            { UserSettings.Current.UiScale = gearScale; _uiScaleWanted = true; }
            _tabsMode = _name == "Tabs";
            _bodyMode = _name is "Target" or "Heal";
            // the check's mouse from the start: events queued on a device added that same frame are lost
            if (_tabsMode || _bodyMode) { _mouse = new BattleWalkCheck { Skip = true }; _mouse.Click(null, Vector2.zero); }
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
                // from the character's turn on: their page, the choice, the screen, the result and the Overdrive
                bool mine = _step == Step.Turn && s.Menus.BattleCharacter == _actor && s.Menus.BattleWindow != 0;
                if (!mine && _step != Step.Run && _step != Step.After && _clipTail < 0) continue;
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
                    string[] parts = (GameSettings.Arg("battle") ?? (_slotsExpectLayoutB ? "3,0,0" : "6,0,0")).Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (GameSettings.Arg("party") is { Length: 16 } party)
                    {
                        var bytes = new byte[8];
                        for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                        if (!host.Game.SetBattleParty(bytes)) { Finish(false, "--party not written"); break; }
                    }
                    // lane B178: gear Firestrike for the weapon-fire pictures (Auron's sword during Bushido)
                    if (Looks.Fire.TorchBobSelfTest.ParseChrs(GameSettings.Arg("give-firestrike")) is { } fs
                        && !host.Game.SelfCheckGiveFirestrike(fs)) { Finish(false, "Firestrike refused: " + host.Game.LastError); break; }
                    if (_unlockWakkaReels && !host.Game.SelfCheckUnlockWakkaReels())
                    { Finish(false, "unlock wakka reels refused: " + host.Error); break; }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue the battle: " + host.Game.LastError); break; }
                    if (!host.Game.SelfCheckFullGauge(_actor)) { Finish(false, "the full gauge was refused: " + host.Error); break; }
                    Go(Step.Turn, now);
                    break;
                case Step.Turn when _bodyMode:
                    if (now - _stepAt > 90) { Finish(false, $"the body check never finished: step {_bodyStep} ({Where(s, data)})"); break; }
                    Body(s, data, ui, host, now);
                    break;
                case Step.Turn when _tabsMode:
                    if (now - _stepAt > 90) { Finish(false, $"the tabs check never finished: click {_tabAt} ({Where(s, data)})"); break; }
                    if (s.Menus.BattleCharacter == _actor && s.Menus.BattleWindow != 0 && !s.Menus.BattleTarget.Open) Tabs(s, data, ui, now);
                    else Turn(s, data, host, now);
                    break;
                case Step.Turn when _listOnly:
                    if (now - _stepAt > 60) { Finish(false, $"the {_name} list never opened ({Where(s, data)})"); break; }
                    if (ListOpen(s, data, ui, now)) break;
                    Turn(s, data, host, now);
                    break;
                case Step.Turn:
                    if (_kind == OverdriveWindow.Slots && _round > 1 && !s.World.Battle)
                    { Finish(false, $"battle ended before {_name} round {_round} ({_log})"); break; }
                    if (w.Kind == _kind)
                    {
                        Log($"{(_repeatRounds > 1 ? $"{_name} round {_round}" : _name)} opened at update {s.Update} (state {w.State})");
                        Go(Step.Run, now);
                        break;
                    }
                    if (w.Open) { Finish(false, $"another Overdrive window opened (kind {w.Kind})"); break; }
                    if (now - _stepAt > 60) { Finish(false, $"the {_name} window never opened ({Where(s, data)})"); break; }
                    Turn(s, data, host, now);
                    break;
                case Step.Run:
                    if (_kind == OverdriveWindow.Swordplay) Bar(s, w, screens, host, now);
                    else if (_kind == OverdriveWindow.Bushido) Sequence(w, screens.Bushido, host, now);
                    else if (_kind == OverdriveWindow.Fury) Turns(w, screens.Fury, host, now);
                    else Slots(s, w, screens, host, now);
                    break;
                case Step.After:
                    if (_kind == OverdriveWindow.Slots) CaptureSlotsResult(w);
                    // the window closes (state 10 hands the result to the game, then 0) and the Overdrive runs
                    if (data.View.ActingActor == _actor && data.View.ActingCommand != 0xffff && !_loggedActing)
                    {
                        _loggedActing = true;
                        _sawActing = true;
                        Log($"acting command 0x{data.View.ActingCommand:x4}");
                    }
                    if (!w.Open && now - _stepAt > 2)
                    {
                        if (_kind == OverdriveWindow.Slots) { AfterSlotsRound(data, host, now); break; }
                        Pass();
                        break;
                    }
                    double afterLimit = _kind == OverdriveWindow.Slots && _round < _repeatRounds ? 35 : 20;
                    if (now - _stepAt > afterLimit) Finish(false, $"the {_name} window did not close (state {w.State})");
                    break;
            }
            if (_cost && screens.Showing) { _costFrames++; }
        }

        /// <summary>
        /// Kimahri's, Yuna's and Rikku's Overdrives are lists FFXU already draws (Ronso Rage, Grand Summon, Mix):
        /// once the list the game opens under the left page's Overdrive is open on the character's turn and has held
        /// still, every row FFXU draws is compared with the game's cell (blank, greyed, the number at its right) and
        /// the list is logged and pictured. Nothing is chosen from it. True once it has finished.
        /// </summary>
        private bool ListOpen(Snapshot s, BattleData data, Ui ui, double now)
        {
            var m = s.Menus;
            var list = data.View.List;
            if (m.BattleCharacter != _actor || !list.Open || list.Window == Page || m.BattleDepth < 1 || m.BattleTarget.Open)
            { _listSettled = 0; return false; }
            // the window draws what it was given last frame: a few frames still before it is read
            if (++_listSettled < 20) return true;
            var view = ui.Battle;
            var rows = view.Commands;
            var text = data.Text;
            var names = new StringBuilder();
            int shown = 0, greyed = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var cell = list.Cells[i];
                if (cell.Blank) continue;
                string name = text != null ? Named(s, text, cell) : $"0x{cell.Id:x4}";
                names.Append(names.Length > 0 ? ", " : "").Append(name).Append(cell.Locked ? " (greyed)" : "").Append(cell.HasValue ? " " + cell.Value : "");
            }
            if (rows.Columns != list.Columns) { Finish(false, $"the window lays the {_name} list out in {rows.Columns} column(s), the game in {list.Columns}"); return true; }
            for (int i = 0; i < rows.ShownRows; i++)
            {
                int at = view.Top + i;
                if (at >= list.Count) continue;
                var cell = list.Cells[at];
                string drawn = rows.RowText(i);
                if (cell.Blank)
                {
                    if (drawn.Length > 0) { Finish(false, $"the game's blank cell {at} is drawn as \"{drawn}\""); return true; }
                    continue;
                }
                string want = text != null ? Named(s, text, cell) : drawn;
                // a raw id is never a name (FFXU once drew the summon lists' battler indices as 0x0008)
                if (drawn.StartsWith("0x", StringComparison.Ordinal) || drawn == "?") { Finish(false, $"cell {at} is drawn as the raw \"{drawn}\", not a name"); return true; }
                if (drawn != want) { Finish(false, $"cell {at} is drawn as \"{drawn}\", the game's is \"{want}\""); return true; }
                if (rows.RowGreyed(i) != cell.Locked) { Finish(false, $"cell {at} ({want}) is drawn {(rows.RowGreyed(i) ? "greyed" : "usable")}, the game's is {(cell.Locked ? "greyed" : "usable")}"); return true; }
                string count = rows.RowCount(i), number = cell.HasValue ? cell.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
                if (number.Length > 0 && count != number) { Finish(false, $"cell {at} ({want}) shows \"{count}\" at its right, the game draws {number}"); return true; }
                shown++;
                if (cell.Locked) greyed++;
            }
            if (shown == 0) { Finish(false, $"the {_name} list is open but no row is drawn ({Where(s, data)})"); return true; }
            if (_gearList)
            {
                int gear = 0;
                for (int i = 0; i < list.Count; i++) if (!list.Cells[i].Blank && list.Cells[i].Gear >= 0) gear++;
                if (gear == 0) { Finish(false, $"the {_name} list (window 0x{list.Window:x}) has no gear cell: {names}"); return true; }
            }
            if (_compareStep < 0)
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(Paths.Data, $"overdrive-{_name.Replace(' ', '-').ToLowerInvariant()}-{(Looks.LiveLook.Classic ? "classic" : "remastered")}.png"));
                Log($"{_name} list open at update {s.Update}: window 0x{list.Window:x}, level {list.Depth}, {list.Count} cell(s) in {list.Columns} column(s), cursor {list.Cursor}: {names}");
                Log($"{shown} row(s) drawn as the game has them ({greyed} greyed), top {view.Top}, {view.AboveCount} more above, {view.BelowCount} more below");
            }
            if (!_gearList) { Finish(true, $"{_name}: {_passed} turn(s) passed; {_log}"); return true; }
            // lane B80: the comparison pane, over the worn piece and another one
            Compare(s, data, view, now);
            return true;
        }

        // lane B80: the cells visited (the worn piece, another piece), the one now, and when the cursor got there
        private int _compareStep = -1, _compareCell = -1, _compareSettled;
        private readonly System.Collections.Generic.List<int> _compareCells = new();
        private double _compareAt;

        /// <summary>
        /// Lane B80: with the Weapon or Armor list open, the game's cursor is walked (its own keys) to the piece the
        /// character wears and to another piece; at each, once the pane has held still, its two columns must name the
        /// worn piece and the one under the cursor (the game's own gear names) and list their auto-abilities by the
        /// game's names, marked as the view's records say; on the worn piece it must say so. Each stop is pictured.
        /// </summary>
        private void Compare(Snapshot s, BattleData data, BattleMenuView view, double now)
        {
            var list = data.View.List;
            var c = data.View.Compare;
            var text = data.Text;
            if (_compareStep < 0)
            {
                if (_uiScaleWanted && Ui.Instance is { } ui0) { ui0.SetScale(UserSettings.Current.UiScale); _uiScaleWanted = false; return; }
                _compareStep = 0; _compareAt = now;
                int worn = -1;
                if (!c.Open || !c.HasWorn) { Finish(false, $"the {_name} list is open but the view has no worn piece (compare open {c.Open}, worn {c.HasWorn})"); return; }
                _compareCells.Clear();
                for (int i = 0; i < list.Count; i++)
                {
                    if (list.Cells[i].Blank || list.Cells[i].Gear < 0) continue;
                    if (list.Cells[i].Id == c.Worn.Id) worn = i;
                    else _compareCells.Add(i);
                }
                if (worn < 0) { Finish(false, $"the worn piece 0x{c.Worn.Id:x4} is not in the {_name} list"); return; }
                if (_compareCells.Count == 0) { Finish(false, $"the {_name} list has only the worn piece: nothing to compare (pick a battle with more gear)"); return; }
                // the worn piece first, then every other piece in the list (the review: the first other one alone may
                // carry no ability, and then the selected column checks nothing)
                _compareCells.Insert(0, worn);
                _selectedRows = 0;
                Log($"compare: worn piece at cell {worn}, others at {string.Join(",", _compareCells.GetRange(1, _compareCells.Count - 1))}");
            }
            if (_compareStep >= _compareCells.Count)
            {
                // some other piece must have had an ability for the selected column to show (else nothing was checked)
                if (_selectedRows == 0 && !_selectedNoneLogged)
                {
                    _selectedNoneLogged = true;
                    Log("compare: no other piece in the list has an auto-ability: the selected column's rows were not checked");
                    if (!GameSettings.Flag("gear-allow-plain")) { Finish(false, "no selected-side ability row was checked (every other piece has none; --gear-allow-plain to accept)"); return; }
                }
                if (_gearCost && !GearCost(now)) return;
                Log($"compare: {_compareCells.Count - 1} other piece(s), {_selectedRows} selected-side ability row(s) and {_statsChecked} stats line(s) checked");
                Finish(true, $"{_name}: {_passed} turn(s) passed; {_log}");
                return;
            }
            int want = _compareCells[_compareStep];
            if (now - _compareAt > 15) { Finish(false, $"compare step {_compareStep}: the cursor never reached cell {want} (at {list.Cursor})"); return; }
            if (list.Cursor != want)
            {
                _compareSettled = 0;
                int key = CommandList.Step(list.Cursor, want, list.Columns, list.Count);
                if (key != 0 && GameHost.Instance is { } host) Press(host, now, s, key);
                return;
            }
            // the pane draws what the last frame gave it: a few frames still
            if (_compareCell != want) { _compareCell = want; _compareSettled = 0; }
            if (++_compareSettled < 12) return;
            var pane = view.Gear;
            var m = pane.Model;
            string look = Looks.LiveLook.Classic ? "classic" : "remastered";
            string where = $"compare {(_compareStep == 0 ? "on the worn piece" : "on another piece")} (cell {want})";
            if (!pane.Shown) { CompareFail($"{where}: the pane is not shown (view compare open {c.Open}, selected {c.HasSelected}, worn {c.HasWorn})"); return; }
            if (text == null) { CompareFail("no game text to check the pane against"); return; }
            bool onWorn = _compareStep == 0;
            if (c.OnWorn != onWorn) { CompareFail($"{where}: the view says on-worn {c.OnWorn}"); return; }
            string wornName = text.GearName(c.Worn.Name);
            if (wornName.Length == 0 || pane.WornName != wornName) { CompareFail($"{where}: the Equipped column names \"{pane.WornName}\", the game's worn piece is \"{wornName}\""); return; }
            if (onWorn)
            {
                if (pane.OnWornText.Length == 0) { CompareFail($"{where}: the pane doesn't say the cursor is on the piece worn"); return; }
            }
            else
            {
                string selName = text.GearName(list.Cells[want].Gear);
                if (selName.Length == 0 || pane.SelectedName != selName) { CompareFail($"{where}: the selected column names \"{pane.SelectedName}\", the cell is \"{selName}\""); return; }
                if (pane.OnWornText.Length != 0) { CompareFail($"{where}: the pane says \"Equipped\" on another piece"); return; }
            }
            // each ability row: the game's name of the view's ability, with the mark worked out here from the two raw
            // records (not from the pane's model): on the worn piece itself nothing is marked; otherwise an ability the
            // other piece lacks is + on the selected side and − on the worn side, one both have is plain
            string Check(GearPiece p, GearPiece? against, bool selectedSide)
            {
                for (int i = 0; i < GearCompareModel.Rows; i++)
                {
                    string drawn = selectedSide ? pane.SelectedText(i) : pane.WornText(i);
                    int a = p.Abilities[i];
                    if (GearPiece.Empty(a))
                    {
                        if (drawn.StartsWith("+", StringComparison.Ordinal) || drawn.StartsWith("−", StringComparison.Ordinal)) return $"empty row {i} reads \"{drawn}\"";
                        continue;
                    }
                    string name = text.Kernel(a);
                    if (name.Length == 0 || name.StartsWith("0x", StringComparison.Ordinal)) return $"ability 0x{a:x4} has no name";
                    if (!drawn.EndsWith(name, StringComparison.Ordinal)) return $"row {i} reads \"{drawn}\", the ability is \"{name}\"";
                    bool unique = against != null && !Holds(against, a);
                    bool plus = drawn.StartsWith("+", StringComparison.Ordinal), minus = drawn.StartsWith("−", StringComparison.Ordinal);
                    if (plus != (unique && selectedSide) || minus != (unique && !selectedSide))
                        return $"row {i} \"{drawn}\": the other piece {(against == null ? "isn't compared" : unique ? "lacks it" : "has it too")}";
                    if (selectedSide) _selectedRows++;
                }
                return "";
            }
            static bool Holds(GearPiece p, int a) { for (int k = 0; k < GearCompareModel.Rows; k++) if (p.Abilities[k] == a) return true; return false; }
            string bad = Check(c.Worn, onWorn ? null : c.Selected, false);
            if (bad.Length > 0) { CompareFail($"{where}: Equipped column: {bad}"); return; }
            if (!onWorn) { bad = Check(c.Selected, c.Worn, true); if (bad.Length > 0) { CompareFail($"{where}: selected column: {bad}"); return; } }
            // the stats line from the raw values: a weapon's power and either piece's crit bonus, shown only when they differ
            bool powerShown = !onWorn && _name == "Weapon" && c.Worn.Power != c.Selected.Power;
            bool critShown = !onWorn && c.Worn.Crit != c.Selected.Crit;
            string stats = pane.StatsText;
            if (powerShown != stats.Contains($"{c.Worn.Power} → {c.Selected.Power}") || critShown != stats.Contains($"{c.Worn.Crit} → {c.Selected.Crit}")
                || (!powerShown && !critShown && stats.Trim().Length > 0))
            { CompareFail($"{where}: the stats line reads \"{stats}\" (power {c.Worn.Power} → {c.Selected.Power}, crit {c.Worn.Crit} → {c.Selected.Crit})"); return; }
            if (powerShown || critShown) _statsChecked++;
            // the pane must stay clear of the help line, the CTB bar and the party panel, and on screen
            var box = pane.Root.worldBound;
            var help = view.HelpBox.worldBound;
            var panel = view.Panel.worldBound;
            if (box.Overlaps(help) || box.Overlaps(panel)) { CompareFail($"{where}: the pane {box} overlaps the help line {help} or the window {panel}"); return; }
            var tree = pane.Root.panel?.visualTree;
            foreach (var other in new[] { tree?.Q("battle-party"), tree?.Q(className: "ctb-bar") })
                if (other != null && other.resolvedStyle.display != DisplayStyle.None && box.Overlaps(other.worldBound))
                { CompareFail($"{where}: the pane {box} overlaps {other.name}{(other.name.Length == 0 ? "the CTB bar" : "")} {other.worldBound}"); return; }
            var screen = pane.Root.panel?.visualTree.worldBound ?? box;
            if (box.xMin < screen.xMin || box.xMax > screen.xMax || box.yMin < screen.yMin || box.yMax > screen.yMax) { CompareFail($"{where}: the pane {box} leaves the screen {screen}"); return; }
            if (_compareStep == 0) _paneSize = box.size;
            else if ((box.size - _paneSize).sqrMagnitude > 0.25f) { CompareFail($"{where}: the pane changed size from {_paneSize} to {box.size} as the cursor moved"); return; }
            Log($"compare {(onWorn ? "worn" : "other")} ({pane.Placement}, ui scale {UserSettings.Current.UiScale:0.##}): Equipped \"{pane.WornName}\" [{GearCompareModel.Describe(m.Worn)}], selected \"{pane.SelectedName}\" [{GearCompareModel.Describe(m.Selected)}]{(pane.OnWornText.Length > 0 ? " (on the worn piece)" : "")} {pane.StatsText.Trim()} {pane.FormulaText.Trim()}; pane {box} at {Screen.width}x{Screen.height}");
            ScreenCapture.CaptureScreenshot(Path.Combine(Paths.Data, $"gear-{_name.ToLowerInvariant()}-{(onWorn ? "worn" : $"cell{want}")}-{look}-{Screen.width}x{Screen.height}{ScaleTag}.png"));
            _compareStep++; _compareAt = now; _compareSettled = 0;
        }
        private Vector2 _paneSize;
        private bool _uiScaleWanted;
        private int _selectedRows, _statsChecked;
        private bool _selectedNoneLogged;
        private static string ScaleTag => Mathf.Approximately(UserSettings.Current.UiScale, 1f) ? "" : $"-ui{Mathf.RoundToInt(UserSettings.Current.UiScale * 100)}";

        /// <summary>A compare check failed: the screen as it was, then the failure.</summary>
        private void CompareFail(string message)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(Paths.Data, $"gear-{_name.ToLowerInvariant()}-FAIL-{(Looks.LiveLook.Classic ? "classic" : "remastered")}-{Screen.width}x{Screen.height}.png"));
            Finish(false, message);
        }

        // --gear-cost (lane B80): with the list still open on the other piece, 1 s to settle then 4 s with the pane
        // shown and 4 s with it off: the whole frame's work (main thread less its waits, render thread, GPU; mean and
        // p95) both ways, and the pane's own code per frame
        private readonly bool _gearCost = GameSettings.Flag("gear-cost");
        private FFXU.Runtime.Field.ClickToMove.ClickToMoveSelfTest.WorkRecorders? _work;
        private readonly FFXU.Runtime.Field.ClickToMove.ClickToMoveSelfTest.FrameWorkSample _workOn = new(), _workOff = new();
        private double _gearCostAt = -1;
        private long _paneTicks;
        private int _paneFrames;

        private bool GearCost(double now)
        {
            if (_gearCostAt < 0)
            {
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60;
                _work = new FFXU.Runtime.Field.ClickToMove.ClickToMoveSelfTest.WorkRecorders();
                _gearCostAt = now;
                return false;
            }
            double t = now - _gearCostAt;
            _progressAt = now;
            if (t < 1) return false;
            if (t < 5)
            {
                if (!GearComparePane.Measure) { GearComparePane.Measure = true; GearComparePane.Ticks = 0; _paneFrames = 0; }
                else { _work!.Record(_workOn); _paneFrames++; }
                return false;
            }
            if (!GearComparePane.Off) { _paneTicks = GearComparePane.Ticks; GearComparePane.Measure = false; GearComparePane.Off = true; return false; }
            if (t < 6) return false;
            if (t < 10) { _work!.Record(_workOff); return false; }
            GearComparePane.Off = false;
            _work!.Dispose(); _work = null;
            Application.targetFrameRate = -1;
            double own = _paneTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, _paneFrames);
            Log(FormattableString.Invariant($"COST {_name} list open: pane shown {_workOn.Format()}"));
            Log(FormattableString.Invariant($"COST {_name} list open: pane off {_workOff.Format()}"));
            Log(FormattableString.Invariant($"COST the pane's own code {own:F4} ms a frame over {_paneFrames} frames, {GearComparePane.Refreshes} text refresh(es) in the run"));
            return true;
        }

        /// <summary>
        /// Lane B28's tab check, on the character's own turn: each click of <see cref="TabPlan"/> in turn, with the
        /// check's mouse on the tab itself; the game's own window record must then be on that page (its level and level
        /// 1's kind) and the tab lit must be the game's page. A tab more than one key away must send nothing. Each page
        /// is pictured once the window has drawn it.
        /// </summary>
        private void Tabs(Snapshot s, BattleData data, Ui ui, double now)
        {
            var view = ui.Battle;
            var list = data.View.List;
            var m = s.Menus;
            var game = BattleMenuView.TabFor(m.BattleDepth, list.Page);
            // the game's level and page as they change, for a failure's line
            string seenPage = $"{s.Update}:{m.BattleDepth}/{(list.Open ? list.Depth : -1)}/0x{list.Page:x}/0x{list.Window:x}";
            if (_tabAt >= 0 && seenPage.Substring(seenPage.IndexOf(':')) != _tabSeen) { _tabSeen = seenPage.Substring(seenPage.IndexOf(':')); _trace.Append(' ').Append(seenPage); }
            if (!list.Open || list.Depth != m.BattleDepth) return;
            if (_tabAt < 0)
            {
                // the main page first: both side pages must be on offer (a full gauge; Tidus's Weapon, Armor, Escape)
                // the game takes no page key while its window still slides in (its step function isn't idle yet): a
                // steady 1.2 s on the main page first, as a hand would take
                if (game != BattleMenuView.PageTab.Main || m.BattleDepth != 0) { _tabSettled = 0; return; }
                if (_tabSettled++ == 0) _tabReadyAt = now;
                if (now - _tabReadyAt < 1.2) return;
                if ((view.TabsShown & 7) != 7) { Finish(false, $"the main page shows tabs {view.TabsShown} (want all three: {Where(s, data)})"); return; }
                if (view.TabLit != BattleMenuView.PageTab.Main) { Finish(false, $"the main page lights {view.TabLit}"); return; }
                Shot("main");
                Click(0, view, now);
                return;
            }
            var step = TabPlan[_tabAt];
            // the game's page at the click's level, held for a few frames, and the window's lit tab with it
            bool there = game == step.Then && m.BattleDepth == step.Depth;
            if (!there) { _tabSettled = 0; if (now - _tabClickedAt > 4) Finish(false, $"after click {_tabAt} ({step.What}) the game is at {game} level {m.BattleDepth}, page 0x{list.Page:x}; {BattleMenuView.TabClicks - _tabClicksBefore} key(s) sent ({GameInput.PressesSent[CommandList.Left] + GameInput.PressesSent[CommandList.Right] - _pressesBefore} reached the game), tab at {view.TabOf(step.Click).worldBound}"); return; }
            // each page held 1.2 s (the window slides in before it takes the next key); a click that must do nothing
            // waits as long, then checks nothing was sent
            if (_tabSettled++ == 0) _tabReadyAt = now;
            if (now - _tabReadyAt < 1.2) return;
            int sent = BattleMenuView.TabClicks - _tabClicksBefore;
            bool none = step.Click != step.Then;
            if (sent != (none ? 0 : 1)) { Finish(false, $"click {_tabAt} ({step.What}) sent {sent} page key(s)"); return; }
            if (view.TabLit != game) { Finish(false, $"click {_tabAt}: the game is on {game}, the window lights {view.TabLit}"); return; }
            Log($"click {_tabAt}: {step.What}: the game at {game} (level {m.BattleDepth}, page 0x{list.Page:x}), tab lit {view.TabLit}, {sent} key(s)");
            if (!none && step.Then != BattleMenuView.PageTab.Main) Shot(step.Then == BattleMenuView.PageTab.Left ? "left" : "right");
            if (_tabAt + 1 < TabPlan.Length) { Click(_tabAt + 1, view, now); return; }
            _mouse.Release();
            Finish(true, $"Tabs: {_passed} turn(s) passed; {_log}");
        }

        /// <summary>
        /// Lane B28's body check, on the character's turn: Attack (or the first item, for "Heal") to its target pick; the
        /// aimed battlers must be outlined in the intent's colour; the mouse over another body of that side aims the game
        /// at it; a click on it confirms, and the action must run on it. Each stage pictured.
        /// </summary>
        private void Body(Snapshot s, BattleData data, Ui ui, GameHost host, double now)
        {
            var m = s.Menus;
            var view = ui.Battle;
            var list = data.View.List;
            bool mine = m.BattleCharacter == _actor && m.BattleWindow != 0;
            switch (_bodyStep)
            {
                case 0:
                    if (m.BattleTarget.Open && mine)
                    {
                        if (_tabSettled++ == 0) _tabReadyAt = now;
                        if (now - _tabReadyAt < 1.2) return;
                        bool foe = m.BattleTarget.Side == 1;
                        // the game's pick opens where its memory says (this battle's Attack opened on the party): the
                        // other side is the game's own swap key, as a player would press it (lane B49: the battle's
                        // layout names it; Down where it isn't known)
                        if (foe != (_name == "Target") && _sideSwaps < 3)
                        {
                            if (now < _nextTap) return;
                            host.TapUpdates(AimWalk.Keys(BattleData.Shared.View.CursorType).Swap, 2); _sideSwaps++; _nextTap = now + 0.8; _tabSettled = 0;
                            _trace.Append($" swap side from {m.BattleTarget.Side}");
                            return;
                        }
                        if (foe != (_name == "Target")) { Finish(false, $"the {_name} pick aims at side {m.BattleTarget.Side} (character {m.BattleTarget.Character}, mask 0x{m.BattleTarget.Mask:x}, {Where(s, data)}; {_trace})"); return; }
                        var o = view.Outline;
                        if (_costOutline && !OutlineCost(now, view)) return;
                        if (BattleTargetOutline.Off) { Finish(true, $"{_name}: the pick with no outline{_outlineCost}"); return; }
                        if (o.Outlined == 0 || o.FramesDrawn == 0) { Finish(false, $"no battler outlined at the target pick ({o.Outlined} outlined, {o.FramesDrawn} frame(s) drawn)"); return; }
                        var want = BattleTargetOutline.ColourFor(m.BattleTarget.Side);
                        if (o.Colour != want) { Finish(false, $"the outline is {o.Colour}, the {(foe ? "foe" : "ally")} colour is {want}"); return; }
                        Log($"{_name}: the pick aims at {view.Target} (side {m.BattleTarget.Side}), {o.Outlined} outlined in {(foe ? "warm" : "cool")}, {view.Bodies.Count} body box(es)");
                        ShotBody("aim");
                        // another body of the side than the one aimed at, else the one aimed at
                        int pick = -1;
                        foreach (var (actor, _) in view.Bodies) if (actor != m.BattleTarget.Character) { pick = actor; break; }
                        if (pick < 0 && view.Bodies.Count > 0) pick = view.Bodies[0].Actor;
                        if (pick < 0) { Finish(false, "no body box to point at"); return; }
                        _bodyActor = pick; _bodyBefore = m.BattleTarget.Character;
                        _bodyAims = BattleMenuView.BodyAims; _bodyConfirms = BattleMenuView.BodyConfirms;
                        _mouse!.Move(view, BodySpot(view, pick));
                        _bodyStep = 1; _bodyAt = now;
                        return;
                    }
                    if (!mine) { Turn(s, data, host, now); _mainSince = -1; return; }
                    // the main page steady with its cells first (its record is filled a few frames after it opens)
                    if (m.BattleDepth == 0 && (!list.Open || list.Depth != 0 || list.Count == 0)) { _mainSince = -1; return; }
                    if (m.BattleDepth == 0 && _mainSince < 0) _mainSince = now;
                    if (m.BattleDepth == 0 && now - _mainSince < 1.2) return;
                    // Attack (row 0) at the top; "Heal": Item (its list), then its first usable cell
                    if (_name == "Target")
                    {
                        if (m.BattleDepth == 0 && list.Open && list.Depth == 0)
                            Press(host, now, s, list.Cursor != 0 ? CommandList.Step(list.Cursor, 0, list.Columns, list.Count) : Confirm);
                        return;
                    }
                    if (m.BattleDepth == 0 && !(list.Open && list.Depth >= 1))
                    {
                        int item = -1;
                        for (int i = 0; i < list.Count && item < 0; i++) if (data.Text?.Kernel(list.Cells[i].Id) == "Item") item = i;
                        if (item < 0)
                        {
                            var names = new StringBuilder();
                            for (int i = 0; i < list.Count; i++) names.Append($" 0x{list.Cells[i].Id:x4}={data.Text?.Kernel(list.Cells[i].Id)}");
                            Finish(false, $"no Item on the top page:{names} ({Where(s, data)})"); return;
                        }
                        Press(host, now, s, list.Cursor != item ? CommandList.Step(list.Cursor, item, list.Columns, list.Count) : Confirm);
                        return;
                    }
                    if (list.Open && list.Depth >= 1 && list.ValuePart == 2)
                    {
                        int first = -1;
                        for (int i = 0; i < list.Count && first < 0; i++) if (!list.Cells[i].Blank && !list.Cells[i].Locked) first = i;
                        if (first < 0) { Finish(false, "the item list has nothing to use"); return; }
                        Press(host, now, s, list.Cursor != first ? CommandList.Step(list.Cursor, first, list.Columns, list.Count) : Confirm);
                    }
                    return;
                case 1:
                    // lane B85: hover highlights only — sends no aim and does not move the game's cursor
                    if (BattleMenuView.BodyAims != _bodyAims) { Finish(false, $"hovering battler {_bodyActor} sent an aim ({BattleMenuView.BodyAims - _bodyAims})"); return; }
                    if (m.BattleTarget.Character != _bodyBefore) { Finish(false, $"hovering battler {_bodyActor} moved cursor from {_bodyBefore} to {m.BattleTarget.Character}"); return; }
                    if (m.BattleTarget.Open && view.BodyHovered == _bodyActor)
                    {
                        if (now - _bodyAt < .6) return;
                        Log($"hovering {data.Name(s, data.Text!, _bodyActor)} highlighted it with 0 aims sent (cursor still {_bodyBefore}), outline {view.Outline.Outlined}");
                        ShotBody("hover");
                        _bodyConfirms = BattleMenuView.BodyConfirms;
                        _mouse!.Click(view, BodySpot(view, _bodyActor));
                        _bodyStep = _bodyActor == _bodyBefore ? 3 : 2;
                        _bodyAt = now;
                        return;
                    }
                    if (now - _bodyAt > 4) Finish(false, $"hovering battler {_bodyActor}: hovered {view.BodyHovered}, cursor {m.BattleTarget.Character}, idValid {view.Outline.HasIdBuffer}");
                    return;
                case 2:
                    // lane B85: first click aims without confirming; second click confirms
                    if (!m.BattleTarget.Open) { Finish(false, $"first click on non-current battler {_bodyActor} closed target pick instead of aiming"); return; }
                    if (BattleMenuView.BodyConfirms != _bodyConfirms) { Finish(false, $"first click on non-current battler {_bodyActor} sent Confirm"); return; }
                    if (m.BattleTarget.Character == _bodyActor && view.AimWant < 0)
                    {
                        if (now - _bodyAt < .5) return;
                        Log($"first click aimed {data.Name(s, data.Text!, _bodyActor)} ({BattleMenuView.BodyAims - _bodyAims} aim(s), 0 confirms); clicking again to confirm");
                        ShotBody("aimed");
                        _bodyConfirms = BattleMenuView.BodyConfirms;
                        _mouse!.Click(view, BodySpot(view, _bodyActor));
                        _bodyStep = 3; _bodyAt = now;
                        return;
                    }
                    if (now - _bodyAt > 5) Finish(false, $"first click on battler {_bodyActor}: cursor still {m.BattleTarget.Character}, aims {BattleMenuView.BodyAims - _bodyAims}");
                    return;
                case 3:
                    if (data.View.ActingActor == _actor)
                    {
                        bool on = (data.View.ActingTargets & (1u << _bodyActor)) != 0;
                        if (!on) { Finish(false, $"the action ran on 0x{data.View.ActingTargets:x}, not battler {_bodyActor}"); return; }
                        if (BattleMenuView.BodyConfirms == _bodyConfirms) { Finish(false, "the action ran but no body click confirmed it"); return; }
                        if (view.Outline.Outlined != 0) { Finish(false, $"{view.Outline.Outlined} battler(s) still outlined while the action runs"); return; }
                        Log($"second click confirmed: {_name} ran on battler {_bodyActor} (targets 0x{data.View.ActingTargets:x}); the outline is gone");
                        ShotBody("acting");
                        _mouse!.Release();
                        Finish(true, $"{_name}: {_passed} turn(s) passed; {_log}");
                        return;
                    }
                    if (now - _bodyAt > 6) Finish(false, $"second click on battler {_bodyActor}'s body ran nothing ({Where(s, data)}; {BattleMenuView.BodyConfirms - _bodyConfirms} confirm(s) sent)");
                    return;
            }
        }

        private static Vector2 BodySpot(BattleMenuView view, int actor)
        {
            var panel = view.Panel.panel?.visualTree.worldBound ?? new Rect(0, 0, Screen.width, Screen.height);
            if (view.Outline.TryFindPanelPoint(actor, panel, out var p, out _)) return p;
            foreach (var (a, b) in view.Bodies) if (a == actor) return b.center;
            foreach (var (a, b) in view.OtherBodies) if (a == actor) return b.center;
            return Vector2.zero;
        }

        private void Press(GameHost host, double now, Snapshot s, int key)
        {
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 8) return;
            _trace.Append($" {s.Update}:{key:x}@{s.Menus.BattleCharacter}/{s.Menus.BattleDepth}/{s.Menus.BattleCursor}");
            host.TapUpdates(key, 1);
            _tapAt = s.Update; _nextTap = now + 0.45; _progressAt = now;
        }

        private void ShotBody(string stage) =>
            ScreenCapture.CaptureScreenshot(Path.Combine(Paths.Data, $"body-{_name.ToLowerInvariant()}-{stage}-{(Looks.LiveLook.Classic ? "classic" : "remastered")}.png"));

        private void Click(int at, BattleMenuView view, double now)
        {
            _tabAt = at; _tabSettled = 0; _tabClickedAt = now; _tabClicksBefore = BattleMenuView.TabClicks;
            _pressesBefore = GameInput.PressesSent[CommandList.Left] + GameInput.PressesSent[CommandList.Right];
            // --tabs-direct (diagnosis): the tab's own click handler without the mouse
            if (GameSettings.Flag("tabs-direct")) { view.ClickTab(TabPlan[at].Click); return; }
            _mouse!.Click(view, view.TabOf(TabPlan[at].Click).worldBound.center);
        }

        private void Shot(string page) =>
            ScreenCapture.CaptureScreenshot(Path.Combine(Paths.Data, $"tabs-{page}-{(Looks.LiveLook.Classic ? "classic" : "remastered")}.png"));

        /// <summary>The page the list is under: the right one (0xd) for the gear lists, else the left (specials) one.</summary>
        private int Page => _gearList ? BattleMenuView.RightWindow : BattleMenuView.SpecialsWindow;

        /// <summary>A cell's name as the window draws it: a piece of gear from its record, else its id's.</summary>
        private static string Named(Snapshot s, UiText text, ListCell cell) =>
            cell.Gear >= 0 ? text.GearName(cell.Gear) : BattleMenuView.RowName(s, text, cell.Id);

        /// <summary>Until the character's Overdrive runs: others pass with Attack; the character opens their left page and picks the first Overdrive.</summary>
        private void Turn(Snapshot s, BattleData data, GameHost host, double now)
        {
            var m = s.Menus;
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 8) return;
            if (data.View.ActingActor != BattleView.NoActor) return;
            int press = 0;
            var list = data.View.List;
            if (m.BattleTarget.Open) press = Confirm;
            else if (m.BattleWindow == 0 || m.BattleIds.Length < 2 || m.BattleCharacter < 0) return;
            else if (m.BattleCharacter != _actor) press = m.BattleDepth == 0 && m.BattleCursor != 0 ? CommandList.Up : Confirm;
            else if (m.BattleDepth == 0 && !(list.Open && list.Window == Page))
            {
                // the gear lists are on the right page (Weapon, Armor, Escape), which is always there
                if (_gearList) { press = Right; goto Send; }
                // the left page opens only when the game says the character can pay an Overdrive (MsCheckLeftWindow bit 2)
                if (!_gearList && (data.View.Find(_actor) is not { } t || (t.Left & 2) == 0)) return;
                press = Left;
            }
            else if (list.Open)
            {
                if (list.Count == 0) return;
                int want = -1;
                // on the left page the first Overdrive (it costs the gauge); in a list under it, either the exact Slots
                // command requested (0x3074..0x3077) or its first usable entry
                bool page = list.Window == Page;
                if (!page && _slotsCmd != 0)
                {
                    for (int i = 0; i < list.Count && want < 0; i++)
                        if (!list.Cells[i].Blank && !list.Cells[i].Locked && list.Cells[i].Id == _slotsCmd) want = i;
                    if (want < 0)
                    {
                        var cells = new StringBuilder();
                        for (int i = 0; i < list.Count; i++)
                        {
                            if (list.Cells[i].Blank) continue;
                            if (cells.Length > 0) cells.Append(", ");
                            cells.Append($"[{i}]=0x{list.Cells[i].Id:x4}{(list.Cells[i].Locked ? "(locked)" : "")}");
                        }
                        Finish(false, $"Slots command 0x{_slotsCmd:x4} ({_name}) not found in sub-menu (cells: {cells}; {Where(s, data)})");
                        return;
                    }
                }
                else
                {
                    for (int i = 0; i < list.Count && want < 0; i++)
                        if (!list.Cells[i].Blank && !list.Cells[i].Locked && (!page || (_gearList ? data.Text?.Kernel(list.Cells[i].Id) == _name : list.Cells[i].Overdrive))) want = i;
                    if (want < 0) { Finish(false, $"no {(_gearList ? _name : "Overdrive")} to choose on the character's page ({Where(s, data)})"); return; }
                }
                int step = CommandList.Step(list.Cursor, want, list.Columns, list.Count);
                press = step != 0 ? step : Confirm;
            }
            else press = Confirm;
            Send:
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{list.Open}/{list.Cursor}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.45;
            if (press == Confirm && !settled) return;
            if (press == Confirm && m.BattleCharacter != _actor && m.BattleDepth == 0 && !m.BattleTarget.Open) _passed++;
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
            // the game's own result byte, once its window has scored (state 5 sets it and moves to 6)
            if (w.Result == 1 && w.State >= OverdriveWindow.Hit && !_sawResult)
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
                // aimed but missed (the game put the marker back), or not read at all: aim again while there is time
                if (reset && unchecked(w.Update - _pressUpdate) <= 10) { _hitPressed = false; Log($"the aimed press at update {_pressUpdate} missed"); }
                else if (unchecked(w.Update - _pressUpdate) > 10) { _hitPressed = false; Log($"the aimed press at update {_pressUpdate} was not read"); }
                else return;
            }
            if (_tries >= 8) { Finish(false, $"eight aimed presses missed ({_log})"); return; }
            // the press is read about _delay updates on, against the marker before that update's step; the game runs its
            // window once or twice an update, so each try leads by one update less, the same, or one more
            int lead = Math.Max(0, _delay - 1 + (_tries % 3 == 1 ? -1 : _tries % 3 == 2 ? 1 : 0));
            int at = OverdriveWindow.Ahead(w.Marker, w.Step, start, length, lead);
            if (!w.InZone(at)) return;
            host.TapUpdates(Confirm, 1);
            _trace.Append(" [press]");
            _tries++;
            _hitPressed = true; _pressUpdate = w.Update;
            Log($"pressed for the zone at update {w.Update} (marker {w.Marker}, read at {at})");
        }

        /// <summary>
        /// Bushido: each button the game asks for, pressed once the game has counted the one before (its place in the
        /// sequence moved on). A press the game didn't take as the next one sends it back to the start: pressed again.
        /// </summary>
        private void Sequence(OverdriveWindow w, BushidoView view, GameHost host, double now)
        {
            if (w.State == OverdriveWindow.Running)
            {
                _sawRunning = true; _barFrames++;
                if (view.Visible) _barShown++;
                if (view.Visible && view.DoneShown != Math.Min(w.ButtonCount, Math.Max(0, (int)w.ButtonsDone))) _offBy++;
            }
            if (w.State != _lastState) { Log($"state {w.State} at update {w.Update} ({w.ButtonsDone}/{w.ButtonCount} pressed, result {w.Result}, left {w.Left:0.00} s)"); _lastState = w.State; }
            if (w.Result == 1 && w.State >= OverdriveWindow.Hit && !_sawResult) { _sawResult = true; Log($"the game scored the whole sequence at update {w.Update}"); Go(Step.After, now); _clipTail = 300; return; }
            if (w.State == OverdriveWindow.TimeUp || !w.Open && _sawRunning) { Finish(false, $"the sequence ended unfinished ({_log})"); return; }
            if (w.State != OverdriveWindow.Running || w.ButtonCount == 0) return;
            if (_seq.Length == 0)
            {
                for (int i = 0; i < w.ButtonCount; i++) _seq.Append(i == 0 ? "" : " ").Append(OverdriveWindow.ButtonName(w.Buttons[i]));
                Log($"the sequence: {_seq} ({w.ButtonCount} buttons)");
            }
            int at = Math.Max(0, (int)w.ButtonsDone);
            // the press before is counted (or was refused: the place went back) before the next one
            if (_pressedAt >= 0 && at == _pressedAt && unchecked(w.Update - _pressUpdate) < 12) return;
            if (_pressedAt >= 0 && at <= _pressedAt && at != _pressedAt + 1 && at < _pressedAt) _refused++;
            if (at >= w.ButtonCount || unchecked(w.Update - _pressUpdate) < 2) return;
            int key = OverdriveWindow.KeyOf(w.Buttons[at]);
            if (key == 0) { Finish(false, $"no key for button 0x{w.Buttons[at]:x4}"); return; }
            if (_refused > 3) { Finish(false, $"the game refused {_refused} presses ({_log})"); return; }
            host.TapUpdates(key, 1);
            _pressedAt = at; _pressUpdate = w.Update;
            _trace.Append(' ').Append(w.Update).Append(':').Append(at).Append('=').Append(OverdriveWindow.ButtonName(w.Buttons[at]));
        }

        /// <summary>
        /// Fury: Left and Right in turn, a few updates apart (the game counts a turn once it has read both); until the
        /// time is up. With the stick (control 1) the keys do nothing: that is reported, not guessed around.
        /// </summary>
        private void Turns(OverdriveWindow w, FuryView view, GameHost host, double now)
        {
            if (w.State == OverdriveWindow.Running)
            {
                _sawRunning = true; _barFrames++;
                if (view.Visible) _barShown++;
                if (view.Visible && view.LevelShown != w.Level) _offBy++;
            }
            if (w.State != _lastState) { Log($"state {w.State} at update {w.Update} (level {w.Level}, presses {w.Presses}, gauge {w.Gauge}/{w.GaugeWidth}, {(w.Stick ? "stick" : "keyboard")}, left {w.Left:0.00} s)"); _lastState = w.State; }
            if (w.Level != _levelSeen) { _levelSeen = w.Level; _trace.Append(' ').Append(w.Update).Append(":L").Append(w.Level); }
            if (_sawRunning && w.State >= 6 && !_sawResult)
            {
                _sawResult = true;
                if (w.Level < 2) { Finish(false, $"the game counted {w.Level} hit(s) from {_turnPresses} presses ({_log})"); return; }
                Log($"the game counted {w.Level} hits from {_turnPresses} presses, handed on at update {w.Update}");
                Go(Step.After, now); _clipTail = 300; return;
            }
            // closed (or the battle gone) before the hand-on was seen: no proof the game counted the hits
            if (_sawRunning && !w.Open) { Finish(false, $"the Fury window closed before FFXU saw the game hand the hits on ({_log})"); return; }
            if (!_sawRunning && !w.Open) return;
            if (w.State != OverdriveWindow.Running || unchecked(w.Update - _pressUpdate) < 3) return;
            if (w.Stick && _turnPresses == 0) Log("the game reads the stick here (control mode 1): keyboard turns may not count");
            host.TapUpdates(_turnPresses % 2 == 0 ? Left : Right, 1);
            _turnPresses++;
            _pressUpdate = w.Update;
        }

        /// <summary>
        /// Wakka's Slots (Element, Attack, Status, Aurochs Reels, consecutive repeat rounds, and underwater Layout B):
        /// verifies the window state, dynamic title, active reel, strip lengths, HD atlas, and ResultHold UI state,
        /// stops each spinning drum with Confirm calibrated for 3-of-a-kind matches (with a 3.5 s per-reel fallback so
        /// it never stalls), and captures up to 4 shots when <c>--wakka-shots=DIR</c> is set.
        /// </summary>
        private void Slots(Snapshot s, OverdriveWindow w, OverdriveScreens screens, GameHost host, double now)
        {
            var view = screens.Slots;
            CaptureSlotsResult(w);

            if (view.AtlasReady && !_slotsAtlasReady)
            {
                _slotsAtlasReady = true;
                Log($"Slots HD atlas ready at update {s.Update} (magic {w.SlotsMagicId})");
            }
            if (w.State != _lastState)
            {
                Log($"round {_round} state {w.State} at update {s.Update} (reelKind {w.SlotsReelKind}, active {w.SlotsActiveReel}, matched {w.SlotsMatched}, magic {w.SlotsMagicId}, left {w.Left:0.00} s)");
                _lastState = w.State;
            }

            if (w.State == OverdriveWindow.SlotsSpinning)
            {
                if (_slotsSpinStartedAt < 0) _slotsSpinStartedAt = now;
                _sawRunning = true;
                _barFrames++;
                _roundBarFrames++;
                if (view.Visible) { _barShown++; _roundBarShown++; }

                byte expectedReelKind = (byte)(_slotsCmd - 0x3074);
                if (w.SlotsReelKind != expectedReelKind)
                {
                    Finish(false, $"round {_round}: SlotsReelKind was {w.SlotsReelKind}, expected {expectedReelKind} for {_name} (0x{_slotsCmd:x4})");
                    return;
                }
                if (_round == 2 && _round1AtlasVersion >= 0 && (!view.AtlasReady || view.Atlas.Version != _round1AtlasVersion))
                {
                    Finish(false, $"round 2: Slots HD atlas was not reused (ready {view.AtlasReady}, version {view.Atlas.Version}, round 1 version {_round1AtlasVersion}; {_log})");
                    return;
                }
                if (view.Visible)
                {
                    string expectedTitle = SlotsLogic.ReelTitle(w.SlotsReelKind);
                    if (view.TitleShown != expectedTitle)
                    {
                        _offBy++;
                        if (!_slotsTitleMismatchLogged)
                        {
                            _slotsTitleMismatchLogged = true;
                            Log($"Slots title mismatch: shown \"{view.TitleShown}\", expected \"{expectedTitle}\"");
                        }
                    }
                    if (view.ActiveReelShown != w.SlotsActiveReel)
                    {
                        _offBy++;
                        if (!_slotsActiveMismatchLogged)
                        {
                            _slotsActiveMismatchLogged = true;
                            Log($"Slots active reel mismatch: shown {view.ActiveReelShown}, game {w.SlotsActiveReel}");
                        }
                    }
                }
                for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
                {
                    if (w.Reels[k].StripLen == 0)
                    {
                        Finish(false, $"round {_round}: Slots reel {k} has StripLen == 0 during spinning (magic {w.SlotsMagicId})");
                        return;
                    }
                }
                if (w.SlotsActiveReel == 0 && !_slotsAllReelsHaveTarget)
                {
                    int initialTarget = PickSlotsTarget(w, 0);
                    if (initialTarget >= 0)
                    {
                        byte tgt = (byte)initialTarget;
                        _slotsAllReelsHaveTarget = StripContains(w.Reels[0], tgt)
                            && StripContains(w.Reels[1], tgt)
                            && StripContains(w.Reels[2], tgt);
                    }
                }
            }

            // Completion: result hold (4) or slide-out (5) with all 3 reels stopped (or finishing state 6)
            if (w.State >= OverdriveWindow.SlotsResultHold)
            {
                if (_classicShotChangedLook)
                {
                    Looks.LiveLook.Set(_classicShotSavedLook, "selftest");
                    _classicShotChangedLook = false;
                    _classicShotStage = 4;
                }
                _slotsFinal0 = ResolvedReelSymbol(w.Reels[0]);
                _slotsFinal1 = ResolvedReelSymbol(w.Reels[1]);
                _slotsFinal2 = ResolvedReelSymbol(w.Reels[2]);
                _slotsMatched = w.SlotsMatched;
                if (w.SlotsMagicId != 0) _slotsMagicId = w.SlotsMagicId;
                if (_round == 1 && _round1AtlasVersion < 0 && view.AtlasReady)
                    _round1AtlasVersion = view.Atlas.Version;

                var outcome = SlotsLogic.EvaluateOutcome(_slotsFinal0, _slotsFinal1, _slotsFinal2);

                if (w.State == OverdriveWindow.SlotsResultHold && view.Visible && !_slotsResultHoldVerified)
                {
                    _slotsResultHoldVerified = true;
                    if (view.StoppedCountShown != OverdriveWindow.SlotsReels)
                    {
                        Finish(false, $"round {_round}: SlotsResultHold StoppedCountShown was {view.StoppedCountShown}, expected {OverdriveWindow.SlotsReels} ({_log})");
                        return;
                    }
                    bool matched = _slotsMatched != 0;
                    if (outcome.Kind != 0)
                    {
                        string expectedOutcomeText = matched ? "GOOD!  " + outcome.Label : outcome.Label;
                        if (view.OutcomeShown != expectedOutcomeText)
                        {
                            Finish(false, $"round {_round}: SlotsResultHold OutcomeShown was \"{view.OutcomeShown}\", expected \"{expectedOutcomeText}\" (matched {_slotsMatched}, symbols [{_slotsFinal0},{_slotsFinal1},{_slotsFinal2}]; {_log})");
                            return;
                        }
                        bool hasHit = view.Root.ClassListContains("od-hit");
                        if (hasHit != matched)
                        {
                            Finish(false, $"round {_round}: SlotsResultHold .od-hit was {hasHit}, expected {matched} (matched {_slotsMatched}, outcome \"{outcome.Label}\"; {_log})");
                            return;
                        }
                        bool expectedMissed = !matched && outcome.Kind == 16;
                        bool hasMissed = view.Root.ClassListContains("od-missed");
                        if (hasMissed != expectedMissed)
                        {
                            Finish(false, $"round {_round}: SlotsResultHold .od-missed was {hasMissed}, expected {expectedMissed} (matched {_slotsMatched}, outcome kind {outcome.Kind}; {_log})");
                            return;
                        }
                    }
                }

                if (view.StoppedCountShown != OverdriveWindow.SlotsReels && w.State < OverdriveWindow.SlotsSlideOut)
                    return;

                if (_wakkaShotsDir != null && _round == 1 && !_shot04Taken)
                {
                    // Wait a few frames on ResultHold so UI Toolkit renders the Remastered outcome / "GOOD!" banner
                    bool waitingLook = Looks.LiveLook.Switchable && view.Root.ClassListContains("od-classic") && !_classicShotSavedLook;
                    if (w.State == OverdriveWindow.SlotsResultHold && view.Visible && (++_resultShotFrames < 3 || waitingLook && _resultShotFrames < 30))
                        return;
                    TakeWakkaShot("04-result-remastered.png", now);
                    _shot04Taken = true;
                }

                if (!_slotsOutcomeLogged)
                {
                    _slotsOutcomeLogged = true;
                    _sawResult = true;
                    string goodTag = _slotsMatched != 0 ? " GOOD!" : "";
                    Log($"round {_round} stopped: [{SlotsLogic.SymbolName(_slotsFinal0)}, {SlotsLogic.SymbolName(_slotsFinal1)}, {SlotsLogic.SymbolName(_slotsFinal2)}] (matched {_slotsMatched}{goodTag}, outcome \"{outcome.Label}\", magic {_slotsMagicId})");
                }
                Go(Step.After, now);
                _clipTail = 300;
                return;
            }

            // Closed before result hold/completion was observed
            if (_sawRunning && !w.Open)
            {
                Finish(false, $"round {_round}: the {_name} window closed before result hold/completion ({_log})");
                return;
            }
            if (!_sawRunning && !w.Open) return;
            if (w.State != OverdriveWindow.SlotsSpinning) return;

            bool holdingForShots = _wakkaShotsDir != null && _round == 1 && HandleWakkaSpinShots(w, view, now);
            if (holdingForShots)
            {
                _shotHoldActive = true;
                return;
            }
            if (_shotHoldActive)
            {
                _shotHoldActive = false;
                _slotsReelStartedAt = now;
            }

            int active = w.SlotsActiveReel;
            if (active >= OverdriveWindow.SlotsReels) return;
            if (active != _slotsLastActiveReel)
            {
                _slotsLastActiveReel = active;
                _slotsReelStartedAt = now;
                _slotsTargetSymbol = -1;
            }
            if (_slotsReelStartedAt < 0) _slotsReelStartedAt = now;

            // Wait for the previous reel to settle onto its locked symbol before aiming the next reel at it
            if (active > 0 && w.Reels[active - 1].ReelState != SlotsLogic.ReelStopped && now - _slotsReelStartedAt < 2.0)
                return;

            var reel = w.Reels[active];
            if (reel.ReelState != SlotsLogic.ReelSpinning) return;

            if (_slotsTargetSymbol < 0)
                _slotsTargetSymbol = PickSlotsTarget(w, active);

            if (_slotsHasPressed && unchecked(w.Update - _pressUpdate) < 8) return;

            bool timedOut = now - _slotsReelStartedAt >= 3.5 || (w.Left > 0f && w.Left <= 4.5f);
            bool aimReady = _slotsTargetSymbol < 0 || IsSlotsTargetApproaching(reel, w.SlotsMaxVel, (byte)_slotsTargetSymbol);
            if (!timedOut && !aimReady) return;

            host.TapUpdates(Confirm, 1);
            _slotsHasPressed = true;
            _pressUpdate = w.Update;
            _trace.Append($" {w.Update}:R{active}@0x{reel.Pos:x}(tgt={_slotsTargetSymbol}{(timedOut ? ",to" : "")})");
        }

        private bool HandleWakkaSpinShots(OverdriveWindow w, SlotsView view, double now)
        {
            if (w.SlotsActiveReel != _slotsShotSeenReel)
            {
                _slotsShotSeenReel = w.SlotsActiveReel;
                _slotsShotReelAt = now;
            }

            // Never jeopardize the 20 s Slots timer waiting on screenshots
            if (w.Left > 0f && w.Left < 7.0f)
            {
                if (_classicShotChangedLook)
                {
                    Looks.LiveLook.Set(_classicShotSavedLook, "selftest");
                    _classicShotChangedLook = false;
                }
                _classicShotStage = 4;
                return false;
            }

            // 1. 01-spinning-remastered.png: SlotsSpinning, visible, HD atlas ready, Reel 0 at full speed
            if (!_shot01Taken)
            {
                if (w.SlotsActiveReel == 0 && view.Visible && view.AtlasReady && w.Reels[0].ReelState == SlotsLogic.ReelSpinning)
                {
                    if (++_shot01Frames >= 2)
                    {
                        TakeWakkaShot("01-spinning-remastered.png", now);
                        _shot01Taken = true;
                    }
                    return true;
                }
                return w.SlotsActiveReel == 0 && _slotsSpinStartedAt >= 0 && now - _slotsSpinStartedAt < 4.0;
            }

            // Brief beat after shot 01 before stopping Reel 0
            if (w.SlotsActiveReel == 0 && now - _lastShotAt < 0.3) return true;

            // 2. 02-reel1-locked-remastered.png: Reel 0 stopped, ActiveReel == 1, Reel 1 spinning
            if (!_shot02Taken && w.SlotsActiveReel == 1)
            {
                if (w.Reels[0].ReelState == SlotsLogic.ReelStopped && w.Reels[1].ReelState == SlotsLogic.ReelSpinning
                    && view.Visible && now - _lastShotAt >= 0.3)
                {
                    if (++_shot02Frames >= 2)
                    {
                        TakeWakkaShot("02-reel1-locked-remastered.png", now);
                        _shot02Taken = true;
                    }
                }
                return _slotsShotReelAt < 0 || now - _slotsShotReelAt < 4.5;
            }

            // 3. 03-classic-look.png: toggle Classic while Reel 1/2 spins, wait frames, capture, wait >= 0.35 s, restore
            if (_shot02Taken && _classicShotStage < 4 && (w.SlotsActiveReel == 1 || w.SlotsActiveReel == 2))
            {
                switch (_classicShotStage)
                {
                    case 0:
                        if (now - _lastShotAt < 0.35) return true;
                        if (Looks.LiveLook.Switchable)
                        {
                            _classicShotSavedLook = Looks.LiveLook.Classic;
                            Looks.LiveLook.Set(true, "selftest");
                            _classicShotChangedLook = true;
                            _classicShotStage = 1;
                            _classicShotFrames = 0;
                            _classicShotAt = now;
                        }
                        else
                        {
                            TakeWakkaShot("03-classic-look.png", now);
                            _classicShotStage = 4;
                        }
                        return true;
                    case 1:
                        if (view.Root.ClassListContains("od-classic")) _classicShotFrames++;
                        if (_classicShotFrames >= 5 || now - _classicShotAt > 1.2)
                        {
                            TakeWakkaShot("03-classic-look.png", now);
                            _classicShotStage = 2;
                            _classicShotFrames = 0;
                            _classicShotAt = now;
                        }
                        return true;
                    case 2:
                        _classicShotFrames++;
                        if (_classicShotFrames >= 5 && now - _classicShotAt >= 0.35)
                        {
                            Looks.LiveLook.Set(_classicShotSavedLook, "selftest");
                            _classicShotChangedLook = false;
                            _classicShotStage = 3;
                            _classicShotFrames = 0;
                            _classicShotAt = now;
                        }
                        return true;
                    case 3:
                        if (view.Root.ClassListContains("od-classic") == _classicShotSavedLook) _classicShotFrames++;
                        if (_classicShotFrames >= 4 || now - _classicShotAt > 1.2)
                            _classicShotStage = 4;
                        return true;
                }
            }
            return false;
        }

        private void TakeWakkaShot(string fileName, double now)
        {
            if (_wakkaShotsDir == null) return;
            ScreenCapture.CaptureScreenshot(Path.Combine(_wakkaShotsDir, fileName));
            _lastShotAt = now;
            _slotsShotsTaken++;
            Log($"wakka shot {fileName}");
        }

        private void CaptureSlotsResult(OverdriveWindow w)
        {
            if (w.Kind != OverdriveWindow.Slots) return;
            if (w.SlotsMagicId != 0) _slotsMagicId = w.SlotsMagicId;
            if (w.SlotsResultKind != 0)
            {
                _slotsResultKind = w.SlotsResultKind;
                _slotsResultHits = w.SlotsResultHits;
                _slotsResultCommand = w.SlotsResultCommand;
                if (!_slotsResultLogged)
                {
                    _slotsResultLogged = true;
                    Log($"round {_round} result: kind {_slotsResultKind}, hits {_slotsResultHits}, cmd 0x{_slotsResultCommand:x4}, magic {_slotsMagicId}");
                    VerifyCapturedSlotsResult();
                }
            }
        }

        private void VerifyCapturedSlotsResult()
        {
            if (_slotsResultKind == 0) return;
            if (_slotsFinal0 == SlotsLogic.SymbolEmpty || _slotsFinal1 == SlotsLogic.SymbolEmpty || _slotsFinal2 == SlotsLogic.SymbolEmpty) return;
            var expected = SlotsLogic.EvaluateOutcome(_slotsFinal0, _slotsFinal1, _slotsFinal2);
            if (expected.Kind == 0) return;
            if (_slotsResultKind != expected.Kind)
            {
                Finish(false, $"round {_round}: SlotsResultKind was {_slotsResultKind}, expected {expected.Kind} for [{SlotsLogic.SymbolName(_slotsFinal0)}, {SlotsLogic.SymbolName(_slotsFinal1)}, {SlotsLogic.SymbolName(_slotsFinal2)}] ({_log})");
                return;
            }
            if ((byte)(_slotsCmd - 0x3074) == SlotsLogic.ReelAttack && _slotsResultHits != expected.Hits)
            {
                Finish(false, $"round {_round}: Attack Reels SlotsResultHits was {_slotsResultHits}, expected {expected.Hits} for [{SlotsLogic.SymbolName(_slotsFinal0)}, {SlotsLogic.SymbolName(_slotsFinal1)}, {SlotsLogic.SymbolName(_slotsFinal2)}] ({_log})");
            }
        }

        private void AfterSlotsRound(BattleData data, GameHost host, double now)
        {
            bool confirmed = _sawActing || _slotsResultKind != 0;
            if (!confirmed)
            {
                if (now - _stepAt < 6) return;
                Finish(false, $"round {_round}: neither ActingActor == {_actor} nor SlotsResultKind != 0 was observed after Slots closed ({_log})");
                return;
            }
            VerifyCapturedSlotsResult();
            if (_finish) return;

            if (_round == 1)
            {
                _firstMagicId = _slotsMagicId;
                _round1BarFrames = _roundBarFrames;
                _round1BarShown = _roundBarShown;
            }
            else if (_round == 2)
            {
                _secondMagicId = _slotsMagicId;
                _round2BarFrames = _roundBarFrames;
                _round2BarShown = _roundBarShown;
            }

            if (_round < _repeatRounds)
            {
                // Let Round 1's Overdrive animation finish so Wakka's gauge drains before refilling for Round 2
                if (data.View.ActingActor != BattleView.NoActor) return;
                if (_round1BarShown == 0 || _round1BarShown < _round1BarFrames)
                {
                    Finish(false, $"round 1: FFXU's {_name} screen shown on {_round1BarShown}/{_round1BarFrames} running frames ({_log})");
                    return;
                }
                Log($"round 1 complete (magic {_firstMagicId}, {SlotsLayoutName(_firstMagicId)}); refilling gauge for round 2");
                _round++;
                ResetSlotsRound();
                if (!host.Game!.SelfCheckFullGauge(_actor))
                {
                    Finish(false, "round 2 full gauge refused: " + host.Error);
                    return;
                }
                Go(Step.Turn, now);
                return;
            }

            Pass();
        }

        private void ResetSlotsRound()
        {
            _sawRunning = false;
            _sawResult = false;
            _slotsOutcomeLogged = false;
            _slotsResultLogged = false;
            _slotsHasPressed = false;
            _loggedActing = false;
            _sawActing = false;
            _slotsTargetSymbol = -1;
            _slotsLastActiveReel = -1;
            _slotsShotSeenReel = -1;
            _slotsAllReelsHaveTarget = false;
            _slotsResultHoldVerified = false;
            _slotsSpinStartedAt = -1;
            _slotsReelStartedAt = -1;
            _slotsShotReelAt = -1;
            _slotsMagicId = 0;
            _slotsResultKind = 0;
            _slotsResultHits = 0;
            _slotsResultCommand = 0;
            _slotsMatched = 0;
            _slotsFinal0 = SlotsLogic.SymbolEmpty;
            _slotsFinal1 = SlotsLogic.SymbolEmpty;
            _slotsFinal2 = SlotsLogic.SymbolEmpty;
            _roundBarFrames = 0;
            _roundBarShown = 0;
            _lastState = 0;
            _pressUpdate = 0;
            _menuSeen = "";
        }

        private static byte ResolvedReelSymbol(SlotsReelData r)
        {
            if (r.CenterSymbol < SlotsLogic.SymbolCount) return r.CenterSymbol;
            return SlotsLogic.PaylineSymbol(r.Strip, r.StripLen, r.Pos);
        }

        private static int PickSlotsTarget(OverdriveWindow w, int active)
        {
            if (active == 0)
            {
                if (w.SlotsReelKind == SlotsLogic.ReelAttack) return SlotsLogic.SymbolHit2;
                if (w.SlotsReelKind == SlotsLogic.ReelAurochs) return SlotsLogic.SymbolAurochs;
                if (w.SlotsReelKind == SlotsLogic.ReelStatus) return SlotsLogic.SymbolSkull;
                return SlotsLogic.SymbolFire;
            }
            byte locked0 = ResolvedReelSymbol(w.Reels[0]);
            if (locked0 < SlotsLogic.SymbolCount && StripContains(w.Reels[active], locked0))
                return locked0;
            if (w.SlotsReelKind == SlotsLogic.ReelAttack) return SlotsLogic.SymbolHit2;
            if (w.SlotsReelKind == SlotsLogic.ReelAurochs) return SlotsLogic.SymbolAurochs;
            if (w.SlotsReelKind == SlotsLogic.ReelStatus) return SlotsLogic.SymbolSkull;
            if (StripContains(w.Reels[active], SlotsLogic.SymbolFire)) return SlotsLogic.SymbolFire;
            return -1;
        }

        private static bool StripContains(SlotsReelData r, byte target)
        {
            int len = Math.Min((int)r.StripLen, r.Strip.Length);
            for (int i = 0; i < len; i++)
                if (r.Strip[i] == target) return true;
            return false;
        }

        private static bool IsSlotsTargetApproaching(SlotsReelData r, int maxVel, byte target)
        {
            int len = Math.Min((int)r.StripLen, r.Strip.Length);
            if (len <= 0 || !StripContains(r, target)) return true;

            // From ffx-magic/src/s6_misc.rs (counters_step): reading Confirm in state 2 transitions
            // immediately to state 3 and floors stop_pos = (pos_at_press >> 16) << 16 with zero extra
            // symbol overshoot. Predict 2 updates ahead and center the press window around frac = 0x8000
            // with width >= step + 0x1000 so a spinning reel can never skip it while tolerating +/- 1..2
            // updates of input latency.
            int step = r.Vel != 0 && r.Vel != int.MinValue
                ? Math.Abs(r.Vel)
                : (maxVel > 0 ? maxVel : SlotsLogic.DefaultMaxVel);
            int predPos = r.Pos - 2 * step;
            int predTop = ((predPos >> 16) % len + len) % len;
            int predCenter = (predTop + 1) % len;
            int frac = predPos & 0xffff;
            int window = Math.Min(0x10000, Math.Max(step + 0x1000, 0x4000));
            int lo = Math.Max(0x0000, (0x10000 - window) / 2);
            int hi = 0x10000 - lo;
            return r.Strip[predCenter] == target && frac >= lo && frac < hi;
        }

        private static string SlotsLayoutName(ushort magicId) => magicId switch
        {
            565 or 691 or 693 or 695 or 697 => "Layout A",
            644 or 692 or 694 or 696 or 698 => "Layout B",
            _ => "unknown",
        };

        private void Pass()
        {
            if (_barShown == 0) { Finish(false, $"FFXU's {_name} screen was never shown"); return; }
            if (_barShown < _barFrames) { Finish(false, $"FFXU's {_name} screen was hidden on {_barFrames - _barShown} of {_barFrames} running frames"); return; }
            if (_offBy > 0) { Finish(false, $"FFXU's {_name} screen differed from the game's state on {_offBy} frame(s)"); return; }
            if (_kind == OverdriveWindow.Slots)
            {
                if (!_slotsAtlasReady) { Finish(false, $"FFXU's {_name} HD atlas never finished loading ({_log})"); return; }
                if (_slotsExpectLayoutB)
                {
                    string layout = SlotsLayoutName(_slotsMagicId);
                    if (layout != "Layout B")
                    {
                        Finish(false, $"wakka-underwater expected Layout B (644/692/694/696/698), got magic {_slotsMagicId} ({layout}; {_log})");
                        return;
                    }
                    Log($"underwater Layout B verified: magic {_slotsMagicId} ({layout})");
                }
                if (_mode == "wakka-attack" && _slotsAllReelsHaveTarget && _slotsMatched == 0)
                {
                    Finish(false, $"wakka-attack failed to land a 3-of-a-kind GOOD! match ([{SlotsLogic.SymbolName(_slotsFinal0)}, {SlotsLogic.SymbolName(_slotsFinal1)}, {SlotsLogic.SymbolName(_slotsFinal2)}]; {_log})");
                    return;
                }
                if (_repeatRounds == 2)
                {
                    if (_round1BarShown == 0 || _round2BarShown == 0)
                    { Finish(false, $"repeat Slots did not render on both rounds (r1 {_round1BarShown}/{_round1BarFrames}, r2 {_round2BarShown}/{_round2BarFrames}; {_log})"); return; }
                    if (_firstMagicId == 0 || _secondMagicId == 0)
                    { Finish(false, $"repeat Slots missing magic id (r1 {_firstMagicId}, r2 {_secondMagicId}; {_log})"); return; }
                    Log($"consecutive Slots rounds verified (clean reset, second-round display, atlas reuse): r1 magic {_firstMagicId} ({SlotsLayoutName(_firstMagicId)}, {_round1BarShown}/{_round1BarFrames}), r2 magic {_secondMagicId} ({SlotsLayoutName(_secondMagicId)}, {_round2BarShown}/{_round2BarFrames})");
                }
            }
            string cost = "";
            if (_cost)
            {
                double ms = _costFrames == 0 ? 0 : OverdriveScreens.Ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _costFrames;
                cost = $"; COST: the screen's own code {ms:F4} ms a frame over {_costFrames} frame(s) shown";
            }
            string shots = _wakkaShotsDir != null ? $"; shots {_slotsShotsTaken}" : "";
            Finish(true, $"{_name}: {_passed} turn(s) passed, the screen shown on {_barShown}/{_barFrames} running frames; {_log}{cost}{shots}"
                + (_clip != null ? $"; clip {_clip.Frames} frame(s)" : ""));
        }

        private string Where(Snapshot s, BattleData data)
        {
            var m = s.Menus; var l = data.View.List;
            return $"character {m.BattleCharacter}, level {m.BattleDepth}, cursor {m.BattleCursor}, window 0x{m.BattleWindow:x}, target {m.BattleTarget.Open}, list {(l.Open ? $"0x{l.Window:x} level {l.Depth} cursor {l.Cursor}/{l.Count}" : "closed")}, actor {_actor} {(data.View.Find(_actor) is { } t ? $"gauge {t.Limit}/{t.LimitMax} left {t.Left}" : "absent")}";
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
            if (step == Step.Run) OverdriveScreens.Measure = _cost;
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
            if (_classicShotChangedLook)
            {
                Looks.LiveLook.Set(_classicShotSavedLook, "selftest");
                _classicShotChangedLook = false;
            }
            _mouse?.Release();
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
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
