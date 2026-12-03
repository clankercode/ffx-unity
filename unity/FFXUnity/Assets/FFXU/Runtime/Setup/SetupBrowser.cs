#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FFXU.Runtime.Setup
{
    /// <summary>
    /// The folder browser's model: what a folder holds and whether it is a game folder, its breadcrumbs, the quick
    /// places and path completion. Read-only filesystem work, run on a worker by the caller.
    /// </summary>
    public static class SetupBrowser
    {
        public const int MaxFolders = 400;

        /// <summary>One folder in view.</summary>
        public sealed class Folder
        {
            public readonly string Path;
            /// <summary>Null when the folder holds the game; else the first missing file ("FFX.exe", ...).</summary>
            public readonly string? Missing;
            public readonly IReadOnlyList<string> Subfolders;
            public readonly bool Exists, Truncated;
            internal Folder(string path, string? missing, IReadOnlyList<string> subfolders, bool exists, bool truncated)
                => (Path, Missing, Subfolders, Exists, Truncated) = (path, missing, subfolders, exists, truncated);
        }

        /// <summary>The first file the game needs that <paramref name="path"/> lacks, or null.</summary>
        public static string? MissingGameFile(string path) =>
            SetupDiscovery.MissingFile(path) ?? (File.Exists(System.IO.Path.Combine(path, "msvcr110.dll")) ? null : "msvcr110.dll");

        /// <summary>Lists <paramref name="path"/> (at most <see cref="MaxFolders"/> subfolders, by name) and checks it.</summary>
        public static Folder Inspect(string path)
        {
            string full = Full(path) ?? path;
            if (!Directory.Exists(full)) return new Folder(full, "FFX.exe", Array.Empty<string>(), false, false);
            var names = new List<string>();
            bool truncated = false;
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(full))
                {
                    var name = System.IO.Path.GetFileName(dir);
                    if (name.Length == 0 || name[0] == '.') continue; // hidden folders on Unix
                    if (names.Count == MaxFolders * 4) { truncated = true; break; }
                    names.Add(name);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            if (names.Count > MaxFolders) { names.RemoveRange(MaxFolders, names.Count - MaxFolders); truncated = true; }
            string? missing;
            try { missing = MissingGameFile(full); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { missing = "FFX.exe"; }
            return new Folder(full, missing, names, true, truncated);
        }

        /// <summary>The absolute form of a typed path, or null when it is not a path.</summary>
        public static string? Full(string typed)
        {
            typed = typed.Trim().Trim('"');
            if (typed.Length == 0) return null;
            try
            {
                var full = System.IO.Path.GetFullPath(typed);
                var root = System.IO.Path.GetPathRoot(full) ?? "";
                return full.Length > root.Length ? full.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar) : full;
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        }

        /// <summary>The breadcrumbs of <paramref name="path"/>: (label, folder) from the root down.</summary>
        public static IReadOnlyList<(string Label, string Path)> Crumbs(string path)
        {
            var crumbs = new List<(string, string)>();
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            {
                string name = dir.Parent == null ? dir.FullName.TrimEnd('\\') : dir.Name;
                crumbs.Add((name.Length == 0 ? System.IO.Path.DirectorySeparatorChar.ToString() : name, dir.FullName));
            }
            crumbs.Reverse();
            return crumbs;
        }

        /// <summary>
        /// The completions of a typed path: the subfolders of its parent whose names start with its last part
        /// (case-insensitive), at most <paramref name="limit"/>.
        /// </summary>
        public static IReadOnlyList<string> Complete(string typed, int limit = 6)
        {
            var full = Full(typed);
            if (full == null || Directory.Exists(full) && typed.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                return Array.Empty<string>();
            var parent = System.IO.Path.GetDirectoryName(full);
            var prefix = System.IO.Path.GetFileName(full);
            if (parent == null || prefix.Length == 0 || !Directory.Exists(parent)) return Array.Empty<string>();
            try
            {
                return Directory.EnumerateDirectories(parent)
                    .Where(d => System.IO.Path.GetFileName(d).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(d, full, StringComparison.Ordinal))
                    .Take(limit * 8).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).Take(limit).ToArray();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
        }

        /// <summary>
        /// Places a person keeps games in: home, then the drives (Windows) or the root and the mounts under /mnt,
        /// /media, /run/media and top-level mounts (Linux), skipping system and virtual filesystems.
        /// </summary>
        public static IReadOnlyList<(string Label, string Path)> Places(string? home)
        {
            var places = new List<(string, string)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(string label, string path) { if (seen.Add(path)) places.Add((label, path)); }
            if (!string.IsNullOrEmpty(home)) Add("Home", home!);
            // Best effort: a drive the runtime cannot describe is left out; it never breaks the picker.
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch (Exception) { drives = Array.Empty<DriveInfo>(); }
            var mounts = new List<(string? Name, string? Format, DriveType Type)>();
            foreach (var drive in drives)
            {
                try { mounts.Add((drive.Name, drive.IsReady ? drive.DriveFormat : null, drive.DriveType)); }
                catch (Exception) { }
            }
            foreach (var mount in UsefulMounts(mounts, System.IO.Path.DirectorySeparatorChar == '\\'))
                Add(mount, mount);
            return places;
        }

        private static readonly string[] VirtualFormats = {
            "proc", "sysfs", "tmpfs", "devtmpfs", "devpts", "cgroup", "cgroup2", "securityfs", "pstore", "efivarfs",
            "bpf", "debugfs", "tracefs", "configfs", "fusectl", "mqueue", "hugetlbfs", "autofs", "binfmt_misc",
            "squashfs", "overlay", "nsfs", "ramfs", "rpc_pipefs", "fuse.portal", "fuse.gvfsd-fuse", "selinuxfs",
        };
        private static readonly string[] SystemRoots = { "/proc", "/sys", "/dev", "/run", "/boot", "/snap", "/var", "/usr", "/etc", "/tmp", "/opt", "/srv", "/lib", "/bin", "/sbin" };

        /// <summary>The mounts worth offering, in order (testable without real drives).</summary>
        /// <remarks>A mount's name or format may be null (Mono reports no format for some mounts, such as an autofs
        /// mount point not mounted yet): an unnamed mount is skipped, an unknown format is treated as a real one.</remarks>
        public static IReadOnlyList<string> UsefulMounts(IEnumerable<(string? Name, string? Format, DriveType Type)> mounts, bool windows)
        {
            var result = new List<string>();
            foreach (var (name, format, type) in mounts)
            {
                if (string.IsNullOrEmpty(name) || type is DriveType.CDRom or DriveType.Ram) continue;
                if (windows) { result.Add(name!); continue; }
                var path = name!.Length > 1 ? name.TrimEnd('/') : name;
                if (!string.IsNullOrEmpty(format) && Array.IndexOf(VirtualFormats, format!.ToLowerInvariant()) >= 0) continue;
                bool media = path.StartsWith("/mnt/", StringComparison.Ordinal) || path.StartsWith("/media/", StringComparison.Ordinal)
                    || path.StartsWith("/run/media/", StringComparison.Ordinal);
                bool topLevel = path.LastIndexOf('/') == 0 && path.Length > 1
                    && Array.IndexOf(SystemRoots, path) < 0 && path != "/home" && path != "/root";
                if (path == "/" || media || topLevel) result.Add(path);
            }
            return result;
        }

        /// <summary>A folder's display name for "Use ‘…’" (the last part, or the whole root).</summary>
        public static string Name(string path)
        {
            var name = System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
            return name.Length > 0 ? name : path;
        }

        /// <summary>
        /// The path with a zero-width break after each separator, so a long path wraps at folder boundaries
        /// instead of overflowing (UI Toolkit wraps only at spaces otherwise).
        /// </summary>
        public static string Wrappable(string path) =>
            path.Replace("/", "/​").Replace("\\", "\\​");
    }
}
