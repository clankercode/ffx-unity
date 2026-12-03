#nullable enable
using System;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime
{
    public static class Paths
    {
        public static string Data => Path.GetFullPath(GameSettings.Arg("data-dir")
            ?? Environment.GetEnvironmentVariable("FFXU_DATA_DIR") ?? Application.persistentDataPath);
        public static string Documents => Path.Combine(Data, "documents");
        public static string Classic => Path.Combine(Data, "classic");
        public static string? ExplicitGame => GameSettings.Arg("game-dir") ?? Environment.GetEnvironmentVariable("FFX_GAME_DIR");
        public static string? Game => ExplicitGame ?? Setup.SetupChoice.Load(Data)?.gameDirectory;
    }
}
