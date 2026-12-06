using System;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B111 (pause-info): the build the player is. The player build writes <c>ffxu-build.txt</c> beside the executable
    /// (<c>BuildChecks</c>): the build's number (a release's, else "dev"), the commit built and whether the tree was clean.
    /// Without the file (the editor, a player from before this) everything is "unknown". An in-game bug report names it.
    /// </summary>
    public static class BuildInfo
    {
        private static string _number = "", _commit = "";
        private static bool _dirty, _loaded;

        /// <summary>The build's number ("069", "dev") or "unknown".</summary>
        public static string Number { get { Load(); return _number.Length == 0 ? "unknown" : _number; } }
        /// <summary>The commit built (short) or "unknown".</summary>
        public static string Commit { get { Load(); return _commit.Length == 0 ? "unknown" : _commit; } }

        /// <summary>"069 (`a1b2c3d4`, dev)" or "dev (`a1b2c3d4`, release, with uncommitted changes)".</summary>
        public static string Describe()
        {
            Load();
            return _number.Length == 0 && _commit.Length == 0 ? "unknown"
                : $"{Number} (`{Commit}`, {Flavour()}{(_dirty ? ", with uncommitted changes" : "")})";
        }

        /// <summary>The player's build flavour, once, for the log at start (the owner's two games of 2026-12-06 could be
        /// told apart only by their logs' times).</summary>
        public static string Line() => $"ffx: build {Describe()}";

        private static string Flavour() => BuildFlavor.IsDev ? "dev" : "release";

        internal static string? PathBesidePlayer()
        {
            string file = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "ffxu-build.txt"));
            return File.Exists(file) ? file : null;
        }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                var (number, commit, dirty) = Parse(PathBesidePlayer() is { } file ? File.ReadAllText(file) : null);
                _number = number; _commit = commit; _dirty = dirty;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>The file's "number", "commit" and "dirty" lines; anything else, or missing, reads as unknown.</summary>
        internal static (string Number, string Commit, bool Dirty) Parse(string? text)
        {
            string number = "", commit = "";
            bool dirty = false;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("number ", StringComparison.Ordinal)) number = line.Substring(7).Trim();
                else if (line.StartsWith("commit ", StringComparison.Ordinal)) commit = line.Substring(7).Trim();
                else if (line.StartsWith("dirty ", StringComparison.Ordinal))
                    dirty = line.Substring(6).Trim().Equals("yes", StringComparison.OrdinalIgnoreCase);
            }
            return (number, commit, dirty);
        }
    }
}
