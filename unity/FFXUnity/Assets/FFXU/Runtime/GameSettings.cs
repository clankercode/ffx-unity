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
        public static string? Arg(string name) => FindArg(Args, name);
        public static bool Flag(string name) => HasFlag(Args, name);

        internal static string? FindArg(string[] args, string name)
        {
            int nlen = name.Length;
            int minLen = nlen + 3;
            for (int i = args.Length - 1; i > 0; i--)
            {
                var a = args[i];
                if (a.Length >= minLen && a[0] == '-' && a[1] == '-' && a[nlen + 2] == '='
                    && string.CompareOrdinal(a, 2, name, 0, nlen) == 0)
                    return a.Substring(minLen);
            }
            return null;
        }

        internal static bool HasFlag(string[] args, string name)
        {
            int nlen = name.Length;
            int wantLen = nlen + 2;
            for (int i = 1; i < args.Length; i++)
            {
                var a = args[i];
                if (a.Length == wantLen && a[0] == '-' && a[1] == '-'
                    && string.CompareOrdinal(a, 2, name, 0, nlen) == 0)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Old name, kept only for lanes in flight (lane B67): reads the LIVE look, <see cref="Looks.LiveLook.Classic"/>,
        /// which F7 and the Settings row change while playing, not the pinned command-line state (that is
        /// <see cref="Looks.LiveLook.ClassicOnly"/>). No FFXU code reads it; new code reads <see cref="Looks.LiveLook"/>.
        /// </summary>
        [Obsolete("Read Looks.LiveLook.Classic (the live look) or Looks.LiveLook.ClassicOnly (pinned Classic) - lane B67")]
        public static bool ForceClassic => Looks.LiveLook.Classic;
        /// <summary>
        /// Lane B206's native load-stall hooks (<c>load_stalls.rs</c>) read <c>FFXU_FAST_LOAD</c> and
        /// <c>FFXU_FAST_LOAD_VERIFY</c> once when the game starts. A player can't be given environment variables
        /// through <c>tools/test-box.sh (not published)</c> or a desktop launcher, so <c>--no-fast-load</c> turns the hooks off (the
        /// game's own load path, as before B206) and <c>--fast-load-verify</c> runs each covered fast path and then
        /// the game's, compares and keeps the game's ("ffxu load-stalls VERIFY" lines). The pairs to set; empty
        /// when neither flag is given (the hooks' default: on, no verify).
        /// </summary>
        internal static (string Name, string Value)[] FastLoadEnv(string[] args)
        {
            bool off = HasFlag(args, "no-fast-load");
            bool verify = HasFlag(args, "fast-load-verify");
            if (off && verify) return new[] { ("FFXU_FAST_LOAD", "0"), ("FFXU_FAST_LOAD_VERIFY", "1") };
            if (off) return new[] { ("FFXU_FAST_LOAD", "0") };
            if (verify) return new[] { ("FFXU_FAST_LOAD_VERIFY", "1") };
            return Array.Empty<(string, string)>();
        }

        /// <summary><see cref="FastLoadEnv(string[])"/> for this process's command line.</summary>
        internal static (string Name, string Value)[] FastLoadEnv() => FastLoadEnv(Args);

        /// <summary>
        /// Lane B351's speed-up chain (<c>speed_up.rs</c>) reads <c>FFXU_SPEED_UP_REFUSALS</c> once when the game
        /// starts: <c>1</c> keeps the game's own <c>Sg_CanSpeedUp</c> answer above x1 (one tick per update in the rooms
        /// it refuses, as before B351). A player can't be given environment variables through <c>tools/test-box.sh (not published)</c>,
        /// so <c>--speed-up-refusals</c> sets it (the "before" of the A/B). Empty without the flag.
        /// </summary>
        /// <remarks>
        /// Lane B443 item 3 (dome06): <c>--speed-fold=off|auto|N</c> sets <c>FFXU_SPEED_FOLD</c>, the size of
        /// <c>Sg_FrameSync</c>'s fold above x1 (<c>speed_up.rs</c> FoldMode): <c>off</c> the game's own 9 ticks (the
        /// "before"), <c>N</c> a fixed cap in ticks, <c>auto</c> (the default) learned from the host's time per tick.
        /// Any other value is ignored.
        /// </remarks>
        internal static (string Name, string Value)[] SpeedUpEnv(string[] args)
        {
            bool refusals = HasFlag(args, "speed-up-refusals");
            string? fold = FindArg(args, "speed-fold");
            bool foldOk = fold == "off" || fold == "auto"
                || (fold != null && fold.Length is > 0 and <= 2 && int.TryParse(fold, NumberStyles.None, CultureInfo.InvariantCulture, out _));
            if (refusals && foldOk) return new[] { ("FFXU_SPEED_UP_REFUSALS", "1"), ("FFXU_SPEED_FOLD", fold!) };
            if (refusals) return new[] { ("FFXU_SPEED_UP_REFUSALS", "1") };
            if (foldOk) return new[] { ("FFXU_SPEED_FOLD", fold!) };
            return Array.Empty<(string, string)>();
        }

        /// <summary><see cref="SpeedUpEnv(string[])"/> for this process's command line.</summary>
        internal static (string Name, string Value)[] SpeedUpEnv() => SpeedUpEnv(Args);

        /// <summary>
        /// Lane B510 (<c>--voice-log</c>, <c>VoiceLog.cs</c>): the native sound notes that say what the sound side did
        /// with each voice cue: <c>FFX_AUDIO_LOG</c> every command the game queued (<c>media.rs</c>),
        /// <c>FFXU_FMOD_TRACE</c> the FMOD thread's read and start of a line, with the event's state
        /// (<c>fmod_trace.rs</c>), <c>FFX_HOST_NOTES</c> to print them, and <c>FFXU_VOICE_LOG</c> what the voice cue
        /// guard saw and did (<c>voice_cue.rs</c>). Each is read by the native library, and a player can't be given
        /// environment variables through <c>tools/test-box.sh (not published)</c>, so the flag sets them before the game starts. Empty
        /// without the flag.
        /// </summary>
        internal static (string Name, string Value)[] VoiceLogEnv(string[] args) => HasFlag(args, "voice-log")
            ? new[]
            {
                ("FFX_AUDIO_LOG", "1"), ("FFXU_FMOD_TRACE", "1"), ("FFX_HOST_NOTES", "1"), ("FFXU_VOICE_LOG", "1"),
            }
            : Array.Empty<(string, string)>();

        /// <summary><see cref="VoiceLogEnv(string[])"/> for this process's command line.</summary>
        internal static (string Name, string Value)[] VoiceLogEnv() => VoiceLogEnv(Args);

        /// <summary>
        /// Lane B510 (<c>--mute-pull</c>): a <c>--mute</c> run that still pulls the game's mix, as a normal run does.
        /// <c>--mute</c> alone runs without the mix's player at all: the core's feeder follows the wall clock, so the
        /// sound engine runs at x1 whatever the game's speed. With the mix pulled it follows the game's speed (the
        /// time-stretch), as in the owner's runs, and a voice line's start and end hang on that clock. Nothing reaches
        /// the device either way (<see cref="AudioPolicy"/>).
        /// </summary>
        internal static bool PullsMutedMix(string[] args) => HasFlag(args, "mute-pull");

        /// <summary><see cref="PullsMutedMix(string[])"/> for this process's command line.</summary>
        internal static bool PullsMutedMix() => PullsMutedMix(Args);

        public static int Int(string name, int fallback) => int.TryParse(Arg(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        /// <summary>A command line's <c>--name=value</c> as a number with a decimal point (invariant; the fallback when absent or not a number).</summary>
        public static float Float(string name, float fallback) => float.TryParse(Arg(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        /// <summary>The languages <c>GameSetting.ini</c>'s <c>Language=</c> takes (the game's key table).</summary>
        public static readonly string[] GameLanguages = { "jp", "en", "fr", "de", "it", "es", "kr", "ch" };
        /// <summary>
        /// Default language written when a sandbox's <c>GameSetting.ini</c> has no <c>Language=</c> entry yet
        /// (matching <c>SetupFlow</c>'s default and FFXU's UI text language; without it <c>FFX.exe</c> boots in Japanese).
        /// </summary>
        public const string DefaultLanguage = "en";

        /// <summary>Returns <paramref name="savedLanguage"/> normalized when valid, else <see cref="DefaultLanguage"/>.</summary>
        public static string EffectiveDefaultLanguage(string? savedLanguage)
        {
            if (!string.IsNullOrEmpty(savedLanguage))
            {
                string code = savedLanguage.ToLowerInvariant();
                if (Array.IndexOf(GameLanguages, code) >= 0) return code;
            }
            return DefaultLanguage;
        }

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
        private static readonly byte[] SandboxMagicBytes = System.Text.Encoding.ASCII.GetBytes(SandboxMagic);
        private static readonly char[] PathSeparators = { '/', '\\' };

        private static bool HasForbiddenPathSegment(string path)
        {
            foreach (var segment in path.Split(PathSeparators, StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment == ".."
                    || segment.Equals("steamapps", StringComparison.OrdinalIgnoreCase)
                    || segment.Equals("compatdata", StringComparison.OrdinalIgnoreCase)
                    || segment.Equals("userdata", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string NormalizeDirectory(string path)
        {
            var full = System.IO.Path.GetFullPath(path).TrimEnd(
                System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            return full + System.IO.Path.DirectorySeparatorChar;
        }

        private static bool PathsOverlap(string a, string b)
        {
            var cmp = System.IO.Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            string na = NormalizeDirectory(a);
            string nb = NormalizeDirectory(b);
            return na.StartsWith(nb, cmp) || nb.StartsWith(na, cmp);
        }

        /// <summary>
        /// Validates <paramref name="documents"/> against the same isolation rules as the native core and writes the
        /// sandbox marker when the folder is new or empty, so files written before the boot (GameSetting.ini) don't
        /// make the core refuse it. A folder with a valid marker is already a sandbox; a non-empty folder without a
        /// valid marker, or a path inside Steam or <paramref name="gameDirectory"/>, is not touched (error).
        /// </summary>
        private static string? ClaimSandbox(string documents, string? gameDirectory)
        {
            if (string.IsNullOrWhiteSpace(documents) || !System.IO.Path.IsPathRooted(documents))
                return "documents folder must be absolute";
            if (HasForbiddenPathSegment(documents))
                return "documents must be isolated from the game folder and Steam library";
            var fullDocs = System.IO.Path.GetFullPath(documents);
            if (!string.IsNullOrWhiteSpace(gameDirectory) && PathsOverlap(fullDocs, gameDirectory))
                return "documents must be isolated from the game folder and Steam library";
            var myDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var cmp = System.IO.Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (!string.IsNullOrEmpty(myDocs)
                && string.Equals(NormalizeDirectory(fullDocs), NormalizeDirectory(myDocs), cmp))
                return "documents must not be the user's Documents folder";

            var marker = System.IO.Path.Combine(fullDocs, SandboxMarker);
            if (System.IO.File.Exists(marker) || System.IO.Directory.Exists(marker))
            {
                var attrs = System.IO.File.GetAttributes(marker);
                if ((attrs & (System.IO.FileAttributes.Directory | System.IO.FileAttributes.ReparsePoint)) != 0)
                    return "documents sandbox marker is invalid";
                var existing = System.IO.File.ReadAllBytes(marker);
                if (existing.Length != SandboxMagicBytes.Length)
                    return "documents sandbox marker is invalid";
                for (int i = 0; i < SandboxMagicBytes.Length; i++)
                    if (existing[i] != SandboxMagicBytes[i]) return "documents sandbox marker is invalid";
                return null;
            }
            if (System.IO.Directory.Exists(fullDocs))
            {
                using var entries = System.IO.Directory.EnumerateFileSystemEntries(fullDocs).GetEnumerator();
                if (entries.MoveNext())
                    return "the documents folder is not empty and not an FFXU sandbox: pass a new or empty private folder";
            }
            System.IO.Directory.CreateDirectory(fullDocs);
            using var stream = new System.IO.FileStream(marker, System.IO.FileMode.CreateNew, System.IO.FileAccess.Write);
            stream.Write(SandboxMagicBytes, 0, SandboxMagicBytes.Length);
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
        /// Ensures the sandbox's <c>GameSetting.ini</c> has <c>Quality=VQ_CUSTOM</c>, <c>TextureQuality=TQ_HIGH</c>,
        /// and a <c>Language=CODE</c> key: writes <paramref name="language"/> when non-empty; otherwise preserves an
        /// existing <c>Language=</c> key or fills in <paramref name="defaultLanguage"/> (default <see cref="DefaultLanguage"/>)
        /// so <c>FFX.exe</c> never silently falls back to Japanese while FFXU runs in English. Returns an error or null.
        /// </summary>
        public static string? PrepareGameSettings(string documents, string? language = null, string? gameDirectory = null,
            string? defaultLanguage = null)
        {
            string? code = null;
            if (!string.IsNullOrEmpty(language))
            {
                code = language.ToLowerInvariant();
                if (Array.IndexOf(GameLanguages, code) < 0) return $"not a language of the game: {code}";
            }
            string fallback = EffectiveDefaultLanguage(defaultLanguage);
            try
            {
                // The core accepts only a new/empty folder or one carrying its sandbox marker, so claim a new or empty
                // folder with the marker first (as the core would); a folder holding anything else without the
                // marker is left untouched and the core refuses it.
                if (ClaimSandbox(documents, gameDirectory) is { } claimError) return claimError;
                var ini = GameSettingIni(documents);
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ini)!);
                if (!System.IO.File.Exists(ini))
                {
                    if (System.IO.Directory.Exists(ini)) return "GameSetting.ini path is a directory";
                    var initial = new System.Collections.Generic.List<string>(3);
                    initial.Add($"Language={code ?? fallback}");
                    initial.Add($"Quality={GameQualityCustom}");
                    initial.Add($"TextureQuality={GameTextureQualityHigh}");
                    System.IO.File.WriteAllText(ini, string.Join("\r\n", initial) + "\r\n");
                    return null;
                }
                if ((System.IO.File.GetAttributes(ini) & System.IO.FileAttributes.ReparsePoint) != 0)
                    return "refusing to write through symlink GameSetting.ini";
                var text = System.IO.File.ReadAllText(ini).TrimStart('\uFEFF');
                var nl = text.Contains("\r\n") ? "\r\n" : "\n";
                var lines = new System.Collections.Generic.List<string>();
                foreach (var line in text.Split('\n')) lines.Add(line.TrimEnd('\r'));
                if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
                if (code != null) SetIniKey(lines, "Language", code, insertAtStart: true);
                else if (!HasIniKey(lines, "Language")) SetIniKey(lines, "Language", fallback, insertAtStart: true);
                SetIniKey(lines, "Quality", GameQualityCustom, insertAtStart: false);
                SetIniKey(lines, "TextureQuality", GameTextureQualityHigh, insertAtStart: false);
                System.IO.File.WriteAllText(ini, string.Join(nl, lines) + nl);
                return null;
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException or System.Security.SecurityException)
            {
                return e.Message;
            }
        }

        private static bool HasIniKey(System.Collections.Generic.List<string> lines, string key)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq > 0 && lines[i].Substring(0, eq).Trim().TrimStart('\uFEFF').Equals(key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static void SetIniKey(System.Collections.Generic.List<string> lines, string key, string value, bool insertAtStart)
        {
            string entry = $"{key}={value}";
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq > 0 && lines[i].Substring(0, eq).Trim().TrimStart('\uFEFF').Equals(key, StringComparison.OrdinalIgnoreCase))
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
