#nullable enable
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// The battle UI's player check: <c>--selftest-battle-ui --devsave=7 [--battle=F,G,N]</c> fights a battle to its
    /// end through the game's own input and checks the turn order bar, the names and the results on the way.
    /// <c>--battle-ui-shots=DIR</c> saves a picture of each stage; <c>--battle-ui-cost</c> measures what the bar and
    /// its avatars cost per frame at 60 frames a second while a target is chosen (the frame's GPU and main-thread
    /// time with the bar against without it, and the time and the allocations of the bar's own code);
    /// <c>--battle-ui-stop-after-cost</c> then ends the check there (PASS with both kinds of segment measured).
    /// <c>--battle-ui-sequence</c> saves the acting battler's avatar over consecutive frames of its action as one
    /// contact sheet, and logs which of those frames redrew it. <c>--battle-ui-hover</c> walks the command window
    /// (and one level of its sub-menus) with the game's own cursor before the first command is given: for every
    /// command under the cursor it compares the bar's rows with the rows of the game's own CTB window at that
    /// moment, saves a picture, and saves one more while the rows slide to a changed order. <c>--battle-ui-walk</c>
    /// (lane B21, <see cref="BattleWalkCheck"/>) walks every list the game lays out in columns by key and by pointer
    /// before the first command is given, and checks that the game's cursor lands where it was sent.
    /// <c>--battle-ui-item</c> then uses the first item and waits for the game's status line;
    /// <c>--battle-ui-command=Steal</c> instead uses that top command on its first target, passing the turns of
    /// characters who lack it with Attack (<c>--party=HEX</c> picks the battle party, as for the pose check).
    /// <c>--battle-ui-then-flee</c> (lane B402, with <c>--battle-ui-command</c>) flees after the command and passes when
    /// the results show exactly when the battle gained something: in the bag, or as a steal the game's own hit record
    /// shows (lane B430, the STOLEN band, logged as <c>stolen N, listed R</c>).
    /// <c>--battle-ui-full-gauge=ACTOR</c> has the native library fill that party actor's Overdrive gauge at the
    /// first turn menu (self-checks only), for the Overdrive gauge and tab.
    ///
    /// The gear exchange opens only with 200 pieces of gear held, which no developer save has. With pictures asked
    /// for, the check ends by laying that screen out from a made-up state (<see cref="BattleEndView.Staged"/>): the
    /// pictures named <c>staged-</c> show the layout, not the game.
    /// </summary>
    internal sealed class BattleUiSelfTest : MonoBehaviour
    {
        private const double Segment = 4;
        private const int Segments = 10;
        private int _phase, _frame, _taps, _shots, _resultState = -1;
        private double _entered, _started, _readySince = -1, _nextTap, _segmentAt, _doneAt = -1;
        private string? _shotDir;
        private BattleWalkCheck? _walk;
        /// <summary>Lane B49: <c>--battle-ui-aim-axes</c>, the mouse aim checked against the battle's key layout.</summary>
        private AimAxesCheck? _axes;
        private string _axesSummary = "";
        /// <summary>Lane B28: <c>--battle-ui-click-target</c> confirms the item's target by a click on its mark.</summary>
        private bool _clickTarget, _clickWhole;
        private int _clickConfirms;
        private string _clickLine = "";
        private bool _item;
        private int _itemRow, _itemStep;
        private double _statusAt;
        private string _itemSummary = "", _statusSeen = "", _overdriveSummary = "", _statusAfter = "", _statusLast = "";
        private int _statusLines;
        /// <summary><c>--battle-ui-command=NAME</c>: the top command to use instead of an item (e.g. Steal), on its first target.</summary>
        private string? _command;
        /// <summary>Lane B402 (<c>--battle-ui-then-flee</c>): after the command the party flees (Escape on the right
        /// page); the results must show exactly when the battle gained something (a steal), and stay hidden otherwise.</summary>
        private bool _thenFlee, _fleeGained, _fleeViewSeen, _fleeShot, _fleeWon;
        private int _fleeStolen, _fleeStolenRows;
        private string _fleeStolenText = "";
        private int _fleeSkipped0;
        private uint _fleeTapAt;
        private string _fleeMenuSeen = "";
        /// <summary>
        /// Lane B430's review (<c>--battle-ui-then-load</c>, with <c>--battle-ui-command</c>): a quick save is made in
        /// the field before the battle; once the command's steal is recorded, the save is loaded from inside the battle
        /// (the battle is left first, lane B148) and the next battle is fought to its results, which must list no steal
        /// of the battle before the load.
        /// </summary>
        private bool _thenLoad, _loadSaved;
        private FFXU.Runtime.Saves.SaveEntry? _loadTarget;
        private int _loadField, _loadGroup, _loadFormation, _loadStolen, _loadShot, _loadSeen, _loadStale, _loadThief = -1;
        private double _loadFieldSince;
        private byte[]? _loadParty;
        /// <summary>Turns passed with Attack while the acting character lacks <see cref="_command"/>; whether this one's target was confirmed.</summary>
        private int _turnsPassed;
        /// <summary>The top command whose list is looked in for <see cref="_command"/> (-1 not yet, MaxValue none left).</summary>
        private int _subRow = -1;
        private bool _passConfirmed;
        /// <summary>The item confirmed (id, count then; -1 none) and whether its action was seen running.</summary>
        private int _itemId = -1, _itemCount = -1;
        private bool _actionSeen;
        /// <summary><c>--battle-ui-full-gauge</c>'s actor (-1 none): phase 1 waits for its gauge to read full.</summary>
        private int _fullGauge = -1;
        private string? _clipDir;
        private int _clipFrames;
        private string _walkSummary = "";
        private bool _finish, _cost, _sequence, _hover, _lowHp, _sawCount, _sawGil, _sawLetters, _sawTarget;
        // lane B94: --battle-ui-low-hp lowers party HP via ally attacks and captures the panel once below half
        private int _lowHpVictim = -1, _lowHpHits;
        private bool _lowHpShotMid, _lowHpCaptured;
        private double _lowHpProgressAt, _lowHpAimedAt, _lowHpTargetAt = -1, _lowHpSettledAt = -1;
        private string _lowHpSig = "", _lowHpSummary = "";
        private string _summary = "";
        // the cost measurement
        private int _segment = -1, _n;
        private double _gpuSum, _mainSum, _frameSum;
        private long _allocSum, _ownTicks, _ownAlloc, _allocLast;
        private bool _allocKnown;
        private readonly double[] _gpu = new double[2], _main = new double[2], _frameMs = new double[2], _alloc = new double[2];
        private readonly int[] _segments = new int[2];
        private double _own, _ownBytes;
        private ProfilerRecorder _gpuRecorder, _mainRecorder;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-battle-ui")) return;
            new GameObject("Battle UI check").AddComponent<BattleUiSelfTest>();
        }

        private void Awake()
        {
            _shotDir = GameSettings.Arg("battle-ui-shots");
            // ScreenCapture resolves a relative path under the player's data folder, not the working directory
            if (_shotDir != null) _shotDir = Path.GetFullPath(_shotDir);
            _cost = GameSettings.Flag("battle-ui-cost");
            _sequence = GameSettings.Flag("battle-ui-sequence");
            _hover = GameSettings.Flag("battle-ui-hover");
            _lowHp = GameSettings.Flag("battle-ui-low-hp");
            if (GameSettings.Flag("battle-ui-walk")) _walk = new BattleWalkCheck();
            _command = GameSettings.Arg("battle-ui-command");
            _thenFlee = GameSettings.Flag("battle-ui-then-flee");
            _clickTarget = GameSettings.Flag("battle-ui-click-target");
            // the target is clicked on its mark: the walk check's mouse does it (without a walk of its own)
            if (_clickTarget && _walk == null) _walk = new BattleWalkCheck { Skip = true };
            // lane B402: the command then the flee, without the column walk
            if (_thenFlee && _command != null && _walk == null) _walk = new BattleWalkCheck { Skip = true };
            // lane B430's review: the command, then the load from the battle, without the column walk
            _thenLoad = GameSettings.Flag("battle-ui-then-load");
            if (_thenLoad && _command != null && _walk == null) _walk = new BattleWalkCheck { Skip = true };
            _item = _walk != null && (GameSettings.Flag("battle-ui-item") || _command != null);
            if (GameSettings.Flag("battle-ui-aim-axes")) _axes = new AimAxesCheck(_walk ??= new BattleWalkCheck { Skip = true });
            // a clip of the walk: every rendered frame at a 60 fps cap, one picture each (encode with ffmpeg -framerate 60)
            _clipDir = GameSettings.Arg("battle-ui-clip");
            if (_clipDir != null && _walk != null)
            {
                _clipDir = Path.GetFullPath(_clipDir);
                Directory.CreateDirectory(_clipDir);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                _walk.TapGap = 0.45;
            }
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void OnDestroy()
        {
            _walk?.Release();
            if (_clipTexture != null) { _clipTexture.Release(); Destroy(_clipTexture); }
            _gpuRecorder.Dispose(); _mainRecorder.Dispose();
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            var data = BattleData.Shared;
            if (now - _started > GameSettings.Int("selftest-timeout", 240))
            {
                // a picture of where it stuck (a scripted battle's own window, a scene that never hands over)
                Shot("timeout");
                var stuck = host.View.Current;
                Finish(false, $"timed out in phase {_phase} (battle {stuck?.World.Battle}, results {stuck?.Menus.BattleEnd.Open}, taps {_taps}, "
                    + $"messages {stuck?.Messages.Count ?? 0}, command depth {stuck?.Menus.BattleDepth}, cursor {ui.Battle.Commands.Cursor})");
                return;
            }
            if (host.Game == null || host.View.Current is not { } s || BattleHudView.Current is not { } hud) return;
            _frame++;
            var end = s.Menus.BattleEnd;
            if (_sequence && _shotDir != null && !_sheetDone && (_sheet != null || _phase == 3 && data.View.ActingActor != BattleView.NoActor))
                Sequence(hud, data.View);
            switch (_phase)
            {
                case 0 when FieldReady(s, now) && _frame > 30:
                    // lane B430's review: the quick save the load comes back to, in the field, before the battle
                    if (_thenLoad && _loadTarget == null)
                    {
                        if (!_loadSaved)
                        {
                            if (host.Game.SaveAvailability != 1) break;
                            ui.SaveHere(host.Game);
                            if (!ui.SaveBusy) { Finish(false, "the quick save did not start: " + host.Error); break; }
                            _loadSaved = true; _entered = now; break;
                        }
                        if (ui.SaveBusy) { if (now - _entered > 30) Finish(false, "the quick save did not end"); break; }
                        _loadTarget = ui.SaveLibrary.Read().Find(e => !e.Stock);
                        if (_loadTarget == null) { Finish(false, "the quick save was not written"); break; }
                        Debug.Log($"ffx battle-ui: quick save {_loadTarget.ShortName} made for the load from the battle");
                    }
                    string[] parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    (_loadField, _loadGroup, _loadFormation) = (field, group, formation);
                    if (GameSettings.Arg("party") is { Length: 16 } party)
                    {
                        var bytes = new byte[8];
                        for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                        if (_thenLoad) _loadParty = bytes;
                        Debug.Log(host.Game.SetBattleParty(bytes) ? $"ffx battle-ui: battle party {party}" : "ffx battle-ui: --party not written");
                    }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue the battle"); break; }
                    // the Overdrive proof: no developer save has a full gauge, so the native library fills one at the
                    // first turn menu (self-checks only)
                    if (GameSettings.Arg("battle-ui-full-gauge") is { } gauge && int.TryParse(gauge, out int gaugeActor))
                    {
                        if (!host.Game.SelfCheckFullGauge(gaugeActor)) { Finish(false, "the full gauge was refused: " + host.Error); break; }
                        _fullGauge = gaugeActor;
                    }
                    Next(now); break;
                // the command window is open: the bar shows the order with the chooser on top
                case 1 when s.World.Battle && WorldReady(s) && ui.Battle.Commands.Cursor >= 0 && hud.Bar.Rows > 0 && hud.Bar.Animating == 0
                    && now - _entered > 1.5 && (hud.Portraits.Pending == 0 || now - _entered > 25):
                    if (_fullGauge >= 0 && data.View.Find(_fullGauge) is { } filled && !filled.LimitFull)
                    {
                        if (now - _entered > 6.5) { Finish(false, $"actor {_fullGauge}'s gauge is not full 5 s into the battle ({filled.Limit}/{filled.LimitMax}, left {filled.Left})"); break; }
                        break;
                    }
                    if (!CheckBar(s, ui, hud, data, out string why)) { Finish(false, why); break; }
                    if (!CheckOverdrive(ui, hud, data, out _overdriveSummary)) { Finish(false, _overdriveSummary); break; }
                    Shot("bar-choosing");
                    if (_lowHp) { _phase = 70; _entered = now; _lowHpProgressAt = now; _lowHpSig = ""; break; }
                    if (_axes != null) { _phase = 60; _entered = now; break; }
                    if (_walk != null) { _phase = 40; _entered = now; break; }
                    if (_shotDir != null) { _phase = 30; _entered = now; break; }
                    if (_hover) { _phase = 20; _hoverAt = now; _hoverStep = 0; break; }
                    Tap(host, now); Next(now); break;
                // lane B21: the lists in columns walked by key and by pointer, then on as without it
                case 40:
                    if (_clipDir != null) StartCoroutine(ClipFrame());
                    int walked = _walk!.Tick(s, ui, host, now);
                    if (_walk.Picture) { _walk.Picture = false; Shot("walk-grid-" + _shots); }
                    if (walked < 0) { Finish(false, _walk.Why); break; }
                    if (walked == 0) break;
                    _walkSummary = _walk.Skip ? "" : _walk.Summary + (_clipDir != null ? $"; clip {_clipFrames} frame(s)" : "");
                    Shot("walk-done");
                    if (_item) { _phase = 50; _entered = _statusAt = now; _itemRow = 0; break; }
                    if (_shotDir != null) { _phase = 30; _entered = now; break; }
                    if (_hover) { _phase = 20; _hoverAt = now; _hoverStep = 0; break; }
                    Tap(host, now); _phase = 2; _entered = now; break;
                // lane B49: hovers and clicks over the bodies, then the battle is fought out
                case 60:
                    int axes = _axes!.Tick(s, ui, host, now);
                    if (axes < 0) { Shot("aim-axes-fail"); Finish(false, _axes.Why); break; }
                    if (axes == 0) break;
                    _axesSummary = _axes.Summary;
                    Debug.Log("ffx battle-ui: " + _axesSummary);
                    if (GameSettings.Flag("battle-ui-stop-after-aim"))
                    { Finish(true, $"battle UI (stopped after the aim): {_axesSummary}"); break; }
                    _phase = 4; _entered = now; break;
                // lane B402: flee after the command; the results open with what the battle gained
                case 80 when end.Open:
                    _fleeGained = data.EmptySkip.Gained; _fleeStolen = data.View.StolenCount; _phase = 81; _entered = now;
                    // a real flee earns no gil and no AP on the game's own results (a win does; a stolen item may
                    // still be listed, so items are not the test)
                    _fleeWon = end.GilWon != 0 || Array.Exists(end.Ap, b => b != 0);
                    Debug.Log($"ffx battle-ui: the results open (state {end.State}) {(_fleeWon ? "with spoils: the battle was won, not fled" : "empty of spoils: fled")}, gained in battle {_fleeGained}");
                    break;
                case 80 when s.World.Battle && now >= _nextTap:
                    FleeStep(s, data, host, now); break;
                // the results: on the screen (a player confirms them) or hidden and walked through by the skip
                case 81:
                    bool viewOpen = ui.Battle.End.Open;
                    if (viewOpen) _fleeViewSeen = true;
                    // lane B430: the stolen item is listed apart from the spoils
                    if (viewOpen && ui.Battle.End.StolenRowsShown > _fleeStolenRows)
                    { _fleeStolenRows = ui.Battle.End.StolenRowsShown; _fleeStolenText = ui.Battle.End.StolenText; }
                    if (viewOpen && !_fleeShot && now - _entered > 1.2) { _fleeShot = true; Shot("flee-results"); _nextTap = now + 0.6; }
                    else if (viewOpen && _fleeShot && end.Open && now >= _nextTap) Tap(host, now);
                    if (!end.Open && !s.World.Battle && now - _entered > 1)
                    {
                        int skipped = data.EmptySkip.SkippedCount - _fleeSkipped0;
                        bool stolenOk = _fleeStolen == 0 ? _fleeStolenRows == 0 : _fleeStolenRows > 0 && _fleeStolenText.Length > 0;
                        // lane B430: a steal the game's own hit record shows counts as a gain too (one into a full stack
                        // moves nothing the bag's counts can see)
                        bool shouldShow = _fleeGained || _fleeStolen > 0;
                        string line = $"{_itemSummary}; {(_fleeWon ? "won, NOT fled" : "fled")}; gained in battle {_fleeGained}, results shown {_fleeViewSeen}, skipped {skipped}; stolen {_fleeStolen}, listed {_fleeStolenRows} ({_fleeStolenText}); back on the field";
                        Finish(!_fleeWon && _fleeViewSeen == shouldShow && skipped == (shouldShow ? 0 : 1) && stolenOk, "battle UI then flee: " + line);
                    }
                    break;
                // lane B94: lower party HP in a real battle by targeting allies with Attack, verify classes, and snap
                case 70:
                    TickLowHp(s, ui, hud, data, host, now);
                    break;
                // lane B21: an item used from the Item list (the list that counts items), then the game's status line
                case 50:
                    if (UseItem(s, ui, host, now) is { } used)
                    {
                        if (!used.Pass) { Finish(false, used.Why); break; }
                        _itemSummary = used.Why;
                        // --battle-ui-stop-after-item: a long battle (Tros) need not be fought out for this proof
                        if (GameSettings.Flag("battle-ui-stop-after-item"))
                        { Finish(true, $"battle UI (stopped after the item): {_walkSummary}; {_itemSummary}; {_overdriveSummary}"); break; }
                        if (_thenLoad) { _phase = 85; _entered = now; break; }
                        if (_thenFlee) { _phase = 80; _entered = now; _nextTap = now + 1; _fleeSkipped0 = data.EmptySkip.SkippedCount; break; }
                        Tap(host, now); _phase = 3; _entered = now;
                    }
                    break;
                // lane B430's review: the steal is recorded, then the quick save is loaded from inside the battle
                case 85:
                    if (data.View.StolenCount == 0)
                    { if (now - _entered > 25) Finish(false, "no steal was recorded in the battle before the load"); break; }
                    _loadStolen = data.View.StolenCount;
                    if (data.View.StolenCount > 0) _loadThief = data.View.Stolen[0].Actor;
                    if (host.Game.LoadAvailability != 3)
                    { if (now - _entered > 25) Finish(false, $"the game does not allow the load from the battle (code {host.Game.LoadAvailability})"); break; }
                    if (_loadTarget == null || !ui.LoadSave(_loadTarget))
                    { Finish(false, $"the load did not start (busy {ui.SaveBusy})"); break; }
                    Debug.Log($"ffx battle-ui: loading {_loadTarget.ShortName} from the battle: {_loadStolen} steal(s) recorded before it");
                    _phase = 86; _entered = now; _loadFieldSince = 0;
                    break;
                // the field after the load: the next battle is asked for there
                case 86:
                    bool fieldBack = FieldReady(s, now) && !ui.SaveBusy && !ui.LoadWaiting && !FFXU.Runtime.Saves.LoadCover.Rule.Active;
                    if (!fieldBack) { _loadFieldSince = 0; if (now - _entered > 90) Finish(false, $"the field did not come back after the load (battle {s.World.Battle}, busy {ui.SaveBusy}, waiting {ui.LoadWaiting})"); break; }
                    if (_loadFieldSince == 0) _loadFieldSince = now;
                    if (now - _loadFieldSince < 1.5) break;
                    Debug.Log($"ffx battle-ui: loaded {_loadTarget!.ShortName}: back on the field, steals in the view {data.View.StolenCount}; asking for battle {_loadField},{_loadGroup},{_loadFormation} again");
                    // the thief moves to the reserves, where no command is taken: the next battle's results must be
                    // empty of steals, not merely free of the ones taken before the load (with the thief still in
                    // the party the first run of this check read a fresh steal as a leak)
                    string nextParty = "the save's own";
                    if (_loadParty is { } was)
                    {
                        var next = (byte[])was.Clone();
                        int slot = Array.IndexOf(next, (byte)_loadThief);
                        if (slot is >= 0 and < 3)
                        {
                            for (int i = 3; i < next.Length && next[i] != 0xff; i++)
                            {
                                if (next[i] == _loadThief) continue;
                                next[slot] = next[i]; next[i] = (byte)_loadThief; break;
                            }
                        }
                        nextParty = BitConverter.ToString(next).Replace("-", "").ToLowerInvariant();
                        if (!host.Game.SetBattleParty(next)) Debug.Log("ffx battle-ui: the party for the next battle was not written");
                    }
                    Debug.Log($"ffx battle-ui: the next battle's party {nextParty}, without thief {_loadThief}");
                    if (!host.Game.RequestBattle(_loadField, _loadGroup, _loadFormation)) { Finish(false, "cannot queue the next battle"); break; }
                    _phase = 87; _entered = now; _nextTap = now + 4; _loadSeen = 0;
                    break;
                // the next battle is fought out with Confirm (Attack on its first target); its results are judged
                // judged on a view read in this battle: the native read that first sees the battle's state is
                // the one that drops the steals of the battle before, so a view from the battle's first frames
                // still has them (a run read one and failed)
                case 87 when s.World.Battle && _loadSeen == 0 && WorldReady(s) && data.View.InBattle
                    && ui.Battle.Commands.Cursor >= 0:
                    // a battle that starts after a load begins clean: the steal of the battle before is not in its view
                    _loadSeen = 1; _loadStale = data.View.StolenCount;
                    Debug.Log($"ffx battle-ui: the next battle's first command window: steals in the view {_loadStale}");
                    break;
                case 87 when end.Open: _phase = 88; _entered = now; break;
                case 87 when s.World.Battle && now >= _nextTap && now - _entered > 5: Tap(host, now); break;
                case 88 when now - _entered > 1.2 && _loadShot == 0: _loadShot = 1; Shot("next-battle-results"); break;
                case 88 when now - _entered > 2:
                {
                    int stale = data.View.StolenCount, rows = ui.Battle.End.StolenRowsShown;
                    string text = ui.Battle.End.StolenText;
                    Finish(_loadSeen == 1 && _loadStale == 0 && stale == 0 && rows == 0, "battle UI then load: " + _itemSummary
                        + $"; {_loadStolen} steal(s) recorded by {_loadThief}, then {_loadTarget!.ShortName} was loaded from the battle; the next battle"
                        + (_loadSeen == 1 ? $" opened its first command window with {_loadStale} steal(s) in the view" : " never opened its command window")
                        + $" and its results list stolen {stale}, {rows} row(s) ({text})");
                    break;
                }
                // A command list longer than the window, laid out from made-up ids (fifteen items): the cursor at the
                // list's top, then scrolled down and moved back to its middle, then at its end. The rows scroll under
                // the cursor and the window keeps its height.
                case 30 when _frame > _shotFrame + 1:
                    var ids = new byte[30];
                    for (int i = 0; i < 15; i++) { ids[2 * i] = (byte)i; ids[2 * i + 1] = 0x20; }
                    ui.Battle.StagedIds = ids; _listStep = 0; ui.Battle.StagedCursor = ListCursors[0];
                    _phase = 31; _entered = now; break;
                case 31 when now - _entered > 0.5:
                    if (ui.Battle.Commands.Cursor != ListRows[_listStep])
                    { Finish(false, $"the staged command list has its cursor on shown row {ui.Battle.Commands.Cursor}, not {ListRows[_listStep]}, with the cursor on {ListCursors[_listStep]}"); break; }
                    if (ListNames[_listStep] is { } list) Shot("staged-commands-" + list);
                    _phase = 32; _entered = now; break;
                // (a picture is taken at the end of its frame: the state changes in a later one)
                case 32 when _frame > _shotFrame + 1:
                    if (++_listStep < ListCursors.Length) { ui.Battle.StagedCursor = ListCursors[_listStep]; _phase = 31; _entered = now; break; }
                    ui.Battle.StagedIds = null;
                    _phase = 33; _entered = now; break;
                case 33 when now - _entered > 0.5:
                    if (_hover) { _phase = 20; _hoverAt = now; _hoverStep = 0; break; }
                    Tap(host, now); _phase = 2; _entered = now; break;
                case 20:
                    if (Hover(s, ui, hud, data, host, now)) { Tap(host, now); _phase = 2; _entered = now; }
                    break;
                // the cost is measured while a target is chosen: the bar is full and two of its avatars are large
                case 10: Cost(hud, now); break;
                case 11 when now - _entered > 0.5 && hud.Bar.Animating == 0: Tap(host, now); _phase = 3; _entered = now; break;
                // the target is being chosen: its row is marked and its avatar large
                case 2 when s.Menus.BattleTarget.Open && ui.Battle.TargetOpen && hud.Bar.Animating == 0 && now - _entered > 0.8
                    && (hud.Portraits.Pending == 0 || now - _entered > 10):
                    int aimed = 0;
                    for (int k = 0; k < hud.Bar.Model.Count; k++) if (hud.Bar.Model.Rows[k].Target) aimed++;
                    if (aimed == 0) { Finish(false, $"no row is marked as the target ({ui.Battle.Target})"); break; }
                    _sawTarget = true;
                    Debug.Log($"ffx battle-ui: target {ui.Battle.Target}; {aimed} row(s) marked; previewing {hud.Bar.Model.Previewing}");
                    Debug.Log($"ffx battle-ui: avatars: {hud.Portraits.Describe()}");
                    if (_shotDir != null) { Directory.CreateDirectory(_shotDir); hud.Portraits.Save(Path.Combine(_shotDir, "avatars.png")); }
                    Shot("bar-target");
                    if (_cost) { StartCost(); _phase = 10; _entered = now; break; }
                    Tap(host, now); Next(now); break;
                case 2 when s.World.Battle && !s.Menus.BattleTarget.Open && now >= _nextTap && now - _entered > 3:
                    Tap(host, now); break;
                // the action runs: the actor stays on top
                case 3 when data.View.ActingActor != BattleView.NoActor && ui.DamageNumbers > 0 && hud.Bar.Animating == 0:
                    if (hud.Bar.Model.Count == 0 || !hud.Bar.Model.Rows[0].Acting || hud.Bar.Model.Rows[0].Actor != data.View.ActingActor)
                    { Finish(false, "the turn being taken is not the bar's first row"); break; }
                    if (ui.Battle.PanelOpen) { Finish(false, "the command window is open while a command runs"); break; }
                    Debug.Log($"ffx battle-ui: acting {data.Name(s, Text(ui), data.View.ActingActor)} on 0x{data.View.ActingTargets:x}");
                    Shot("bar-acting"); Next(now); break;
                case 3 when end.Open: Next(now); break;
                case 3 when s.World.Battle && now >= _nextTap && now - _entered > 4: Tap(host, now); break;
                // fight on with the first command until the results open
                case 4 when end.Open && data.Results.Open && data.Results.Count > 0 && now - _entered > 0.3:
                    Next(now); break;
                case 4 when s.World.Battle && !end.Open && now >= _nextTap: Tap(host, now); break;
                // the results: the count, then its end, then the pages after it
                case 5:
                    var r = data.Results;
                    if (!end.Open && !s.World.Battle) { Finish(false, "the results closed before they were seen"); break; }
                    if (!_sawCount && !r.Done && now - _entered > 0.35)
                    {
                        _sawCount = true;
                        Debug.Log($"ffx battle-ui: results counting (state {end.State}): {Describe(r)}");
                        Shot("results-count");
                    }
                    // the gil count under way, when a frame of it is seen: the sweep across "+N gil"
                    if (!_sawGil && r.ApDone && r.GilLeft > 0 && r.GilLeft < r.GilWon && _frame > _shotFrame + 1)
                    {
                        _sawGil = true;
                        Shot("results-gil-count");
                    }
                    // the game waits for Confirm between its counts, as a player would give it
                    if (!r.Done && now - _entered > 2 && now >= _nextTap) { Tap(host, now); _nextTap = now + 1.5; }
                    // the picture of the end waits for the count's last sweep, its pop and the section marks to settle
                    if (r.Done && _doneAt < 0) _doneAt = now;
                    if (r.Done && now - _entered > 1.2 && now - _doneAt > 0.6)
                    {
                        if (r.Count == 0) { Finish(false, "the results have no rows"); break; }
                        Debug.Log($"ffx battle-ui: results counted: {Describe(r)}; stolen {data.View.StolenCount}, listed {ui.Battle.End.StolenRowsShown} ({ui.Battle.End.StolenText})");
                        if (data.View.StolenCount > 0 && ui.Battle.End.StolenRowsShown == 0)
                        { Finish(false, $"{data.View.StolenCount} steal(s) in the battle and the STOLEN band lists none"); break; }
                        _summary = Describe(r);
                        Shot("results-done"); Tap(host, now); _resultState = (int)end.State; Next(now);
                    }
                    break;
                case 6 when !end.Open && _shotDir != null && !_staged:
                    Stage(s, ui.Battle.End, data, 420); Next(now); break;
                // the exchange, laid out from a made-up state: the count first, so the rows have something earned
                case 7 when now - _entered > 0.4:
                    Stage(s, ui.Battle.End, data, 0); Next(now); break;
                // at rest: the tray and the lists move for a moment after the state changes, and a list measured while
                // it moves can read a pixel past its column (lane B430's review saw the tray 1 px out at 150%);
                // 4 s at the most
                case 8 when (now - _entered > 1.2 && ui.Battle.End.LayoutSettled) || now - _entered > 4:
                    // lane B386 lists whole held rows only: six fit at 85 and 100% of the UI scale, fewer at a larger
                    // one (four at 150% on 1080p, the rest as "N more"); the count that fits must be the count shown
                    int fitRows = ui.Battle.End.HeldVisibleRows;
                    string misfit = ui.Battle.End.SpoilsFit ? "" : "; " + ui.Battle.End.SpoilsFitReport;
                    if (!ui.Battle.End.ExchangeOpen || fitRows < 3 || ui.Battle.End.HeldNames.Count != Math.Min(6, fitRows) || misfit.Length > 0)
                    {
                        Shot("staged-exchange-fail");
                        Finish(false, $"the staged exchange shows {ui.Battle.End.HeldNames.Count} row(s) of the gear held with room for {fitRows}, open {ui.Battle.End.ExchangeOpen}, at rest {ui.Battle.End.LayoutSettled}{misfit}"); break;
                    }
                    Debug.Log($"ffx battle-ui: staged exchange (made-up state): held {string.Join(" | ", ui.Battle.End.HeldNames)}");
                    Shot("staged-exchange"); Next(now); break;
                // (a picture is taken at the end of its frame: the state changes in a later one)
                case 9 when now - _entered > 0.3 && _frame > _shotFrame + 1:
                    ui.Battle.End.Staged!.Picked = true; ui.Battle.End.Staged.State = 0x25;
                    _phase = 12; _entered = now; break;
                case 12 when now - _entered > 0.8:
                    Shot("staged-exchange-picked"); _phase = 13; _entered = now; break;
                // the same with seven characters and a seven-digit AP amount: what has to fit late in the game
                case 13 when now - _entered > 0.3 && _frame > _shotFrame + 1:
                    Stage(s, ui.Battle.End, data, 1234567, 7); _phase = 14; _entered = now; break;
                case 14 when now - _entered > 0.4:
                    Stage(s, ui.Battle.End, data, 0, 7); _phase = 15; _entered = now; break;
                // at rest, like the staged exchange above; a failure names the list that is cut off
                case 15 when (now - _entered > 1.4 && ui.Battle.End.LayoutSettled) || now - _entered > 4:
                    if (!ui.Battle.End.SpoilsFit) { Shot("staged-exchange-seven-fail"); Finish(false, $"the exchange with seven characters does not fit, at rest {ui.Battle.End.LayoutSettled}: {ui.Battle.End.SpoilsFitReport}"); break; }
                    Shot("staged-exchange-full"); _phase = 16; _entered = now; break;
                // and the page before it: seven rows, eight items and two pieces of gear
                case 16 when now - _entered > 0.3 && _frame > _shotFrame + 1:
                    var full = ui.Battle.End.Staged!;
                    full.State = 0x19; full.GearFull = false;
                    for (int i = full.Items.Count; i < 8; i++) full.Items.Add(new ItemStack { Slot = (byte)i, Id = (ushort)(0x2000 + i), Count = (byte)(i + 1) });
                    _phase = 17; _entered = now; break;
                case 17 when (now - _entered > 0.8 && ui.Battle.End.LayoutSettled) || now - _entered > 4:
                    if (!ui.Battle.End.SpoilsFit) { Shot("staged-results-full-fail"); Finish(false, $"the results with seven characters and eight items do not fit, at rest {ui.Battle.End.LayoutSettled}: {ui.Battle.End.SpoilsFitReport}"); break; }
                    Shot("staged-results-full"); _phase = 18; _entered = now; break;
                case 18 when now - _entered > 0.3 && _frame > _shotFrame + 1:
                    ui.Battle.End.Staged = null; ui.Battle.End.StagedView = null;
                    _phase = 6; _staged = true; break;
                case 6 when !end.Open && (_staged || _shotDir == null):
                    Finish(true, $"battle UI: the bar ({_rowsSeen} rows, {_portraitsSeen} avatars{(_sawLetters ? ", lettered fiends" : "")}), "
                        + $"{(_sawTarget ? "the target preview, " : "")}the results ({_summary}); {_shots} picture(s)"
                        + (_walk != null ? $"; {_walkSummary}" : "") + (_axes != null ? $"; {_axesSummary}" : "") + (_item ? $"; {_itemSummary}" : "") + $"; {_overdriveSummary}"); break;
                case 6 when (int)end.State != _resultState && now - _entered > 0.7:
                    _resultState = (int)end.State;
                    Debug.Log($"ffx battle-ui: results state {end.State}: {end.Items.Count} item(s), gear full {end.GearFull}");
                    Shot("results-page-" + end.State); _entered = now; break;
                case 6 when now >= _nextTap && now - _entered > 1.2: Tap(host, now); break;
            }
        }

        // the staged command list: where its cursor goes, the shown row that must be marked then, and the picture
        private static readonly int[] ListCursors = { 0, 10, 6, 14 }, ListRows = { 0, 7, 3, 7 };
        private static readonly string?[] ListNames = { "top", null, "middle", "bottom" };
        private int _listStep;
        private int _rowsSeen, _portraitsSeen, _shotFrame;
        private bool _staged;

        // ---- hovering commands: the bar against the game's own CTB window ----

        private const int UpKey = 0xc8, DownKey = 0xd0, CancelKey = 0x2d, SubRows = 5;
        private int _hoverStep, _hoverDepth, _hoverShots, _hoverMoving, _hoverOrders, _hoverCompared, _hoverMissed, _hoverCursor = -1, _hoverCursorDepth = -1;
        private double _hoverAt, _hoverAnimating = -1, _hoverCursorAt;
        private readonly uint[] _hoverSeen = new uint[2];
        private readonly int[] _hoverPresses = new int[2];
        private string _hoverOrder = "";
        private readonly System.Text.StringBuilder _hoverLine = new(), _hoverSummary = new();

        /// <summary>
        /// One step of the walk; true when every command has been looked at and the cursor is back on the first.
        /// It follows the game's cursor wherever a press takes it (a press held over a slow frame moves it twice).
        /// </summary>
        private bool Hover(Snapshot s, Ui ui, BattleHudView hud, BattleData data, GameHost host, double now)
        {
            var m = s.Menus;
            int rows = m.BattleIds.Length / 2;
            if (m.BattleCursor != _hoverCursor || m.BattleDepth != _hoverCursorDepth)
            { _hoverCursor = m.BattleCursor; _hoverCursorDepth = m.BattleDepth; _hoverCursorAt = now; }
            bool settled = now - _hoverCursorAt > 0.45 && now - _hoverAt > 0.9 && now >= _nextTap && hud.Bar.Animating == 0;
            switch (_hoverStep)
            {
                // the cursor rests on a row and the bar has settled: look, then move on
                case 0:
                    if (now - _hoverAt > 20) { Finish(false, $"the command window did not settle at level {_hoverDepth} (level {m.BattleDepth}, row {m.BattleCursor})"); return false; }
                    if (!settled || m.BattleDepth != _hoverDepth || m.BattleTarget.Open || m.BattleCursor < 0 || m.BattleCursor >= rows) return false;
                    int level = _hoverDepth == 0 ? 0 : 1, wanted = _hoverDepth == 0 ? rows : Math.Min(rows, SubRows);
                    bool fresh = (_hoverSeen[level] & 1u << m.BattleCursor) == 0;
                    if (fresh && m.BattleCursor < wanted)
                    {
                        if (!Look(s, hud, data)) return false;
                        _hoverSeen[level] |= 1u << m.BattleCursor;
                        // no preview at the top level: the row opens a sub-menu; go in and look there too
                        if (_hoverDepth == 0 && !data.View.HasPreview) { Press(host, 0x1c, now); _hoverStep = 2; _hoverAt = now; return false; }
                    }
                    // toward the first row not looked at yet
                    int next = -1;
                    for (int i = 0; i < wanted && next < 0; i++) if ((_hoverSeen[level] & 1u << i) == 0) next = i;
                    if (next >= 0 && _hoverPresses[level]++ < 4 * wanted) { Move(host, next > m.BattleCursor ? DownKey : UpKey, now); return false; }
                    if (next >= 0) _hoverMissed++;
                    if (_hoverDepth == 0) { _hoverStep = 4; _hoverAt = now; return false; }
                    Press(host, CancelKey, now); _hoverStep = 3; _hoverAt = now;
                    return false;
                // the cursor is moving: one picture while the rows slide to a changed order (when frames come fast enough)
                case 1:
                    if (hud.Bar.Animating > 0 && _hoverAnimating < 0) _hoverAnimating = now;
                    if (_hoverAnimating >= 0 && now - _hoverAnimating >= 0.05 && hud.Bar.Animating > 0 && _hoverMoving < 3)
                    {
                        _hoverMoving++;
                        Shot($"hover-{_hoverShots:00}-moving");
                        _hoverStep = 0; _hoverAt = now;
                    }
                    else if (now - _hoverAt > 1.2 || _hoverAnimating >= 0 && hud.Bar.Animating == 0) { _hoverStep = 0; _hoverAt = now; }
                    return false;
                // Confirm on a row without a preview: a sub-menu opens, or the target selection
                case 2:
                    if (m.BattleDepth >= 1 && !m.BattleTarget.Open && m.BattleCursor >= 0 && now - _hoverAt > 0.6)
                    { _hoverDepth = m.BattleDepth; _hoverSeen[1] = 0; _hoverPresses[1] = 0; _hoverStep = 0; _hoverAt = now; }
                    else if (m.BattleTarget.Open && now - _hoverAt > 0.6) { Press(host, CancelKey, now); _hoverStep = 3; _hoverAt = now; }
                    else if (now - _hoverAt > 4) { _hoverStep = 0; _hoverAt = now; }
                    return false;
                // back to the top level: Cancel until it shows
                case 3:
                    if (now - _hoverAt > 20) { Finish(false, "the command window did not come back to its top level"); return false; }
                    if (m.BattleDepth == 0 && !m.BattleTarget.Open) { if (!settled) return false; _hoverDepth = 0; _hoverStep = 0; _hoverAt = now; return false; }
                    if (now >= _nextTap + 0.8) Press(host, CancelKey, now);
                    return false;
                // every row seen: back to the first command
                default:
                    if (m.BattleDepth == 0 && m.BattleCursor == 0 && settled)
                    {
                        if (_hoverOrders < 2) { Finish(false, $"no two commands gave a different order ({_hoverSummary})"); return false; }
                        Debug.Log($"ffx battle-ui: hover: {_hoverShots} command(s) looked at, {_hoverCompared} of them against the game's own CTB window "
                            + $"(the same battlers in the same rows each time), {_hoverOrders} different orders: {_hoverSummary}; {_hoverMoving} picture(s) mid-slide"
                            + (_hoverMissed > 0 ? $"; {_hoverMissed} list(s) had rows the cursor never rested on (frames too slow for single presses: run this on a real GPU)" : ""));
                        return true;
                    }
                    if (now - _hoverAt > 30) { Finish(false, "the command cursor did not come back to the first command"); return false; }
                    if (settled && m.BattleDepth == 0 && m.BattleCursor > 0) Press(host, UpKey, now);
                    return false;
            }
        }


        /// <summary>Top commands that may open a list: every usable row but the first (Attack goes to a target).</summary>
        private static bool HasSubLists(CommandList list) => FirstSubList(list, 0) >= 0;

        private static int FirstSubList(CommandList list, int from)
        {
            for (int i = Math.Max(1, from); i < Math.Min(list.Count, 10); i++)
                if (!list.Cells[i].Blank && !list.Cells[i].Locked) return i;
            return -1;
        }

        /// <summary>The count the open list shows for <paramref name="id"/> while it is an item list; null otherwise.</summary>
        private static int? CountOf(CommandList list, int id)
        {
            if (!list.Open || list.ValuePart != 2) return null;
            for (int i = 0; i < list.Count; i++)
                if (list.Cells[i].Id == id && list.Cells[i].HasValue) return (int)list.Cells[i].Value;
            return null;
        }

        /// <summary>
        /// One step of using an item: Confirm on each top command until a list that counts items opens, Confirm its
        /// first item, Confirm its target, then wait for the game's status line ("… used") and take a picture of it.
        /// Null while under way; fails within about 5 s of no progress.
        /// </summary>
        private (bool Pass, string Why)? UseItem(Snapshot s, Ui ui, GameHost host, double now)
        {
            var list = BattleData.Shared.View.List;
            string status = ui.Battle.Status.Shown;
            if (status.Length > 0 && status != _statusLast)
            {
                // every new line the game shows (the command's name, then "Stole …"), logged and pictured
                _statusLines++;
                if (_statusSeen.Length == 0) _statusSeen = status; else _statusAfter = status;
                Shot(_statusLines == 1 ? "status-line" : $"status-line-{_statusLines}");
                Debug.Log($"ffx battle-ui: status line \"{status}\"");
                if (_itemStep == 3) _actionSeen = true;
            }
            _statusLast = status;
            string used = _command ?? "item";
            if (_itemStep == 3)
            {
                // proof it was used: the target window closed and the game ran the action (its actor acting), or the
                // item's count went down
                var view = BattleData.Shared.View;
                if (view.ActingActor != BattleView.NoActor) _actionSeen = true;
                if (_command == null && _itemId >= 0 && CountOf(view.List, _itemId) is { } left && left < _itemCount) _actionSeen = true;
                if (!_actionSeen && s.Menus.BattleTarget.Open && now - _statusAt > 5)
                    return (false, $"{used}: the target window is still open 5 s after {(_clickTarget ? "the click (" + _clickLine + ")" : "Confirm")}, no action ran");
                // a Confirm the game didn't take (the window still opening): pressed again
                if (!_actionSeen && s.Menus.BattleTarget.Open && now >= _nextTap && now - _statusAt > 1.5) { Tap(host, now); _nextTap = now + 1.5; }
                // a command's result follows its name on the line ("Steal", then "Stole …"): waited for
                if (_clickTarget && _actionSeen && _clickWhole && BattleMenuView.SideConfirms == _clickConfirms)
                    return (false, $"{used}: an action ran, but not from the click on a whole side ({_clickLine})");
                if (_clickTarget && _actionSeen && !_clickLine.Contains("; the action ran")) _clickLine += $"; the action ran{(_clickWhole ? $" from the side's Confirm ({BattleMenuView.SideConfirms - _clickConfirms} sent)" : "")}";
                if (_actionSeen && _statusAfter.Length > 0)
                    return (true, $"{used} used, the status line read \"{_statusSeen}\" then \"{_statusAfter}\"{(_clickTarget ? "; " + _clickLine : "")}");
                if (_actionSeen && _statusSeen.Length > 0 && (_command == null || now - _statusAt > 12))
                    return (true, $"{used} used, the status line read \"{_statusSeen}\"{(_clickTarget ? "; " + _clickLine : "")}");
                if (_actionSeen && now - _statusAt > 12) return (true, $"{used} used (the action ran); no status line seen in 12 s");
                if (!_actionSeen && now - _statusAt > 12) return (false, $"{used}: no action ran within 12 s of Confirm");
                return null;
            }
            if (now - _statusAt > (_itemStep == 5 ? 20 : 5))
                return (false, $"item use stuck at step {_itemStep} (list {(list.Open ? $"level {list.Depth} cursor {list.Cursor} part {list.ValuePart}" : "closed")}, target {s.Menus.BattleTarget.Open}, status \"{status}\")");
            if (now < _nextTap) return null;
            switch (_itemStep)
            {
                case 0: // at the top: to row _itemRow (or the row named by --battle-ui-command), Confirm
                    if (!list.Open || list.Depth != 0) return null;
                    if (_command != null && _itemRow == 0)
                    {
                        int named = -1;
                        for (int i = 0; i < list.Count && named < 0; i++)
                            if (!list.Cells[i].Blank && !list.Cells[i].Locked && Text(ui).Kernel(list.Cells[i].Id) == _command) named = i;
                        if (named < 0 && _subRow < 0 && HasSubLists(list))
                        {
                            // the name may be a cell of a top command's list (Steal in Skill): each list looked in
                            _subRow = FirstSubList(list, 0);
                        }
                        if (named < 0 && _subRow >= 0 && _subRow != int.MaxValue) named = _subRow;
                        if (named < 0)
                        {
                            // another character's turn: Attack its first target and wait for the next turn
                            if (++_turnsPassed > 4) return (false, $"no usable top command reads \"{_command}\" in {_turnsPassed - 1} turn(s)");
                            if (list.Cursor != 0) { host.TapUpdates(CommandList.Up, 2); _nextTap = now + 0.3; _turnsPassed--; return null; }
                            Tap(host, now); _itemStep = 5; _passConfirmed = false; _statusAt = now; return null;
                        }
                        _itemRow = named;
                    }
                    if (list.Cursor != _itemRow) { host.TapUpdates(list.Cursor < _itemRow ? CommandList.Down : CommandList.Up, 2); _nextTap = now + 0.3; return null; }
                    Tap(host, now); _itemStep = 1; _statusAt = now; return null;
                case 1: // a list opened: the item list, or back and the next row
                    if (s.Menus.BattleTarget.Open && _command != null) { _itemStep = 2; _statusAt = now; return null; }
                    if (_command != null)
                    {
                        if (!list.Open || list.Depth < 1 || now - _statusAt < 0.8) return null;
                        int cell = -1;
                        for (int i = 0; i < list.Count && cell < 0; i++)
                            if (!list.Cells[i].Blank && !list.Cells[i].Locked && Text(ui).Kernel(list.Cells[i].Id) == _command) cell = i;
                        if (cell < 0)
                        {
                            var seen = new System.Text.StringBuilder();
                            for (int i = 0; i < list.Count && i < 12; i++) if (!list.Cells[i].Blank) seen.Append(Text(ui).Kernel(list.Cells[i].Id)).Append(list.Cells[i].Locked ? " (greyed)" : "").Append(", ");
                            Debug.Log($"ffx battle-ui: \"{_command}\" not in list {_subRow} (window 0x{s.Menus.BattleWindow:x}, {list.Count} cell(s)): {seen}");
                            // not in this list: back, and the next top command with a list
                            host.TapUpdates(CancelKey, 2); _nextTap = now + 0.6; _itemStep = 6; _statusAt = now; return null;
                        }
                        if (list.Cursor != cell) { host.TapUpdates(CommandList.Step(list.Cursor, cell, list.Columns, list.Count), 2); _nextTap = now + 0.3; return null; }
                        Tap(host, now); _itemStep = 2; _statusAt = now; return null;
                    }
                    if (s.Menus.BattleTarget.Open) { host.TapUpdates(CancelKey, 2); _nextTap = now + 0.6; _itemStep = 4; return null; }
                    if (!list.Open || list.Depth < 1 || now - _statusAt < 0.8) return null;
                    if (list.ValuePart != 2) { host.TapUpdates(CancelKey, 2); _nextTap = now + 0.6; _itemStep = 4; return null; }
                    int first = -1;
                    for (int i = 0; i < list.Count && first < 0; i++) if (!list.Cells[i].Blank && !list.Cells[i].Locked) first = i;
                    if (first < 0) return (false, "the item list has nothing to use");
                    if (list.Cursor != first) { host.TapUpdates(CommandList.Step(list.Cursor, first, list.Columns, list.Count), 2); _nextTap = now + 0.3; return null; }
                    _itemId = list.Cells[first].Id; _itemCount = list.Cells[first].HasValue ? (int)list.Cells[first].Value : -1;
                    Tap(host, now); _itemStep = 2; _statusAt = now; return null;
                case 2: // the target: Confirm (with --battle-ui-click-target: a click on its mark, as a player's mouse)
                    if (!s.Menus.BattleTarget.Open || now - _statusAt < 0.6) return null;
                    if (_clickTarget)
                    {
                        var marks = ui.Battle.MarkBounds;
                        if (marks.Count == 0) return now - _statusAt > 4 ? (false, $"{used}: no target mark to click") : null;
                        int aimed = 0;
                        for (uint mask = s.Menus.BattleTarget.Mask; mask != 0; mask &= mask - 1) aimed++;
                        _clickWhole = aimed > 1;
                        _clickConfirms = BattleMenuView.SideConfirms;
                        _walk!.Click(ui.Battle, marks[marks.Count - 1].center);
                        _clickLine = $"clicked the mark of {marks.Count} over {(aimed > 1 ? ui.Battle.Target : "one battler")}";
                        _itemStep = 3; _actionSeen = false; _statusAt = now; _nextTap = now + 1e9; return null;
                    }
                    Tap(host, now); _itemStep = 3; _actionSeen = false; _statusAt = now; return null;
                case 5: // passing a turn: Confirm Attack's target, then back to step 0 at the next character's top commands
                    if (s.Menus.BattleTarget.Open) { if (!_passConfirmed && now - _statusAt > 0.6) { Tap(host, now); _passConfirmed = true; _statusAt = now; } return null; }
                    if (_passConfirmed && list.Open && list.Depth == 0 && now - _statusAt > 1.0) { _itemStep = 0; _itemRow = 0; _subRow = -1; _statusAt = now; }
                    return null;
                case 6: // back at the top from a list without the named cell: the next top command
                    if (!list.Open || list.Depth != 0 || s.Menus.BattleTarget.Open) return null;
                    _subRow = FirstSubList(list, _subRow + 1);
                    _itemRow = 0; _itemStep = 0; _statusAt = now;
                    if (_subRow < 0) _subRow = int.MaxValue; // looked everywhere: this character lacks it
                    return null;
                case 4: // back at the top: the next row
                    if (!list.Open || list.Depth != 0 || s.Menus.BattleTarget.Open) return null;
                    if (_command != null) return (false, $"\"{_command}\" opened a list, not a target");
                    if (++_itemRow >= Math.Min(list.Count, 10)) return (false, "no top command opened a list that counts items");
                    _itemStep = 0; _statusAt = now; return null;
                default:
                    return null;
            }
        }

        /// <summary>
        /// battle-ui-3: each party row's Overdrive gauge drawn as the battle actor's own (<c>+0x5bc</c> of <c>+0x5bd</c>),
        /// glowing exactly when full, and the left page's tab shown exactly when the game would open it for the one
        /// choosing (<c>MsCheckLeftWindow</c>).
        /// </summary>
        private static bool CheckOverdrive(Ui ui, BattleHudView hud, BattleData data, out string why)
        {
            var parts = new System.Text.StringBuilder();
            int rows = 0;
            foreach (var (actor, fill, glows) in hud.Overdrives())
            {
                var b = data.View.Find(actor);
                if (b == null) { why = $"party row {actor} has no battle actor"; return false; }
                float want = b.LimitMax <= 0 ? 0 : Math.Min(1f, (float)b.Limit / b.LimitMax);
                if (Math.Abs(fill - want) > 0.001f || glows != b.LimitFull)
                {
                    why = $"actor {actor}'s Overdrive gauge drawn at {fill:0.###} (glow {glows}), the game's {b.Limit}/{b.LimitMax}";
                    return false;
                }
                parts.Append(rows++ == 0 ? "" : ", ").Append($"actor {actor} {b.Limit}/{b.LimitMax}{(glows ? " glowing" : "")}{(b.Left != 0 ? $" left {b.Left}" : "")}");
            }
            var chooser = data.View.Find(GameHost.Instance?.View.Current?.Menus.BattleCharacter ?? -1);
            // bits 0 and 1 (MsCheckLeftWindow); bit 2 is the right page (lane B28)
            int left = (chooser?.Left ?? 0) & 3;
            bool tab = ui.Battle.Specials.Length > 0;
            if (tab != (left != 0)) { why = $"the left page's tab is {(tab ? "shown" : "hidden")} with MsCheckLeftWindow {left}"; return false; }
            why = $"Overdrive gauges: {(rows == 0 ? "none" : parts.ToString())}; left tab \"{ui.Battle.Specials}\"";
            return true;
        }

        private void Move(GameHost host, int scan, double now)
        {
            Press(host, scan, now);
            _hoverStep = 1; _hoverAt = now; _hoverAnimating = -1;
        }

        private void Press(GameHost host, int scan, double now)
        {
            host.TapUpdates(scan, 2);
            _nextTap = now + 0.58;
        }

        /// <summary>
        /// The command under the cursor: the bar's rows against the rows of the game's own CTB window (the same
        /// actors in the same places; the game keeps a row's ticks from when it last rearranged, so those may lag).
        /// </summary>
        private bool Look(Snapshot s, BattleHudView hud, BattleData data)
        {
            var m = s.Menus;
            var v = data.View;
            var model = hud.Bar.Model;
            var text = data.Text!;
            int at = 2 * m.BattleCursor, id = at + 1 < m.BattleIds.Length ? m.BattleIds[at] | m.BattleIds[at + 1] << 8 : 0xffff;
            string name = text.Kernel(id);
            if (v.WindowCount == 0) { Finish(false, "the native library gave no rows of the game's own CTB window"); return false; }
            _hoverLine.Clear();
            var game = new System.Text.StringBuilder();
            int compared = 0, ticksOff = 0, differs = -1;
            for (int k = 0; k < model.Count; k++)
            {
                var row = model.Rows[k];
                _hoverLine.Append(k == 0 ? "" : ", ").Append(data.Name(s, text, row.Actor)).Append(' ').Append(row.Ticks);
                if (row.Landing) _hoverLine.Append('*');
            }
            for (int k = 0; k < v.WindowCount && v.Window[k].Actor != BattleView.NoActor; k++)
            {
                game.Append(k == 0 ? "" : ", ").Append(data.Name(s, text, v.Window[k].Actor)).Append(' ').Append(v.Window[k].Ticks);
                if (k >= model.Count) continue;
                compared++;
                if (model.Rows[k].Actor != v.Window[k].Actor && !v.HasPreview) { if (differs < 0) differs = k; continue; }
                if (model.Rows[k].Actor != v.Window[k].Actor)
                {
                    Finish(false, $"hovering {name}: row {k} of the bar is {data.Name(s, text, model.Rows[k].Actor)}, the game's window has "
                        + $"{data.Name(s, text, v.Window[k].Actor)} there (bar: {_hoverLine}; game: {game})");
                    return false;
                }
                if (model.Rows[k].Ticks != v.Window[k].Ticks) ticksOff++;
            }
            if (compared < 3) { Finish(false, $"hovering {name}: the game's window lists {compared} row(s) (game: {game})"); return false; }
            string order = _hoverLine.ToString();
            bool changed = order != _hoverOrder;
            if (changed) _hoverOrders++;
            _hoverOrder = order;
            var slug = new System.Text.StringBuilder();
            foreach (char c in name) if (char.IsLetterOrDigit(c)) slug.Append(char.ToLowerInvariant(c));
            string preview = v.HasPreview ? $"the game previews it at rank {v.PreviewRank}" : "no preview (a sub-menu)";
            Debug.Log($"ffx battle-ui: hover {_hoverShots}: {name} (0x{id:x}, level {m.BattleDepth}), {preview}; "
                + $"{(changed ? "the order changed" : "the same order as before")}; bar: {order} (* where the chooser lands); "
                + $"the game's own window: {game}; "
                + (differs >= 0 ? $"the game's window was not rearranged for this row (it differs from row {differs}; not compared without a preview)"
                    : $"the first {compared} rows name the same battlers, ticks differ in {ticksOff}"));
            if (differs < 0) _hoverCompared++;
            if (changed) _hoverSummary.Append(_hoverSummary.Length == 0 ? "" : "; ").Append(name).Append(v.HasPreview ? " rank " + v.PreviewRank : "");
            Shot($"hover-{_hoverShots:00}-{slug}");
            _hoverShots++;
            return true;
        }

        /// <summary>
        /// A made-up results state with the exchange open: the party's own weapons as the gear held (worn), unworn
        /// pieces and a free slot between them, two pieces won, and <paramref name="apLeft"/> AP still to count.
        /// </summary>
        private static void Stage(Snapshot s, BattleEndView view, BattleData data, uint apLeft, int members = 0)
        {
            var e = view.Staged ?? new BattleEnd();
            var v = view.StagedView ?? new BattleView();
            e.Open = true; e.State = 0x20; e.GearFull = true; e.GilWon = 1250; e.GilLeft = 0; e.GilStep = 25;
            e.Side = 0; e.Cursor = 1; e.CursorWon = 0; e.Picked = false;
            e.Ap = new byte[4 * BattleView.MaxCharacters];
            e.Rows.Clear(); e.Items.Clear(); e.GearSpoils.Clear();
            v.CharacterCount = BattleView.MaxCharacters; v.GearCount = 0; v.GearKana = false;
            Array.Copy(data.View.Growth, v.Growth, v.Growth.Length);
            foreach (var m in s.Save.Members)
            {
                if (!m.Joined || !m.WeaponGear.Used || m.Index >= 8) continue;
                if (e.Rows.Count < 4)
                {
                    e.Rows.Add(new BattleEndRow { Character = m.Index, Kind = 2, InParty = e.Rows.Count < 3 });
                    BitConverter.GetBytes(apLeft).CopyTo(e.Ap, 4 * m.Index);
                }
                // its weapon, worn; the same kind again unworn; two of them won
                for (int copy = 0; copy < 5 && v.GearCount < 24; copy++)
                    v.Gear[v.GearCount++] = new GearInfo
                    {
                        Id = 0x5000 + v.GearCount, NameRecord = m.WeaponGear.NameId, Character = m.WeaponGear.Character,
                        InUse = copy != 3, WornBy = copy == 0 ? m.Index : 0xff,
                    };
                if (e.GearSpoils.Count < 2)
                    e.GearSpoils.Add(new GearSpoil { Id = (ushort)(0xb000 + e.GearSpoils.Count), Used = true, NameId = m.WeaponGear.NameId, Character = m.WeaponGear.Character });
            }
            // characters who have not joined yet fill the rows up to the number asked for
            for (short c = 0; c < 7 && e.Rows.Count < members; c++)
            {
                bool there = false;
                foreach (var row in e.Rows) there |= row.Character == c;
                if (there) continue;
                e.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = e.Rows.Count < 3 });
                BitConverter.GetBytes(apLeft).CopyTo(e.Ap, 4 * c);
            }
            e.GearList = v.GearCount; e.Top = Math.Max(0, Math.Min(3, v.GearCount - 6));
            e.Items.Add(new ItemStack { Slot = 0, Id = 0x2000, Count = 2 });
            e.Items.Add(new ItemStack { Slot = 1, Id = 0x2049, Count = 1 });
            view.Staged = e; view.StagedView = v;
        }

        private static UiText Text(Ui ui) => BattleData.Shared.Text!;

        private bool CheckBar(Snapshot s, Ui ui, BattleHudView hud, BattleData data, out string why)
        {
            why = "";
            var v = data.View;
            var model = hud.Bar.Model;
            if (!data.Available) { why = "the native library gave no battle view"; return false; }
            var text = Text(ui);
            var line = new System.Text.StringBuilder();
            int previous = -1;
            for (int k = 0; k < model.Count; k++)
            {
                var row = model.Rows[k];
                if (row.Ticks < previous) { why = $"row {k} comes sooner ({row.Ticks}) than the row before it ({previous})"; return false; }
                previous = row.Ticks;
                line.Append(k == 0 ? "" : ", ").Append(data.Name(s, text, row.Actor)).Append(' ').Append(row.Ticks);
                if (row.Landing) line.Append(" (lands)");
            }
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var b = v.Battlers[i];
                string name = data.Name(s, text, b.Index);
                if (b.Monster && (name.Length == 0 || name == "?" || name.StartsWith("m", StringComparison.Ordinal) && name.Length == 4 && char.IsDigit(name[1])))
                { why = $"fiend {b.Index} has no name ('{name}')"; return false; }
                if (data.Letter(b.Index).Length > 0) _sawLetters = true;
                Debug.Log($"ffx battle-ui: battler {b.Index}: {name} (ticks per rank {b.Tick}{(b.Haste ? ", haste" : "")}{(b.Slow ? ", slow" : "")}); {BattlePortraits.Where(s, b)}");
            }
            if (model.Count < 3) { why = $"the bar has {model.Count} row(s)"; return false; }
            _rowsSeen = model.Count; _portraitsSeen = hud.Portraits.ReadyCount;
            if (_portraitsSeen == 0) { why = "no avatar was drawn"; return false; }
            Debug.Log($"ffx battle-ui: order {line}; avatars {_portraitsSeen} drawn, {hud.Portraits.Pending} pending; texture {hud.Portraits.Width}x{hud.Portraits.Height}");
            Debug.Log($"ffx battle-ui: avatars: {hud.Portraits.Describe()}");
            Debug.Log($"ffx battle-ui: acting {v.ActingActor}, preview {v.HasPreview} by {v.PreviewActor}, command window for {s.Menus.BattleCharacter}");
            return true;
        }

        private static string Describe(ResultsModel r)
        {
            var line = new System.Text.StringBuilder();
            line.Append("gil ").Append(r.GilCounted).Append('/').Append(r.GilWon).Append(", overkills ").Append(r.Overkills);
            for (int i = 0; i < r.Count; i++)
            {
                var m = r.Members[i];
                line.Append("; character ").Append(m.Character).Append(" +").Append(m.Earned).Append(" AP (").Append(m.Counted)
                    .Append(" counted), S.Lv ").Append(m.Levels).Append(" (+").Append(m.LevelsGained).Append(')');
            }
            return line.ToString();
        }

        // ---- the cost of the bar: frames with it against frames without it, in turns ----

        private void StartCost()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            _gpuRecorder = Recorder(ProfilerCategory.Render, "GPU Frame Time");
            _mainRecorder = Recorder(ProfilerCategory.Internal, "Main Thread");
            _allocKnown = AllocCounter.Available;
            _allocLast = AllocCounter.TotalBytes();
            _segment = -1;
            Debug.Log($"ffx battle-ui: cost on {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), {Screen.width}x{Screen.height}");
        }

        private static ProfilerRecorder Recorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private void Cost(BattleHudView hud, double now)
        {
            if (_segment < 0 || now - _segmentAt >= Segment)
            {
                if (_segment >= 0 && _n > 0)
                {
                    int on = _segment % 2 == 0 ? 1 : 0;
                    _gpu[on] += _gpuSum / _n; _main[on] += _mainSum / _n; _frameMs[on] += _frameSum / _n;
                    _alloc[on] += _allocKnown ? (double)_allocSum / _n : 0;
                    _segments[on]++;
                    if (on == 1) { _own += (double)_ownTicks / Stopwatch.Frequency * 1000 / _n; _ownBytes += (double)_ownAlloc / _n; }
                    Debug.Log($"ffx battle-ui: cost segment {_segment} (bar {(on == 1 ? "on" : "off")}): {_n} frames, GPU {_gpuSum / _n:F3} ms, main thread {_mainSum / _n:F3} ms"
                        + (on == 1 ? $", the bar's own code {(double)_ownTicks / Stopwatch.Frequency * 1000 / _n:F4} ms and "
                            + (_allocKnown ? $"{(double)_ownAlloc / _n:F1} B a frame" : AllocCounter.NotMeasurable)
                            + $" (rows {Ms(BattleHudView.RenderTicks, _n)}, motion {Ms(BattleHudView.TickTicks, _n)}, avatars {Ms(BattlePortraits.Ticks, _n)} of which the draw hand-over {Ms(BattlePortraits.ExecuteTicks, _n)};"
                            + $" {(hud.Portraits.Drawn - _drawnAt) / (double)_n:F2} avatar(s) drawn a frame for {hud.Bar.Rows} rows, texture {hud.Portraits.Width}x{hud.Portraits.Height})" : ""));
                }
                _segment++;
                if (_segment == Segments)
                {
                    hud.BarEnabled = true; BattleHudView.Measure = BattlePortraits.Measure = false;
                    int a = Math.Max(1, _segments[1]), b = Math.Max(1, _segments[0]);
                    Debug.Log($"ffx battle-ui: COST per frame at 60 fps, {Screen.width}x{Screen.height}: GPU {_gpu[1] / a - _gpu[0] / b:F3} ms (frame {_gpu[1] / a:F3} with, {_gpu[0] / b:F3} without); "
                        + $"main thread {_main[1] / a - _main[0] / b:F3} ms (frame {_main[1] / a:F3} with, {_main[0] / b:F3} without); "
                        + $"the bar's own code {_own / a:F4} ms, " + (_allocKnown ? $"{_ownBytes / a:F1} B allocated" : AllocCounter.NotMeasurable) + "; "
                        + (_allocKnown
                            ? $"frame allocations {_alloc[1] / a:F0} B with, {_alloc[0] / b:F0} B without"
                            : AllocCounter.NotMeasurable));
                    Application.targetFrameRate = -1;
                    // --battle-ui-stop-after-cost: the cost is the whole proof (a long battle need not be fought out, and
                    // a run that ends on its timeout reads as a hang)
                    if (GameSettings.Flag("battle-ui-stop-after-cost"))
                    {
                        Finish(_segments[1] > 0 && _segments[0] > 0, $"battle UI cost measured over {_segments[1]} segment(s) with the bar and {_segments[0]} without; stopped after the cost");
                        return;
                    }
                    _phase = 11; _entered = now;
                    return;
                }
                hud.BarEnabled = _segment % 2 == 0;
                BattleHudView.Measure = BattlePortraits.Measure = hud.BarEnabled;
                Zero(hud);
                _segmentAt = now; _n = -30; _gpuSum = _mainSum = _frameSum = 0; _allocSum = 0; _allocLast = AllocCounter.TotalBytes();
                return;
            }
            // the first half second of a segment settles
            if (++_n <= 0)
            {
                if (_n == 0) { Zero(hud); _gpuSum = _mainSum = _frameSum = 0; _allocSum = 0; _allocLast = AllocCounter.TotalBytes(); }
                return;
            }
            double gpu = _gpuRecorder.Valid && _gpuRecorder.LastValue > 0 ? _gpuRecorder.LastValue * 1e-6 : 0;
            _gpuSum += gpu;
            if (_mainRecorder.Valid) _mainSum += _mainRecorder.LastValue * 1e-6;
            if (_allocKnown)
            {
                long allocNow = AllocCounter.TotalBytes();
                if (allocNow >= _allocLast) _allocSum += allocNow - _allocLast;
                else _allocKnown = false;
                _allocLast = allocNow;
            }
            _frameSum += Time.unscaledDeltaTime * 1000;
            _ownTicks = BattleHudView.MeasuredTicks + BattlePortraits.Ticks; _ownAlloc = BattleHudView.MeasuredBytes + BattlePortraits.Bytes;
        }

        // ---- the acting battler's avatar over consecutive frames, as a contact sheet ----

        private const int SheetColumns = 12, SheetRows = 4;
        private Texture2D? _sheet;
        private bool _sheetDone;
        private int _sheetFrame, _sheetRate, _sheetSync, _sheetActor = -1, _sheetSide, _sheetAll, _sheetAvatars;
        private double _sheetDrawn, _sheetMs;
        private readonly System.Text.StringBuilder _sheetLog = new();

        private void Sequence(BattleHudView hud, BattleView v)
        {
            var portraits = hud.Portraits;
            if (portraits.Texture == null) return;
            int cell = portraits.CellOf(_sheet == null ? v.ActingActor : _sheetActor);
            if (_sheet == null)
            {
                if (cell < 0 || !portraits.Ready(cell)) return;
                _sheetActor = v.ActingActor; _sheetSide = portraits.Size(cell);
                _sheet = new Texture2D(SheetColumns * _sheetSide, SheetRows * _sheetSide, TextureFormat.RGBAFloat, false, true);
                // a steady 60 frames a second: each cell of the sheet is one frame, 1/60 s after the last
                _sheetRate = Application.targetFrameRate; _sheetSync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60;
                _sheetDrawn = portraits.DrawnAt(cell);
                return;
            }
            // its turn is over (the avatar is small again, or gone): the sheet ends here
            if (cell >= 0 && portraits.Size(cell) == _sheetSide)
            {
                var px = portraits.Slot(cell);
                var active = RenderTexture.active;
                RenderTexture.active = portraits.Texture;
                _sheet.ReadPixels(new Rect(px.x, px.y, _sheetSide, _sheetSide), _sheetFrame % SheetColumns * _sheetSide,
                    (SheetRows - 1 - _sheetFrame / SheetColumns) * _sheetSide, false);
                RenderTexture.active = active;
                double drawn = portraits.DrawnAt(cell);
                _sheetLog.Append(drawn != _sheetDrawn ? '1' : '0');
                _sheetDrawn = drawn;
                _sheetMs += Time.unscaledDeltaTime * 1000;
                if (portraits.InUseCount > 0 && portraits.DrawnLast == portraits.InUseCount) _sheetAll++;
                _sheetAvatars += portraits.DrawnLast;
                if (++_sheetFrame < SheetColumns * SheetRows) return;
            }
            _sheetDone = true;
            Application.targetFrameRate = _sheetRate; QualitySettings.vSyncCount = _sheetSync;
            if (_sheetFrame == 0) { Destroy(_sheet); return; }
            var pixels = _sheet.GetPixels();
            for (int i = 0; i < pixels.Length; i++) { pixels[i] = pixels[i].gamma; pixels[i].a = 1; }
            _sheet.SetPixels(pixels);
            Directory.CreateDirectory(_shotDir!);
            string file = Path.Combine(_shotDir!, "acting-sequence.png");
            File.WriteAllBytes(file, _sheet.EncodeToPNG());
            Destroy(_sheet);
            int redrawn = 0;
            for (int i = 0; i < _sheetLog.Length; i++) if (_sheetLog[i] == '1') redrawn++;
            Debug.Log($"ffx battle-ui: the acting avatar ({_sheetSide} px) over {_sheetFrame} frames of {_sheetMs / _sheetFrame:F1} ms: redrawn in {redrawn} ({_sheetLog}); "
                + $"{redrawn / (_sheetMs / 1000):F1} pictures a second; every avatar in use redrawn in {_sheetAll} of {_sheetFrame} frames "
                + $"({_sheetAvatars / (double)_sheetFrame:F1} a frame); sheet {file} ({SheetColumns} frames a row, in reading order)");
            if (redrawn < _sheetFrame) Finish(false, $"the acting avatar was redrawn in {redrawn} of {_sheetFrame} frames");
        }

        private long _drawnAt;
        private void Zero(BattleHudView hud)
        {
            BattleHudView.MeasuredTicks = BattleHudView.MeasuredBytes = 0;
            BattleHudView.RenderTicks = BattleHudView.TickTicks = 0;
            BattlePortraits.Ticks = BattlePortraits.Bytes = BattlePortraits.ExecuteTicks = 0;
            _drawnAt = hud.Portraits.Drawn;
        }
        private static string Ms(long ticks, int frames) => ((double)ticks / Stopwatch.Frequency * 1000 / frames).ToString("F4");

        // ---- helpers ----

        /// <summary>
        /// Lane B94 (<c>--battle-ui-low-hp</c>): attacks party members with Attack until one sits below 50% HP (orange)
        /// and, when three are fighting, another sits at or below 25% (red-orange) while the first stays healthy.
        /// Verifies every shown party row's live USS classes against <see cref="BattleHudView.ClassifyHp"/> and saves
        /// a picture of the battle panel in the active look.
        /// </summary>
        private void TickLowHp(Snapshot s, Ui ui, BattleHudView hud, BattleData data, GameHost host, double now)
        {
            if (_lowHpCaptured)
            {
                if (_frame > _shotFrame + 2) Finish(true, _lowHpSummary);
                return;
            }
            if (!s.World.Battle || s.Menus.BattleEnd.Open)
            { Finish(false, "battle ended before party HP dropped below half"); return; }

            var party = new System.Collections.Generic.List<Battler>();
            int hpSum = 0;
            foreach (var b in s.Battlers)
            {
                if (!b.Exists || b.Index >= BattleHudView.FirstMonster) continue;
                party.Add(b);
                hpSum += b.Hp;
            }
            string sig = $"{hpSum}:{s.Menus.BattleWindow}:{s.Menus.BattleDepth}:{s.Menus.BattleTarget.Open}:{data.View.ActingActor}:{s.Messages.Count}";
            if (sig != _lowHpSig) { _lowHpSig = sig; _lowHpProgressAt = now; }
            if (now - _lowHpProgressAt > 12)
            { Finish(false, $"low-hp check stuck for 12s ({sig}, hits {_lowHpHits}, victim {_lowHpVictim})"); return; }

            if (s.Messages.Count > 0)
            {
                if (now >= _nextTap) Tap(host, now);
                return;
            }

            if (s.Menus.BattleTarget.Open && ui.Battle.TargetOpen)
            {
                if (_lowHpTargetAt < 0) { _lowHpTargetAt = now; return; }
                if (_lowHpVictim >= 0 && now - _lowHpTargetAt > 0.25 && now - _lowHpAimedAt > 1.5)
                {
                    _lowHpAimedAt = now;
                    _lowHpHits++;
                    Debug.Log($"ffx battle-ui: low-hp hit #{_lowHpHits} aiming at party actor {_lowHpVictim}");
                    BattleData.Shared.PickTarget?.Invoke(_lowHpVictim, true);
                }
                return;
            }
            _lowHpTargetAt = -1;
            _lowHpAimedAt = 0;

            if (s.Menus.BattleWindow == 0 || s.Menus.BattleDepth != 0 || data.View.ActingActor != BattleView.NoActor)
            {
                _lowHpSettledAt = -1;
                return;
            }

            int lowCount = 0, critCount = 0, koCount = 0;
            foreach (var b in party)
            {
                var st = BattleHudView.ClassifyHp(b.Hp, b.MaxHp, b.Dead);
                if (st == BattleHudView.HpState.Low) lowCount++;
                else if (st == BattleHudView.HpState.Critical) critCount++;
                else if (st == BattleHudView.HpState.Ko) koCount++;
            }

            string look = Looks.LiveLook.Classic ? "classic" : "remastered";
            bool wantMore = party.Count >= 3 && (lowCount == 0 || (critCount == 0 && koCount == 0)) && _lowHpHits < 8;
            bool haveAnyBelowHalf = lowCount > 0 || critCount > 0;
            if (lowCount > 0 && !_lowHpShotMid && wantMore && (hud.Portraits.Pending == 0 || now - _entered > 15))
            {
                if (_lowHpSettledAt < 0) { _lowHpSettledAt = now; return; }
                if (now - _lowHpSettledAt > 0.35)
                {
                    _lowHpShotMid = true;
                    Shot("hp-low-" + look);
                }
                return;
            }

            if (haveAnyBelowHalf && (!wantMore || (lowCount > 0 && (critCount > 0 || koCount > 0))))
            {
                if (hud.Portraits.Pending > 0 && now - _entered < 15) return;
                if (_lowHpSettledAt < 0) { _lowHpSettledAt = now; return; }
                if (now - _lowHpSettledAt < 0.35 || _frame <= _shotFrame + 1) return;

                var byActor = new System.Collections.Generic.Dictionary<int, Battler>();
                foreach (var b in party) byActor[b.Index] = b;
                var parts = new System.Collections.Generic.List<string>();
                foreach (var row in hud.HpStates())
                {
                    if (!byActor.TryGetValue(row.Actor, out var b)) continue;
                    var expect = BattleHudView.ClassifyHp(b.Hp, b.MaxHp, b.Dead);
                    bool ok = row.State == expect
                        && row.LowClass == (expect == BattleHudView.HpState.Low)
                        && row.CriticalClass == (expect == BattleHudView.HpState.Critical)
                        && row.KoClass == (expect == BattleHudView.HpState.Ko);
                    string line = $"{data.Name(s, Text(ui), b.Index)} {b.Hp}/{b.MaxHp} ({expect} low={row.LowClass} crit={row.CriticalClass} ko={row.KoClass})";
                    parts.Add(line);
                    if (!ok) { Finish(false, $"HP class mismatch on {line}"); return; }
                }
                _lowHpSummary = $"hp-orange ({look}, {_lowHpHits} hit(s)): " + string.Join("; ", parts);
                Debug.Log("ffx battle-ui: " + _lowHpSummary);
                Shot("hp-orange-" + look);
                _lowHpCaptured = true;
                return;
            }

            if (_frame <= _shotFrame + 1) return;

            if (_lowHpHits >= 12)
            { Finish(false, $"no party member dropped below 50% after {_lowHpHits} hit(s)"); return; }

            // Pick a target party member: keep party[0] untouched when 3+ members are present so healthy HP shows beside low/critical.
            int start = party.Count >= 3 ? 1 : 0;
            int victim = -1;
            if (lowCount == 0)
            {
                for (int i = start; i < party.Count; i++)
                    if (!party[i].Dead && BattleHudView.ClassifyHp(party[i].Hp, party[i].MaxHp, false) == BattleHudView.HpState.Normal)
                    { victim = party[i].Index; break; }
            }
            if (victim < 0)
            {
                // Push a second member (not the one already sitting in Low) down to <= 25% (Critical).
                for (int i = party.Count - 1; i >= start; i--)
                    if (!party[i].Dead && (lowCount == 0 || BattleHudView.ClassifyHp(party[i].Hp, party[i].MaxHp, false) != BattleHudView.HpState.Low))
                    { victim = party[i].Index; break; }
            }
            if (victim < 0)
            {
                for (int i = 0; i < party.Count; i++)
                    if (!party[i].Dead) { victim = party[i].Index; break; }
            }
            _lowHpVictim = victim;
            if (now >= _nextTap)
            {
                if (ui.Battle.Commands.Cursor > 0) { host.TapUpdates(UpKey, 2); _nextTap = now + 0.4; }
                else Tap(host, now);
            }
        }

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.World.PlayerControl && !s.World.Battle && WorldReady(s);
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.4;
        }

        private static bool WorldReady(Snapshot s) => StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.Posed.Models > 0;

        /// <summary>Lane B402: one step toward Escape on the acting character's right page (as the results-flash check's flee).</summary>
        private void FleeStep(Snapshot s, BattleData data, GameHost host, double now)
        {
            const int RightKey = 0xcd, Confirm = 0x1c;
            var m = s.Menus;
            var list = data.View.List;
            if (unchecked(s.Update - _fleeTapAt) < 6) return;
            int press = 0;
            if (m.BattleTarget.Open) press = Confirm;
            else if (m.BattleWindow != 0 && data.View.ActingActor == BattleView.NoActor)
            {
                bool onRight = list.Open && BattleMenuView.TabFor(m.BattleDepth, list.Page) == BattleMenuView.PageTab.Right;
                if (!onRight) press = RightKey;
                else if (list.Count > 0)
                {
                    int want = -1;
                    for (int i = 0; i < list.Count && want < 0; i++)
                        if (!list.Cells[i].Blank && !list.Cells[i].Locked
                            && (data.Text?.Kernel(list.Cells[i].Id) ?? "").IndexOf("Escape", StringComparison.OrdinalIgnoreCase) >= 0) want = i;
                    if (want < 0) want = Math.Min(2, list.Count - 1);
                    int step = CommandList.Step(list.Cursor, want, list.Columns, list.Count);
                    press = step != 0 ? step : Confirm;
                }
                else press = RightKey;
            }
            if (press == 0) return;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{list.Open}/{list.Window}/{list.Cursor}";
            bool settled = seen == _fleeMenuSeen;
            _fleeMenuSeen = seen;
            _nextTap = now + 0.3;
            if (press == Confirm && !settled) return;
            if (press == Confirm || !settled)
                Debug.Log($"ffx battle-ui: flee {(press == Confirm ? "Confirm" : press == RightKey ? "Right" : "step " + press)} at {seen}"
                    + $" (target {m.BattleTarget.Open}, row {(list.Open && list.Cursor < list.Count ? data.Text?.Kernel(list.Cells[list.Cursor].Id) : "-")})");
            host.TapUpdates(press, 1);
            _fleeTapAt = s.Update;
        }

        private void Tap(GameHost host, double now)
        {
            host.TapUpdates(0x1c, 3);
            _taps++;
            _nextTap = now + 0.58;
        }

        private void Next(double now) { _phase++; _entered = now; }

        /// <summary>
        /// One picture of this frame for the walk's clip, taken once it is drawn: the screen copied into a small
        /// render texture on the GPU, read back without stalling, and encoded on a worker thread, so taking pictures
        /// doesn't slow the frames it records. Each file is named by its frame and its time since the clip began, so
        /// the clip's real rate can be checked.
        /// </summary>
        private IEnumerator ClipFrame()
        {
            yield return new WaitForEndOfFrame();
            if (_clipTexture == null)
            {
                _clipTexture = new RenderTexture(ClipWidth, ClipHeight, 0, RenderTextureFormat.ARGB32);
                _clipStart = Time.realtimeSinceStartupAsDouble;
            }
            ScreenCapture.CaptureScreenshotIntoRenderTexture(_clipTexture);
            int frame = _clipFrames++;
            int ms = (int)((Time.realtimeSinceStartupAsDouble - _clipStart) * 1000);
            string dir = _clipDir!;
            _clipPending++;
            UnityEngine.Rendering.AsyncGPUReadback.Request(_clipTexture, 0, TextureFormat.RGBA32, result =>
            {
                if (result.hasError) { _clipPending--; return; }
                var pixels = result.GetData<byte>().ToArray();
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        var jpg = ImageConversion.EncodeArrayToJPG(pixels, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                            (uint)ClipWidth, (uint)ClipHeight, 0, 90);
                        File.WriteAllBytes(Path.Combine(dir, $"walk-{frame:00000}-{ms:000000}.jpg"), jpg);
                    }
                    finally { System.Threading.Interlocked.Decrement(ref _clipPending); }
                });
            });
        }

        private const int ClipWidth = 960, ClipHeight = 528;
        private RenderTexture? _clipTexture;
        private double _clipStart;
        private int _clipPending;

        private void Shot(string name)
        {
            if (_shotDir == null) return;
            Directory.CreateDirectory(_shotDir);
            string file = Path.Combine(_shotDir, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            _shots++; _shotFrame = _frame;
            Debug.Log($"ffx battle-ui: picture {file}");
        }

        private void Finish(bool pass, string why)
        {
            _finish = true;
            double took = Time.realtimeSinceStartupAsDouble - _started;
            Debug.Log($"ffx battle-ui: {_frame} frames in {took:F0} s ({_frame / Math.Max(1, took):F1} a second)");
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
