// FFXU (lane B110, kilika-road): whole-game source-based fire catalogue.
// Identifies game fires by their field-program source (level key + program index in g_FpData) rather than
// screen-space colour/bounds clustering, mapping each fire type to one Remastered recipe and each live instance
// 1-for-1 to one Remastered fire anchored directly to the game's own transform.
// Contains only FFXU's own identifiers, types, counts and recipe parameters (no game asset bytes).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    /// <summary>Fire archetypes across Final Fantasy X, each backed by one Remastered recipe.</summary>
    internal enum FireType : byte
    {
        None = 0,
        /// <summary>Stone/metal temple and shrine braziers (Kilika, Besaid, Baaj, Bevelle, Guadosalam, Remiem).</summary>
        TempleBrazier = 1,
        /// <summary>Standing and wall-mounted torches (Kilika Port, Luca, Besaid Village, Mushroom Rock, Guadosalam).</summary>
        Torch = 2,
        /// <summary>Small interior temple and hut candles (Besaid Temple, Besaid huts).</summary>
        Candle = 3,
        /// <summary>Wood campfires and village bonfires (Zanarkand Ruins, Baaj, Besaid night).</summary>
        Campfire = 4,
        /// <summary>Burning wreckage / ruin flames (Al Bhed Home, Bikanel exterior, Home battle stage).</summary>
        WreckageFire = 5,
        /// <summary>Opening Zanarkand campfire (znkd06-fp0), handled by FireReplacement's dedicated hero campfire pass.</summary>
        HeroCampfire = 6,
    }

    /// <summary>One live field-program entry read from native <c>g_FpData</c> / <c>g_FpRun</c> / <c>g_FpDisp</c>.</summary>
    internal struct FpEntry
    {
        internal const ushort FlagActive = 1 << 0;
        internal const ushort FlagHasObjects = 1 << 1;
        internal const ushort FlagPlacedByMatrix = 1 << 2;
        internal const ushort FlagHidden = 1 << 3;

        public ushort EntryIndex;
        public ushort ProgIndex;
        public ushort EntryId;
        public ushort StateFlags;
        public Vector3 Pos;
        public Vector3 Scale;

        public bool IsActive => (StateFlags & FlagActive) != 0;
        public bool HasObjects => (StateFlags & FlagHasObjects) != 0;
        public bool PlacedByMatrix => (StateFlags & FlagPlacedByMatrix) != 0;
        public bool IsHidden => (StateFlags & FlagHidden) != 0;

        /// <summary>Decodes the buffer returned by <c>FfxGame.FxFpEntriesInto</c> into <paramref name="dest"/>.</summary>
        internal static int Decode(byte[] bytes, int length, List<FpEntry> dest)
        {
            dest.Clear();
            if (bytes == null || length < 4) return 0;
            int count = BitConverter.ToInt32(bytes, 0);
            if (count <= 0) return 0;
            int maxCount = (length - 4) / 32;
            if (count > maxCount) count = maxCount;
            if (dest.Capacity < count) dest.Capacity = count;
            for (int i = 0; i < count; i++)
            {
                int o = 4 + i * 32;
                dest.Add(new FpEntry
                {
                    EntryIndex = BitConverter.ToUInt16(bytes, o + 0),
                    ProgIndex = BitConverter.ToUInt16(bytes, o + 2),
                    EntryId = BitConverter.ToUInt16(bytes, o + 4),
                    StateFlags = BitConverter.ToUInt16(bytes, o + 6),
                    Pos = Gd.Space.Point(new Vector3(
                        BitConverter.ToSingle(bytes, o + 8),
                        BitConverter.ToSingle(bytes, o + 12),
                        BitConverter.ToSingle(bytes, o + 16))),
                    Scale = new Vector3(
                        BitConverter.ToSingle(bytes, o + 20),
                        BitConverter.ToSingle(bytes, o + 24),
                        BitConverter.ToSingle(bytes, o + 28)),
                });
            }
            return count;
        }
    }

    /// <summary>Remastered rendering recipe shared by every fire instance of a <see cref="FireType"/>.</summary>
    internal readonly struct FireRecipe
    {
        public readonly float BaseRadius;
        public readonly float BaseHeight;
        public readonly float BaseOffsetY;
        public readonly float MinRadius;
        public readonly float MaxRadius;
        public readonly float MinHeight;
        public readonly float MaxHeight;
        public readonly float Intensity;
        public readonly float LightPower;

        public FireRecipe(float baseRadius, float baseHeight, float baseOffsetY,
            float minRadius, float maxRadius, float minHeight, float maxHeight,
            float intensity, float lightPower)
        {
            BaseRadius = baseRadius;
            BaseHeight = baseHeight;
            BaseOffsetY = baseOffsetY;
            MinRadius = minRadius;
            MaxRadius = maxRadius;
            MinHeight = minHeight;
            MaxHeight = maxHeight;
            Intensity = intensity;
            LightPower = lightPower;
        }
    }

    /// <summary>One catalogued field program inside a map.</summary>
    internal readonly struct FireRule
    {
        public readonly string LevelKey;
        public readonly ushort ProgIndex;
        public readonly FireType Type;
        /// <summary>Normalizes the program's native entry scale + internal pppScale into the recipe's 1.0 scale.</summary>
        public readonly float ScaleMul;
        /// <summary>Vertical base offset multiplier (applied to recipe BaseOffsetY * effectiveScale).</summary>
        public readonly float OffsetYMul;
        /// <summary>
        /// True for secondary co-located flame/spark layers sitting on the exact same fire as a primary rule:
        /// hides the duplicate classic flame card without spawning a second Remastered fire.
        /// </summary>
        public readonly bool HideOnly;
        /// <summary>Expected entry count in the map's field-program table (for offline &amp; live census checks).</summary>
        public readonly int ExpectedCount;

        public FireRule(string levelKey, ushort progIndex, FireType type,
            float scaleMul = 1f, float offsetYMul = 1f, bool hideOnly = false, int expectedCount = 0)
        {
            LevelKey = levelKey;
            ProgIndex = progIndex;
            Type = type;
            ScaleMul = scaleMul;
            OffsetYMul = offsetYMul;
            HideOnly = hideOnly;
            ExpectedCount = expectedCount;
        }
    }

    /// <summary>
    /// Whole-game catalogue of FFX field-program fires grouped into <see cref="FireType"/> archetypes.
    /// Built offline from the game's 491 mapout.vpa field-program tables (39 orange-fire maps covering every area).
    /// </summary>
    internal static class FireCatalogue
    {
        private static readonly FireRecipe[] Recipes =
        {
            default, // None
            // TempleBrazier: Kilika, Besaid, Baaj, Bevelle, Guadosalam, Remiem temple braziers
            new FireRecipe(4.6f, 16.5f, -1.5f, 2.0f, 14.0f, 6.0f, 52.0f, 0.65f, 0.45f),
            // Torch: standing and wall torches
            new FireRecipe(2.8f, 10.5f, -1.0f, 1.4f, 10.0f, 4.5f, 32.0f, 0.62f, 0.40f),
            // Candle: small interior temple/hut candles
            new FireRecipe(1.6f, 5.5f, -0.3f, 1.0f, 4.5f, 3.0f, 14.0f, 0.58f, 0.30f),
            // Campfire: wood campfires and bonfires
            new FireRecipe(4.2f, 12.5f, -1.2f, 2.2f, 14.0f, 6.0f, 40.0f, 0.72f, 0.55f),
            // WreckageFire: burning Al Bhed Home / Bikanel ruins
            new FireRecipe(7.5f, 24.0f, -4.0f, 3.0f, 16.0f, 10.0f, 56.0f, 0.70f, 0.45f),
            // HeroCampfire: handled by FireReplacement's CampfireKey path
            new FireRecipe(4.2f, 12.5f, -1.2f, 2.2f, 14.0f, 6.0f, 40.0f, 0.72f, 0.55f),
        };

        /// <summary>
        /// All catalogued orange-fire field programs across Final Fantasy X (39 maps: 38 field maps + 1 battle stage).
        /// Non-orange magical flames (Macalania blue ice flames, Bevelle cyan flames, Kilika green wall sconces) and
        /// static 1-frame lamp/lens glows (S.S. Liki/Winno, Zanarkand streetlights, Bevelle lamps) are deliberately
        /// excluded so they stay true to the game's art direction.
        /// </summary>
        internal static readonly FireRule[] Rules =
        {
            // --- Kilika (road, courtyard, great hall, cloister, shrine, port) ---
            new FireRule("klyt01", 3, FireType.TempleBrazier, scaleMul: 0.55f, offsetYMul: 0.8f, expectedCount: 10),
            new FireRule("klyt03", 0, FireType.TempleBrazier, scaleMul: 2.30f, offsetYMul: 1.0f, expectedCount: 6),
            new FireRule("klyt03", 1, FireType.TempleBrazier, scaleMul: 2.75f, offsetYMul: 1.0f, expectedCount: 6),
            new FireRule("klyt03", 2, FireType.TempleBrazier, scaleMul: 2.00f, offsetYMul: 1.2f, expectedCount: 4),
            new FireRule("klyt05", 0, FireType.TempleBrazier, scaleMul: 2.00f, offsetYMul: 1.0f, expectedCount: 8),
            new FireRule("klyt05", 5, FireType.TempleBrazier, scaleMul: 1.75f, offsetYMul: 1.0f, expectedCount: 1),
            new FireRule("klyt05", 6, FireType.TempleBrazier, scaleMul: 1.75f, offsetYMul: 1.0f, expectedCount: 1),
            new FireRule("klyt09", 1, FireType.TempleBrazier, scaleMul: 2.40f, offsetYMul: 1.0f, expectedCount: 4),
            new FireRule("klyt09", 3, FireType.TempleBrazier, scaleMul: 2.40f, offsetYMul: 1.0f, expectedCount: 2),
            new FireRule("klyt09", 0, FireType.TempleBrazier, hideOnly: true, expectedCount: 6), // co-located helper layer on klyt09 braziers
            new FireRule("klyt10", 12, FireType.TempleBrazier, scaleMul: 2.00f, offsetYMul: 1.0f, expectedCount: 3),
            new FireRule("klyt10", 16, FireType.TempleBrazier, scaleMul: 1.20f, offsetYMul: 1.0f, expectedCount: 1),
            new FireRule("klyt10", 15, FireType.TempleBrazier, hideOnly: true, expectedCount: 1), // co-located helper layer on fp19
            new FireRule("klyt10", 17, FireType.TempleBrazier, scaleMul: 2.20f, offsetYMul: 1.0f, expectedCount: 6),
            new FireRule("klyt10", 18, FireType.TempleBrazier, scaleMul: 3.50f, offsetYMul: 1.0f, expectedCount: 5),
            new FireRule("klyt11", 0, FireType.TempleBrazier, scaleMul: 2.60f, offsetYMul: 1.0f, expectedCount: 4),
            new FireRule("ptkl01", 4, FireType.Torch, scaleMul: 5.00f, offsetYMul: 1.0f, expectedCount: 15),
            new FireRule("ptkl10", 2, FireType.Torch, scaleMul: 5.00f, offsetYMul: 1.0f, expectedCount: 11),

            // --- Besaid (village, huts, temple entrance, interior, cloister) ---
            new FireRule("bsvr00", 1, FireType.Torch, scaleMul: 1.10f, offsetYMul: 0.6f, expectedCount: 8),
            new FireRule("bsvr01", 0, FireType.Torch, scaleMul: 1.50f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bsvr01", 1, FireType.Torch, scaleMul: 1.50f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bsvr01", 2, FireType.Torch, scaleMul: 1.50f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bsvr01", 3, FireType.Torch, scaleMul: 1.50f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bsvr01", 4, FireType.Torch, scaleMul: 1.50f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bsvr01", 5, FireType.Torch, scaleMul: 1.50f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bsvr01", 6, FireType.Torch, scaleMul: 1.50f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bsvr01", 7, FireType.Torch, scaleMul: 1.50f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bsvr01", 8, FireType.Campfire, scaleMul: 0.70f, offsetYMul: 1.0f, expectedCount: 1),
            new FireRule("bsvr01", 9, FireType.Campfire, hideOnly: true, expectedCount: 1), // co-located bonfire helper
            new FireRule("bsvr03", 1, FireType.Candle, scaleMul: 4.00f, offsetYMul: 0.5f, expectedCount: 3),
            new FireRule("bsvr06", 0, FireType.Candle, scaleMul: 5.50f, offsetYMul: 0.5f, expectedCount: 1),
            new FireRule("bsyt00", 0, FireType.TempleBrazier, scaleMul: 4.50f, offsetYMul: 0.8f, expectedCount: 2),
            new FireRule("bsyt00", 1, FireType.TempleBrazier, hideOnly: true, expectedCount: 2), // co-located spark helper
            new FireRule("bsyt03", 0, FireType.Candle, scaleMul: 2.20f, offsetYMul: 0.4f, expectedCount: 5),
            new FireRule("bsyt04", 0, FireType.Candle, scaleMul: 2.20f, offsetYMul: 0.4f, expectedCount: 5),
            new FireRule("bsyt05", 0, FireType.TempleBrazier, scaleMul: 2.00f, offsetYMul: 1.0f, expectedCount: 2),
            new FireRule("bsyt05", 1, FireType.TempleBrazier, scaleMul: 1.10f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bsyt05", 2, FireType.TempleBrazier, hideOnly: true, expectedCount: 1), // co-located cloister layer
            new FireRule("bsyt05", 3, FireType.TempleBrazier, hideOnly: true, expectedCount: 1), // co-located cloister layer

            // --- Luca (harbour docks & port torches) ---
            new FireRule("lchb00", 5, FireType.Torch, scaleMul: 5.50f, offsetYMul: 0.8f, expectedCount: 2),
            new FireRule("lchb03", 4, FireType.Torch, scaleMul: 5.50f, offsetYMul: 0.8f, expectedCount: 10),
            new FireRule("lchb06", 0, FireType.Torch, scaleMul: 1.40f, offsetYMul: 0.6f, expectedCount: 18),
            new FireRule("lchb07", 0, FireType.Torch, scaleMul: 1.40f, offsetYMul: 0.6f, expectedCount: 19),

            // --- Mushroom Rock Road ---
            new FireRule("kino02", 3, FireType.Torch, scaleMul: 3.20f, offsetYMul: 0.8f, expectedCount: 3),

            // --- Guadosalam & Farplane ---
            new FireRule("guad00", 1, FireType.Torch, scaleMul: 1.25f, offsetYMul: 0.6f, expectedCount: 6),
            new FireRule("guad02", 0, FireType.Torch, scaleMul: 1.40f, offsetYMul: 0.6f, expectedCount: 2),
            new FireRule("guad03", 3, FireType.TempleBrazier, scaleMul: 0.90f, offsetYMul: 1.0f, expectedCount: 2),
            new FireRule("guad06", 0, FireType.Torch, scaleMul: 3.00f, offsetYMul: 0.5f, expectedCount: 18),
            new FireRule("guad07", 3, FireType.Torch, scaleMul: 5.00f, offsetYMul: 0.6f, expectedCount: 2),
            new FireRule("guad07", 4, FireType.Torch, scaleMul: 5.00f, offsetYMul: 0.6f, expectedCount: 2),
            new FireRule("guad07", 5, FireType.Torch, scaleMul: 6.00f, offsetYMul: 0.6f, expectedCount: 4),

            // --- Baaj Temple ---
            new FireRule("bjyt04", 9, FireType.Campfire, scaleMul: 3.00f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bjyt04", 10, FireType.Campfire, hideOnly: true, expectedCount: 1), // co-located campfire helper
            new FireRule("bjyt08", 2, FireType.TempleBrazier, scaleMul: 4.50f, offsetYMul: 0.8f, expectedCount: 2),
            new FireRule("bjyt10", 28, FireType.TempleBrazier, scaleMul: 4.00f, offsetYMul: 0.8f, expectedCount: 4),

            // --- Bevelle & Remiem Temple ---
            new FireRule("bvyt10", 3, FireType.TempleBrazier, scaleMul: 3.50f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bvyt10", 4, FireType.TempleBrazier, hideOnly: true, expectedCount: 1), // co-located spark helper
            new FireRule("nagi06", 1, FireType.TempleBrazier, scaleMul: 0.85f, offsetYMul: 1.0f, expectedCount: 4),

            // --- Zanarkand (opening campfire + ruins campfire) ---
            new FireRule("znkd06", 0, FireType.HeroCampfire, scaleMul: 3.33f, offsetYMul: 1.0f, expectedCount: 1),
            new FireRule("zkrn00", 3, FireType.Campfire, scaleMul: 3.33f, offsetYMul: 1.0f, expectedCount: 1),

            // --- Al Bhed Home & Bikanel (burning ruins + Home battle stage) ---
            new FireRule("azit00", 0, FireType.WreckageFire, scaleMul: 0.55f, offsetYMul: 0.8f, expectedCount: 4),
            new FireRule("azit00", 1, FireType.WreckageFire, scaleMul: 0.45f, offsetYMul: 0.8f, expectedCount: 5),
            new FireRule("azit02", 0, FireType.WreckageFire, scaleMul: 0.40f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("azit03", 3, FireType.WreckageFire, scaleMul: 1.15f, offsetYMul: 0.8f, expectedCount: 14),
            new FireRule("azit03", 5, FireType.WreckageFire, scaleMul: 1.15f, offsetYMul: 0.8f, expectedCount: 10),
            new FireRule("azit04", 1, FireType.WreckageFire, scaleMul: 1.20f, offsetYMul: 0.8f, expectedCount: 2),
            new FireRule("azit04", 14, FireType.WreckageFire, scaleMul: 0.70f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("azit04", 15, FireType.WreckageFire, scaleMul: 0.90f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("azit06", 0, FireType.WreckageFire, scaleMul: 0.55f, offsetYMul: 0.8f, expectedCount: 3),
            new FireRule("azit06", 2, FireType.WreckageFire, scaleMul: 0.40f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("azit07", 1, FireType.WreckageFire, scaleMul: 0.45f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("azit07", 2, FireType.WreckageFire, scaleMul: 0.65f, offsetYMul: 0.8f, expectedCount: 2),
            new FireRule("bika04", 5, FireType.WreckageFire, scaleMul: 0.85f, offsetYMul: 0.8f, expectedCount: 3),
            new FireRule("bika04", 9, FireType.WreckageFire, scaleMul: 1.10f, offsetYMul: 0.6f, expectedCount: 2),
            new FireRule("bika04", 11, FireType.WreckageFire, scaleMul: 1.00f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("bika04", 12, FireType.WreckageFire, scaleMul: 1.10f, offsetYMul: 0.8f, expectedCount: 1),
            new FireRule("azit03_a", 6, FireType.WreckageFire, scaleMul: 1.10f, offsetYMul: 0.8f, expectedCount: 8),
            new FireRule("azit03_a", 7, FireType.WreckageFire, scaleMul: 1.00f, offsetYMul: 0.8f, expectedCount: 1),
        };

        private static readonly Dictionary<string, Dictionary<ushort, FireRule>> ByLevel = BuildIndex();

        private static Dictionary<string, Dictionary<ushort, FireRule>> BuildIndex()
        {
            var map = new Dictionary<string, Dictionary<ushort, FireRule>>(48, StringComparer.Ordinal);
            for (int i = 0; i < Rules.Length; i++)
            {
                var r = Rules[i];
                if (!map.TryGetValue(r.LevelKey, out var progs))
                    map[r.LevelKey] = progs = new Dictionary<ushort, FireRule>(8);
                progs[r.ProgIndex] = r;
            }
            return map;
        }

        /// <summary>Extracts the short room key (<c>"klyt05"</c>) from a level path (<c>"/map/klyt/klyt05/"</c>).</summary>
        internal static string LevelKeyOf(string? level)
        {
            if (string.IsNullOrEmpty(level)) return "";
            int end = level!.Length;
            while (end > 0 && level[end - 1] == '/') end--;
            int start = end;
            while (start > 0 && level[start - 1] != '/') start--;
            return level.Substring(start, end - start);
        }

        internal static FireRecipe RecipeOf(FireType type)
        {
            int idx = (int)type;
            return (uint)idx < (uint)Recipes.Length ? Recipes[idx] : default;
        }

        internal static bool HasRoom(string levelKey) => !string.IsNullOrEmpty(levelKey) && ByLevel.ContainsKey(levelKey);

        internal static bool TryMatch(string levelKey, ushort progIndex, out FireRule rule)
        {
            if (!string.IsNullOrEmpty(levelKey) && ByLevel.TryGetValue(levelKey, out var progs)
                && progs.TryGetValue(progIndex, out rule))
                return true;
            rule = default;
            return false;
        }

        /// <summary>Builds the exact 1-for-1 <see cref="FireSource"/> for a live <see cref="FpEntry"/>.</summary>
        internal static FireSource BuildSource(in FpEntry entry, in FireRule rule, string id)
        {
            var recipe = RecipeOf(rule.Type);
            float sx = Mathf.Abs(entry.Scale.x);
            float sy = Mathf.Abs(entry.Scale.y);
            float sz = Mathf.Abs(entry.Scale.z);
            float sXZ = Mathf.Max(0.02f, (sx + sz) * 0.5f) * rule.ScaleMul;
            float sY = Mathf.Max(0.02f, sy) * rule.ScaleMul;

            float radius = Mathf.Clamp(recipe.BaseRadius * sXZ, recipe.MinRadius, recipe.MaxRadius);
            float height = Mathf.Clamp(recipe.BaseHeight * sY, recipe.MinHeight, recipe.MaxHeight);
            float offsetY = recipe.BaseOffsetY * sY * rule.OffsetYMul;
            Vector3 basePos = new Vector3(entry.Pos.x, entry.Pos.y + offsetY, entry.Pos.z);

            float lightRadius = FireDetector.LightRadiusFor(radius);
            float lightReach = FireDetector.LightReachFor(radius);
            return new FireSource
            {
                Base = basePos,
                Radius = radius,
                Height = height,
                LightRadius = lightRadius,
                LightReach = lightReach,
                Intensity = recipe.Intensity,
                LightPower = recipe.LightPower,
                Seed = FireDetector.HashId(id),
            };
        }

        /// <summary>Total distinct maps covered by the whole-game fire catalogue.</summary>
        internal static int RoomCount => ByLevel.Count;
    }
}
