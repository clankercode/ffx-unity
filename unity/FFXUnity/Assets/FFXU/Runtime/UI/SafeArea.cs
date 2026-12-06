// FFXU (lane B11 viewport, lane B84 battle-hud): the UI's safe area, one container every screen lays out in.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Settings › Display › UI layout (lane B84): how wide the UI lays out on landscape widescreen windows.
    /// Portrait and narrower-than-4:3 windows keep B11's clamping under every option.
    /// </summary>
    internal enum UiLayout
    {
        /// <summary>Full window width on landscape (4:3..32:9+): edge-anchored UI sits in the window corners (build 060).</summary>
        FullWidth = 0,
        /// <summary>In-game HUD, battle UI and overlays span the full width; modal/PC menus stay in a centred 21:9 box.</summary>
        WideHud = 1,
        /// <summary>Every screen stays inside a centred 21:9 box (lane B11).</summary>
        Box21x9 = 2,
        /// <summary>Every screen stays inside a centred 16:9 box (minimal eye travel on ultrawide).</summary>
        Box16x9 = 3,
    }

    /// <summary>Whether a safe-area container hosts edge-anchored HUD/overlays or a full-screen modal/PC menu.</summary>
    internal enum SafeAreaRole
    {
        Hud = 0,
        Menu = 1,
    }

    /// <summary>
    /// Where the game's UI lays out: a container in the panel whose landscape width follows <see cref="CurrentLayout"/>
    /// (Settings › Display › UI layout; <c>--ui-layout=full|wide-hud|21:9|16:9</c>):
    /// <list type="bullet">
    /// <item><see cref="UiLayout.FullWidth"/> (default, build 060): full window width on every landscape shape (4:3 up to
    /// 32:9 and beyond), so edge-anchored UI sits in the window corners and centred panels stay centred;</item>
    /// <item><see cref="UiLayout.WideHud"/>: full window width for HUD, battle UI and overlays, centred 21:9 box for
    /// modal/PC menus (Esc, Settings, Saves, Welcome, Name entry);</item>
    /// <item><see cref="UiLayout.Box21x9"/>: every screen capped at a centred 21:9 box (lane B11);</item>
    /// <item><see cref="UiLayout.Box16x9"/>: every screen capped at a centred 16:9 box;</item>
    /// <item>portrait (taller than wide) and below 4:3: unchanged from lane B11 under every option (9:16..3:4 in
    /// portrait, vertical margins on windows taller than 9:16).</item>
    /// </list>
    /// The panel itself scales with the screen (reference 1280×720, Expand: the shorter side sets the scale; 960×1280
    /// on a portrait screen, <see cref="Reference"/>), so text is the same size on a 720p and an 8K screen of one shape,
    /// sharp at each. Full-window layers (dimmers, the menus' blurred backdrop, curtains, the movie's bars) stay on the
    /// panel's root; everything placed (windows, bars, toasts) goes in <see cref="Ui.SafeArea"/>.
    /// </summary>
    internal static class SafeArea
    {
        internal const string Name = "ui-safe";
        internal const float MinAspect = 4f / 3f, SixteenNine = 16f / 9f, MaxAspect = 21f / 9f;
        internal const float PortraitMin = 9f / 16f, PortraitMax = 3f / 4f;

        internal static readonly string[] LayoutNames = { "Full width", "Wide HUD, 21:9 menus", "21:9 box", "16:9 box" };

        private sealed class Tracked
        {
            internal readonly WeakReference<VisualElement> Container;
            internal readonly WeakReference<VisualElement> Root;
            internal readonly SafeAreaRole Role;
            internal Tracked(VisualElement container, VisualElement root, SafeAreaRole role)
            {
                Container = new WeakReference<VisualElement>(container);
                Root = new WeakReference<VisualElement>(root);
                Role = role;
            }
        }

        private static readonly List<Tracked> Live = new();

        /// <summary>The active UI layout (Settings › Display › UI layout; default <see cref="UiLayout.FullWidth"/>).</summary>
        internal static UiLayout CurrentLayout { get; private set; } = UiLayout.FullWidth;

        /// <summary>Parses a <c>--ui-layout</c> / <c>--ui-width</c> command-line argument; null for unknown values.</summary>
        internal static UiLayout? ParseLayout(string? text) => text?.Trim().ToLowerInvariant() switch
        {
            "full" or "full-width" or "fullwidth" or "060" or "off" or "none" => UiLayout.FullWidth,
            "wide-hud" or "widehud" or "hybrid" or "hud" => UiLayout.WideHud,
            "21:9" or "219" or "21x9" or "b11" => UiLayout.Box21x9,
            "16:9" or "169" or "16x9" => UiLayout.Box16x9,
            _ => null,
        };

        /// <summary>Maximum landscape aspect ratio for <paramref name="layout"/> and <paramref name="role"/>.</summary>
        internal static float MaxLandscapeAspect(UiLayout layout, SafeAreaRole role = SafeAreaRole.Hud) => layout switch
        {
            UiLayout.FullWidth => float.PositiveInfinity,
            UiLayout.WideHud => role == SafeAreaRole.Menu ? MaxAspect : float.PositiveInfinity,
            UiLayout.Box21x9 => MaxAspect,
            UiLayout.Box16x9 => SixteenNine,
            _ => float.PositiveInfinity,
        };

        /// <summary>Updates <see cref="CurrentLayout"/> and immediately re-places every live safe-area container.</summary>
        internal static void SetLayout(UiLayout layout)
        {
            int clamped = Mathf.Clamp((int)layout, 0, LayoutNames.Length - 1);
            CurrentLayout = (UiLayout)clamped;
            RefreshAll();
        }

        /// <summary>Re-places every live safe-area container against its panel root's current layout.</summary>
        internal static void RefreshAll()
        {
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                var item = Live[i];
                if (!item.Container.TryGetTarget(out var container) || !item.Root.TryGetTarget(out var root))
                {
                    Live.RemoveAt(i);
                    continue;
                }
                if (root.layout.width > 0 && root.layout.height > 0)
                    Place(container, root.layout.width, root.layout.height, item.Role);
            }
        }

        /// <summary>
        /// The panel's reference size for a screen: 1280×720 on a landscape screen; 960×1280 on a portrait one, so text
        /// on a 9:16 window is about 1.3× the size it would be at 1280×720 (whose Expand scale is set by the width
        /// there), while the panel stays at least 960 wide for the battle HUD and the menus.
        /// </summary>
        internal static Vector2Int Reference(int screenWidth, int screenHeight) =>
            screenHeight > screenWidth ? new Vector2Int(960, 1280) : new Vector2Int(1280, 720);

        /// <summary>The safe box in a panel of <paramref name="width"/>×<paramref name="height"/> using <see cref="CurrentLayout"/>.</summary>
        internal static Rect Fit(float width, float height) => Fit(width, height, CurrentLayout, SafeAreaRole.Hud);

        /// <summary>The safe box in a panel of <paramref name="width"/>×<paramref name="height"/> for a given layout and role.</summary>
        internal static Rect Fit(float width, float height, UiLayout layout, SafeAreaRole role = SafeAreaRole.Hud)
        {
            if (!(width > 0) || !(height > 0)) return new Rect(0, 0, Mathf.Max(0, width), Mathf.Max(0, height));
            float aspect = width / height;
            bool portrait = aspect < 1f;
            float lo = portrait ? PortraitMin : MinAspect;
            float hi = portrait ? PortraitMax : MaxLandscapeAspect(layout, role);
            // a square-ish window between 3:4 and 4:3 lays out at its own shape (same as B11 under every option)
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
        internal static VisualElement Create(VisualElement root, SafeAreaRole role = SafeAreaRole.Hud)
        {
            if (root.Q(Name) is { } found) return found;
            var e = new VisualElement { name = Name, pickingMode = PickingMode.Ignore };
            Attach(e, root, role);
            return e;
        }

        /// <summary>Adds a safe-area-sized container to <paramref name="root"/> (for layers kept above full-window dialogs).</summary>
        internal static VisualElement Attach(VisualElement e, VisualElement root, SafeAreaRole role = SafeAreaRole.Hud)
        {
            e.style.position = Position.Absolute;
            e.style.left = e.style.top = e.style.right = e.style.bottom = 0;
            root.Add(e);
            Track(e, root, role);
            root.RegisterCallback<GeometryChangedEvent>(ev => Place(e, ev.newRect.width, ev.newRect.height, role));
            if (root.layout.width > 0 && root.layout.height > 0) Place(e, root.layout.width, root.layout.height, role);
            return e;
        }

        /// <summary>Sizes the container for a panel of the given size (from the root's geometry change or a live layout change).</summary>
        internal static void Place(VisualElement e, float width, float height, SafeAreaRole role = SafeAreaRole.Hud)
        {
            var r = Fit(width, height, CurrentLayout, role);
            e.style.left = r.x; e.style.top = r.y;
            e.style.right = width - r.xMax; e.style.bottom = height - r.yMax;
        }

        private static void Track(VisualElement container, VisualElement root, SafeAreaRole role)
        {
            for (int i = Live.Count - 1; i >= 0; i--)
                if (!Live[i].Container.TryGetTarget(out _) || !Live[i].Root.TryGetTarget(out _))
                    Live.RemoveAt(i);
            Live.Add(new Tracked(container, root, role));
        }
    }
}
