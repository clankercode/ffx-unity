// FFXU (lane B463b round 2, airship-map-design): what the airship screen's takes draw with, all made at run time:
// gradient sheets for the glass and metal panels, a soft-edged sheet for glows and halos, the UI fonts as dynamic SDF
// assets, and small style helpers. Nothing here is read from the game.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal static class UiArt
    {
        // ---- palette (1080p panel units; colours sRGB) ----

        internal static readonly Color Silver = new Color(0.87f, 0.91f, 0.97f, 1f);
        internal static readonly Color White = new Color(0.97f, 0.98f, 1f, 1f);
        internal static readonly Color Brass = Hex("#d9b46a");
        internal static readonly Color BrassLight = Hex("#f6dc9e");
        internal static readonly Color BrassDark = Hex("#86642c");
        internal static readonly Color Amber = Hex("#f3c787");
        internal static readonly Color Ink = Hex("#1b1408");
        internal static readonly Color Night = Hex("#060e1e");

        internal static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;
        internal static Color A(Color c, float a) => new Color(c.r, c.g, c.b, a);
        internal static Color Mix(Color a, Color b, float t) => Color.LerpUnclamped(a, b, t);

        // ---- fonts ----

        internal const string Lato = "Lato-Regular", LatoSemi = "Lato-Semibold", LatoBold = "Lato-Bold";
        internal const string Barlow = "BarlowSemiCondensed-SemiBold", BarlowBold = "BarlowSemiCondensed-Bold";
        internal const string Cinzel = "Cinzel-Bold";

        private static readonly Dictionary<string, FontAsset?> Fonts = new Dictionary<string, FontAsset?>(StringComparer.Ordinal);

        /// <summary>A UI typeface (a TTF in a Resources folder) as a dynamic SDF asset, made once.</summary>
        internal static FontAsset? Font(string resource)
        {
            if (Fonts.TryGetValue(resource, out var have)) return have;
            var ttf = Resources.Load<Font>(resource);
            FontAsset? asset = null;
            if (ttf != null)
            {
                asset = FontAsset.CreateFontAsset(ttf, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024) ?? FontAsset.CreateFontAsset(ttf);
                // Unity 6.3 TextCore can zero letter spacing on dynamically added kerning pairs: none are read
                if (asset != null) asset.getFontFeatures = false;
            }
            else Debug.LogWarning("ffx airship ui: font " + resource + " is missing");
            Fonts[resource] = asset;
            return asset;
        }

        internal static void SetFont(VisualElement e, string resource, float size, float spacingPx = 0f)
        {
            var asset = Font(resource);
            if (asset != null) e.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(asset));
            e.style.fontSize = size;
            // TextCore's letter spacing is in hundredths of the font size
            e.style.letterSpacing = size > 0f ? spacingPx * 100f / size : 0f;
        }

        /// <summary>A label with no margins or padding, never wrapping, never picked.</summary>
        internal static Label Text(string text, string font, float size, Color colour, float spacingPx = 0f)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.color = colour;
            SetFont(l, font, size, spacingPx);
            return l;
        }

        internal static void Shadow(VisualElement e, float blur, float alpha, float dy = 1f) =>
            e.style.textShadow = new TextShadow { offset = new Vector2(0f, dy), blurRadius = blur, color = A(Night, alpha) };

        // ---- textures ----

        private static readonly Dictionary<string, Texture2D> Made = new Dictionary<string, Texture2D>(StringComparer.Ordinal);

        private static Texture2D New(string name, int w, int h)
        {
            return new Texture2D(w, h, TextureFormat.RGBA32, false, false)
            {
                name = "FFXU airship ui " + name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
        }

        /// <summary>A gradient through <paramref name="stops"/> (evenly spaced), top to bottom or left to right.</summary>
        internal static Texture2D Gradient(bool vertical, params Color[] stops)
        {
            string key = (vertical ? "v" : "h") + string.Join(",", Array.ConvertAll(stops, c => ColorUtility.ToHtmlStringRGBA(c)));
            if (Made.TryGetValue(key, out var have) && have != null) return have;
            const int n = 128;
            var t = New("gradient", vertical ? 4 : n, vertical ? n : 4);
            var px = new Color[4 * n];
            for (int i = 0; i < n; i++)
            {
                // textures run bottom up: the first stop is the top row
                float u = vertical ? 1f - i / (n - 1f) : i / (n - 1f);
                Color c = Sample(stops, u);
                for (int k = 0; k < 4; k++) px[vertical ? i * 4 + k : k * n + i] = c;
            }
            t.SetPixels(px);
            t.Apply(false, true);
            Made[key] = t;
            return t;
        }

        private static Color Sample(Color[] stops, float u)
        {
            if (stops.Length == 1) return stops[0];
            float f = Mathf.Clamp01(u) * (stops.Length - 1);
            int i = Mathf.Min((int)f, stops.Length - 2);
            float s = f - i;
            // eased between stops, so a three-stop sheen has no hard crease
            s = s * s * (3f - 2f * s);
            return Color.Lerp(stops[i], stops[i + 1], s);
        }

        private const int SoftSize = 64;
        internal const int SoftSlice = 24;

        /// <summary>A white sheet whose edges fade out softly (9-sliced: glows, halos, shadows).</summary>
        internal static Texture2D Soft()
        {
            if (Made.TryGetValue("soft", out var have) && have != null) return have;
            var t = New("soft", SoftSize, SoftSize);
            var px = new Color32[SoftSize * SoftSize];
            const float inner = 26f, reach = 22f;
            for (int y = 0; y < SoftSize; y++)
            for (int x = 0; x < SoftSize; x++)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(x + 0.5f - SoftSize * 0.5f) - (SoftSize * 0.5f - inner));
                float dy = Mathf.Max(0f, Mathf.Abs(y + 0.5f - SoftSize * 0.5f) - (SoftSize * 0.5f - inner));
                float d = Mathf.Sqrt(dx * dx + dy * dy) / reach;
                float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(d));
                px[y * SoftSize + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * a * 255f));
            }
            t.SetPixels32(px);
            t.Apply(false, true);
            Made["soft"] = t;
            return t;
        }

        /// <summary>A white oval that fades from its middle to nothing at its edge, stretched over a box (not sliced): wide
        /// soft shades behind loose text, with no edge anywhere.</summary>
        internal static Texture2D Shade()
        {
            if (Made.TryGetValue("shade", out var have) && have != null) return have;
            const int w = 128, h = 64;
            var t = New("shade", w, h);
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float dx = (x + 0.5f) / w * 2f - 1f, dy = (y + 0.5f) / h * 2f - 1f;
                float r = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((r - 0.15f) / 0.85f));
                px[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
            t.SetPixels32(px);
            t.Apply(false, true);
            Made["shade"] = t;
            return t;
        }

        /// <summary>Fine horizontal brushing for the console's metal: a grey sheet of streaks, tiled.</summary>
        internal static Texture2D Brushed()
        {
            if (Made.TryGetValue("brushed", out var have) && have != null) return have;
            // tall, so a panel stretched over it keeps fine streaks (rows are the streaks, the width only smears them)
            const int w = 128, h = 512;
            var t = New("brushed", w, h);
            t.wrapMode = TextureWrapMode.Repeat;
            var px = new Color32[w * h];
            var rng = new System.Random(463);
            for (int y = 0; y < h; y++)
            {
                // each row its own streak level, smoothed along the row: brushed metal, not noise
                float row = (float)rng.NextDouble();
                float v = row;
                for (int x = 0; x < w; x++)
                {
                    v = Mathf.Lerp(v, (float)rng.NextDouble() * 0.35f + row * 0.65f, 0.06f);
                    byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(90f, 200f, v));
                    px[y * w + x] = new Color32(g, g, g, 255);
                }
            }
            t.SetPixels32(px);
            t.Apply(false, true);
            Made["brushed"] = t;
            return t;
        }

        internal static void Release()
        {
            foreach (var t in Made.Values) if (t != null) UnityEngine.Object.Destroy(t);
            Made.Clear();
        }

        // ---- elements ----

        internal static VisualElement Box(string? name = null)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            if (name != null) e.name = name;
            return e;
        }

        internal static void Fill(VisualElement e, float inset = 0f) => Place(e, inset, inset, inset, inset);

        /// <summary>Absolute, pinned by its four edges (negative values reach outside the parent).</summary>
        internal static void Place(VisualElement e, float left, float top, float right, float bottom)
        {
            e.style.position = Position.Absolute;
            e.style.left = left; e.style.top = top; e.style.right = right; e.style.bottom = bottom;
        }

        /// <summary>Absolute at a point, sized by its content (a row of children keeps their natural widths).</summary>
        internal static void AtPoint(VisualElement e, float left, float top)
        {
            e.style.position = Position.Absolute;
            e.style.left = left; e.style.top = top;
            e.style.width = StyleKeyword.Auto; e.style.height = StyleKeyword.Auto;
        }

        /// <summary>Absolute at a point with a size.</summary>
        internal static void At(VisualElement e, float left, float top, float width, float height)
        {
            e.style.position = Position.Absolute;
            e.style.left = left; e.style.top = top; e.style.width = width; e.style.height = height;
        }

        internal static void Border(VisualElement e, float width, Color c)
        {
            e.style.borderLeftWidth = width; e.style.borderRightWidth = width;
            e.style.borderTopWidth = width; e.style.borderBottomWidth = width;
            e.style.borderLeftColor = c; e.style.borderRightColor = c; e.style.borderTopColor = c; e.style.borderBottomColor = c;
        }

        internal static void Radius(VisualElement e, float r) => Radius(e, r, r, r, r);

        internal static void Radius(VisualElement e, float tl, float tr, float br, float bl)
        {
            e.style.borderTopLeftRadius = tl; e.style.borderTopRightRadius = tr;
            e.style.borderBottomRightRadius = br; e.style.borderBottomLeftRadius = bl;
        }

        internal static void Sheet(VisualElement e, Texture2D t)
        {
            e.style.backgroundImage = new StyleBackground(t);
            e.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
        }

        /// <summary>A soft glow or shadow reaching <paramref name="reach"/> outside its parent's box.</summary>
        internal static VisualElement Glow(Color tint, float reach)
        {
            var e = Box();
            Place(e, -reach, -reach, -reach, -reach);
            e.style.backgroundImage = new StyleBackground(Soft());
            e.style.unitySliceLeft = SoftSlice; e.style.unitySliceRight = SoftSlice;
            e.style.unitySliceTop = SoftSlice; e.style.unitySliceBottom = SoftSlice;
            e.style.unityBackgroundImageTintColor = tint;
            return e;
        }

        /// <summary>A square turned 45°: the readout's diamond.</summary>
        internal static VisualElement Diamond(float size, float border, Color edge, Color fill)
        {
            var d = Box();
            d.style.width = size; d.style.height = size;
            d.style.rotate = new Rotate(new Angle(45f, AngleUnit.Degree));
            Border(d, border, edge);
            d.style.backgroundColor = fill;
            return d;
        }

        // ---- Al Bhed ----

        // The Al Bhed letters for A..Z: the language is a letter-for-letter substitution of the English alphabet.
        private const string AlBhedOf = "YPLTAVKREZGMSHUBXNCDIJFQOW";

        /// <summary><paramref name="english"/> in Al Bhed letters, case kept, everything but A..Z kept as it is.</summary>
        internal static string AlBhed(string english)
        {
            var chars = english.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (c >= 'A' && c <= 'Z') chars[i] = AlBhedOf[c - 'A'];
                else if (c >= 'a' && c <= 'z') chars[i] = char.ToLowerInvariant(AlBhedOf[c - 'a']);
            }
            return new string(chars);
        }

        /// <summary>A chart grid reference for a board uv (0..1 each way): columns A..P west to east, rows 01..16 south
        /// to north, as the board is drawn.</summary>
        internal static string Grid(Vector2 uv)
        {
            int col = Mathf.Clamp((int)(uv.x * 16f), 0, 15), row = Mathf.Clamp((int)(uv.y * 16f), 0, 15) + 1;
            return (char)('A' + col) + "·" + row.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
