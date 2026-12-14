// FFXU (lane B320, boss-bars / API 14): named bundled SDF font registry for Lua HUD elements.
using System;
using System.Collections.Generic;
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

        private static readonly Dictionary<string, FontAsset> ByResource = new Dictionary<string, FontAsset>(StringComparer.Ordinal);
        private static readonly Dictionary<string, StyleFontDefinition> Definitions = new Dictionary<string, StyleFontDefinition>(StringComparer.OrdinalIgnoreCase);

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
        }

        /// <summary>Clears cached SDF font assets (for EditMode tests or domain teardown).</summary>
        public static void ClearCache()
        {
            Definitions.Clear();
            foreach (var asset in ByResource.Values)
            {
                if (asset == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
                else UnityEngine.Object.DestroyImmediate(asset);
            }
            ByResource.Clear();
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
                var fallbacks = Ui.Instance?.CjkFallbacks;
                if (fallbacks != null && fallbacks.Count > 0) asset.fallbackFontAssetTable = fallbacks;
            }
            ByResource[resource] = asset;
            return asset;
        }
    }
}
