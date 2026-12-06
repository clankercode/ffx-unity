// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/GameSettings.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: only boot flags, from the standalone player's arguments; the look is
// live (lane B67, Looks.LiveLook).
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

        /// <summary>
        /// Old name, kept only for lanes in flight (lane B67): reads the LIVE look, <see cref="Looks.LiveLook.Classic"/>,
        /// which F7 and the Settings row change while playing, not the pinned command-line state (that is
        /// <see cref="Looks.LiveLook.ClassicOnly"/>). No FFXU code reads it; new code reads <see cref="Looks.LiveLook"/>.
        /// </summary>
        [Obsolete("Read Looks.LiveLook.Classic (the live look) or Looks.LiveLook.ClassicOnly (pinned Classic) - lane B67")]
        public static bool ForceClassic => Looks.LiveLook.Classic;
        public static int Int(string name, int fallback) => int.TryParse(Arg(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        /// <summary>The languages <c>GameSetting.ini</c>'s <c>Language=</c> takes (the game's key table).</summary>
        public static readonly string[] GameLanguages = { "jp", "en", "fr", "de", "it", "es", "kr", "ch" };

        /// <summary>
        /// The game's preset and texture-quality keys: <c>Quality=VQ_CUSTOM</c> is required for
        /// <c>Settings_Parse</c> not to overwrite keys 11-18 with a preset, and <c>TextureQuality=TQ_HIGH</c>
        /// keeps the full top mip level (0 levels dropped).
        /// </summary>
        public const string GameQualityCustom = "VQ_CUSTOM";
        public const string GameTextureQualityHigh = "TQ_HIGH";

        /// <summary>The core's private-documents marker (native/ffx-unity-core/src/game.rs, prepare_documents).</summary>
        private const string SandboxMarker = ".ffxu-sandbox";
        private const string SandboxMagic = "FFX Unity private documents v1\n";

        /// <summary>
        /// Writes the core's sandbox marker into <paramref name="documents"/> when the folder is new or empty, so
        /// files written before the boot (GameSetting.ini) don't make the core refuse it. A folder with the marker is
        /// already a sandbox; a non-empty folder without it is not touched (error).
        /// </summary>
        private static string? ClaimSandbox(string documents)
        {
            var marker = System.IO.Path.Combine(documents, SandboxMarker);
            if (System.IO.File.Exists(marker)) return null;
            if (System.IO.Directory.Exists(documents))
            {
                using var entries = System.IO.Directory.EnumerateFileSystemEntries(documents).GetEnumerator();
                if (entries.MoveNext())
                    return "the documents folder is not empty and not an FFXU sandbox: pass a new or empty private folder";
            }
            System.IO.Directory.CreateDirectory(documents);
            using var stream = new System.IO.FileStream(marker, System.IO.FileMode.CreateNew, System.IO.FileAccess.Write);
            var bytes = System.Text.Encoding.ASCII.GetBytes(SandboxMagic);
            stream.Write(bytes, 0, bytes.Length);
            return null;
        }

        /// <summary>The game's settings file in <paramref name="documents"/>, where the game reads and writes it.</summary>
        public static string GameSettingIni(string documents) =>
            System.IO.Path.Combine(documents, "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "GameSetting.ini");

        /// <summary>
        /// Writes the game's language (<c>Language=CODE</c>) along with <c>Quality=VQ_CUSTOM</c> and
        /// <c>TextureQuality=TQ_HIGH</c> into <c>GameSetting.ini</c> before the boot, keeping the file's other lines.
        /// Returns an error or null.
        /// </summary>
        public static string? SetGameLanguage(string documents, string code)
        {
            if (string.IsNullOrEmpty(code)) return "not a language of the game: ";
            return PrepareGameSettings(documents, code);
        }

        /// <summary>
        /// Ensures the sandbox's <c>GameSetting.ini</c> has <c>Quality=VQ_CUSTOM</c> and
        /// <c>TextureQuality=TQ_HIGH</c> (and <c>Language=CODE</c> when <paramref name="language"/> is non-empty),
        /// keeping every other line. Called on every boot so old sandbox files are upgraded too. Returns an error or null.
        /// </summary>
        public static string? PrepareGameSettings(string documents, string? language = null)
        {
            string? code = null;
            if (!string.IsNullOrEmpty(language))
            {
                code = language.ToLowerInvariant();
                if (Array.IndexOf(GameLanguages, code) < 0) return $"not a language of the game: {code}";
            }
            var ini = GameSettingIni(documents);
            try
            {
                // The core accepts only a new/empty folder or one carrying its sandbox marker, so claim a new or empty
                // folder with the marker first (as the core would); a folder holding anything else without the
                // marker is left untouched and the core refuses it.
                if (ClaimSandbox(documents) is { } claimError) return claimError;
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ini)!);
                if (!System.IO.File.Exists(ini))
                {
                    var initial = new System.Collections.Generic.List<string>(3);
                    if (code != null) initial.Add($"Language={code}");
                    initial.Add($"Quality={GameQualityCustom}");
                    initial.Add($"TextureQuality={GameTextureQualityHigh}");
                    System.IO.File.WriteAllText(ini, string.Join("\r\n", initial) + "\r\n");
                    return null;
                }
                var text = System.IO.File.ReadAllText(ini);
                var nl = text.Contains("\r\n") ? "\r\n" : "\n";
                var lines = new System.Collections.Generic.List<string>();
                foreach (var line in text.Split('\n')) lines.Add(line.TrimEnd('\r'));
                if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
                if (code != null) SetIniKey(lines, "Language", code, insertAtStart: true);
                SetIniKey(lines, "Quality", GameQualityCustom, insertAtStart: false);
                SetIniKey(lines, "TextureQuality", GameTextureQualityHigh, insertAtStart: false);
                System.IO.File.WriteAllText(ini, string.Join(nl, lines) + nl);
                return null;
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                return e.Message;
            }
        }

        private static void SetIniKey(System.Collections.Generic.List<string> lines, string key, string value, bool insertAtStart)
        {
            string entry = $"{key}={value}";
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq > 0 && lines[i].Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    if (!found) { lines[i] = entry; found = true; }
                    else { lines.RemoveAt(i); i--; }
                }
            }
            if (!found)
            {
                if (insertAtStart) lines.Insert(0, entry);
                else lines.Add(entry);
            }
        }
    }
}
