#nullable enable
using System;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The Esc menu's Saves page (lane B14, addendum 2), driven with the menu's own presses
    /// (<see cref="PauseView.HandleOpenInput"/>, what the keys and the pad give it).
    ///
    /// <c>--selftest-saves-menu --devsave=7</c>, in the field: the quick save key (its notice carries the save's
    /// picture); Esc → Saves → Quick save → Keep as a save (byte for byte, with its sidecar and picture, in the
    /// Anywhere book) → Load it (nothing changed: no extra save). Then, after a few seconds of play, the same load
    /// again: the confirmation says the progress is kept, and a quick save "Before loading Save 1" is there afterwards.
    ///
    /// With <c>--battle=3,0,0</c> the run goes on into a battle: the key and the page refuse to save or load with the
    /// reason ("Not in battle"), and Keep as a save, Rename and Delete still work there. The pure-run setting hides
    /// Quick save and Keep, never Load.
    ///
    /// <c>--selftest-saves-menu=quit --devsave=7</c>: the Quit page's "Quick save and quit" row writes a quick save and
    /// ends the run.
    ///
    /// <c>--selftest-saves-menu=note --devsave=7</c> (lane B473) stops after Keep as a save, gives the kept save a note
    /// and takes pictures of the box and of the note under the name and in the details.
    /// Pictures go to <c>selftest-shots/</c> in the data folder (a fresh one: the run refuses a folder with saves).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class SavesMenuTest : MonoBehaviour
    {
        private enum Phase
        {
            Field, KeySaving, Play, Home, Page, MenuSaving, Keep, Keeping, LoadKept, Loading, Play2, Home2, Page2, Ask2, Prompt2, Loading2,
            BattleAsk, BattleWait, BattleHome, BattlePage, BattleShot, BattleKeep, BattleKeeping, BattleRename, BattleRenameAccept, BattleRenaming,
            Pure, BattleDelete, BattleDeleting, BattleQuit,
            QuitHome, QuitPage, QuitAsked,
            Note, NoteAccept, Noted, NoteShot,
        }
        private const int Limit = 420;

        /// <summary>How long a step may go without moving on before the check fails and says where (RULES: a check
        /// that presses stops when it is stuck). Steps on the menu alone have a few seconds; steps that wait for the
        /// game itself (the boot into the field, play, a map load, a battle starting, the quit) have what that takes.
        /// The picture holds count from their end (their <c>_at</c> is moved past the hold).</summary>
        private static double StepLimit(Phase phase) => phase switch
        {
            Phase.Field => 150,                         // the boot and the developer save's map load
            Phase.KeySaving or Phase.MenuSaving or Phase.Keeping or Phase.BattleKeeping or Phase.BattleRenaming
                or Phase.BattleDeleting or Phase.Noted => 8,  // a write on a worker and the list read again
            Phase.Play or Phase.Play2 => 25,            // seconds of play (Play2: up to 20 s for it to count)
            Phase.Loading or Phase.Loading2 => 60,      // a load: the map, then control
            Phase.BattleAsk => 30,                      // settled control before the battle is asked
            Phase.BattleWait => 45,                     // the battle's map and its commands
            Phase.Prompt2 or Phase.BattleRenameAccept or Phase.NoteAccept => 56,  // a 50 s picture hold, then the press
            Phase.QuitAsked => 135,                     // the save, then the quit (its own 130 s check)
            _ => 5,
        };
        private Phase _phase;
        private bool _done, _quit, _battle, _note;
        private int _notices;
        private double _started, _at, _controlSince;
        private float _slowestFrame, _slowestBefore;
        private string _anywhere = "", _classic = "", _quickId = "", _undoId = "";
        private FfxGame? _game;
        private GameHost? _host;
        private Ui? _ui;
        private readonly SelfTestProgress _stall = new("SavesMenu");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-saves-menu") || GameSettings.Arg("selftest-saves-menu") != null)
                new GameObject("Saves menu check").AddComponent<SavesMenuTest>();
        }

        private void Start()
        {
            _started = _at = Time.realtimeSinceStartupAsDouble;
            string mode = GameSettings.Arg("selftest-saves-menu") ?? "";
            _quit = mode == "quit";
            _battle = GameSettings.Arg("battle") != null;
            _note = mode == "note";
            _anywhere = Path.Combine(Paths.Data, "anywhere");
            _classic = Path.Combine(Paths.Documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
            Application.quitting += OnQuitting;
            if (mode.Length != 0 && !_quit && !_note) Finish(false, "use --selftest-saves-menu, --selftest-saves-menu=quit or --selftest-saves-menu=note");
            else if (GameSettings.Arg("data-dir") == null) Finish(false, "an explicit --data-dir is required");
            else if (GameSettings.Arg("devsave") == null) Finish(false, "pass --devsave=N (a save that starts in the field)");
            else if (Directory.Exists(_anywhere) || File.Exists(Path.Combine(_classic, "ffx_001")))
                Finish(false, "the data folder already holds saves: use a fresh one");
        }

        private void OnDestroy() => Application.quitting -= OnQuitting;

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (_host == null)
            {
                _host = host; _game = game; _ui = ui;
                host.Capture(this, true);   // the check owns the input, as the save round trip's does
                game.SetFocus(true);
            }
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            if (host.View.Current is not { } s) return;
            var page = ui.OwnedSaves;
            if (now - _started > GameSettings.Int("selftest-timeout", Limit))
            {
                var w = s.World;
                Finish(false, $"timed out in {_phase}: map {w.Map:x}, control {w.PlayerControl}, battle {w.Battle}, loading {w.MapLoading}, "
                    + $"save {game.SaveAvailability}, load {game.LoadAvailability}, busy {ui.SaveBusy}, menu {ui.Pause.Screen}, "
                    + $"page listed {page.Listed} classic {page.ClassicBook} quick {page.QuickCount} slots {page.SlotCount} zone {page.ZoneName}, "
                    + $"selected {page.Selected?.Label}, status '{page.Status}', notice '{ui.SaveNotice}'");
                return;
            }
            double stepLimit = StepLimit(_phase);
            if (_stall.CheckElapsed(now - _at, (int)_phase, stepLimit, () =>
            {
                var w = s.World;
                return $"the saves-menu {_phase} step to finish (map {w.Map:x}, control {w.PlayerControl}, battle {w.Battle}, "
                    + $"loading {w.MapLoading}, save {game.SaveAvailability}, load {game.LoadAvailability}, busy {ui.SaveBusy}, "
                    + $"menu {ui.Pause.Screen}, page listed {page.Listed} zone {page.ZoneName}, selected {page.Selected?.Label}, "
                    + $"status '{page.Status}', notice '{ui.SaveNotice}')";
            }))
            {
                Finish(false, _stall.Message);
                return;
            }
            if (ui.SaveNoticeSeq != _notices)
            {
                _notices = ui.SaveNoticeSeq;
                Debug.Log($"ffx selftest: saves menu: notice: {ui.SaveNotice}");
            }
            double elapsed = now - _at;
            bool field = s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && !s.World.MapChange
                && StateView3D.Instance?.MapLevel == s.World.Level;
            if (!field) _controlSince = 0; else if (_controlSince == 0) _controlSince = now;
            bool settled = field && now - _controlSince > 3 && !ui.SaveBusy;
            // the frames of plain play, to read the frames of a save against
            if (_phase == Phase.Field && field && now - _controlSince > 1) _slowestBefore = Math.Max(_slowestBefore, Time.unscaledDeltaTime);
            switch (_phase)
            {
                // ---- the field ----
                case Phase.Field when settled && game.SaveAvailability == 1 && ui.Pause.Warm:
                    if (!ui.UnsavedProgress) { Fail("a session with no save yet has nothing unsaved"); break; }
                    if (ui.Pause.CanQuickSave == null || !ui.Pause.CanQuickSave()) { Fail("the Quit page has no quick save in the field"); break; }
                    if (_quit) { ui.Pause.Open(host, game, false); Next(Phase.QuitHome, now); break; }
                    ui.QuickSaveKey(game);
                    if (!ui.SaveBusy) { Fail($"the quick save key did not save in the field: {ui.SaveNotice}"); break; }
                    Next(Phase.KeySaving, now); break;
                case Phase.KeySaving:
                    _slowestFrame = Math.Max(_slowestFrame, Time.unscaledDeltaTime);
                    if (ui.SaveBusy) break;
                    if (ui.SaveNotice != "Quick saved: Q-1" || !ui.SaveNoticeShown) { Fail($"the quick save key gave no notice (last: {ui.SaveNotice})"); break; }
                    if (!ui.SaveNoticeHasPicture) { Fail("the quick save's notice has no picture"); break; }
                    if (Quicks().Length != 1) { Fail($"{Quicks().Length} quick saves after the key, not 1"); break; }
                    Debug.Log($"ffx selftest: ok   the quick save key: a notice with the save's picture; slowest frame while saving "
                        + $"{_slowestFrame * 1000:F1} ms (in the seconds of play before: {_slowestBefore * 1000:F1} ms)");
                    Shot("saves-menu-quick-toast");
                    Next(Phase.Play, now); break;
                case Phase.Play when settled && elapsed > 4:
                    if (!ui.UnsavedProgress) { Fail("four seconds of play after a save count as nothing unsaved"); break; }
                    ui.Pause.Open(host, game, false);
                    Next(Phase.Home, now); break;
                case Phase.Home when ui.Pause.Blocking && elapsed > .5:
                case Phase.Home2 when ui.Pause.Blocking && elapsed > .5:
                case Phase.BattleHome when ui.Pause.Blocking && elapsed > .5:
                    if (!OpenSavesRow(ui)) break;
                    Next(_phase == Phase.Home ? Phase.Page : _phase == Phase.Home2 ? Phase.Page2 : Phase.BattlePage, now); break;
                case Phase.Page when page.Listed && elapsed > .7:
                    if (!page.MenuMode || page.ClassicBook == game.AnywhereActive) { Fail("the page did not open on the active book"); break; }
                    if (page.LastSavedText != "Last saved less than a minute ago (quick save Q-1)") { Fail($"the last-saved line: '{page.LastSavedText}'"); break; }
                    if (!Button(page, 5, "Quick save", true) || !Button(page, 6, "Load the latest quick save", true)) break;
                    Keys(ui, up: true);
                    if (page.ZoneName != "Bar") { Fail($"Up from the first save did not reach the action bar (zone {page.ZoneName})"); break; }
                    Keys(ui, confirm: true);
                    if (!ui.SaveBusy) { Fail($"the page's Quick save did not start: {page.Status}"); break; }
                    Next(Phase.MenuSaving, now); break;
                case Phase.MenuSaving when !ui.SaveBusy && page.Listed && elapsed > 1.5:
                    if (page.ClassicBook || page.QuickCount != 2 || page.Selected is not { Stock: false, sequence: 2 } made || page.Status != "Quick saved: Q-2")
                    { Fail($"after Quick save: classic {page.ClassicBook}, {page.QuickCount} quick saves, selected {page.Selected?.Label} ({page.Selected?.ShortName}), status '{page.Status}'"); break; }
                    if (Quicks()[0] != made.Id) { Fail("the highlighted row is not the quick save just made"); break; }
                    if (ui.SaveNotice != "Quick saved: Q-2" || !ui.SaveNoticeShown || !ui.SaveNoticeHasPicture)
                    { Fail($"the page's Quick save showed no toast with its picture (notice '{ui.SaveNotice}', shown {ui.SaveNoticeShown})"); break; }
                    if (!page.PanelBounds.Contains(ui.SaveNoticeBounds.min) || !page.PanelBounds.Contains(ui.SaveNoticeBounds.max))
                    { Fail($"the page's toast {ui.SaveNoticeBounds} is not inside its panel {page.PanelBounds}"); break; }
                    _quickId = made.Id;
                    Debug.Log("ffx selftest: ok   Esc → Saves → Quick save: written with the game held, highlighted in the Anywhere book, and the toast with its picture");
                    Shot("saves-menu-field");
                    Next(Phase.Keep, now); break;
                case Phase.Keep when elapsed > .7:
                    Keys(ui, confirm: true);
                    if (page.ZoneName != "Actions") { Fail($"Confirm on a save did not reach its actions (zone {page.ZoneName})"); break; }
                    Keys(ui, right: true);
                    if (!Button(page, 1, "Keep as a save", true)) break;
                    Keys(ui, confirm: true);
                    Next(Phase.Keeping, now); break;
                case Phase.Keeping when page.Listed && elapsed > 1 && page.Selected != null:
                    if (!Kept(page, 1, _quickId, "Save 1", "Q-2")) break;
                    Shot("saves-menu-kept");
                    Next(_note ? Phase.Note : Phase.LoadKept, now); break;
                case Phase.LoadKept when elapsed > .7:
                    Keys(ui, confirm: true); Keys(ui, confirm: true);
                    if (!page.Confirming || page.Prompt != "Load “Save 1”? Nothing has changed since your last save.")
                    { Fail($"the load confirmation with the game held since the save: '{page.Prompt}'"); break; }
                    Keys(ui, right: true); Keys(ui, confirm: true);
                    if (!ui.SaveBusy) { Fail($"the load did not start: {page.Status}"); break; }
                    Next(Phase.Loading, now); break;
                case Phase.Loading when settled && elapsed > 3 && !ui.Pause.Blocking:
                    if (ui.SavesPageOpen || !game.AnywhereActive) { Fail($"after the load: page open {ui.SavesPageOpen}, Anywhere active {game.AnywhereActive}"); break; }
                    if (Quicks().Length != 2) { Fail($"{Quicks().Length} quick saves after a load with nothing unsaved, not 2"); break; }
                    Debug.Log($"ffx selftest: ok   the kept save loaded from the Saves page (map {s.World.Map}); the menu closed; no extra save was made");
                    Next(Phase.Play2, now); break;
                case Phase.Play2 when settled && elapsed > 4:
                    if (!ui.UnsavedProgress) { if (elapsed > 20) Fail($"play after a load never counted as unsaved (last: {ui.LastSavedKind})"); break; }
                    ui.Pause.Open(host, game, false);
                    Next(Phase.Home2, now); break;
                case Phase.Page2 when page.Listed && elapsed > .7:
                    if (page.ClassicBook) { Fail("the page did not open on the Anywhere book after an Anywhere load"); break; }
                    if (!page.SelectForTest(false, true, "1")) break;
                    Debug.Log($"ffx selftest: ok   the last-saved line after the load: '{page.LastSavedText}'");
                    Next(Phase.Ask2, now); break;
                case Phase.Ask2 when elapsed > 1:
                    Keys(ui, confirm: true); Keys(ui, confirm: true);
                    if (!page.Confirming || page.Prompt != "Load “Save 1”? Your current progress is kept as a quick save first.")
                    { Fail($"the load confirmation with unsaved progress: '{page.Prompt}'"); break; }
                    Next(Phase.Prompt2, now); break;
                case Phase.Prompt2 when elapsed > .7 && elapsed < 50:
                    Shot("saves-menu-load-prompt");
                    _at = now - 50; break;
                case Phase.Prompt2 when elapsed > 50.7:
                    Keys(ui, right: true); Keys(ui, confirm: true);
                    if (!ui.SaveBusy) { Fail($"the save before the load did not start: {page.Status}"); break; }
                    Next(Phase.Loading2, now); break;
                case Phase.Loading2 when settled && elapsed > 3 && !ui.Pause.Blocking:
                    var after = ui.SaveLibrary.ReadManagedEntries();
                    if (after.Count != 3 || after[0].sequence != 3 || after[0].ShortName != "Q-3" || after[0].Label != "Before loading Save 1")
                    { Fail($"after a load with unsaved progress: {after.Count} quick saves, the newest '{(after.Count > 0 ? $"{after[0].ShortName} {after[0].Label}" : "")}'"); break; }
                    _undoId = after[0].Id;
                    Debug.Log($"ffx selftest: ok   undo a load: the progress was kept as '{after[0].Label}' before the load (map {s.World.Map})");
                    if (!_battle) { Finish(true, FieldSummary); break; }
                    Next(Phase.BattleAsk, now); break;

                // ---- a battle ----
                case Phase.BattleAsk when settled && game.SaveAvailability == 1:
                    string[] parts = (GameSettings.Arg("battle") ?? "").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int area) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Fail("use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (!game.RequestBattle(area, group, formation)) { Fail("the battle was not queued"); break; }
                    Next(Phase.BattleWait, now); break;
                case Phase.BattleWait when s.World.Battle && StateView3D.Instance?.MapLevel == s.World.Level && s.Menus.BattleIds.Length >= 2
                    && ui.Battle.Commands.Cursor >= 0 && elapsed > 2:
                    if (game.SaveAvailability != 3 || game.LoadAvailability != 3) { if (elapsed > 30) Fail($"in battle: save {game.SaveAvailability}, load {game.LoadAvailability}"); break; }
                    ui.QuickSaveKey(game);
                    if (ui.SaveBusy || ui.SaveNotice != "Saving is off here: not in battle.") { Fail($"the quick save key in battle: '{ui.SaveNotice}'"); break; }
                    if (ui.Pause.CanQuickSave!()) { Fail("the Quit page offers a quick save in battle"); break; }
                    Debug.Log($"ffx selftest: ok   in battle the quick save key says: {ui.SaveNotice}");
                    ui.Pause.Open(host, game, false);
                    Next(Phase.BattleHome, now); break;
                case Phase.BattlePage when page.Listed && elapsed > .7:
                    // lane B148: Load works in battle (the battle is left first); saving stays off
                    if (!Button(page, 0, "Load", true) || !Button(page, 5, "Quick save · Not in battle", false)
                        || !Button(page, 6, "Load the latest quick save", true)) break;
                    if (!page.SelectForTest(false, false, _undoId)) break;
                    Next(Phase.BattleShot, now); break;
                case Phase.BattleShot when elapsed > 1:
                    if (!Button(page, 0, "Load", true) || !Button(page, 1, "Keep as a save", true)) break;
                    if (ui.BattleHudShown) { Fail("the battle's turn order, gauges and commands show through the Saves page"); break; }
                    if (ui.SaveNoticeShown) { Fail($"a notice from before the page covers it in battle: '{ui.SaveNotice}'"); break; }
                    Debug.Log("ffx selftest: ok   in battle the HUD is off screen under the Esc menu, and no older notice covers the page");
                    Shot("saves-menu-battle");
                    Next(Phase.BattleKeep, now); break;
                case Phase.BattleKeep when elapsed > .7:
                    page.PressForTest(1); // Keep as a save (Load is usable in battle since lane B148)
                    Next(Phase.BattleKeeping, now); break;
                case Phase.BattleKeeping when page.Listed && elapsed > 1 && page.Selected != null:
                    if (!Kept(page, 2, _undoId, "Before loading Save 1", "Q-3")) break;
                    Shot("saves-menu-battle-kept");
                    Next(Phase.BattleRename, now); break;
                case Phase.BattleRename when elapsed > .7:
                    page.PressForTest(2);
                    if (!page.Renaming) { Fail("Rename did not open in battle"); break; }
                    page.RenameForTest("Kept in battle");
                    Next(Phase.BattleRenameAccept, now); break;
                case Phase.BattleRenameAccept when elapsed > .7 && elapsed < 50:
                    Shot("saves-menu-rename");
                    _at = now - 50; break;
                case Phase.BattleRenameAccept when elapsed > 50.7:
                    // letters are the box's: C and X (Confirm and Back elsewhere) do nothing while a name is typed
                    ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Confirm = true, Back = true, AnyKey = true });
                    if (!page.Renaming) { Fail("a letter key closed the rename box"); break; }
                    page.Accept();
                    Next(Phase.BattleRenaming, now); break;
                case Phase.BattleRenaming when page.Listed && elapsed > 1 && page.Selected != null:
                    if (page.Selected is not { Stock: true, Id: "2", Label: "Kept in battle" } || page.Status != "Renamed.")
                    { Fail($"after Rename in battle: selected {page.Selected?.Label}, status '{page.Status}'"); break; }
                    UserSettings.Current.AnywhereSaves = false; // in memory only: a pure run
                    Next(Phase.Pure, now); break;
                case Phase.Pure when elapsed > .3:
                    bool hidden = !page.ButtonState(5).Shown && !page.ButtonState(1).Shown && page.ButtonState(0).Shown && page.ButtonState(6).Shown
                        && page.ButtonState(2).Enabled && page.Listed && page.SlotCount > 0;
                    UserSettings.Current.AnywhereSaves = true;
                    if (!hidden) { Fail("a pure run: Quick save and Keep as a save must be hidden, with the list, Load and Rename shown"); break; }
                    Debug.Log("ffx selftest: ok   with Anywhere saves off, Quick save and Keep as a save are hidden; the list, Load and Rename stay");
                    Next(Phase.BattleDelete, now); break;
                case Phase.BattleDelete when elapsed > .3:
                    if (!Button(page, 1, "Keep as a save", false)) break; // shown again; a numbered save is already kept
                    page.PressForTest(4);
                    if (!page.Confirming || !page.Prompt.StartsWith("Delete Kept in battle?", StringComparison.Ordinal))
                    { Fail($"Delete asked nothing in battle: '{page.Prompt}'"); break; }
                    Keys(ui, right: true); Keys(ui, confirm: true);
                    Next(Phase.BattleDeleting, now); break;
                case Phase.BattleDeleting when page.Listed && elapsed > 1:
                    string deleted = Path.Combine(_anywhere, "ffx_002");
                    if (page.Status != "Deleted." || File.Exists(deleted) || File.Exists(deleted + ".json") || File.Exists(deleted + ".png")
                        || Length(deleted + ".bak") != SaveLibrary.SaveSize)
                    { Fail($"after Delete in battle: status '{page.Status}', file {Length(deleted)}, backup {Length(deleted + ".bak")}"); break; }
                    Debug.Log("ffx selftest: ok   in battle: Keep as a save, Rename and Delete worked; Load was on, Quick save off with the reason");
                    Keys(ui, back: true);
                    if (ui.Pause.Screen != "Home" || ui.Pause.Cursor != (int)PauseView.HomeRow.Saves || ui.SavesPageOpen)
                    { Fail($"Back from the page: menu {ui.Pause.Screen}, cursor {ui.Pause.Cursor}, page open {ui.SavesPageOpen}"); break; }
                    ui.Pause.SelectHome(PauseView.HomeRow.Quit);
                    Next(Phase.BattleQuit, now); break;
                case Phase.BattleQuit when elapsed > .3:
                    if (ui.Pause.RowCountForTest != 2) { Fail("the Quit page offers Quick save and quit in battle"); break; }
                    ui.Pause.Resume();
                    Finish(true, FieldSummary + "; in battle (" + s.World.Level + "): Load enabled (B148), Quick save disabled with 'Not in battle', "
                        + "Keep as a save, Rename and Delete worked, and the pure-run setting hid Quick save and Keep only");
                    break;

                // ---- a note (lane B473): the kept save gets one; it is shown under the name and in the details ----
                case Phase.Note when elapsed > .7:
                    if (!Button(page, 7, "Note", true)) break;
                    page.PressForTest(7);
                    if (!page.Renaming) { Fail($"Note did not open its box: prompt '{page.Prompt}'"); break; }
                    page.RenameForTest("Before Evrae, Yuna in party");
                    Next(Phase.NoteAccept, now); break;
                case Phase.NoteAccept when elapsed > .7 && elapsed < 50:
                    Shot("saves-menu-note-typing");
                    _at = now - 50; break;
                case Phase.NoteAccept when elapsed > 50.7:
                    page.Accept();
                    Next(Phase.Noted, now); break;
                case Phase.Noted when page.Listed && elapsed > 1 && page.Selected != null:
                    string sidecar = Path.Combine(_anywhere, "ffx_001.json");
                    if (page.Selected.Note != "Before Evrae, Yuna in party" || page.Status != "Save 1: noted.")
                    { Fail($"after Note: note '{page.Selected.Note}', status '{page.Status}'"); break; }
                    if (!File.Exists(sidecar) || !File.ReadAllText(sidecar).Contains("Before Evrae, Yuna in party"))
                    { Fail($"the kept save's sidecar does not hold the note: {Length(sidecar)} bytes"); break; }
                    Debug.Log($"ffx selftest: ok   Note: 'Before Evrae, Yuna in party' is in the kept save's sidecar ({Length(sidecar)} bytes), "
                        + $"shown under the name and in the details; {page.Status}");
                    Shot("saves-menu-note");
                    Next(Phase.NoteShot, now); break;
                case Phase.NoteShot when elapsed > .7:
                    Finish(true, "note: Note on the kept save wrote the note to its sidecar (status 'Save 1: noted.'), and the list and the details show it");
                    break;

                // ---- Quick save and quit ----
                case Phase.QuitHome when ui.Pause.Blocking && elapsed > .5:
                    ui.Pause.SelectHome(PauseView.HomeRow.Quit);
                    Next(Phase.QuitPage, now); break;
                case Phase.QuitPage when elapsed > .5:
                    if (ui.Pause.Screen != "Quit" || ui.Pause.RowCountForTest != PauseView.QuitRowsWithSave.Length) { Fail($"the Quit page in the field: {ui.Pause.Screen}, {ui.Pause.RowCountForTest} rows"); break; }
                    Shot("saves-menu-quit");
                    Next(Phase.QuitAsked, now); break;
                case Phase.QuitAsked when elapsed > .5 && elapsed < 100:
                    _at = now - 100; // asked once
                    ui.Pause.SelectRow(PauseView.QuitAfterSaveRow);
                    if (!ui.SaveBusy) Fail($"Quick save and quit did not start a save: {ui.SaveNotice}");
                    break;
                case Phase.QuitAsked when elapsed > 130:
                    Fail("Quick save and quit did not end the run"); break;
            }
        }

        private const string FieldSummary = "field: the quick save key gave a notice with the picture; Esc → Saves → Quick save → Keep as a save "
            + "(byte-identical Anywhere save 1 with sidecar and picture) → Load; a second load with unsaved progress kept it as 'Before loading Save 1'";

        /// <summary>"Quick save and quit": the run is ending because the save was written.</summary>
        private void OnQuitting()
        {
            if (_done || _phase != Phase.QuitAsked) return;
            _done = true;
            string[] quick = Quicks();
            bool ok = quick.Length == 1 && Length(Path.Combine(_anywhere, "quick", quick[0], "ffx_001")) == SaveLibrary.SaveSize;
            Debug.Log(ok ? "ffx selftest: PASS (saves menu: quit: the Quit page's third row in the field, 'Quick save and quit', wrote one quick save and ended the run)"
                : $"ffx selftest: FAIL (saves menu: quit: the run ended with {quick.Length} quick save(s))");
        }

        private string[] Quicks() => _ui!.SaveLibrary.ReadManagedEntries().ConvertAll(e => e.Id).ToArray();

        /// <summary>Home → Saves with the menu's own presses.</summary>
        private bool OpenSavesRow(Ui ui)
        {
            Keys(ui, down: true);
            if (ui.Pause.Cursor != (int)PauseView.HomeRow.Saves) return Fail($"Down from Resume is row {ui.Pause.Cursor}, not Saves");
            Keys(ui, confirm: true);
            if (ui.Pause.Screen != "Saves" || !ui.SavesPageOpen) return Fail($"the Saves row opened '{ui.Pause.Screen}'");
            return true;
        }

        private static void Keys(Ui ui, bool up = false, bool down = false, bool left = false, bool right = false, bool confirm = false, bool back = false) =>
            ui.Pause.HandleOpenInput(new PauseView.MenuKeys { Up = up, Down = down, Left = left, Right = right, Confirm = confirm, Back = back, Escape = back, AnyKey = true });

        private bool Button(AnywhereLoadView page, int which, string text, bool enabled)
        {
            var (shownText, shown, on) = page.ButtonState(which);
            if (shownText == text && shown && on == enabled) return true;
            return Fail($"in {_phase}, button {which} is '{shownText}' (shown {shown}, enabled {on}); expected '{text}' (enabled {enabled})");
        }

        /// <summary>"Keep as a save" put a quick save in Anywhere slot <paramref name="slot"/>: byte for byte, with its
        /// sidecar and picture, highlighted, the Classic book untouched.</summary>
        private bool Kept(AnywhereLoadView page, int slot, string quickId, string label, string shortName)
        {
            string id = slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (page.Selected is not { Stock: true, Classic: false } kept || kept.Id != id || page.Status != $"Kept {shortName} as Anywhere save {id}.")
                return Fail($"after Keep as a save: selected {page.Selected?.Label} (stock {page.Selected?.Stock}, classic {page.Selected?.Classic}), status '{page.Status}'");
            if (kept.Label != label) return Fail($"the kept save is labelled '{kept.Label}', not '{label}'");
            string quick = Path.Combine(_anywhere, "quick", quickId), file = Path.Combine(_anywhere, $"ffx_{slot:D3}");
            if (!Same(Path.Combine(quick, "ffx_001"), file)) return Fail("the kept save is not byte-identical to the quick save");
            if (!Same(Path.Combine(quick, "preview.png"), file + ".png")) return Fail("the kept save's picture is not the quick save's");
            if (Length(file + ".json") <= 0) return Fail("the kept save has no sidecar");
            if (File.Exists(Path.Combine(_classic, $"ffx_{slot:D3}"))) return Fail("the copy went to the Classic book");
            Debug.Log($"ffx selftest: ok   Keep as a save: Anywhere save {id} is byte-identical to the quick save ({Length(file)} bytes), with its sidecar "
                + $"({Length(file + ".json")} bytes) and picture ({Length(file + ".png")} bytes), and is highlighted: {page.Status}");
            return true;
        }

        private static long Length(string path) => new FileInfo(path) is { Exists: true } info ? info.Length : -1;
        private static bool Same(string a, string b) => File.Exists(a) && File.Exists(b) && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        private bool Fail(string note) { Finish(false, note); return false; }

        private static void Shot(string name)
        {
            string directory = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log($"ffx selftest: picture {file}");
        }

        private void Next(Phase phase, double now)
        {
            Debug.Log($"ffx selftest: saves menu: {_phase} -> {phase}");
            _phase = phase;
            _at = now;
        }

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            _host?.Capture(this, false);
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} (saves menu: {note})");
            StartCoroutine(Exit(success));
        }

        // one more frame, so a picture asked for this frame is written
        private static System.Collections.IEnumerator Exit(bool success)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(success ? 0 : 1);
        }
    }
}
