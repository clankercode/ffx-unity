// FFXU (lane B134, enemy-editor): discovers enabled file mods from FFXU's mods folder at boot
// and hands them to native ffx_host::mods::setup, respecting the exact same switches as Lua mods.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Resolves which mods in <c>&lt;data&gt;/mods</c> (or <c>--mods-dir=</c>) provide game files and should be
    /// mounted by <c>ffx_host::mods::setup</c> at boot. Pure discovery methods are testable in EditMode without
    /// booting the game.
    /// </summary>
    public static class FileModDiscovery
    {
        public sealed class FileModEntry
        {
            public string Id = "";
            public string Name = "";
            public int FileCount;
        }

        public sealed class Plan
        {
            public bool ModsEnabled;
            public bool AllowLiveOverlay;
            public List<string> Roots = new List<string>();
            public List<string> EnabledFileModIds = new List<string>();
            public List<FileModEntry> EnabledFileMods = new List<FileModEntry>();
        }

        /// <summary>Active mods directory for this run (matches <c>ModRuntime.Folder</c>).</summary>
        public static string ResolveModsFolder(Func<string, string?> arg)
        {
            var custom = arg("mods-dir");
            return !string.IsNullOrEmpty(custom) ? Path.GetFullPath(custom) : Path.Combine(Paths.Data, "mods");
        }

        /// <summary>Computes the boot-time file mod plan for the given settings and CLI switches.</summary>
        public static Plan BuildPlan(
            UserSettings settings,
            Func<string, string?> arg,
            Func<string, bool> flag,
            bool automated,
            bool isDevBuild,
            string? modsFolderOverride = null,
            string? bundledFolderOverride = null)
        {
            var plan = new Plan();
            plan.ModsEnabled = UserSettings.ModsForRun(settings.Mods, arg, flag, automated);
            // Live overrides (in-game editor saves and Lua API v3) are active when mods are enabled or in dev builds.
            plan.AllowLiveOverlay = plan.ModsEnabled || isDevBuild;
            if (!plan.ModsEnabled) return plan;

            string primary = modsFolderOverride ?? ResolveModsFolder(arg);
            if (!string.IsNullOrEmpty(primary) && Directory.Exists(primary))
                plan.Roots.Add(primary);
            if (!flag("no-bundled-mods"))
            {
                string? bundled = bundledFolderOverride ?? Path.Combine(Application.streamingAssetsPath, "mods");
                if (!string.IsNullOrEmpty(bundled) && Directory.Exists(bundled) && !plan.Roots.Contains(bundled))
                    plan.Roots.Add(bundled);
            }

            if (plan.Roots.Count == 0) return plan;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var entries = new List<FileModEntry>();
            foreach (var root in plan.Roots)
            {
                string[] dirs;
                try { dirs = Directory.GetDirectories(root); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { continue; }
                Array.Sort(dirs, StringComparer.Ordinal);
                foreach (var dir in dirs)
                {
                    string folder = Path.GetFileName(dir);
                    if (string.IsNullOrEmpty(folder) || folder.StartsWith(".", StringComparison.Ordinal)) continue;
                    var (id, name, defaultEnabled) = ReadManifestMeta(dir, folder);
                    if (!seen.Add(id)) continue;
                    bool on = IsEnabled(id, folder, defaultEnabled, settings.EnabledMods, settings.DisabledMods);
                    if (!on) continue;
                    int files = CountGameFiles(dir);
                    if (files > 0) entries.Add(new FileModEntry { Id = id, Name = name, FileCount = files });
                }
            }
            entries.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            plan.EnabledFileMods = entries;
            var ids = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++) ids.Add(entries[i].Id);
            plan.EnabledFileModIds = ids;
            return plan;
        }

        /// <summary>Whether <paramref name="modDir"/> contains a <c>files/</c>, <c>ffx_ps2/</c>, or <c>ffx_data/</c>
        /// directory with at least one file.</summary>
        public static bool HasGameFiles(string modDir) => CountGameFiles(modDir) > 0;

        /// <summary>Counts game archive files inside <c>files/</c> (or legacy <c>ffx_ps2/</c>, <c>ffx_data/</c>).</summary>
        public static int CountGameFiles(string modDir)
        {
            if (string.IsNullOrEmpty(modDir) || !Directory.Exists(modDir)) return 0;
            string filesSub = Path.Combine(modDir, "files");
            if (Directory.Exists(filesSub)) return CountFilesUnder(filesSub);
            int total = 0;
            string ps2 = Path.Combine(modDir, "ffx_ps2");
            if (Directory.Exists(ps2)) total += CountFilesUnder(ps2);
            string data = Path.Combine(modDir, "ffx_data");
            if (Directory.Exists(data)) total += CountFilesUnder(data);
            return total;
        }

        private static int CountFilesUnder(string root)
        {
            int count = 0;
            try
            {
                var stack = new Stack<string>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    var cur = stack.Pop();
                    foreach (var _ in Directory.EnumerateFiles(cur)) count++;
                    foreach (var sub in Directory.EnumerateDirectories(cur))
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(sub);
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return count;
        }

        private static bool IsEnabled(string id, string folder, bool defaultEnabled, string[]? enabledMods, string[]? disabledMods)
        {
            if (disabledMods != null && (Array.IndexOf(disabledMods, id) >= 0 || (folder != id && Array.IndexOf(disabledMods, folder) >= 0))) return false;
            if (enabledMods != null && (Array.IndexOf(enabledMods, id) >= 0 || (folder != id && Array.IndexOf(enabledMods, folder) >= 0))) return true;
            return defaultEnabled;
        }

        /// <summary>Lightweight reader for <c>id</c>, <c>name</c> and <c>enabled</c> in <c>mod.toml</c> before game boot
        /// (avoids pulling FFXU.Modding into FFXU.Runtime).</summary>
        private static (string Id, string Name, bool DefaultEnabled) ReadManifestMeta(string dir, string folder)
        {
            string manifest = Path.Combine(dir, "mod.toml");
            if (!File.Exists(manifest)) return (folder, folder, false); // matches ffx-host: no mod.toml -> off by default
            string id = folder;
            string name = "";
            bool enabled = true;
            bool inSection = false;
            try
            {
                foreach (var raw in File.ReadLines(manifest))
                {
                    var line = StripComment(raw).Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith("[", StringComparison.Ordinal)) { inSection = true; continue; }
                    if (inSection) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if ((key == "id" || key == "name") && val.Length >= 2 && (val[0] == '"' || val[0] == '\'') && val[val.Length - 1] == val[0])
                    {
                        string parsed = val.Substring(1, val.Length - 2).Trim();
                        if (parsed.Length > 0)
                        {
                            if (key == "id") id = parsed;
                            else name = parsed;
                        }
                    }
                    else if (key == "enabled")
                    {
                        if (val == "false") enabled = false;
                        else if (val == "true") enabled = true;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return (folder, folder, false); }
            return (id, name.Length > 0 ? name : id, enabled);
        }

        private static string StripComment(string line)
        {
            bool inDouble = false, inSingle = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\\' && inDouble && i + 1 < line.Length) { i++; continue; }
                if (c == '"' && !inSingle) inDouble = !inDouble;
                else if (c == '\'' && !inDouble) inSingle = !inSingle;
                else if (c == '#' && !inDouble && !inSingle) return line.Substring(0, i);
            }
            return line;
        }

        private static readonly HashSet<string> Mounted = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Whether mod <paramref name="id"/>'s game files were handed to the game at this boot (review B134: they
        /// stay mounted until a restart, whatever its switch says since).</summary>
        public static bool MountedAtBoot(string id) => Mounted.Contains(id);

        /// <summary>Configures native file mods right before <see cref="FfxGame.Start"/> and logs each mod and its file count.</summary>
        internal static Plan ConfigureBeforeStart(UserSettings settings)
        {
            var plan = BuildPlan(settings, GameSettings.Arg, GameSettings.Flag, UserSettings.Automated, BuildFlavor.IsDev);
            FfxGame.ConfigureMods(plan.Roots, plan.EnabledFileModIds, plan.AllowLiveOverlay);
            Mounted.Clear();
            Mounted.UnionWith(plan.EnabledFileModIds);
            if (plan.EnabledFileMods.Count > 0)
            {
                int total = 0;
                for (int i = 0; i < plan.EnabledFileMods.Count; i++)
                {
                    var m = plan.EnabledFileMods[i];
                    total += m.FileCount;
                    Debug.Log($"ffx mods: file mod {m.Id} ({m.Name}): {m.FileCount} file(s)");
                }
                Debug.Log($"ffx mods: {plan.EnabledFileMods.Count} file mod(s) mounted at boot ({total} file(s))");
            }
            return plan;
        }
    }
}
