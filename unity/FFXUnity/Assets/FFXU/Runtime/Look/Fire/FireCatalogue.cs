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
        /// <summary>Lane B161: wide burning doorways, fire pits, and multi-plume walls of fire (e.g. Kilika Cloister).</summary>
        FireWall = 7,
    }

    /// <summary>One live field-program entry read from native <c>g_FpData</c> / <c>g_FpRun</c> / <c>g_FpDisp</c>.</summary>
    internal struct FpEntry
    {
        internal const ushort FlagActive = 1 << 0;
        internal const ushort FlagHasObjects = 1 << 1;
        internal const ushort FlagPlacedByMatrix = 1 << 2;
        internal const ushort FlagHidden = 1 << 3;
        internal const ushort FlagEnded = 1 << 4;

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
        public bool IsEnded => (StateFlags & FlagEnded) != 0;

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

    /// <summary>
    /// Remastered style recipe shared by every fire instance of a <see cref="FireType"/>.
    /// Lane B131: holds geometry bounds and flame/ember style only — strength, opacity, smoke share,
    /// flicker, light power and ember count all come from <see cref="FireCatalogue.ApplyStrengthRule"/>.
    /// </summary>
    internal readonly struct FireRecipe
    {
        public readonly float BaseRadius;
        public readonly float BaseHeight;
        public readonly float BaseOffsetY;
        public readonly float MinRadius;
        public readonly float MaxRadius;
        public readonly float MinHeight;
        public readonly float MaxHeight;
        /// <summary>Flame silhouette taper (0.35 broad billowing .. 0.85 slim teardrop candle).</summary>
        public readonly float FlameTaper;
        /// <summary>Domain-warp &amp; sway liveliness (0.45 calm candle .. 1.15 billowing wreckage).</summary>
        public readonly float Turbulence;
        /// <summary>Maximum embers at full measured strength (0 for candles .. 18 for campfires).</summary>
        public readonly int MaxEmbers;
        /// <summary>Relative ember quad size for this archetype style.</summary>
        public readonly float EmberScale;

        public FireRecipe(float baseRadius, float baseHeight, float baseOffsetY,
            float minRadius, float maxRadius, float minHeight, float maxHeight,
            float flameTaper, float turbulence, int maxEmbers, float emberScale)
        {
            BaseRadius = baseRadius;
            BaseHeight = baseHeight;
            BaseOffsetY = baseOffsetY;
            MinRadius = minRadius;
            MaxRadius = maxRadius;
            MinHeight = minHeight;
            MaxHeight = maxHeight;
            FlameTaper = flameTaper;
            Turbulence = turbulence;
            MaxEmbers = maxEmbers;
            EmberScale = emberScale;
        }
    }

    /// <summary>
    /// Lane B131: visual look metrics shared by Classic-draw measurement (<see cref="FireDetector"/>) and
    /// Remastered-quad measurement (<see cref="FireReplacement"/>) so every fire compares like with like.
    /// </summary>
    internal struct FireLookMetrics
    {
        /// <summary>Mean effective luminance of the fire's flame quads (0..1+ after PS2 2x and alpha).</summary>
        public float MeanLum;
        /// <summary>Peak effective luminance across the fire's flame quads (0..1+).</summary>
        public float PeakLum;
        /// <summary>Mean effective opacity/alpha of the fire's flame quads (0..1).</summary>
        public float Opacity;
        /// <summary>Mean effective colour of the fire's flame quads (0..1).</summary>
        public float ColorR;
        public float ColorG;
        public float ColorB;
        /// <summary>Colour warmth: 0 = neutral grey/white smoke, 1 = saturated orange-amber flame.</summary>
        public float Warmth;
        /// <summary>Fraction of visible non-halo quads that are dark/neutral smoke (0..1).</summary>
        public float SmokeShare;
        /// <summary>Temporal luminance flicker (coefficient of variation across settled captures, 0..1+).</summary>
        public float Flicker;
        /// <summary>Temporal height variation (coefficient of variation of spanY across settled captures, 0..1+).</summary>
        public float HeightFlicker;
        /// <summary>Height-to-width aspect ratio (spanY / horiz).</summary>
        public float Aspect;
        /// <summary>Flame quad count in the kept flame tier.</summary>
        public int FlameQuads;
        /// <summary>Smoke quad count across all visible non-halo draws of the fire.</summary>
        public int SmokeQuads;

        // Lane B136: what the fire's Classic draws put on screen (FireScreenProbe), median of the probes of a visit.
        /// <summary>True when the fields below were measured on screen.</summary>
        public bool HasScreen;
        /// <summary>Mean seen light over the fire's lit pixels (0..1, as a screenshot has it).</summary>
        public float ScreenMean;
        /// <summary>95th percentile of that light (0..1).</summary>
        public float ScreenPeak;
        /// <summary>Share of the fire's projected box it lights or darkens (0..1).</summary>
        public float ScreenCoverage;
        /// <summary>How much of what is behind the fire it hides (0..1).</summary>
        public float ScreenOpacity;
        /// <summary>Share of the covered pixels the fire darkens (its dark smoke).</summary>
        public float ScreenSmoke;
        /// <summary>Share of the lit pixels that are dim and grey (its pale smoke).</summary>
        public float ScreenGrey;
        /// <summary>Mean colour of the fire's light, largest channel 1.</summary>
        public float ScreenR, ScreenG, ScreenB;
        /// <summary>Flicker: variation of the light summed over the fire between probes (coefficient of variation).</summary>
        public float ScreenFlicker;
        /// <summary>Probes the medians come from.</summary>
        public int ScreenSamples;
    }

    /// <summary>Lane B122/B131/B161: measured Remastered fire dimensions and Classic look metrics derived from Classic draws.</summary>
    internal struct FireMeasuredSize
    {
        public float Radius;
        public float Height;
        public float OffsetY;
        public float RawHoriz;
        public float RawSpanY;
        public float RawMinY;
        /// <summary>Lane B161: measured horizontal X/Z footprint and offset from entryPos for wide fire walls/pits.</summary>
        public float RawSpanX;
        public float RawSpanZ;
        public float OffsetX;
        public float OffsetZ;
        public FireLookMetrics Look;
        public bool HasLook;
    }

    /// <summary>One catalogued field program inside a map (source identity only; size comes from Classic draws).</summary>
    internal readonly struct FireRule
    {
        public readonly string LevelKey;
        public readonly ushort ProgIndex;
        public readonly FireType Type;
        /// <summary>
        /// True for secondary co-located flame/spark layers sitting on the exact same fire as a primary rule:
        /// hides the duplicate classic flame card without spawning a second Remastered fire.
        /// </summary>
        public readonly bool HideOnly;
        /// <summary>Expected entry count in the map's field-program table (verified against mapout.vpa).</summary>
        public readonly int ExpectedCount;

        public FireRule(string levelKey, ushort progIndex, FireType type,
            bool hideOnly = false, int expectedCount = 0)
        {
            LevelKey = levelKey;
            ProgIndex = progIndex;
            Type = type;
            HideOnly = hideOnly;
            ExpectedCount = expectedCount;
        }

        /// <summary>
        /// Lane B224: a candle is one flame on one wick, so every active entry is its own fire. The stacked-entry merge
        /// (<see cref="FireCatalogue.StacksWith"/>) is for mirrored halves of one big fire (guad03's fireplace) and would
        /// chain the 2.4 u apart wicks of a candelabra into one flame (guad06: 18 wicks, 6 fires).
        /// </summary>
        public bool OneFirePerEntry => Type == FireType.Candle;
    }

    /// <summary>
    /// Whole-game catalogue of FFX field-program fires grouped into <see cref="FireType"/> archetypes.
    /// Built offline from the game's 491 mapout.vpa field-program tables (39 orange-fire maps covering every area).
    /// </summary>
    internal static class FireCatalogue
    {
        /// <summary>Neutral fallback look used only while a culled fire has 0 Classic samples yet.</summary>
        internal static readonly FireLookMetrics UnmeasuredFallbackLook = new FireLookMetrics
        {
            MeanLum = 0.30f,
            PeakLum = 0.65f,
            Opacity = 0.42f,
            ColorR = 1.00f,
            ColorG = 0.65f,
            ColorB = 0.20f,
            Warmth = 0.80f,
            SmokeShare = 0.00f,
            Flicker = 0.08f,
            HeightFlicker = 0.04f,
            Aspect = 1.40f,
            FlameQuads = 16,
            SmokeQuads = 0,
        };

        private static readonly FireRecipe[] Recipes =
        {
            default, // None
            // TempleBrazier: bold lapping tongues, moderate rising embers
            new FireRecipe(4.6f, 16.5f, -1.5f, 1.4f, 18.0f, 4.0f, 64.0f, 0.55f, 1.00f, 14, 1.00f),
            // Torch: crisp medium-tapered lively flame, smaller sparks
            new FireRecipe(2.8f, 10.5f, -1.0f, 1.0f, 14.0f, 3.0f, 42.0f, 0.65f, 0.85f, 10, 0.85f),
            // Candle: slim calm teardrop, zero rising sparks
            new FireRecipe(1.6f, 5.5f, -0.3f, 0.6f, 6.0f, 1.8f, 16.0f, 0.85f, 0.45f, 0, 0.00f),
            // Campfire: broad wood-bed flame, rich rising embers
            new FireRecipe(4.2f, 12.5f, -1.2f, 1.5f, 16.0f, 4.0f, 48.0f, 0.40f, 1.05f, 18, 1.05f),
            // WreckageFire: broad loose billowing tongues, sparse drifting sparks
            new FireRecipe(7.5f, 24.0f, -4.0f, 1.8f, 18.0f, 5.0f, 64.0f, 0.35f, 1.15f, 12, 0.85f),
            // HeroCampfire: handled by FireReplacement's CampfireKey path (same campfire style)
            new FireRecipe(4.2f, 12.5f, -1.2f, 1.5f, 16.0f, 4.0f, 48.0f, 0.40f, 1.05f, 18, 1.05f),
            // FireWall: broad multi-plume wall/pit of roaring flames (Kilika Cloister pit & burning doorways)
            new FireRecipe(24.0f, 48.0f, -6.0f, 6.0f, 42.0f, 14.0f, 140.0f, 0.36f, 1.12f, 18, 1.15f),
        };

        /// <summary>
        /// Lane B161: the tallest a <see cref="FireType.FireWall"/> (multi-plume wide fire) grows. Only catalogued
        /// FireWall rules build walls: a measured span alone never promotes a fire (review: the 48u span rule turned
        /// Bikanel/Home wreckage infernos and klyt03's big braziers into solid walls 2-8x brighter than the game's
        /// sparse flame tongues, which the single-plume rule had matched within ~10%).
        /// </summary>
        internal const float MaxWideFireHeight = 140.0f;
        internal const float MaxWidePlumeRadius = 15.0f;
        internal const int MaxWallPlumes = 16;

        /// <summary>
        /// All catalogued orange-fire field programs across Final Fantasy X (41 maps: 40 field maps + 1 battle stage).
        /// Deliberately excluded so they stay true to the game's art direction:
        /// - Non-orange magical flames (Macalania blue ice flames, Bevelle cyan flames, Kilika green/teal sconces
        ///   including <c>klyt05</c> p1/p2 and <c>klyt09</c> p2).
        /// - Static 1-frame lamp/lens glows (S.S. Liki/Winno, Zanarkand streetlights, Bevelle lamps).
        /// - Multi-emitter room-wide rings anchored at (0,0,0) (<c>bsyt05</c> p1/p2/p3 184u sanctuary sconce ring).
        /// - Cutscene infernos and scripted puzzle/glyph effects (<c>sins06</c> p0 292x501u arena inferno &amp; inactive p8,
        ///   <c>bika04</c> p13 inactive 0.08u origin spark, <c>klyt10</c> p28 0.01u glyph sparks).
        ///   Lane B161: <c>klyt10</c> p15/p16 (140u roaring cloister fire pit) and p12/p13/p14 (burning doorways) are now
        ///   catalogued as <see cref="FireType.FireWall"/> so they render as full-width multi-plume Remastered walls of fire.
        /// Sizes, vertical offsets, and visual strength/opacity/smoke/flicker are measured live from each fire's own
        /// Classic draws once per room visit.
        /// </summary>
        internal static readonly FireRule[] Rules =
        {
            // --- Kilika (road, courtyard, great hall, cloister, shrine, port) ---
            new FireRule("klyt01", 3, FireType.TempleBrazier, expectedCount: 10),
            new FireRule("klyt03", 0, FireType.TempleBrazier, expectedCount: 6),
            new FireRule("klyt03", 1, FireType.TempleBrazier, expectedCount: 6),
            new FireRule("klyt03", 2, FireType.TempleBrazier, expectedCount: 4),
            new FireRule("klyt05", 0, FireType.TempleBrazier, expectedCount: 8),
            new FireRule("klyt05", 5, FireType.TempleBrazier, expectedCount: 1),
            new FireRule("klyt05", 6, FireType.TempleBrazier, expectedCount: 1),
            new FireRule("klyt09", 1, FireType.TempleBrazier, expectedCount: 4),
            new FireRule("klyt09", 3, FireType.TempleBrazier, expectedCount: 2),
            new FireRule("klyt09", 0, FireType.TempleBrazier, hideOnly: true, expectedCount: 6), // co-located helper layer on klyt09 braziers
            new FireRule("klyt10", 12, FireType.FireWall, expectedCount: 3), // burning doorways & central wall
            new FireRule("klyt10", 13, FireType.FireWall, hideOnly: true, expectedCount: 2), // co-located burning doorway layer
            new FireRule("klyt10", 14, FireType.FireWall, hideOnly: true, expectedCount: 2), // co-located burning doorway layer
            new FireRule("klyt10", 15, FireType.FireWall, expectedCount: 1), // 140u roaring cloister fire pit (primary, 315 quads)
            new FireRule("klyt10", 16, FireType.FireWall, hideOnly: true, expectedCount: 1), // co-located cloister fire pit layer on fp18
            new FireRule("klyt10", 17, FireType.TempleBrazier, expectedCount: 6),
            new FireRule("klyt10", 18, FireType.TempleBrazier, expectedCount: 5),
            new FireRule("klyt11", 0, FireType.TempleBrazier, expectedCount: 4),
            new FireRule("ptkl01", 4, FireType.Torch, expectedCount: 15),
            new FireRule("ptkl10", 2, FireType.Torch, expectedCount: 11),

            // --- Besaid (village, huts, temple entrance, interior, cloister) ---
            new FireRule("bsvr00", 1, FireType.Torch, expectedCount: 8),
            new FireRule("bsvr01", 0, FireType.Torch, expectedCount: 1),
            new FireRule("bsvr01", 1, FireType.Torch, expectedCount: 1),
            new FireRule("bsvr01", 2, FireType.Torch, expectedCount: 1),
            new FireRule("bsvr01", 3, FireType.Torch, expectedCount: 1),
            new FireRule("bsvr01", 4, FireType.Torch, expectedCount: 1),
            new FireRule("bsvr01", 5, FireType.Torch, expectedCount: 1),
            new FireRule("bsvr01", 6, FireType.Torch, expectedCount: 1),
            new FireRule("bsvr01", 7, FireType.Torch, expectedCount: 1),
            new FireRule("bsvr01", 8, FireType.Campfire, expectedCount: 1),
            new FireRule("bsvr01", 9, FireType.Campfire, hideOnly: true, expectedCount: 1), // co-located bonfire helper
            new FireRule("bsvr03", 1, FireType.Candle, expectedCount: 3),
            new FireRule("bsvr06", 0, FireType.Candle, expectedCount: 1),
            new FireRule("bsyt00", 0, FireType.TempleBrazier, expectedCount: 2),
            new FireRule("bsyt00", 1, FireType.TempleBrazier, hideOnly: true, expectedCount: 2), // co-located spark helper
            new FireRule("bsyt03", 0, FireType.Candle, expectedCount: 5),
            new FireRule("bsyt04", 0, FireType.Candle, expectedCount: 5),
            new FireRule("bsyt05", 0, FireType.TempleBrazier, expectedCount: 2),
            // bsyt05 p1/p2/p3 (fp2/3/4 at (0,0,0)) draw a 184u multi-emitter ring of upper sanctuary wall sconces:
            // dropped from the catalogue so Classic keeps every background sconce lit instead of hiding them into one fire.

            // --- Luca (harbour docks & port torches) ---
            new FireRule("lchb00", 5, FireType.Torch, expectedCount: 2),
            new FireRule("lchb03", 4, FireType.Torch, expectedCount: 10),
            new FireRule("lchb06", 0, FireType.Torch, expectedCount: 18),
            new FireRule("lchb07", 0, FireType.Torch, expectedCount: 19),

            // --- Mushroom Rock Road ---
            new FireRule("kino02", 3, FireType.Torch, expectedCount: 3),

            // --- Guadosalam & Farplane ---
            new FireRule("guad00", 1, FireType.Torch, expectedCount: 6),
            new FireRule("guad02", 0, FireType.Torch, expectedCount: 2),
            new FireRule("guad03", 3, FireType.TempleBrazier, expectedCount: 2),
            // guad06's Great Hall: six three-wick candelabra (18 entries 2.4 u apart); the game draws a small flame on each wick
            new FireRule("guad06", 0, FireType.Candle, expectedCount: 18),
            new FireRule("guad07", 3, FireType.Torch, expectedCount: 2),
            new FireRule("guad07", 4, FireType.Torch, expectedCount: 2),
            new FireRule("guad07", 5, FireType.Torch, expectedCount: 4),

            // --- Baaj Temple ---
            new FireRule("bjyt04", 9, FireType.Campfire, expectedCount: 1),
            new FireRule("bjyt04", 10, FireType.Campfire, hideOnly: true, expectedCount: 1), // co-located campfire helper
            new FireRule("bjyt08", 2, FireType.TempleBrazier, expectedCount: 2),
            new FireRule("bjyt10", 28, FireType.TempleBrazier, expectedCount: 4),

            // --- Bevelle & Remiem Temple ---
            new FireRule("bvyt10", 3, FireType.TempleBrazier, expectedCount: 1),
            new FireRule("bvyt10", 4, FireType.TempleBrazier, hideOnly: true, expectedCount: 1), // co-located spark helper
            new FireRule("nagi06", 1, FireType.TempleBrazier, expectedCount: 4),

            // --- Zanarkand (opening campfire + ruins campfire) ---
            new FireRule("znkd06", 0, FireType.HeroCampfire, expectedCount: 1),
            new FireRule("zkrn00", 3, FireType.Campfire, expectedCount: 1),

            // --- Al Bhed Home & Bikanel (burning ruins + Home battle stage) ---
            new FireRule("azit00", 0, FireType.WreckageFire, expectedCount: 4),
            new FireRule("azit00", 1, FireType.WreckageFire, expectedCount: 5),
            new FireRule("azit02", 0, FireType.WreckageFire, expectedCount: 1),
            new FireRule("azit03", 3, FireType.WreckageFire, expectedCount: 14),
            new FireRule("azit03", 5, FireType.WreckageFire, expectedCount: 10),
            new FireRule("azit04", 1, FireType.WreckageFire, expectedCount: 2),
            new FireRule("azit04", 14, FireType.WreckageFire, expectedCount: 1),
            new FireRule("azit04", 15, FireType.WreckageFire, expectedCount: 1),
            new FireRule("azit06", 0, FireType.WreckageFire, expectedCount: 3),
            new FireRule("azit06", 2, FireType.WreckageFire, expectedCount: 1),
            new FireRule("azit07", 1, FireType.WreckageFire, expectedCount: 1),
            new FireRule("azit07", 2, FireType.WreckageFire, expectedCount: 2),
            new FireRule("bika04", 5, FireType.WreckageFire, expectedCount: 3),
            new FireRule("bika04", 9, FireType.WreckageFire, expectedCount: 2),
            new FireRule("bika04", 11, FireType.WreckageFire, expectedCount: 1),
            new FireRule("bika04", 12, FireType.WreckageFire, expectedCount: 1),
            new FireRule("azit03_a", 6, FireType.WreckageFire, expectedCount: 8),
            new FireRule("azit03_a", 7, FireType.WreckageFire, expectedCount: 1),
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

        /// <summary>Entries of one program closer than this (units) are halves of one fire, unless the rule says otherwise.</summary>
        internal const float StackRadius = 3.0f;

        /// <summary>
        /// Lane B224: whether <paramref name="e"/> is a stacked/mirrored half of the earlier entry <paramref name="prev"/>
        /// (same program, both active, within <see cref="StackRadius"/>), so the two share one Remastered fire. Never for
        /// a rule that keeps one fire per entry (<see cref="FireRule.OneFirePerEntry"/>). One rule for the runtime and the census.
        /// </summary>
        internal static bool StacksWith(in FpEntry prev, in FpEntry e, in FireRule rule)
            => !rule.OneFirePerEntry && prev.ProgIndex == e.ProgIndex && prev.IsActive && e.IsActive
               && (prev.Pos - e.Pos).sqrMagnitude < StackRadius * StackRadius;

        internal static bool HasRoom(string levelKey) => !string.IsNullOrEmpty(levelKey) && ByLevel.ContainsKey(levelKey);

        internal static bool TryMatch(string levelKey, ushort progIndex, out FireRule rule)
        {
            if (!string.IsNullOrEmpty(levelKey) && ByLevel.TryGetValue(levelKey, out var progs)
                && progs.TryGetValue(progIndex, out rule))
                return true;
            rule = default;
            return false;
        }

        /// <summary>
        /// Lane B136: <c>--fire-rule=b131</c> keeps B131's vertex-colour rule (with its faint-wisp smoke guess), for
        /// the census's "before" columns. Otherwise a fire measured on screen follows <see cref="ApplyScreenRule"/>.
        /// </summary>
        internal static bool UseB131Rule = string.Equals(GameSettings.Arg("fire-rule"), "b131", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Lane B131/B136: single shared strength rule across every fire in every room. A fire whose Classic draws
        /// were measured on screen (<see cref="FireLookMetrics.HasScreen"/>) follows <see cref="ApplyScreenRule"/>;
        /// one that was not yet (or a device without read-backs) follows the vertex-colour rule. <paramref name="style"/>
        /// gives silhouette and ember style only (never strength).
        /// </summary>
        internal static void ApplyStrengthRule(ref FireSource src, in FireLookMetrics look, in FireRecipe style)
            => ApplyStrengthRule(ref src, in look, in style, FireLook.MeasuredHue, UseB131Rule);

        internal static void ApplyStrengthRule(ref FireSource src, in FireLookMetrics look, in FireRecipe style,
            bool measuredHue, bool b131)
        {
            if (look.HasScreen && !b131) ApplyScreenRule(ref src, in look, in style, measuredHue);
            else ApplyVertexRule(ref src, in look, in style, faintWisp: b131);
        }

        /// <summary>
        /// Lane B131's rule, from the fire's mean vertex colour (before its texture and its stacked quads). Lane B136:
        /// the faint-wisp smoke guess (smoke for dim, thin, many-quad fires) is only kept for <c>--fire-rule=b131</c>;
        /// it gave fires smoke the game doesn't draw (bjyt08, nagi06).
        /// </summary>
        internal static void ApplyVertexRule(ref FireSource src, in FireLookMetrics look, in FireRecipe style, bool faintWisp)
        {
            float meanLum = Mathf.Clamp01(look.MeanLum);
            float peakLum = Mathf.Clamp01(look.PeakLum);
            float opacity = Mathf.Clamp01(look.Opacity);

            float strength = Mathf.Clamp(0.45f * meanLum + 0.35f * peakLum + 0.20f * opacity, 0.10f, 1.00f);
            float intensity = Mathf.Clamp(Mathf.Lerp(0.16f, 1.05f, strength), 0.16f, 1.05f);
            float alpha = Mathf.Clamp(Mathf.Lerp(0.20f, 1.00f, Mathf.Clamp01(0.65f * opacity + 0.35f * peakLum)), 0.20f, 1.00f);
            float tempScale = Mathf.Clamp(Mathf.Lerp(0.44f, 0.96f, Mathf.Clamp01((peakLum - 0.18f) / 0.78f)), 0.44f, 0.96f);

            float faintWispSmoke = 0f;
            if (faintWisp && peakLum < 0.52f && opacity < 0.45f && look.FlameQuads >= 16)
            {
                float dim = Mathf.Clamp01((0.52f - peakLum) / 0.22f);
                float thin = Mathf.Clamp01((0.45f - opacity) / 0.22f);
                faintWispSmoke = 0.35f * dim * thin;
            }
            float smokeShare = Mathf.Clamp(Mathf.Max(look.SmokeShare, faintWispSmoke), 0f, 0.65f);
            float flickerAmp = Mathf.Clamp(look.Flicker * 1.6f, 0.04f, 0.28f);
            Finish(ref src, in style, intensity, alpha, tempScale, smokeShare, flickerAmp, strength);
            src.TintAmount = 0f;
        }

        /// <summary>
        /// Lane B136: what the Remastered fire's flames add on screen per unit of gain (intensity × alpha), seen
        /// luminance over their lit pixels, fitted on the screen census (FireCensusSelfTest, fire-screen.tsv):
        /// seen = 1 - exp(-k·gain). <see cref="ApplyScreenRule"/> inverts it to give each fire the gain whose flames
        /// show the light the game's own draws showed.
        /// </summary>
        internal const float ScreenGainK = 0.86f;
        /// <summary>Lane B136/B161: the 95th-percentile UNorm light per unit of gain, fitted the same way.</summary>
        internal const float ScreenPeakGainK = 2.20f;

        /// <summary>
        /// Lane B136: the rule from what the game's fire shows on screen (<see cref="FireScreenProbe"/>): its light
        /// (mean and 95th percentile over its lit pixels), how much it hides, its dark or pale smoke, its flicker and
        /// its hue. The flame gain is the one whose Remastered light matches the game's (the inverse of the fitted
        /// response), the core is hotter where the game's peak is brighter, smoke only where the game's fire darkens
        /// or greys what is behind it, and the measured hue tints the flame when <paramref name="measuredHue"/> asks
        /// for it (orange otherwise).
        /// </summary>
        internal static void ApplyScreenRule(ref FireSource src, in FireLookMetrics look, in FireRecipe style, bool measuredHue)
        {
            float mean = Mathf.Clamp(look.ScreenMean, 0f, 0.98f);
            float peak = Mathf.Clamp(Mathf.Max(look.ScreenPeak, mean), 0f, 0.98f);
            float opacity = Mathf.Clamp01(look.ScreenOpacity);

            // the gain each statistic asks for (inverse of 1 - exp(-k·gain)); the mean and the peak have their say
            float gainMean = -Mathf.Log(1f - mean) / ScreenGainK;
            float gainPeak = -Mathf.Log(1f - peak) / ScreenPeakGainK;
            float gain = Mathf.Clamp(0.5f * gainMean + 0.5f * gainPeak, 0.04f, 2.4f);

            float alpha = Mathf.Clamp(Mathf.Lerp(0.45f, 1.00f, opacity), 0.45f, 1.00f);
            float intensity = Mathf.Clamp(gain / alpha, 0.05f, 2.6f);
            float tempScale = Mathf.Clamp(Mathf.Lerp(0.46f, 0.98f, Mathf.Clamp01((peak - 0.25f) / 0.65f)), 0.46f, 0.98f);

            // smoke where the game's fire darkens (dark smoke) or lays dim grey light (pale smoke) over what is behind it
            float smoky = Mathf.Max(look.ScreenSmoke, look.ScreenGrey);
            float smokeShare = smoky < SmokeShareFloor ? 0f : Mathf.Clamp(smoky, 0f, 0.65f);
            float flickerAmp = Mathf.Clamp(look.ScreenFlicker * 1.6f, 0.04f, 0.28f);
            float strength = Mathf.Clamp(0.5f * mean + 0.5f * peak, 0.10f, 1.00f);
            Finish(ref src, in style, intensity, alpha, tempScale, smokeShare, flickerAmp, strength);

            // hue: a fire far from the flame ramp's orange (Remiem's blue-violet) tints its flames when asked to
            src.TintR = look.ScreenR;
            src.TintG = look.ScreenG;
            src.TintB = look.ScreenB;
            float warmth = FireDetector.WarmthOf(look.ScreenR, look.ScreenG, look.ScreenB);
            src.TintAmount = measuredHue ? Mathf.Clamp01((0.60f - warmth) / 0.40f) : 0f;
        }

        /// <summary>Lane B136: less of the game's fire than this reads as smoke is no smoke (edge pixels, dim tips).</summary>
        internal const float SmokeShareFloor = 0.12f;

        private static void Finish(ref FireSource src, in FireRecipe style, float intensity, float alpha, float tempScale,
            float smokeShare, float flickerAmp, float strength)
        {
            float lightPower = Mathf.Clamp(Mathf.Lerp(0.14f, 0.78f, strength) * (1f - 0.45f * smokeShare), 0.08f, 0.80f);
            float emberActivity = Mathf.Clamp01(0.12f + 0.88f * strength) * (1f - 0.50f * smokeShare);
            int emberCount = style.MaxEmbers > 0
                ? Mathf.Clamp(Mathf.RoundToInt(style.MaxEmbers * emberActivity), 1, style.MaxEmbers)
                : 0;

            src.Intensity = intensity;
            src.Alpha = alpha;
            src.TempScale = tempScale;
            src.SmokeShare = smokeShare;
            src.FlickerAmp = flickerAmp;
            src.LightPower = lightPower;
            src.FlameTaper = style.FlameTaper;
            src.Turbulence = style.Turbulence;
            src.EmberScale = style.EmberScale;
            src.EmberCount = emberCount;
            src.HasLookStyle = true;
        }

        /// <summary>
        /// Builds the exact 1-for-1 <see cref="FireSource"/> for a live <see cref="FpEntry"/>.
        /// Uses the fire's Classic-draw measurement (<paramref name="measured"/>) when available, falling back to the
        /// archetype's unscaled bounds and <see cref="UnmeasuredFallbackLook"/> only while the fire (and its siblings)
        /// have not emitted any draws yet (e.g. culled behind the game camera at room entry).
        /// </summary>
        internal static FireSource BuildSource(in FpEntry entry, in FireRule rule, string id,
            in FireMeasuredSize measured = default, bool hasMeasured = false)
        {
            var recipe = RecipeOf(rule.Type);
            float radius;
            float height;
            float offsetY;
            float offsetX = 0f;
            float offsetZ = 0f;
            float spanX = 0f;
            float spanZ = 0f;
            int plumeCount = 1;
            if (hasMeasured)
            {
                float maxSpanXZ = Mathf.Max(measured.RawSpanX, measured.RawSpanZ);
                if (rule.Type == FireType.FireWall)
                {
                    float effSpanX = Mathf.Max(measured.RawSpanX, measured.RawHoriz * 0.55f);
                    float effSpanZ = Mathf.Max(measured.RawSpanZ, measured.RawHoriz * 0.55f);
                    float maxH = Mathf.Max(recipe.MaxHeight, MaxWideFireHeight);
                    height = Mathf.Clamp(Mathf.Max(measured.Height * 1.15f, measured.RawSpanY * 0.90f), recipe.MinHeight, maxH);
                    float rawOffsetY = measured.OffsetY;
                    if (height < measured.Height)
                        rawOffsetY += (measured.Height - height) * 0.5f;
                    float maxOff = Mathf.Max(height * 1.5f, 24.0f);
                    offsetY = Mathf.Clamp(rawOffsetY, -maxOff, maxOff);
                    float maxOffXZ = Mathf.Max(maxSpanXZ * 0.75f, 32.0f);
                    offsetX = Mathf.Clamp(measured.OffsetX, -maxOffXZ, maxOffXZ);
                    offsetZ = Mathf.Clamp(measured.OffsetZ, -maxOffXZ, maxOffXZ);

                    // Distribute overlapping plumes across the Classic footprint so a 140u pit or 200u inferno stays massive
                    // with crisp, individual leaping flame tongues rather than a single blurred column.
                    float plumeRad = Mathf.Clamp(Mathf.Min(Mathf.Max(effSpanX, effSpanZ) * 0.14f, height * 0.28f), 7.0f, MaxWidePlumeRadius);
                    int cols = Mathf.Clamp(Mathf.RoundToInt(effSpanX / Mathf.Max(plumeRad * 1.35f, 6f)), 3, 6);
                    int rows = Mathf.Clamp(Mathf.RoundToInt(effSpanZ / Mathf.Max(plumeRad * 1.45f, 6f)), 1, 3);
                    plumeCount = Mathf.Clamp(cols * rows, 4, MaxWallPlumes);
                    radius = plumeRad;
                    spanX = Mathf.Clamp(effSpanX, plumeRad * 2f, 280f);
                    spanZ = Mathf.Clamp(effSpanZ, plumeRad * 1.2f, 280f);
                }
                else
                {
                    radius = Mathf.Clamp(measured.Radius, recipe.MinRadius, recipe.MaxRadius);
                    height = Mathf.Clamp(measured.Height, recipe.MinHeight, recipe.MaxHeight);
                    float rawOffsetY = measured.OffsetY;
                    // When MaxHeight caps a giant fire (e.g. distant scale 2-6 wreckage flames), preserve the measured
                    // vertical midpoint rather than anchoring the capped flame at the bottom skirt of the uncapped plume.
                    if (height < measured.Height)
                        rawOffsetY += (measured.Height - height) * 0.5f;
                    float maxOff = Mathf.Max(height * 1.5f, 12.0f);
                    offsetY = Mathf.Clamp(rawOffsetY, -maxOff, maxOff);
                }
            }
            else
            {
                float sx = Mathf.Abs(entry.Scale.x);
                float sy = Mathf.Abs(entry.Scale.y);
                float sz = Mathf.Abs(entry.Scale.z);
                float sXZ = Mathf.Max(0.02f, (sx + sz) * 0.5f);
                float sY = Mathf.Max(0.02f, sy);
                radius = Mathf.Clamp(recipe.BaseRadius * sXZ, recipe.MinRadius, recipe.MaxRadius);
                height = Mathf.Clamp(recipe.BaseHeight * sY, recipe.MinHeight, recipe.MaxHeight);
                offsetY = recipe.BaseOffsetY * sY;
                if (rule.Type == FireType.FireWall)
                {
                    spanX = Mathf.Clamp(radius * 4.0f, 24f, 160f);
                    spanZ = Mathf.Clamp(radius * 2.0f, 12f, 80f);
                    radius = Mathf.Clamp(radius * 0.65f, 7.5f, MaxWidePlumeRadius);
                    plumeCount = 6;
                }
            }
            Vector3 basePos = new Vector3(entry.Pos.x + offsetX, entry.Pos.y + offsetY, entry.Pos.z + offsetZ);

            float lightRefRad = plumeCount > 1 ? Mathf.Max(radius, Mathf.Max(spanX, spanZ) * 0.35f) : radius;
            float lightRadius = FireDetector.LightRadiusFor(lightRefRad);
            float lightReach = FireDetector.LightReachFor(lightRefRad);
            var src = new FireSource
            {
                Base = basePos,
                Radius = radius,
                Height = height,
                LightRadius = lightRadius,
                LightReach = lightReach,
                Seed = FireDetector.HashId(id),
                SpanX = spanX,
                SpanZ = spanZ,
                PlumeCount = plumeCount,
            };
            if (hasMeasured && measured.HasLook)
                ApplyStrengthRule(ref src, in measured.Look, in recipe);
            else
                ApplyStrengthRule(ref src, in UnmeasuredFallbackLook, in recipe);
            return src;
        }

        /// <summary>Total distinct maps covered by the whole-game fire catalogue.</summary>
        internal static int RoomCount => ByLevel.Count;
    }
}
