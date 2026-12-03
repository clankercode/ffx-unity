#nullable enable
using System;
using System.IO;
using System.Linq;

namespace FFXU.Runtime.Setup
{
    internal static class SetupSaves
    {
        private static string Folder(string documents) => Path.Combine(Path.GetDirectoryName(GameSettings.GameSettingIni(documents))!, "FINAL FANTASY X");

        internal static string? Find()
        {
            var test = Environment.GetEnvironmentVariable("FFXU_STEAM_SAVES_DIR");
            if (test != null) return HasSaves(test) ? test : null;
            // An isolated/core-only run must never look at the operator's real save folders.
            if (Environment.GetEnvironmentVariable("FFX_NO_STEAM") == "1") return null;
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var native = Folder(docs);
            if (docs.Length > 0 && HasSaves(native)) return native;
            foreach (var root in SetupDiscovery.SteamRoots())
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
