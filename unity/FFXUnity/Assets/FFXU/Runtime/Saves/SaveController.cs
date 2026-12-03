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
        private bool _loading, _classic, _numbered;
        private bool _numberedWrite;
        private SaveEntry? _overwrite;
        internal SaveLibrary Library => _library;
        internal event Action? NumberedSaved;
        internal bool Busy => _packed != null || _write != null || _read != null || _loading;
        internal event Action<string>? Notice;
        internal event Action? LoadQueued;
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
                GameSaved?.Invoke(e);
                if (GuardNotice(e) is { } notice) Notice?.Invoke(notice);
            }
        }

        internal void SaveNumbered(FfxGame game, SaveEntry? overwrite, Task<byte[]?>? thumbnail = null)
        {
            if (Busy) return;
            bool classic = !game.AnywhereActive;
            Save(game, classic ? null : thumbnail);
            if (_packed == null) return;
            _numbered = true;
            _classic = classic;
            _overwrite = overwrite;
        }

        internal void Save(FfxGame game, Task<byte[]?>? thumbnail)
        {
            if (Busy) return;
            if (!game.RequestSavePack()) { Notice?.Invoke(game.LastError); return; }
            _packed = new byte[SaveLibrary.SaveSize];
            _thumbnail = thumbnail;
        }

        internal void Load(SaveEntry entry)
        {
            if (Busy) return;
            _classic = entry.Classic;
            _read = Task.Run(() => _library.Load(entry));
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
                    _numbered = false; _overwrite = null;
                    if (code == 1)
                    {
                        _numberedWrite = numbered;
                        _write = Task.Run(async () =>
                        {
                            // Disk work never depends indefinitely on a GPU callback.
                            byte[]? png = thumbnail != null && await Task.WhenAny(thumbnail, Task.Delay(2000)) == thumbnail
                                ? await thumbnail : null;
                            if (!numbered) return _library.Save(packed, metadata, png, "Quick save", false);
                            _library.WriteNumbered(classic, overwrite, packed, metadata, png);
                            return overwrite ?? new SaveEntry();
                        });
                    }
                    else Notice?.Invoke(code == -2 ? "Save details are too large." : metadata);
                }
            }
            if (_write is { IsCompleted: true } write)
            {
                _write = null;
                if (write.IsCompletedSuccessfully)
                {
                    Notice?.Invoke(_numberedWrite ? "Game saved." : "Saved here.");
                    if (_numberedWrite) NumberedSaved?.Invoke();
                }
                else Notice?.Invoke(write.Exception?.GetBaseException().Message ?? "Save canceled.");
            }
            if (_read is { IsCompleted: true } read)
            {
                _read = null;
                if (!read.IsCompletedSuccessfully) Notice?.Invoke(read.Exception?.GetBaseException().Message ?? "Load canceled.");
                else if (!game.RequestSaveLoad(read.Result, _classic)) Notice?.Invoke(game.LastError);
                else _loading = true;
            }
            if (!_loading) return;
            int loaded = game.TakeSaveLoad(_text);
            if (loaded == 0) return;
            _loading = false;
            Notice?.Invoke(loaded == -2 ? "Load details are too large." : FfxGame.SaveResponseText(_text));
            if (loaded == 1) LoadQueued?.Invoke();
        }
    }
}
