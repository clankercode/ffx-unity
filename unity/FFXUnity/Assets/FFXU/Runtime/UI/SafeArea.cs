// FFXU (lane B11, viewport): the UI's safe area, one container every screen lays out in.
#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Where the game's UI lays out: a centred box in the panel whose aspect is clamped, so menus, the CTB bar and the
    /// party's gauges don't drift to the far edges of a 32:9 screen, and don't squeeze on a narrow one.
    /// <list type="bullet">
    /// <item>landscape: between 4:3 and 21:9 (<see cref="MinAspect"/>, <see cref="MaxAspect"/>); a wider panel gets the
    /// 21:9 box in its middle, full height; a narrower one (5:4, a tall window that is still landscape) keeps its full
    /// width and gets the 4:3 box's height, centred;</item>
    /// <item>portrait (taller than wide): between 9:16 and 3:4 (<see cref="PortraitMin"/>), the same rule turned.</item>
    /// </list>
    /// The panel itself scales with the screen (reference 1280×720, Expand: the shorter side sets the scale; 960×1280
    /// on a portrait screen, <see cref="Reference"/>), so text is
    /// the same size on a 720p and an 8K screen of one shape, sharp at each (UI Toolkit draws text from SDF at the
    /// panel's scale). Full-window layers (dimmers, the menus' blurred backdrop, curtains, the movie's bars) stay on the
    /// panel's root; everything placed (windows, bars, toasts) goes in <see cref="Ui.SafeArea"/>.
    /// </summary>
    internal static class SafeArea
    {
        internal const string Name = "ui-safe";
        internal const float MinAspect = 4f / 3f, MaxAspect = 21f / 9f;
        internal const float PortraitMin = 9f / 16f, PortraitMax = 3f / 4f;

        /// <summary>
        /// The panel's reference size for a screen: 1280×720 on a landscape screen; 960×1280 on a portrait one, so text
        /// on a 9:16 window is about 1.3× the size it would be at 1280×720 (whose Expand scale is set by the width
        /// there), while the panel stays at least 960 wide for the battle HUD and the menus.
        /// </summary>
        internal static Vector2Int Reference(int screenWidth, int screenHeight) =>
            screenHeight > screenWidth ? new Vector2Int(960, 1280) : new Vector2Int(1280, 720);

        /// <summary>The safe box in a panel of <paramref name="width"/>×<paramref name="height"/>: (x, y, w, h), centred.</summary>
        internal static Rect Fit(float width, float height)
        {
            if (!(width > 0) || !(height > 0)) return new Rect(0, 0, Mathf.Max(0, width), Mathf.Max(0, height));
            float aspect = width / height;
            bool portrait = aspect < 1f;
            float lo = portrait ? PortraitMin : MinAspect, hi = portrait ? PortraitMax : MaxAspect;
            // a square-ish window between 3:4 and 4:3 lays out as the nearer of the two
            if (aspect >= PortraitMax && aspect < MinAspect) { lo = hi = aspect; }
            float w = width, h = height;
            if (aspect > hi) w = height * hi;
            else if (aspect < lo) h = width / lo;
            return new Rect((width - w) / 2f, (height - h) / 2f, w, h);
        }

        /// <summary>Keeps a <c>ScaleWithScreenSize</c> panel's reference resolution matched to the screen's orientation.</summary>
        internal static void SyncReference(PanelSettings? settings)
        {
            if (settings == null || settings.scaleMode != PanelScaleMode.ScaleWithScreenSize) return;
            var reference = Reference(Screen.width, Screen.height);
            if (settings.referenceResolution != reference) settings.referenceResolution = reference;
        }

        /// <summary>The container (made once, the panel root's first child so full-window layers can sit over or under it).</summary>
        internal static VisualElement Create(VisualElement root)
        {
            if (root.Q(Name) is { } found) return found;
            var e = new VisualElement { name = Name, pickingMode = PickingMode.Ignore };
            Attach(e, root);
            return e;
        }

        /// <summary>Adds a safe-area-sized container to <paramref name="root"/> (for layers kept above full-window dialogs).</summary>
        internal static VisualElement Attach(VisualElement e, VisualElement root)
        {
            e.style.position = Position.Absolute;
            e.style.left = e.style.top = e.style.right = e.style.bottom = 0;
            root.Add(e);
            root.RegisterCallback<GeometryChangedEvent>(ev => Place(e, ev.newRect.width, ev.newRect.height));
            if (root.layout.width > 0 && root.layout.height > 0) Place(e, root.layout.width, root.layout.height);
            return e;
        }

        /// <summary>Sizes the container for a panel of the given size (from the root's geometry change).</summary>
        internal static void Place(VisualElement e, float width, float height)
        {
            var r = Fit(width, height);
            e.style.left = r.x; e.style.top = r.y;
            e.style.right = width - r.xMax; e.style.bottom = height - r.yMax;
        }
    }
}
