#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Media;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B92 player check (<c>--selftest-multipart</c>): verifies multi-part and spawning battles (Sinspawn
    /// Echuilles with Sinscales A-D, Sin's Fin, Sinspawn Geneaux, Tros, Klikk).
    /// <list type="bullet">
    /// <item>With <c>--devsave=N --battle=F,G,N</c>: requests that battle once the field settles.</item>
    /// <item>With <c>--loadpack=SAVE [--multipart-win-first]</c>: advances dialogue/cutscenes into the first battle;
    /// with <c>--multipart-win-first</c>, checks the first battle, wins it cleanly via <see cref="Interop.FfxGame.RequestBattleWin"/>,
    /// confirms through results/cutscene into the next battle (Sin's Fin -&gt; Sinspawn Echuilles), and checks that battle.</item>
    /// </list>
    /// In the checked battle: waits for the command menu and every CTB bar avatar to finish loading (failing if any row
    /// stays on its initial fallback), opens Attack › Target, checks that the UI target list matches the game's FXBV v5
    /// target list 1:1 in exact cursor order (with name and letter), aims at a listed minion/part from the list and
    /// verifies the game's cursor and confirmed attack hit that battler, and saves screenshots under <c>--multipart-shots=DIR</c>.
    /// Fails within 5 s if game updates stop progressing. A scripted battle whose dialogue keeps the command menu closed
    /// (a tutorial, e.g. Garuda <c>8,0,4</c>) is skipped after 5 s with a clear <c>ffx selftest multipart: SKIP</c> line.
    /// </summary>
    [DefaultExecutionOrder(120)] // after Ui.LateUpdate (100) refreshes BattleData.Shared and BattleMenuView
    internal sealed class MultipartBattleSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c;
        private enum Phase
        {
            Enter,
            WaitFirstBattle,
            WaitShortcutWin,
            OpenFirstTarget,
            WinFirstBattle,
            AdvanceToSecondBattle,
            WaitReady,
            OpenTarget,
            VerifyTargetList,
            AimAllRows,
            ConfirmRow,
            WaitActing,
            NextTurn,
            Done,
        }

        private Phase _phase = Phase.Enter;
        private int _frame, _minFoes, _aimRow = -1, _aimActor = -1, _aimIdx, _winRequests, _hitsDone, _hitsPlanned;
        private bool _finish, _winFirst, _useBattleWinShortcut, _hitAll, _loadpack, _shotBusy, _verifiedFirst, _checkedBattleWinResult, _sawFirstBattle, _leftFirstBattle, _capturedFirst, _aimedShotTaken, _actingShotTaken, _fastForward;
        private readonly List<int> _hitQueue = new List<int>();
        private string _dir = "", _label = "";
        private double _started, _phaseAt, _readySince = -1, _nextTap, _progressAt, _lastProgressLog, _scriptedMsgSince = -1;
        private uint _lastUpdate, _lastTapUpdate;
        private string _summary = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || !GameSettings.Flag("selftest-multipart")) return;
            var go = new GameObject("Multipart battle check");
            DontDestroyOnLoad(go);
            go.AddComponent<MultipartBattleSelfTest>();
        }

        private void Awake()
        {
            string dir = GameSettings.Arg("multipart-shots") ?? "multipart-shots";
            _dir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_dir);
            _loadpack = GameSettings.Arg("loadpack") != null;
            _winFirst = GameSettings.Flag("multipart-win-first");
            _useBattleWinShortcut = !_winFirst && BattleWinShortcut.ParseCount(GameSettings.Flag("battle-win"), GameSettings.Arg("battle-win")) > 0;
            _hitAll = GameSettings.Flag("multipart-hit-all");
            _minFoes = GameSettings.Int("multipart-min-foes", 2);
            _label = GameSettings.Arg("multipart-label")
                ?? (GameSettings.Arg("battle") is { Length: > 0 } b ? b.Replace(',', '-') : "loadpack");
            _started = _phaseAt = Time.realtimeSinceStartupAsDouble;
        }

        private void SetPhase(Phase next, double now)
        {
            _phase = next;
            _phaseAt = now;
            _scriptedMsgSince = -1;
            Debug.Log($"ffx multipart: phase -> {next}");
        }

        private void LateUpdate()
        {
            if (_finish || _shotBusy || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 300))
            {
                Finish(false, $"timed out in phase {_phase} (label {_label})");
                return;
            }
            if (host.Game == null || host.StartupPackPending || host.View.Current is not { } s || BattleHudView.Current is not { } hud) return;
            _frame++;
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _progressAt = now; }
            else if (_progressAt > 0 && now - _progressAt > 5.0)
            {
                Finish(false, $"game updates stalled at {s.Update} in phase {_phase}");
                return;
            }
            var data = BattleData.Shared;

            switch (_phase)
            {
                case Phase.Enter:
                    if (_loadpack || GameSettings.Arg("battle") == "here")
                    {
                        SetPhase(_winFirst ? Phase.WaitFirstBattle : _useBattleWinShortcut ? Phase.WaitShortcutWin : Phase.WaitReady, now);
                        break;
                    }
                    if (!FieldReady(s, now) || _frame <= 30)
                    {
                        if (now - _phaseAt > 45.0)
                            Finish(false, $"field never settled in Enter (map={s.World.Map}, ctrl={s.World.PlayerControl}, battle={s.World.Battle})");
                        break;
                    }
                    string[] parts = (GameSettings.Arg("battle") ?? "9,1,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field)
                        || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    {
                        Finish(false, "use --battle=FIELD,GROUP,FORMATION");
                        break;
                    }
                    if (GameSettings.Arg("party") is { Length: 16 } party)
                    {
                        var bytes = new byte[8];
                        for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                        if (!host.Game.SetBattleParty(bytes)) { Finish(false, "--party not written"); break; }
                    }
                    if (!host.Game.RequestBattle(field, group, formation))
                    {
                        Finish(false, "cannot queue battle: " + host.Game.LastError);
                        break;
                    }
                    Debug.Log($"ffx multipart: requested battle {field},{group},{formation}");
                    SetPhase(Phase.WaitReady, now);
                    break;

                case Phase.WaitFirstBattle:
                    if (!s.World.Battle)
                    {
                        if (now - _phaseAt > 180.0)
                        {
                            Finish(false, $"never entered first battle (map={s.World.Map}, level={s.World.Level}, ctrl={s.World.PlayerControl})");
                            break;
                        }
                        AdvanceCutscene(host, s, now);
                        break;
                    }
                    if (!_sawFirstBattle)
                    {
                        _sawFirstBattle = true;
                        _phaseAt = now;
                        SetFastForward(host, false);
                        Debug.Log($"ffx multipart: entered first battle map {s.World.Map} level {s.World.Level} at update {s.Update}");
                    }
                    if (WorldReady(s) && ui.Battle.PanelOpen && s.Menus.BattleDepth == 0 && hud.Bar.Rows > 0
                        && hud.Bar.Animating == 0 && now - _phaseAt > 2.5
                        && (hud.Portraits.Pending == 0 && hud.Portraits.Toning == 0 || now - _phaseAt > 18))
                    {
                        if (!_verifiedFirst)
                        {
                            _verifiedFirst = true;
                            LogBattleState("first-battle", s, data, ui, hud);
                            if (hud.Portraits.Pending != 0)
                            {
                                Finish(false, $"first battle portrait(s) pending: {hud.Portraits.Describe()}");
                                break;
                            }
                            StartCoroutine(CaptureThen($"{_label}-first-ctb.png", null, () => SetPhase(Phase.OpenFirstTarget, Time.realtimeSinceStartupAsDouble)));
                        }
                    }
                    else if (now - _phaseAt > 60.0)
                    {
                        Finish(false, $"first battle never reached ready command menu (panelOpen={ui.Battle.PanelOpen}, depth={s.Menus.BattleDepth}, rows={hud.Bar.Rows})");
                    }
                    break;

                case Phase.WaitShortcutWin:
                    if (!_sawFirstBattle)
                    {
                        if (!s.World.Battle)
                        {
                            if (now - _phaseAt > 180.0)
                            {
                                Finish(false, $"never entered first battle for --battle-win (map={s.World.Map}, level={s.World.Level})");
                                break;
                            }
                            AdvanceCutscene(host, s, now);
                            break;
                        }
                        _sawFirstBattle = true;
                        _phaseAt = now;
                        SetFastForward(host, false);
                        Debug.Log($"ffx multipart: entered first battle for --battle-win (map={s.World.Map}, level={s.World.Level}, upd={s.Update})");
                        break;
                    }
                    if (!s.World.Battle)
                    {
                        _leftFirstBattle = true;
                        Debug.Log($"ffx multipart: --battle-win ended first battle cleanly (map={s.World.Map}, upd={s.Update})");
                        SetPhase(Phase.AdvanceToSecondBattle, now);
                        break;
                    }
                    if (s.Menus.BattleEnd.Open || (data.Available && !data.View.BattleActive))
                        TapAdvance(host, s, now);
                    if (now - _phaseAt > 45.0)
                        Finish(false, $"--battle-win did not end first battle within 45 s (active={data.View.BattleActive}, endOpen={s.Menus.BattleEnd.Open})");
                    break;

                case Phase.OpenFirstTarget:
                    if (s.Menus.BattleTarget.Open && data.View.HasTargetLists && now - _phaseAt > 0.35)
                    {
                        LogBattleState("first-target-list", s, data, ui, hud);
                        int savedMin = _minFoes;
                        _minFoes = 1;
                        bool ok = VerifyTargets(s, data, ui, out _, out _, out string firstErr, out string firstSummary);
                        _minFoes = savedMin;
                        if (!ok) { Finish(false, "first battle target list: " + firstErr); break; }
                        Debug.Log($"ffx multipart: first battle verified: {firstSummary}");
                        StartCoroutine(CaptureThen($"{_label}-first-target.png", null, () => SetPhase(Phase.WinFirstBattle, Time.realtimeSinceStartupAsDouble)));
                        break;
                    }
                    if (now - _phaseAt > 10.0)
                    {
                        Finish(false, $"first battle Attack did not open target window (targetOpen={s.Menus.BattleTarget.Open}, hasLists={data.View.HasTargetLists})");
                        break;
                    }
                    if (!s.Menus.BattleTarget.Open && now >= _nextTap && unchecked(s.Update - _lastTapUpdate) >= 8)
                    {
                        host.TapUpdates(Confirm, 2);
                        _nextTap = now + 0.6;
                        _lastTapUpdate = s.Update;
                    }
                    break;

                case Phase.WinFirstBattle:
                    if (_winRequests == 0)
                    {
                        if (!host.Game.RequestBattleWin())
                        {
                            Finish(false, "RequestBattleWin failed: " + host.Game.LastError);
                            break;
                        }
                        _winRequests++;
                        Debug.Log($"ffx multipart: requested clean win of first battle at update {s.Update} map {s.World.Map}");
                        break;
                    }
                    foreach (string res in RequestAnswers.Take(host.Game.RequestResults))
                    {
                        Debug.Log($"ffx multipart: win result: {res}");
                        // Review B545: only this win's own refusal fails it, never another kind's.
                        if (!BattleWinShortcut.IsWinAnswer(res)) continue;
                        if (res.StartsWith("err", StringComparison.Ordinal))
                        {
                            Finish(false, $"first battle win refused: {res}");
                            return;
                        }
                        _checkedBattleWinResult = true;
                    }
                    if (!s.World.Battle || (_checkedBattleWinResult && data.Available && !data.View.BattleActive))
                    {
                        Debug.Log($"ffx multipart: first battle ending cleanly (inBattle={s.World.Battle}, active={data.View.BattleActive}, panelOpen={ui.Battle.PanelOpen})");
                        SetPhase(Phase.AdvanceToSecondBattle, now);
                    }
                    else if (now - _phaseAt > 10.0)
                    {
                        Finish(false, $"first battle did not end after RequestBattleWin (inBattle={s.World.Battle}, active={data.View.BattleActive})");
                    }
                    break;

                case Phase.AdvanceToSecondBattle:
                    // Confirm through results screen and inter-battle cutscene until the second battle starts.
                    if (!s.World.Battle)
                    {
                        _leftFirstBattle = true;
                        AdvanceCutscene(host, s, now);
                    }
                    else if (_leftFirstBattle)
                    {
                        SetFastForward(host, false);
                        if (data.Available && data.View.BattleActive && ui.Battle.PanelOpen && s.Menus.BattleDepth == 0)
                        {
                            Debug.Log($"ffx multipart: entered second battle map {s.World.Map} level {s.World.Level} at update {s.Update}");
                            SetPhase(Phase.WaitReady, now);
                            break;
                        }
                    }
                    else
                    {
                        // Still on first battle's victory/results screen: tap Confirm through it.
                        TapAdvance(host, s, now);
                    }
                    if (now - _phaseAt > 180.0)
                    {
                        Finish(false, $"never entered second battle after winning first (leftFirst={_leftFirstBattle}, map={s.World.Map}, level={s.World.Level}, inBattle={s.World.Battle})");
                    }
                    break;

                case Phase.WaitReady:
                    if (!s.World.Battle)
                    {
                        if (now - _phaseAt > 180.0)
                        {
                            Finish(false, $"never entered target battle (map={s.World.Map}, level={s.World.Level}, ctrl={s.World.PlayerControl})");
                            break;
                        }
                        if (_loadpack) AdvanceCutscene(host, s, now);
                        break;
                    }
                    SetFastForward(host, false);
                    bool alreadyTargeting = s.Menus.BattleTarget.Open;
                    if (!WorldReady(s) || hud.Bar.Rows <= 0 || hud.Bar.Animating != 0
                        || (!alreadyTargeting && (!ui.Battle.PanelOpen || s.Menus.BattleDepth != 0)))
                    {
                        if (!alreadyTargeting && ScriptedDialogueHoldsTheMenu(s, ui.Battle.PanelOpen, WorldReady(s)))
                        {
                            if (_scriptedMsgSince < 0) _scriptedMsgSince = now;
                            else if (now - _scriptedMsgSince >= ScriptedDialogueSeconds)
                            {
                                Skip($"scripted battle in {s.World.Level} ({_label}): message windows stayed open for {ScriptedDialogueSeconds:F0} s with the command menu closed (the script talks before or instead of a command turn), so there is no command menu for this check to use; pass a battle that gives one (e.g. --battle=9,1,0) ({Describe(s)})");
                                break;
                            }
                        }
                        else _scriptedMsgSince = -1;
                        if (now - _phaseAt > 45.0)
                            Finish(false, $"battle never reached depth-0 menu with CTB (worldReady={WorldReady(s)}, panelOpen={ui.Battle.PanelOpen}, depth={s.Menus.BattleDepth}, rows={hud.Bar.Rows})");
                        break;
                    }
                    _scriptedMsgSince = -1;
                    if (now - _phaseAt < 2.5) break;
                    if (hud.Portraits.Pending > 0 || hud.Portraits.Toning > 0)
                    {
                        if (now - _phaseAt > 18.0)
                            Finish(false, $"CTB avatars stuck pending/toning after 18 s: {hud.Portraits.Describe()}");
                        break;
                    }
                    if (!CheckAvatars(s, data, hud, out string avatarErr, out string avatarSummary))
                    {
                        Finish(false, avatarErr);
                        break;
                    }
                    _summary = avatarSummary;
                    var afterCtb = alreadyTargeting ? Phase.VerifyTargetList : Phase.OpenTarget;
                    StartCoroutine(CaptureAndCheckPixels($"{_label}-ctb.png", s, data, hud, () => SetPhase(afterCtb, Time.realtimeSinceStartupAsDouble)));
                    break;

                case Phase.OpenTarget:
                    if (s.Menus.BattleTarget.Open && data.View.HasTargetLists && now - _phaseAt > 0.35)
                    {
                        SetPhase(Phase.VerifyTargetList, now);
                        break;
                    }
                    if (now - _phaseAt > 10.0)
                    {
                        Finish(false, $"Attack did not open target window (targetOpen={s.Menus.BattleTarget.Open}, hasLists={data.View.HasTargetLists}, depth={s.Menus.BattleDepth}, cursor={s.Menus.BattleCursor})");
                        break;
                    }
                    if (!s.Menus.BattleTarget.Open && now >= _nextTap && unchecked(s.Update - _lastTapUpdate) >= 8)
                    {
                        host.TapUpdates(Confirm, 2);
                        _nextTap = now + 0.6;
                        _lastTapUpdate = s.Update;
                    }
                    break;

                case Phase.VerifyTargetList:
                    if (!s.Menus.BattleTarget.Open)
                    {
                        if (now - _phaseAt > 5.0) Finish(false, "target window closed before verification");
                        break;
                    }
                    if (now - _phaseAt < 0.35) break;
                    LogBattleState(_capturedFirst ? $"target-list-turn-{_hitsDone + 1}" : "target-list", s, data, ui, hud);
                    if (!VerifyTargets(s, data, ui, out int pickRow, out int pickActor, out string targetErr, out string targetSummary))
                    {
                        Finish(false, targetErr);
                        break;
                    }
                    if (!_capturedFirst)
                    {
                        _capturedFirst = true;
                        _summary += "; " + targetSummary;
                        _hitQueue.Clear();
                        if (_hitAll)
                        {
                            // Queue every minion (+0xdd2==0) if any exist, else every foe in the list.
                            for (int i = 0; i < ui.Battle.TargetIds.Count; i++)
                            {
                                int id = ui.Battle.TargetIds[i];
                                if (data.View.Find(id) is { Shown: false }) _hitQueue.Add(id);
                            }
                            if (_hitQueue.Count == 0)
                                for (int i = 0; i < ui.Battle.TargetIds.Count; i++) _hitQueue.Add(ui.Battle.TargetIds[i]);
                        }
                        else if (pickActor >= 0)
                        {
                            _hitQueue.Add(pickActor);
                        }
                        _hitsPlanned = _hitQueue.Count;
                        _aimIdx = 0;
                        StartCoroutine(CaptureThen($"{_label}-target-list.png", null, () =>
                        {
                            if (GameSettings.Flag("multipart-no-aim") || ui.Battle.TargetIds.Count == 0)
                                Finish(true, _summary);
                            else
                                SetPhase(Phase.AimAllRows, Time.realtimeSinceStartupAsDouble);
                        }));
                    }
                    else
                    {
                        if (!DequeueNextHit(ui, out _aimRow, out _aimActor))
                            Finish(true, _summary + $"; hit {_hitsDone}/{_hitsPlanned} queued targets");
                        else
                        {
                            _nextTap = 0;
                            SetPhase(Phase.ConfirmRow, now);
                        }
                    }
                    break;

                case Phase.AimAllRows:
                    if (!s.Menus.BattleTarget.Open) { Finish(false, "target window closed during aim verification"); break; }
                    if (_aimIdx >= ui.Battle.TargetIds.Count)
                    {
                        if (!DequeueNextHit(ui, out _aimRow, out _aimActor))
                            Finish(true, _summary);
                        else
                        {
                            _nextTap = 0;
                            SetPhase(Phase.ConfirmRow, now);
                        }
                        break;
                    }
                    int wantAim = ui.Battle.TargetIds[_aimIdx];
                    if (s.Menus.BattleTarget.Character == wantAim)
                    {
                        string aimName = data.Text != null ? BattleHudView.Name(s, data.Text, wantAim) : wantAim.ToString();
                        Debug.Log($"ffx multipart: aim verified row {_aimIdx}/{ui.Battle.TargetIds.Count} -> actor {wantAim} ({aimName})");
                        bool takeShot = !_aimedShotTaken && (_aimIdx == ui.Battle.TargetIds.Count - 1 || data.View.Find(wantAim) is { Shown: false });
                        _aimIdx++;
                        _phaseAt = now;
                        if (takeShot)
                        {
                            _aimedShotTaken = true;
                            StartCoroutine(CaptureThen($"{_label}-aimed.png", null, () => { _phaseAt = Time.realtimeSinceStartupAsDouble; }));
                        }
                        break;
                    }
                    if (now - _phaseAt > 10.0)
                    {
                        Finish(false, $"aiming row {_aimIdx} (actor {wantAim}) never moved cursor (stuck on {s.Menus.BattleTarget.Character}, side {s.Menus.BattleTarget.Side}, layout {data.View.CursorType})");
                        break;
                    }
                    if (now >= _nextTap && ui.Battle.AimWant != wantAim)
                    {
                        // Lane B85: hover highlights only; one click on a non-current row aims without confirming.
                        ui.Battle.Targets.Select(_aimIdx, true);
                        _nextTap = now + 0.5;
                    }
                    break;

                case Phase.ConfirmRow:
                    // BattleTarget.Open can stay true while an attack animates (BattleMenuView sets PanelOpen=false once ActingActor != NoActor).
                    if (data.View.ActingActor != BattleView.NoActor || !ui.Battle.PanelOpen || !s.Menus.BattleTarget.Open)
                    {
                        SetPhase(Phase.WaitActing, now);
                        CheckActingHit(s, data);
                        break;
                    }
                    if (now - _phaseAt > 12.0)
                    {
                        Finish(false, $"confirming row {_aimRow} (actor {_aimActor}) never started action (cursor={s.Menus.BattleTarget.Character}, panelOpen={ui.Battle.PanelOpen}, acting={data.View.ActingActor})");
                        break;
                    }
                    if (now >= _nextTap)
                    {
                        ui.Battle.Targets.Select(_aimRow, true);
                        _nextTap = now + 2.0;
                    }
                    break;

                case Phase.WaitActing:
                    if (CheckActingHit(s, data)) break;
                    if (now - _phaseAt > 15.0)
                    {
                        Finish(false, $"never observed ActingTargets containing actor {_aimActor} (acting={data.View.ActingActor}, mask=0x{data.View.ActingTargets:x})");
                    }
                    break;

                case Phase.NextTurn:
                    if (!s.World.Battle || (data.Available && !data.View.BattleActive))
                    {
                        Finish(true, _summary + " (battle ended before remaining hits)");
                        break;
                    }
                    if (ui.Battle.PanelOpen && s.Menus.BattleDepth == 0 && !s.Menus.BattleTarget.Open
                        && data.View.ActingActor == BattleView.NoActor && now - _phaseAt > 0.5)
                    {
                        SetPhase(Phase.OpenTarget, now);
                        break;
                    }
                    if (now - _phaseAt > 45.0)
                    {
                        Finish(false, $"timed out waiting for next turn menu after hit {_hitsDone}/{_hitsPlanned}");
                    }
                    break;
            }
        }

        private bool DequeueNextHit(Ui ui, out int row, out int actor)
        {
            while (_hitQueue.Count > 0)
            {
                actor = _hitQueue[0];
                _hitQueue.RemoveAt(0);
                for (int i = 0; i < ui.Battle.TargetIds.Count; i++)
                {
                    if (ui.Battle.TargetIds[i] == actor) { row = i; return true; }
                }
                Debug.Log($"ffx multipart: skipping actor {actor} (no longer in target list)");
            }
            row = -1; actor = -1;
            return false;
        }

        private bool CheckActingHit(Snapshot s, BattleData data)
        {
            if (_aimActor < 0 || _aimActor >= 32) return false;
            uint wantBit = 1u << _aimActor;
            if (data.View.ActingActor == BattleView.NoActor || (data.View.ActingTargets & wantBit) == 0) return false;
            _hitsDone++;
            string hitName = data.Text != null ? BattleHudView.Name(s, data.Text, _aimActor) : _aimActor.ToString();
            Debug.Log($"ffx multipart: hit {_hitsDone}/{_hitsPlanned} actor {_aimActor} ({hitName}) acting={data.View.ActingActor} mask=0x{data.View.ActingTargets:x}");
            _summary += $"; hit {hitName}(#{_aimActor})";
            Action afterHit = () =>
            {
                if (_hitQueue.Count > 0) SetPhase(Phase.NextTurn, Time.realtimeSinceStartupAsDouble);
                else Finish(true, _summary);
            };
            if (!_actingShotTaken)
            {
                _actingShotTaken = true;
                StartCoroutine(CaptureThen($"{_label}-acting.png", null, afterHit));
            }
            else afterHit();
            return true;
        }

        private void SetFastForward(GameHost host, bool on)
        {
            if (_fastForward == on || host.Game == null) return;
            _fastForward = on;
            host.Game.SetSpeed(on ? CutsceneSkip.CloisterSkipSpeed : 1.0);
        }

        private void AdvanceCutscene(GameHost host, Snapshot s, double now)
        {
            if (s.World.Map == 0 || CutsceneSkip.IsTitleOrBootMap(s.World.Map) || s.World.SceneLoading || s.World.MapChange)
            {
                SetFastForward(host, false);
                return;
            }
            SetFastForward(host, true);
            if (now - _lastProgressLog >= 10.0)
            {
                _lastProgressLog = now;
                Debug.Log($"ffx multipart: advancing {_phase} (map={s.World.Map}, level={s.World.Level}, battle={s.World.Battle}, movie={MovieView.Instance?.MovieName ?? ""}, upd={s.Update})");
            }
            if (MovieView.Instance is { IsActive: true } mv)
            {
                if (mv.Skip()) Debug.Log($"ffx multipart: skipped movie {mv.MovieName}");
                return;
            }
            TapAdvance(host, s, now);
        }

        private void TapAdvance(GameHost host, Snapshot s, double now)
        {
            if (now < _nextTap || unchecked(s.Update - _lastTapUpdate) < 4) return;
            host.TapUpdates(Confirm, 2);
            _nextTap = now + 0.12;
            _lastTapUpdate = s.Update;
        }

        private static bool CheckAvatars(Snapshot s, BattleData data, BattleHudView hud, out string error, out string summary)
        {
            error = "";
            summary = "";
            var portraits = hud.Portraits;
            Debug.Log($"ffx multipart: portraits: {portraits.Describe()}");
            if (portraits.Texture == null) { error = "no portrait texture"; return false; }
            var seen = new HashSet<int>();
            int checkedCount = 0, hiddenExistFlagCount = 0;
            var names = new List<string>();
            for (int k = 0; k < hud.Bar.Model.Count; k++)
            {
                int actor = hud.Bar.Model.Rows[k].Actor;
                if (!seen.Add(actor)) continue;
                var b = data.View.Find(actor);
                if (b == null) continue;
                int cell = portraits.CellOf(actor);
                string name = data.Text != null ? data.Name(s, data.Text, actor) : actor.ToString();
                if (cell < 0 || !portraits.Ready(cell))
                {
                    error = $"CTB row battler {actor} ({name}, shown={b.Shown}, slot={b.Slot}) has no live avatar: {portraits.Describe()}";
                    return false;
                }
                checkedCount++;
                if (!b.Shown) hiddenExistFlagCount++;
                names.Add($"{name}(#{actor},shown={b.Shown})");
            }
            if (checkedCount == 0) { error = "no CTB rows checked"; return false; }
            summary = $"{checkedCount} CTB avatars ready ({hiddenExistFlagCount} with +0xdd2=0): {string.Join(", ", names)}";
            Debug.Log($"ffx multipart: {summary}");
            return true;
        }

        private bool VerifyTargets(Snapshot s, BattleData data, Ui ui, out int pickRow, out int pickActor, out string error, out string summary)
        {
            pickRow = -1; pickActor = -1; error = ""; summary = "";
            var v = data.View;
            var t = s.Menus.BattleTarget;
            if (!v.HasTargetLists) { error = "FXBV v5 target lists not available (HasTargetLists=false)"; return false; }

            var expected = new List<int>();
            var masks = t.Side == 1 ? v.MonsterTargets : v.PartyTargets;
            int count = t.Side == 1 ? v.MonsterTargetCount : v.PartyTargetCount;
            for (int k = 0; k < count; k++)
                for (int bit = 0; bit < TargetList.MaxTargetActors; bit++)
                    if ((masks[k] & (1u << bit)) != 0 && !expected.Contains(bit)) expected.Add(bit);

            var actualIds = ui.Battle.TargetIds;
            var actualNames = ui.Battle.TargetNames;
            if (actualIds.Count != expected.Count)
            {
                error = $"target list count mismatch: UI has {actualIds.Count} [{string.Join(",", actualIds)}] vs game {expected.Count} [{string.Join(",", expected)}]";
                return false;
            }
            for (int i = 0; i < expected.Count; i++)
            {
                if (actualIds[i] != expected[i])
                {
                    error = $"target list order mismatch at row {i}: UI has actor {actualIds[i]} vs game {expected[i]}";
                    return false;
                }
            }
            if (!_capturedFirst && t.Side == 1 && actualIds.Count < _minFoes)
            {
                error = $"expected at least {_minFoes} foes in target list, got {actualIds.Count}: [{string.Join(", ", actualNames)}]";
                return false;
            }

            // Pick a row to aim & hit: prefer a non-initial foe with +0xdd2==0 (e.g. Sinscale), else any non-initial foe.
            int fallbackRow = -1;
            for (int i = 0; i < actualIds.Count; i++)
            {
                int actor = actualIds[i];
                if (actor == t.Character) continue;
                if (fallbackRow < 0) fallbackRow = i;
                if (v.Find(actor) is { Shown: false }) { pickRow = i; pickActor = actor; break; }
            }
            if (pickRow < 0 && fallbackRow >= 0) { pickRow = fallbackRow; pickActor = actualIds[fallbackRow]; }
            if (pickRow < 0 && actualIds.Count > 0) { pickRow = 0; pickActor = actualIds[0]; }

            var rows = new List<string>();
            for (int i = 0; i < actualIds.Count; i++)
                rows.Add($"{i}:{actualNames[i]}(#{actualIds[i]})");
            summary = $"target list ({actualIds.Count} rows, mode={v.TargetMode}, cursor={t.Character}): {string.Join(", ", rows)}";
            Debug.Log($"ffx multipart: {summary}");
            return true;
        }

        private static void LogBattleState(string tag, Snapshot s, BattleData data, Ui ui, BattleHudView hud)
        {
            var sb = new StringBuilder();
            sb.Append($"ffx multipart [{tag}]: map={s.World.Map} ({s.World.Level}) upd={s.Update} battleActive={data.View.BattleActive} ");
            sb.Append($"targetOpen={s.Menus.BattleTarget.Open} side={s.Menus.BattleTarget.Side} char={s.Menus.BattleTarget.Character} mask=0x{s.Menus.BattleTarget.Mask:x} ");
            sb.Append($"hasLists={data.View.HasTargetLists} mode={data.View.TargetMode} P={data.View.PartyTargetCount} M={data.View.MonsterTargetCount} ");
            sb.Append("battlers=[");
            for (int i = 0; i < data.View.BattlerCount; i++)
            {
                var b = data.View.Battlers[i];
                if (i > 0) sb.Append(", ");
                string name = data.Text != null ? data.Name(s, data.Text, b.Index) : "?";
                sb.Append($"{b.Index}:{name}(shown={b.Shown},dead={b.Dead},inOrder={b.InOrder},slot={b.Slot})");
            }
            sb.Append("] uiTargets=[");
            for (int i = 0; i < ui.Battle.TargetIds.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append($"{ui.Battle.TargetIds[i]}:{ui.Battle.TargetNames[i]}");
            }
            sb.Append("] ctbRows=").Append(hud.Bar.Rows).Append(" pending=").Append(hud.Portraits.Pending);
            Debug.Log(sb.ToString());
        }

        private IEnumerator CaptureAndCheckPixels(string fileName, Snapshot s, BattleData data, BattleHudView hud, Action next)
        {
            _shotBusy = true;
            yield return new WaitForEndOfFrame();
            var portraits = hud.Portraits;
            if (portraits.Texture == null) { _shotBusy = false; Finish(false, "no portrait texture at frame end"); yield break; }
            string path = Path.Combine(_dir, fileName);
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log($"ffx multipart: saved {path}");
            string texPath = Path.Combine(_dir, $"{_label}-portraits.png");
            portraits.Save(texPath);
            Debug.Log($"ffx multipart: saved {texPath}");

            // Measure rendered pixels in every CTB battler's disc so blank/unrendered avatars cannot pass.
            var seen = new HashSet<int>();
            var activeRt = RenderTexture.active;
            int w = portraits.Width, h = portraits.Height;
            var fills = new List<string>();
            string? blankErr = null;
            try
            {
                RenderTexture.active = portraits.Texture;
                for (int k = 0; k < hud.Bar.Model.Count; k++)
                {
                    int actor = hud.Bar.Model.Rows[k].Actor;
                    if (!seen.Add(actor)) continue;
                    int cell = portraits.CellOf(actor);
                    if (cell < 0 || !portraits.Ready(cell)) { blankErr = $"actor {actor} lost ready state before readback"; break; }
                    var uv = portraits.Uv(cell);
                    int size = portraits.Size(cell);
                    if (size <= 0) { blankErr = $"actor {actor} has invalid portrait size {size}"; break; }
                    int x0 = Mathf.RoundToInt(uv.x * w), y0 = Mathf.RoundToInt(uv.y * h);
                    var copy = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
                    PortraitSelfTest.Fill fill;
                    try
                    {
                        copy.ReadPixels(new Rect(x0, y0, size, size), 0, 0);
                        fill = PortraitSelfTest.Measure(copy.GetPixels(), size, portraits.Backdrop(cell));
                    }
                    finally { Destroy(copy); }
                    string name = data.Text != null ? data.Name(s, data.Text, actor) : actor.ToString();
                    fills.Add($"{name}={fill.Share:P0}");
                    if (fill.Share < 0.02f) { blankErr = $"CTB avatar for {name} (#{actor}) rendered blank ({fill.Share:P1} fill)"; break; }
                }
            }
            finally { RenderTexture.active = activeRt; }
            Debug.Log($"ffx multipart: avatar pixel fill: {string.Join(", ", fills)}");
            yield return null;
            _shotBusy = false;
            if (blankErr != null) { Finish(false, blankErr); yield break; }
            next();
        }

        private IEnumerator CaptureThen(string fileName, BattlePortraits? portraits, Action next)
        {
            _shotBusy = true;
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_dir, fileName);
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log($"ffx multipart: saved {path}");
            if (portraits != null)
            {
                string texPath = Path.Combine(_dir, $"{_label}-portraits.png");
                portraits.Save(texPath);
                Debug.Log($"ffx multipart: saved {texPath}");
            }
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

        /// <summary>
        /// A scripted battle's message windows hold the command menu closed (lane B213): the battle's world is drawn,
        /// the command menu is not open and a message window is (with or without text), so the game's script runs
        /// instead of a command turn (a tutorial, such as Yuna's summon tutorial in Garuda <c>8,0,4</c>). Nothing
        /// here reads that script, and what follows it is the script's, not a command menu with a target list; such
        /// a battle is <see cref="Skip">skipped</see>, not run to a timeout.
        /// </summary>
        internal static bool ScriptedDialogueHoldsTheMenu(Snapshot s, bool commandMenuOpen, bool worldReady) =>
            worldReady && !commandMenuOpen && SelfTestProgress.HasOpenMessage(s);

        /// <summary>How long a scripted battle's dialogue may hold the menu closed before the check skips (5 s).</summary>
        internal const double ScriptedDialogueSeconds = 5.0;

        /// <summary>The open message windows and the menu slots, for the skip line.</summary>
        private static string Describe(Snapshot s)
        {
            var sb = new StringBuilder(96);
            sb.Append($"depth={s.Menus.BattleDepth} mainMask={s.Menus.MainMask:x} battleWindow={s.Menus.BattleWindow:x} tutorial={CutsceneSkip.TutorialActive(s)} windows:");
            bool any = false;
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State == 0) continue;
                any = true;
                sb.Append($" [{m.Window}: state {m.State}, mode {m.Mode:x}, cursor {m.Choice}, {m.Text.Length} bytes]");
            }
            if (!any) sb.Append(" none");
            return sb.ToString();
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            _phase = Phase.Done;
            if (GameHost.Instance is { } host) SetFastForward(host, false);
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(QuitSoon(pass ? 0 : 1));
        }

        /// <summary>
        /// Ends with <c>ffx selftest multipart: SKIP (...)</c> and exit status 0 (as <c>ffx selftest pose</c> does):
        /// the check did not run, nothing passed. A release check that needs this run's PASS line still fails on it.
        /// </summary>
        private void Skip(string why)
        {
            if (_finish) return;
            _finish = true;
            _phase = Phase.Done;
            if (GameHost.Instance is { } host) SetFastForward(host, false);
            Debug.Log($"ffx selftest multipart: SKIP ({why})");
            StartCoroutine(QuitSoon(0));
        }

        private IEnumerator QuitSoon(int exitCode)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(exitCode);
        }
    }
}
