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
    /// The empty-save gate (the owner's 0-byte Classic autosave, 2026-12-04). The game writes a save by opening it,
    /// which empties the file, and then writing it; a stop between the two used to lose the slot. Two runs on one data
    /// folder:
    ///
    /// <c>--selftest-save-guard=stop --devsave=7</c>: makes Classic save 1 and loads it four times in the field (each
    /// map entry writes the autosave). The second write must leave <c>ffx_000.bak</c>, the autosave from before it.
    /// The third write is made to fail after its open emptied the file: the autosave must come back with a notice.
    /// The fourth stops the game between the open and the write: the autosave is then 0 bytes on disk and its backup
    /// is the save from before. The run also leaves an empty <c>ffx_005</c> with no backup.
    ///
    /// <c>--selftest-save-guard=restart --data-dir=THAT FOLDER</c>: at start-up the autosave must be restored with a
    /// notice. The title's Load page must list save 5 as damaged (it cannot be loaded) and the autosave as a save,
    /// and loading the autosave must reach its map.
    ///
    /// Pictures go to <c>selftest-shots/</c> in the data folder. No other save folder is touched.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class SaveGuardTest : MonoBehaviour
    {
        private enum Phase { Field, Saving, Load, Loading, Boot, Title, LoadPage, DamagedShown, RestoredShown, LoadingRestored, Loaded }
        private const int Confirm = 0x1c, Down = 0xd0, StartButton = 0x30, Title = 0x17, Opening = 0x15d;
        private const int Limit = 300, DamagedSlot = 5;
        private const string StopImport = "MSVCR110.dll!fwrite";
        private Phase _phase;
        private bool _restart, _done, _keptNotice, _startUpNotice;
        private int _loads, _key, _notices, _gameSaves;
        private double _started, _at, _keyUntil, _nextTap, _controlSince;
        private string _classic = "", _auto = "";
        private byte[]? _before;
        private FfxGame? _game;
        private GameHost? _host;
        private readonly SelfTestProgress _stall = new("SaveGuard");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-save-guard") != null) new GameObject("Save guard check").AddComponent<SaveGuardTest>();
        }

        private void Start()
        {
            _started = _at = Time.realtimeSinceStartupAsDouble;
            string mode = GameSettings.Arg("selftest-save-guard") ?? "";
            _restart = mode == "restart";
            _classic = Path.Combine(Paths.Documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");
            _auto = Path.Combine(_classic, "ffx_000");
            if (mode != "stop" && mode != "restart") { Finish(false, "use --selftest-save-guard=stop or =restart"); return; }
            if (GameSettings.Arg("data-dir") == null) { Finish(false, "an explicit --data-dir is required"); return; }
            if (_restart)
            {
                _phase = Phase.Boot;
                if (GameSettings.Arg("devsave") != null) Finish(false, "the restart stage starts at the title: no --devsave");
            }
            else if (GameSettings.Arg("devsave") == null) Finish(false, "pass --devsave=N (a save that starts in the field)");
            else if (File.Exists(Path.Combine(_classic, "ffx_001")) || File.Exists(_auto))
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
                host.Capture(this, true);
                game.SetFocus(true);
            }
            if (host.Error.Length != 0)
            {
                if (!_restart && _phase == Phase.Loading && _loads == 3) Stopped(host.Error);
                else Finish(false, host.Error);
                return;
            }
            // the start-up repair's notice is up for a few seconds: checked before the first picture of the game
            if (_phase == Phase.Boot)
            {
                if (_stall.Check(now, (int)_phase, 0, StallLimit(_phase), "the start-up repair"))
                { Finish(false, _stall.Message); return; }
                if (ui.Repairs.Count >= 2) { if (RepairedAtStartUp(ui)) Next(Phase.Title, now); }
                else if (now - _at > 30)
                    Finish(false, $"no repair at start-up ({ui.Repairs.Count} found): run the stop stage on this data folder first");
                return;
            }
            if (host.View.Current is not { } s) return;
            if (_stall.Check(now, (int)_phase, 0, StallLimit(_phase), $"the save-guard {_phase} step to finish"))
            { Finish(false, _stall.Message); return; }
            if (now - _started > GameSettings.Int("selftest-timeout", Limit))
            {
                var w = s.World;
                Finish(false, $"timed out in {_phase}, load {_loads + 1}: map {w.Map:x}, control {w.PlayerControl}, loading {w.MapLoading}, "
                    + $"save {game.SaveAvailability}, load {game.LoadAvailability}, busy {ui.SaveBusy}, screen {ui.OwnedSaveKind}, "
                    + $"game saves {ui.GameSaves} ({ui.LastGameSave?.kind}), repairs {ui.Repairs.Count}, autosave {Length(_auto)} bytes, "
                    + $"backup {Length(_auto + ".bak")} bytes");
                return;
            }
            if (ui.SaveNoticeSeq != _notices)
            {
                _notices = ui.SaveNoticeSeq;
                Debug.Log($"ffx selftest: save guard: notice: {ui.SaveNotice}");
                if (ui.SaveNotice == "The game could not write the autosave. The previous one was kept." && ui.SaveNoticeShown)
                {
                    _keptNotice = true;
                    Shot("save-guard-kept-notice");
                }
            }
            double elapsed = now - _at;
            bool field = s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Paused && !s.World.MapChange
                && StateView3D.Instance?.MapLevel == s.World.Level;
            if (!field) _controlSince = 0; else if (_controlSince == 0) _controlSince = now;
            bool settled = field && now - _controlSince > 3 && !ui.SaveBusy;
            switch (_phase)
            {
                case Phase.Field when settled && game.SaveAvailability == 1:
                    string reply = ui.SaveNow(game);
                    if (reply != "Saving…") { Finish(false, $"Save now refused: {reply}"); break; }
                    Next(Phase.Saving, now); break;
                case Phase.Saving when !ui.SaveBusy && Length(Path.Combine(_classic, "ffx_001")) == SaveLibrary.SaveSize:
                    Next(Phase.Load, now); break;
                case Phase.Load when settled && game.LoadAvailability == 1:
                    _before = File.Exists(_auto) ? File.ReadAllBytes(_auto) : null;
                    _gameSaves = ui.GameSaves;
                    // the third write fails after its open; the fourth stops the game between its open and its write
                    if (_loads >= 2 && !game.SavesTestHook(_loads == 2 ? 3 : 2)) { Finish(false, "the test hook was refused"); break; }
                    var entry = ui.SaveLibrary.Read().Find(e => e.Stock && e.Classic && e.Id == "1");
                    if (entry == null || !ui.LoadSave(entry)) { Finish(false, "Classic save 1 is not listed"); break; }
                    Next(Phase.Loading, now); break;
                case Phase.Loading when _loads < 3 && ui.GameSaves > _gameSaves && settled && elapsed > 3:
                    if (!Written(ui)) break;
                    ++_loads;
                    Next(Phase.Load, now); break;

                case Phase.Title:
                    // the start-up notice waits for the boot curtain to lift, then stays about 10 s
                    if (!_startUpNotice && ui.SaveNoticeShown && ui.SaveNotice.StartsWith("Classic autosave was empty", StringComparison.Ordinal))
                    {
                        _startUpNotice = true;
                        Debug.Log($"ffx selftest: ok   the start-up notice is on screen over the game (map {s.World.Map:x})");
                        Shot("save-guard-startup-notice");
                    }
                    if (s.World.Map == Opening)
                    {
                        if (now >= _nextTap) { Press(StartButton, now); _nextTap = now + .7; }
                        break;
                    }
                    if (s.World.Map != Title || game.LoadAvailability != 1 || _key != 0 || elapsed < 1) break;
                    int cursor = ui.Messages.TitleChoices.Cursor;
                    if (cursor < 0 || now < _nextTap) break;
                    // New Game is row 0 and Load row 1.
                    if (cursor != 1) { Press(Down, now); _nextTap = now + .6; break; }
                    if (!_startUpNotice)
                    {
                        if (elapsed > 90) Finish(false, $"the start-up notice was never shown over the game (last: {ui.SaveNotice})");
                        break;
                    }
                    Press(Confirm, now);
                    Next(Phase.LoadPage, now); break;
                case Phase.LoadPage when ui.OwnedSaveKind == 1 && elapsed > 1 && _key == 0:
                    if (!ui.OwnedSaves.SelectForTest(true, true, DamagedSlot.ToString())) break;
                    if (!ui.OwnedSaves.SelectedDamaged) { Finish(false, $"save {DamagedSlot} (empty, no backup) is not listed as damaged"); break; }
                    ui.OwnedSaves.Submit();
                    if (ui.OwnedSaves.Confirming || !ui.OwnedSaves.Status.Contains("cannot be loaded"))
                    { Finish(false, $"the damaged save could be chosen for loading (status: {ui.OwnedSaves.Status})"); break; }
                    Debug.Log($"ffx selftest: ok   the Load page lists save {DamagedSlot} as damaged and does not load it: {ui.OwnedSaves.Status}");
                    Shot("save-guard-damaged-row");
                    Next(Phase.DamagedShown, now); break;
                case Phase.LoadPage when elapsed > 30:
                    Finish(false, $"save {DamagedSlot} was not listed on the Load page (screen {ui.OwnedSaveKind})"); break;
                case Phase.DamagedShown when elapsed > 1:
                    if (!ui.OwnedSaves.SelectForTest(true, true, "0")) { if (elapsed > 30) Finish(false, "the restored autosave is not listed"); break; }
                    if (ui.OwnedSaves.SelectedDamaged) { Finish(false, "the restored autosave is listed as damaged"); break; }
                    Shot("save-guard-restored-row");
                    Next(Phase.RestoredShown, now); break;
                case Phase.RestoredShown when elapsed > 1:
                    ui.OwnedSaves.Submit();
                    if (!ui.OwnedSaves.Confirming) { Finish(false, "the restored autosave: no confirmation opened"); break; }
                    ui.OwnedSaves.Accept();
                    Next(Phase.LoadingRestored, now); break;
                case Phase.LoadingRestored when s.World.Map != Title && s.World.Map != Opening && ui.OwnedSaveKind == 0:
                    Next(Phase.Loaded, now); break;
                case Phase.Loaded when settled:
                    Finish(true, $"restart: the Classic autosave left empty by the stop was restored at start-up with a notice, the Load page "
                        + $"listed it and loaded it (map {s.World.Map}); save {DamagedSlot} (empty, no backup) is listed as damaged and does not load");
                    break;
            }
        }

        /// <summary>One autosave written by the game after a load in the field.</summary>
        private bool Written(Ui ui)
        {
            string kind = ui.LastGameSave?.kind ?? "";
            var backup = File.Exists(_auto + ".bak") ? File.ReadAllBytes(_auto + ".bak") : null;
            if (ui.LastGameSave is not { Classic: true, slot: 0 }) return Fail($"write {_loads + 1} was not the Classic autosave");
            if (Length(_auto) != SaveLibrary.SaveSize) return Fail($"write {_loads + 1} left the autosave at {Length(_auto)} bytes");
            switch (_loads)
            {
                case 0:
                    if (kind != "saved" || backup != null) return Fail($"the first autosave: kind {kind}, backup {backup?.Length ?? -1} bytes");
                    Debug.Log("ffx selftest: ok   the first autosave is written; nothing to back up yet");
                    return true;
                case 1:
                    if (kind != "saved" || backup == null || !Same(backup, _before)) return Fail($"the second autosave: kind {kind}, the backup is not the autosave from before");
                    Debug.Log($"ffx selftest: ok   before the second autosave, the first was kept as ffx_000.bak ({backup.Length} bytes, identical)");
                    return true;
                default:
                    if (kind != "kept" || !Same(File.ReadAllBytes(_auto), _before)) return Fail($"the failed write: kind {kind}, the autosave from before is not back");
                    if (!_keptNotice) return Fail($"the failed write gave no notice (last: {ui.SaveNotice})");
                    Debug.Log("ffx selftest: ok   a write that failed after its open emptied the file: the autosave from before is back, with a notice");
                    return true;
            }
        }

        /// <summary>The game ended at the armed stop: between the autosave's open and its write.</summary>
        private void Stopped(string error)
        {
            if (!error.Contains(StopImport)) { Finish(false, $"the game stopped elsewhere: {error}"); return; }
            long length = Length(_auto);
            var backup = File.Exists(_auto + ".bak") ? File.ReadAllBytes(_auto + ".bak") : null;
            if (length != 0) { Finish(false, $"the stop came with the autosave at {length} bytes, not after the open emptied it"); return; }
            if (backup == null || !Same(backup, _before)) { Finish(false, "the backup is not the autosave from before the stop"); return; }
            // for the restart stage: a slot that is empty and has no backup
            File.WriteAllBytes(Path.Combine(_classic, $"ffx_{DamagedSlot:D3}"), Array.Empty<byte>());
            Finish(true, $"stop: the game stopped between the open and the write ({StopImport}): ffx_000 is 0 bytes, ffx_000.bak is the "
                + $"autosave from before ({backup.Length} bytes, identical); before that, a backup per write and a failed write kept its save");
        }

        private bool RepairedAtStartUp(Ui ui)
        {
            SaveRepair? restored = null, damaged = null;
            foreach (var repair in ui.Repairs)
            {
                if (repair.Classic && repair.Slot == 0) restored = repair;
                if (repair.Classic && repair.Slot == DamagedSlot) damaged = repair;
            }
            if (restored is not { Restored: true, Length: 0 }) return Fail("the empty Classic autosave was not restored at start-up");
            if (damaged is not { Restored: false }) return Fail($"save {DamagedSlot} (empty, no backup) was not reported as damaged");
            if (Length(_auto) != SaveLibrary.SaveSize || !Same(File.ReadAllBytes(_auto), File.ReadAllBytes(_auto + ".bak")))
                return Fail("the restored autosave is not its backup");
            if (!ui.SaveNotice.Contains("Classic autosave was empty: its last good copy was restored."))
                return Fail($"no notice of the restore (last: {ui.SaveNotice})");
            Debug.Log($"ffx selftest: ok   start-up restored the empty Classic autosave from its backup; notice: {ui.SaveNotice}");
            return true;
        }

        private static long Length(string path) => new FileInfo(path) is { Exists: true } info ? info.Length : -1;
        private static bool Same(byte[] a, byte[]? b) => b != null && a.AsSpan().SequenceEqual(b);
        private bool Fail(string note) { Finish(false, note); return false; }

        private static void Shot(string name)
        {
            string directory = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log($"ffx selftest: picture {file}");
        }

        private void Press(int scan, double now)
        {
            Release();
            _game!.ScanInput(_key = scan, true);
            _keyUntil = now + .25;
        }
        private void Release() { if (_key != 0) { _game?.ScanInput(_key, false); _key = 0; } }

        private double StallLimit(Phase phase) => phase switch
        {
            Phase.Field => SelfTestProgress.BootStallSeconds,
            Phase.Saving => 30,
            Phase.Load => 60,
            Phase.Loading => 60,
            Phase.Boot => 35,
            Phase.Title => 95,
            Phase.LoadPage => 35,
            Phase.DamagedShown => 35,
            Phase.RestoredShown => 10,
            Phase.LoadingRestored => 60,
            _ => 60,
        };

        private void Next(Phase phase, double now)
        {
            Debug.Log($"ffx selftest: save guard: {_phase} -> {phase} (load {_loads + 1})");
            _phase = phase;
            _at = now;
        }

        private void Finish(bool success, string note)
        {
            if (_done) return;
            _done = true;
            Release();
            _host?.Capture(this, false);
            Debug.Log($"ffx selftest: {(success ? "PASS" : "FAIL")} (save guard: {note})");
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
