// FFXU (lane B273 ui-scale, lane B280 ui-scale-2): the Settings › Interface "Interface scale" rules: the base size,
// the range for the window, the step table.
#nullable enable
using System;
using System.Globalization;
using UnityEngine;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One place that turns the saved <see cref="UserSettings.UiScale"/> (1 = "100%") into a panel scale. The owner
    /// (2026-12-13): the old 100% was too big, so the new 100% draws at <see cref="Base"/> (0.8×) of it. The setting
    /// keeps reading 100%, and a settings file saved before (UiScale 1) gets the smaller size with no migration.
    /// <para>Lane B280 (the owner: "we don't need to go that high ... it needs to be able to go way smaller"): the
    /// range is real at both ends and depends on the window.</para>
    /// <list type="bullet">
    /// <item><b>Top</b> (<see cref="TopPercent(int, int)"/>): the largest setting the window can show. Every game-UI
    /// panel scales with the screen (<see cref="SafeArea.Reference"/>, Expand), so a panel scale gives the same logical
    /// layout area on every window of one shape: <see cref="FitPanel(int, int)"/> is the largest panel scale at which
    /// the window's layout area still holds <see cref="MinLayoutWidth"/>×<see cref="MinLayoutHeight"/> (1280×720 at
    /// panel scale 1.3, where the battle UI's party panel and CTB list nearly meet). That is 162% on every landscape
    /// window and 121% on a 9:16 one.</item>
    /// <item><b>Floor</b> (<see cref="FloorPercent(int, int)"/>): the smallest setting at which body text (the game
    /// UI's <see cref="BodyTextUnits"/>-unit text) is still <see cref="MinBodyPixels"/> physical pixels tall. A bigger
    /// window has more pixels per panel unit, so it goes smaller: 40% at 1280×720, 27% at 1920×1080, 20% at
    /// 3440×1440, 14% at 3840×2160.</item>
    /// <item><b>Stored</b> (<see cref="Clamp"/>): <see cref="Min"/>-<see cref="Max"/>. The file keeps a setting outside
    /// this window's range (the user's choice, for another window); it is drawn at the nearest end
    /// (<see cref="Shown(float, int, int)"/>). A setting above <see cref="Max"/> (B273 allowed 400%) loads as
    /// <see cref="Max"/>.</item>
    /// <item><b>Steps</b> (<see cref="Step(float, int, int, int)"/>): 1% below 20%, 2% to 50%, 5% to 100%, 10% above,
    /// each 4-10% of the size, and the window's own floor and top as the ends.</item>
    /// </list>
    /// </summary>
    public static class InterfaceScale
    {
        /// <summary>The panel scale of "100%": 0.8× of the size before lane B273.</summary>
        public const float Base = 0.8f;
        public const float Default = 1f;
        /// <summary>The largest panel scale at 16:9 (the old 130%: the shop, pause, battle and stop screens were checked
        /// there; above it the battle UI's party panel meets the CTB list).</summary>
        public const float MaxPanelScale = 1.3f;
        /// <summary>The layout area (panel units) every view needs: 1280×720 at <see cref="MaxPanelScale"/>.</summary>
        public const float MinLayoutWidth = 1280f / MaxPanelScale, MinLayoutHeight = 720f / MaxPanelScale;
        /// <summary>The game UI's body text in panel units (<c>.ui-game { font-size: 22px }</c> in ffxu.uss: menu rows,
        /// dialogue, the battle menu).</summary>
        public const float BodyTextUnits = 22f;
        /// <summary>The smallest body text the slider goes to, in physical pixels (lane B280 brief: about
        /// 7-8).</summary>
        public const float MinBodyPixels = 7f;
        /// <summary>The stored range: the smallest floor any window gets (an 8K window's is 7%) and the landscape
        /// top.</summary>
        public const float Min = 0.05f, Max = 1.62f;
        private const int MinPercent = 5, MaxPercent = 162;

        /// <summary>The window the no-size overloads use: the screen's, or a test's
        /// (<see cref="WindowForTest"/>).</summary>
        internal static int Width => _testWidth > 0 ? _testWidth : Screen.width;
        internal static int Height => _testHeight > 0 ? _testHeight : Screen.height;
        private static int _testWidth, _testHeight;

        /// <summary>EditMode tests: the window size the no-size overloads use (0×0: the screen's again).</summary>
        internal static Vector2Int WindowForTest
        {
            get => new Vector2Int(_testWidth, _testHeight);
            set { _testWidth = value.x; _testHeight = value.y; }
        }

        /// <summary>"0%" to "400%", made once so a label never allocates.</summary>
        private static readonly string[] PercentNames = MakeNames(400);

        /// <summary>A stored or parsed setting in range; NaN, infinity and non-positive values give 100%.</summary>
        public static float Clamp(float setting) =>
            float.IsNaN(setting) || float.IsInfinity(setting) || setting <= 0f ? Default : Mathf.Clamp(setting, Min, Max);

        /// <summary>Physical pixels per panel unit at panel scale 1 (ScaleWithScreenSize + Expand: the shorter side
        /// against the reference sets it).</summary>
        public static float PixelsPerUnit(int width, int height)
        {
            if (width <= 0 || height <= 0) return 1f;
            var reference = SafeArea.Reference(width, height);
            return Mathf.Min(width / (float)reference.x, height / (float)reference.y);
        }

        /// <summary>The largest panel scale that fits a <paramref name="width"/>×<paramref name="height"/> window (see the
        /// class notes): <see cref="MaxPanelScale"/> on every landscape window, less in a portrait one.</summary>
        public static float FitPanel(int width, int height)
        {
            if (width <= 0 || height <= 0) return MaxPanelScale;
            float k = PixelsPerUnit(width, height);
            return Mathf.Min(MaxPanelScale, Mathf.Min(width / k / MinLayoutWidth, height / k / MinLayoutHeight));
        }

        /// <summary>The largest panel scale that fits the current window.</summary>
        public static float FitPanel() => FitPanel(Width, Height);

        /// <summary>The largest setting the window shows, as a whole percent (162 landscape, 121 at
        /// 1080×1920).</summary>
        public static int TopPercent(int width, int height) =>
            Mathf.Clamp(Mathf.FloorToInt(FitPanel(width, height) / Base * 100f + 1e-3f), MinPercent, MaxPercent);

        /// <summary>The smallest setting the window shows, as a whole percent: body text at
        /// <see cref="MinBodyPixels"/>.</summary>
        public static int FloorPercent(int width, int height)
        {
            if (width <= 0 || height <= 0) return MinPercent;
            float setting = MinBodyPixels / (BodyTextUnits * Base * PixelsPerUnit(width, height));
            int percent = Mathf.CeilToInt(setting * 100f - 1e-3f);
            return Mathf.Clamp(percent, MinPercent, TopPercent(width, height));
        }

        /// <summary>The setting drawn in a window: the stored one, held to the window's floor and top.</summary>
        public static float Shown(float setting, int width, int height) =>
            Mathf.Clamp(Clamp(setting), FloorPercent(width, height) / 100f, TopPercent(width, height) / 100f);

        /// <summary>The setting drawn in the current window.</summary>
        public static float Shown(float setting) => Shown(setting, Width, Height);

        /// <summary>The panel scale for a setting in a window: <see cref="Base"/> × the setting the window
        /// shows.</summary>
        public static float Panel(float setting, int width, int height) => Base * Shown(setting, width, height);

        /// <summary>The panel scale for a setting in the current window.</summary>
        public static float Panel(float setting) => Panel(setting, Width, Height);

        /// <summary>The panel scale for the saved setting (what every game-UI panel uses).</summary>
        public static float Current => Panel(UserSettings.Current.UiScale);

        /// <summary>Body text's height in physical pixels for a setting in a window.</summary>
        public static float BodyPixels(float setting, int width, int height) =>
            BodyTextUnits * Panel(setting, width, height) * PixelsPerUnit(width, height);

        // ---- the step table (whole percents): 1% below 20, 2% to 50, 5% to 100, 10% above ----

        private static int Grid(int percent) => percent < 20 ? 1 : percent < 50 ? 2 : percent < 100 ? 5 : 10;

        /// <summary>The first grid stop above <paramref name="percent"/>.</summary>
        internal static int GridAbove(int percent) { int g = Grid(percent); return (percent / g + 1) * g; }

        /// <summary>The last grid stop below <paramref name="percent"/>.</summary>
        internal static int GridBelow(int percent) { int g = Grid(percent - 1); return (percent - 1) / g * g; }

        /// <summary>Left/Right, the pad or the wheel in a window: the next stop up or down from the setting drawn (from
        /// a value between stops, the next one past it), held at the window's floor and top.</summary>
        public static float Step(float setting, int direction, int width, int height)
        {
            int lo = FloorPercent(width, height), hi = TopPercent(width, height);
            int p = Mathf.Clamp(Mathf.RoundToInt(Shown(setting, width, height) * 100f), lo, hi);
            if (direction > 0) p = GridAbove(p);
            else if (direction < 0) p = GridBelow(p);
            return Mathf.Clamp(p, lo, hi) / 100f;
        }

        public static float Step(float setting, int direction) => Step(setting, direction, Width, Height);

        /// <summary>The stop nearest <paramref name="setting"/> in a window (by ratio, as the slider is
        /// logarithmic).</summary>
        public static float Snap(float setting, int width, int height)
        {
            int lo = FloorPercent(width, height), hi = TopPercent(width, height);
            float v = Mathf.Clamp(Clamp(setting) * 100f, lo, hi);
            // the stops around v: the last grid stop at or below it (or the floor), the next one (or the top)
            int down = Mathf.Max(lo, GridBelow(Mathf.FloorToInt(v + 1e-3f) + 1));
            if (down >= hi) return hi / 100f;
            int up = Mathf.Min(hi, GridAbove(down));
            return (v / down <= up / v ? down : up) / 100f;
        }

        public static float Snap(float setting) => Snap(setting, Width, Height);

        /// <summary>Slider position (0..1, log scale over the window's floor to top) of a setting.</summary>
        public static float ToPosition(float setting, int width, int height)
        {
            float lo = FloorPercent(width, height) / 100f, hi = TopPercent(width, height) / 100f;
            return hi <= lo ? 1f : Mathf.Clamp01(Mathf.Log(Shown(setting, width, height) / lo) / Mathf.Log(hi / lo));
        }

        public static float ToPosition(float setting) => ToPosition(setting, Width, Height);

        /// <summary>The setting at a slider position in a window (not snapped).</summary>
        public static float FromPosition(float position, int width, int height)
        {
            float lo = FloorPercent(width, height) / 100f, hi = TopPercent(width, height) / 100f;
            return float.IsNaN(position) ? Default : lo * Mathf.Pow(hi / lo, Mathf.Clamp01(position));
        }

        /// <summary>The slider at <paramref name="position"/> in a window, snapped to a stop.</summary>
        public static float SnapPosition(float position, int width, int height) =>
            Snap(FromPosition(position, width, height), width, height);

        public static float SnapPosition(float position) => SnapPosition(position, Width, Height);

        /// <summary>"100%": the whole percent of a setting (the strings are made once, so a label allocates
        /// nothing).</summary>
        public static string Percent(float setting)
        {
            int p = Mathf.RoundToInt(Clamp(setting) * 100f);
            return p >= 0 && p < PercentNames.Length ? PercentNames[p] : p.ToString(CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>Parses a self-test's or the command line's percent or factor ("150", "150%", "1.5"; a bare number
        /// above 4 is a percent), or <c>min</c>/<c>max</c> (the stored ends, drawn at the window's floor and
        /// top).</summary>
        public static float? Parse(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string s = value!.Trim();
            if (string.Equals(s, "min", StringComparison.OrdinalIgnoreCase)) return Min;
            if (string.Equals(s, "max", StringComparison.OrdinalIgnoreCase)) return Max;
            bool percent = s.EndsWith("%", StringComparison.Ordinal);
            if (percent) s = s.Substring(0, s.Length - 1).Trim();
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) || !(f > 0) || float.IsInfinity(f))
                return null;
            if (percent || f > 4f) f /= 100f;
            return Clamp(f);
        }

        private static string[] MakeNames(int last)
        {
            var names = new string[last + 1];
            for (int i = 0; i <= last; i++) names[i] = i.ToString(CultureInfo.InvariantCulture) + "%";
            return names;
        }
    }
}
