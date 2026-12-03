#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Video;

namespace FFXU.Runtime.Media
{
    public enum AudioKind { Music, Sfx, Voice }

    /// <summary>Stacked registrations for local packs and mods. Dispose a registration to remove just its override.
    /// Register and dispose on the Unity main thread. The caller owns the supplied clip.</summary>
    public static class AudioReplacements
    {
        public sealed class Sound
        {
            public AudioClip Clip { get; }
            public bool Loop { get; }
            public float Gain { get; }
            internal Sound(AudioClip clip, bool loop, float gain) => (Clip, Loop, Gain) = (clip, loop, gain);
        }

        public sealed class Movie
        {
            public VideoClip? Clip { get; }
            public string? LocalPath { get; }
            public bool ReplaceSound { get; }
            internal Movie(VideoClip? clip, string? path, bool replaceSound)
                => (Clip, LocalPath, ReplaceSound) = (clip, path, replaceSound);
        }

        private static readonly Registry<(AudioKind, int), Sound> Sounds = new();
        private static readonly Registry<string, Movie> Movies = new();
        private static bool _enabled = true;
        public static bool Enabled
        {
            get => _enabled;
            set { if (_enabled != value) { _enabled = value; Revision++; } }
        }
        internal static int Revision { get; private set; }

        public static IDisposable Register(AudioKind kind, int id, AudioClip clip, bool loop = false, float gain = 1)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            if (kind < AudioKind.Music || kind > AudioKind.Voice) throw new ArgumentOutOfRangeException(nameof(kind));
            if (float.IsNaN(gain) || float.IsInfinity(gain) || gain < 0) throw new ArgumentOutOfRangeException(nameof(gain));
            return Sounds.Add((kind, id), new Sound(clip, loop, gain));
        }

        public static IDisposable RegisterMovie(string id, VideoClip clip, bool replaceSound = true)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            return Movies.Add(ValidateMovieKey(id), new Movie(clip, null, replaceSound));
        }

        /// <summary>The movie file types a replacement may be (what Unity's VideoPlayer decodes on the desktop).</summary>
        public static readonly IReadOnlyList<string> MovieExtensions = new[] { ".webm", ".mp4", ".m4v", ".mov" };

        /// <summary>Folders that confine <see cref="RegisterMovieFile"/>: when not empty, a movie file must lie under one
        /// of them (a full-path prefix plus a separator, so <c>..</c> and sibling folders are refused). Packs add
        /// their own folder; empty allows any local file.</summary>
        public static readonly List<string> AllowedRoots = new();

        /// <summary>Registers a local movie file. The path must be fully qualified and local (no drive-relative <c>C:file</c>, no UNC share, no device path),
        /// name an existing <c>.webm</c>, <c>.mp4</c>, <c>.m4v</c> or <c>.mov</c> file, and lie under <paramref name="root"/>
        /// (or one of <see cref="AllowedRoots"/>) when given. Throws <see cref="ArgumentException"/> otherwise.</summary>
        public static IDisposable RegisterMovieFile(string id, string path, bool replaceSound = true, string? root = null)
        {
            var key = ValidateMovieKey(id);
            return Movies.Add(key, new Movie(null, ValidateMovieFile(path, root), replaceSound));
        }

        internal static string ValidateMovieFile(string path, string? root = null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A movie file path is required.", nameof(path));
            if (IsRemoteOrDevice(path) || !System.IO.Path.IsPathFullyQualified(path))
                throw new ArgumentException($"A movie file must be a full local path: {path}", nameof(path));
            string full = System.IO.Path.GetFullPath(path);
            if (IsRemoteOrDevice(full)) throw new ArgumentException($"A movie file must be a local path: {path}", nameof(path));
            string ext = System.IO.Path.GetExtension(full);
            bool known = false;
            foreach (var allowed in MovieExtensions)
                known |= string.Equals(ext, allowed, StringComparison.OrdinalIgnoreCase);
            if (!known) throw new ArgumentException($"A movie file must be one of {string.Join(", ", MovieExtensions)}: {path}", nameof(path));
            var roots = root != null ? new List<string> { root } : AllowedRoots;
            if (roots.Count > 0)
            {
                bool inside = false;
                foreach (var r in roots) inside |= Under(full, r);
                if (!inside) throw new ArgumentException($"A movie file must lie under its pack's folder: {path}", nameof(path));
            }
            if (!System.IO.File.Exists(full)) throw new ArgumentException($"No such movie file: {path}", nameof(path));
            return full;
        }

        private static bool IsRemoteOrDevice(string path)
            => path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)
            || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal);

        private static bool Under(string full, string root)
        {
            if (string.IsNullOrWhiteSpace(root) || IsRemoteOrDevice(root) || !System.IO.Path.IsPathFullyQualified(root)) return false;
            string r = System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            var cmp = Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return full.Length > r.Length + 1 && full.StartsWith(r, cmp)
                && (full[r.Length] == System.IO.Path.DirectorySeparatorChar || full[r.Length] == System.IO.Path.AltDirectorySeparatorChar);
        }

        public static Sound? Find(AudioKind kind, int id) => Enabled ? Sounds.Find((kind, id)) : null;

        public static Movie? FindMovie(string id)
        {
            if (!Enabled) return null;
            var key = MovieKey(id);
            var exact = Movies.Find(key);
            if (exact != null || key.Length < 4) return exact;
            // The stock names use _us or _jp. A language-neutral pack may register just the stem.
            return key.EndsWith("_us", StringComparison.Ordinal) || key.EndsWith("_jp", StringComparison.Ordinal)
                ? Movies.Find(key.Substring(0, key.Length - 3)) : null;
        }

        internal static int[] Ids(AudioKind kind)
        {
            if (!Enabled) return Array.Empty<int>();
            var ids = new List<int>();
            foreach (var key in Sounds.Keys)
                if (key.Item1 == kind) ids.Add(key.Item2);
            return ids.ToArray();
        }

        private static string MovieKey(string id)
        {
            int i = Math.Max(id.LastIndexOf('/'), id.LastIndexOf('\\'));
            var key = id.Substring(i + 1);
            int ext = key.LastIndexOf('.');
            return (ext < 0 ? key : key.Substring(0, ext)).ToLowerInvariant();
        }

        private static string ValidateMovieKey(string id)
        {
            var key = MovieKey(id);
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A movie id is required.", nameof(id));
            return key;
        }

        private sealed class Registry<TKey, TValue> where TValue : class
        {
            private readonly Dictionary<TKey, List<Token>> _entries = new();
            public IEnumerable<TKey> Keys => _entries.Keys;
            public TValue? Find(TKey key) => _entries.TryGetValue(key, out var stack) ? stack[stack.Count - 1].Value : null;
            public IDisposable Add(TKey key, TValue value)
            {
                if (!_entries.TryGetValue(key, out var stack)) _entries.Add(key, stack = new List<Token>());
                var token = new Token(this, key, value);
                stack.Add(token);
                Revision++;
                return token;
            }

            private sealed class Token : IDisposable
            {
                private Registry<TKey, TValue>? _owner;
                private readonly TKey _key;
                public readonly TValue Value;
                public Token(Registry<TKey, TValue> owner, TKey key, TValue value) => (_owner, _key, Value) = (owner, key, value);
                public void Dispose()
                {
                    if (_owner == null) return;
                    var stack = _owner._entries[_key];
                    stack.Remove(this);
                    if (stack.Count == 0) _owner._entries.Remove(_key);
                    _owner = null;
                    Revision++;
                }
            }
        }
    }
}
