#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B374 (yojimbo-pay): the battle gil entry live
    /// (<c>--selftest-gil --devsave=109 --battle=34,0,0 --party=01000405ff020306 [--gil-shots=DIR] [--gil-no-bribe] [--gil-start=ROUND]</c>).
    /// The non-Yuna party tries Special › Bribe once (100 gil by the panel's ▲ and its Bribe button); Yuna summons
    /// Yojimbo; on his turns, in order: a stray Enter at 0 gil must be held back (the owner's bug: Yojimbo left), then
    /// Up + Enter pays 1 (keyboard), then the panel's ▲ buttons and Pay pay a mid amount (mouse), then Max and Pay pay
    /// the most. Each amount is checked against the gil the game took. Pictures of each step go to the shot folder.
    /// </summary>
    [DefaultExecutionOrder(215)]
    internal sealed class GilSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8, Down = 0xd0, DefendKey = 0x2f;
        private const int Yuna = 1;
        private enum Round { Bribe, Stray, Keys, Mouse, Max, Done }

        private readonly SelfTestInput _input = new("GilSelfTestKb", "GilSelfTestPad");
        private Round _round = Round.Bribe;
        private (long Played, long Dropped, long Asks) _cs0; // lane B476: the cursor sound hook when a walk was asked
        private int _csTaps, _csClicks;
        private int _phase;
        private double _started, _phaseAt, _nextTap, _lastRequest;
        private uint _tapAt;
        private string _menuSeen = "";
        private string? _shotDir;
        private string _battle = "34,0,0", _party = "01000405ff020306";
        private int _bribeTried, _bribeMisses; // characters (bits) that had no Bribe, and how many
        private bool _bribeOk, _bribeSkipped;
        private int _expected = -1, _target;
        private uint _gilBefore;
        private string _waitingFor = "";
        private int _heldBefore;
        private bool _done, _shotBusy;
        private int _shots;
        private readonly System.Text.StringBuilder _results = new();
        private bool _allOk = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-gil"))
                new GameObject("Gil entry check").AddComponent<GilSelfTest>();
        }

        private void Awake()
        {
            var dir = GameSettings.Arg("gil-shots");
            _shotDir = dir == null ? null : Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            if (_shotDir != null) Directory.CreateDirectory(_shotDir);
            _battle = GameSettings.Arg("battle") ?? _battle;
            _party = GameSettings.Arg("party") ?? _party;
            if (GameSettings.Flag("gil-no-bribe")) { _bribeSkipped = true; _round = Round.Stray; }
            // --gil-start=<round>: begin at one round (Stray, Keys, Mouse, Max), the earlier ones not run
            if (Enum.TryParse(GameSettings.Arg("gil-start") ?? "", true, out Round start) && start > Round.Bribe && start < Round.Done)
            {
                _bribeSkipped = true;
                _round = start;
            }
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void OnDestroy() => _input.ReleaseKeys();

        private void LateUpdate()
        {
            if (_done || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 270))
            {
                Finish(false, $"timed out in round {_round} phase {_phase} ({_waitingFor})");
                return;
            }
            var s = host.View.Current;
            if (host.Game is not { } game || s == null) return;

            if (_expected >= 0)
            {
                // waiting for the proof of a payment: it comes with Yojimbo's next Pay entry, so the battle's menus
                // are still walked (to Pay on his next turn), and nothing else is pressed in an open entry
                if (CheckPaid(s, now)) return;
                if (now - _waitLog > 2.0)
                {
                    _waitLog = now;
                    var wm = s.Menus;
                    var wd = BattleData.Shared;
                    Debug.Log($"ffx selftest gil: waiting ({_waitingFor}) {now - _phaseAt:0.0} s: battle {s.World.Battle} window {wm.BattleWindow}"
                        + $" chr {wm.BattleCharacter} depth {wm.BattleDepth} cursor {wm.BattleCursor} rows {wm.BattleIds.Length / 2}"
                        + $" acting {wd.View.ActingActor} list {wd.View.List.Open}/0x{wd.View.List.Window:x} gil {wd.GilOpen}/{wd.Gil.Owned}"
                        + $" target {wm.BattleTarget.Open} save {s.Save.Gil}");
                }
                if (!s.World.Battle || BattleData.Shared.GilOpen) return;
                Menu(host, s, now);
                return;
            }
            if (!s.World.Battle) { Field(game, s, now); return; }
            _inBattle = true;

            var data = BattleData.Shared;
            var panel = Ui.Instance?.Battle?.Gil;
            if (data.GilOpen && panel != null && panel.Open) { Gil(host, s, data.Gil, panel, now); return; }
            if (_phase != 0 && now - _phaseAt > 1.0) _phase = 0; // the window closed under a round's step
            Menu(host, s, now);
        }

        // ---- the field: a developer-save battle with Yuna first ----
        private void Field(FfxGame game, Snapshot s, double now)
        {
            foreach (var line in RequestAnswers.Take(game.RequestResults)) Debug.Log("ffx selftest gil: request result: " + line);
            if (_inBattle)
            {
                // a battle ended under a round (Yojimbo won it, or the foes did): the room takes no second battle
                // request, so the developer save is loaded again first
                _inBattle = false;
                int save = GameSettings.Int("devsave", 109);
                bool asked = game.RequestDevSave(save);
                _lastRequest = now;
                Debug.Log($"ffx selftest gil: battle over (round {_round}); developer save {save} again: {(asked ? "queued" : game.LastError)}");
                return;
            }
            // a battle request waits up to 600 updates and a new one replaces it: ask again only after that
            // after a developer-save reload the room may not hand control back (its placed actors run on): ask anyway
            if (now < _lastRequest + 25.0 || !s.World.PlayerControl && now < _lastRequest + 35.0) return;
            _lastRequest = now;
            if (_party.Length == 16)
            {
                var party = new byte[8];
                for (int i = 0; i < 8; i++)
                    party[i] = byte.Parse(_party.AsSpan(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                game.SetBattleParty(party);
            }
            var parts = _battle.Split(',');
            if (parts.Length == 3)
            {
                bool asked = game.RequestBattle(int.Parse(parts[0], CultureInfo.InvariantCulture),
                    int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture));
                Debug.Log($"ffx selftest gil: requested battle {_battle} party {_party} (round {_round}, gil {s.Save.Gil}): "
                    + (asked ? "queued" : "refused: " + game.LastError));
            }
        }

        // ---- the command menus: Bribe by the others, Summon › Yojimbo by Yuna, Pay on his turns ----
        private void Menu(GameHost host, Snapshot s, double now)
        {
            var m = s.Menus;
            if (m.BattleWindow == 0 || BattleData.Shared.View.ActingActor != BattleView.NoActor) return;
            if (now < _nextTap || unchecked(s.Update - _tapAt) < 10) return;
            if (m.BattleTarget.Open) { Press(host, s, now, Confirm, true); return; }
            int count = m.BattleIds.Length / 2;
            if (count == 0) return;
            int chr = m.BattleCharacter;
            Trace(s, chr, m.BattleDepth);
            bool bribePending = _round == Round.Bribe;
            int want = Row(s, "Pay");
            if (want < 0 && bribePending) want = Row(s, "Bribe");
            if (want < 0 && chr != Yuna && bribePending && (_bribeTried & (1 << (chr & 31))) == 0)
            {
                want = Row(s, "Special");
                if (want < 0 || m.BattleDepth > 0)
                {
                    // this character has no Bribe: back out (Defend below)
                    _bribeTried |= 1 << (chr & 31);
                    if (++_bribeMisses >= 2)
                    {
                        _bribeSkipped = true;
                        _round = Round.Stray;
                        Note("bribe: no front-line character has Special › Bribe in this save (not reachable)");
                    }
                    if (m.BattleDepth > 0) { Press(host, s, now, Cancel, false); return; }
                    want = -1;
                }
            }
            if (want < 0 && !bribePending && _round != Round.Done) want = Row(s, "Yojimbo");
            if (want < 0 && chr == Yuna && !bribePending && _round != Round.Done) want = Row(s, "Summon");
            if (want < 0 && m.BattleDepth > 0) { Press(host, s, now, Cancel, false); return; }
            if (want < 0) want = Row(s, "Defend");
            // no Defend row (Wakka, Lulu): Triangle passes the turn, so no Attack ends the battle before Yojimbo
            if (want < 0) { Press(host, s, now, DefendKey, false); return; }
            int press = m.BattleCursor == want ? Confirm : m.BattleCursor < want ? Down : Up;
            Press(host, s, now, press, press == Confirm);
        }

        private void Press(GameHost host, Snapshot s, double now, int scan, bool settle)
        {
            var m = s.Menus;
            string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}/{m.BattleIds.Length}";
            bool settled = seen == _menuSeen;
            _menuSeen = seen;
            _nextTap = now + 0.35;
            if (settle && !settled) return;
            if (_expected >= 0) Debug.Log($"ffx selftest gil: press 0x{scan:x2} while waiting (menu {seen})");
            host.TapUpdates(scan, 1);
            _tapAt = s.Update;
        }

        /// <summary>Logs the rows each time the menu (character, depth, rows) changes: what the walk chose from.</summary>
        private void Trace(Snapshot s, int chr, int depth)
        {
            var text = BattleData.Shared.Text;
            if (text == null) return;
            var ids = s.Menus.BattleIds;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < ids.Length / 2; i++)
            {
                int id = ids[2 * i] | (ids[2 * i + 1] << 8);
                if (id != 0xffff) sb.Append(BattleMenuView.RowName(s, text, id)).Append('|');
            }
            string sig = $"chr {chr} depth {depth}: {sb}";
            if (sig == _traced) return;
            _traced = sig;
            Debug.Log($"ffx selftest gil: menu {sig} (round {_round}, gil {s.Save.Gil})");
            if (chr == Yuna && depth == 0 && !_yunaShot) { _yunaShot = true; Shot("yuna-menu"); }
        }
        private string _traced = "";
        private bool _inBattle, _sawClose;
        private bool _yunaShot;
        private double _waitLog;
        private bool _released;

        private static int Row(Snapshot s, string name)
        {
            var text = BattleData.Shared.Text;
            if (text == null) return -1;
            var ids = s.Menus.BattleIds;
            for (int i = 0; i < ids.Length / 2; i++)
            {
                int id = ids[2 * i] | (ids[2 * i + 1] << 8);
                if (id == 0xffff) continue;
                if (string.Equals(BattleMenuView.RowName(s, text, id), name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        // ---- the gil entry ----
        private void Gil(GameHost host, Snapshot s, in GilEntry e, GilPanel panel, double now)
        {
            if (_phase == 0) { _phase = 1; _phaseAt = now; Debug.Log($"ffx selftest gil: entry open window 0x{e.Window:x} command 0x{e.Command:x} places {e.Places} owned {e.Owned} most {e.Most} amount {e.Amount} (round {_round})"); }
            double since = now - _phaseAt;
            switch (_round)
            {
                case Round.Bribe:
                    if (e.Window != GilEntry.WindowBribe) { Fail($"bribe round met window 0x{e.Window:x}"); return; }
                    MouseRound(s, e, panel, now, since, Math.Min(100, Math.Max(1, e.Most)), "bribe");
                    break;
                case Round.Stray:
                    if (_phase == 1)
                    {
                        if (since < 0.6) return;
                        Shot("pay-open-0");
                        if (e.Amount != 0) { Fail($"the entry opened at {e.Amount}, not 0"); return; }
                        _heldBefore = BattleMenuView.GilConfirmsHeld;
                        _input.Press(Key.Enter);
                        Next(now);
                    }
                    else if (_phase == 2) { if (since > 0.1) { _input.ReleaseKeys(); Next(now); } }
                    else if (_phase == 3 && since > 1.0)
                    {
                        bool held = BattleMenuView.GilConfirmsHeld > _heldBefore;
                        Check(held && e.Amount == 0, $"stray Enter at 0 held back (held {BattleMenuView.GilConfirmsHeld - _heldBefore}, entry still open at {e.Amount})");
                        Shot("pay-stray-held");
                        _round = Round.Keys;
                        _phase = 1; _phaseAt = now;
                    }
                    break;
                case Round.Keys:
                    if (_phase == 1 && since > 0.3) { _input.Press(Key.UpArrow); Next(now); }
                    else if (_phase == 2 && since > 0.1) { _input.ReleaseKeys(); Next(now); }
                    else if (_phase == 3 && since > 0.6)
                    {
                        if (e.Amount != 1) { Fail($"Up at 0 left {e.Amount}, not 1"); return; }
                        Shot("pay-keys-1");
                        Expect(s, 1, "keys");
                        _input.Press(Key.Enter);
                        Next(now);
                    }
                    else if (_phase == 4 && since > 0.1) { _input.ReleaseKeys(); _phase = 5; }
                    break;
                case Round.Mouse:
                {
                    int mid = e.Most >= 2468 ? 1234 : Math.Max(2, e.Most / 2);
                    MouseRound(s, e, panel, now, since, Math.Min(mid, e.Cap), "mouse");
                    break;
                }
                case Round.Max:
                    MouseRound(s, e, panel, now, since, e.Cap, "max");
                    break;
                default:
                    break;
            }
        }

        /// <summary>Sets <paramref name="target"/> with the panel (▲ per digit, or Max), waits, pictures it, clicks the confirm button.</summary>
        private void MouseRound(Snapshot s, in GilEntry e, GilPanel panel, double now, double since, int target, string name)
        {
            if (_phase == 1)
            {
                if (since < 0.6) return;
                Shot(name + "-open");
                _target = target;
                _cs0 = GameHost.Instance!.Game!.CursorSoundStats();
                _csTaps = GilPanel.WalkTaps;
                _csClicks = 0;
                if (name == "max") { SelfTestInput.SendPointer(panel.MaxButton, true, "mouse"); _csClicks = 1; }
                else
                    for (int place = e.Places - 1; place >= 0; place--)
                        for (int k = GilEntry.DigitOf(target, place); k > 0; k--)
                        {
                            SelfTestInput.SendPointer(panel.UpButton(place), true, "mouse");
                            _csClicks++;
                        }
                Debug.Log($"ffx selftest gil: {name}: clicked for {target} (panel target {panel.Target})");
                Next(now);
            }
            else if (_phase == 2)
            {
                if (e.Amount == _target && panel.Target < 0)
                {
                    Shot(name + "-set");
                    WalkSounds(name, target);
                    Expect(s, _target, name);
                    SelfTestInput.SendPointer(panel.ConfirmButton, true, "mouse");
                    _phase = 3;
                }
                else if (since > 20) Fail($"{name}: the walk stopped at {e.Amount}, wanted {_target} (panel target {panel.Target})");
            }
        }

        /// <summary>
        /// Lane B476 review: the cursor sound hook's counters over the walk just made. One walk of the player's
        /// sounds once: the click for Max is one walk of many taps, and each click of the other rounds is a move.
        /// </summary>
        private void WalkSounds(string name, int target)
        {
            var cs = GameHost.Instance!.Game!.CursorSoundStats();
            if (cs.Played < 0) return; // a plug-in without the hook
            int taps = GilPanel.WalkTaps - _csTaps;
            long played = cs.Played - _cs0.Played, dropped = cs.Dropped - _cs0.Dropped, asks = cs.Asks - _cs0.Asks;
            bool ok = taps == 0 || (name == "max" ? played == 1 : played >= 1 && played <= _csClicks);
            Check(ok, $"{name}: walk to {target}: {_csClicks} click(s), {taps} taps; cursor sounds played {played}, "
                + $"dropped {dropped}, quiet windows {asks}");
        }

        private void Next(double now) { _phase++; _phaseAt = now; }

        private void Expect(Snapshot s, int amount, string what)
        {
            _expected = amount;
            // the gil the game holds in battle is the entry's own Owned (the save's gil is written back only at the end)
            var open = BattleData.Shared.Gil;
            _gilBefore = BattleData.Shared.GilOpen && open.Valid ? (uint)open.Owned : s.Save.Gil;
            _waitingFor = what;
            _released = false;
            _phaseAt = Time.realtimeSinceStartupAsDouble;
        }

        /// <summary>After a Confirm: the entry closes and the game takes exactly the amount that was shown.</summary>
        /// <returns>True once the payment is judged (or the run has failed).</returns>
        private bool CheckPaid(Snapshot s, double now)
        {
            if (now - _phaseAt > 0.1 && !_released) { _input.ReleaseKeys(); _released = true; }
            var data = BattleData.Shared;
            double since = now - _phaseAt;
            // Confirm closes the entry. The proof is the next entry's Owned (Yojimbo's next turn) or, after the battle,
            // the save's gil; the entry still open at the same Owned 3 s on means Confirm was not taken.
            if (since < 0.5) return false;
            if (data.GilOpen && data.Gil.Valid && data.Gil.Owned == _gilBefore)
            {
                if (since > 3.0 && !_sawClose) { Fail($"{_waitingFor}: Confirm sent, the entry is still open"); return true; }
                return false;
            }
            if (!data.GilOpen) _sawClose = true;
            uint gil;
            string via;
            if (data.GilOpen && data.Gil.Valid) { gil = (uint)data.Gil.Owned; via = "next entry's gil held"; }
            else if (!s.World.Battle && s.Save.Gil != _gilBefore)
            {
                // the battle ended on this payment (Yojimbo won it): the save's gil less the gil the battle paid out
                uint won = s.Menus.BattleEnd.GilWon;
                gil = s.Save.Gil >= won ? s.Save.Gil - won : 0;
                via = $"save gil after the battle, less {won} won";
            }
            else if (since > 60) { Fail($"{_waitingFor}: no entry and no battle end 60 s after Confirm"); return true; }
            else return false;
            _sawClose = false;
            long paid = (long)_gilBefore - gil;
            Check(paid == _expected, $"{_waitingFor}: shown {_expected}, the game took {paid} ({_gilBefore} → {gil}, {via}); panel confirms {GilPanel.Confirms}, last {GilPanel.LastConfirmedAmount}");
            Shot(_waitingFor + "-after");
            _expected = -1;
            _phase = 0;
            _round = _round switch
            {
                Round.Bribe => Round.Stray,
                Round.Keys => Round.Mouse,
                Round.Mouse => Round.Max,
                _ => Round.Done,
            };
            if (_waitingFor == "bribe") _bribeOk = paid == 100 || paid > 0;
            var cs = GameHost.Instance!.Game!.CursorSoundStats();
            if (_round == Round.Done)
                Finish(_allOk, $"bribe {(_bribeSkipped ? "not reachable" : _bribeOk ? "ok" : "FAIL")}; refused {GilPanel.RefusedConfirms}, walk taps {GilPanel.WalkTaps}, cursor sounds played {cs.Played}, dropped {cs.Dropped}, "
                    + $"quiet windows {cs.Asks}, held {BattleMenuView.GilConfirmsHeld}");
            return true;
        }

        private void Check(bool ok, string what)
        {
            if (!ok) _allOk = false;
            Note((ok ? "PASS " : "FAIL ") + what);
        }

        private void Note(string line)
        {
            _results.AppendLine(line);
            Debug.Log("ffx selftest gil: " + line);
        }

        private void Fail(string why) { Check(false, why); Finish(false, why); }

        private void Shot(string name)
        {
            if (_shotDir == null || _shotBusy) return;
            StartCoroutine(SaveShot(Path.Combine(_shotDir, $"gil-{_shots++:D2}-{name}.png")));
        }

        private IEnumerator SaveShot(string path)
        {
            _shotBusy = true;
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex != null)
            {
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Destroy(tex);
                Debug.Log($"ffx selftest gil: shot {path}");
            }
            _shotBusy = false;
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            _input.ReleaseKeys();
            Debug.Log($"ffx selftest gil: {(ok ? "PASS" : "FAIL")} — {detail}\n{_results}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
