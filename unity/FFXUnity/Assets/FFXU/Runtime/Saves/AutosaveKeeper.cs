#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace FFXU.Runtime.Saves
{
    /// <summary>
    /// "Copy every new autosave to a new slot" (the owner, 2026-12-04; the F12 developer panel's checkbox). While it's
    /// on, each new write of the active book's autosave (<c>ffx_000</c>, written by the game on map entry) is copied
    /// byte for byte, with its sidecar and picture, to the next free numbered slot of the same book
    /// (<see cref="SaveLibrary.CopyAutosave"/>). Books never mix.
    ///
    /// A new write is a change of the file's write time or size since it was last seen. The autosave present when
    /// the option is turned on, or when the game starts, is the baseline and is not copied. A change is copied once
    /// the file has looked the same for <see cref="SettleSeconds"/>, so a write in progress is never copied.
    /// The file is checked at most twice a second, from <see cref="Tick"/> on the main thread; the copy runs on a worker.
    ///
    /// Every running game shares the option (one file in the data folder), so two games on one folder both see each
    /// new autosave (the owner, 2026-12-06: byte-identical pairs, and a copy that failed on a slot the other game had
    /// just taken). The copy goes through <see cref="SaveLibrary.CopyAutosaveOnce"/>: under a lock between processes,
    /// and skipped when that autosave's content was the last one kept, so each autosave write is copied once.
    /// </summary>
    public sealed class AutosaveKeeper
    {
        public const double CheckSeconds = .5, SettleSeconds = 1;
        private const string SettingFile = "dev-autosave-copies.json";
        private readonly SaveLibrary _library;
        private readonly string _settingPath;
        private bool _enabled, _copyClassic;
        private bool? _book; // the book the baseline belongs to (true: Classic)
        private Stamp _seen, _pending;
        private double _next, _pendingSince;
        private Task<SaveEntry?>? _copy;

        public event Action<string>? Notice;
        public int Copies { get; private set; }
        /// <summary>Autosaves another game had already copied (skipped here).</summary>
        public int Skipped { get; private set; }
        /// <summary>Whether <see cref="Tick"/> has anything to do (the caller can skip asking for the book).</summary>
        public bool Wants => _enabled || _copy != null;
        public bool Copying => _copy != null;

        public AutosaveKeeper(SaveLibrary library, string data)
        {
            _library = library;
            _settingPath = Path.Combine(data, SettingFile);
            _enabled = ReadSetting(_settingPath);
        }

        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                _book = null; // a fresh baseline: the autosave already there is not copied
                WriteSetting(_settingPath, value);
            }
        }

        /// <summary>Call every frame with the active book (true: Classic). Cheap when off or between checks, where it
        /// allocates nothing either (<c>AutosaveKeeperTickTests</c>).</summary>
        public void Tick(bool classic, double now)
        {
            if (_copy is { IsCompleted: true } copy)
            {
                _copy = null;
                if (copy.IsCompletedSuccessfully && copy.Result == null)
                {
                    Skipped++;
                    Debug.Log("ffx: saves: autosave already copied by another game on this folder; not copied again");
                }
                else if (copy.IsCompletedSuccessfully)
                {
                    Copies++;
                    string book = _copyClassic ? "Classic" : "Anywhere";
                    Notice?.Invoke($"Autosave copied to {book} slot {copy.Result!.Id}.");
                    Debug.Log($"ffx: saves: autosave copied to {book} slot {copy.Result!.Id}");
                }
                else
                {
                    string why = copy.Exception?.GetBaseException().Message ?? "canceled";
                    Notice?.Invoke($"Could not copy the autosave: {why}");
                    Debug.LogWarning($"ffx: saves: autosave copy failed: {why}");
                }
            }
            if (!_enabled || _copy != null || now < _next) return;
            _next = now + CheckSeconds;
            var stamp = Stamp.Of(_library.AutosavePath(classic));
            if (_book != classic)
            {
                _book = classic;
                _seen = _pending = stamp;
                return;
            }
            if (stamp.Equals(_seen)) { _pending = stamp; return; }
            if (!stamp.Equals(_pending)) { _pending = stamp; _pendingSince = now; return; }
            if (now - _pendingSince < SettleSeconds || !stamp.Exists) return;
            _seen = stamp;
            _copyClassic = classic;
            _copy = CopyOnWorker(classic);
        }

        /// <summary>
        /// Starts the copy of the book's autosave on a worker. A method of its own, and called only when a copy starts:
        /// the lambda takes <paramref name="classic"/> with it, and C# makes a method's closure on entering the method
        /// that holds the lambda. In <see cref="Tick"/> that was one on every call, every frame while copying is on,
        /// for work that starts a few times a minute at most (lane B378).
        /// </summary>
        private Task<SaveEntry?> CopyOnWorker(bool classic) => Task.Run(() => _library.CopyAutosaveOnce(classic));

        private static bool ReadSetting(string path)
        {
            try { return File.Exists(path) && File.ReadAllText(path).Contains("\"enabled\":true"); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static void WriteSetting(string path, bool value)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, value ? "{\"enabled\":true}\n" : "{\"enabled\":false}\n");
            }
            catch (IOException e) { Debug.LogWarning($"ffx: saves: could not store the autosave copy option ({e.Message})"); }
            catch (UnauthorizedAccessException e) { Debug.LogWarning($"ffx: saves: could not store the autosave copy option ({e.Message})"); }
        }

        /// <summary>What identifies one write of the file: its write time and size (or that it's missing).</summary>
        internal readonly struct Stamp : IEquatable<Stamp>
        {
            internal readonly bool Exists;
            internal readonly long Ticks, Length;
            private Stamp(bool exists, long ticks, long length) { Exists = exists; Ticks = ticks; Length = length; }

            internal static Stamp Of(string? path)
            {
                if (path == null) return default;
                try
                {
                    var info = new FileInfo(path);
                    return info.Exists ? new Stamp(true, info.LastWriteTimeUtc.Ticks, info.Length) : default;
                }
                catch (IOException) { return default; }
                catch (UnauthorizedAccessException) { return default; }
            }

            public bool Equals(Stamp other) => Exists == other.Exists && Ticks == other.Ticks && Length == other.Length;
            public override bool Equals(object? obj) => obj is Stamp other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(Exists, Ticks, Length);
        }
    }
}
