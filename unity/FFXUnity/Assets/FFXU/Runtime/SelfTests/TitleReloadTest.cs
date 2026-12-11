#nullable enable
using System;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-title-reload --devsave=7</c>: Load from a title reached again after play (the owner, 2026-12-04:
    /// "Load requires the title screen or free control in the field", shown on the title).
    ///
    /// In the field the run first makes a Classic save and an Anywhere quick save, then loads each of them there, so
    /// that both books get an autosave too (the game writes <c>ffx_000</c> on a map entry, except the first one
    /// after a visit to the title). Then, four times over, it goes back to the title the way a game over does (the
    /// title's first visit, the logo, the opening, Start: the title's previous map is then the opening's, not the
    /// logo's), opens the title's own Load page and loads through FFXU's save screen: Classic slot 1, the Anywhere
    /// quick save, the Anywhere autosave, the Classic autosave. Every load must be accepted and reach the save's map
    /// with the right book active. It needs a fresh <c>--data-dir</c> and touches no other save folder.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class TitleReloadTest : MonoBehaviour
    {
        private enum Phase { Field, Saving, QuickSaving, FieldLoad, FieldLoading, ToTitle, Title, LoadPage, Loading, Loaded }
        private static readonly (bool Classic, bool Stock, string Id, string What)[] Rounds =
        {
            (true, true, "1", "Classic slot 1"),
            (false, false, "", "the Anywhere quick save"),
            (false, true, "0", "the Anywhere autosave"),
            (true, true, "0", "the Classic autosave"),
        };
        private const int Confirm = 0x1c, Down = 0xd0, StartButton = 0x30, Title = 0x17, Opening = 0x15d;
        private const int Limit = 420;
        private Phase _phase;
        private int _round, _key, _notices, _titlePrevious, _fieldLoads;
        private double _started, _at, _keyUntil, _nextTap, _controlSince;
        private bool _done, _sawOpening;
        private string _classic = "", _anywhere = "";
        private FfxGame? _game;
        private GameHost? _host;
        private readonly SelfTestProgress _stall = new("TitleReload");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-title-reload")) new GameObject("Title reload check").AddComponent<TitleReloadTest>();
        }

        private void Start()
        {
            _started = _at = Time.realtimeSinceStartupAsDouble;
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit fresh --data-dir is required"); return; }
            if (GameSettings.Arg("devsave") == null) { Finish(false, "pass --devsave=N (a save that starts in the field)"); return; }
            _classic = Path.Combine(Paths.Documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
            _anywhere = Path.Combine(Paths.Data, "anywhere");
            if (File.Exists(Path.Combine(_classic, "ffx_001")) || Directory.Exists(_anywhere))
                Finish(false, "the data folder already holds saves: use a fresh one");
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_key != 0 && now >= _keyUntil) Release();
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (_host == null)
            {
                _host = host; _game = game;
                host.Capture(this, true);   // the check owns the input, as the save round trip's does
                game.SetFocus(true);
            }
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            if (host.View.Current is not { } s) return;
            double stallLimit = _phase switch
            {
                Phase.Field => SelfTestProgress.BootStallSeconds,
                Phase.Saving or Phase.QuickSaving => 15,
                Phase.FieldLoad => 30,
                Phase.FieldLoading => 60,
                Phase.ToTitle => 30,
                Phase.Title => 90,
                Phase.LoadPage => 35,
                Phase.Loading => 60,
                _ => 60,
            };
            if (_stall.Check(now, (int)_phase, 0, stallLimit, $"the title-reload {_phase} step to finish"))
            { Finish(false, _stall.Message); return; }
            if (now - _started > GameSettings.Int("selftest-timeout", Limit))
            {
                var w = s.World;
                Finish(false, $"timed out in {_phase}, round {_round + 1}: map {w.Map:x}, control {w.PlayerControl}, battle {w.Battle}, "
                    + $"loading {w.MapLoading}, paused {w.Paused}, level shown {StateView3D.Instance?.MapLevel == w.Level}, "
                    + $"save {game.SaveAvailability}, load {game.LoadAvailability}, busy {ui.SaveBusy}, screen {ui.OwnedSaveKind}, "
                    + $"book {(game.AnywhereActive ? "Anywhere" : "Classic")}, autosaves classic {Saved(Path.Combine(_classic, "ffx_000"))} "
                    + $"anywhere {Saved(Path.Combine(_anywhere, "ffx_000"))}");
                return;
            }
            if (ui.SaveNoticeSeq != _notices)
            {
                _notices = ui.SaveNoticeSeq;
                Debug.Log($"ffx selftest: title reload: notice: {ui.SaveNotice}");
                if (_phase is Phase.Loading or Phase.FieldLoading && !ui.SaveNotice.StartsWith("Loaded", StringComparison.Ordinal))
                {
                    Finish(false, _phase == Phase.FieldLoading ? $"a load in the field was refused: {ui.SaveNotice}"
                        : $"title {_round + 1} (previous map {_titlePrevious:x}): {Rounds[_round].What} refused: {ui.SaveNotice}");
                    return;
                }
            }
            double elapsed = now - _at;
            bool field = s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && !s.World.MapChange
                && StateView3D.Instance?.MapLevel == s.World.Level;
            if (!field) _controlSince = 0; else if (_controlSince == 0) _controlSince = now;
            bool settled = field && now - _controlSince > 3 && !ui.SaveBusy;
            var round = Rounds[Math.Min(_round, Rounds.Length - 1)];
            switch (_phase)
            {
                case Phase.Field when settled && game.SaveAvailability == 1:
                    string reply = ui.SaveNow(game);
                    if (reply != "Saving…") { Finish(false, $"Save now refused: {reply}"); break; }
                    Next(Phase.Saving, now); break;
                case Phase.Saving when !ui.SaveBusy && Saved(Path.Combine(_classic, "ffx_001")):
                    ui.SaveHere(game);
                    if (!ui.SaveBusy) { Finish(false, $"the quick save did not start: {game.LastError}"); break; }
                    Next(Phase.QuickSaving, now); break;
                case Phase.QuickSaving when !ui.SaveBusy && elapsed > .5:
                    if (ui.SaveLibrary.Read().FindAll(e => !e.Stock).Count != 1) { Finish(false, "the quick save was not written"); break; }
                    Next(Phase.FieldLoad, now); break;
                // Two loads in the field (the quick save, then Classic slot 1): each map entry writes its book's autosave.
                case Phase.FieldLoad when settled && game.LoadAvailability == 1:
                    bool quick = _fieldLoads == 0;
                    var entry = ui.SaveLibrary.Read().Find(e => quick ? !e.Stock : e.Stock && e.Classic && e.Id == "1");
                    if (entry == null || !ui.LoadSave(entry)) { Finish(false, "a save made in the field is not listed"); break; }
                    Next(Phase.FieldLoading, now); break;
                case Phase.FieldLoading when settled && elapsed > 3 && game.AnywhereActive == (_fieldLoads == 0)
                    && Saved(Path.Combine(_fieldLoads == 0 ? _anywhere : _classic, "ffx_000")):
                    Debug.Log($"ffx selftest: ok   loaded {(_fieldLoads == 0 ? "the quick save" : "Classic slot 1")} in the field; its book's autosave is written");
                    Next(++_fieldLoads < 2 ? Phase.FieldLoad : Phase.ToTitle, now); break;
                case Phase.ToTitle when settled && game.SaveAvailability == 1:
                    if (!game.SavesTestHook(1)) { Finish(false, $"the title jump was not queued: {game.LastError}"); break; }
                    _sawOpening = false;
                    Next(Phase.Title, now); break;
                case Phase.Title:
                    // The opening (the campfire) ends on Start; the title itself never gets a Start from here.
                    if (s.World.Map == Opening)
                    {
                        _sawOpening = true;
                        if (now >= _nextTap) { Press(StartButton, now); _nextTap = now + .7; }
                        break;
                    }
                    if (s.World.Map != Title || game.LoadAvailability != 1 || _key != 0 || elapsed < 1) break;
                    int cursor = ui.Messages.TitleChoices.Cursor;
                    if (cursor < 0 || now < _nextTap) break;
                    if (game.AnywhereActive) { Finish(false, "the title did not go back to the Classic book"); break; }
                    _titlePrevious = s.World.PreviousMap;
                    // New Game is row 0 and Load row 1.
                    if (cursor != 1) { Press(Down, now); _nextTap = now + .6; break; }
                    Debug.Log($"ffx selftest: title reload: title {_round + 1} is idle: previous map {_titlePrevious:x}, the opening seen: {_sawOpening}");
                    Press(Confirm, now);
                    Next(Phase.LoadPage, now); break;
                case Phase.LoadPage when ui.OwnedSaveKind == 1 && elapsed > 1 && _key == 0:
                    if (!ui.OwnedSaves.SelectForTest(round.Classic, round.Stock, round.Id)) break;
                    ui.OwnedSaves.Submit();
                    if (!ui.OwnedSaves.Confirming) { Finish(false, $"{round.What}: no confirmation opened"); break; }
                    ui.OwnedSaves.Accept();
                    Next(Phase.Loading, now); break;
                case Phase.LoadPage when elapsed > 30:
                    Finish(false, $"title {_round + 1}: {round.What} was not listed on the Load page (screen {ui.OwnedSaveKind})"); break;
                case Phase.Loading when s.World.Map != Title && s.World.Map != Opening && ui.OwnedSaveKind == 0:
                    Next(Phase.Loaded, now); break;
                case Phase.Loaded when settled:
                    if (game.AnywhereActive == round.Classic)
                    { Finish(false, $"{round.What} left the {(game.AnywhereActive ? "Anywhere" : "Classic")} book active"); break; }
                    Debug.Log($"ffx selftest: ok   title {_round + 1} (previous map {_titlePrevious:x}): loaded {round.What}, map {s.World.Map}, book {(round.Classic ? "Classic" : "Anywhere")}");
                    if (++_round == Rounds.Length)
                    { Finish(true, $"{Rounds.Length} loads from titles reached after play: both books, their autosaves, a slot and a quick save"); break; }
                    Next(Phase.ToTitle, now); break;
            }
        }

        private static bool Saved(string path) => new FileInfo(path) is { Exists: true, Length: SaveLibrary.SaveSize };

        private void Press(int scan, double now)
        {
            Release();
            _game!.ScanInput(_key = scan, true);
            _keyUntil = now + .25;
        }
        private void Release() { if (_key != 0) { _game?.ScanInput(_key, false); _key = 0; } }

        private void Next(Phase phase, double now)
        {
            Debug.Log($"ffx selftest: title reload: {_phase} -> {phase} (round {_round + 1})");
            _phase = phase;
            _at = now;
        }

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            Release();
            _host?.Capture(this, false);
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} (title reload: {note})");
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
