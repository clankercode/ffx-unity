// FFXU (lane B320, boss-bars / API 14): named bundled SDF font registry for Lua HUD elements.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using FFXU.Runtime.Allocation;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Resolves canonical font names (<c>cinzel</c>, <c>barlow</c>, <c>barlow-semibold</c>, <c>rubik</c>,
    /// <c>lato</c>, <c>lato-semibold</c>, <c>lato-bold</c>) to lazily created UI Toolkit SDF <see cref="FontAsset"/>s
    /// backed by bundled SIL OFL 1.1 fonts in <c>Resources/</c>, with CJK fallback support and automatic fallback to
    /// Lato when a name is unknown or missing.
    /// </summary>
    public static class ModFontRegistry
    {
        private static readonly (string Key, string Resource)[] KnownFonts =
        {
            ("cinzel", "Cinzel-Bold"),
            ("cinzel-bold", "Cinzel-Bold"),
            ("barlow", "BarlowSemiCondensed-Bold"),
            ("barlow-bold", "BarlowSemiCondensed-Bold"),
            ("barlow-semibold", "BarlowSemiCondensed-SemiBold"),
            ("rubik", "Rubik-SemiBold"),
            ("rubik-semibold", "Rubik-SemiBold"),
            ("lato", "Lato-Regular"),
            ("lato-regular", "Lato-Regular"),
            ("lato-semibold", "Lato-Semibold"),
            ("lato-bold", "Lato-Bold"),
            ("default", "Lato-Regular"),
        };

        public const int WatermarkSamplingPointSize = 64;
        // Lane B429: 24 px at 64 pt (0.375 em) so the SDF spread covers the 0.22 em watermark blur at every size; a
        // narrower spread cuts the shadow off and the letters read solid with soft edges.
        public const int WatermarkAtlasPadding = 24;

        private static readonly Dictionary<string, FontAsset> ByResource = new Dictionary<string, FontAsset>(StringComparer.Ordinal);
        private static readonly Dictionary<string, StyleFontDefinition> Definitions = new Dictionary<string, StyleFontDefinition>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, FontAsset> WatermarkByResource = new Dictionary<string, FontAsset>(StringComparer.Ordinal);
        private static readonly Dictionary<string, StyleFontDefinition> WatermarkDefinitions = new Dictionary<string, StyleFontDefinition>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Returns the canonical resource name for a requested font alias, or null when unknown.</summary>
        public static string ResourceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Lato-Regular";
            for (int i = 0; i < KnownFonts.Length; i++)
                if (string.Equals(KnownFonts[i].Key, name, StringComparison.OrdinalIgnoreCase))
                    return KnownFonts[i].Resource;
            return null;
        }

        /// <summary>True when <paramref name="name"/> is a supported bundled font alias.</summary>
        public static bool IsKnown(string name) => ResourceName(name) != null;

        /// <summary>Resolves <paramref name="name"/> to an SDF <see cref="StyleFontDefinition"/>; falls back to Lato.</summary>
        public static StyleFontDefinition Resolve(string name)
        {
            // Cache by canonical resource name so untrusted mod font strings cannot grow the dictionary unboundedly.
            string resource = ResourceName(name) ?? "Lato-Regular";
            if (Definitions.TryGetValue(resource, out var cached)) return cached;

            var asset = LoadAsset(resource);
            if (asset == null && resource != "Lato-Regular") asset = LoadAsset("Lato-Regular");
            var def = asset != null
                ? new StyleFontDefinition(FontDefinition.FromSDFFont(asset))
                : new StyleFontDefinition(StyleKeyword.Null);
            Definitions[resource] = def;
            return def;
        }

        /// <summary>Number of cached style font definitions (bounded to the known bundled fonts; for tests).</summary>
        internal static int CachedDefinitionCount => Definitions.Count;

        /// <summary>Number of cached soft-SDF watermark font assets (bounded to the known bundled fonts; for tests).</summary>
        internal static int CachedWatermarkCount => WatermarkByResource.Count;

        /// <summary>
        /// Resolves <paramref name="name"/> to a wide-padding dynamic SDF <see cref="StyleFontDefinition"/>
        /// (<c>64 pt, 24 px</c> padding = 0.375 em spread) so soft watermark shadows blur across the entire stroke
        /// without clipping against the normal 9/90 crisp atlas boundary.
        /// </summary>
        public static StyleFontDefinition ResolveWatermark(string name)
        {
            string resource = ResourceName(name) ?? "Lato-Regular";
            if (WatermarkDefinitions.TryGetValue(resource, out var cached)) return cached;

            var asset = LoadWatermarkAsset(resource);
            if (asset == null && resource != "Lato-Regular") asset = LoadWatermarkAsset("Lato-Regular");
            var def = asset != null
                ? new StyleFontDefinition(FontDefinition.FromSDFFont(asset))
                : Resolve(name);
            WatermarkDefinitions[resource] = def;
            return def;
        }

        /// <summary>Returns the underlying soft-SDF watermark <see cref="FontAsset"/> for <paramref name="name"/>, or null.</summary>
        public static FontAsset ResolveWatermarkAsset(string name)
        {
            string resource = ResourceName(string.IsNullOrEmpty(name) ? "default" : name) ?? "Lato-Regular";
            return LoadWatermarkAsset(resource) ?? (resource != "Lato-Regular" ? LoadWatermarkAsset("Lato-Regular") : null);
        }

        /// <summary>Returns the underlying SDF <see cref="FontAsset"/> for <paramref name="name"/> (or Lato fallback), or null.</summary>
        public static FontAsset ResolveAsset(string name)
        {
            string resource = ResourceName(string.IsNullOrEmpty(name) ? "default" : name) ?? "Lato-Regular";
            return LoadAsset(resource) ?? (resource != "Lato-Regular" ? LoadAsset("Lato-Regular") : null);
        }

        /// <summary>Attaches FFXU's CJK fallback fonts (once loaded by <see cref="Ui"/>) to every cached font asset.</summary>
        internal static void SyncFallbacks(List<FontAsset> fallbacks)
        {
            if (fallbacks == null || fallbacks.Count == 0) return;
            foreach (var asset in ByResource.Values)
            {
                if (asset != null) asset.fallbackFontAssetTable = fallbacks;
            }
            foreach (var asset in WatermarkByResource.Values)
            {
                if (asset != null) asset.fallbackFontAssetTable = fallbacks;
            }
        }

        /// <summary>Lane B521 (item 6): bumped by every <see cref="ClearCache"/>; a view's per-text warm flags are keyed to it.</summary>
        public static int WatermarkWarmGeneration { get; private set; }

        /// <summary>Clears cached SDF font assets (for EditMode tests or domain teardown).</summary>
        public static void ClearCache()
        {
            WatermarkWarmGeneration++;
            Definitions.Clear();
            WatermarkDefinitions.Clear();
            foreach (var asset in ByResource.Values)
            {
                if (asset == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
                else UnityEngine.Object.DestroyImmediate(asset);
            }
            ByResource.Clear();
            foreach (var asset in WatermarkByResource.Values)
            {
                if (asset == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
                else UnityEngine.Object.DestroyImmediate(asset);
            }
            WatermarkByResource.Clear();
            WatermarkWarm.Clear();
            WatermarkMissing.Clear();
            WatermarkCharactersAddedOnDraw = 0;
            WatermarkCharactersAddedByWarm = 0;
            WatermarkWarmSlices = 0;
            WatermarkAssetCreates = 0;
        }

        // ---- Lane B494: the watermark fonts' warm-up ---------------------------------------------------------------------
        //
        // A watermark (ffxu.draw.text with watermark = true) draws from a second asset of its font (64 pt, 24 px padding,
        // 1024x1024). Until B494 the first watermark drawn in a session made that asset and rasterised its glyphs on the
        // frame it was placed: B491's hitch line put 18-33 ms of main-thread work on FINAL FORM's first frame (settled
        // hold 4.4-5.1; the line read that frame's number four frames late, see BossBarsSelfTest).
        // The HUD view now warms each declared watermark text a few characters per frame, from the frame the mod declares
        // it; a draw that still finds a character missing adds it at once, as before (counted in
        // WatermarkCharactersAddedOnDraw, which the boss-bars self-test prints with its hitch line).

        private sealed class WatermarkWarmStat
        {
            internal int Added, Slices, Drawn;
            internal double Ms, MaxSliceMs;
            internal double AssetMs;
            internal long AssetBytes = AllocCounter.Unavailable;
        }

        private static readonly Dictionary<string, WatermarkWarmStat> WatermarkWarm = new Dictionary<string, WatermarkWarmStat>(StringComparer.Ordinal);

        /// <summary>
        /// Lane B494: characters watermark draws found missing and added on the frame they drew. Zero while the HUD
        /// view's warm-up has finished before every first draw.
        /// </summary>
        public static int WatermarkCharactersAddedOnDraw { get; private set; }

        /// <summary>Lane B494: characters the warm-up added to watermark font assets since the cache was last cleared.</summary>
        public static int WatermarkCharactersAddedByWarm { get; private set; }

        /// <summary>Lane B494: warm-up calls that added at least one character since the cache was last cleared.</summary>
        public static int WatermarkWarmSlices { get; private set; }

        /// <summary>Lane B494: watermark font assets made since the cache was last cleared.</summary>
        public static int WatermarkAssetCreates { get; private set; }

        /// <summary>Lane B494: how long the last watermark font asset took to make, in ms.</summary>
        public static double WatermarkAssetCreateMs { get; private set; }

        /// <summary>Lane B494: managed bytes allocated while the last watermark font asset was made (-1: not measurable).</summary>
        public static long WatermarkAssetCreateBytes { get; private set; } = AllocCounter.Unavailable;

        private static string WarmKey(string name) => ResourceName(string.IsNullOrEmpty(name) ? "default" : name) ?? "Lato-Regular";

        // Characters a watermark font asset was asked for and could not take (its file has no glyph for them; a
        // fallback font draws them). Remembered so that each is tried once: Font.HasCharacter is no guide here (it
        // answers yes for characters the asset then refuses).
        private static readonly Dictionary<string, HashSet<uint>> WatermarkMissing = new Dictionary<string, HashSet<uint>>(StringComparer.Ordinal);

        private static bool HasOrLacks(string key, FontAsset asset, char c)
        {
            return asset.characterLookupTable.ContainsKey(c)
                || (WatermarkMissing.TryGetValue(key, out var missing) && missing.Contains(c));
        }

        private static void NoteMissing(string key, char c)
        {
            if (!WatermarkMissing.TryGetValue(key, out var missing)) WatermarkMissing[key] = missing = new HashSet<uint>();
            missing.Add(c);
        }

        /// <summary>
        /// Lane B494: true when <paramref name="name"/>'s watermark font asset has a character for <paramref name="c"/>
        /// in its table already, or was shown unable to take it (or it is a control character): nothing to warm for it.
        /// </summary>
        public static bool WatermarkCharacterReady(string name, char c)
        {
            if (char.IsControl(c)) return true;
            var asset = ResolveWatermarkAsset(name);
            if (asset == null) return true;
            return HasOrLacks(WarmKey(name), asset, c);
        }

        /// <summary>
        /// Lane B494: true when every character of <paramref name="text"/> is in <paramref name="name"/>'s watermark font
        /// asset's character table, or the asset was shown unable to take it (see <see cref="WatermarkCharacterReady"/>):
        /// the asset is warm for this text, and no draw of it will add a glyph.
        /// </summary>
        public static bool WatermarkHasCharacters(string name, string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
                if (!WatermarkCharacterReady(name, text[i])) return false;
            return true;
        }

        /// <summary>
        /// Lane B494: adds <paramref name="c"/> to <paramref name="name"/>'s watermark font asset (making its glyph in
        /// the 1024x1024 atlas). False when the asset has it already, or when it could not take it (it is then
        /// remembered, and not asked for again while the cache lasts).
        /// </summary>
        public static bool AddWatermarkCharacter(string name, char c, bool onDraw = false)
        {
            if (char.IsControl(c)) return false;
            var asset = ResolveWatermarkAsset(name);
            if (asset == null || asset.atlasPopulationMode != AtlasPopulationMode.Dynamic) return false;
            string key = WarmKey(name);
            if (HasOrLacks(key, asset, c)) return false; // there already, or known not to come: nothing was added
            long t0 = Stopwatch.GetTimestamp();
            asset.TryAddCharacters(c.ToString());
            if (!asset.characterLookupTable.ContainsKey(c)) { NoteMissing(key, c); return false; }
            NoteWatermarkAdded(name, 1, t0, onDraw);
            return true;
        }

        /// <summary>
        /// Lane B494: adds to <paramref name="name"/>'s watermark font asset every character of <paramref name="text"/>
        /// it lacks and can take (at most <paramref name="maxCharacters"/> when that is above zero), and returns how
        /// many it added. The draw path calls it with <paramref name="onDraw"/> set when a watermark's font or text is
        /// new to its label, so a warm font costs one table lookup a character.
        /// </summary>
        public static int WarmWatermark(string name, string text, int maxCharacters = 0, bool onDraw = false)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var asset = ResolveWatermarkAsset(name);
            if (asset == null || asset.atlasPopulationMode != AtlasPopulationMode.Dynamic) return 0;
            string key = WarmKey(name);
            var table = asset.characterLookupTable;
            long t0 = Stopwatch.GetTimestamp();
            int added = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsControl(c) || HasOrLacks(key, asset, c)) continue;
                asset.TryAddCharacters(c.ToString());
                if (!table.ContainsKey(c)) { NoteMissing(key, c); continue; }
                added++;
                if (maxCharacters > 0 && added >= maxCharacters) break;
            }
            if (added > 0) NoteWatermarkAdded(name, added, t0, onDraw);
            return added;
        }

        private static void NoteWatermarkAdded(string name, int added, long t0, bool onDraw)
        {
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            string resource = ResourceName(string.IsNullOrEmpty(name) ? "default" : name) ?? "Lato-Regular";
            if (!WatermarkWarm.TryGetValue(resource, out var stat)) WatermarkWarm[resource] = stat = new WatermarkWarmStat();
            stat.Added += added;
            stat.Ms += ms;
            if (ms > stat.MaxSliceMs) stat.MaxSliceMs = ms;
            if (onDraw)
            {
                WatermarkCharactersAddedOnDraw += added;
                stat.Drawn += added;
                return;
            }
            stat.Slices++;
            WatermarkCharactersAddedByWarm += added;
            WatermarkWarmSlices++;
        }

        /// <summary>
        /// Lane B494: what the warm-up of <paramref name="name"/>'s font has cost since the cache was last cleared, as
        /// one log line (null when nothing was added): characters, slices, glyph time, the largest slice, the asset's
        /// making, and the characters draws had to add themselves. The HUD view logs it when a warm-up has gone quiet.
        /// </summary>
        public static string WatermarkWarmReport(string name)
        {
            string resource = ResourceName(string.IsNullOrEmpty(name) ? "default" : name) ?? "Lato-Regular";
            if (!WatermarkWarm.TryGetValue(resource, out var stat) || (stat.Added == 0 && stat.Drawn == 0)) return null;
            return string.Format(CultureInfo.InvariantCulture,
                "watermark font warmed: {0}: {1} characters in {2} slices ({3:F2} ms of glyphs, largest slice {4:F2} ms); the asset took {5:F2} ms and {6} B; draws added {7}",
                resource, stat.Added, stat.Slices, stat.Ms, stat.MaxSliceMs, stat.AssetMs, stat.AssetBytes, stat.Drawn);
        }

        /// <summary>
        /// Bytes the managed heap has been given so far in this player (-1: not measurable here), for FFXU.Modding to
        /// bracket what else a watermark's warm-up makes (its label).
        /// </summary>
        public static long ManagedBytesAllocated() => AllocCounter.TotalBytes();

        private static FontAsset LoadWatermarkAsset(string resource)
        {
            if (WatermarkByResource.TryGetValue(resource, out var existing)) return existing;
            var ttf = Resources.Load<Font>(resource);
            if (ttf == null)
            {
                WatermarkByResource[resource] = null;
                return null;
            }
            // Lane B494: the asset is made once; how long that took (and what it allocated) is logged with the warm-up
            long t0 = Stopwatch.GetTimestamp();
            long b0 = AllocCounter.Available ? AllocCounter.TotalBytes() : AllocCounter.Unavailable;
            var asset = FontAsset.CreateFontAsset(ttf, WatermarkSamplingPointSize, WatermarkAtlasPadding, GlyphRenderMode.SDFAA, 1024, 1024)
                ?? FontAsset.CreateFontAsset(ttf);
            if (asset != null)
            {
                // Disable dynamic GPOS pair-adjustment import: Unity 6.3 TextCore can tag dynamically added pairs
                // with IgnoreSpacingAdjustments (flag 256), randomly zeroing letterSpacing on arbitrary letter pairs.
                asset.getFontFeatures = false;
                var fallbacks = Ui.Instance?.CjkFallbacks;
                if (fallbacks != null && fallbacks.Count > 0) asset.fallbackFontAssetTable = fallbacks;
            }
            WatermarkByResource[resource] = asset;
            WatermarkAssetCreates++;
            WatermarkAssetCreateMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            WatermarkAssetCreateBytes = b0 >= 0 ? AllocCounter.Since(b0) : AllocCounter.Unavailable;
            if (!WatermarkWarm.TryGetValue(resource, out var stat)) WatermarkWarm[resource] = stat = new WatermarkWarmStat();
            stat.AssetMs = WatermarkAssetCreateMs;
            stat.AssetBytes = WatermarkAssetCreateBytes;
            return asset;
        }

        private static FontAsset LoadAsset(string resource)
        {
            if (ByResource.TryGetValue(resource, out var existing)) return existing;
            var ttf = Resources.Load<Font>(resource);
            if (ttf == null)
            {
                ByResource[resource] = null;
                return null;
            }
            // High-resolution dynamic SDF atlas (90 pt, 9 px padding, 1024x1024) preserves fine hairlines
            // such as Cinzel Bold's "A" crossbar and serifs across every UI scale (12.5 px to 54 px).
            var asset = FontAsset.CreateFontAsset(ttf, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024)
                ?? FontAsset.CreateFontAsset(ttf);
            if (asset != null)
            {
                // Disable dynamic GPOS pair-adjustment import so Unity 6.3 TextCore never drops letterSpacing on pairs.
                asset.getFontFeatures = false;
                var fallbacks = Ui.Instance?.CjkFallbacks;
                if (fallbacks != null && fallbacks.Count > 0) asset.fallbackFontAssetTable = fallbacks;
            }
            ByResource[resource] = asset;
            return asset;
        }
    }
}
