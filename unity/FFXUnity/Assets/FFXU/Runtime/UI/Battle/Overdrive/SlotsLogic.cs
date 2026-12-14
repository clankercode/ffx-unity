#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>Result of evaluating three Wakka Slots payline symbols (matches <c>ffx-battle/src/reel.rs::ms_reel_kind</c>).</summary>
    internal readonly struct SlotsOutcome
    {
        internal readonly byte Kind;
        internal readonly byte Hits;
        internal readonly bool TripleMatch;
        internal readonly string Label;
        internal readonly string Detail;

        internal SlotsOutcome(byte kind, byte hits, bool tripleMatch, string label, string detail)
        {
            Kind = kind;
            Hits = hits;
            TripleMatch = tripleMatch;
            Label = label;
            Detail = detail;
        }
    }

    /// <summary>
    /// Pure domain logic for Wakka's Slots Overdrive mini-games (Element Reels, Attack Reels, Status Reels, Aurochs
    /// Reels): symbol metadata, exact outcome evaluation, circular 16.16 fixed-point reel interpolation, payline
    /// lookup, shimmer pulse math, and localized VBF texture paths. Zero scene dependencies and zero hot-path
    /// allocations.
    /// </summary>
    internal static class SlotsLogic
    {
        // Symbol IDs (verified against command.bin & magic_0565..0698 glyph tables: 2 is Water, 3 is Lightning).
        internal const byte SymbolFire = 0;
        internal const byte SymbolIce = 1;
        internal const byte SymbolWater = 2;
        internal const byte SymbolLightning = 3;
        internal const byte SymbolMiss = 4;
        internal const byte SymbolHit1 = 5;
        internal const byte SymbolHit2 = 6;
        internal const byte SymbolSkull = 7;
        internal const byte SymbolHourglass = 8;
        internal const byte SymbolDown = 9;
        internal const byte SymbolAurochs = 10;
        internal const byte SymbolCount = 11;
        internal const byte SymbolEmpty = 0xff;

        // Reel kind IDs (SlotsReelKind).
        internal const byte ReelElement = 0;
        internal const byte ReelAttack = 1;
        internal const byte ReelStatus = 2;
        internal const byte ReelAurochs = 3;

        // Per-reel motion state IDs (SlotsReelData.ReelState).
        internal const byte ReelStopped = 0;
        internal const byte ReelAccel = 1;
        internal const byte ReelSpinning = 2;
        internal const byte ReelAligning = 3;
        internal const byte ReelBouncing = 4;

        internal const int DefaultMaxVel = 0x3000;
        internal const float FpScale = 65536f;
        internal const int SheetCount = 3;
        internal const int FallbackMagicId = 697;

        private static readonly string[] SymbolNames = new string[]
        {
            "Fire",
            "Ice",
            "Water",
            "Lightning",
            "Miss",
            "1 Hit",
            "2 Hit",
            "Skull",
            "Hourglass",
            "Down",
            "Aurochs",
        };

        private static readonly string[] SymbolTags = new string[]
        {
            "FIRE",
            "ICE",
            "WATER",
            "BOLT",
            "MISS",
            "1 HIT",
            "2 HIT",
            "SKULL",
            "PETRIFY",
            "DOWN",
            "AUROCHS",
        };

        private static readonly Color32[] SymbolColors = new Color32[]
        {
            new Color32(0xf0, 0x54, 0x38, 0xff), // 0: Fire (#f05438)
            new Color32(0x72, 0xd8, 0xf8, 0xff), // 1: Ice (#72d8f8)
            new Color32(0x2c, 0x8c, 0xf0, 0xff), // 2: Water (#2c8cf0)
            new Color32(0xf8, 0xd4, 0x42, 0xff), // 3: Lightning (#f8d442)
            new Color32(0x8a, 0x92, 0x9e, 0xff), // 4: Miss (#8a929e)
            new Color32(0x48, 0xd4, 0xa8, 0xff), // 5: 1 Hit (#48d4a8)
            new Color32(0xf2, 0x9e, 0x4c, 0xff), // 6: 2 Hit (#f29e4c)
            new Color32(0xb8, 0x6e, 0xf0, 0xff), // 7: Skull (#b86ef0)
            new Color32(0x68, 0xc8, 0x52, 0xff), // 8: Hourglass (#68c852)
            new Color32(0x4e, 0xb0, 0xf5, 0xff), // 9: Down (#4eb0f5)
            new Color32(0xff, 0xd8, 0x5e, 0xff), // 10: Aurochs (#ffd85e)
        };

        private static readonly Color32 FallbackColor = new Color32(0x40, 0x50, 0x58, 0xff);

        private static readonly string[] ReelTitles = new string[]
        {
            "Element Reels",
            "Attack Reels",
            "Status Reels",
            "Aurochs Reels",
        };

        private static readonly string[] ElementTripleLabels = new string[]
        {
            "Fire Fury!",
            "Ice Fury!",
            "Water Fury!",
            "Thunder Fury!",
        };

        private static readonly string[] ElementPairLabels = new string[]
        {
            "Fire (2×)",
            "Ice (2×)",
            "Water (2×)",
            "Thunder (2×)",
        };

        private static readonly string[] StatusTripleLabels = new string[]
        {
            "Bio / Sleep / Silence / Dark!",
            "Petrify!",
            "Full Break!",
        };

        private static readonly string[] StatusPairLabels = new string[]
        {
            "Status Afflict (2×)",
            "Petrify (2×)",
            "Stat Breaks (2×)",
        };

        private static readonly string[] HitLabels = new string[]
        {
            "0 Hits",
            "1 Hit",
            "2 Hits",
            "3 Hits",
            "4 Hits",
            "5 Hits",
            "6 Hits",
            "7 Hits",
            "8 Hits",
            "9 Hits",
            "10 Hits",
            "11 Hits",
            "12 Hits",
        };

        private static readonly string[] SheetFiles = new string[]
        {
            "15072_19_0_0_128_64.dds.phyre",
            "15104_19_0_0_128_64.dds.phyre",
            "15136_19_0_0_128_64.dds.phyre",
        };

        /// <summary>Human-readable name for symbol id <c>0..10</c>, or empty for <see cref="SymbolEmpty"/>/unknown.</summary>
        internal static string SymbolName(byte symbol) =>
            symbol < SymbolNames.Length ? SymbolNames[symbol] : "";

        /// <summary>Compact uppercase tag for procedural fallback tiles inside the drums.</summary>
        internal static string SymbolShortTag(byte symbol) =>
            symbol < SymbolTags.Length ? SymbolTags[symbol] : "";

        /// <summary>Accent colour for symbol id <c>0..10</c>.</summary>
        internal static Color32 SymbolColor(byte symbol) =>
            symbol < SymbolColors.Length ? SymbolColors[symbol] : FallbackColor;

        /// <summary>Display title for Wakka's Slots variant (<c>0..3</c>).</summary>
        internal static string ReelTitle(byte reelKind) =>
            reelKind < ReelTitles.Length ? ReelTitles[reelKind] : "Slots";

        /// <summary>
        /// Evaluates the three stopped payline symbols using FFX's exact <c>MsGetReelResultKind_007b1710</c>
        /// (<c>ffx-battle/src/reel.rs::ms_reel_kind</c>) priority order.
        /// </summary>
        internal static SlotsOutcome EvaluateOutcome(byte s0, byte s1, byte s2)
        {
            if (s0 == SymbolEmpty || s1 == SymbolEmpty || s2 == SymbolEmpty)
                return new SlotsOutcome(0, 0, false, "", "");

            if (CountOf(s0, s1, s2, SymbolAurochs) >= 3)
                return new SlotsOutcome(15, 1, true, "Aurochs Reels!", "Massive non-elemental strike");

            for (byte k = 0; k < 4; k++)
            {
                if (CountOf(s0, s1, s2, k) >= 3)
                    return new SlotsOutcome((byte)(2 + 2 * k), 1, true, ElementTripleLabels[k], "All foes");
            }
            for (byte k = 0; k < 4; k++)
            {
                if (CountOf(s0, s1, s2, k) >= 2)
                    return new SlotsOutcome((byte)(1 + 2 * k), 1, false, ElementPairLabels[k], "");
            }

            for (byte j = 0; j < 3; j++)
            {
                byte sym = (byte)(SymbolSkull + j);
                if (CountOf(s0, s1, s2, sym) >= 3)
                    return new SlotsOutcome((byte)(10 + 2 * j), 1, true, StatusTripleLabels[j], "All foes");
            }
            for (byte j = 0; j < 3; j++)
            {
                byte sym = (byte)(SymbolSkull + j);
                if (CountOf(s0, s1, s2, sym) >= 2)
                    return new SlotsOutcome((byte)(9 + 2 * j), 1, false, StatusPairLabels[j], "");
            }

            int fives = CountOf(s0, s1, s2, SymbolHit1);
            int sixes = CountOf(s0, s1, s2, SymbolHit2);
            if (sixes >= 3)
                return new SlotsOutcome(17, 12, true, "12 Hits!", "Triple 2-Hit combo");
            if (fives >= 3)
                return new SlotsOutcome(17, 6, true, "6 Hits!", "Triple 1-Hit combo");
            if (fives == 0 && sixes == 0)
                return new SlotsOutcome(16, 1, false, "Miss", "Single weak strike");

            int hits = fives + 2 * sixes;
            string label = (uint)hits < (uint)HitLabels.Length ? HitLabels[hits] : hits + " Hits";
            return new SlotsOutcome(17, (byte)hits, false, label, "");
        }

        private static int CountOf(byte s0, byte s1, byte s2, byte target) =>
            (s0 == target ? 1 : 0) + (s1 == target ? 1 : 0) + (s2 == target ? 1 : 0);

        /// <summary>Wraps a 16.16 fixed-point reel position into <c>[0, stripLen * 65536)</c>.</summary>
        internal static float WrapPos(float posFp, int stripLen)
        {
            if (stripLen <= 0 || float.IsNaN(posFp) || float.IsInfinity(posFp)) return 0f;
            float period = stripLen * FpScale;
            float wrapped = posFp % period;
            if (wrapped < 0f) wrapped += period;
            if (wrapped >= period) wrapped = 0f;
            return wrapped;
        }

        /// <summary>
        /// Smoothly interpolates a circular 16.16 fixed-point reel position between two game updates along the
        /// shortest wrap-around arc, snapping immediately if settled or on an unexpected large reset jump.
        /// </summary>
        internal static float InterpolatePos(int earlier, int later, int stripLen, int maxVel, byte reelState, float alpha)
        {
            if (stripLen <= 0) return 0f;
            float period = stripLen * FpScale;
            if (reelState == ReelStopped || alpha >= 1f) return WrapPos(later, stripLen);

            float t = Mathf.Clamp01(alpha);
            float e = WrapPos(earlier, stripLen);
            float l = WrapPos(later, stripLen);
            float delta = l - e;
            float half = period * 0.5f;
            if (delta > half) delta -= period;
            else if (delta < -half) delta += period;

            long absMax = Math.Abs((long)maxVel);
            long clampMax = absMax > DefaultMaxVel ? absMax : DefaultMaxVel;
            float jumpCap = clampMax * 3.5f;
            if (Math.Abs(delta) > jumpCap) return l;

            return WrapPos(e + delta * t, stripLen);
        }

        /// <summary>
        /// Returns the symbol sitting on the center payline (<c>(floor(posFp / 65536) + 1) mod stripLen</c>),
        /// matching FFX's <c>reel_draw</c> / <c>reel_next_glyphs</c>.
        /// </summary>
        internal static byte PaylineSymbol(byte[] strip, int stripLen, float posFp)
        {
            if (strip == null || stripLen <= 0 || stripLen > strip.Length) return SymbolEmpty;
            if (float.IsNaN(posFp) || float.IsInfinity(posFp)) return SymbolEmpty;
            int top = ((int)Math.Floor(posFp / 65536.0) % stripLen + stripLen) % stripLen;
            int center = (top + 1) % stripLen;
            return strip[center];
        }

        /// <summary>
        /// Normalized Aurochs emblem shimmer pulse (<c>0..1</c>) derived from FFX's <c>reel_draw</c> GS colour formula
        /// <c>(0x2d0 - 0x70 * |shimmer|) / 3</c> (<c>0x80</c> at <c>|shimmer| == 3</c> up to <c>0xf0</c> at <c>0</c>).
        /// </summary>
        internal static float ShimmerPulse(sbyte shimmer)
        {
            int a = Math.Min(3, Math.Abs((int)shimmer));
            int colour = (0x2d0 - 0x70 * a) / 3;
            return (colour - 0x80) / (float)(0xf0 - 0x80);
        }

        /// <summary>
        /// VBF path to one of the three <c>256×128</c> HD reel symbol sheets (<paramref name="sheetIndex"/> <c>0..2</c>)
        /// for <paramref name="magicId"/>, falling back to <c>magic_0697</c> for unknown ids.
        /// </summary>
        internal static string TexturePath(int magicId, int sheetIndex) => TexturePath(magicId, sheetIndex, 1);

        /// <summary>
        /// Language-aware VBF path to one of the three <c>256×128</c> HD reel symbol sheets (<paramref name="sheetIndex"/>
        /// <c>0..2</c>) for <paramref name="magicId"/> and <paramref name="language"/> (<c>World.Language</c>).
        /// Uses <c>tex_cn/</c> for <c>magic_0697</c>/<c>magic_0698</c> in Chinese, matching
        /// <c>graphicDrawUIElementAfterSet</c> (<c>0x00906420</c>).
        /// </summary>
        internal static string TexturePath(int magicId, int sheetIndex, int language)
        {
            int idx = sheetIndex >= 0 && sheetIndex < SheetFiles.Length ? sheetIndex : 0;
            string file = SheetFiles[idx];
            switch (magicId)
            {
                case 565:
                case 644:
                    return $"ffx_data/gamedata/ps3data/magic/magic_{magicId:D4}/tex1/d3d11/{file}";
                case 691:
                case 692:
                case 693:
                case 694:
                case 695:
                case 696:
                    return $"ffx_data/gamedata/ps3data/magic/magic_{magicId:D4}/tex/d3d11/{file}";
                case 697:
                case 698:
                {
                    string texDir = LocalizedAssets.UseChineseMagicTextures(magicId, language) ? "tex_cn" : "tex";
                    return $"ffx_data/gamedata/ps3data/magic/magic_{magicId:D4}/{texDir}/d3d11/{file}";
                }
                default:
                {
                    string texDir = LocalizedAssets.UseChineseMagicTextures(FallbackMagicId, language) ? "tex_cn" : "tex";
                    return $"ffx_data/gamedata/ps3data/magic/magic_0697/{texDir}/d3d11/{file}";
                }
            }
        }
    }
}
