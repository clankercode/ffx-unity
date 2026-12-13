// FFXU (lane B273, ui-scale): the Settings › Interface "Interface scale" rules: the base size, the range, the slider.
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
    /// The setting runs 30%-400% on a semi-logarithmic slider (100% near the middle).
    /// <para>Fit (review of lane B273): every game-UI panel scales with the screen (<see cref="SafeArea.Reference"/>,
    /// Expand), so a panel scale gives the same logical layout area on every window of one shape, whatever its pixel
    /// size: 1280×720 and 3840×2160 lay out alike, a 21:9 window is as tall as 16:9 and wider, a 4:3 one as wide and
    /// taller, a portrait one narrower. <see cref="FitPanel(int, int)"/> is the largest panel scale at which the window's
    /// layout area still holds <see cref="MinLayoutWidth"/>×<see cref="MinLayoutHeight"/> (the area every view was
    /// checked in: 1280×720 at panel scale 1.3, where the battle UI's party panel and CTB list nearly meet); a larger
    /// setting is drawn at that size and the row says so ("400% (fits at 162%)").</para>
    /// </summary>
    public static class InterfaceScale
    {
        /// <summary>The panel scale of "100%": 0.8× of the size before lane B273.</summary>
        public const float Base = 0.8f;
        public const float Default = 1f, Min = 0.3f, Max = 4f;
        /// <summary>The largest panel scale at 16:9 (the old 130%: the shop, pause, battle and stop screens were checked
        /// there; above it the battle UI's party panel meets the CTB list).</summary>
        public const float MaxPanelScale = 1.3f;
        /// <summary>The layout area (panel units) every view needs: 1280×720 at <see cref="MaxPanelScale"/>.</summary>
        public const float MinLayoutWidth = 1280f / MaxPanelScale, MinLayoutHeight = 720f / MaxPanelScale;

        /// <summary>The slider's stops: 5% steps below 100%, 10% to 200%, 25% to 400%.</summary>
        public static readonly float[] Stops = MakeStops();
        private static readonly string[] StopNames = MakeNames();

        /// <summary>A stored or parsed setting in range; NaN, infinity and non-positive values give 100%.</summary>
        public static float Clamp(float setting) =>
            float.IsNaN(setting) || float.IsInfinity(setting) || setting <= 0f ? Default : Mathf.Clamp(setting, Min, Max);

        /// <summary>The largest panel scale that fits a <paramref name="width"/>×<paramref name="height"/> window (see the
        /// class notes): <see cref="MaxPanelScale"/> at 16:9, 21:9 and 4:3, less in a portrait window.</summary>
        public static float FitPanel(int width, int height)
        {
            if (width <= 0 || height <= 0) return MaxPanelScale;
            var reference = SafeArea.Reference(width, height);
            // ScaleWithScreenSize + Expand: the reference area grows along the window's longer side, never shrinks
            float k = Mathf.Min(width / (float)reference.x, height / (float)reference.y);
            return Mathf.Min(width / k / MinLayoutWidth, height / k / MinLayoutHeight);
        }

        /// <summary>The largest panel scale that fits the current window.</summary>
        public static float FitPanel() => FitPanel(Screen.width, Screen.height);

        /// <summary>The panel scale for a setting in a window: <see cref="Base"/> × the setting, at most what fits.</summary>
        public static float Panel(float setting, int width, int height) => Mathf.Min(Base * Clamp(setting), FitPanel(width, height));

        /// <summary>The panel scale for a setting in the current window.</summary>
        public static float Panel(float setting) => Panel(setting, Screen.width, Screen.height);

        /// <summary>The panel scale for the saved setting (what every game-UI panel uses).</summary>
        public static float Current => Panel(UserSettings.Current.UiScale);

        /// <summary>True when the setting is larger than what fits the window.</summary>
        public static bool Capped(float setting, int width, int height) => Base * Clamp(setting) > FitPanel(width, height) + 1e-4f;

        /// <summary>True when the setting is larger than what fits the current window.</summary>
        public static bool Capped(float setting) => Capped(setting, Screen.width, Screen.height);

        /// <summary>The largest setting drawn as asked in a window (162% at 16:9), as a whole percent.</summary>
        public static int LargestShownPercent(int width, int height) => Mathf.FloorToInt(FitPanel(width, height) / Base * 100f + 1e-3f);

        /// <summary>Slider position (0..1, log scale over 30%-400%) of a setting.</summary>
        public static float ToPosition(float setting) =>
            Mathf.Clamp01(Mathf.Log(Clamp(setting) / Min) / Mathf.Log(Max / Min));

        /// <summary>The setting at a slider position (not snapped).</summary>
        public static float FromPosition(float position) =>
            float.IsNaN(position) ? Default : Min * Mathf.Pow(Max / Min, Mathf.Clamp01(position));

        /// <summary>The stop nearest <paramref name="setting"/> (by ratio, as the slider is logarithmic).</summary>
        public static int NearestStop(float setting)
        {
            float v = Mathf.Log(Clamp(setting));
            int best = 0;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < Stops.Length; i++)
            {
                float diff = Mathf.Abs(Mathf.Log(Stops[i]) - v);
                if (diff < bestDiff) { best = i; bestDiff = diff; }
            }
            return best;
        }

        /// <summary>A setting snapped to the nearest stop.</summary>
        public static float Snap(float setting) => Stops[NearestStop(setting)];

        /// <summary>The slider at <paramref name="position"/>, snapped to a stop.</summary>
        public static float SnapPosition(float position) => Snap(FromPosition(position));

        /// <summary>Left/Right, the pad or the wheel: the next stop up or down (from a value between stops, the next one
        /// past it), held at the ends.</summary>
        public static float Step(float setting, int direction)
        {
            float v = Clamp(setting);
            if (direction > 0)
            {
                for (int i = 0; i < Stops.Length; i++) if (Stops[i] > v + 1e-4f) return Stops[i];
                return Stops[Stops.Length - 1];
            }
            if (direction < 0)
            {
                for (int i = Stops.Length - 1; i >= 0; i--) if (Stops[i] < v - 1e-4f) return Stops[i];
                return Stops[0];
            }
            return Snap(v);
        }

        /// <summary>"100%" (a stop's text is made once, so stepping allocates nothing).</summary>
        public static string Percent(float setting)
        {
            int i = NearestStop(setting);
            return Mathf.Abs(Stops[i] - Clamp(setting)) < 1e-3f ? StopNames[i]
                : Mathf.RoundToInt(Clamp(setting) * 100).ToString(CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>Parses a self-test's or the command line's percent or factor ("150", "150%", "1.5").</summary>
        public static float? Parse(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string s = value!.Trim();
            bool percent = s.EndsWith("%", StringComparison.Ordinal);
            if (percent) s = s.Substring(0, s.Length - 1).Trim();
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) || !(f > 0) || float.IsInfinity(f))
                return null;
            if (percent || f > Max) f /= 100f;
            return Clamp(f);
        }

        private static float[] MakeStops()
        {
            var list = new System.Collections.Generic.List<float>();
            for (int p = 30; p < 100; p += 5) list.Add(p / 100f);
            for (int p = 100; p < 200; p += 10) list.Add(p / 100f);
            for (int p = 200; p <= 400; p += 25) list.Add(p / 100f);
            return list.ToArray();
        }

        private static string[] MakeNames()
        {
            var names = new string[Stops.Length];
            for (int i = 0; i < names.Length; i++)
                names[i] = Mathf.RoundToInt(Stops[i] * 100).ToString(CultureInfo.InvariantCulture) + "%";
            return names;
        }
    }
}
