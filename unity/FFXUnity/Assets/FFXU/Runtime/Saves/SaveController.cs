#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.Saves
{
    /// <summary>One write of the game's own save writers, as the native guard reports it.</summary>
    [Serializable]
    internal sealed class GameSaveEvent
    {
        public int book, slot, playSeconds;
        public string kind = "";
        public bool Classic => book == 0;
    }

    /// <summary>Poll on the main thread, including while the pause menu is closed.</summary>
    internal sealed class SaveController
    {
        [Serializable]
        private sealed class GameSaveEvents { public GameSaveEvent[] items = Array.Empty<GameSaveEvent>(); }

        /// <summary>
        /// One save's write on a worker, with everything it needs. It is made when the game hands the packed save over.
        /// The write used to be a lambda in <see cref="SaveController.Tick"/>: it took the call's locals with it, and C#
        /// makes a method's closure on every call, so every frame that waited for the game paid for the write of one
        /// frame (96 B a frame; lane B378).
        /// </summary>
        private sealed class SaveWrite
        {
            private readonly SaveController _owner;
            private readonly byte[] _packed;
            private readonly Task<byte[]?>? _thumbnail;
            private readonly string _metadata, _label;
            private readonly string? _protect;
            private readonly Task<byte[]>? _thenRead;
            private readonly SaveEntry? _overwrite;
            private readonly bool _numbered, _classic, _undo;

            internal SaveWrite(SaveController owner, byte[] packed, Task<byte[]?>? thumbnail, string metadata, string label,
                string? protect, bool undo, Task<byte[]>? thenRead, bool numbered, bool classic, SaveEntry? overwrite)
            {
                _owner = owner;
                _packed = packed;
                _thumbnail = thumbnail;
                _metadata = metadata;
                _label = label;
                _protect = protect;
                _undo = undo;
                _thenRead = thenRead;
                _numbered = numbered;
                _classic = classic;
                _overwrite = overwrite;
            }

            /// <summary>
            /// The write on the thread pool. It starts through <see cref="Task.Run"/>, as it always did: called here, an
            /// async method would begin its first part on the main thread and come back to it between the awaits.
            /// </summary>
            internal Task<SaveEntry> Start() => Task.Run(Write);

            private async Task<SaveEntry> Write()
            {
                // Disk work never depends indefinitely on a GPU callback.
                byte[]? png = _thumbnail != null && await Task.WhenAny(_thumbnail, Task.Delay(2000)) == _thumbnail
                    ? await _thumbnail : null;
                _owner._png = png;
                if (_thenRead != null) { try { await _thenRead; } catch (Exception) { } } // its failure is the load's to report
                if (!_numbered) return _owner._library.Save(_packed, _metadata, png, _label, false, _protect, _undo);
                int slot = _owner._library.WriteNumberedSlot(_classic, _overwrite, _packed, _metadata, png);
                _owner._lastNumberedKey = EquipmentMarks.EquipmentMarksStore.SaveKeyForSlot(_classic, slot);
                return _overwrite ?? new SaveEntry();
            }
        }
        private byte[] _guardText = new byte[4096];
        private Task<List<SaveRepair>>? _repair;
        /// <summary>Slots found empty or short at start-up, restored from their backups or left damaged.</summary>
        internal event Action<IReadOnlyList<SaveRepair>>? Repaired;
        /// <summary>The game wrote (or failed to write) one of its saves.</summary>
        internal event Action<GameSaveEvent>? GameSaved;

        private readonly SaveLibrary _library;
        private readonly byte[] _text = new byte[2048];
        private byte[]? _packed;
        private Task<byte[]?>? _thumbnail;
        private Task<SaveEntry>? _write;
        private Task<byte[]>? _read;
        /// <summary>A save read and waiting for its moment (lane B148): a battle being left, a map change waited out.</summary>
        private byte[]? _pending;
        /// <summary>A developer save waiting for its moment instead (F12's Load, lane B148): null when none.</summary>
        private int? _pendingDev;
        /// <summary>Lane B418: "Quit to Start Screen" waiting for its moment (the same route as a load).</summary>
        private bool _pendingTitle;
        /// <summary>Lane B418: the title jump was asked of the game; its answer is read at the next boundaries.</summary>
        private bool _titleAsked;
        private LoadWait? _wait;
        /// <summary>Payload held while <see cref="_loading"/> is in flight so a transient state race (e.g. a post-battle
        /// map jump or multi-part battle wave 2) retries instead of abandoning the load after leaving a battle.</summary>
        private byte[]? _firedBytes;
        private LoadWait? _firedWait;
        private bool _loading, _classic, _numbered;
        private bool _numberedWrite;
        /// <summary>Lane B567: the write in flight was asked to be quiet (<see cref="QuietQuickSave"/>).</summary>
        private bool _quietWrite;
        private SaveEntry? _overwrite;
        private string _pendingLoadKey = "", _lastNumberedKey = "";
        internal SaveLibrary Library => _library;
        internal event Action? NumberedSaved;
        internal bool Busy => _packed != null || _write != null || _read != null || LoadWaiting || _loading || _titleAsked;
        /// <summary>A load waits for the game to allow it (a battle being left, a map change), lane B148.</summary>
        internal bool LoadWaiting => _pending != null || _pendingDev.HasValue || _pendingTitle;
        /// <summary>Lane B418: a return to the start screen is on its way (waiting, or asked of the game).</summary>
        internal bool TitleWaiting => _pendingTitle || _titleAsked;
        /// <summary>The load waiting now left a battle first.</summary>
        internal bool LeftBattle => _wait?.Left ?? false;
        internal event Action<string>? Notice;
        internal event Action? LoadQueued;
        /// <summary>Lane B148: a load waits on the game (a battle being left, a map change): the game must run, so the
        /// Esc menu closes.</summary>
        internal event Action? WaitingOnGame;
        private bool _toldWaiting;
        private static readonly bool NoForceEnd = GameSettings.Flag("load-no-force-end");
        /// <summary>Lane B148: Cancel (X / Esc to the game) closes the game's main menu before a load, a level a tap.</summary>
        private const double MenuTapSeconds = 0.5;
        /// <summary>Lane B332: while a load waits for its moment (a battle being left, the game's menus closed a tap at a
        /// time) the route holds the host's auto-input, so its taps go on in an unfocused window.</summary>
        private readonly AutoInputHold _input = new("the load's way out of the menus");
        private double _lastMenuTap = -1;
        /// <summary>A quick save finished: its entry, or null when it was refused or its write failed.</summary>
        internal event Action<SaveEntry?>? QuickSaveDone;
        /// <summary>The picture of the quick save that just finished (PNG), if it has one.</summary>
        internal byte[]? LastPicture { get; private set; }
        /// <summary>
        /// Lane B567: set by a caller whose own notice replaces the next quick save's "Quick saved" toast (a bug report's save,
        /// <c>Ui.QuickSaveForReport</c>: the report's toast says it was made). That save then raises no success notice and has no
        /// picture (<see cref="LastPicture"/> stays null): its toast's frame was the longest of every report. A refusal of the
        /// save, or a write that failed, is told as for any other. Taken by the save that starts next.
        /// </summary>
        internal bool QuietQuickSave { get; set; }
        private string? _label;
        private byte[]? _png;
        private SaveEntry? _thenLoad;
        private Task<byte[]>? _thenRead;

        /// <summary>
        /// "Undo a load": keeps the current progress as a quick save labelled <paramref name="label"/>, then loads
        /// <paramref name="entry"/>. The entry is read first and the rotation spares it, so the new quick save can
        /// never remove the save being loaded. If the quick save fails, nothing is loaded
        /// (<see cref="QuickSaveDone"/> gets null).
        /// </summary>
        internal void SaveThenLoad(FfxGame game, Task<byte[]?>? thumbnail, string label, SaveEntry entry)
        {
            if (Busy) return;
            Save(game, thumbnail, label);
            if (_packed == null) return;
            _thenLoad = entry;
            _thenRead = Task.Run(() => _library.Load(entry));
            // if the pack is refused the read is dropped: its failure, if any, is then nobody's to report
            _thenRead.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
        internal SaveController(string data) => _library = new SaveLibrary(data);
        internal Task<List<SaveEntry>> Read() => Task.Run(_library.Read);
        internal Task Delete(SaveEntry entry) => Task.Run(() => _library.Delete(entry));
        internal Task Keep(SaveEntry entry) => Task.Run(() => _library.Keep(entry, entry.Label));

        /// <summary>Restores empty or short slots from their backups on a worker (start-up; the list repairs again
        /// whenever it is read). The results arrive through <see cref="Repaired"/> from <see cref="TickGuard"/>.</summary>
        internal void Repair() => _repair ??= Task.Run(() => _library.Repair());

        /// <summary>What to tell the player about one write of the game's: nothing for a write that worked.</summary>
        internal static string? GuardNotice(GameSaveEvent e)
        {
            string name = e.slot == 0 ? "the autosave" : "save " + e.slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return e.kind switch
            {
                "kept" => $"The game could not write {name}. The previous one was kept.",
                "failed" => $"The game could not write {name}, and there was no earlier copy to keep.",
                _ => null,
            };
        }

        internal static GameSaveEvent[] ParseGuard(string json)
        {
            try { return JsonUtility.FromJson<GameSaveEvents>("{\"items\":" + json + "}")?.items ?? Array.Empty<GameSaveEvent>(); }
            catch (ArgumentException) { return Array.Empty<GameSaveEvent>(); }
        }

        /// <summary>Every frame the game runs, whichever save screen is in use: the game's own writes and the
        /// start-up repair.</summary>
        internal void TickGuard(FfxGame game)
        {
            if (_repair is { IsCompleted: true } repair)
            {
                _repair = null;
                if (repair.IsCompletedSuccessfully) { if (repair.Result.Count > 0) Repaired?.Invoke(repair.Result); }
                else Debug.LogWarning($"ffx: saves: the save folders could not be checked ({repair.Exception?.GetBaseException().GetType().Name})");
            }
            int n = game.TakeSaveGuard(_guardText);
            if (n == -2) { if (_guardText.Length < 1 << 20) _guardText = new byte[_guardText.Length * 2]; return; }
            if (n <= 0) return;
            foreach (var e in ParseGuard(FfxGame.SaveResponseText(_guardText)))
            {
                if (e.kind == "saved" || e.kind == "ok" || string.IsNullOrEmpty(e.kind))
                    EquipmentMarks.EquipmentMarksStore.Current.SaveCopyTo(
                        EquipmentMarks.EquipmentMarksStore.SaveKeyForSlot(e.Classic, e.slot),
                        switchActive: e.slot > 0);
                GameSaved?.Invoke(e);
                if (GuardNotice(e) is { } notice) Notice?.Invoke(notice);
            }
        }

        /// <param name="classic">The book to write to (lane B187: the save screen's tab, whatever the last load was);
        /// null: the book the game is in (F12's Save now).</param>
        internal void SaveNumbered(FfxGame game, SaveEntry? overwrite, Task<byte[]?>? thumbnail = null, bool? classic = null)
        {
            if (Busy) return;
            bool toClassic = SaveRules.NumberedSaveClassic(game.AnywhereActive, classic, overwrite?.Classic);
            Save(game, toClassic ? null : thumbnail); // Classic saves keep the game's own art
            if (_packed == null) return;
            _numbered = true;
            _classic = toClassic;
            _overwrite = overwrite;
        }

        /// <summary>A quick save (a rotating one, in the Anywhere book), or the pack for a numbered save.</summary>
        internal void Save(FfxGame game, Task<byte[]?>? thumbnail, string? label = null)
        {
            if (Busy) return;
            if (!game.IsRunning) { Notice?.Invoke(UI.GameStoppedRules.SaveRefusalMessage); return; }
            if (!game.RequestSavePack()) { Notice?.Invoke(game.LastError); return; }
            _packed = new byte[SaveLibrary.SaveSize];
            _thumbnail = thumbnail;
            _label = label;
            _quietWrite = QuietQuickSave;
            QuietQuickSave = false;
        }

        internal void Load(SaveEntry entry)
        {
            if (Busy) return;
            _classic = entry.Classic;
            _pendingLoadKey = EquipmentMarks.EquipmentMarksStore.SaveKeyOf(entry);
            _read = Task.Run(() => _library.Load(entry));
            LoadCover.Begin();
        }

        /// <summary>
        /// F12's developer save from anywhere (lane B148): the developers' loader takes control from a cutscene itself;
        /// a battle is left first and a map change waited out, as for a save (<see cref="LoadWait"/>), under the cover.
        /// Its reply arrives in the game's request results, as before. False while another save or load runs.
        /// </summary>
        internal bool LoadDevSave(FfxGame game, int n)
        {
            if (Busy) return false;
            if (!LoadRoute.ValidDevSave(n))
            {
                Notice?.Invoke($"Developer save must be {LoadRoute.MinDevSave}..{LoadRoute.MaxDevSave}.");
                return false;
            }
            int code = game.LoadAvailability;
            if (LoadRoute.Step(code) == LoadStep.Refuse)
            {
                Notice?.Invoke(SaveRules.Refusal("Loading", LoadRoute.Refusal(code)));
                return false;
            }
            _pendingDev = n; _wait = new LoadWait(); _toldWaiting = false;
            LoadCover.Begin(code != 1);
            TickPending(game);
            return true;
        }

        /// <summary>
        /// Lane B418: "Quit to Start Screen" (the owner, 2026-12-15: "basically acts like a soft reset"): back to the
        /// title the game's own way (<see cref="FfxGame.RequestTitle"/>: its game-over jump, which resets the music,
        /// sounds and filters), through the route a load takes: a battle is left first, a movie skipped, the game's menus
        /// closed, a map change waited out, under the load's cover. Refused, with a notice, while a save or load is on
        /// its way or where the game refuses a load. False when it did not start.
        /// </summary>
        internal bool QuitToTitle(FfxGame game)
        {
            if (Busy)
            {
                Notice?.Invoke(SaveRules.Refusal("Quit to Start Screen", TitleWaiting ? UI.PauseView.TitleOnItsWay : UI.PauseView.TitleBusy));
                return false;
            }
            int code = game.LoadAvailability;
            if (LoadRoute.Step(code) == LoadStep.Refuse)
            {
                Notice?.Invoke(SaveRules.Refusal("Quit to Start Screen", LoadRoute.Refusal(code)));
                return false;
            }
            _pendingTitle = true; _wait = new LoadWait(); _toldWaiting = false;
            LoadCover.Begin(code != 1);
            Debug.Log($"ffx: saves: quit to the start screen asked (place {code})");
            TickPending(game);
            return true;
        }

        /// <summary>Lane B148: asks the game for the load when its place allows it, leaving a battle first and waiting
        /// out a map change (<see cref="LoadWait"/>). The cover (<see cref="LoadCover"/>) stays up meanwhile.</summary>
        private void TickPending(FfxGame game)
        {
            // Lane B332: taken the tick a load starts waiting, let go the tick it fires, fails or is dropped
            _input.Sync(GameHost.Instance, LoadWaiting && _wait != null);
            if (!LoadWaiting || _wait is not { } wait) return;
            int code = game.LoadAvailability;
            if (code != 1) LoadCover.Leaving(); // a battle, a scene or a map change: covered from now on
            var movie = Media.MovieView.Instance;
            var host = GameHost.Instance;
            bool menuOpen = host?.View.Current is { } snap && snap.Menus.MainMask != 0;
            double now = Time.realtimeSinceStartupAsDouble;
            // lane B434 review: whether the battle still runs (status 1), so a Cancel never strands the player past a
            // battle the load's leave or forced end already set ending
            var battle = UI.Battle.BattleData.Shared;
            bool battleActive = code != 3 || !battle.Available || !battle.View.InBattle || battle.View.BattleActive;
            var act = wait.Tick(code, now, movie != null && movie.Playing, menuOpen, battleActive);
            LoadCover.Note = wait.Note;
            LoadCover.CanCancel = wait.CanCancel;
            // lane B434: once the loading screen says what the load waits on, Cancel stays here instead
            if (wait.Note.Length != 0 && act is not (LoadWait.Act.Fire or LoadWait.Act.Cancelled)
                && GameInput.CancelPressedThisFrame())
            {
                switch (wait.AskCancel(now))
                {
                    case LoadWait.CancelAnswer.Drop:
                        Debug.Log($"ffx: saves: load: cancelled by the player at {wait.Elapsed(now):0.0} s (code {code}, {wait.Note})");
                        Drop(_pendingTitle ? "Quit to Start Screen cancelled." : "Loading cancelled.");
                        return;
                    case LoadWait.CancelAnswer.Pending:
                        Debug.Log($"ffx: saves: load: cancel asked at {wait.Elapsed(now):0.0} s; nothing more asked of the battle");
                        TellWaiting();
                        return;
                    default:
                        Debug.Log($"ffx: saves: load: cancel refused at {wait.Elapsed(now):0.0} s: the battle is already ending");
                        break;
                }
            }
            if (wait.CodeChanged)
            {
                wait.CodeChanged = false;
                Debug.Log($"ffx: saves: load: code {code}, {act} at {wait.Elapsed(now):0.0} s{(menuOpen ? $", menu 0x{(host?.View.Current?.Menus.MainMask ?? 0):x}" : "")}{(movie != null && movie.Playing ? ", movie open" : "")}");
            }
            switch (act)
            {
                case LoadWait.Act.CloseSaveScreen:
                    LoadCover.Leaving();
                    TellWaiting();
                    if (now - _lastMenuTap > MenuTapSeconds)
                    {
                        if (game.SaveScreen != 0) game.CloseSaveScreen();
                        else host?.TapUpdates(LoadRoute.CancelScan);
                        _lastMenuTap = now;
                    }
                    return;
                case LoadWait.Act.CloseMenu:
                    LoadCover.Leaving();
                    TellWaiting(); // the Esc menu goes first: it holds the game's input
                    if (host != null && now - _lastMenuTap > MenuTapSeconds)
                    {
                        host.TapUpdates(LoadRoute.CloseKey(host.View.Current?.Menus.MainMask ?? 0)); // a level at a time
                        _lastMenuTap = now;
                    }
                    return;
                case LoadWait.Act.SkipMovie:
                    LoadCover.Leaving();
                    if (movie != null && movie.Skip()) Debug.Log("ffx: saves: load: skipping the movie first");
                    TellWaiting();
                    return;
                case LoadWait.Act.Leave: // asked again while the battle is still opening (the game takes it once active)
                    if (!game.RequestBattleLeave()) Drop(game.LastError.Length != 0 ? game.LastError : "The battle could not be left.");
                    else { if (!wait.LeaveLogged) Debug.Log("ffx: saves: load: leaving the battle first"); wait.LeaveLogged = true; TellWaiting(); }
                    return;
                case LoadWait.Act.ForceEnd:
                    // lane B434: the battle stayed busy past the bound (a command that never ends): the game's own
                    // soft-reset end back to the field, asked again while its gates refuse. --load-no-force-end (checks
                    // only) keeps the old wait, which fails at LoadWait.LimitSeconds.
                    if (NoForceEnd) { TellWaiting(); return; }
                    if (!wait.ForceLogged) Debug.Log($"ffx: saves: load: the battle stayed busy {LoadWait.ForceEndSeconds:0} s after the leave; ending it");
                    wait.ForceLogged = true;
                    if (!game.RequestBattleForceEnd()) Drop(game.LastError.Length != 0 ? game.LastError : "The battle could not be left.");
                    else TellWaiting();
                    return;
                case LoadWait.Act.None:
                    TellWaiting();
                    return;
                case LoadWait.Act.Fire:
                    var bytes = _pending; int? dev = _pendingDev; var activeWait = _wait; bool title = _pendingTitle;
                    _pending = null; _pendingDev = null; _pendingTitle = false; _wait = null;
                    if (title)
                    {
                        // lane B418: the game's own jump to the title, at its next boundary; its answer comes back below
                        if (!game.RequestTitle()) { Notice?.Invoke(game.LastError.Length != 0 ? game.LastError : "The start screen could not be reached."); LoadCover.Fail(); }
                        else { _titleAsked = true; LoadCover.Queued(); Debug.Log("ffx: saves: quit to the start screen: jump asked"); }
                    }
                    else if (bytes == null)
                    {
                        if (!dev.HasValue || !game.RequestDevSave(dev.Value)) { Notice?.Invoke(game.LastError); LoadCover.Fail(); }
                        else
                        {
                            EquipmentMarks.EquipmentMarksStore.Current.SetSaveIdentity(
                                EquipmentMarks.EquipmentMarksStore.SaveKeyForDevSave(dev.Value), forceReload: true);
                            LoadCover.Queued();
                            Debug.Log($"ffx: saves: developer save {dev.Value} asked");
                        }
                    }
                    else if (!game.RequestSaveLoad(bytes, _classic)) { Notice?.Invoke(game.LastError); LoadCover.Fail(); }
                    else { _firedBytes = bytes; _firedWait = activeWait; _loading = true; }
                    return;
                case LoadWait.Act.Fail:
                    Drop(wait.Reason);
                    return;
                case LoadWait.Act.Cancelled:
                    Debug.Log($"ffx: saves: load: cancelled by the player; the battle still runs as it was ({wait.Elapsed(now):0.0} s)");
                    Drop(_pendingTitle ? "Quit to Start Screen cancelled." : "Loading cancelled.");
                    return;
            }
        }

        /// <summary>Lane B418: the game's answer to the title jump (refused at its boundary: the cover goes, a notice says
        /// why; jumped: the cover holds until the title's room is shown, as after a load).</summary>
        private void TickTitle(FfxGame game)
        {
            if (!_titleAsked) return;
            int result = game.TakeTitleResult();
            if (result == 0) return;
            _titleAsked = false;
            if (result > 0) { Debug.Log("ffx: saves: quit to the start screen: the game jumped to the title"); LoadQueued?.Invoke(); return; }
            LoadCover.Fail();
            Notice?.Invoke("The start screen could not be reached from here.");
        }

        private void TellWaiting()
        {
            if (_toldWaiting) return;
            _toldWaiting = true;
            WaitingOnGame?.Invoke();
        }

        /// <summary>Lane B567: what a finished save tells the player, if anything: a numbered save "Game saved.", a quick save
        /// its name, and a quiet quick save (<see cref="QuietQuickSave"/>) nothing, the report's own toast saying it.</summary>
        internal static string? SavedNotice(bool numbered, bool quiet, SaveEntry entry) =>
            numbered ? "Game saved." : quiet ? null : SaveRules.QuickSavedNotice(entry);

        /// <summary>Lane B567: whether a finished save has a picture to show with its toast (<see cref="LastPicture"/>).</summary>
        internal static bool HasPicture(bool numbered, bool quiet) => !numbered && !quiet;

        private void Drop(string reason)
        {
            _pending = null; _pendingDev = null; _pendingTitle = false; _wait = null;
            _firedBytes = null; _firedWait = null;
            LoadCover.Fail();
            Notice?.Invoke(reason);
        }

        internal void Tick(FfxGame game)
        {
            if (_packed is { } packed)
            {
                int code = game.TakeSavePack(packed, _text);
                if (code != 0)
                {
                    _packed = null;
                    var thumbnail = _thumbnail;
                    _thumbnail = null;
                    var metadata = FfxGame.SaveResponseText(_text);
                    bool numbered = _numbered, classic = _classic;
                    var overwrite = _overwrite;
                    string label = _label ?? SaveLibrary.QuickLabel;
                    string? protect = _thenLoad is { Stock: false } ? _thenLoad.Id : null;
                    bool undo = _thenLoad != null; // a save made before a load rotates with the others like it
                    var thenRead = _thenRead;
                    _numbered = false; _overwrite = null; _label = null;
                    if (code == 1)
                    {
                        _numberedWrite = numbered;
                        _write = new SaveWrite(owner: this, packed: packed, thumbnail: thumbnail, metadata: metadata,
                            label: label, protect: protect, undo: undo, thenRead: thenRead, numbered: numbered, classic: classic,
                            overwrite: overwrite).Start();
                    }
                    else
                    {
                        _thenLoad = null; _thenRead = null; _quietWrite = false;
                        Notice?.Invoke(code == -2 ? "Save details are too large." : metadata);
                        if (!numbered) QuickSaveDone?.Invoke(null);
                    }
                }
            }
            if (_write is { IsCompleted: true } write)
            {
                using var trace = new FFXU.Runtime.ReportTrace.Span("save: write finished");
                _write = null;
                bool quiet = _quietWrite;
                _quietWrite = false;
                if (write.IsCompletedSuccessfully)
                {
                    LastPicture = HasPicture(_numberedWrite, quiet) ? _png : null;
                    if (SavedNotice(_numberedWrite, quiet, write.Result) is { } saved)
                    {
                        Notice?.Invoke(saved);
                        FFXU.Runtime.ReportTrace.Mark("save: notice raised");
                    }
                    if (_numberedWrite)
                    {
                        if (_lastNumberedKey.Length > 0)
                            EquipmentMarks.EquipmentMarksStore.Current.SaveCopyTo(_lastNumberedKey, switchActive: true);
                        NumberedSaved?.Invoke();
                    }
                    else
                    {
                        if (write.Result.ShortName.Length != 0)
                            Debug.Log($"ffx: saves: quick save {write.Result.ShortName} ({write.Result.Id})");
                        string quickKey = EquipmentMarks.EquipmentMarksStore.SaveKeyOf(write.Result);
                        if (quickKey.Length > 0)
                            EquipmentMarks.EquipmentMarksStore.Current.SaveCopyTo(quickKey, switchActive: _thenLoad == null);
                        FFXU.Runtime.ReportTrace.Mark("save: marks copied");
                        if (_thenLoad != null)
                        {
                            _classic = _thenLoad.Classic;
                            _pendingLoadKey = EquipmentMarks.EquipmentMarksStore.SaveKeyOf(_thenLoad);
                            _read = _thenRead;
                            LoadCover.Begin();
                        }
                        _thenLoad = null; _thenRead = null;
                        QuickSaveDone?.Invoke(write.Result);
                    }
                }
                else
                {
                    _thenLoad = null; _thenRead = null;
                    Notice?.Invoke(write.Exception?.GetBaseException().Message ?? "Save canceled.");
                    if (!_numberedWrite) QuickSaveDone?.Invoke(null);
                }
                _png = null;
            }
            if (_read is { IsCompleted: true } read)
            {
                _read = null;
                if (!read.IsCompletedSuccessfully)
                {
                    LoadCover.Fail();
                    Notice?.Invoke(read.Exception?.GetBaseException().Message ?? "Load canceled.");
                }
                else if (!game.ValidateSaveLoad(read.Result, _classic))
                {
                    LoadCover.Fail();
                    Notice?.Invoke(game.LastError.Length != 0 ? game.LastError : "This save cannot be loaded.");
                }
                else { _pending = read.Result; _wait = new LoadWait(); _toldWaiting = false; }
            }
            TickPending(game);
            TickTitle(game);
            if (!_loading) return;
            int loaded = game.TakeSaveLoad(_text);
            if (loaded == 0) return;
            _loading = false;
            string message = loaded == -2 ? "Load details are too large." : FfxGame.SaveResponseText(_text);
            if (loaded == 1)
            {
                _firedBytes = null; _firedWait = null;
                if (_pendingLoadKey.Length > 0)
                    EquipmentMarks.EquipmentMarksStore.Current.SetSaveIdentity(_pendingLoadKey, forceReload: true);
                Notice?.Invoke(message);
                LoadCover.Queued(); LoadQueued?.Invoke();
                return;
            }
            // If the load raced with a transient game state change (or a battle was already left), keep waiting and
            // retry instead of dropping the load and leaving the player past a skipped battle.
            if (loaded == -1 && _firedBytes != null && _firedWait != null
                && (_firedWait.Left || LoadRoute.IsTransientLoadError(game.LoadAvailability, message))
                && _firedWait.Elapsed(Time.realtimeSinceStartupAsDouble) <= LoadWait.LimitSeconds)
            {
                Debug.Log($"ffx: saves: load raced with game state ({message}); retrying");
                _pending = _firedBytes; _wait = _firedWait;
                _firedBytes = null; _firedWait = null;
                return;
            }
            _firedBytes = null; _firedWait = null;
            Notice?.Invoke(message);
            LoadCover.Fail();
        }
    }
}
