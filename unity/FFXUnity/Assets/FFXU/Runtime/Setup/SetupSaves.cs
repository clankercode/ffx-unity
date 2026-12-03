#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FFXU.Runtime.Setup
{
    public static class SetupSaves
    {
        private static string Folder(string documents) => Path.Combine(Path.GetDirectoryName(GameSettings.GameSettingIni(documents))!, "FINAL FANTASY X");

        public const string OverrideVariable = "FFXU_STEAM_SAVES_DIR";

        /// <summary>
        /// The Steam save folder to offer for import, or null. FFXU_STEAM_SAVES_DIR, when set, is the only folder
        /// ever looked at. Without it, self-tests, benchmarks, batch runs and FFX_NO_STEAM=1 runs look nowhere: an
        /// automated run must never reach the machine owner's real saves (RULES.md rule 2).
        /// </summary>
        internal static string? Find() => Find(Environment.GetEnvironmentVariable(OverrideVariable),
            SetupDiscovery.AutomatedRun(Environment.GetCommandLineArgs()),
            Environment.GetEnvironmentVariable("FFX_NO_STEAM") == "1",
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), SetupDiscovery.SteamRoots);

        public static string? Find(string? overrideFolder, bool automated, bool noSteam, string? documents,
            Func<IEnumerable<string>> steamRoots)
        {
            if (overrideFolder != null) return HasSaves(overrideFolder) ? overrideFolder : null;
            if (automated || noSteam)
            {
                UnityEngine.Debug.Log($"FFXU setup: Steam saves not searched ({(automated ? "automated run" : "FFX_NO_STEAM=1")} without {OverrideVariable})");
                return null;
            }
            if (!string.IsNullOrEmpty(documents))
            {
                var native = Folder(documents!);
                if (HasSaves(native)) return native;
            }
            foreach (var root in steamRoots())
            {
                var proton = Folder(Path.Combine(root, "steamapps", "compatdata", "359870", "pfx", "drive_c", "users", "steamuser", "Documents"));
                if (HasSaves(proton)) return proton;
                try
                {
                    foreach (var account in Directory.EnumerateDirectories(Path.Combine(root, "userdata")))
                    {
                        var remote = Path.Combine(account, "359870", "remote");
                        if (HasSaves(remote)) return remote;
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return null;
        }

        private static bool HasSaves(string path)
        {
            try { return Directory.Exists(path) && Directory.EnumerateFiles(path, "ffx_*").Any(IsSave); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }

        private static bool IsSave(string path)
        {
            var name = Path.GetFileName(path);
            if (name.Length != 7 || !name.StartsWith("ffx_", StringComparison.Ordinal)) return false;
            for (int i = 4; i < 7; i++) if (name[i] < '0' || name[i] > '9') return false;
            return name[4] <= '1' && new FileInfo(path).Length == 0x6900;
        }

        internal static void Copy(string source, string documents)
        {
            // The caller has already claimed and verified the private documents sandbox.
            var target = Folder(documents);
            Directory.CreateDirectory(target);
            foreach (var path in Directory.EnumerateFiles(source, "ffx_*").Where(IsSave))
            {
                var destination = Path.Combine(target, Path.GetFileName(path));
                if (!File.Exists(destination)) File.Copy(path, destination, false);
            }
        }
    }
}
