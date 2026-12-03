#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.Saves
{
    /// <summary>Poll on the main thread, including while the pause menu is closed.</summary>
    internal sealed class SaveController
    {
        private readonly SaveLibrary _library;
        private readonly byte[] _text = new byte[2048];
        private byte[]? _packed;
        private byte[]? _thumbnail;
        private Task<SaveEntry>? _write;
        private Task<byte[]>? _read;
        private bool _loading, _classic;
        internal bool Busy => _packed != null || _write != null || _read != null || _loading;
        internal event Action<string>? Notice;
        internal event Action? LoadQueued;
        internal SaveController(string data) => _library = new SaveLibrary(data);
        internal Task<List<SaveEntry>> Read() => Task.Run(_library.Read);
        internal Task Delete(SaveEntry entry) => Task.Run(() => _library.Delete(entry));
        internal Task Keep(SaveEntry entry) => Task.Run(() => _library.Keep(entry, entry.Label));

        internal void Save(FfxGame game, byte[]? thumbnail)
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
                    if (code == 1) _write = Task.Run(() => _library.Save(packed, metadata, thumbnail, "Quick save", false));
                    else Notice?.Invoke(code == -2 ? "Save details are too large." : metadata);
                }
            }
            if (_write is { IsCompleted: true } write)
            {
                _write = null;
                if (write.IsCompletedSuccessfully) Notice?.Invoke("Saved here.");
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
