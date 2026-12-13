// FFXU (lanes B90, B116): settings, battle guard, model resolution, and HiddenParts mapping for
// Smooth hands (Remastered default On) and High-detail field models (default Off; "experimental" dropped by the owner 2026-12-09).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.ModelDetail
{
    /// <summary>Mesh smoothing mode for character models.</summary>
    public enum ModelSmoothMode
    {
        Off = 0,
        /// <summary>Load-time Loop subdivision (1 level) restricted to hand/finger bones, crack-free.</summary>
        SubdivHands = 1,
    }

    public static class ModelDetailSettings
    {
        private static bool _parsedCli;
        private static bool? _cliSmoothHands;
        private static bool? _cliHighDetailField;
        private static Dictionary<string, string>? _cliX2Proto;
        private static bool? _testSmoothHands;
        private static bool? _testHighDetailField;
        private static int _revision;

        /// <summary>True when <paramref name="model"/> names an FFX-2 character model (<c>x2_*</c>).</summary>
        public static bool IsX2Model(string? model) =>
            !string.IsNullOrEmpty(model) && model.StartsWith("x2_", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the dev-only <c>--x2-proto=...</c> prototype override is active.</summary>
        public static bool HasX2Proto { get { EnsureCli(); return _cliX2Proto != null && _cliX2Proto.Count > 0; } }

        /// <summary>
        /// Verified low-poly gameplay to high-poly cutscene character pairs in FFX_Data.vbf.
        /// Outfit-specific variants without a high-poly counterpart (e.g. c041 Al Bhed Rikku) stay untouched.
        /// </summary>
        private static readonly Dictionary<string, string> HighPolyMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["c001"] = "c101", // Tidus
            ["c002"] = "c102", // Yuna
            ["c003"] = "c103", // Auron
            ["c004"] = "c104", // Kimahri
            ["c005"] = "c105", // Wakka
            ["c006"] = "c106", // Lulu
            ["c007"] = "c107", // Rikku
            ["c008"] = "c108", // Seymour
        };

        /// <summary>Pre-allocated pool/cache keys for swapped party models to avoid per-frame string allocations.</summary>
        private static readonly Dictionary<string, string> SwappedPoolKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["c001"] = "c001>c101",
            ["c002"] = "c002>c102",
            ["c003"] = "c003>c103",
            ["c004"] = "c004>c104",
            ["c005"] = "c005>c105",
            ["c006"] = "c006>c106",
            ["c007"] = "c007>c107",
            ["c008"] = "c008>c108",
        };

        /// <summary>
        /// Bitmask of all body model_ids defined on each low-poly <c>c00x</c> character. Used to tell a
        /// partial part-toggle (e.g. Auron's tucked-arm sleeve) apart from hiding the entire character.
        /// </summary>
        private static readonly Dictionary<string, ulong> LowBodyPartMasks = new(StringComparer.OrdinalIgnoreCase)
        {
            ["c001"] = 0b00011UL, // 0: head, 1: body
            ["c002"] = 0b00101UL, // 0: body, 2: obi/cloth
            ["c003"] = 0b10111UL, // 0: torso/head, 1: battle arm, 2: tucked arm, 4: coat/legs
            ["c004"] = 0b00001UL, // 0: body
            ["c005"] = 0b00001UL, // 0: body
            ["c006"] = 0b01111UL, // 0..2: skirt variants, 3: body
            ["c007"] = 0b00111UL, // 0: body, 1: left arm, 2: scarf/goggles
            ["c008"] = 0b01111UL, // 0..3: body/robe/legs
        };

        /// <summary>Monotonic revision bumped whenever either setting changes live (or via test override).</summary>
        public static int Revision => _revision;

        /// <summary>Notifies views that Smooth hands or High-detail field models changed live.</summary>
        public static void NotifyChanged() => _revision++;

        /// <summary>Whether <c>--smooth-hands=</c> (or <c>--model-smooth=</c>) pins Smooth hands for this run.</summary>
        public static bool SmoothHandsCommandLine { get { EnsureCli(); return _cliSmoothHands.HasValue; } }

        /// <summary>Whether <c>--high-detail-field-models=</c> (or <c>--high-poly-models=</c>) pins High-detail for this run.</summary>
        public static bool HighDetailCommandLine { get { EnsureCli(); return _cliHighDetailField.HasValue; } }

        /// <summary>Saved or CLI-overridden preference for Smooth hands, ignoring Classic look.</summary>
        public static bool SmoothHandsPreference
        {
            get
            {
                if (_testSmoothHands.HasValue) return _testSmoothHands.Value;
                EnsureCli();
                if (_cliSmoothHands.HasValue) return _cliSmoothHands.Value;
                try { return UserSettings.Current.SmoothHands; }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return true; }
            }
        }

        /// <summary>Saved or CLI-overridden preference for High-detail field models, ignoring Classic look.</summary>
        public static bool HighDetailPreference
        {
            get
            {
                if (_testHighDetailField.HasValue) return _testHighDetailField.Value;
                EnsureCli();
                if (_cliHighDetailField.HasValue) return _cliHighDetailField.Value;
                try { return UserSettings.Current.HighDetailFieldModels; }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return false; }
            }
        }

        /// <summary>True when Smooth hands is active right now (Remastered only; Classic keeps the game's meshes).</summary>
        public static bool SmoothHandsEnabled => !LiveLook.Classic && SmoothHandsPreference;

        /// <summary>True when High-detail field models is active right now (Remastered only; never in battle).</summary>
        public static bool HighDetailFieldEnabled => !LiveLook.Classic && HighDetailPreference;

        /// <summary>Active mesh smoothing mode right now.</summary>
        public static ModelSmoothMode SmoothMode => SmoothHandsEnabled ? ModelSmoothMode.SubdivHands : ModelSmoothMode.Off;

        /// <summary>Whether individual high-poly finger bones are driven by the low model's hand bones.</summary>
        public static bool RetargetFingers => true;

        /// <summary>Whether the high-poly jaw bone is driven by the low model's jaw bone.</summary>
        public static bool RetargetJaw => true;

        /// <summary>Graphics page label for "Smooth hands".</summary>
        public static string SmoothHandsLabel(UserSettings prefs)
        {
            EnsureCli();
            if (LiveLook.Classic) return "Off (Classic look)";
            bool on = _cliSmoothHands ?? prefs.SmoothHands;
            return on ? "On" : "Off";
        }

        /// <summary>Graphics page label for "High-detail field models".</summary>
        public static string HighDetailFieldLabel(UserSettings prefs)
        {
            EnsureCli();
            if (LiveLook.Classic) return "Off (Classic look)";
            bool on = _cliHighDetailField ?? prefs.HighDetailFieldModels;
            return on ? "On" : "Off";
        }

        /// <summary>
        /// True when <paramref name="level"/> is a battle arena map (<c>/btlmap/...</c>). Used alongside
        /// <c>Snapshot.World.Battle</c> so battle actors never swap to cutscene models even during transitions.
        /// </summary>
        public static bool IsBattleLevel(string? level) =>
            !string.IsNullOrEmpty(level)
            && level.IndexOf("/btlmap/", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// Resolves the visual character model for a game-requested model id.
        /// Battle ALWAYS returns <paramref name="gameModel"/> unchanged (normal battle models).
        /// Classic look ALWAYS returns <paramref name="gameModel"/> unchanged.
        /// Cutscenes that already request <c>c10x</c> stay as they are.
        /// </summary>
        public static string ResolveModel(string gameModel, bool inBattle) =>
            ResolveModel(gameModel, enabled: HighDetailPreference, classic: LiveLook.Classic, inBattle: inBattle);

        /// <summary>Pure resolver used by runtime and EditMode tests.</summary>
        public static string ResolveModel(string gameModel, bool enabled, bool classic, bool inBattle)
        {
            if (string.IsNullOrEmpty(gameModel))
                return gameModel;
            EnsureCli();
            if (_cliX2Proto != null && _cliX2Proto.TryGetValue(gameModel, out var x2Model))
                return x2Model;
            if (inBattle || !enabled || classic)
                return gameModel;
            return HighPolyMap.TryGetValue(gameModel, out var high) ? high : gameModel;
        }

        /// <summary>
        /// Stable pool/cache key distinguishing swapped <c>c00x&gt;c10x</c> instances from native <c>c10x</c>
        /// cutscene models without allocating per frame for known party swaps.
        /// </summary>
        public static string PoolKey(string gameModel, string visualModel)
        {
            if (string.Equals(gameModel, visualModel, StringComparison.OrdinalIgnoreCase))
                return visualModel;
            if (HighPolyMap.TryGetValue(gameModel, out var expectedHigh)
                && string.Equals(expectedHigh, visualModel, StringComparison.OrdinalIgnoreCase)
                && SwappedPoolKeys.TryGetValue(gameModel, out var cached))
            {
                return cached;
            }
            return gameModel + ">" + visualModel;
        }

        /// <summary>
        /// True if <paramref name="kind"/>/<paramref name="modelName"/> is a humanoid character eligible for
        /// hand subdivision (party members <c>c00x</c>, outfit variants <c>c04x</c>, cutscene <c>c10x</c>/<c>c12x</c>,
        /// and humanoid NPCs <c>n*</c>). Weapons, objects, monsters, and aeons are skipped.
        /// </summary>
        public static bool ShouldSmoothModel(string kind, string modelName)
        {
            if (!string.Equals(kind, "chr", StringComparison.Ordinal) || string.IsNullOrEmpty(modelName))
                return false;
            char c = char.ToLowerInvariant(modelName[0]);
            return c == 'c' || c == 'n';
        }

        /// <summary>
        /// Maps a low-poly actor's <see cref="HiddenParts"/> bitmask onto its swapped high-poly <c>c10x</c> model.
        /// <para>
        /// <c>c00x</c> and <c>c10x</c> use incompatible <c>ffx_model_id</c> indices: on <c>c101</c>, head/body
        /// bits 0 and 1 are reversed relative to <c>c001</c>; on <c>c102</c>–<c>c108</c>, the entire body shares a
        /// single model id while bits 0/1 are eyeballs, so forwarding <c>c003</c>/<c>c006</c>/<c>c007</c>'s arm,
        /// skirt, or accessory toggle bits would make the entire character vanish.
        /// </para>
        /// </summary>
        public static ulong RemapHiddenPartsMask(string gameModel, string visualModel, ulong lowMask)
        {
            if (lowMask == 0UL || string.Equals(gameModel, visualModel, StringComparison.OrdinalIgnoreCase))
                return lowMask;

            // Tidus: c001 has 0=head, 1=body; c101 has 0=body, 1=head.
            if (string.Equals(gameModel, "c001", StringComparison.OrdinalIgnoreCase)
                && string.Equals(visualModel, "c101", StringComparison.OrdinalIgnoreCase))
            {
                return ((lowMask & 1UL) << 1) | ((lowMask & 2UL) >> 1);
            }

            // c102..c108 and FFX-2 models (x2_*) use different ffx_model_id layouts than FFX c00x.
            // Only hide all parts if every body part of the game model is hidden at once.
            if (LowBodyPartMasks.TryGetValue(gameModel, out ulong allBody)
                && allBody != 0UL
                && (lowMask & allBody) == allBody)
            {
                return ulong.MaxValue;
            }
            return 0UL;
        }

        internal static bool? ParseSwitch(string? value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            return value.Trim().ToLowerInvariant() switch
            {
                "on" or "true" or "1" or "yes" => true,
                "off" or "false" or "0" or "no" => false,
                _ => null,
            };
        }

        internal static bool? ParseSmoothModeSwitch(string? value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            return value.Trim().ToLowerInvariant() switch
            {
                "off" or "none" or "0" or "false" => false,
                "on" or "true" or "1" or "hands" or "subdiv-hands" or "subdiv" => true,
                _ => null,
            };
        }

        private static void EnsureCli()
        {
            if (_parsedCli) return;
            _parsedCli = true;

            _cliSmoothHands = ParseSwitch(GameSettings.Arg("smooth-hands"))
                ?? ParseSmoothModeSwitch(GameSettings.Arg("model-smooth"));

            _cliHighDetailField = ParseSwitch(GameSettings.Arg("high-detail-field-models"))
                ?? ParseSwitch(GameSettings.Arg("high-poly-models"));
            if (!_cliHighDetailField.HasValue && (GameSettings.Flag("high-detail-field-models") || GameSettings.Flag("high-poly-models")))
                _cliHighDetailField = true;

            _cliX2Proto = BuildFlavor.IsDev ? ParseX2Proto(GameSettings.Arg("x2-proto")) : null;
        }

        private static Dictionary<string, string>? ParseX2Proto(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in raw.Split(','))
            {
                var trimmed = entry.Trim();
                int sep = trimmed.IndexOf(':');
                if (sep <= 0 || sep + 1 >= trimmed.Length) continue;
                string from = trimmed.Substring(0, sep).Trim();
                string to = trimmed.Substring(sep + 1).Trim();
                if (from.Length > 0 && IsX2Model(to))
                    map[from] = to.ToLowerInvariant();
            }
            return map.Count > 0 ? map : null;
        }

        /// <summary>For EditMode tests only: overrides preferences deterministically.</summary>
        internal static void OverrideForTest(bool? smoothHands, bool? highDetailField)
        {
            _testSmoothHands = smoothHands;
            _testHighDetailField = highDetailField;
            _revision++;
        }

        /// <summary>For EditMode tests only: simulates command-line flags without spawning a process.</summary>
        internal static void OverrideCliForTest(bool? smoothHands, bool? highDetailField)
        {
            _parsedCli = true;
            _cliSmoothHands = smoothHands;
            _cliHighDetailField = highDetailField;
            _revision++;
        }

        internal static void ResetForTest()
        {
            _parsedCli = false;
            _cliSmoothHands = null;
            _cliHighDetailField = null;
            _cliX2Proto = null;
            _testSmoothHands = null;
            _testHighDetailField = null;
            _revision++;
        }
    }
}
