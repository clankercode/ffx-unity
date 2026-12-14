// FFXU (lane B282, subtitle-scale): Settings › Interface "Subtitle size" rule, stops, CLI override and effective-size math.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One place that turns the saved <see cref="UserSettings.SubtitleScale"/> (1 = "100%") and the active
    /// <see cref="InterfaceScale"/> panel scale into the effective subtitle scale, clamped to what fits the window.
    /// Kept separate from <see cref="InterfaceScale"/> so UI-scale work merges cleanly.
    /// <para>At 100% (<see cref="Unscaled"/>) the relative multiplier is strictly <c>1.0</c>, leaving every subtitle
    /// property on its USS defaults (exact match to before lane B282). At any other size, the effective combined scale is
    /// <c>panelScale × subtitleScale</c>, clamped between a physical readability floor (<see cref="MinPhysicalFontPx"/>)
    /// and a window-fit ceiling (<see cref="MaxCombined"/>), and font sizes snap to whole physical pixels so smaller
    /// subtitles stay crisp with no half-pixel blur.</para>
    /// <para>Lane B322: the default is 140%. <see cref="Default"/> is the setting new settings start from and the row's
    /// Reset returns to; <see cref="Unscaled"/> is 100%, the size that needs no inline style at all. The two are no longer
    /// the same value, so the fast paths ask <see cref="IsUnscaled"/> and the row asks <see cref="IsDefault"/>.</para>
    /// </summary>
    public static class SubtitleScale
    {
        /// <summary>The default Subtitle size for new settings and the row's Reset and Confirm: 140% (lane B322, the owner
        /// 2026-12-14: "set default subtitle size to 140%"; 100% before).</summary>
        public const float Default = 1.4f, Min = 0.5f, Max = 2f;
        /// <summary>100%: the relative multiplier is exactly 1, so no subtitle property is overridden. The default before
        /// lane B322, which a saved settings file that still holds it leaves once (<see cref="UserSettings.Load"/>).</summary>
        public const float Unscaled = 1f;
        /// <summary>Base body font size in UI points (matches <c>.ui-game</c> in <c>ffxu.uss</c>).</summary>
        public const float BaseBodyFontSize = 22f;
        /// <summary>Base heavy-style outline width in UI points (matches <c>.message-bare.message-heavy Label</c>).</summary>
        public const float BaseBodyOutlineWidth = 3.5f;
        /// <summary>Base speaker font sizes (Tinted/Badge 16 px, Gold 19 px, matching <c>ffxu.uss</c>).</summary>
        public const float BaseSpeakerFontSize = 16f, BaseGoldSpeakerFontSize = 19f;
        /// <summary>Base speaker outline width in UI points.</summary>
        public const float BaseSpeakerOutlineWidth = 1f;
        /// <summary>Largest combined scale (<c>panelScale × subtitleScale</c>) on a landscape 16:9/21:9 window:
        /// 2.0× reference (44 pt at 720p ref, ~6.1% of safe height), so 100% Interface × 200% Subtitle (1.6)
        /// draws unclipped while 162% Interface × 200% Subtitle (2.6) clamps cleanly to 2.0.</summary>
        public const float MaxCombinedScale = 2f;
        /// <summary>Minimum em-widths across the safe-area width so portrait/narrow windows wrap cleanly.</summary>
        public const float MinCharsAcross = 24f;
        /// <summary>Minimum physical body glyph height in screen pixels so small subtitles remain legible.</summary>
        public const float MinPhysicalFontPx = 8f;

        /// <summary>Slider stops: 5% steps from 50% to 100% (10 stops) and 10% steps to 200% (10 stops),
        /// symmetric around 100% on a logarithmic slider.</summary>
        public static readonly float[] Stops = MakeStops();
        private static readonly string[] StopNames = MakeNames();

        private static bool _parsedArg;
        private static float? _argScale;

        /// <summary>Test seam: overrides <c>--subtitle-scale</c> when non-null (reset in <c>RealDataIsolation</c>).</summary>
        internal static float? CliOverrideForTest;
        /// <summary>Test seam: overrides <c>Screen.width</c>/<c>Screen.height</c> in EditMode tests when set.</summary>
        internal static Vector2Int? ScreenSizeForTest;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic()
        {
            _parsedArg = false;
            _argScale = null;
            CliOverrideForTest = null;
            ScreenSizeForTest = null;
        }

        internal static void ResetForTest()
        {
            _parsedArg = false;
            _argScale = null;
            CliOverrideForTest = null;
            ScreenSizeForTest = null;
        }

        internal static Vector2Int CurrentScreenSize =>
            ScreenSizeForTest ?? new Vector2Int(Screen.width, Screen.height);

        /// <summary>The command-line <c>--subtitle-scale=N</c> override (percent or factor), parsed once, or null.</summary>
        public static float? CliOverride
        {
            get
            {
                if (CliOverrideForTest.HasValue) return Clamp(CliOverrideForTest.Value);
                if (!_parsedArg)
                {
                    _parsedArg = true;
                    _argScale = Parse(GameSettings.Arg("subtitle-scale"));
                }
                return _argScale;
            }
        }

        /// <summary>True when <c>--subtitle-scale</c> pinned the setting for this run.</summary>
        public static bool CliPinned => CliOverride.HasValue;

        /// <summary>The active subtitle size setting for this run (CLI override over <see cref="UserSettings.SubtitleScale"/>).</summary>
        public static float EffectiveSetting => CliOverride ?? Clamp(UserSettings.Current.SubtitleScale);

        /// <summary>Clamps a stored or parsed setting to [50%, 200%]; NaN, infinity and non-positive values are not a
        /// size the player picked and give the default.</summary>
        public static float Clamp(float setting) =>
            float.IsNaN(setting) || float.IsInfinity(setting) || setting <= 0f ? Default : Mathf.Clamp(setting, Min, Max);

        /// <summary>True when <paramref name="setting"/> is the default size (<see cref="Default"/>, 140%): the row's
        /// Reset has nothing to do.</summary>
        public static bool IsDefault(float setting) => Mathf.Abs(Clamp(setting) - Default) < 1e-4f;

        /// <summary>True when <paramref name="setting"/> is 100%: no scaling override is needed, so the fast paths of
        /// <see cref="EffectiveForPanel"/> and <see cref="MultiplierForPanel"/> return without the fit clamp.</summary>
        public static bool IsUnscaled(float setting) => Mathf.Abs(Clamp(setting) - Unscaled) < 1e-4f;

        /// <summary>Screen pixels per reference unit before <see cref="InterfaceScale"/> panel scale (<c>Expand</c>).</summary>
        internal static float ReferenceExpand(int width, int height)
        {
            if (width <= 0 || height <= 0) return 1f;
            var reference = SafeArea.Reference(width, height);
            return Mathf.Min(width / (float)reference.x, height / (float)reference.y);
        }

        /// <summary>Screen pixels per panel point for a <paramref name="width"/>×<paramref name="height"/> window
        /// at <paramref name="panelScale"/>.</summary>
        public static float PixelsPerPoint(float panelScale, int width, int height)
        {
            if (!(panelScale > 0f) || !float.IsFinite(panelScale)) panelScale = InterfaceScale.Base;
            return ReferenceExpand(width, height) * panelScale;
        }

        /// <summary>Largest combined scale (<c>panelScale × subtitleScale</c>) that fits a
        /// <paramref name="width"/>×<paramref name="height"/> window's safe area.</summary>
        public static float MaxCombined(int width, int height)
        {
            if (width <= 0 || height <= 0) return MaxCombinedScale;
            float k = ReferenceExpand(width, height);
            var safe = SafeArea.Fit(width / k, height / k);
            // Vertical cap: proportional to the 720-pt landscape reference (at 16:9/21:9 safe.height == 720 => MaxCombinedScale)
            float byHeight = safe.height > 0f ? MaxCombinedScale * (safe.height / 720f) : MaxCombinedScale;
            // Keep at least MinCharsAcross em-widths across the safe width (protects portrait and narrow boxes)
            float byWidth = safe.width > 0f ? safe.width / (MinCharsAcross * BaseBodyFontSize) : MaxCombinedScale;
            return Mathf.Min(MaxCombinedScale, Mathf.Min(byHeight, byWidth));
        }

        /// <summary>Smallest combined scale that keeps body text at least <see cref="MinPhysicalFontPx"/> physical pixels tall.</summary>
        public static float MinCombined(int width, int height)
        {
            if (width <= 0 || height <= 0) return 0f;
            float k = ReferenceExpand(width, height);
            return k > 0f ? MinPhysicalFontPx / (BaseBodyFontSize * k) : 0f;
        }

        /// <summary>
        /// Effective combined subtitle scale (<c>InterfaceScale.Panel × subtitleSetting</c>), clamped to what fits the
        /// <paramref name="width"/>×<paramref name="height"/> window. At 100% returns <paramref name="panelScale"/>
        /// unchanged so 100% is identical to before lane B282 at every Interface scale. Every other size, the default
        /// included, takes the same clamp (a dozen float operations, nothing allocated).
        /// </summary>
        public static float EffectiveForPanel(float panelScale, float subtitleSetting, int width, int height)
        {
            float sub = Clamp(subtitleSetting);
            if (!(panelScale > 0f) || !float.IsFinite(panelScale)) panelScale = InterfaceScale.Base;
            float combined = panelScale * sub;
            if (IsUnscaled(sub)) return combined;
            float hi = MaxCombined(width, height);
            float lo = Mathf.Min(MinCombined(width, height), hi);
            return Mathf.Clamp(combined, lo, hi);
        }

        /// <summary>Effective combined subtitle scale for the given Interface scale and Subtitle size settings.</summary>
        public static float Effective(float uiScale, float subtitleSetting, int width, int height) =>
            EffectiveForPanel(InterfaceScale.Panel(uiScale, width, height), subtitleSetting, width, height);

        /// <summary>Effective combined subtitle scale for the current window.</summary>
        public static float Effective(float uiScale, float subtitleSetting) =>
            Effective(uiScale, subtitleSetting, Screen.width, Screen.height);

        /// <summary>
        /// Multiplier applied inside the already-scaled UI panel (<see cref="Unscaled"/> at 100%). Every subtitle path uses
        /// this single helper so body text, speaker label, stroke, band and wrapping stay in lockstep.
        /// </summary>
        public static float MultiplierForPanel(float panelScale, float subtitleSetting, int width, int height)
        {
            float sub = Clamp(subtitleSetting);
            if (IsUnscaled(sub)) return Unscaled;
            if (!(panelScale > 0f) || !float.IsFinite(panelScale)) panelScale = InterfaceScale.Base;
            return EffectiveForPanel(panelScale, sub, width, height) / panelScale;
        }

        /// <summary>Relative subtitle multiplier for the given Interface scale and Subtitle size settings.</summary>
        public static float Multiplier(float uiScale, float subtitleSetting, int width, int height) =>
            MultiplierForPanel(InterfaceScale.Panel(uiScale, width, height), subtitleSetting, width, height);

        /// <summary>Relative subtitle multiplier for the current settings and window.</summary>
        public static float CurrentMultiplier =>
            Multiplier(UserSettings.Current.UiScale, EffectiveSetting, Screen.width, Screen.height);

        /// <summary>True when the requested subtitle size exceeds what fits at the current Interface scale and window.</summary>
        public static bool Capped(float uiScale, float subtitleSetting, int width, int height)
        {
            float sub = Clamp(subtitleSetting);
            if (IsUnscaled(sub)) return false;
            float panel = InterfaceScale.Panel(uiScale, width, height);
            return panel * sub > MaxCombined(width, height) + 1e-4f;
        }

        /// <summary>The largest subtitle setting percentage shown without clamping for the given Interface scale and window.</summary>
        public static int LargestShownPercent(float uiScale, int width, int height)
        {
            float panel = InterfaceScale.Panel(uiScale, width, height);
            if (!(panel > 0f)) return 200;
            return Mathf.Clamp(Mathf.FloorToInt(MaxCombined(width, height) / panel * 100f + 1e-3f), 50, 200);
        }

        /// <summary>
        /// Scales a base UI-point font size by <paramref name="multiplier"/> and snaps it to a whole physical pixel
        /// at <paramref name="pxPerPt"/> so smaller subtitles stay crisp without half-pixel blur. At multiplier 1.0
        /// (100%) returns <paramref name="basePoints"/> unchanged.
        /// </summary>
        public static float CrispFontSize(float basePoints, float multiplier, float pxPerPt)
        {
            if (Mathf.Abs(multiplier - Unscaled) < 1e-4f) return basePoints;
            float raw = basePoints * multiplier;
            if (!(pxPerPt > 0f) || !float.IsFinite(pxPerPt)) return Mathf.Round(raw);
            float phys = Mathf.Max(MinPhysicalFontPx, Mathf.Round(raw * pxPerPt));
            return phys / pxPerPt;
        }

        /// <summary>Snaps a panel-unit coordinate to a whole physical pixel so scaled subtitles never land on half pixels.</summary>
        public static float SnapToPixel(float panelUnits, float pxPerPt) =>
            pxPerPt > 0f && float.IsFinite(pxPerPt) ? Mathf.Round(panelUnits * pxPerPt) / pxPerPt : panelUnits;

        /// <summary>Slider position (0..1, log scale over 50%-200%; 100% sits at exact 0.5).</summary>
        public static float ToPosition(float setting) =>
            Mathf.Clamp01(Mathf.Log(Clamp(setting) / Min) / Mathf.Log(Max / Min));

        /// <summary>The setting at a slider position (not snapped).</summary>
        public static float FromPosition(float position) =>
            float.IsNaN(position) ? Default : Min * Mathf.Pow(Max / Min, Mathf.Clamp01(position));

        /// <summary>The stop nearest <paramref name="setting"/> (by ratio, matching the log slider).</summary>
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

        /// <summary>Left/Right, pad or wheel: next stop up or down, held at the ends.</summary>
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

        /// <summary>"100%" (pre-built for every stop, so stepping allocates nothing).</summary>
        public static string Percent(float setting)
        {
            int i = NearestStop(setting);
            return Mathf.Abs(Stops[i] - Clamp(setting)) < 1e-3f ? StopNames[i]
                : Mathf.RoundToInt(Clamp(setting) * 100).ToString(CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>Parses a command-line or self-test percent or factor ("150", "150%", "1.5", "50").</summary>
        public static float? Parse(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string s = value!.Trim();
            bool percent = s.EndsWith("%", StringComparison.Ordinal);
            if (percent) s = s.Substring(0, s.Length - 1).Trim();
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                || !(f > 0f) || float.IsNaN(f) || float.IsInfinity(f))
                return null;
            if (percent || f > Max) f /= 100f;
            return Clamp(f);
        }

        private static float[] MakeStops()
        {
            var list = new List<float>(21);
            for (int p = 50; p < 100; p += 5) list.Add(p / 100f);
            for (int p = 100; p <= 200; p += 10) list.Add(p / 100f);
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
