// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/GameSettings.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: only boot flags, from the standalone player's arguments.
#nullable enable
using System;
using System.Globalization;

namespace FFXU.Runtime
{
    public static class GameSettings
    {
        private static readonly string[] Args = Environment.GetCommandLineArgs();
        public static string? Arg(string name)
        {
            string prefix = "--" + name + "=";
            for (int i = Args.Length - 1; i > 0; i--)
                if (Args[i].StartsWith(prefix, StringComparison.Ordinal)) return Args[i].Substring(prefix.Length);
            return null;
        }
        public static bool Flag(string name) => Array.IndexOf(Args, "--" + name) >= 0;
        public static int Int(string name, int fallback) => int.TryParse(Arg(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        /// <summary>The languages <c>GameSetting.ini</c>'s <c>Language=</c> takes (the game's key table).</summary>
        public static readonly string[] GameLanguages = { "jp", "en", "fr", "de", "it", "es", "kr", "ch" };

        /// <summary>The game's settings file in <paramref name="documents"/>, where the game reads and writes it.</summary>
        public static string GameSettingIni(string documents) =>
            System.IO.Path.Combine(documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "GameSetting.ini");

        /// <summary>
        /// Writes the game's language (<c>Language=CODE</c>) into <c>GameSetting.ini</c> before the boot, as the
        /// launcher does (gd-ffx's <c>--language=</c>); keeps the file's other lines. Returns an error or null.
        /// </summary>
        public static string? SetGameLanguage(string documents, string code)
        {
            code = code.ToLowerInvariant();
            if (Array.IndexOf(GameLanguages, code) < 0) return $"not a language of the game: {code}";
            var ini = GameSettingIni(documents);
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ini)!);
                if (!System.IO.File.Exists(ini))
                {
                    System.IO.File.WriteAllText(ini, $"Language={code}\r\n");
                    return null;
                }
                var text = System.IO.File.ReadAllText(ini);
                var nl = text.Contains("\r\n") ? "\r\n" : "\n";
                var lines = new System.Collections.Generic.List<string>();
                foreach (var line in text.Split('\n')) lines.Add(line.TrimEnd('\r'));
                if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
                bool found = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    int eq = lines[i].IndexOf('=');
                    if (eq > 0 && lines[i].Substring(0, eq).Trim().Equals("Language", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = $"Language={code}";
                        found = true;
                    }
                }
                if (!found) lines.Insert(0, $"Language={code}");
                System.IO.File.WriteAllText(ini, string.Join(nl, lines) + nl);
                return null;
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                return e.Message;
            }
        }
    }
}
