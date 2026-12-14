#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B48's Sensor and Scan check:
    /// <list type="bullet">
    /// <item><c>--selftest-sensor --devsave=10 --battle=6,0,0 --party=01000504ff020306 --language=en</c>: aims at a fiend without
    /// Sensor (asserts no HP and no Sensor help), then summons Valefor and aims again (asserts HP and help show).</item>
    /// <item><c>--selftest-sensor=none --devsave=7 --battle=6,0,0</c>: aims without Sensor and asserts nothing shows.</item>
    /// <item><c>--selftest-sensor=on [--battle=here|--battle=F,G,N] [--sensor-walk]</c>: waits for a battle (for
    /// <c>--loadpack</c> saves like save 51 Valefor vs Garuda, or a Sensor weapon battle), summons Valefor if needed,
    /// aims at the fiend, and asserts HP and help show.</item>
    /// <item><c>--selftest-sensor=scan --devsave=N --battle=F,G,N</c>: casts Scan on a fiend, verifies the Scan popup
    /// window, closes it, then verifies HP and help stay visible when aiming at the scanned fiend.</item>
    /// <item><c>--selftest-sensor=always-toggle --devsave=7 --battle=6,0,0</c>: aims without Sensor (asserts nothing
    /// shows), cancels aim, opens Settings › Game, toggles the Sensor row to Always on, resumes, and aims again
    /// (asserts HP and Sensor help show without a Sensor weapon).</item>
    /// </list>
    /// Pictures go to <c>--sensor-shots=DIR</c> (default <c>sensor-shots</c> under the data folder). Fails within
    /// about 5 s when stuck.
    /// Lane B319: wherever the checks read the HP they also read the overkill line: it must equal what the state
    /// formats, and its number must be the monster record's own <c>overkill</c> value, read from the game's files
    /// (the enemy editor's reader) and logged as <c>kernel=</c> beside it.
    /// </summary>
    internal sealed class SensorSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd, SwitchParty = 0x1e;
        private const double StallSeconds = 5.0;

        private enum Mode { Both, None, On, Scan, AlwaysToggle }
        private enum Phase { Start, AimOff, Summon, ToggleSetting, AimOn, AimOnSecond, FindScan, WaitScanPopup, CloseScan, AimScanned, Capturing, Done }

        private Mode _mode;
        private Phase _phase;
        private string _dir = "", _tag = "", _look = "remastered";
        private bool _walk, _cycle, _finish, _holdingUp, _passingTurn;
        private double _started, _readySince = -1, _updateAt, _stepAt, _nextTap, _aimSettledAt = -1;
        private uint _lastUpdate, _tapAt;
        private int _frame, _scannedActor = -1, _scanSubMenu, _firstTarget = -1;
        private float _firstBoxWidth;
        private string _lastStepKey = "", _menuSeen = "", _offSummary = "", _onSummary = "", _loggedMenu = "";
        private UnityEngine.Vector3 _lastWalkPos;
        private double _walkPosAt;
        // lane B319: the aimed fiend's overkill threshold as its monster record holds it (a worker reads the game files)
        private int _kernelMonster = -2;
        private int? _kernelValue;
        private string _kernelNote = "";
        private System.Threading.Tasks.Task? _kernelTask;
        private double _kernelAskedAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-sensor") && GameSettings.Arg("selftest-sensor") == null) return;
            new GameObject("Sensor check").AddComponent<SensorSelfTest>();
        }

        private void Awake()
        {
            string arg = (GameSettings.Arg("selftest-sensor") ?? "both").ToLowerInvariant();
            _mode = arg switch
            {
                "none" => Mode.None,
                "on" or "here" => Mode.On,
                "scan" => Mode.Scan,
                "always-toggle" => Mode.AlwaysToggle,
                _ => Mode.Both,
            };
            string dir = GameSettings.Arg("sensor-shots") ?? "sensor-shots";
            _dir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_dir);
            _tag = GameSettings.Arg("sensor-tag") ?? "";
            _look = Looks.LiveLook.Classic ? "classic" : "remastered";
            _walk = GameSettings.Flag("sensor-walk");
            _cycle = GameSettings.Flag("sensor-cycle");
            _started = _updateAt = _stepAt = Time.realtimeSinceStartupAsDouble;
        }

        private void OnDestroy()
        {
            ReleaseWalk();
        }

        private void ReleaseWalk()
        {
            if (!_holdingUp) return;
            _holdingUp = false;
            GameHost.Instance?.Game?.ScanInput(Up, false);
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 180))
            {
                Finish(false, $"timed out in phase {_phase}");
                return;
            }
            if (host.Game == null || host.View.Current is not { } s) return;
            _frame++;

            if (ui.Pause.Blocking)
            {
                _updateAt = now;
                _stepAt = now;
                return;
            }
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _updateAt = now; }
            else if (now - _updateAt > StallSeconds)
            {
                Finish(false, $"game update stopped at {s.Update} in phase {_phase}");
                return;
            }

            if (_phase == Phase.Capturing || _phase == Phase.Done) return;

            var data = BattleData.Shared;
            var view = data.View;
            var sensor = data.Sensor;

            // Track step progress so a stuck menu or walk fails within ~5 s.
            string stepKey = $"{_phase}|b={s.World.Battle}|m={s.World.Map}|ev={s.World.Event}|act={view.ActingActor}|w={s.Menus.BattleWindow}|d={s.Menus.BattleDepth}|c={s.Menus.BattleCursor}|t={s.Menus.BattleTarget.Open}:{s.Menus.BattleTarget.Character}|scan={sensor.ScanState}|msg={s.Messages.Count}";
            if (stepKey != _lastStepKey)
            {
                _lastStepKey = stepKey;
                _stepAt = now;
            }
            else if (_phase != Phase.Start)
            {
                // Allow longer while a battle intro cutscene, enemy turn, or attack/summon animation is actively
                // running (s.Update freeze still fails in 5 s); fail in ~5 s when an open menu stops progressing.
                bool animating = view.ActingActor != BattleView.NoActor
                    || (s.Menus.BattleWindow == 0 && !sensor.ScanOpen && s.Messages.Count == 0);
                double limit = animating ? 30.0 : StallSeconds + 1.0;
                if (now - _stepAt > limit)
                {
                    Finish(false, $"stuck in phase {_phase} ({stepKey}) for {now - _stepAt:F1}s");
                    return;
                }
            }

            switch (_phase)
            {
                case Phase.Start:
                    RunStart(host, s, now);
                    break;
                case Phase.AimOff:
                    RunAimCheck(host, ui, s, data, expectShown: false, now);
                    break;
                case Phase.Summon:
                    RunSummon(host, s, data, now);
                    break;
                case Phase.ToggleSetting:
                    RunToggleSetting(host, ui, s, now);
                    break;
                case Phase.AimOn:
                case Phase.AimOnSecond:
                    RunAimCheck(host, ui, s, data, expectShown: true, now);
                    break;
                case Phase.FindScan:
                    RunFindScan(host, s, data, now);
                    break;
                case Phase.WaitScanPopup:
                    RunWaitScanPopup(ui, s, data, now);
                    break;
                case Phase.CloseScan:
                    RunCloseScan(host, s, data, now);
                    break;
                case Phase.AimScanned:
                    RunAimCheck(host, ui, s, data, expectShown: true, now);
                    break;
            }
        }

        private void RunStart(GameHost host, Snapshot s, double now)
        {
            bool here = GameSettings.Arg("battle") == "here" || (GameSettings.Arg("loadpack") != null && GameSettings.Arg("battle") == null);
            if (s.World.Battle)
            {
                ReleaseWalk();
                if (_frame < 15) return;
                AdvanceAfterBattleStart(now);
                return;
            }
            if (here)
            {
                // For a --loadpack save that starts just before a scripted battle (e.g., save 51 before Garuda):
                // advance dialogue if any, and if --sensor-walk is set, walk forward until the battle starts.
                if (s.Messages.Count > 0)
                {
                    ReleaseWalk();
                    if (now >= _nextTap && unchecked(s.Update - _tapAt) >= 8)
                    {
                        host.TapUpdates(Confirm, 1);
                        _tapAt = s.Update;
                        _nextTap = now + 0.45;
                    }
                    return;
                }
                if (_walk && s.World.Map > 0 && !s.World.MapChange && s.World.PlayerControl && !s.Menus.EscMenu)
                {
                    UnityEngine.Vector3 pos = LeaderPos(s);
                    if (!_holdingUp)
                    {
                        _holdingUp = true;
                        _lastWalkPos = pos;
                        _walkPosAt = now;
                        host.Game!.ScanInput(Up, true);
                    }
                    else if ((pos - _lastWalkPos).sqrMagnitude > 1.0f)
                    {
                        _lastWalkPos = pos;
                        _walkPosAt = now;
                    }
                    else if (now - _walkPosAt > StallSeconds)
                    {
                        ReleaseWalk();
                        Finish(false, $"walk toward battle stuck at {pos} in map {s.World.Map}");
                    }
                }
                else
                {
                    ReleaseWalk();
                }
                return;
            }

            if (!FieldReady(s, now) || _frame < 30) return;
            string battleArg = GameSettings.Arg("battle") ?? (_mode == Mode.None ? "6,0,0" : "34,0,0");
            string[] parts = battleArg.Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
            {
                Finish(false, "use --battle=FIELD,GROUP,FORMATION");
                return;
            }
            if (GameSettings.Arg("party") is { Length: 16 } party)
            {
                var bytes = new byte[8];
                for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                if (!host.Game!.SetBattleParty(bytes)) { Finish(false, "--party not written"); return; }
            }
            if (!host.Game!.RequestBattle(field, group, formation))
            {
                Finish(false, "cannot queue battle: " + host.Game.LastError);
                return;
            }
            AdvanceAfterBattleStart(now);
        }

        private void AdvanceAfterBattleStart(double now)
        {
            _stepAt = now;
            _aimSettledAt = -1;
            _phase = _mode switch
            {
                Mode.Both or Mode.None or Mode.AlwaysToggle => Phase.AimOff,
                Mode.On => Phase.AimOn,
                Mode.Scan => Phase.FindScan,
                _ => Phase.AimOff,
            };
        }

        private void RunAimCheck(GameHost host, Ui ui, Snapshot s, BattleData data, bool expectShown, double now)
        {
            if (!s.World.Battle) return;
            // Confirm tutorial / dialogue windows inside scripted battles (e.g. Garuda tutorial).
            if (s.Messages.Count > 0)
            {
                Tap(host, s, Confirm, now, 0.45);
                return;
            }
            var m = s.Menus;
            var view = data.View;
            var sensor = data.Sensor;

            // In --selftest-sensor=on, if nobody has Sensor yet, advance/summon Valefor first.
            if (_mode == Mode.On && expectShown && !sensor.PartySensor && !sensor.TargetScanned
                && m.BattleWindow != 0 && m.BattleDepth == 0 && view.ActingActor == BattleView.NoActor)
            {
                _passingTurn = false;
                _phase = Phase.Summon;
                _stepAt = now;
                return;
            }

            if (!m.BattleTarget.Open || view.ActingActor != BattleView.NoActor)
            {
                _aimSettledAt = -1;
                if (m.BattleWindow != 0 && m.BattleIds.Length >= 2 && view.ActingActor == BattleView.NoActor)
                {
                    if (m.BattleDepth > 0) { Tap(host, s, Cancel, now, 0.5); return; }
                    // Pick Attack (row 0) to enter target selection on a fiend.
                    int row = Math.Max(0, RowIndex(m, data, "Attack"));
                    int key = m.BattleCursor == row ? Confirm : m.BattleCursor < row ? Down : Up;
                    TapSettled(host, s, m, key, now);
                }
                return;
            }

            // Target selection is open! Ensure we're aiming at a single fiend (side 1).
            int targetChr = m.BattleTarget.Character;
            if (m.BattleTarget.Side != 1 || targetChr < BattlerInfo.FirstMonster)
            {
                _aimSettledAt = -1;
                Tap(host, s, Left, now, 0.5);
                return;
            }
            if (_phase == Phase.AimScanned && _scannedActor >= 0 && targetChr != _scannedActor)
            {
                _aimSettledAt = -1;
                Tap(host, s, Right, now, 0.5);
                return;
            }
            if (_phase == Phase.AimOnSecond && _firstTarget >= 0 && targetChr == _firstTarget)
            {
                _aimSettledAt = -1;
                int stepKey = view.CursorType >= 2 ? Right : Down;
                Tap(host, s, stepKey, now, 0.5);
                return;
            }

            if (_aimSettledAt < 0) { _aimSettledAt = now; return; }
            if (now - _aimSettledAt < 0.45) return;

            // lane B319: the fiend's overkill threshold as its monster record holds it, to hold the line against
            // (read from the game's files on a worker: they are big, and the game keeps running meanwhile)
            int monsterId = data.View.Find(targetChr) is { Id: >= 0x1000 } aimedBattler ? aimedBattler.Id - 0x1000 : -1;
            if (expectShown && !sensor.NoOverkill && !KernelOverkillReady(monsterId, now, s)) { _stepAt = now; return; }

            // Find the aimed row in BattleMenuView.Targets.
            int activeRow = ui.Battle.Targets.Cursor;
            string rowName = activeRow >= 0 ? ui.Battle.Targets.RowText(activeRow) : "";
            string rowHp = activeRow >= 0 ? ui.Battle.Targets.RowCount(activeRow) : "";
            string shownHelp = ui.Battle.Sensor.ShownHelp;
            string shownMeta = ui.Battle.Sensor.ShownMeta;
            string shownOverkill = ui.Battle.Sensor.ShownOverkill;
            bool helpBoxVisible = ui.Battle.HelpBox.style.visibility == Visibility.Visible;
            var box = ui.Battle.HelpBox.layout;
            string kernel = expectShown && !sensor.NoOverkill
                ? (_kernelValue.HasValue ? _kernelValue.Value.ToString(CultureInfo.InvariantCulture) : "?") + " (" + _kernelNote + ")"
                : "-";

            Debug.Log($"ffx sensor: phase={_phase} look={_look} actor={m.BattleCharacter} target={targetChr} ({rowName}) partySensor={sensor.PartySensor} scanned={sensor.TargetScanned} hidden={sensor.TargetHidden} showInfo={sensor.ShowInfo} showHelp={sensor.ShowHelp} hp={sensor.TargetHp}/{sensor.TargetMaxHp} rowHp='{rowHp}' meta='{shownMeta}' help='{shownHelp}' boxVis={helpBoxVisible} box={box.width:F0}x{box.height:F0} overkill={sensor.TargetOverkill} line='{shownOverkill}' noOverkill={sensor.NoOverkill} monster={monsterId} kernel={kernel}");

            if (!expectShown)
            {
                if (sensor.PartySensor) { Finish(false, $"expected no Sensor in {_phase}, but PartySensor is true (actor {m.BattleCharacter})"); return; }
                if (sensor.ShowInfo) { Finish(false, $"expected ShowInfo false without Sensor, got true (hp={sensor.TargetHp}/{sensor.TargetMaxHp})"); return; }
                if (rowHp.Length != 0) { Finish(false, $"HP showed without Sensor: '{rowHp}'"); return; }
                if (shownOverkill.Length != 0) { Finish(false, $"the overkill line showed without Sensor: '{shownOverkill}'"); return; }
                if (shownHelp.Length != 0 || helpBoxVisible) { Finish(false, $"Sensor help showed without Sensor: help='{shownHelp}' vis={helpBoxVisible}"); return; }
                _offSummary = $"without Sensor: {rowName} HP hidden, help hidden";
                string file = ShotName(_mode == Mode.None ? "none" : "off");
                Phase next = _mode == Mode.None ? Phase.Done : _mode == Mode.AlwaysToggle ? Phase.ToggleSetting : Phase.Summon;
                _phase = Phase.Capturing;
                StartCoroutine(CaptureThen(file, next));
            }
            else
            {
                if (_mode == Mode.AlwaysToggle && !sensor.PartySensor) { Finish(false, $"expected PartySensor true after enabling Settings › Game › Sensor, got false"); return; }
                if (!sensor.ShowInfo) { Finish(false, $"expected Sensor/Scan ShowInfo true on {rowName} ({targetChr}), got false (partySensor={sensor.PartySensor}, scanned={sensor.TargetScanned}, hidden={sensor.TargetHidden})"); return; }
                if (sensor.TargetMaxHp <= 0) { Finish(false, $"expected positive MaxHP on {rowName}, got {sensor.TargetHp}/{sensor.TargetMaxHp}"); return; }
                string expectedHp = SensorModel.FormatHp(sensor.TargetHp, sensor.TargetMaxHp);
                if (rowHp != expectedHp) { Finish(false, $"target line HP mismatch: expected '{expectedHp}', got '{rowHp}'"); return; }
                if (sensor.ShowHelp && sensor.TargetHelp.Length > 0 && (shownHelp.Length == 0 || !helpBoxVisible))
                {
                    Finish(false, $"expected Sensor help text in help box, got '{shownHelp}' (vis={helpBoxVisible})");
                    return;
                }
                // lane B319: the overkill line is the state's number, the row is hidden when blank, and its number
                // matches the monster record's own value
                string expectedOverkill = SensorModel.FormatOverkill(sensor.TargetOverkill);
                if (shownOverkill != expectedOverkill)
                {
                    Finish(false, $"overkill line on {rowName}: expected '{expectedOverkill}' ({sensor.TargetOverkill}), got '{shownOverkill}'");
                    return;
                }
                var overkillRow = ui.Battle.HelpBox.Q(className: "sensor-overkill");
                bool overkillRowShown = overkillRow != null && overkillRow.style.display.value != DisplayStyle.None;
                if (overkillRowShown != (shownOverkill.Length > 0))
                {
                    Finish(false, $"overkill row visibility on {rowName}: shown={overkillRowShown}, line='{shownOverkill}'");
                    return;
                }
                if (_phase == Phase.AimOnSecond && Mathf.Abs(box.width - _firstBoxWidth) > 0.5f)
                {
                    Finish(false, $"Sensor box width changed between targets: {_firstBoxWidth:F1} -> {box.width:F1}");
                    return;
                }
                if (!sensor.NoOverkill)
                {
                    if (_kernelValue is not int kernelValue)
                    {
                        Finish(false, $"the overkill threshold of monster {monsterId} could not be read from the game files ({_kernelNote})");
                        return;
                    }
                    if (sensor.TargetOverkill != kernelValue)
                    {
                        Finish(false, $"overkill threshold of {rowName} reads {sensor.TargetOverkill}, its monster record {monsterId} holds {kernelValue}");
                        return;
                    }
                }
                string thisSummary = $"with {(sensor.TargetScanned && !sensor.PartySensor ? "Scan" : "Sensor")}: {rowName} '{rowHp}'"
                    + (shownOverkill.Length > 0 ? $" overkill '{shownOverkill}'" : " no overkill line")
                    + (sensor.NoOverkill ? " (the battle has no overkills)" : shownOverkill.Length > 0 ? $" = monster {monsterId}'s value" : "")
                    + (shownMeta.Length > 0 ? $" [{shownMeta}]" : "")
                    + (shownHelp.Length > 0 ? $" help='{shownHelp}'" : "");
                _onSummary = _onSummary.Length == 0 ? thisSummary : _onSummary + "; " + thisSummary;
                if (_phase == Phase.AimOn && _cycle)
                {
                    _firstTarget = targetChr;
                    _firstBoxWidth = box.width;
                    _phase = Phase.Capturing;
                    StartCoroutine(CaptureThen(ShotName("on"), Phase.AimOnSecond));
                }
                else
                {
                    string file = ShotName(_phase == Phase.AimScanned ? "scanned-aim" : _phase == Phase.AimOnSecond ? "on-2" : "on");
                    _phase = Phase.Capturing;
                    StartCoroutine(CaptureThen(file, Phase.Done));
                }
            }
        }

        /// <summary>
        /// Lane B319: whether the overkill threshold monster record <paramref name="monster"/> holds is in hand.
        /// The enemy editor's reader reads it from the game's files on a worker (its own path: not the battle actor
        /// the line was read from); false while it is still reading.
        /// </summary>
        private bool KernelOverkillReady(int monster, double now, Snapshot s)
        {
            if (monster == _kernelMonster && _kernelTask != null)
            {
                if (!_kernelTask.IsCompleted && now - _kernelAskedAt < 15) return false;
                return true;
            }
            _kernelMonster = monster;
            _kernelValue = null;
            _kernelNote = "";
            if (monster < 0) { _kernelNote = "the battler has no monster record"; return true; }
            string gameDir = GameHost.Instance?.GameDirectory ?? Paths.Game;
            string mods = FileModDiscovery.ResolveModsFolder(GameSettings.Arg);
            string language = MessageView.LanguageCode(s.World.Language);
            _kernelAskedAt = now;
            int id = monster;
            _kernelTask = System.Threading.Tasks.Task.Run(() =>
            {
                int? value = KernelOverkill(FfxGame.EditorMonsterGet(gameDir, mods, language, id), out string note);
                _kernelNote = note.Length > 0 ? note : "the monster record's overkill";
                _kernelValue = value;
            });
            return false;
        }

        /// <summary>
        /// Lane B319: the overkill threshold a monster record holds, from the JSON the enemy editor's reader
        /// returns for it (<c>ffxu_editor_monster_get</c>: <c>values</c> keyed <c>group.field</c>, the kernel
        /// monster stat being <c>stats.overkill</c>). Null, with the reason in <paramref name="note"/>, when the
        /// record has no such value or the text is not a record.
        /// </summary>
        internal static int? KernelOverkill(string recordJson, out string note)
        {
            try
            {
                var value = Newtonsoft.Json.Linq.JObject.Parse(recordJson)?["values"]?["stats.overkill"];
                if (value == null || value.Type != Newtonsoft.Json.Linq.JTokenType.Integer)
                {
                    note = "the record has no overkill value";
                    return null;
                }
                note = "";
                return (int)value;
            }
            catch (Exception e)
            {
                note = "unreadable: " + e.Message;
                return null;
            }
        }

        private void RunSummon(GameHost host, Snapshot s, BattleData data, double now)
        {
            if (!s.World.Battle) return;
            if (s.Messages.Count > 0) { Tap(host, s, Confirm, now, 0.45); return; }
            var m = s.Menus;
            var view = data.View;
            var sensor = data.Sensor;

            if (sensor.PartySensor && m.BattleWindow != 0 && m.BattleDepth == 0 && !m.BattleTarget.Open && view.ActingActor == BattleView.NoActor)
            {
                // review fix: after the aim without Sensor, the command menu's help label shows again
                var helpLabel = Ui.Instance?.Battle.HelpBox.Q<Label>(className: "battle-help");
                if (helpLabel != null && helpLabel.style.display.value == DisplayStyle.None)
                {
                    Finish(false, "the command help label stayed hidden after an aim without Sensor");
                    return;
                }
                _aimSettledAt = -1;
                _phase = Phase.AimOn;
                _stepAt = now;
                return;
            }
            if (view.ActingActor != BattleView.NoActor) { _passingTurn = false; return; }
            if (m.BattleTarget.Open)
            {
                // If passing a non-summoner's turn with Attack, confirm; otherwise cancel Phase 1's leftover aim.
                Tap(host, s, _passingTurn ? Confirm : Cancel, now, 0.5);
                return;
            }
            if (m.BattleWindow == 0 || m.BattleIds.Length < 2) return;

            if (m.BattleDepth == 0)
            {
                LogMenuOnce(m, data);
                int summonRow = RowIndex(m, data, "Summon");
                if (summonRow >= 0)
                {
                    _passingTurn = false;
                    int key = m.BattleCursor == summonRow ? Confirm : m.BattleCursor < summonRow ? Down : Up;
                    TapSettled(host, s, m, key, now);
                }
                else
                {
                    // If Attack is locked (e.g. Garuda Switch-in-Yuna tutorial) or Yuna is in reserve, press L1 to switch her in.
                    bool attackLocked = view.List.Open && view.List.Depth == 0 && view.List.Count > 0 && view.List.Cells[0].Locked;
                    if (attackLocked || !IsBattlerActive(s, 1))
                    {
                        _passingTurn = false;
                        Tap(host, s, SwitchParty, now, 0.6);
                    }
                    else
                    {
                        // Pass with Attack on first target until Yuna's turn.
                        _passingTurn = true;
                        int key = m.BattleCursor == 0 ? Confirm : Up;
                        TapSettled(host, s, m, key, now);
                    }
                }
            }
            else
            {
                LogMenuOnce(m, data);
                // Inside Change list (battler 1 = Yuna) or Summon list (battler 8 = Valefor).
                int targetRow = IdIndex(m, 1);
                if (targetRow < 0) targetRow = IdIndex(m, 8);
                if (targetRow < 0) targetRow = 0;
                int key = m.BattleCursor == targetRow ? Confirm : m.BattleCursor < targetRow ? Down : Up;
                TapSettled(host, s, m, key, now);
            }
        }

        private void RunToggleSetting(GameHost host, Ui ui, Snapshot s, double now)
        {
            if (!s.World.Battle) return;
            if (s.Menus.BattleTarget.Open)
            {
                Tap(host, s, Cancel, now, 0.5);
                return;
            }
            if (!ui.Pause.Warm) return;
            _phase = Phase.Capturing;
            StartCoroutine(ToggleAlwaysSensorViaSettings(ui));
        }

        private IEnumerator ToggleAlwaysSensorViaSettings(Ui ui)
        {
            if (AlwaysSensor.Forced.HasValue)
            {
                Finish(false, "always-toggle requires no --always-sensor CLI override");
                yield break;
            }
            if (UserSettings.Current.AlwaysSensor || AlwaysSensor.Active)
            {
                Finish(false, "expected AlwaysSensor Off before toggling Settings › Game › Sensor");
                yield break;
            }
            ui.Pause.OpenSettings();
            for (int i = 0; i < 4; i++) yield return null;
            ui.Pause.SetCategoryForTest(OptionsPanel.GamePage);
            for (int i = 0; i < 4; i++) yield return null;
            if (!ui.Pause.Options.TryRowTextForTest(OptionsPanel.GamePage, "Sensor", out string before))
            {
                Finish(false, "Settings › Game › Sensor row not found");
                yield break;
            }
            if (!before.Contains("Off") || before.Contains("(command line)"))
            {
                Finish(false, $"unexpected Sensor row before toggle: '{before}'");
                yield break;
            }
            if (!ui.Pause.Options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Sensor", 1))
            {
                Finish(false, "failed to step Settings › Game › Sensor row");
                yield break;
            }
            for (int i = 0; i < 6; i++) yield return null;
            if (!ui.Pause.Options.TryRowTextForTest(OptionsPanel.GamePage, "Sensor", out string after)
                || !after.Contains("Always on"))
            {
                Finish(false, $"Sensor row did not switch to Always on: '{after}'");
                yield break;
            }
            if (!UserSettings.Current.AlwaysSensor || !AlwaysSensor.Active)
            {
                Finish(false, $"AlwaysSensor did not become active after stepping row (saved={UserSettings.Current.AlwaysSensor}, active={AlwaysSensor.Active})");
                yield break;
            }
            Debug.Log($"ffx sensor: toggled Settings › Game › Sensor row '{before}' -> '{after}'");
            string settingsPath = ShotName("settings");
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(settingsPath);
            Debug.Log($"ffx sensor: saved {settingsPath}");
            yield return new WaitForEndOfFrame();
            ui.Pause.Resume();
            for (int i = 0; i < 6; i++) yield return null;
            _updateAt = _stepAt = Time.realtimeSinceStartupAsDouble;
            _aimSettledAt = -1;
            _phase = Phase.AimOn;
        }

        private void RunFindScan(GameHost host, Snapshot s, BattleData data, double now)
        {
            if (!s.World.Battle) return;
            if (s.Messages.Count > 0) { Tap(host, s, Confirm, now, 0.45); return; }
            var m = s.Menus;
            var view = data.View;
            var sensor = data.Sensor;

            if (sensor.ScanOpen)
            {
                _phase = Phase.WaitScanPopup;
                _stepAt = now;
                return;
            }
            if (view.ActingActor != BattleView.NoActor) return;

            if (m.BattleTarget.Open && m.BattleWindow != 0)
            {
                if (m.BattleTarget.Side != 1 || m.BattleTarget.Character < BattlerInfo.FirstMonster)
                {
                    Tap(host, s, Left, now, 0.5);
                    return;
                }
                _scannedActor = m.BattleTarget.Character;
                Tap(host, s, Confirm, now, 0.5);
                return;
            }
            if (m.BattleWindow == 0 || m.BattleIds.Length < 2) return;

            if (m.BattleDepth == 0)
            {
                LogMenuOnce(m, data);
                int scanRow = RowIndex(m, data, "Scan");
                if (scanRow >= 0)
                {
                    TapSettled(host, s, m, m.BattleCursor == scanRow ? Confirm : m.BattleCursor < scanRow ? Down : Up, now);
                    return;
                }
                // Check White Magic ("Wht Magic" in kernel), then Special, then Skill sub-menus for Scan.
                string[] subs = { "Wht Magic", "White Magic", "Special", "Skill" };
                int sub = -1;
                for (int k = 0; k < subs.Length; k++)
                {
                    int bit = 1 << (m.BattleCharacter * 4 + k);
                    if ((_scanSubMenu & bit) != 0) continue;
                    int r = RowIndex(m, data, subs[k]);
                    if (r >= 0) { sub = r; break; }
                }
                if (sub >= 0)
                {
                    TapSettled(host, s, m, m.BattleCursor == sub ? Confirm : m.BattleCursor < sub ? Down : Up, now);
                }
                else
                {
                    // Character has no Scan: pass with Attack.
                    TapSettled(host, s, m, m.BattleCursor == 0 ? Confirm : Up, now);
                }
            }
            else
            {
                LogMenuOnce(m, data);
                int scanRow = RowIndex(m, data, "Scan");
                if (scanRow >= 0)
                {
                    var list = view.List;
                    int cols = list.Open && list.Depth == m.BattleDepth ? Math.Max(1, list.Columns) : 1;
                    int key = m.BattleCursor == scanRow ? Confirm : CommandList.Step(m.BattleCursor, scanRow, cols, m.BattleIds.Length / 2);
                    TapSettled(host, s, m, key, now);
                }
                else
                {
                    // Mark the next unchecked sub-menu for this character and back out.
                    for (int k = 0; k < 4; k++)
                    {
                        int bit = 1 << (m.BattleCharacter * 4 + k);
                        if ((_scanSubMenu & bit) == 0) { _scanSubMenu |= bit; break; }
                    }
                    Tap(host, s, Cancel, now, 0.5);
                }
            }
        }

        private void RunWaitScanPopup(Ui ui, Snapshot s, BattleData data, double now)
        {
            var sensor = data.Sensor;
            if (!sensor.ScanOpen) return;
            if (!ui.Battle.Sensor.ScanShown)
            {
                Finish(false, "native ScanOpen is true but SensorView.ScanShown is false");
                return;
            }
            if (_aimSettledAt < 0) { _aimSettledAt = now; return; }
            if (now - _aimSettledAt < 0.5) return;
            string name = data.Text != null && sensor.ScanName.Length > 0 ? data.Text.Raw(sensor.ScanName) : sensor.ScanActor.ToString();
            string help = data.Text != null && sensor.ScanHelp.Length > 0 ? data.Text.Raw(sensor.ScanHelp) : "";
            string scanOverkill = ui.Battle.Sensor.ShownScanOverkill;
            Debug.Log($"ffx sensor: Scan popup open actor={sensor.ScanActor} ({name}) state={sensor.ScanState} hp={sensor.ScanHp}/{sensor.ScanMaxHp} str={sensor.ScanStr} mag={sensor.ScanMag} overkill={sensor.ScanOverkill} line='{scanOverkill}' help='{help}' immunities={sensor.ScanImmunities.Count}");
            // lane B319: the popup's stat is the state's number (the aim check that follows holds it against the record)
            if (scanOverkill != SensorModel.FormatOverkill(sensor.ScanOverkill))
            {
                Finish(false, $"Scan popup overkill: expected '{SensorModel.FormatOverkill(sensor.ScanOverkill)}' ({sensor.ScanOverkill}), got '{scanOverkill}'");
                return;
            }
            _offSummary = $"Scan popup: {name} HP {sensor.ScanHp}/{sensor.ScanMaxHp} STR {sensor.ScanStr} MAG {sensor.ScanMag}"
                + (scanOverkill.Length > 0 ? $" overkill '{scanOverkill}'" : "");
            _phase = Phase.Capturing;
            StartCoroutine(CaptureThen(ShotName("scan-popup"), Phase.CloseScan));
        }

        private void RunCloseScan(GameHost host, Snapshot s, BattleData data, double now)
        {
            if (data.Sensor.ScanOpen)
            {
                Tap(host, s, Confirm, now, 0.5);
                return;
            }
            _aimSettledAt = -1;
            _phase = Phase.AimScanned;
            _stepAt = now;
        }

        private IEnumerator CaptureThen(string path, Phase next)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log($"ffx sensor: saved {path}");
            yield return new WaitForEndOfFrame();
            _aimSettledAt = -1;
            _stepAt = Time.realtimeSinceStartupAsDouble;
            if (next == Phase.Done)
            {
                string summary = string.Join("; ", new[] { _offSummary, _onSummary });
                Finish(true, summary.Trim(';', ' '));
            }
            else
            {
                _phase = next;
            }
        }

        private string ShotName(string stage)
        {
            string prefix = _tag.Length > 0 ? $"sensor-{_tag}-{stage}" : $"sensor-{stage}";
            return Path.Combine(_dir, $"{prefix}-{_look}.png");
        }

        private void Tap(GameHost host, Snapshot s, int key, double now, double gap)
        {
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 8) return;
            host.TapUpdates(key, 2);
            _tapAt = s.Update;
            _nextTap = now + gap;
        }

        private void TapSettled(GameHost host, Snapshot s, Menus m, int key, double now)
        {
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 8) return;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.55;
            if (key == Confirm && !settled) return;
            host.TapUpdates(key, 1);
            _tapAt = s.Update;
        }

        private static int IdIndex(Menus m, int wantedId)
        {
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (id == wantedId) return i;
            }
            return -1;
        }

        private static bool IsBattlerActive(Snapshot s, int index)
        {
            foreach (var b in s.Battlers)
                if (b.Index == index && b.Exists && !b.Dead) return true;
            return false;
        }

        private void LogMenuOnce(Menus m, BattleData data)
        {
            string k = $"{_phase}/{m.BattleCharacter}/{m.BattleDepth}/{m.BattleWindow}/{m.BattleIds.Length}";
            if (k == _loggedMenu || data.Text is not { } text) return;
            _loggedMenu = k;
            var names = new System.Text.StringBuilder();
            var list = data.View.List;
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (id == 0xff) continue;
                if (names.Length > 0) names.Append(", ");
                bool locked = list.Open && list.Depth == m.BattleDepth && i < list.Count && list.Cells[i].Locked;
                string label = BattleMenuView.IsBattler(id) ? $"chr{id}" : text.Kernel(id);
                names.Append(locked ? $"[{label}]" : label);
            }
            Debug.Log($"ffx sensor: menu {k} rows=({names})");
        }

        private static int RowIndex(Menus m, BattleData data, string name)
        {
            if (data.Text is not { } text) return -1;
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (string.Equals(text.Kernel(id), name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = !s.World.Battle && s.World.Map > 0 && !s.World.MapChange && s.World.Event.Length > 0;
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince >= 1.5;
        }

        private static UnityEngine.Vector3 LeaderPos(Snapshot s)
        {
            foreach (var a in s.Actors)
                if (a.Kind == 0) return a.Position;
            return UnityEngine.Vector3.zero;
        }

        private void Finish(bool ok, string why)
        {
            if (_finish) return;
            _finish = true;
            _phase = Phase.Done;
            ReleaseWalk();
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-sensor: {why})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
