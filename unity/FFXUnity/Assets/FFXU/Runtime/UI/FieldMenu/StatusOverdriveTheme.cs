#nullable enable
using System.Collections.Generic;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Centralized layout thresholds, fallback labels, element/status metadata, and look class names for the
    /// Triangle › Status and Overdrive pages (lane B162). Kept as plain read-only tables so layout constants,
    /// labels, and palette tokens are cleanly separated from the native readers and input drivers (RULES "Lua first").
    /// </summary>
    public static class StatusOverdriveTheme
    {
        public const string StylesheetResource = "ffxu-status-overdrive";
        public const string ClassicClass = "so-classic";
        public const string CompactClass = "so-compact";
        public const float CompactViewportHeight = 760f;
        public const float CompactViewportWidth = 1100f;
        public const int StatMax = 255;

        /// <summary>Canonical FFX stat labels (matching <c>ply_save +0x2f..+0x36</c> order).</summary>
        public static readonly string[] StatNames =
        {
            "Strength", "Defense", "Magic", "Magic Def.",
            "Agility", "Luck", "Evasion", "Accuracy",
        };

        /// <summary>Short stat tags for narrow/compact layouts.</summary>
        public static readonly string[] StatShortNames =
        {
            "STR", "DEF", "MAG", "MDF",
            "AGI", "LCK", "EVA", "ACC",
        };

        /// <summary>Status page sub-page titles (pages 0..4 opened by Confirm in <c>TkMenuCtrlStatus</c>).</summary>
        public static readonly string[] SubPageTitles =
        {
            "Auto-Abilities", "Skill", "Special", "Black Magic", "White Magic",
        };

        /// <summary>Element names and CSS colour classes for bits 0..4 (Fire, Ice, Lightning, Water, Holy).</summary>
        public static readonly string[] ElementNames = { "Fire", "Ice", "Lightning", "Water", "Holy" };
        public static readonly string[] ElementClasses = { "so-elem-fire", "so-elem-ice", "so-elem-thunder", "so-elem-water", "so-elem-holy" };

        /// <summary>Fallback Overdrive mode names for mode ids 0..16 if kernel menu1 text is unavailable.</summary>
        public static readonly string[] OverdriveModeFallbackNames =
        {
            "Warrior", "Comrade", "Stoic", "Healer", "Tactician",
            "Victim", "Dancer", "Avenger", "Slayer", "Hero",
            "Rook", "Victor", "Coward", "Ally", "Sufferer",
            "Daredevil", "Loner",
        };

        /// <summary>Fallback status names for <c>menu1</c> IDs (<c>0x1006..0x1011</c>, <c>0x1012..0x101e</c>, <c>0x1020..0x102e</c>).</summary>
        public static readonly IReadOnlyDictionary<ushort, string> StatusFallbackNames = new Dictionary<ushort, string>
        {
            // Permanent statuses (0x1006 + 0..11)
            { 0x1006, "KO" }, { 0x1007, "Zombie" }, { 0x1008, "Petrify" }, { 0x1009, "Poison" },
            { 0x100a, "Power Break" }, { 0x100b, "Magic Break" }, { 0x100c, "Armor Break" }, { 0x100d, "Mental Break" },
            { 0x100e, "Confuse" }, { 0x100f, "Berserk" }, { 0x1010, "Provoke" }, { 0x1011, "Threaten" },
            // Temporal counter statuses (0x1012 + 0..12)
            { 0x1012, "Sleep" }, { 0x1013, "Silence" }, { 0x1014, "Darkness" }, { 0x1015, "Shell" },
            { 0x1016, "Protect" }, { 0x1017, "Reflect" }, { 0x1018, "NulTide" }, { 0x1019, "NulBlaze" },
            { 0x101a, "NulShock" }, { 0x101b, "NulFrost" }, { 0x101c, "Regen" }, { 0x101d, "Haste" },
            { 0x101e, "Slow" },
            // Extra statuses (0x1020 + 0..14, matching ffx-battle actor +0x616 / battle.md)
            { 0x1020, "Scan" }, { 0x1021, "Distill Power" }, { 0x1022, "Distill Mana" }, { 0x1023, "Distill Speed" },
            { 0x1024, "Distill Move" }, { 0x1025, "Distill Ability" }, { 0x1026, "Shield" }, { 0x1027, "Boost" },
            { 0x1028, "Eject" }, { 0x1029, "Auto-Life" }, { 0x102a, "Curse" }, { 0x102b, "Defend" },
            { 0x102c, "Guard" }, { 0x102d, "Sentinel" }, { 0x102e, "Doom" },
        };

        /// <summary>Fallback Overdrive category names by party member index (0..7).</summary>
        public static readonly string[] OverdriveCategoryFallbacks =
        {
            "Swordplay", "Grand Summon", "Bushido", "Ronso Rage", "Slots", "Fury", "Mix", "Requiem",
        };

        public static string OverdriveModeName(byte modeId) =>
            modeId < OverdriveModeFallbackNames.Length ? OverdriveModeFallbackNames[modeId] : $"Mode {modeId}";

        public static string StatusName(ushort menu1Id) =>
            StatusFallbackNames.TryGetValue(menu1Id, out string? name) ? name : $"Status 0x{menu1Id:X4}";

        public static string OverdriveCategory(byte chrId) =>
            chrId < OverdriveCategoryFallbacks.Length ? OverdriveCategoryFallbacks[chrId] : "Overdrive";
    }
}
