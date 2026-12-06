#nullable enable
using System;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime
{
    public static class Paths
    {
#if UNITY_EDITOR
        private static string? _dataForTest;

        /// <summary>
        /// The machine's real data folder (Unity's persistent data path). The test runner writes its own TestResults.xml
        /// here, so tests treat this as read-only.
        /// </summary>
        internal static string RealData => Path.GetFullPath(Application.persistentDataPath);

        public static string Data => _dataForTest ?? Path.GetFullPath(GameSettings.Arg("data-dir")
            ?? Environment.GetEnvironmentVariable("FFXU_DATA_DIR") ?? Application.persistentDataPath);
#else
        public static string Data => Path.GetFullPath(GameSettings.Arg("data-dir")
            ?? Environment.GetEnvironmentVariable("FFXU_DATA_DIR") ?? Application.persistentDataPath);
#endif
        public static string Documents => Path.Combine(Data, "documents");
        public static string Classic => Path.Combine(Data, "classic");
        public static string? ExplicitGame => GameSettings.Arg("game-dir") ?? Environment.GetEnvironmentVariable("FFX_GAME_DIR");
        public static string? Game => ExplicitGame ?? Setup.SetupChoice.Load(Data)?.gameDirectory;

#if UNITY_EDITOR
        /// <summary>
        /// Tests (the EditMode assembly's SetUpFixture): point <see cref="Data"/> at a temp folder, ahead of the command
        /// line and environment, so no test reads or writes the machine's real settings. Null restores the normal path.
        /// </summary>
        internal static void SetDataForTest(string? directory) =>
            _dataForTest = string.IsNullOrEmpty(directory) ? null : Path.GetFullPath(directory);

        /// <summary>True when <paramref name="directory"/> is under the system's temp folder.</summary>
        internal static bool IsTemporary(string directory) => IsUnder(directory, Path.GetTempPath());

        /// <summary>True when both paths name the same directory (a missing directory is fine).</summary>
        internal static bool SameDirectory(string a, string b)
        {
            var cmp = Comparison;
            return string.Equals(Normalized(a), Normalized(b), cmp);
        }

        private static StringComparison Comparison => Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        private static string Normalized(string path) => Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        private static bool IsUnder(string path, string folder)
        {
            string p = Normalized(path), f = Normalized(folder);
            return p.StartsWith(f, Comparison);
        }
#endif
    }
}
