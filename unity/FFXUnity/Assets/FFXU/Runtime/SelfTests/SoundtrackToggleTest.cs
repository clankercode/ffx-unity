// FFXU (lane B517, soundtrack-toggle): live check that the Audio page's Soundtrack row and the native switch change
// the save byte and the music bank, in play (field or battle) and with the Esc menu open.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-soundtrack-toggle --devsave=N [--battle=F,G,N] [--mute|--audio]</c>.
    /// Waits for the field (or, with <c>--battle</c>, asks for the battle and waits for it), then switches the save's
    /// soundtrack Arranged ↔ Original through the native switch (the save byte at <c>g_SaveData + 0x5ec</c> and
    /// <c>iMusicRefreshBgmType</c>) and back, logging the save value and music bank before and after; with the game
    /// held in the Esc menu it steps the Settings › Audio Soundtrack row instead and checks the row and the bank follow.
    /// Passes when each switch's answer is ok with the exact byte, the read-back save value follows, the music bank
    /// (from the game's last FMOD switch command) matches, and the Esc-menu row shows the value read from the save.
    /// </summary>
    internal sealed class SoundtrackToggleTest : MonoBehaviour
    {
        private readonly SelfTestProgress _stall = new("SoundtrackToggle");
        private readonly List<string> _failures = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-soundtrack-toggle"))
                new GameObject("Soundtrack toggle check").AddComponent<SoundtrackToggleTest>();
        }

        private IEnumerator Start()
        {
            DontDestroyOnLoad(gameObject);
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            string? battleArg = GameSettings.Arg("battle");
            var battle = AudioVolumesTest.ParseBattle(battleArg);
            if (battleArg != null && battle == null)
            {
                Finish(false, $"--battle={battleArg}: use --battle=FIELD,GROUP,FORMATION");
                yield break;
            }
            bool battleAsked = false;
            bool settled = false;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    Finish(false, "timed out waiting for the game to allow the switch");
                    yield break;
                }
                if (_stall.Check(now, "soundtrack-toggle wait", 0, SelfTestProgress.BootStallSeconds, "field or battle control"))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                var host = GameHost.Instance;
                if (battle is { } b && !battleAsked && host != null && host.Started && host.Game is { IsRunning: true } bg
                    && host.View.Current is { World: { PlayerControl: true, Battle: false, MapChange: false, SceneLoading: false } })
                {
                    battleAsked = true;
                    if (!bg.RequestBattle(b.Field, b.Group, b.Formation))
                    {
                        Finish(false, $"the battle {b.Field},{b.Group},{b.Formation} was refused: {bg.LastError}");
                        yield break;
                    }
                    Debug.Log(F("ffx soundtrack-toggle: battle {0},{1},{2} asked for", b.Field, b.Group, b.Formation));
                }
                if (host != null && host.Started && host.Game is { IsRunning: true } g && Ui.Instance?.Pause is { Warm: true }
                    && (battle != null ? host.View.Current is { World: { Battle: true } }
                        : host.View.Current is { World: { PlayerControl: true, Battle: false, MapChange: false, SceneLoading: false } }))
                {
                    yield return Wait(1.0); // let the scene's music start
                    if (g.SoundtrackState(out int _, out bool avail, out string reason) && avail)
                    {
                        settled = true;
                        break;
                    }
                    if (!avail) Debug.Log(F("ffx soundtrack-toggle: not ready yet: {0}", reason));
                }
                yield return null;
            }
            if (!settled)
            {
                Finish(false, "the soundtrack switch never became available");
                yield break;
            }
            var gameHost = GameHost.Instance!;
            var game = gameHost.Game!;
            var pause = Ui.Instance!.Pause!;
            game.SoundtrackState(out int initial, out _, out _);
            Debug.Log(F("ffx soundtrack-toggle: start map={0} battle={1} value={2} ({3}) bank={4} ({5})",
                game.State.Map, battle != null, initial, Label(initial), game.SoundtrackBank(), BankName(game.SoundtrackBank())));

            // 1. In play (the field, or the battle with --battle): switch and switch back.
            int target = initial == 1 ? 0 : 1;
            yield return ApplyPhase(game, "play", target);
            yield return ApplyPhase(game, "play", initial);

            // 2. With the Esc menu open on Settings › Audio (field only): the row reads the save, a step reaches the
            // game thread while the menu holds the game, and the row follows the save.
            if (battle == null)
            {
                pause.Open(gameHost, game, settings: true);
                pause.Options.SetCategory(OptionsPanel.AudioPage);
                yield return Wait(0.3);
                bool hasRow = pause.Options.TryRowTextForTest(OptionsPanel.AudioPage, "Soundtrack", out string rowText);
                if (!hasRow) _failures.Add("the Audio page has no Soundtrack row");
                else if (rowText != Label(initial)) _failures.Add(F("Esc-menu row read {0}, the save has {1}", rowText, Label(initial)));
                Debug.Log(F("ffx soundtrack-toggle: phase=esc-menu before row=[{0}] value={1} ({2}) bank={3} ({4})",
                    rowText, initial, Label(initial), game.SoundtrackBank(), BankName(game.SoundtrackBank())));

                int escTarget = initial == 1 ? 0 : 1;
                if (hasRow) pause.Options.FocusAndStepRowForTest(OptionsPanel.AudioPage, "Soundtrack", 1);
                bool answered = false;
                double stop = Time.realtimeSinceStartupAsDouble + 10;
                string rowNow = "";
                while (Time.realtimeSinceStartupAsDouble < stop)
                {
                    if (game.SoundtrackState(out int nowValue, out bool availNow, out _) && nowValue == escTarget && availNow
                        && pause.Options.TryRowTextForTest(OptionsPanel.AudioPage, "Soundtrack", out rowNow) && rowNow == Label(escTarget)
                        && game.SoundtrackBank() == escTarget)
                    {
                        answered = true;
                        break;
                    }
                    yield return null;
                }
                if (!answered) _failures.Add("the Esc-menu step did not reach the save, the row and the bank within 10 s");
                Debug.Log(F("ffx soundtrack-toggle: phase=esc-menu after row=[{0}] value={1} ({2}) bank={3} ({4}) answered={5}",
                    rowNow, escTarget, Label(escTarget), game.SoundtrackBank(), BankName(game.SoundtrackBank()), answered));

                // Put the initial value back through the same row.
                if (hasRow) pause.Options.FocusAndStepRowForTest(OptionsPanel.AudioPage, "Soundtrack", 1);
                stop = Time.realtimeSinceStartupAsDouble + 10;
                while (Time.realtimeSinceStartupAsDouble < stop)
                {
                    if (game.SoundtrackState(out int nowValue, out _, out _) && nowValue == initial && game.SoundtrackBank() == initial) break;
                    yield return null;
                }
                pause.Resume();
                yield return Wait(0.3);
            }

            game.SoundtrackState(out int finalValue, out bool finalAvail, out _);
            int finalBank = game.SoundtrackBank();
            if (finalValue != initial || finalBank != initial || !finalAvail)
                _failures.Add(F("final state value={0} ({1}) available={2} bank={3} ({4}), wanted {5} ({6})",
                    finalValue, Label(finalValue), finalAvail, finalBank, BankName(finalBank), initial, Label(initial)));
            Debug.Log(F("ffx soundtrack-toggle: end map={0} battle={1} value={2} ({3}) bank={4} ({5})",
                game.State.Map, battle != null, finalValue, Label(finalValue), finalBank, BankName(finalBank)));
            Finish(_failures.Count == 0, _failures.Count == 0
                ? F("initial={0} switched to {1} and back; save byte and music bank follow (battle={2})", initial, target, battle != null)
                : string.Join("; ", _failures));
        }

        private IEnumerator ApplyPhase(FfxGame game, string phase, int want)
        {
            game.SoundtrackState(out int before, out bool avail, out string reason);
            int bankBefore = game.SoundtrackBank();
            if (!avail)
            {
                _failures.Add(F("{0}: refused before the switch ({1})", phase, reason));
                yield break;
            }
            long ticket = game.SoundtrackApply(want != 0);
            if (ticket <= 0)
            {
                _failures.Add(F("{0}: switch to {1} refused: {2}", phase, Label(want), game.LastError));
                yield break;
            }
            bool ok = false;
            int saveByte = -1;
            string error = "";
            FfxGame.GrantState st = FfxGame.GrantState.Pending;
            double stop = Time.realtimeSinceStartupAsDouble + 10;
            while (st == FfxGame.GrantState.Pending && Time.realtimeSinceStartupAsDouble < stop)
            {
                st = game.SoundtrackResult(ticket, out ok, out saveByte, out error);
                if (st == FfxGame.GrantState.Pending) yield return null;
            }
            if (st != FfxGame.GrantState.Done)
            {
                _failures.Add(F("{0}: switch to {1} got {2} ({3})", phase, Label(want), st, error));
                yield break;
            }
            if (!ok)
            {
                _failures.Add(F("{0}: switch to {1} answered: {2}", phase, Label(want), error));
                yield break;
            }
            if (saveByte != want) _failures.Add(F("{0}: answer save_byte={1}, wanted {2}", phase, saveByte, want));
            // The game's audio queue runs the bank switch on a following frame.
            stop = Time.realtimeSinceStartupAsDouble + 4;
            while (game.SoundtrackBank() != want && Time.realtimeSinceStartupAsDouble < stop) yield return null;
            yield return Wait(0.3);
            game.SoundtrackState(out int after, out bool availAfter, out string reasonAfter);
            int bankAfter = game.SoundtrackBank();
            Debug.Log(F("ffx soundtrack-toggle: phase={0} want={1} ({2}) before value={3} ({4}) bank={5} ({6}) after value={7} ({8}) bank={9} ({10}) save_byte={11} available={12}",
                phase, want, Label(want), before, Label(before), bankBefore, BankName(bankBefore),
                after, Label(after), bankAfter, BankName(bankAfter), saveByte, availAfter));
            if (after != want) _failures.Add(F("{0}: save value after {1} ({2}), wanted {3} ({4})", phase, after, Label(after), want, Label(want)));
            if (!availAfter) _failures.Add(F("{0}: refused after the switch ({1})", phase, reasonAfter));
            if (bankAfter != want) _failures.Add(F("{0}: music bank after {1} ({2}), wanted {3} ({4})", phase, bankAfter, BankName(bankAfter), want, BankName(want)));
        }

        private static string Label(int value) => value == 1 ? "Original" : "Arranged";

        private static string BankName(int bank) => bank == 0 ? "arranged" : bank == 1 ? "original" : "none";

        private static IEnumerator Wait(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private static string F(string fmt, params object[] args) => string.Format(CultureInfo.InvariantCulture, fmt, args);

        private void Finish(bool pass, string detail)
        {
            Debug.Log($"ffx soundtrack-toggle: {(pass ? "PASS" : "FAIL")}: {detail}");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
