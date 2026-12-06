#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B107: one dropped gear spoil mapped to its 3D model in <c>chr/wep/</c>.
    /// Both party weapons (<c>w001..w065</c>) and party armour (<c>w066..w098</c>) resolve from
    /// <c>w_name.bin</c> (<c>+0x38 + 2 * character</c>) at run time; consumable items have no 3D models in FFX's data.
    /// </summary>
    public readonly struct SpoilModelEntry : IEquatable<SpoilModelEntry>
    {
        public readonly int SpoilIndex;
        public readonly int ModelId;
        public readonly string ModelName;
        public readonly string Label;
        public readonly bool IsArmor;

        public SpoilModelEntry(int spoilIndex, int modelId, string modelName, string label, bool isArmor)
        {
            SpoilIndex = spoilIndex;
            ModelId = modelId;
            ModelName = modelName;
            Label = label;
            IsArmor = isArmor;
        }

        public bool Equals(SpoilModelEntry other) =>
            SpoilIndex == other.SpoilIndex
            && ModelId == other.ModelId
            && string.Equals(ModelName, other.ModelName, StringComparison.Ordinal)
            && string.Equals(Label, other.Label, StringComparison.Ordinal)
            && IsArmor == other.IsArmor;

        public override bool Equals(object? obj) => obj is SpoilModelEntry other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(SpoilIndex, ModelId, ModelName, Label, IsArmor);
    }

    /// <summary>
    /// Lane B107: maps equipment spoils (<see cref="GearSpoil"/>) and pending battle drop model ids
    /// (<see cref="BattleView.SpoilModels"/>) to <c>chr/wep/wNNN</c> asset names without embedding any game tables.
    /// </summary>
    public static class SpoilsModelResolver
    {
        public const int WeaponModelPrefix = 0x4000;
        public const int ArmorModelMin = 66;
        public const int ArmorModelMax = 98;
        private const int MaxPartyCharacters = 7;

        private static readonly string[] CachedNames = BuildNames(128);

        private static string[] BuildNames(int count)
        {
            var names = new string[count];
            for (int i = 0; i < count; i++)
                names[i] = "w" + i.ToString("D3", CultureInfo.InvariantCulture);
            return names;
        }

        /// <summary>Formats a raw <c>0x4000 | n</c> model id into <c>wNNN</c>; null for invalid or non-equipment ids.</summary>
        public static string? ModelName(int modelId)
        {
            if ((modelId & 0xf000) != WeaponModelPrefix) return null;
            int num = modelId & 0x0fff;
            if (num <= 0) return null;
            return num < CachedNames.Length
                ? CachedNames[num]
                : "w" + num.ToString("D3", CultureInfo.InvariantCulture);
        }

        /// <summary>True when <paramref name="modelId"/> is one of the 33 party armour models (<c>w066..w098</c>).</summary>
        public static bool IsArmorModel(int modelId)
        {
            if ((modelId & 0xf000) != WeaponModelPrefix) return false;
            int num = modelId & 0x0fff;
            return num >= ArmorModelMin && num <= ArmorModelMax;
        }

        /// <summary>The lookup key handed to <c>ffxu_weapon_model</c>: <c>nameId | (character &lt;&lt; 16)</c>, or -1 if invalid.</summary>
        public static long RecordKey(GearSpoil? spoil)
        {
            if (spoil == null || !spoil.Used || spoil.Character >= MaxPartyCharacters) return -1;
            return spoil.NameId | ((long)spoil.Character << 16);
        }

        /// <summary>Resolves one <see cref="GearSpoil"/> to its <c>wNNN</c> model name via <paramref name="modelLookup"/>.</summary>
        public static string? Resolve(GearSpoil? spoil, Func<long, int> modelLookup, out int modelId)
        {
            modelId = 0;
            long key = RecordKey(spoil);
            if (key < 0) return null;
            modelId = modelLookup(key);
            return ModelName(modelId);
        }

        /// <summary>
        /// Collects up to <paramref name="maxCount"/> resolved equipment spoils from <paramref name="spoils"/> into
        /// <paramref name="into"/>. Preserves the results screen's order; skips unused or unmapped entries.
        /// </summary>
        public static int Collect(IReadOnlyList<GearSpoil>? spoils, Func<long, int> modelLookup,
            Func<GearSpoil, string>? labelOf, List<SpoilModelEntry> into, int maxCount = SpoilsModelLayout.MaxSlots)
        {
            into.Clear();
            if (spoils == null || maxCount <= 0) return 0;
            int usedIndex = 0;
            for (int i = 0; i < spoils.Count && into.Count < maxCount; i++)
            {
                var g = spoils[i];
                if (g == null || !g.Used) continue;
                int row = usedIndex++;
                if (Resolve(g, modelLookup, out int id) is not { } model) continue;
                string label = labelOf != null ? (labelOf(g) ?? "") : "";
                into.Add(new SpoilModelEntry(row, id, model, label, IsArmorModel(id)));
            }
            return into.Count;
        }

        /// <summary>
        /// Collects distinct pending <c>wNNN</c> model names from <paramref name="view"/> so they can be pre-imported
        /// during the battle victory sequence before the results screen opens.
        /// </summary>
        public static int CollectPending(BattleView? view, List<string> into)
        {
            into.Clear();
            if (view == null) return 0;
            int n = Math.Min(view.SpoilModelCount, BattleView.MaxSpoilModels);
            for (int i = 0; i < n; i++)
            {
                if (ModelName(view.SpoilModels[i]) is not { } name) continue;
                bool seen = false;
                for (int k = 0; k < into.Count; k++)
                    if (string.Equals(into[k], name, StringComparison.Ordinal)) { seen = true; break; }
                if (!seen) into.Add(name);
            }
            return into.Count;
        }
    }

    /// <summary>
    /// Lane B107 / B121: when the results screen shows 3D spoil models. On by default in both Remastered and Classic
    /// (Settings › Interface › "3D spoils"); <c>--spoils-3d=on|off</c> wins in both looks.
    /// </summary>
    public static class SpoilsModelRules
    {
        // The process's own --spoils-3d, parsed once: Active() runs every frame while the results are open, and
        // GameSettings.Arg builds its "--spoils-3d=" prefix string on each call (review: per-frame allocation).
        private static bool _processParsed;
        private static bool? _process;

        public static bool? CliOverride(Func<string, string?>? arg = null)
        {
            if (arg != null) return Parse(arg("spoils-3d"));
            if (!_processParsed)
            {
                _process = Parse(GameSettings.Arg("spoils-3d"));
                _processParsed = true;
            }
            return _process;
        }

        private static bool? Parse(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (raw is "on" or "On" or "ON") return true;
            if (raw is "off" or "Off" or "OFF") return false;
            return bool.TryParse(raw, out bool parsed) ? parsed : (bool?)null;
        }

        public static bool Enabled(bool setting, bool classic, bool? cliOverride) =>
            cliOverride ?? setting;

        public static bool Active(UserSettings? prefs = null, bool? classicOverride = null, Func<string, string?>? arg = null)
        {
            bool classic = classicOverride ?? Looks.LiveLook.Classic;
            bool setting = (prefs ?? UserSettings.Current).Spoils3D;
            return Enabled(setting, classic, CliOverride(arg));
        }

        public static string Label(UserSettings prefs, bool? classicOverride = null, Func<string, string?>? arg = null)
        {
            bool classic = classicOverride ?? Looks.LiveLook.Classic;
            bool? over = CliOverride(arg);
            return Enabled(prefs.Spoils3D, classic, over) ? "On" : "Off";
        }
    }

    /// <summary>
    /// Lane B107: pure layout solver for the 3D spoil preview tray inside the "Equipment won" column, below its text
    /// rows. Guarantees every visible tile fits strictly inside the remaining column width and height with zero overlap
    /// against text rows, column borders, or sibling tiles across 16:9, 21:9, and 4:3.
    /// </summary>
    public static class SpoilsModelLayout
    {
        public const int MaxSlots = 6;
        public const int MaxColumns = 3;
        public const float MinTileSize = 52f;
        public const float MinCaptionTileSize = 64f;
        public const float MaxTileSize = 112f;
        public const float Gap = 8f;
        public const float CaptionHeight = 16f;
        public const float ExtraLineHeight = 16f;
        public const float TopMargin = 8f;

        public readonly struct Plan
        {
            public readonly int VisibleCount;
            public readonly int Columns;
            public readonly int Rows;
            public readonly float TileSize;
            public readonly float Caption;
            public readonly int ExtraCount;
            public readonly float TotalHeight;

            public Plan(int visibleCount, int columns, int rows, float tileSize, float caption, int extraCount, float totalHeight)
            {
                VisibleCount = visibleCount;
                Columns = columns;
                Rows = rows;
                TileSize = tileSize;
                Caption = caption;
                ExtraCount = extraCount;
                TotalHeight = totalHeight;
            }

            public bool Empty => VisibleCount <= 0;

            /// <summary>The tile's bounding rectangle in tray-local coordinates (top-left origin, panel units).</summary>
            public Rect TileRect(int index)
            {
                if (index < 0 || index >= VisibleCount || Columns <= 0) return Rect.zero;
                int col = index % Columns;
                int row = index / Columns;
                float cellHeight = TileSize + Caption;
                float x = col * (TileSize + Gap);
                float y = TopMargin + row * (cellHeight + Gap);
                return new Rect(x, y, TileSize, cellHeight);
            }
        }

        /// <summary>
        /// Computes the largest clean tile grid that fits strictly within <paramref name="availableWidth"/> ×
        /// <paramref name="availableHeight"/> for <paramref name="modelCount"/> resolved spoils.
        /// </summary>
        public static Plan Compute(int modelCount, float availableWidth, float availableHeight)
        {
            if (modelCount <= 0 || float.IsNaN(availableWidth) || float.IsNaN(availableHeight))
                return default;
            if (availableWidth < MinTileSize || availableHeight < TopMargin + MinTileSize)
                return default;

            int capped = Math.Min(modelCount, MaxSlots);

            // Try 2 rows first when there are 4..6 models; fall back to 1 row if height is tight (e.g. 7-member .br-tight).
            if (capped > MaxColumns)
            {
                int cols2 = Math.Min(MaxColumns, (capped + 1) / 2);
                int rows2 = 2;
                int extra2 = modelCount - capped;
                if (TryFit(capped, cols2, rows2, extra2, availableWidth, availableHeight, CaptionHeight, out var plan2))
                    return plan2;
                if (TryFit(capped, cols2, rows2, extra2, availableWidth, availableHeight, 0f, out var plan2NoCap))
                    return plan2NoCap;
            }

            // 1 row of up to MaxColumns (3) tiles.
            int visible1 = Math.Min(capped, MaxColumns);
            int extra1 = modelCount - visible1;
            if (TryFit(visible1, visible1, 1, extra1, availableWidth, availableHeight, CaptionHeight, out var plan1))
                return plan1;
            if (TryFit(visible1, visible1, 1, extra1, availableWidth, availableHeight, 0f, out var plan1NoCap))
                return plan1NoCap;

            // If column is very narrow (can't fit 3 at MinTileSize), step down columns to 2 or 1.
            for (int cols = visible1 - 1; cols >= 1; cols--)
            {
                int extra = modelCount - cols;
                if (TryFit(cols, cols, 1, extra, availableWidth, availableHeight, CaptionHeight, out var narrow))
                    return narrow;
                if (TryFit(cols, cols, 1, extra, availableWidth, availableHeight, 0f, out var narrowNoCap))
                    return narrowNoCap;
            }
            return default;
        }

        private static bool TryFit(int visible, int cols, int rows, int extra, float availW, float availH,
            float captionH, out Plan plan)
        {
            plan = default;
            if (visible <= 0 || cols <= 0 || rows <= 0) return false;
            float extraH = extra > 0 ? ExtraLineHeight + 2f : 0f;
            float maxTileW = (availW - (cols - 1) * Gap) / cols;
            float maxTileH = (availH - TopMargin - extraH - (rows - 1) * Gap - rows * captionH) / rows;
            float tile = Mathf.Floor(Mathf.Min(MaxTileSize, Mathf.Min(maxTileW, maxTileH)));
            if (tile < MinTileSize) return false;
            // Omit captions on small tiles (< 64 px) so labels do not truncate to a few characters (B107 review).
            if (captionH > 0f && tile < MinCaptionTileSize) return false;
            float totalH = TopMargin + rows * (tile + captionH) + (rows - 1) * Gap + extraH;
            if (totalH > availH + 0.5f) return false;
            plan = new Plan(visible, cols, rows, tile, captionH, extra, totalH);
            return true;
        }
    }
}
