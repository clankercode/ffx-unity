// FFXU (lane B280 ui-scale-2): boxes sized in percent of the window that follow the Interface scale.
#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The shared rule for a box sized in percent of its (full-window) parent, as the Esc menu's shell
    /// (<c>.pc-shell</c>: 84% × 76% of the window), the Operations, debug launcher and test helper boxes and the
    /// battle's status line. The game UI's panel scales with the Interface scale, so the window holds more panel units
    /// at 40% than at 100%: a box in window percent then stays as big on the screen while its text shrinks (B273 at
    /// 30%: a huge box, tiny rows, most of it empty). Lane B280 sizes such a box by
    /// <see cref="Grow(float, int, int)"/>, the panel scale against the one at 100%:
    /// <list type="bullet">
    /// <item>below 100% the box keeps the size in panel units it has at 100% (its window share × the grow), so the
    /// whole view shrinks together and lays out as it does at 100%: nothing clips or overlaps at the smallest size
    /// unless it does at 100%;</item>
    /// <item>above 100% it grows with its rows up to a share of the window (<c>max</c>, about 96%), which replaces
    /// B273's fixed 0.85 switch to a near-full box and works on a portrait window too.</item>
    /// </list>
    /// Positions (a top at 38%, a corner offset) and caps (<c>max-width: 92%</c>) are not sizes and stay as they are;
    /// sizes in panel units (<c>max-width: 1120px</c>, the Triangle pages) scale already.
    /// </summary>
    internal static class ScaledBox
    {
        /// <summary>The panel scale of <paramref name="setting"/> against the one at 100% in a window (1 at 100%, 0.4
        /// at 40%, 1.62 at a landscape window's top; 100% itself is held to the window's range).</summary>
        internal static float Grow(float setting, int width, int height)
        {
            float at100 = InterfaceScale.Panel(InterfaceScale.Default, width, height);
            return at100 > 0f ? InterfaceScale.Panel(setting, width, height) / at100 : 1f;
        }

        /// <summary>The grow of the setting the game UI is drawn at (<see cref="Setting"/>) in the current
        /// window.</summary>
        internal static float Grow() => Grow(Setting(Ui.Instance), InterfaceScale.Width, InterfaceScale.Height);

        /// <summary>Review of lane B280: the setting <paramref name="ui"/> draws at (a self-test's
        /// <see cref="Ui.SetScale"/> is not saved), the saved one without a UI. A box sized from the saved setting
        /// alone would not match a panel a self-test scaled.</summary>
        internal static float Setting(Ui? ui) => ui != null ? ui.ScaleSetting : UserSettings.Current.UiScale;

        /// <summary>A box at <paramref name="at100"/> (shares of its parent at 100%) at <paramref name="grow"/>: the
        /// same centre, its size × the grow, at most <paramref name="max"/> of the parent (and never past its
        /// edges).</summary>
        internal static Rect Place(Rect at100, float grow, Vector2 max)
        {
            if (!(grow > 0f) || float.IsInfinity(grow)) grow = 1f;
            float w = Mathf.Min(at100.width * grow, Mathf.Max(max.x, at100.width));
            float h = Mathf.Min(at100.height * grow, Mathf.Max(max.y, at100.height));
            float x = Mathf.Clamp(at100.center.x - w / 2f, 0f, Mathf.Max(0f, 1f - w));
            float y = Mathf.Clamp(at100.center.y - h / 2f, 0f, Mathf.Max(0f, 1f - h));
            return new Rect(x, y, w, h);
        }

        /// <summary>A share of the parent at 100% (<paramref name="at100"/>, 0..1) at <paramref name="grow"/>, at most
        /// <paramref name="max"/>.</summary>
        internal static float Share(float at100, float grow, float max) =>
            Mathf.Min(at100 * (grow > 0f && !float.IsInfinity(grow) ? grow : 1f), Mathf.Max(max, at100));

        /// <summary>A box placed at a corner by its own left/top whose width and greatest height are shares of the
        /// window at 100% (the Operations, debug launcher and test helper boxes): both follow <see cref="Grow()"/>, up
        /// to
        /// <paramref name="max"/> of the window. A still box costs two compares.</summary>
        internal static void FitCorner(VisualElement box, float widthAt100, float maxHeightAt100, float max = 0.96f)
        {
            float grow = Grow();
            var s = box.style;
            float w = Share(widthAt100, grow, max), h = Share(maxHeightAt100, grow, max);
            if (Differs(s.width, w)) s.width = Pct(w);
            if (Differs(s.maxHeight, h)) s.maxHeight = Pct(h);
        }

        /// <summary>Sets <paramref name="box"/>'s insets to <paramref name="r"/> (shares of the parent) as percents.
        /// Returns false when they are already set (no style change, no relayout, no allocation).</summary>
        internal static bool SetInsets(VisualElement box, Rect r)
        {
            var s = box.style;
            bool changed = false;
            if (Differs(s.left, r.xMin)) { s.left = Pct(r.xMin); changed = true; }
            if (Differs(s.right, 1f - r.xMax)) { s.right = Pct(1f - r.xMax); changed = true; }
            if (Differs(s.top, r.yMin)) { s.top = Pct(r.yMin); changed = true; }
            if (Differs(s.bottom, 1f - r.yMax)) { s.bottom = Pct(1f - r.yMax); changed = true; }
            return changed;
        }

        /// <summary>Whether a length is not already <paramref name="share"/> (0..1) of the parent, to 0.01%.</summary>
        internal static bool Differs(StyleLength now, float share) =>
            !(now.keyword == StyleKeyword.Undefined && now.value.unit == LengthUnit.Percent
              && Mathf.Abs(now.value.value - Round(share)) < 0.005f);

        /// <summary><paramref name="share"/> (0..1) as a percent length, rounded to 0.01% (a still box never gets a new
        /// value).</summary>
        internal static Length Pct(float share) => Length.Percent(Round(share));

        private static float Round(float share) => Mathf.Round(share * 10000f) / 100f;
    }
}
