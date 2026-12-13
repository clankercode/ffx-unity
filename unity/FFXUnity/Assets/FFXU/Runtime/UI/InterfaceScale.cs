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
    /// The setting runs 30%-400% on a semi-logarithmic slider (100% near the middle). Every game-UI panel scales with
    /// the screen (1280×720 reference, Expand), so its logical area is the same on every screen; a panel scale above
    /// <see cref="MaxPanelScale"/> (the largest every view was checked at: the old 130%) would push menus off screen,
    /// so the panel is drawn at most that size and the row says so ("400% (fits at 162%)").
    /// </summary>
    public static class InterfaceScale
    {
        /// <summary>The panel scale of "100%": 0.8× of the size before lane B273.</summary>
        public const float Base = 0.8f;
        public const float Default = 1f, Min = 0.3f, Max = 4f;
        /// <summary>The largest panel scale drawn (the old 130%: the shop, pause and stop screens were checked there).</summary>
        public const float MaxPanelScale = 1.3f;

        /// <summary>The slider's stops: 5% steps below 100%, 10% to 200%, 25% to 400%.</summary>
        public static readonly float[] Stops = MakeStops();
        private static readonly string[] StopNames = MakeNames();

        /// <summary>A stored or parsed setting in range; NaN, infinity and non-positive values give 100%.</summary>
        public static float Clamp(float setting) =>
            float.IsNaN(setting) || float.IsInfinity(setting) || setting <= 0f ? Default : Mathf.Clamp(setting, Min, Max);

        /// <summary>The panel scale for a setting: <see cref="Base"/> × the setting, at most <see cref="MaxPanelScale"/>.</summary>
        public static float Panel(float setting) => Mathf.Min(Base * Clamp(setting), MaxPanelScale);

        /// <summary>The panel scale for the saved setting (what every game-UI panel uses).</summary>
        public static float Current => Panel(UserSettings.Current.UiScale);

        /// <summary>True when the setting is larger than what is drawn (<see cref="MaxPanelScale"/>).</summary>
        public static bool Capped(float setting) => Base * Clamp(setting) > MaxPanelScale + 1e-4f;

        /// <summary>The largest setting that is drawn as asked (160%).</summary>
        public static float LargestShown => MaxPanelScale / Base;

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
