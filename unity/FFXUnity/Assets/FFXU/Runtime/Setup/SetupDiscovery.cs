#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FFXU.Runtime.Setup
{
    public static class SetupDiscovery
    {
        public sealed class Candidate
        {
            public readonly string Path, Source;
            public readonly string? Missing;
            internal Candidate(string path, string source, string? missing) => (Path, Source, Missing) = (path, source, missing);
        }

        private static bool Windows => Path.DirectorySeparatorChar == '\\';
        private static StringComparer PathComparer => Windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        public static string? MissingFile(string path)
        {
            if (!File.Exists(Path.Combine(path, "FFX.exe"))) return "FFX.exe";
            return File.Exists(Path.Combine(path, "data", "FFX_Data.vbf")) ? null : "data/FFX_Data.vbf";
        }

        /// <summary>What a search found: every game copy (in search order) and every Steam library it read.</summary>
        public sealed class Result
        {
            public readonly IReadOnlyList<Candidate> Candidates;
            /// <summary>Every Steam library folder found, with or without a copy of the game (for quick links).</summary>
            public readonly IReadOnlyList<string> Libraries;
            internal Result(IReadOnlyList<Candidate> candidates, IReadOnlyList<string> libraries) => (Candidates, Libraries) = (candidates, libraries);
        }

        // Caller runs this on a worker; return a snapshot, not a filesystem-backed iterator.
        // Paths are compared resolved (Steam's ~/.steam/steam, ~/.steam/root and ~/.local/share/Steam are usually one
        // folder); the first spelling found is the one shown. A library or path that cannot be read is skipped.
        public static Result Search(string? argument, string? environment, string? saved, IEnumerable<string>? steamRoots = null)
        {
            var candidates = new List<Candidate>();
            var libraries = new List<string>();
            var known = new HashSet<string>(PathComparer);
            var seenLibraries = new HashSet<string>(PathComparer);
            void Add(string? path, string source)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                var normalized = Absolute(path!);
                if (!known.Add(normalized == null ? path! : Resolved(normalized))) return;
                string? missing;
                try { missing = normalized == null ? "FFX.exe" : MissingFile(normalized); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { missing = "FFX.exe"; }
                candidates.Add(new Candidate(normalized ?? path!, source, missing));
            }
            Add(argument, "Command line");
            Add(environment, "Environment");
            Add(saved, "Saved choice");
            foreach (var root in steamRoots ?? SteamRoots())
            {
                var libraryRoot = Absolute(root);
                if (libraryRoot == null || !Directory.Exists(Path.Combine(libraryRoot, "steamapps"))) continue;
                InspectLibrary(libraryRoot);
                foreach (var library in LibraryPaths(Read(Combine(libraryRoot, "steamapps", "libraryfolders.vdf"))))
                    if (Absolute(library) is { } absolute && IsFullyQualified(library)) InspectLibrary(absolute);
            }
            return new Result(candidates, libraries);

            void InspectLibrary(string library)
            {
                try
                {
                    if (!seenLibraries.Add(Resolved(library))) return;
                    libraries.Add(library);
                    var apps = Path.Combine(library, "steamapps");
                    if (InstallDirectory(Read(Path.Combine(apps, "appmanifest_359870.acf"))) is { } dir)
                        Add(Path.Combine(apps, "common", dir), "Steam");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            }
        }

        private static bool IsFullyQualified(string path)
        {
            try { return Path.IsPathFullyQualified(path); }
            catch (ArgumentException) { return false; }
        }

        private static string Combine(params string[] parts)
        {
            try { return Path.Combine(parts); }
            catch (ArgumentException) { return ""; }
        }

        /// <summary>The path with symlinks resolved where the platform can (for de-duplication only).</summary>
        internal static string Resolved(string path)
        {
            if (Windows) return path;
            try
            {
                var real = realpath(path, IntPtr.Zero);
                if (real == IntPtr.Zero) return path;
                try { return Marshal.PtrToStringUTF8(real) ?? path; }
                finally { free(real); }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return path; }
        }

        [DllImport("libc", EntryPoint = "realpath", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr realpath([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr resolved);
        [DllImport("libc", EntryPoint = "free", ExactSpelling = true)]
        private static extern void free(IntPtr pointer);

        /// <summary>
        /// A run no person is driving: a self-test (including --selftest-firstrun), a benchmark or shot run, or a
        /// batch-mode player. Such runs read only the Steam root and save folder they are given.
        /// </summary>
        public static bool AutomatedRun(IReadOnlyList<string> args)
        {
            for (int i = 1; i < args.Count; i++)
            {
                if (args[i].Equals("-batchmode", StringComparison.OrdinalIgnoreCase)) return true;
                foreach (var flag in Boot.SelfEndingFlags)
                    if (args[i].StartsWith(flag, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        internal static IEnumerable<string> SteamRoots()
        {
            var single = Environment.GetEnvironmentVariable("FFXU_STEAM_ROOT");
            if (!string.IsNullOrWhiteSpace(single)) { yield return single; yield break; }
            // Automated runs get a fake root (FFXU_STEAM_ROOT) or none: never the machine's own Steam.
            if (AutomatedRun(Environment.GetCommandLineArgs())) yield break;
            if (Windows)
            {
                var user = RegistryPath(unchecked((int)0x80000001), @"Software\Valve\Steam", "SteamPath");
                if (user != null) yield return user;
                var machine = RegistryPath(unchecked((int)0x80000002), @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
                if (machine != null) yield return machine;
                yield break;
            }
            var home = Environment.GetEnvironmentVariable("HOME");
            if (string.IsNullOrWhiteSpace(home)) yield break;
            foreach (string part in new[] { ".steam/steam", ".steam/root", ".local/share/Steam",
                ".var/app/com.valvesoftware.Steam/.local/share/Steam", "snap/steam/common/.local/share/Steam",
                "snap/steam/current/.local/share/Steam" })
                yield return Path.Combine(home, part);
        }

        // Unity's .NET Standard player profile does not ship RegistryKey.
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int RegGetValueW(IntPtr root, string key, string name, uint flags,
            IntPtr type, StringBuilder? data, ref uint bytes);

        private static string? RegistryPath(int root, string key, string name)
        {
            const uint stringValue = 2;
            uint bytes = 0;
            if (RegGetValueW(new IntPtr(root), key, name, stringValue, IntPtr.Zero, null, ref bytes) != 0 || bytes < 2 || bytes > 65536)
                return null;
            var text = new StringBuilder((int)(bytes / 2));
            return RegGetValueW(new IntPtr(root), key, name, stringValue, IntPtr.Zero, text, ref bytes) == 0 ? text.ToString() : null;
        }

        private static string? Absolute(string path)
        {
            try
            {
                var full = Path.GetFullPath(path);
                var root = Path.GetPathRoot(full);
                int end = full.Length;
                while (end > root.Length && (full[end - 1] == Path.DirectorySeparatorChar || full[end - 1] == Path.AltDirectorySeparatorChar)) end--;
                return full.Substring(0, end);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return null; }
        }

        private static string Read(string path)
        {
            if (path.Length == 0) return "";
            try
            {
                using var stream = File.OpenRead(path);
                if (stream.Length > 8 * 1024 * 1024) return "";
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return ""; }
        }

        public static IReadOnlyList<string> LibraryPaths(string text)
        {
            var paths = new List<string>();
            if (ValveKeyValues.Parse(text)?.Child("libraryfolders")?.Children is not { } libraries) return paths;
            foreach (var entry in libraries)
                if (uint.TryParse(entry.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                    && (entry.Value.Text ?? entry.Value.Child("path")?.Text) is { Length: > 0 } path)
                    paths.Add(path);
            return paths;
        }

        public static string? InstallDirectory(string text)
        {
            var name = ValveKeyValues.Parse(text)?.Child("AppState")?.Child("installdir")?.Text;
            return name == null || string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0
                ? null : name;
        }
    }
}
