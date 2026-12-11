#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// The revive target check (<c>--selftest-revive-targets</c>, B92 review, owner bug 2026-12-06: "when trying to
    /// target someone with a phoenix down, they don't show up in the list"). In a developer-save battle
    /// (<c>--devsave=N --battle=F,G,N</c>, default 8,0,0; K KO'd need a party of K + 1, e.g. developer save 12 with
    /// <c>--battle=34,0,0 --party=01000405ff020306</c>): the party KO's its own members with Attack, aimed at them
    /// the way B94's low-HP check does, until <c>--revive-ko=K</c> (default 2) are KO'd and one member still stands;
    /// then the one standing opens Item › <c>--revive-item=NAME</c> (default "Phoenix Down") and the check reads the
    /// target list. PASS when every KO'd party member is a row and is targetable (<see cref="TargetList.IsTargetable"/>),
    /// with the cursor where the game puts it (the first KO'd member) and again after the cursor is walked onto a
    /// living member (a revive item takes the living too); FAIL names the missing ones. With
    /// <c>--revive-fallback</c> the list is built as an older native library (no FXBV v5 target lists) would build it.
    /// Pictures (the panel with the list, the KO'd party) go to <c>--revive-shots=DIR</c> (default <c>revive-shots</c>
    /// under the data folder): <c>LABEL-listed|missing.png</c> and <c>LABEL-living-listed|missing.png</c>.
    /// Developer builds only.
    /// </summary>
    [DefaultExecutionOrder(120)] // after Ui.LateUpdate (100) refreshes BattleData.Shared and BattleMenuView
    internal sealed class ReviveTargetSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d;
        private enum Phase { Enter, WaitBattle, KnockOut, OpenItems, PickItem, Verify, Walk, VerifyLiving, Done }

        private Phase _phase;
        private int _frame, _koWanted, _hits, _victim = -1, _itemRow = -1, _living = -1;
        private bool _finish, _shotBusy, _onLiving;
        private double _started, _phaseAt, _readySince = -1, _nextTap, _aimedAt, _progressAt;
        private string _dir = "", _item = "", _sig = "", _label = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || !GameSettings.Flag("selftest-revive-targets")) return;
            var go = new GameObject("Revive target check");
            DontDestroyOnLoad(go);
            go.AddComponent<ReviveTargetSelfTest>();
        }

        private void Awake()
        {
            string dir = GameSettings.Arg("revive-shots") ?? "revive-shots";
            _dir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_dir);
            _koWanted = Math.Max(1, GameSettings.Int("revive-ko", 2));
            _item = GameSettings.Arg("revive-item") ?? "Phoenix Down";
            _label = GameSettings.Arg("revive-label") ?? "revive";
            TargetList.ForceFallback = GameSettings.Flag("revive-fallback");
            _started = _phaseAt = _progressAt = Time.realtimeSinceStartupAsDouble;
        }

        private void OnDestroy() => TargetList.ForceFallback = false;

        private void SetPhase(Phase next, double now)
        {
            _phase = next; _phaseAt = now;
            Debug.Log($"ffx revive: phase -> {next}");
        }

        private void LateUpdate()
        {
            if (_finish || _shotBusy || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 240)) { Finish(false, $"timed out in phase {_phase}"); return; }
            if (host.Game == null || host.View.Current is not { } s || BattleHudView.Current is not { } hud) return;
            _frame++;
            var data = BattleData.Shared;
            switch (_phase)
            {
                case Phase.Enter:
                    if (!FieldReady(s, now) || _frame <= 30) break;
                    string[] parts = (GameSettings.Arg("battle") ?? "8,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group)
                        || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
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
                    Debug.Log($"ffx revive: battle ready (party {Party(s)}; fallback lists {TargetList.ForceFallback})");
                    SetPhase(Phase.KnockOut, now);
                    break;

                case Phase.KnockOut:
                    KnockOut(s, ui, data, host, now);
                    break;

                case Phase.OpenItems:
                    OpenItems(s, ui, data, host, now);
                    break;

                case Phase.PickItem:
                    PickItem(s, ui, host, now);
                    break;

                case Phase.Verify:
                    if (!s.Menus.BattleTarget.Open || !ui.Battle.TargetOpen && ui.Battle.TargetIds.Count == 0)
                    {
                        if (now - _phaseAt > 6) Finish(false, $"{_item}'s target window never opened");
                        break;
                    }
                    if (now - _phaseAt < 0.8) break;
                    Verify(s, ui, data, false);
                    break;

                case Phase.Walk:
                    Walk(s, ui, data, now);
                    break;

                case Phase.VerifyLiving:
                    if (!s.Menus.BattleTarget.Open || !ui.Battle.TargetOpen)
                    {
                        if (now - _phaseAt > 6) Finish(false, $"{_item}'s target window closed under the cursor walk");
                        break;
                    }
                    if (now - _phaseAt < 0.8) break;
                    Verify(s, ui, data, true);
                    break;
            }
        }

        /// <summary>Attack aimed at a party member (B94's way) until <see cref="_koWanted"/> are KO'd and one stands.</summary>
        private void KnockOut(Snapshot s, Ui ui, BattleData data, GameHost host, double now)
        {
            if (!s.World.Battle || s.Menus.BattleEnd.Open) { Finish(false, "the battle ended before the party was KO'd"); return; }
            var party = PartyList(s);
            int ko = 0, standing = 0;
            foreach (var b in party) if (b.Dead) ko++; else standing++;
            string sig = $"{Party(s)}:{s.Menus.BattleWindow}:{s.Menus.BattleDepth}:{s.Menus.BattleTarget.Open}:{data.View.ActingActor}:{s.Messages.Count}";
            if (sig != _sig) { _sig = sig; _progressAt = now; }
            if (now - _progressAt > 15) { Finish(false, $"KO stuck for 15 s ({sig}, hits {_hits})"); return; }
            if (s.Messages.Count > 0) { if (now >= _nextTap) Tap(host, Confirm, now); return; }
            if (s.Menus.BattleTarget.Open && ui.Battle.TargetOpen)
            {
                if (_victim >= 0 && now - _aimedAt > 1.5)
                {
                    _aimedAt = now; _hits++;
                    Debug.Log($"ffx revive: hit #{_hits} at party actor {_victim}");
                    BattleData.Shared.PickTarget?.Invoke(_victim, true);
                }
                return;
            }
            if (s.Menus.BattleWindow == 0 || s.Menus.BattleDepth != 0 || data.View.ActingActor != BattleView.NoActor || !ui.Battle.PanelOpen) return;
            if (ko >= _koWanted && standing > 0)
            {
                Debug.Log($"ffx revive: {ko} KO'd after {_hits} hit(s): {Party(s)}");
                _itemRow = -1;
                SetPhase(Phase.OpenItems, now);
                return;
            }
            if (standing <= 1) { Finish(false, $"only {standing} member stands and {ko} are KO'd: no one left to use {_item}"); return; }
            if (_hits > 40) { Finish(false, $"no {_koWanted} KO after {_hits} hits ({Party(s)})"); return; }
            // the victim: a living member other than the one choosing (the last of the party keeps standing)
            int actor = data.View.List.Actor;
            _victim = -1;
            for (int i = party.Count - 1; i >= 0 && _victim < 0; i--)
                if (!party[i].Dead && party[i].Index != actor) _victim = party[i].Index;
            if (_victim < 0) return;
            if (now >= _nextTap)
            {
                if (ui.Battle.Commands.Cursor > 0) Tap(host, CommandList.Up, now);
                else Tap(host, Confirm, now);
            }
        }

        /// <summary>From the top commands to the one whose list holds the item (Item), by Confirm on each in turn.</summary>
        private void OpenItems(Snapshot s, Ui ui, BattleData data, GameHost host, double now)
        {
            var list = data.View.List;
            var text = data.Text;
            if (text == null || now < _nextTap) return;
            if (now - _phaseAt > 40) { Finish(false, $"no top command's list holds {_item}"); return; }
            if (s.Messages.Count > 0) { Tap(host, Confirm, now); return; }
            if (s.Menus.BattleTarget.Open) { Tap(host, Cancel, now); return; }
            if (!list.Open) return;
            if (list.Depth >= 1)
            {
                for (int i = 0; i < list.Count; i++)
                    if (!list.Cells[i].Blank && text.Kernel(list.Cells[i].Id) == _item)
                    {
                        if (list.Cells[i].Locked) { Finish(false, $"{_item} is greyed in the list"); return; }
                        SetPhase(Phase.PickItem, now);
                        return;
                    }
                Tap(host, Cancel, now);
                return;
            }
            // at the top: the Item row (--revive-command names another)
            string command = GameSettings.Arg("revive-command") ?? "Item";
            _itemRow = -1;
            for (int i = 0; i < list.Count && _itemRow < 0; i++)
                if (!list.Cells[i].Blank && !list.Cells[i].Locked && text.Kernel(list.Cells[i].Id) == command) _itemRow = i;
            if (_itemRow < 0) { Finish(false, $"no top command \"{command}\" for actor {list.Actor}"); return; }
            if (list.Cursor != _itemRow) { host.TapUpdates(CommandList.Step(list.Cursor, _itemRow, list.Columns, list.Count), 2); _nextTap = now + 0.35; return; }
            Tap(host, Confirm, now);
            _nextTap = now + 0.8;
        }

        private void PickItem(Snapshot s, Ui ui, GameHost host, double now)
        {
            var list = BattleData.Shared.View.List;
            var text = BattleData.Shared.Text;
            if (now < _nextTap || text == null) return;
            if (s.Menus.BattleTarget.Open) { SetPhase(Phase.Verify, now); return; }
            if (now - _phaseAt > 10) { Finish(false, $"{_item} didn't open a target window"); return; }
            if (!list.Open || list.Depth < 1) return;
            int cell = -1;
            for (int i = 0; i < list.Count && cell < 0; i++)
                if (!list.Cells[i].Blank && text.Kernel(list.Cells[i].Id) == _item) cell = i;
            if (cell < 0) return;
            if (list.Cursor != cell) { host.TapUpdates(CommandList.Step(list.Cursor, cell, list.Columns, list.Count), 2); _nextTap = now + 0.35; return; }
            Tap(host, Confirm, now);
            _nextTap = now + 0.8;
        }

        /// <summary>
        /// Reads the list under the pick: every KO'd party member is a row and targetable. The second read
        /// (<paramref name="onLiving"/>) comes after <see cref="Walk"/> put the cursor on a living member.
        /// </summary>
        private void Verify(Snapshot s, Ui ui, BattleData data, bool onLiving)
        {
            var target = s.Menus.BattleTarget;
            var rows = ui.Battle.TargetIds;
            var names = ui.Battle.TargetNames;
            var missing = new List<int>();
            var listed = new StringBuilder();
            for (int i = 0; i < rows.Count; i++) listed.Append(i == 0 ? "" : ", ").Append(rows[i]).Append(':').Append(names[i]);
            int ko = 0;
            foreach (var b in PartyList(s))
            {
                if (!b.Dead) continue;
                ko++;
                bool row = false;
                for (int i = 0; i < rows.Count; i++) if (rows[i] == b.Index) row = true;
                if (!row || !TargetList.IsTargetable(data.View, target, s.Battlers, b.Index)) missing.Add(b.Index);
            }
            var v = data.View;
            string lists = v.HasTargetLists ? $"party masks {Masks(v.PartyTargets, v.PartyTargetCount)}" : "no FXBV v5 lists";
            string line = $"{_item} ({(TargetList.ForceFallback ? "fallback" : "FXBV v5")}): side {target.Side} cursor {target.Character} "
                + $"mask 0x{target.Mask:x}, the game's list {target.Count}, {lists}; party {Party(s)}; rows [{listed}]";
            Debug.Log("ffx revive: " + (onLiving ? $"cursor on living member {_living}: " : "") + line);
            // the member to walk the cursor to: a living one (the first), known before the picture is taken
            if (!onLiving)
            {
                _living = -1;
                foreach (var b in PartyList(s)) if (!b.Dead) { _living = b.Index; break; }
            }
            string shot = $"{_label}-{(onLiving ? "living-" : "")}{(missing.Count == 0 ? "listed" : "missing")}.png";
            StartCoroutine(CaptureThen(shot, () =>
            {
                string where = onLiving ? $"cursor on living member {_living}, " : "";
                if (ko == 0) Finish(false, "no KO'd member at the pick: " + line);
                else if (missing.Count > 0) Finish(false, $"{missing.Count} of {ko} KO'd member(s) not listed ({where}{string.Join(", ", missing)}): {line}");
                else if (onLiving) Finish(true, $"all {ko} KO'd member(s) listed, at the cursor and with it on living member {_living}: {line}");
                else if (_living < 0) Finish(false, "no living member to walk the cursor to: " + line);
                else { _onLiving = false; SetPhase(Phase.Walk, Time.realtimeSinceStartupAsDouble); }
            }));
        }

        /// <summary>
        /// The cursor onto a living member (a revive item takes the living too): the KO'd rows must stay listed,
        /// since a row, a body click and <see cref="TargetList.IsTargetable"/> all read the same list.
        /// </summary>
        private void Walk(Snapshot s, Ui ui, BattleData data, double now)
        {
            var target = s.Menus.BattleTarget;
            if (!target.Open || !ui.Battle.TargetOpen && ui.Battle.TargetIds.Count == 0)
            {
                if (now - _phaseAt > 6) Finish(false, "the target window closed before the cursor walk");
                return;
            }
            if ((target.Mask & (1u << _living)) != 0 && (target.Mask & ~(1u << _living)) == 0)
            {
                if (!_onLiving)
                {
                    _onLiving = true; _aimedAt = now;
                    Debug.Log($"ffx revive: cursor walked onto living member {_living} (mask 0x{target.Mask:x}, the game's list {target.Count})");
                }
                if (now - _aimedAt < 0.6) return;
                SetPhase(Phase.VerifyLiving, now);
                return;
            }
            if (now - _phaseAt > 8) { Finish(false, $"the cursor never reached living member {_living} (cursor {target.Character}, mask 0x{target.Mask:x})"); return; }
            if (now >= _nextTap) { data.PickTarget?.Invoke(_living, false); _nextTap = now + 1.0; }
        }

        private static string Masks(uint[] masks, int count)
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < count; i++) sb.Append(i == 0 ? "" : " ").Append("0x").Append(masks[i].ToString("x"));
            return sb.Append(']').ToString();
        }

        private static List<Battler> PartyList(Snapshot s)
        {
            var party = new List<Battler>();
            foreach (var b in s.Battlers)
                if (b.Exists && b.Index < BattleHudView.FirstMonster) party.Add(b);
            return party;
        }

        private static string Party(Snapshot s)
        {
            var sb = new StringBuilder();
            foreach (var b in PartyList(s)) sb.Append(sb.Length == 0 ? "" : " ").Append(b.Index).Append(':').Append(b.Hp).Append('/').Append(b.MaxHp).Append(b.Dead ? " KO" : "");
            return sb.ToString();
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
            Debug.Log($"ffx revive: saved {path}");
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
