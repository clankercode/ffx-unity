#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI.FieldMenu;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B189's live check (<c>--selftest-aeon-preview</c>): in a developer-save battle with Yuna fielded and aeons
    /// learnt (<c>--devsave=N --battle=F,G,N [--party=HEX]</c>, default 8,0,0), Yuna's Summon list opens and the game's
    /// cursor walks every aeon in it (keys, the way the pad does), then the mouse walks it back over the first rows
    /// (pointer hovers, the way the list's own rows take them). At each aeon the card must show that aeon, and its
    /// HP, MP, Overdrive gauge and eight stats must equal the game's own record of it (the save's party member,
    /// <c>ply_save</c>, what the game's aeon status window draws); the card must not cover the command window, the
    /// help box, the party panel or the turn order. Pictures of each aeon go to <c>--aeon-shots=DIR</c> (default
    /// <c>aeon-preview</c> under the data folder) as <c>LABEL-NN-NAME.png</c>. With <c>--aeon-classic</c> the check
    /// runs in the Classic look. <c>--aeon-cost</c> then measures the frame with the card shown and off.
    /// Before the battle, in the field, the check opens the game's own aeon screen (Triangle › Aeons) and keeps
    /// pictures of it (<c>LABEL-game-NN-*.png</c>; nothing compares those pictures automatically), then keeps the save
    /// records as they stood in the field, and each card must equal those field values too (<c>--aeon-no-status</c>
    /// skips this). That second comparison reads the same <c>ply_save</c> source as the first, taken earlier.
    /// Developer builds only.
    /// </summary>
    [DefaultExecutionOrder(120)] // after Ui.LateUpdate (100) refreshes BattleData.Shared and BattleMenuView
    internal sealed class AeonPreviewSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d;
        private enum Phase { Status, Enter, WaitBattle, OpenSummon, Walk, Hover, Cost, Done }

        private Phase _phase;
        private int _frame, _walkIndex, _hoverIndex, _checked, _cardFrames;
        private long _cardTicks;
        private bool _finish, _shotBusy, _passing;
        private double _started, _phaseAt, _readySince = -1, _nextTap, _settledSince = -1, _costAt = -1;
        private FFXU.Runtime.Field.ClickToMove.ClickToMoveSelfTest.WorkRecorders? _work;
        private readonly FFXU.Runtime.Field.ClickToMove.ClickToMoveSelfTest.FrameWorkSample _workOn = new(), _workOff = new();
        private string _dir = "", _label = "", _seen = "";
        private readonly List<int> _cells = new();
        private readonly List<string> _failures = new();
        private readonly StringBuilder _log = new();
        private bool _statusBusy;
        private int _statusShots;

        /// <summary>One aeon's save record as it stood in the field, before the battle (the data the game's Aeons screen draws).</summary>
        private sealed class StatusRecord
        {
            public string Name = "";
            public uint Hp, MaxHp, Mp, MaxMp;
            public byte Gauge, GaugeMax;
            public readonly byte[] Stats = new byte[8];
        }
        private readonly Dictionary<int, StatusRecord> _status = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || !GameSettings.Flag("selftest-aeon-preview")) return;
            var go = new GameObject("Aeon preview check");
            DontDestroyOnLoad(go);
            go.AddComponent<AeonPreviewSelfTest>();
        }

        private void Awake()
        {
            string dir = GameSettings.Arg("aeon-shots") ?? "aeon-preview";
            _dir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_dir);
            _label = GameSettings.Arg("aeon-label") ?? "aeon";
            if (GameSettings.Flag("aeon-classic")) Looks.LiveLook.Set(true, "aeon-preview check");
            _started = _phaseAt = Time.realtimeSinceStartupAsDouble;
            _phase = GameSettings.Flag("aeon-no-status") ? Phase.Enter : Phase.Status;
        }

        private void SetPhase(Phase next, double now)
        {
            _phase = next; _phaseAt = now; _settledSince = -1; _seen = "";
            Debug.Log($"ffx aeon-preview: phase -> {next}");
        }

        private void LateUpdate()
        {
            if (_finish || _shotBusy || _statusBusy || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 300)) { Finish(false, $"timed out in phase {_phase}"); return; }
            if (host.Game == null || host.View.Current is not { } s || BattleHudView.Current is not { } hud) return;
            _frame++;
            var data = BattleData.Shared;
            switch (_phase)
            {
                case Phase.Status:
                    if (!FieldReady(s, now) || _frame <= 30 || s.Menus.MainMask != 0 || s.Menus.EscMenu) break;
                    _statusBusy = true;
                    StartCoroutine(ReadStatusWindow(host, ui));
                    break;

                case Phase.Enter:
                    if (!FieldReady(s, now) || _frame <= 30) break;
                    string[] parts = (GameSettings.Arg("battle") ?? "8,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group)
                        || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (GameSettings.Arg("party") is { Length: 16 } party)
                    {
                        var bytes = new byte[8];
                        for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                        if (!host.Game.SetBattleParty(bytes)) Debug.Log("ffx aeon-preview: --party not written");
                    }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue the battle: " + host.Game.LastError); break; }
                    SetPhase(Phase.WaitBattle, now);
                    break;

                case Phase.WaitBattle:
                    if (!s.World.Battle || !WorldReady(s) || !data.Available || !data.View.BattleActive || !ui.Battle.PanelOpen
                        || s.Menus.BattleDepth != 0 || hud.Bar.Rows <= 0)
                    {
                        if (now - _phaseAt > 90) Finish(false, "the battle never reached its command menu");
                        break;
                    }
                    SetPhase(Phase.OpenSummon, now);
                    break;

                case Phase.OpenSummon:
                    OpenSummon(s, ui, data, host, now);
                    break;

                case Phase.Walk:
                    Walk(s, ui, data, host, now);
                    break;

                case Phase.Hover:
                    Hover(s, ui, data, now);
                    break;

                case Phase.Cost:
                    if (Cost(now)) Done();
                    break;
            }
        }

        /// <summary>The first fighter whose top commands hold Summon (Yuna) opens it; others pass their turn with Attack.</summary>
        private void OpenSummon(Snapshot s, Ui ui, BattleData data, GameHost host, double now)
        {
            if (now < _nextTap) return;
            if (now - _phaseAt > 90) { Finish(false, "no fighter's top commands open a summon list"); return; }
            if (s.Messages.Count > 0) { Tap(host, Confirm, now); return; }
            // passing another fighter's turn: Attack's target window takes the game's own pick
            if (s.Menus.BattleTarget.Open) { Tap(host, _passing ? Confirm : Cancel, now); return; }
            var list = data.View.List;
            if (!list.Open || data.View.ActingActor != BattleView.NoActor || !ui.Battle.PanelOpen) return;
            _passing = false;
            if (BattleData.SummonListOpen(list))
            {
                if (data.Aeons.Count == 0) return; // the aeons come with the next refresh
                _cells.Clear();
                for (int i = 0; i < list.Count; i++)
                    if (AeonPreviewPane.AeonAt(list, data.Aeons, i) != null) _cells.Add(i);
                Debug.Log($"ffx aeon-preview: summon list open for actor {list.Actor}: {_cells.Count} aeon(s), {data.Aeons.Count} read");
                if (_cells.Count < 3) { Finish(false, $"only {_cells.Count} aeon(s) in the summon list (need 3)"); return; }
                _walkIndex = 0;
                SetPhase(Phase.Walk, now);
                return;
            }
            var text = data.Text;
            if (text == null) return;
            if (list.Depth >= 1) { Tap(host, Cancel, now); return; }
            int row = -1;
            for (int i = 0; i < list.Count && row < 0; i++)
                if (!list.Cells[i].Blank && !list.Cells[i].Locked
                    && string.Equals(text.Kernel(list.Cells[i].Id), "Summon", StringComparison.OrdinalIgnoreCase)) row = i;
            if (row < 0)
            {
                // not this fighter's: pass the turn with the top row (Attack) on the game's own target, so Yuna's comes
                if (list.Cursor != 0) { host.TapUpdates(CommandList.Step(list.Cursor, 0, list.Columns, list.Count), 2); _nextTap = now + 0.35; return; }
                _passing = true;
                Tap(host, Confirm, now);
                _nextTap = now + 0.6;
                return;
            }
            if (list.Cursor != row) { host.TapUpdates(CommandList.Step(list.Cursor, row, list.Columns, list.Count), 2); _nextTap = now + 0.35; return; }
            Tap(host, Confirm, now);
            _nextTap = now + 0.8;
        }

        /// <summary>The game's cursor onto each aeon in turn (keys); at each, once settled, the card is checked and pictured.</summary>
        private void Walk(Snapshot s, Ui ui, BattleData data, GameHost host, double now)
        {
            var list = data.View.List;
            if (!BattleData.SummonListOpen(list)) { if (now - _phaseAt > 6) Finish(false, "the summon list closed under the walk"); return; }
            if (_walkIndex >= _cells.Count)
            {
                _hoverIndex = 0;
                SetPhase(Phase.Hover, now);
                return;
            }
            int want = _cells[_walkIndex];
            if (list.Cursor != want)
            {
                if (now >= _nextTap) { host.TapUpdates(CommandList.Step(list.Cursor, want, list.Columns, list.Count), 2); _nextTap = now + 0.35; }
                _settledSince = -1;
                return;
            }
            if (!Settled(ui, now)) return;
            CheckAndShoot(s, ui, data, want, "key", () => { _walkIndex++; _settledSince = -1; });
        }

        /// <summary>The mouse over the first rows (the list's pointer hover), each must move the card to its aeon.</summary>
        private void Hover(Snapshot s, Ui ui, BattleData data, double now)
        {
            var list = data.View.List;
            if (!BattleData.SummonListOpen(list)) { Finish(false, "the summon list closed under the hover walk"); return; }
            int hovers = Math.Min(3, _cells.Count);
            if (_hoverIndex >= hovers)
            {
                if (GameSettings.Flag("aeon-cost")) SetPhase(Phase.Cost, now);
                else Done();
                return;
            }
            // backwards from the cursor's last aeon, so each hover moves it
            int want = _cells[hovers - 1 - _hoverIndex];
            var commands = ui.Battle.Commands;
            if (list.Cursor != want && commands.Pending != want)
            {
                if (now >= _nextTap)
                {
                    commands.Select(want - commands.Base, false);
                    _nextTap = now + 0.6;
                }
                _settledSince = -1;
                if (now - _phaseAt > 20) Finish(false, $"the hover never reached cell {want}");
                return;
            }
            if (list.Cursor != want) return;
            if (!Settled(ui, now)) return;
            CheckAndShoot(s, ui, data, want, "hover", () => { _hoverIndex++; _settledSince = -1; _phaseAt = Time.realtimeSinceStartupAsDouble; });
        }

        /// <summary>
        /// <c>--aeon-cost</c>: with the list still open on an aeon, 1 s to settle, 4 s with the card shown and 4 s with
        /// it off (as the gear pane's check): the whole frame's work both ways (main thread less its waits, render
        /// thread, GPU; mean and p95) and the card's own code per frame. True when done.
        /// </summary>
        private bool Cost(double now)
        {
            if (_costAt < 0)
            {
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60;
                _work = new FFXU.Runtime.Field.ClickToMove.ClickToMoveSelfTest.WorkRecorders();
                _costAt = now;
                return false;
            }
            double t = now - _costAt;
            if (t < 1) return false;
            if (t < 5)
            {
                if (!AeonPreviewPane.Measure) { AeonPreviewPane.Measure = true; AeonPreviewPane.Ticks = 0; _cardFrames = 0; }
                else { _work!.Record(_workOn); _cardFrames++; }
                return false;
            }
            if (!AeonPreviewPane.Off) { _cardTicks = AeonPreviewPane.Ticks; AeonPreviewPane.Measure = false; AeonPreviewPane.Off = true; return false; }
            if (t < 6) return false;
            if (t < 10) { _work!.Record(_workOff); return false; }
            AeonPreviewPane.Off = false;
            _work!.Dispose(); _work = null;
            Application.targetFrameRate = -1;
            double own = _cardTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, _cardFrames);
            string look = Looks.LiveLook.Classic ? "Classic" : "Remastered";
            Debug.Log(FormattableString.Invariant($"ffx aeon-preview: COST summon list open ({look}, {Screen.width}x{Screen.height}): card shown {_workOn.Format()}"));
            Debug.Log(FormattableString.Invariant($"ffx aeon-preview: COST summon list open ({look}, {Screen.width}x{Screen.height}): card off {_workOff.Format()}"));
            Debug.Log(FormattableString.Invariant($"ffx aeon-preview: COST the card's own code {own:F4} ms a frame over {_cardFrames} frames, {AeonPreviewPane.Refreshes} text refresh(es) in the run"));
            return true;
        }

        private void OnDestroy()
        {
            _work?.Dispose();
            AeonPreviewPane.Off = AeonPreviewPane.Measure = false;
        }

        private bool Settled(Ui ui, double now)
        {
            var card = ui.Battle.Aeon;
            string seen = $"{card.Index}:{card.Placement}:{card.PortraitKind}:{card.HpText}";
            if (seen != _seen) { _seen = seen; _settledSince = now; return false; }
            // the model portrait loads in the background: give it a moment, never forever
            double hold = card.PortraitKind == "initial" ? 2.5 : 0.6;
            return now - _settledSince >= hold;
        }

        private void CheckAndShoot(Snapshot s, Ui ui, BattleData data, int cell, string how, Action next)
        {
            var list = data.View.List;
            var aeon = AeonPreviewPane.AeonAt(list, data.Aeons, cell);
            var card = ui.Battle.Aeon;
            var errors = new List<string>();
            if (aeon == null) errors.Add($"cell {cell} holds no aeon");
            else
            {
                bool magus = AeonPreviewPane.IsMagusSistersCell(list, cell);
                if (!card.Shown || card.Index != aeon.Index || card.ShowingMagusSisters != magus)
                    errors.Add($"the card shows {card.Index} (magus {card.ShowingMagusSisters}), not aeon {aeon.Index} (magus {magus})");
                if (magus)
                {
                    for (int si = AeonPreviewPane.FirstSister; si <= AeonPreviewPane.LastSister; si++)
                    {
                        var sister = data.Aeons.Find(si);
                        if (sister == null) { errors.Add($"Magus Sisters missing sister {si}"); continue; }
                        CompareRecord(s, sister, errors);
                        if (_status.TryGetValue(sister.Index, out var sst)) CompareStatus(sister, sst, card, errors);
                    }
                }
                else
                {
                    Compare(s, aeon, card, errors);
                    if (_status.TryGetValue(aeon.Index, out var st)) CompareStatus(aeon, st, card, errors);
                    else if (_status.Count > 0) errors.Add($"aeon {aeon.Index} has no field save record");
                }
                Clear(ui, card, errors);
            }
            string name = aeon == null ? "?" : card.NameText;
            string line = $"{how} cell {cell}: {(aeon == null ? "-" : AeonPreviewModel.Describe(aeon))}; card \"{card.NameText}\" "
                + $"HP {card.HpText} MP {card.MpText} OD {card.OverdriveText} [{Stats(card)}] cmds \"{card.CommandsText}\" "
                + $"ods \"{card.OverdrivesText}\" portrait {card.PortraitKind} (idle {card.IdleText}) at {card.Placement}";
            Debug.Log("ffx aeon-preview: " + line);
            _log.AppendLine(line);
            _checked++;
            foreach (var e in errors) _failures.Add($"{how} {name}: {e}");
            string safeName = new string(Array.FindAll(name.ToCharArray(), char.IsLetterOrDigit));
            string shot = $"{_label}-{_checked:00}-{how}-{(safeName.Length > 0 ? safeName : "aeon")}.png";
            StartCoroutine(CaptureThen(shot, next));
        }

        /// <summary>The card's numbers against the game's own record of the aeon (its <c>ply_save</c>, as the status window draws it).</summary>
        private static void Compare(Snapshot s, AeonInfo a, AeonPreviewPane card, List<string> errors)
        {
            CompareRecord(s, a, errors);
            if (card.HpText != a.Hp + " / " + a.MaxHp) errors.Add($"the card's HP \"{card.HpText}\"");
            if (card.MpText != a.Mp + " / " + a.MaxMp) errors.Add($"the card's MP \"{card.MpText}\"");
            for (int i = 0; i < 8; i++)
                if (!card.StatText(i).EndsWith(" " + a.Stats[i], StringComparison.Ordinal)) errors.Add($"the card's stat {i} \"{card.StatText(i)}\"");
        }

        private static void CompareRecord(Snapshot s, AeonInfo a, List<string> errors)
        {
            var members = s.Save.Members;
            if (a.Index >= members.Count) { errors.Add($"no save record for {a.Index}"); return; }
            var m = members[a.Index];
            // in battle the actor holds the live HP/MP; the save record holds the maxima the status window shows
            if (a.MaxHp != (int)m.MaxHp) errors.Add($"max HP {a.MaxHp} vs the game's {m.MaxHp}");
            if (a.MaxMp != (int)m.MaxMp) errors.Add($"max MP {a.MaxMp} vs the game's {m.MaxMp}");
            if (!a.InBattle && a.Hp != (int)m.Hp) errors.Add($"HP {a.Hp} vs the game's {m.Hp}");
            if (!a.InBattle && a.Mp != (int)m.Mp) errors.Add($"MP {a.Mp} vs the game's {m.Mp}");
            if (a.GaugeMax != m.LimitChargeMax) errors.Add($"gauge max {a.GaugeMax} vs the game's {m.LimitChargeMax}");
            if (!a.InBattle && a.Gauge != m.LimitCharge) errors.Add($"gauge {a.Gauge} vs the game's {m.LimitCharge}");
            for (int i = 0; i < 8 && i < m.Stats.Length; i++)
                if (a.Stats[i] != m.Stats[i]) errors.Add($"stat {i} {a.Stats[i]} vs the game's {m.Stats[i]}");
        }

        /// <summary>The card against the aeon's field save record (taken before the battle, while the game's Aeons screen was open).</summary>
        private static void CompareStatus(AeonInfo a, StatusRecord st, AeonPreviewPane card, List<string> errors)
        {
            if (a.MaxHp != st.MaxHp) errors.Add($"max HP {a.MaxHp} vs the field save record's {st.MaxHp}");
            if (a.MaxMp != st.MaxMp) errors.Add($"max MP {a.MaxMp} vs the field save record's {st.MaxMp}");
            // the field values hold until the aeon is called: in battle only an aeon on the field has its own
            if (!a.InBattle && a.Hp != st.Hp) errors.Add($"HP {a.Hp} vs the field save record's {st.Hp}");
            if (!a.InBattle && a.Mp != st.Mp) errors.Add($"MP {a.Mp} vs the field save record's {st.Mp}");
            if (a.GaugeMax != st.GaugeMax) errors.Add($"gauge max {a.GaugeMax} vs the field save record's {st.GaugeMax}");
            if (!a.InBattle && a.Gauge != st.Gauge) errors.Add($"gauge {a.Gauge} vs the field save record's {st.Gauge}");
            for (int i = 0; i < 8; i++)
                if (a.Stats[i] != st.Stats[i]) errors.Add($"stat {i} {a.Stats[i]} vs the field save record's {st.Stats[i]}");
        }

        /// <summary>
        /// The game's own aeon screen (Triangle › Aeons, main-menu option 5: <c>MenuSummon_*</c>, drawn by the game):
        /// opened, pictured, then Confirm (the aeon's status) and R1 to the next aeons (the window's own d-pad flip),
        /// a picture at each (<c>LABEL-game-NN.png</c>), then closed back to the field. Each picture lists the save
        /// record (<c>ply_save</c>, what that window draws) of the aeons in the menu's order beside it in the card log,
        /// so the pictures can be read against the cards.
        /// </summary>
        private IEnumerator ReadStatusWindow(GameHost host, Ui ui)
        {
            const int Triangle = 0x2f, R1 = 0x20, AeonsId = 5;
            double start = Time.realtimeSinceStartupAsDouble;
            bool Late(double limit) => Time.realtimeSinceStartupAsDouble - start > limit;
            while (((host.View.Current?.Menus.MainMask ?? 0) & 2u) == 0 || (host.View.Current?.Menus.MainOptionList.Count ?? 0) == 0)
            {
                if (Late(10)) { Finish(false, "the Triangle menu never opened"); yield break; }
                host.TapUpdates(Triangle, 2);
                yield return Wait(0.6);
            }
            yield return Wait(0.3);
            while (true)
            {
                var m = host.View.Current!.Menus;
                int row = -1;
                for (int i = 0; i < m.MainOptionList.Count; i++) if (m.MainOptionList[i].Id == AeonsId && m.MainOptionList[i].Enabled) row = i;
                if (row < 0) { Finish(false, "no Aeons row in the Triangle menu (no aeon joined?)"); yield break; }
                if (m.MainCursor == row) break;
                if (Late(20)) { Finish(false, "the Triangle cursor never reached Aeons"); yield break; }
                int scan = ItemsDriver.StepVerticalWrap(m.MainCursor, row, m.MainOptionList.Count);
                host.TapUpdates(scan == 0 ? 0xd0 : scan, 2);
                yield return Wait(0.25);
            }
            uint before = host.View.Current!.Menus.MainMask;
            host.TapUpdates(Confirm, 2);
            while ((host.View.Current?.Menus.MainMask ?? 0) == before)
            {
                if (Late(30)) { Finish(false, "the Aeons screen never opened"); yield break; }
                yield return Wait(0.2);
            }
            Debug.Log($"ffx aeon-preview: the game's Aeons screen open (menu mask 0x{host.View.Current?.Menus.MainMask:x})");
            yield return Wait(1.5);
            yield return GameShot(host, "list");
            host.TapUpdates(Confirm, 2);
            yield return Wait(1.5);
            Debug.Log($"ffx aeon-preview: after Confirm, menu mask 0x{host.View.Current?.Menus.MainMask:x}");
            yield return GameShot(host, "first");
            for (int k = 0; k < 3; k++)
            {
                host.TapUpdates(R1, 2);
                yield return Wait(1.2);
                yield return GameShot(host, "next" + (k + 1));
            }
            // the save records the window draws, in battler order (the window's own order)
            var save = host.View.Current!.Save.Members;
            for (int i = 8; i < 18 && i < save.Count; i++)
            {
                var r = save[i];
                var rec = new StatusRecord { Hp = r.Hp, MaxHp = r.MaxHp, Mp = r.Mp, MaxMp = r.MaxMp, Gauge = r.LimitCharge, GaugeMax = r.LimitChargeMax };
                for (int k = 0; k < 8 && k < r.Stats.Length; k++) rec.Stats[k] = r.Stats[k];
                _status[i] = rec;
                string line = FormattableString.Invariant($"field save record aeon {i} hp {rec.Hp}/{rec.MaxHp} mp {rec.Mp}/{rec.MaxMp} od {rec.Gauge}/{rec.GaugeMax} stats {string.Join(" ", rec.Stats)}");
                Debug.Log("ffx aeon-preview: " + line);
                _log.AppendLine(line);
            }
            while ((host.View.Current?.Menus.MainMask ?? 1) != 0)
            {
                if (Late(80)) { Finish(false, "the Triangle menu never closed"); yield break; }
                host.TapUpdates(Cancel, 2);
                yield return Wait(0.5);
            }
            yield return Wait(1.0);
            _statusBusy = false;
            _readySince = -1;
            SetPhase(Phase.Enter, Time.realtimeSinceStartupAsDouble);
        }

        private IEnumerator GameShot(GameHost host, string what)
        {
            yield return new WaitForEndOfFrame();
            string file = $"{_label}-game-{++_statusShots:00}-{what}.png";
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, file));
            Debug.Log($"ffx aeon-preview: game aeon screen picture {file} (menu mask 0x{host.View.Current?.Menus.MainMask:x})");
            _log.AppendLine("game aeon screen picture " + file);
            yield return null;
            yield return null;
        }

        private static IEnumerator Wait(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        /// <summary>The card covers none of the window, the help box, the party panel or the turn order.</summary>
        private static void Clear(Ui ui, AeonPreviewPane card, List<string> errors)
        {
            var box = card.Root.worldBound;
            if (box.width <= 0) { errors.Add("the card has no size"); return; }
            var safe = card.Root.parent;
            Check(box, ui.Battle.Panel, "the command window", errors);
            Check(box, ui.Battle.HelpBox, "the help box", errors);
            if (safe?.Q("battle-party") is { } party) Check(box, party, "the party panel", errors);
            if (safe?.Q(className: "ctb-bar") is { } ctb) Check(box, ctb, "the turn order", errors);
        }

        private static void Check(Rect box, VisualElement other, string what, List<string> errors)
        {
            if (other.resolvedStyle.display == DisplayStyle.None || other.resolvedStyle.visibility == Visibility.Hidden) return;
            var o = other.worldBound;
            if (o.width <= 0 || o.height <= 0) return;
            if (box.Overlaps(o)) errors.Add($"covers {what} ({box} over {o})");
        }

        private static string Stats(AeonPreviewPane card)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < 8; i++) sb.Append(i == 0 ? "" : ", ").Append(card.StatText(i));
            return sb.ToString();
        }

        private void Done()
        {
            File.WriteAllText(Path.Combine(_dir, _label + "-card.txt"), _log.ToString());
            if (_failures.Count > 0) Finish(false, $"{_failures.Count} problem(s) over {_checked} card(s): {string.Join("; ", _failures)}");
            else Finish(true, $"{_checked} card(s) ({_cells.Count} aeons by key, {Math.Min(3, _cells.Count)} by hover) match the game in "
                + (Looks.LiveLook.Classic ? "Classic" : "Remastered") + $" at {Screen.width}x{Screen.height}");
        }

        private void Tap(GameHost host, int key, double now)
        {
            host.TapUpdates(key, 2);
            _nextTap = now + 0.45;
        }

        private IEnumerator CaptureThen(string fileName, Action next)
        {
            _shotBusy = true;
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_dir, fileName);
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log($"ffx aeon-preview: saved {path}");
            yield return null;
            yield return null;
            _shotBusy = false;
            next();
        }

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.World.PlayerControl && !s.World.Battle && WorldReady(s);
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.4;
        }

        private static bool WorldReady(Snapshot s) =>
            StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.Posed.Models > 0;

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            _phase = Phase.Done;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(QuitSoon(pass));
        }

        private IEnumerator QuitSoon(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
