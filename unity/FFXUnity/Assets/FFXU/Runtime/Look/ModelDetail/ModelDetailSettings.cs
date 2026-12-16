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
        private static string? _cliYunaOutfit;
        private static string? _cliRikkuOutfit;
        private static bool _cliNoX2Data;
        private static Dictionary<string, string>? _cliX2Proto;
        private static bool? _testSmoothHands;
        private static bool? _testHighDetailField;
        private static string? _testYunaOutfit;
        private static string? _testRikkuOutfit;
        private static bool? _testX2Available;
        private static bool _cachedX2Checked;
        private static bool _cachedX2Value;
        private const long X2MissRecheckMs = 1000;
        private static long _x2MissUntilMs;
        private static Func<bool>? _testX2Probe;
        private static long? _testNowMs;
        private static int _revision;

        /// <summary>Stored outfit id for default FFX appearance.</summary>
        public const string OutfitFfx = "";
        /// <summary>Stored outfit id for Yuna's FFX-2 Gunner appearance (standard <c>x2_c001</c>, HD <c>x2_c201</c>).</summary>
        public const string OutfitX2YunaGunner = "x2-gunner";
        /// <summary>
        /// Lane B439: stored outfit id for Yuna's wedding dress (FFX data: standard <c>c043</c>, HD <c>c121</c>). Needs no
        /// <c>FFX2_Data.vbf</c>. Remastered shows the HD dress everywhere the swap applies (the owner asked for the
        /// high-poly one); Classic keeps the standard-detail dress in the field and battle.
        /// </summary>
        public const string OutfitYunaWedding = "wedding";
        /// <summary>Stored outfit id for Rikku's FFX-2 Thief appearance (standard <c>x2_c026</c>, HD <c>x2_c202</c>).</summary>
        public const string OutfitX2RikkuThief = "x2-thief";
        /// <summary>Label shown in Settings › Graphics › Character models when <c>FFX2_Data.vbf</c> is absent.</summary>
        public const string MissingX2DataLabel = "FFX-2 data not found";

        /// <summary>Settings › Graphics › Character models › Yuna buttons, in <see cref="YunaOutfitIndex"/> order.</summary>
        public static readonly string[] YunaOutfitLabels = { "FFX", "FFX-2", "Wedding dress" };

        private readonly struct OutfitPair
        {
            public readonly string Standard;
            public readonly string HighDetail;
            /// <summary>The models are in <c>FFX2_Data.vbf</c> (the swap needs the archive).</summary>
            public readonly bool NeedsX2;
            /// <summary>Remastered shows <see cref="HighDetail"/> in the field and in battle (Classic keeps <see cref="Standard"/>).</summary>
            public readonly bool HighDetailInRemastered;
            public OutfitPair(string standard, string highDetail, bool needsX2, bool highDetailInRemastered)
            {
                Standard = standard; HighDetail = highDetail; NeedsX2 = needsX2; HighDetailInRemastered = highDetailInRemastered;
            }
        }

        // Outfit-id registry shaped so additional FFX-2 dresspheres can be added later without changing settings schema.
        private static readonly Dictionary<string, OutfitPair> YunaOutfits = new(StringComparer.OrdinalIgnoreCase)
        {
            [OutfitX2YunaGunner] = new OutfitPair("x2_c001", "x2_c201", needsX2: true, highDetailInRemastered: false),
            // Lane B439: c043 is the standard-detail wedding dress, c121 the HD one (c921 shares c121's texture).
            // c122 and c044 are Seymour's wedding robes, not Yuna.
            [OutfitYunaWedding] = new OutfitPair("c043", "c121", needsX2: false, highDetailInRemastered: true),
        };

        /// <summary>
        /// Lane B439: FFX models used only as an outfit swap (the wedding dress). Like <c>x2_*</c> their skeletons are not
        /// <c>c002</c>'s, so a swap onto them is posed through the canonical rig (<see cref="IsCanonicalSwapModel"/>).
        /// </summary>
        private static readonly HashSet<string> FfxOutfitModels = new(StringComparer.OrdinalIgnoreCase) { "c043", "c121" };

        private static readonly Dictionary<string, OutfitPair> RikkuOutfits = new(StringComparer.OrdinalIgnoreCase)
        {
            [OutfitX2RikkuThief] = new OutfitPair("x2_c026", "x2_c202", needsX2: true, highDetailInRemastered: false),
        };

        private static readonly Dictionary<(string, string), string> OutfitPoolKeys = new()
        {
            [("c002", "c043")] = "c002>c043",
            [("c002", "c121")] = "c002>c121",
            [("c102", "c121")] = "c102>c121",
            [("c002", "x2_c001")] = "c002>x2_c001",
            [("c002", "x2_c201")] = "c002>x2_c201",
            [("c102", "x2_c201")] = "c102>x2_c201",
            [("c007", "x2_c026")] = "c007>x2_c026",
            [("c007", "x2_c202")] = "c007>x2_c202",
            [("c107", "x2_c202")] = "c107>x2_c202",
        };

        private static readonly HashSet<string> X2Failed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Review (B302): the library could not import outfit model <paramref name="model"/> (<c>x2_*</c>, or lane B439's
        /// wedding dress); from now on the resolver keeps the FFX model for it (field, battle, menus) instead of leaving
        /// the slot undrawn.
        /// </summary>
        public static void MarkX2Failed(string? model)
        {
            if (!IsCanonicalSwapModel(model) || !X2Failed.Add(model!)) return;
            Debug.LogWarning($"ffx outfit-models: {model} could not be imported; keeping the FFX model");
            _revision++;
        }

        /// <summary>True when <paramref name="model"/> names an FFX-2 character model (<c>x2_*</c>).</summary>
        public static bool IsX2Model(string? model) =>
            !string.IsNullOrEmpty(model) && model.StartsWith("x2_", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Lane B439: true when <paramref name="model"/> is an outfit model whose skeleton is not the party model's
        /// (FFX-2 <c>x2_*</c>, the wedding dress <c>c043</c>/<c>c121</c>). A swap onto one is posed through the canonical
        /// rig with its own cloth chains, never the <c>c00x</c>→<c>c10x</c> bone match, cloth retarget or drape.
        /// </summary>
        public static bool IsCanonicalSwapModel(string? model) =>
            IsX2Model(model) || (!string.IsNullOrEmpty(model) && FfxOutfitModels.Contains(model!));

        /// <summary>
        /// Lane B482: the shown element a swap collapses while the game hides part of its own model. FFX Rikku's claws
        /// replace her right forearm: with one equipped the game hides <c>c007</c> model 1 (<c>MsHideArm(6, 1)</c>: her
        /// forearm and whole right hand, under element 11). A swap (<c>c107</c>, <c>x2_c026</c>, <c>x2_c202</c>) cannot
        /// cut that part away by model id, so the bone the game's element 11 poses is collapsed instead, as the game
        /// collapses a hidden element, and the claw takes the arm's place. -1: nothing to collapse.
        /// </summary>
        public static int HiddenPartElement(string? gameModel, ulong gameHiddenMask)
        {
            if (gameHiddenMask == 0UL || string.IsNullOrEmpty(gameModel)) return -1;
            if ((gameHiddenMask & 2UL) != 0UL && string.Equals(gameModel, "c007", StringComparison.OrdinalIgnoreCase))
                return 11;
            return -1;
        }

        /// <summary>True when the dev-only <c>--x2-proto=...</c> test override is active.</summary>
        public static bool HasX2Proto { get { EnsureCli(); return _cliX2Proto != null && _cliX2Proto.Count > 0; } }

        /// <summary>
        /// True when sibling <c>data/FFX2_Data.vbf</c> is present and not hidden by <c>--no-x2-data</c> or
        /// <c>FFXU_DISABLE_X2_ARCHIVE=1</c>. Cached once the archive is open.
        /// </summary>
        public static bool X2ArchiveAvailable
        {
            get
            {
                if (_testX2Available.HasValue) return _testX2Available.Value;
                EnsureCli();
                if (_cliNoX2Data) return false;
                if (_cachedX2Checked) return _cachedX2Value;
                // review (B302): the resolver asks this per actor several times a frame; with a swap chosen and no
                // archive, every call was a native env read + file stat. A miss is re-checked at most once a second
                // (the owner may still drop the file in while the game runs).
                long now = _testNowMs ?? System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency;
                if (_x2MissUntilMs != 0 && now < _x2MissUntilMs) return false;
                bool has = _testX2Probe != null ? _testX2Probe() : Interop.FfxGame.ClassicHasX2Archive();
                if (has)
                {
                    _cachedX2Value = true;
                    _cachedX2Checked = true;
                    _x2MissUntilMs = 0;
                }
                else
                {
                    _x2MissUntilMs = now + X2MissRecheckMs;
                    if (_x2MissUntilMs == 0) _x2MissUntilMs = 1;
                }
                return has;
            }
        }

        /// <summary>Whether <c>--x2-yuna</c> pins Yuna's outfit for this run.</summary>
        public static bool YunaOutfitCommandLine { get { EnsureCli(); return _cliYunaOutfit != null; } }

        /// <summary>Whether <c>--x2-rikku</c> pins Rikku's outfit for this run.</summary>
        public static bool RikkuOutfitCommandLine { get { EnsureCli(); return _cliRikkuOutfit != null; } }

        /// <summary>Effective outfit id for Yuna (<see cref="OutfitFfx"/>, <see cref="OutfitX2YunaGunner"/> or <see cref="OutfitYunaWedding"/>).</summary>
        public static string YunaOutfitPreference
        {
            get
            {
                if (_testYunaOutfit != null) return _testYunaOutfit;
                EnsureCli();
                if (_cliYunaOutfit != null) return _cliYunaOutfit;
                try { return NormalizeYunaOutfit(UserSettings.Current.YunaModel); }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return OutfitFfx; }
            }
        }

        /// <summary>Effective outfit id for Rikku (<see cref="OutfitFfx"/> or <see cref="OutfitX2RikkuThief"/>).</summary>
        public static string RikkuOutfitPreference
        {
            get
            {
                if (_testRikkuOutfit != null) return _testRikkuOutfit;
                EnsureCli();
                if (_cliRikkuOutfit != null) return _cliRikkuOutfit;
                try { return NormalizeRikkuOutfit(UserSettings.Current.RikkuModel); }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return OutfitFfx; }
            }
        }

        /// <summary>True when any FFX-2 character swap is currently active (in either look).</summary>
        public static bool AnyX2Active =>
            (HasX2Proto || NeedsX2(YunaOutfitPreference) || RikkuOutfitPreference.Length > 0) && X2ArchiveAvailable;

        /// <summary>
        /// Lane B439: true when any outfit swap (FFX-2 or the wedding dress) is active, so held props are placed on the
        /// retargeted holder's socket.
        /// </summary>
        public static bool AnyOutfitSwapActive =>
            string.Equals(YunaOutfitPreference, OutfitYunaWedding, StringComparison.Ordinal) || AnyX2Active;

        /// <summary>True when outfit id <paramref name="outfit"/> (normalised) shows models from <c>FFX2_Data.vbf</c>.</summary>
        private static bool NeedsX2(string outfit) =>
            outfit.Length > 0 && !string.Equals(outfit, OutfitYunaWedding, StringComparison.Ordinal);

        // review (B302): the resolver runs per actor several times a frame, so these compare in place (no Trim/ToLower).
        private static readonly string[] YunaAliases = { "x2", "ffx2", "ffx-2", "gunner", "x2-gunner", "c001", "x2_c001" };
        private static readonly string[] YunaWeddingAliases = { "wedding", "wedding-dress", "dress", "c121", "c043" };
        private static readonly string[] RikkuAliases = { "x2", "ffx2", "ffx-2", "thief", "x2-thief", "c026", "x2_c026" };

        private static bool MatchesAlias(string raw, string[] aliases)
        {
            int start = 0, end = raw.Length;
            while (start < end && char.IsWhiteSpace(raw[start])) start++;
            while (end > start && char.IsWhiteSpace(raw[end - 1])) end--;
            int len = end - start;
            for (int i = 0; i < aliases.Length; i++)
                if (aliases[i].Length == len
                    && string.Compare(raw, start, aliases[i], 0, len, StringComparison.OrdinalIgnoreCase) == 0)
                    return true;
            return false;
        }

        public static string NormalizeYunaOutfit(string? raw) =>
            raw == null ? OutfitFfx
            : MatchesAlias(raw, YunaAliases) ? OutfitX2YunaGunner
            : MatchesAlias(raw, YunaWeddingAliases) ? OutfitYunaWedding
            : OutfitFfx;

        /// <summary>Lane B439: the Yuna row's button for outfit <paramref name="outfit"/>: 0 FFX, 1 FFX-2, 2 Wedding dress.</summary>
        public static int YunaOutfitIndexOf(string? outfit)
        {
            string norm = NormalizeYunaOutfit(outfit);
            if (string.Equals(norm, OutfitX2YunaGunner, StringComparison.Ordinal)) return 1;
            if (string.Equals(norm, OutfitYunaWedding, StringComparison.Ordinal)) return 2;
            return 0;
        }

        /// <summary>Lane B439: the stored outfit id for the Yuna row's button <paramref name="index"/>.</summary>
        public static string YunaOutfitForIndex(int index) => index switch
        {
            1 => OutfitX2YunaGunner,
            2 => OutfitYunaWedding,
            _ => OutfitFfx,
        };

        /// <summary>The Yuna row's chosen button now (command line first, then the saved setting).</summary>
        public static int YunaOutfitIndex(UserSettings prefs)
        {
            EnsureCli();
            return YunaOutfitIndexOf(_cliYunaOutfit ?? prefs.YunaModel);
        }

        /// <summary>
        /// Lane B439: whether the Yuna row's button <paramref name="index"/> can be picked: FFX-2 needs
        /// <c>FFX2_Data.vbf</c>; FFX and the wedding dress (FFX data) always can.
        /// </summary>
        public static bool YunaOutfitChoiceAvailable(int index) => index != 1 || X2ArchiveAvailable;

        /// <summary>
        /// Lane B439: the Yuna row's note: "FFX-2 data not found" while FFX-2 is chosen without the archive (Yuna then
        /// shows her FFX outfit); none otherwise.
        /// </summary>
        public static string? YunaOutfitNote(UserSettings prefs) =>
            YunaOutfitIndex(prefs) == 1 && !X2ArchiveAvailable ? MissingX2DataLabel : null;

        public static string NormalizeRikkuOutfit(string? raw) =>
            raw != null && MatchesAlias(raw, RikkuAliases) ? OutfitX2RikkuThief : OutfitFfx;

        /// <summary>The next Yuna outfit, round the three choices (FFX → FFX-2 → Wedding dress → FFX).</summary>
        public static string ToggleYunaOutfit(string? current) => YunaOutfitForIndex((YunaOutfitIndexOf(current) + 1) % 3);

        public static string ToggleRikkuOutfit(string? current) =>
            NormalizeRikkuOutfit(current).Length == 0 ? OutfitX2RikkuThief : OutfitFfx;

        public static string? ResolveYunaOverride(string? arg, bool flag)
        {
            if (!string.IsNullOrWhiteSpace(arg))
            {
                var sw = ParseSwitch(arg);
                if (sw.HasValue) return sw.Value ? OutfitX2YunaGunner : OutfitFfx;
                string norm = NormalizeYunaOutfit(arg);
                return norm.Length > 0 || string.Equals(arg!.Trim(), "ffx", StringComparison.OrdinalIgnoreCase) ? norm : null;
            }
            return flag ? OutfitX2YunaGunner : null;
        }

        public static string? ResolveRikkuOverride(string? arg, bool flag)
        {
            if (!string.IsNullOrWhiteSpace(arg))
            {
                var sw = ParseSwitch(arg);
                if (sw.HasValue) return sw.Value ? OutfitX2RikkuThief : OutfitFfx;
                string norm = NormalizeRikkuOutfit(arg);
                return norm.Length > 0 || string.Equals(arg!.Trim(), "ffx", StringComparison.OrdinalIgnoreCase) ? norm : null;
            }
            return flag ? OutfitX2RikkuThief : null;
        }

        /// <summary>
        /// Graphics page label for Settings › Graphics › Character models › Yuna: "FFX", "FFX-2" or "Wedding dress";
        /// FFX-2 without <c>FFX2_Data.vbf</c> reads "FFX-2 data not found" (the wedding dress needs no archive).
        /// </summary>
        public static string YunaOutfitLabel(UserSettings prefs)
        {
            int index = YunaOutfitIndex(prefs);
            if (index == 1 && !X2ArchiveAvailable) return MissingX2DataLabel;
            return YunaOutfitLabels[index];
        }

        /// <summary>Graphics page label for Settings › Graphics › Character models › Rikku.</summary>
        public static string RikkuOutfitLabel(UserSettings prefs)
        {
            EnsureCli();
            if (!X2ArchiveAvailable) return MissingX2DataLabel;
            string outfit = _cliRikkuOutfit ?? NormalizeRikkuOutfit(prefs.RikkuModel);
            return outfit.Length > 0 ? "FFX-2" : "FFX";
        }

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

        /// <summary>True when High-detail field models is active right now (Remastered only; battle has its own rule, see <see cref="HighDetailBattleEnabled"/>).</summary>
        public static bool HighDetailFieldEnabled => !LiveLook.Classic && HighDetailPreference;

        /// <summary>
        /// Lane B482: true when battle shows the HD model of Yuna and Rikku in every outfit (Remastered; owner 2026-12-16,
        /// after the wedding dress). Classic keeps the game's battle models. The other characters keep theirs.
        /// </summary>
        public static bool HighDetailBattleEnabled => !LiveLook.Classic;

        /// <summary>Lane B482: the party models that take their HD model in Remastered battle (Yuna, Rikku).</summary>
        private static readonly Dictionary<string, string> BattleHighDetail = new(StringComparer.OrdinalIgnoreCase)
        {
            ["c002"] = "c102",
            ["c007"] = "c107",
        };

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
        /// Applies active outfit swaps (FFX-2, lane B439's wedding dress) in both looks; only the party's own models
        /// (<c>c002</c>/<c>c102</c>, <c>c007</c>/<c>c107</c>) swap, so story outfits (<c>c041</c>, the diver and
        /// underwater <c>c80x</c>, the wedding scenes' own <c>c121</c>/<c>c043</c>) keep their model. An FFX-2 swap
        /// falls back to FFX when <c>FFX2_Data.vbf</c> is missing. Otherwise applies High-detail field models
        /// (Remastered field rooms). Lane B482: Remastered battle shows Yuna's and Rikku's HD model in every outfit;
        /// the other characters keep their battle models.
        /// </summary>
        public static string ResolveModel(string gameModel, bool inBattle)
        {
            string yuna = YunaOutfitPreference;
            string rikku = RikkuOutfitPreference;
            bool needX2 = HasX2Proto || NeedsX2(yuna) || rikku.Length > 0;
            return ResolveModel(gameModel, enabled: HighDetailPreference, classic: LiveLook.Classic, inBattle: inBattle,
                yunaOutfit: yuna, rikkuOutfit: rikku, x2Available: needX2 && X2ArchiveAvailable);
        }

        /// <summary>Pure resolver used by runtime and EditMode tests (reads current Yuna/Rikku outfit preferences).</summary>
        public static string ResolveModel(string gameModel, bool enabled, bool classic, bool inBattle)
        {
            string yuna = YunaOutfitPreference;
            string rikku = RikkuOutfitPreference;
            bool needX2 = HasX2Proto || NeedsX2(yuna) || rikku.Length > 0;
            return ResolveModel(gameModel, enabled, classic, inBattle, yuna, rikku, needX2 && X2ArchiveAvailable);
        }

        /// <summary>Pure resolver with explicit FFX-2 outfit ids and archive availability (for EditMode tests).</summary>
        public static string ResolveModel(string gameModel, bool enabled, bool classic, bool inBattle,
            string yunaOutfit, string rikkuOutfit, bool x2Available) =>
            ResolveModel(gameModel, enabled, classic, inBattle, yunaOutfit, rikkuOutfit, x2Available, battleHd: true);

        /// <summary>
        /// Pure resolver. <paramref name="battleHd"/> false keeps the rule from before lane B482 (battle keeps the
        /// standard models; the menus' figures use it).
        /// </summary>
        public static string ResolveModel(string gameModel, bool enabled, bool classic, bool inBattle,
            string yunaOutfit, string rikkuOutfit, bool x2Available, bool battleHd)
        {
            if (string.IsNullOrEmpty(gameModel))
                return gameModel;
            EnsureCli();
            if (x2Available && _cliX2Proto != null && _cliX2Proto.TryGetValue(gameModel, out var x2Proto))
                return x2Proto;
            bool hdBattle = battleHd && inBattle && !classic;
            bool wantHd = (enabled && !classic && !inBattle) || hdBattle;
            string? pick = null;
            if (YunaOutfits.TryGetValue(NormalizeYunaOutfit(yunaOutfit), out var yunaPair) && (x2Available || !yunaPair.NeedsX2))
                pick = PickOutfit(gameModel, "c002", "c102", yunaPair, wantHd, classic);
            if (pick == null && x2Available && RikkuOutfits.TryGetValue(NormalizeRikkuOutfit(rikkuOutfit), out var rikkuPair))
                pick = PickOutfit(gameModel, "c007", "c107", rikkuPair, wantHd, classic);
            // review (B302): an outfit model the import refused (archive present but the model unreadable) falls back
            // to the FFX model, so the character is never left undrawn.
            if (pick != null && (X2Failed.Count == 0 || !X2Failed.Contains(pick)))
                return pick;
            if (hdBattle && BattleHighDetail.TryGetValue(gameModel, out var battleHigh))
                return battleHigh;
            if (inBattle || !enabled || classic)
                return gameModel;
            return HighPolyMap.TryGetValue(gameModel, out var high) ? high : gameModel;
        }

        /// <summary>
        /// Lane B482: the model the menus' figures (party picker, formation) show for <paramref name="gameModel"/>: the
        /// outfit swap with the battle rule from before B482 (standard models, the wedding dress HD in Remastered).
        /// </summary>
        public static string ResolveMenuModel(string gameModel)
        {
            string yuna = YunaOutfitPreference;
            string rikku = RikkuOutfitPreference;
            bool needX2 = HasX2Proto || NeedsX2(yuna) || rikku.Length > 0;
            return ResolveModel(gameModel, HighDetailPreference, LiveLook.Classic, inBattle: true, yuna, rikku,
                needX2 && X2ArchiveAvailable, battleHd: false);
        }

        /// <summary>
        /// The outfit model for party model <paramref name="gameModel"/> when it is the character's standard
        /// (<paramref name="standard"/>) or cutscene (<paramref name="cutscene"/>) model; null for any other model (story
        /// outfits keep theirs). The cutscene model always takes the HD outfit; the standard one takes it in the
        /// Remastered field with High-detail field models on, in Remastered battle (lane B482), or everywhere in
        /// Remastered for an outfit that asks.
        /// </summary>
        private static string? PickOutfit(string gameModel, string standard, string cutscene, in OutfitPair pair,
            bool wantHd, bool classic)
        {
            if (string.Equals(gameModel, standard, StringComparison.OrdinalIgnoreCase))
                return wantHd || (pair.HighDetailInRemastered && !classic) ? pair.HighDetail : pair.Standard;
            if (string.Equals(gameModel, cutscene, StringComparison.OrdinalIgnoreCase))
                return pair.HighDetail;
            return null;
        }

        /// <summary>
        /// Stable pool/cache key distinguishing swapped <c>c00x&gt;c10x</c> / <c>c00x&gt;x2_*</c> instances from native
        /// models without allocating per frame for known party swaps.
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
            if (OutfitPoolKeys.TryGetValue((gameModel, visualModel), out var x2Cached))
                return x2Cached;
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

            _cliYunaOutfit = ResolveYunaOverride(GameSettings.Arg("yuna-outfit") ?? GameSettings.Arg("x2-yuna"), GameSettings.Flag("x2-yuna"));
            _cliRikkuOutfit = ResolveRikkuOverride(GameSettings.Arg("x2-rikku"), GameSettings.Flag("x2-rikku"));
            _cliNoX2Data = GameSettings.Flag("no-x2-data");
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

        /// <summary>For EditMode tests only: overrides FFX-2 character outfits and archive presence.</summary>
        internal static void OverrideX2ForTest(string? yunaOutfit, string? rikkuOutfit, bool? x2Available)
        {
            _testYunaOutfit = yunaOutfit != null ? NormalizeYunaOutfit(yunaOutfit) : null;
            _testRikkuOutfit = rikkuOutfit != null ? NormalizeRikkuOutfit(rikkuOutfit) : null;
            _testX2Available = x2Available;
            _revision++;
        }

        /// <summary>For EditMode tests only: replaces the native archive check and the clock its miss cache uses.</summary>
        internal static void OverrideX2ProbeForTest(Func<bool>? probe, long? nowMs)
        {
            _testX2Probe = probe;
            _testNowMs = nowMs;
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
            _cliYunaOutfit = null;
            _cliRikkuOutfit = null;
            _cliNoX2Data = false;
            _cliX2Proto = null;
            _testSmoothHands = null;
            _testHighDetailField = null;
            _testYunaOutfit = null;
            _testRikkuOutfit = null;
            _testX2Available = null;
            _cachedX2Checked = false;
            _cachedX2Value = false;
            _x2MissUntilMs = 0;
            _testX2Probe = null;
            _testNowMs = null;
            X2Failed.Clear();
            _revision++;
        }
    }
}
