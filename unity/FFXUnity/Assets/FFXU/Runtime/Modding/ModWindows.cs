// FFXU (lane B91, lua-api-2): draws the mods' windows (ffxu.ui.window) in FFXU's own UI, and takes their clicks.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>
    /// The mods' windows as UI Toolkit elements in FFXU's game UI document (its font, its <c>ui-panel</c> look), under
    /// the menus: one layer over the safe area and one over the full window. Each frame it shows each window where its
    /// <c>show</c> says, moves windows that follow a battler, and rebuilds only what changed (a window's layout when its
    /// place or its elements' kinds changed; an element's content when the mod changed it). Buttons and lists take the
    /// mouse; a window with <c>on_key</c> gets the keys pressed while the pointer is over it.
    /// </summary>
    public sealed class ModWindows
    {
        internal static readonly Color Back = new Color32(13, 36, 45, 235), Edge = new Color32(66, 106, 112, 255),
            Top = new Color32(132, 200, 186, 255), TitleColor = new Color32(177, 220, 204, 255),
            TextColor = new Color32(244, 245, 236, 255), Muted = new Color32(163, 173, 174, 255),
            BarBack = new Color32(42, 74, 82, 255), BarFill = new Color32(132, 200, 186, 255),
            Selected = new Color32(33, 70, 77, 255), SelectedText = new Color32(255, 225, 170, 255), Gold = new Color32(243, 199, 135, 255),
            ButtonBack = new Color32(30, 62, 70, 255), ButtonHover = new Color32(39, 83, 91, 255);

        private sealed class View
        {
            internal ModWindow Window;
            internal VisualElement Root, Body;
            internal Label Title;
            internal readonly List<VisualElement> Items = new List<VisualElement>();
            internal readonly List<ModItemKind> Kinds = new List<ModItemKind>();
            internal bool Shown;
            internal bool FrameClassic;
            /// <summary>Lane B248: the mark beside a window that follows a battler which is off the screen.</summary>
            internal TextElement Pin;
            /// <summary>The window's size when it was last laid out (0 before the first layout).</summary>
            internal float W, H;
            /// <summary>Lane B349: temporally eased avoidance offset in the parent layer's local coordinates.</summary>
            internal Vector2 AvoidOffset;
            internal Vector2 AppliedAvoidOffset;
            internal Vector2 AvoidLayerSize;
            internal bool AvoidPlaced;
            internal bool HasAppliedAvoid;
            internal Rect PlacedLocal;
            /// <summary>Lane B432 (API 31): zero-allocation title-bar drag state (reuses B409 two-slot Translate pattern).</summary>
            internal int DragPointer = int.MinValue;
            internal bool Dragging;
            internal Vector2 DragPress, DragStartOffset;
            internal readonly Translate[] DragMoves = { new Translate(0, 0), new Translate(0, 0) };
            internal int DragMoveSlot;
            internal bool DragApplied;
            internal float DragAppliedX, DragAppliedY, DragAppliedW, DragAppliedH;
        }

        private readonly ModHost _host;
        private readonly Dictionary<ModWindow, View> _views = new Dictionary<ModWindow, View>();
        private readonly List<ModWindow> _gone = new List<ModWindow>();
        private readonly Dictionary<string, Texture2D> _images = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private readonly List<HudKeepOut> _keepOuts = new List<HudKeepOut>(32);
        private readonly HudKeepOut[] _keepOutArr = new HudKeepOut[32];
        private readonly List<Rect> _placedAnchored = new List<Rect>(8);
        private readonly List<Rect> _placedFollow = new List<Rect>(16);
        private VisualElement _safe, _full, _overPassword, _overSphere;
        private int _version = -1;
        private bool _hidden, _nameEntryOpen, _passwordOpen, _passwordActive, _sphereOpen, _sphereActive, _classic, _testAttached;
        private View _hover;
        private double _lastNow = double.NaN;
        private float _frameMotion = 1f;
        private int _anchoredShown;

        /// <summary>The windows shown now (for the self-test).</summary>
        internal int Shown { get; private set; }

        public ModWindows(ModHost host) => _host = host;

        /// <summary>EditMode tests: attaches directly to a test layer without a live UIDocument.</summary>
        public void AttachForTest(VisualElement layer) { _safe = _full = layer; _testAttached = layer != null; }

        /// <summary>EditMode tests: the root VisualElement of <paramref name="w"/>, if built.</summary>
        public VisualElement RootOfForTest(ModWindow w) => _views.TryGetValue(w, out var v) ? v.Root : null;

        private bool Attach()
        {
            if (_safe != null && (_safe.panel != null || _testAttached)) return true;
            if (Ui.Instance is not { } ui || ui.GetComponent<UIDocument>() is not { } doc || doc.rootVisualElement is not { } root) return false;
            if (ui.SafeArea is not { } safeArea || root.IndexOf(safeArea) < 0) return false;
            // Under the game's UI tier (safe area, Scan, battle/field menus, results, messages) and under every front
            // screen (Esc menu, saves, toasts), so floating battle overlays (monster HP bars) never draw over Scan or
            // other game windows while still taking clicks wherever no game window covers them.
            _full = new VisualElement { name = "mod-windows-full", pickingMode = PickingMode.Ignore };
            _full.style.position = Position.Absolute;
            _full.style.left = 0; _full.style.top = 0; _full.style.right = 0; _full.style.bottom = 0;
            UiOrder.AddUnderGameUi(root, _full);
            _safe = new VisualElement { name = "mod-windows-safe", pickingMode = PickingMode.Ignore };
            SafeArea.Attach(_safe, root);
            UiOrder.PlaceUnderGameUi(_safe);
            _overPassword = new VisualElement { name = UiOrder.PasswordOverlayLayerName, pickingMode = PickingMode.Ignore };
            SafeArea.Attach(_overPassword, root);
            UiOrder.PlaceUnderFront(_overPassword);
            _overSphere = new VisualElement { name = UiOrder.SphereOverlayLayerName, pickingMode = PickingMode.Ignore };
            SafeArea.Attach(_overSphere, root);
            UiOrder.PlaceUnderFront(_overSphere);
            if (ui.NameEntry?.Layer is { } neLayer && neLayer.parent == root)
                UiOrder.PlaceAfter(_overPassword, neLayer);
            foreach (var v in _views.Values) v.Root.RemoveFromHierarchy();
            _views.Clear();
            _version = -1;
            return true;
        }

        internal void SetNameEntry(bool nameEntryOpen, bool passwordOpen)
        {
            _nameEntryOpen = nameEntryOpen;
            _passwordOpen = passwordOpen;
        }

        /// <summary>The compilation sphere's own screen is up (API 18, lane B365): only "sphere" windows show, on their own layer.</summary>
        internal void SetSphere(bool open) => _sphereOpen = open;

        /// <summary>Each frame: the windows' list, their place and what of them changed, then their visibility.</summary>
        /// <param name="baseHidden">FFXU's overlays are hidden (the Esc menu, a movie, the map, the developer panel, a save screen).</param>
        /// <param name="nameEntryOpen">True while FFXU's name/password entry dialog is open.</param>
        /// <param name="passwordOpen">True while the open name entry dialog is the airship password screen (<c>target &lt; 0</c>).</param>
        internal void Tick(Snapshot s, bool baseHidden, bool nameEntryOpen, bool passwordOpen, bool battle, bool gameMenu)
        {
            SetNameEntry(nameEntryOpen, passwordOpen);
            double now = Time.realtimeSinceStartupAsDouble;
            TickAnchored(s, baseHidden, battle, gameMenu, now, false);
            TickFollow(s, baseHidden, battle, gameMenu, null);
        }

        /// <summary>
        /// Lane B349 pass 1 (before <see cref="ModHudView"/>): updates screen-anchored windows (such as the left-side
        /// encounter counter and capture helper panel), avoiding standing HUD chrome (minimap, FPS HUD, booster badges,
        /// battle HUD) and earlier anchored windows with the shared smooth <see cref="HudAvoidance"/> rule.
        /// </summary>
        public void TickAnchored(Snapshot s, bool hidden, bool battle, bool gameMenu, double now, bool paused)
        {
            if (!Attach()) return;
            _hidden = hidden || (_nameEntryOpen && !_passwordOpen);
            _passwordActive = _passwordOpen && !hidden;
            _sphereActive = _sphereOpen && !hidden;
            if (_sphereActive && _overSphere != null) UiOrder.PlaceUnderFront(_overSphere);
            if (_passwordActive && _overPassword != null && Ui.Instance?.NameEntry?.Layer is { } neLayer)
                UiOrder.PlaceAfter(_overPassword, neLayer);
            double dt = 0.0;
            if (!double.IsNaN(_lastNow)) dt = paused ? 0.0 : Math.Max(0.0, Math.Min(0.25, now - _lastNow));
            _lastNow = now;
            _frameMotion = HudAvoidance.EaseAlpha(dt);

            if (_version != _host.WindowsVersion) Relist();
            _classic = FFXU.Runtime.Looks.LiveLook.Classic;
            int shown = 0;
            _placedAnchored.Clear();
            var windows = _host.Windows;
            for (int i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                if (w.Follow >= 0 || !_views.TryGetValue(w, out var v)) continue;
                bool want = ModWindowVisibility.ShouldShow(w.Show, hidden, _nameEntryOpen, _passwordOpen, battle, gameMenu, _sphereActive);
                if (want)
                {
                    var targetLayer = LayerFor(w);
                    if (v.Root.parent != targetLayer) targetLayer.Add(v.Root);
                    if (!w.Bare && v.FrameClassic != _classic && !w.LayoutDirty)
                    {
                        ModWindowFrame.Apply(v.Root, w.Bare, w.Width, w.Style, _classic);
                        v.FrameClassic = _classic;
                    }
                }
                if (want && w.LayoutDirty) Layout(v);
                if (want && w.Dirty) Content(v);
                if (want && w.Anchor == ModAnchor.UnderMinimap) UnderMinimap(v);
                if (want != v.Shown)
                {
                    v.Shown = want;
                    v.Root.style.display = want ? DisplayStyle.Flex : DisplayStyle.None;
                    if (!want) { v.AvoidPlaced = false; v.AvoidOffset = default; v.HasAppliedAvoid = false; v.AppliedAvoidOffset = default; v.PlacedLocal = default; }
                    SyncHover();
                }
                if (want)
                {
                    if (w.Draggable && w.DragMoved)
                    {
                        ApplyClampedDrag(v, w.DragX, w.DragY);
                        var wb = v.Root.worldBound;
                        if (wb.width > 1f && wb.height > 1f) _placedAnchored.Add(wb);
                    }
                    else if (w.AvoidHud)
                    {
                        AvoidAnchored(v, battle);
                    }
                    else
                    {
                        var wb = v.Root.worldBound;
                        if (wb.width > 1f && wb.height > 1f) _placedAnchored.Add(wb);
                    }
                    shown++;
                }
            }
            _anchoredShown = shown;
        }

        /// <summary>
        /// Lane B349 pass 2 (after <see cref="ModHudView"/>): places battler-following windows (<c>ronso-hint</c>,
        /// <c>encounters</c> HP bars, user follow windows), smoothly avoiding battle HUD, anchored mod windows,
        /// <see cref="ModHudView"/> boss/fiend bars, and earlier follow windows.
        /// </summary>
        internal void TickFollow(Snapshot s, bool hidden, bool battle, bool gameMenu, ModHudView hudView)
        {
            if (!Attach()) return;
            int shown = _anchoredShown;
            _placedFollow.Clear();
            var windows = _host.Windows;
            for (int i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                if (w.Follow < 0 || !_views.TryGetValue(w, out var v)) continue;
                bool want = ModWindowVisibility.ShouldShow(w.Show, hidden, _nameEntryOpen, _passwordOpen, battle, gameMenu, _sphereActive);
                if (want && IsBarWindowSuppressed(w)) want = false;
                if (want)
                {
                    var targetLayer = LayerFor(w);
                    if (v.Root.parent != targetLayer) targetLayer.Add(v.Root);
                    if (!w.Bare && v.FrameClassic != _classic && !w.LayoutDirty)
                    {
                        ModWindowFrame.Apply(v.Root, w.Bare, w.Width, w.Style, _classic);
                        v.FrameClassic = _classic;
                    }
                }
                if (want && w.LayoutDirty) Layout(v);
                if (want && w.Dirty) Content(v);
                if (want) want = Follow(v, s, battle, hudView);
                if (want != v.Shown)
                {
                    v.Shown = want;
                    v.Root.style.display = want ? DisplayStyle.Flex : DisplayStyle.None;
                    if (!want) { HidePin(v); v.AvoidPlaced = false; v.AvoidOffset = default; }
                    SyncHover();
                }
                if (want) shown++;
            }
            Shown = shown;
            Keys();
        }

        private VisualElement LayerFor(ModWindow w) =>
            _sphereActive && _overSphere != null && (w.Show & ModShow.Sphere) != 0 ? _overSphere
            : _passwordActive && _overPassword != null && (w.Show & ModShow.Password) != 0 ? _overPassword : (w.Full ? _full : _safe);

        /// <summary>
        /// Lane B349: appends live keep-out rectangles of all shown screen-anchored mod windows in
        /// <paramref name="dstLayer"/>'s local coordinates so fiend bars and follow windows smoothly avoid them.
        /// </summary>
        internal void CollectAnchoredKeepOuts(VisualElement dstLayer, List<HudKeepOut> into)
        {
            if (dstLayer == null || into == null) return;
            var windows = _host.Windows;
            for (int i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                if (w.Follow >= 0 || !_views.TryGetValue(w, out var v) || !v.Shown) continue;
                if (!HudAvoidance.TryElementRect(v.Root, dstLayer, out Rect r)) continue;
                HudAvoidDir dir = w.Anchor switch
                {
                    ModAnchor.TopLeft or ModAnchor.Left or ModAnchor.BottomLeft => HudAvoidDir.Right,
                    ModAnchor.TopRight or ModAnchor.Right or ModAnchor.BottomRight or ModAnchor.UnderMinimap => HudAvoidDir.Left,
                    ModAnchor.Top => HudAvoidDir.Down,
                    ModAnchor.Bottom => HudAvoidDir.Up,
                    _ => HudAvoidDir.Vertical,
                };
                into.Add(new HudKeepOut(r, dir, screenEdge: dir != HudAvoidDir.Vertical));
            }
        }

        internal static Rect AnchoredBaseRect(ModAnchor anchor, Rect layoutRect)
        {
            bool under = anchor == ModAnchor.UnderMinimap;
            int col = under ? 0 : (int)anchor % 3, row = under ? 0 : (int)anchor / 3;
            float bx = layoutRect.x - (col == 1 ? layoutRect.width * 0.5f : 0f);
            float by = layoutRect.y - (row == 1 ? layoutRect.height * 0.5f : 0f);
            return new Rect(bx, by, layoutRect.width, layoutRect.height);
        }

        internal static Translate AnchoredTranslate(ModAnchor anchor, Vector2 size, Vector2 offset)
        {
            bool under = anchor == ModAnchor.UnderMinimap;
            int col = under ? 0 : (int)anchor % 3, row = under ? 0 : (int)anchor / 3;
            Length tx = col == 1
                ? (Mathf.Abs(offset.x) < 0.01f ? Length.Percent(-50) : new Length(-size.x * 0.5f + offset.x))
                : new Length(offset.x);
            Length ty = row == 1
                ? (Mathf.Abs(offset.y) < 0.01f ? Length.Percent(-50) : new Length(-size.y * 0.5f + offset.y))
                : new Length(offset.y);
            return new Translate(tx, ty);
        }

        private void AvoidAnchored(View v, bool battle)
        {
            var w = v.Window;
            var layer = LayerFor(w);
            if (layer == null || layer.layout.width <= 1f || layer.layout.height <= 1f) return;
            var layerSize = layer.layout.size;
            if (v.AvoidPlaced && (Mathf.Abs(layerSize.x - v.AvoidLayerSize.x) > 0.5f || Mathf.Abs(layerSize.y - v.AvoidLayerSize.y) > 0.5f))
                v.AvoidPlaced = false;
            v.AvoidLayerSize = layerSize;
            // v.Root.layout is the un-translated Yoga rect in layer-local coordinates (never mutates when style.translate changes).
            var ly = v.Root.layout;
            if (float.IsNaN(ly.width) || float.IsNaN(ly.height) || ly.width <= 1f || ly.height <= 1f) return;

            var baseRect = AnchoredBaseRect(w.Anchor, ly);
            _keepOuts.Clear();
            HudAvoidance.CollectChromeKeepOuts(layer, battle, includeMinimap: w.Anchor != ModAnchor.UnderMinimap, _keepOuts);
            for (int i = 0; i < _placedAnchored.Count; i++)
                _keepOuts.Add(new HudKeepOut(layer.WorldToLocal(_placedAnchored[i]), HudAvoidDir.Down, screenEdge: false));

            int kc = Math.Min(_keepOuts.Count, _keepOutArr.Length);
            for (int i = 0; i < kc; i++) _keepOutArr[i] = _keepOuts[i];

            const float inset = 8f, gap = 8f;
            float margin = HudAvoidance.DefaultMargin(gap);
            var viewport = new Rect(inset, inset, Math.Max(0f, layer.layout.width - 2f * inset), Math.Max(0f, layer.layout.height - 2f * inset));
            Vector2 targetOff = HudAvoidance.Resolve(baseRect, new ReadOnlySpan<HudKeepOut>(_keepOutArr, 0, kc),
                viewport, gap, margin, v.AvoidOffset.y, v.AvoidPlaced);
            Vector2 newOff = HudAvoidance.StepOffset(v.AvoidOffset, targetOff, v.AvoidPlaced, _frameMotion);
            if (Mathf.Abs(newOff.x - targetOff.x) < 0.05f) newOff.x = targetOff.x;
            if (Mathf.Abs(newOff.y - targetOff.y) < 0.05f) newOff.y = targetOff.y;
            var clamped = HudAvoidance.ClampToViewport(new Rect(baseRect.x + newOff.x, baseRect.y + newOff.y, baseRect.width, baseRect.height), viewport);
            newOff = new Vector2(clamped.x - baseRect.x, clamped.y - baseRect.y);

            bool settledDiff = newOff == targetOff
                && (Mathf.Abs(newOff.x - v.AppliedAvoidOffset.x) > 1e-4f || Mathf.Abs(newOff.y - v.AppliedAvoidOffset.y) > 1e-4f);
            if (!v.HasAppliedAvoid || settledDiff
                || Mathf.Abs(newOff.x - v.AppliedAvoidOffset.x) > 0.05f || Mathf.Abs(newOff.y - v.AppliedAvoidOffset.y) > 0.05f)
            {
                v.Root.style.translate = AnchoredTranslate(w.Anchor, new Vector2(ly.width, ly.height), newOff);
                v.AppliedAvoidOffset = newOff;
                v.HasAppliedAvoid = true;
            }
            v.AvoidOffset = newOff;
            v.AvoidPlaced = true;
            v.PlacedLocal = new Rect(baseRect.x + newOff.x, baseRect.y + newOff.y, baseRect.width, baseRect.height);
            _placedAnchored.Add(layer.LocalToWorld(v.PlacedLocal));
        }

        /// <summary>
        /// Lane B320 (API 14): a battler-following window made of bar items (e.g. <c>encounters</c>'s Sensor HP / OD
        /// label) yields automatically when another mod holds a higher-priority ownership claim for that battler,
        /// while non-bar floating icons (e.g. <c>ronso-hint</c>, <c>capture-helper</c>) remain unaffected.
        /// </summary>
        private bool IsBarWindowSuppressed(ModWindow w) => _host.IsBarWindowSuppressed(w);

        public static bool IsBarWindowSuppressed(ModHost host, ModWindow w) => host != null && host.IsBarWindowSuppressed(w);

        private void Relist()
        {
            _version = _host.WindowsVersion;
            _gone.Clear();
            foreach (var w in _views.Keys) if (!Contains(_host.Windows, w)) _gone.Add(w);
            foreach (var w in _gone)
            {
                if (_hover != null && _hover.Window == w) { _hover = null; SyncHover(); }
                _views[w].Root.RemoveFromHierarchy();
                _views[w].Pin?.RemoveFromHierarchy();
                _views.Remove(w);
            }
            foreach (var w in _host.Windows)
                if (!_views.ContainsKey(w))
                {
                    var v = new View { Window = w };
                    v.Root = new VisualElement { pickingMode = PickingMode.Ignore };
                    v.Root.AddToClassList("ui-panel");
                    v.Root.style.position = Position.Absolute;
                    v.Root.style.backgroundColor = Back;
                    v.Root.style.paddingLeft = 14; v.Root.style.paddingRight = 14;
                    v.Root.style.paddingTop = 8; v.Root.style.paddingBottom = 10;
                    v.Root.style.display = DisplayStyle.None;
                    v.Title = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
                    v.Title.AddToClassList("ui-title");
                    v.Title.style.fontSize = 16; v.Title.style.marginBottom = 4;
                    v.Root.Add(v.Title);
                    // Lane B395: a collapsible window's title takes the click and folds the body. ">" / "v" are in Lato.
                    // Lane B399: through the host, which tells the mod (on_fold, API 27).
                    // Lane B432 (API 31): draggable windows drag by the title bar (click < 4px still folds if collapsible).
                    var title = v.Title;
                    title.RegisterCallback<PointerDownEvent>(e => OnTitlePointerDown(v, e));
                    title.RegisterCallback<PointerMoveEvent>(e => OnTitlePointerMove(v, e));
                    title.RegisterCallback<PointerUpEvent>(e => OnTitlePointerEnd(v, e.pointerId, isUp: true));
                    title.RegisterCallback<PointerCancelEvent>(e => OnTitlePointerEnd(v, e.pointerId, isUp: false));
                    title.RegisterCallback<PointerCaptureOutEvent>(e => OnTitlePointerEnd(v, e.pointerId, isUp: false));
                    v.Body = new VisualElement { pickingMode = PickingMode.Ignore };
                    v.Root.Add(v.Body);
                    var root = v.Root;
                    root.RegisterCallback<PointerEnterEvent>(_ => { _hover = v; SyncHover(); });
                    root.RegisterCallback<PointerLeaveEvent>(_ => { if (_hover == v) { _hover = null; SyncHover(); } });
                    root.RegisterCallback<PointerUpEvent>(_ => { if (_passwordActive) Ui.Instance?.NameEntry?.RestoreFocusAfterOverlayClick(); });
                    _views[w] = v;
                    w.LayoutDirty = true;
                    w.Dirty = true;
                }
            // the windows' order: as opened (later ones over earlier ones)
            foreach (var w in _host.Windows) if (_views.TryGetValue(w, out var v)) LayerFor(w).Add(v.Root);
        }

        private static bool Contains(IReadOnlyList<ModWindow> list, ModWindow w)
        {
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], w)) return true;
            return false;
        }

        // ---- layout --------------------------------------------------------------------------------------------------

        /// <summary>The gap between the minimap's bottom edge and a window anchored under it.</summary>
        private const float UnderGap = 6f;

        /// <summary>
        /// Lane B248: a window anchored under FFXU's minimap sits at the minimap's left edge, under its bottom edge,
        /// each frame (the minimap's size is a setting and it may not be drawn), kept whole inside its layer. With no
        /// minimap drawn it takes the top left corner, as <c>top_left</c> would.
        /// </summary>
        private void UnderMinimap(View v)
        {
            var w = v.Window;
            var layer = w.Full ? _full : _safe;
            if (layer == null) return;
            const float margin = 16f;
            float x = margin, y = margin;
            var corner = Runtime.RoomMap.MapView.MinimapShown ? Runtime.RoomMap.MapView.Corner : null;
            if (corner != null && corner.resolvedStyle.display != DisplayStyle.None && corner.worldBound.width > 0f)
            {
                float bottom = corner.worldBound.yMax;
                // the place's name hangs under the circle: the window goes under it, not over it (review B248)
                var caption = Runtime.RoomMap.MapView.Caption;
                if (caption != null && caption.resolvedStyle.display != DisplayStyle.None && caption.resolvedStyle.opacity > 0f
                    && caption.worldBound.height > 0f)
                    bottom = Math.Max(bottom, caption.worldBound.yMax);
                Vector2 at = layer.WorldToLocal(new Vector2(corner.worldBound.xMin, bottom));
                x = at.x;
                y = at.y + UnderGap;
            }
            x += w.X;
            y += w.Y;
            float width = v.Root.layout.width;
            if (width > 0f && x + width > layer.layout.width - margin) x = Math.Max(margin, layer.layout.width - margin - width);
            var st = v.Root.style;
            if (Math.Abs(st.left.value.value - x) > 0.01f) st.left = x;
            if (Math.Abs(st.top.value.value - y) > 0.01f) st.top = y;
        }

        private void Layout(View v)
        {
            var w = v.Window;
            w.LayoutDirty = false;
            v.AvoidOffset = default;
            v.AvoidPlaced = false;
            v.AppliedAvoidOffset = default;
            v.HasAppliedAvoid = false;
            var layer = LayerFor(w);
            if (v.Root.parent != layer) layer.Add(v.Root);
            var st = v.Root.style;
            var auto = new StyleLength(StyleKeyword.Auto);
            st.left = auto; st.right = auto; st.top = auto; st.bottom = auto;
            st.translate = new Translate(0, 0);
            const float margin = 16;
            // Lane B248: under the minimap is laid out from the top left corner and moved there each frame (Tick)
            bool under = w.Anchor == ModAnchor.UnderMinimap;
            int col = under ? 0 : (int)w.Anchor % 3, row = under ? 0 : (int)w.Anchor / 3;
            if (w.Follow < 0)
            {
                if (col == 0) st.left = margin + w.X; else if (col == 2) st.right = margin - w.X; else st.left = Length.Percent(50);
                if (row == 0) st.top = margin + w.Y; else if (row == 2) st.bottom = margin - w.Y; else st.top = Length.Percent(50);
                st.translate = new Translate(col == 1 ? Length.Percent(-50) : new Length(0), row == 1 ? Length.Percent(-50) : new Length(0));
                if (col == 1 && w.X != 0) st.marginLeft = w.X; else st.marginLeft = 0;
                if (row == 1 && w.Y != 0) st.marginTop = w.Y; else st.marginTop = 0;
            }
            else
            {
                // over the head, placed whole inside its layer by Follow each frame (lane B248). Review B270: moved by its
                // translate from the layer's corner, as a dynamic transform: a left/top change each frame made UI Toolkit
                // lay out and re-tessellate the window every frame (+0.38 ms main in UIElementsRepaintPanels, two icons)
                st.left = 0; st.top = 0;
                st.translate = new Translate(0, 0);
                st.marginLeft = 0; st.marginTop = 0;
            }
            var hints = w.Follow >= 0 || w.AvoidHud || w.Draggable ? UsageHints.DynamicTransform : UsageHints.None;
            if (v.Root.usageHints != hints) v.Root.usageHints = hints;
            ModWindowFrame.Apply(v.Root, w.Bare, w.Width, w.Style, _classic);
            v.FrameClassic = _classic;
            st.height = w.Height > 0 ? new StyleLength(w.Height) : auto;
            st.overflow = Overflow.Hidden;
            if (w.Style == ModWindowStyle.Blitz)
            {
                v.Title.RemoveFromClassList("ui-title");
                v.Title.AddToClassList("blitz-card-subhead");
                v.Title.style.fontSize = 14;
                v.Title.style.marginBottom = 3;
            }
            else
            {
                v.Title.RemoveFromClassList("blitz-card-subhead");
                v.Title.AddToClassList("ui-title");
                v.Title.style.fontSize = 16;
                v.Title.style.marginBottom = 4;
            }
            ApplyFold(v);
            v.Root.pickingMode = w.Interactive || w.Collapsible || w.Draggable ? PickingMode.Position : PickingMode.Ignore;
            if (w.Draggable && w.DragMoved) ApplyClampedDrag(v, w.DragX, w.DragY);
            if (_hover == v) SyncHover();
            // the elements: rebuilt where their kind changed, kept where it didn't
            for (int i = 0; i < w.Count; i++)
            {
                var kind = w.Items[i].Kind;
                if (i < v.Items.Count && v.Kinds[i] == kind) continue;
                var e = Make(v, i, kind);
                if (i < v.Items.Count) { v.Body.Insert(i, e); v.Items[i].RemoveFromHierarchy(); v.Items[i] = e; v.Kinds[i] = kind; }
                else { v.Body.Add(e); v.Items.Add(e); v.Kinds.Add(kind); }
                w.Items[i].Dirty = true;
                w.Dirty = true;
            }
            while (v.Items.Count > w.Count)
            {
                int last = v.Items.Count - 1;
                v.Items[last].RemoveFromHierarchy();
                v.Items.RemoveAt(last);
                v.Kinds.RemoveAt(last);
            }
        }

        private VisualElement Make(View v, int index, ModItemKind kind)
        {
            switch (kind)
            {
                case ModItemKind.Row:
                {
                    var row = new VisualElement { pickingMode = PickingMode.Ignore };
                    row.style.flexDirection = FlexDirection.Row;
                    row.style.justifyContent = Justify.SpaceBetween;
                    row.style.marginTop = 1; row.style.marginBottom = 1;
                    var label = TextLabel(15, Muted);
                    var value = TextLabel(15, TextColor);
                    value.style.marginLeft = 16;
                    value.style.unityTextAlign = TextAnchor.MiddleRight;
                    row.Add(label); row.Add(value);
                    return row;
                }
                case ModItemKind.Bar:
                {
                    var bar = new VisualElement { pickingMode = PickingMode.Ignore };
                    bar.style.marginTop = 3; bar.style.marginBottom = 4;
                    bar.Add(ModWindowFrame.BarHead(TextLabel(12, Top), TextLabel(14, TextColor)));
                    var track = new VisualElement { pickingMode = PickingMode.Ignore };
                    track.style.height = 5; track.style.backgroundColor = BarBack;
                    Round(track, 2);
                    var fill = new VisualElement { pickingMode = PickingMode.Ignore };
                    fill.style.height = Length.Percent(100); fill.style.backgroundColor = BarFill;
                    Round(fill, 2);
                    track.Add(fill);
                    bar.Add(track);
                    return bar;
                }
                case ModItemKind.Image:
                {
                    var image = new Image { pickingMode = PickingMode.Ignore, scaleMode = ScaleMode.ScaleToFit };
                    image.style.marginTop = 3; image.style.marginBottom = 3;
                    return image;
                }
                case ModItemKind.Button:
                {
                    var button = new Button { focusable = false };
                    button.style.marginTop = 3; button.style.marginBottom = 3;
                    button.style.marginLeft = 0; button.style.marginRight = 0;
                    button.style.backgroundColor = ButtonBack;
                    button.style.color = TextColor;
                    button.style.fontSize = 15;
                    button.style.borderLeftWidth = 3; button.style.borderLeftColor = Top;
                    button.style.borderRightWidth = 0; button.style.borderTopWidth = 0; button.style.borderBottomWidth = 0;
                    button.style.paddingTop = 4; button.style.paddingBottom = 4;
                    button.RegisterCallback<PointerEnterEvent>(_ => button.style.backgroundColor = ButtonHover);
                    button.RegisterCallback<PointerLeaveEvent>(_ => button.style.backgroundColor = ButtonBack);
                    var w = v.Window;
                    button.clicked += () => Clicked(w, button, 0);
                    return button;
                }
                case ModItemKind.List:
                {
                    var list = new VisualElement { pickingMode = PickingMode.Ignore };
                    list.style.marginTop = 2; list.style.marginBottom = 2;
                    return list;
                }
                case ModItemKind.Space:
                {
                    var space = new VisualElement { pickingMode = PickingMode.Ignore };
                    return space;
                }
                default: return TextLabel(15, TextColor);
            }
        }

        private static void Round(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }

        private static Label TextLabel(int size, Color color)
        {
            var l = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            return l;
        }

        /// <summary>Lane B395: the title shows a fold mark and the body hides while collapsed. Called from layout and
        /// from a title click, so a click does not wait for the next layout.</summary>
        private static void ApplyFold(View v)
        {
            var w = v.Window;
            bool fold = w.Collapsible && w.Title.Length > 0;
            bool drag = w.Draggable && w.Title.Length > 0;
            v.Title.pickingMode = (fold || drag) ? PickingMode.Position : PickingMode.Ignore;
            v.Title.text = fold ? (w.Collapsed ? "> " : "v ") + w.Title : w.Title;
            v.Title.style.display = w.Title.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            v.Body.style.display = w.Collapsed ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // ---- API 31 (lane B432): zero-allocation title-bar drag -----------------------------------------------------

        private const float DragThresholdSq = 16f; // 4 px

        private Vector2 ToLayer(View v, Vector2 panelPos)
        {
            var layer = LayerFor(v.Window);
            if (layer == null) return panelPos;
            var origin = layer.worldBound.position;
            return new Vector2(panelPos.x - origin.x, panelPos.y - origin.y);
        }

        private void OnTitlePointerDown(View v, PointerDownEvent e)
        {
            var w = v.Window;
            if (e.button != 0 || w == null || (!w.Collapsible && !w.Draggable)) return;
            e.StopPropagation();
            if (!w.Draggable)
            {
                _host.ToggleFold(w);
                ApplyFold(v);
                return;
            }
            if (v.DragPointer != int.MinValue) return;
            v.DragPointer = e.pointerId;
            v.Dragging = false;
            v.DragPress = ToLayer(v, e.position);
            // Start from current visible offset (including any HUD-avoidance shift before first drag).
            if (!w.DragMoved && v.HasAppliedAvoid)
            {
                w.DragX = v.AppliedAvoidOffset.x;
                w.DragY = v.AppliedAvoidOffset.y;
            }
            v.DragStartOffset = new Vector2(w.DragX, w.DragY);
            v.Title.CapturePointer(e.pointerId);
        }

        private void OnTitlePointerMove(View v, PointerMoveEvent e)
        {
            if (e.pointerId != v.DragPointer || v.Window == null || !v.Window.Draggable) return;
            var local = ToLayer(v, e.position);
            var delta = local - v.DragPress;
            if (!v.Dragging)
            {
                if (delta.sqrMagnitude < DragThresholdSq) return;
                v.Dragging = true;
                v.Window.DragMoved = true;
            }
            ApplyClampedDrag(v, v.DragStartOffset.x + delta.x, v.DragStartOffset.y + delta.y);
        }

        private void OnTitlePointerEnd(View v, int pointerId, bool isUp)
        {
            if (pointerId != v.DragPointer) return;
            v.DragPointer = int.MinValue;
            if (v.Title.HasPointerCapture(pointerId)) v.Title.ReleasePointer(pointerId);
            var w = v.Window;
            if (w == null) { v.Dragging = false; return; }
            if (v.Dragging)
            {
                v.Dragging = false;
                _host.WindowMoved(w, w.DragX, w.DragY);
            }
            else if (isUp && w.Collapsible)
            {
                _host.ToggleFold(w);
                ApplyFold(v);
            }
        }

        private void ApplyClampedDrag(View v, float ox, float oy)
        {
            var w = v.Window;
            var layer = LayerFor(w);
            var ly = v.Root.layout;
            if (layer != null && layer.layout.width > 16f && layer.layout.height > 16f
                && !float.IsNaN(ly.width) && ly.width > 1f && ly.height > 1f)
            {
                const float inset = 8f;
                var baseRect = AnchoredBaseRect(w.Anchor, ly);
                var viewport = new Rect(inset, inset, Math.Max(0f, layer.layout.width - 2f * inset), Math.Max(0f, layer.layout.height - 2f * inset));
                var clamped = HudAvoidance.ClampToViewport(new Rect(baseRect.x + ox, baseRect.y + oy, baseRect.width, baseRect.height), viewport);
                ox = clamped.x - baseRect.x;
                oy = clamped.y - baseRect.y;
            }
            w.DragX = ox;
            w.DragY = oy;
            float lw = float.IsNaN(ly.width) ? 0f : ly.width;
            float lh = float.IsNaN(ly.height) ? 0f : ly.height;
            if (v.DragApplied
                && Mathf.Abs(ox - v.DragAppliedX) < 0.05f && Mathf.Abs(oy - v.DragAppliedY) < 0.05f
                && Mathf.Abs(lw - v.DragAppliedW) < 0.5f && Mathf.Abs(lh - v.DragAppliedH) < 0.5f)
                return;
            v.DragApplied = true;
            v.DragAppliedX = ox;
            v.DragAppliedY = oy;
            v.DragAppliedW = lw;
            v.DragAppliedH = lh;
            var t = AnchoredTranslate(w.Anchor, new Vector2(lw, lh), new Vector2(ox, oy));
            v.DragMoveSlot ^= 1;
            v.DragMoves[v.DragMoveSlot] = t;
            v.Root.style.translate = v.DragMoves[v.DragMoveSlot];
        }

        /// <summary>EditMode &amp; live self-tests: drags <paramref name="w"/> by <paramref name="dx"/>, <paramref name="dy"/>
        /// through the exact clamp + host <c>on_move</c> path.</summary>
        public bool DragWindowForTest(ModWindow w, float dx, float dy)
        {
            if (w == null || !w.Draggable || !_views.TryGetValue(w, out var v)) return false;
            float baseX = w.DragMoved ? w.DragX : (v.HasAppliedAvoid ? v.AppliedAvoidOffset.x : 0f);
            float baseY = w.DragMoved ? w.DragY : (v.HasAppliedAvoid ? v.AppliedAvoidOffset.y : 0f);
            w.DragMoved = true;
            ApplyClampedDrag(v, baseX + dx, baseY + dy);
            _host.WindowMoved(w, w.DragX, w.DragY);
            return true;
        }

        /// <summary>A click on an element: its index in the window found from the element (it may have moved).</summary>
        private void Clicked(ModWindow w, VisualElement e, int row)
        {
            if (!_views.TryGetValue(w, out var v)) return;
            int index = v.Items.IndexOf(e);
            if (index >= 0) _host.Click(w, index, row);
            if (_passwordActive) Ui.Instance?.NameEntry?.RestoreFocusAfterOverlayClick();
        }

        // ---- content -------------------------------------------------------------------------------------------------

        private void Content(View v)
        {
            var w = v.Window;
            w.Dirty = false;
            for (int i = 0; i < w.Count && i < v.Items.Count; i++)
            {
                var item = w.Items[i];
                if (!item.Dirty) continue;
                item.Dirty = false;
                var e = v.Items[i];
                switch (item.Kind)
                {
                    case ModItemKind.Text:
                    {
                        var l = (Label)e;
                        l.text = item.Text;
                        l.style.fontSize = item.Size > 0 ? item.Size : 15;
                        l.style.color = item.Color != 0 ? Rgba(item.Color) : TextColor;
                        l.style.unityFontStyleAndWeight = item.Bold ? FontStyle.Bold : FontStyle.Normal;
                        l.style.unityTextAlign = item.Align == 1 ? TextAnchor.UpperCenter : item.Align == 2 ? TextAnchor.UpperRight : TextAnchor.UpperLeft;
                        break;
                    }
                    case ModItemKind.Row:
                    {
                        var label = (Label)e[0];
                        var value = (Label)e[1];
                        label.text = item.Text;
                        value.text = item.Value;
                        bool blitz = w.Style == ModWindowStyle.Blitz;
                        int fs = item.Size > 0 ? item.Size : (blitz ? 13 : 15);
                        label.style.fontSize = fs;
                        value.style.fontSize = fs;
                        label.style.whiteSpace = blitz ? WhiteSpace.NoWrap : WhiteSpace.Normal;
                        value.style.whiteSpace = blitz ? WhiteSpace.NoWrap : WhiteSpace.Normal;
                        value.style.marginLeft = blitz ? 10 : 16;
                        e.EnableInClassList("blitz-card-row", blitz || item.Highlight);
                        e.EnableInClassList("blitz-card-on", item.Highlight);
                        if (blitz)
                        {
                            label.style.color = item.Highlight ? SelectedText : new StyleColor(new Color32(230, 238, 245, 255));
                            value.style.color = item.Color != 0 ? Rgba(item.Color) : new StyleColor(new Color32(255, 224, 133, 255));
                        }
                        else
                        {
                            label.style.color = item.Highlight ? SelectedText : Muted;
                            value.style.color = item.Color != 0 ? Rgba(item.Color) : TextColor;
                        }
                        label.style.unityFontStyleAndWeight = item.Highlight ? FontStyle.Bold : FontStyle.Normal;
                        value.style.unityFontStyleAndWeight = (item.Bold || item.Highlight) ? FontStyle.Bold : FontStyle.Normal;
                        break;
                    }
                    case ModItemKind.Bar:
                    {
                        var head = e[0];
                        ((Label)head[0]).text = item.Text;
                        ((Label)head[1]).text = item.Value;
                        head.style.display = item.Text.Length > 0 || item.Value.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                        var track = e[1];
                        track.style.height = item.Size > 0 ? item.Size : 5;
                        var fill = track[0];
                        fill.style.width = Length.Percent((float)(item.Number * 100));
                        fill.style.backgroundColor = item.Color != 0 ? Rgba(item.Color) : BarFill;
                        break;
                    }
                    case ModItemKind.Image:
                    {
                        var image = (Image)e;
                        var tex = Picture(item.ImagePath);
                        image.image = tex;
                        float h = item.Size > 0 ? item.Size : tex != null ? Mathf.Min(tex.height, 128) : 0;
                        float wdt = item.Width > 0 ? item.Width : tex != null && tex.height > 0 ? h * tex.width / tex.height : 0;
                        image.style.height = h;
                        image.style.width = wdt;
                        float margin = w.Bare ? 0f : 3f;
                        image.style.marginTop = margin;
                        image.style.marginBottom = margin;
                        break;
                    }
                    case ModItemKind.Button:
                    {
                        var b = (Button)e;
                        b.text = item.Text;
                        b.style.borderLeftColor = item.Color != 0 ? Rgba(item.Color) : Top;
                        break;
                    }
                    case ModItemKind.List: List(v, e, item); break;
                    case ModItemKind.Space: e.style.height = (float)item.Number; break;
                }
            }
        }

        private void List(View v, VisualElement list, ModItem item)
        {
            var w = v.Window;
            while (list.childCount > item.Rows.Count) list.RemoveAt(list.childCount - 1);
            while (list.childCount < item.Rows.Count)
            {
                int row = list.childCount + 1;
                var b = new Button { focusable = false };
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                b.style.marginLeft = 0; b.style.marginRight = 0; b.style.marginTop = 0; b.style.marginBottom = 0;
                b.style.paddingTop = 3; b.style.paddingBottom = 3; b.style.paddingLeft = 8;
                b.style.borderLeftWidth = 3; b.style.borderRightWidth = 0; b.style.borderTopWidth = 0;
                b.style.borderBottomWidth = 1; b.style.borderBottomColor = (Color)new Color32(52, 89, 96, 255);
                b.style.fontSize = 15;
                b.style.backgroundColor = new Color(0, 0, 0, 0);
                b.RegisterCallback<PointerEnterEvent>(_ => { if (b.userData is not true) b.style.backgroundColor = ButtonHover; });
                b.RegisterCallback<PointerLeaveEvent>(_ => { if (b.userData is not true) b.style.backgroundColor = new Color(0, 0, 0, 0); });
                b.clicked += () => Clicked(w, list, row);
                list.Add(b);
            }
            for (int i = 0; i < item.Rows.Count; i++)
            {
                var b = (Button)list[i];
                bool selected = item.Selected == i + 1;
                b.text = item.Rows[i];
                b.userData = selected;
                b.style.backgroundColor = selected ? Selected : new Color(0, 0, 0, 0);
                b.style.borderLeftColor = selected ? Gold : new Color(0, 0, 0, 0);
                b.style.color = selected ? SelectedText : TextColor;
            }
        }

        private Texture2D Picture(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            long stamp;
            try { stamp = File.GetLastWriteTimeUtc(path).Ticks; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
            string key = path + "|" + stamp;
            if (_images.TryGetValue(key, out var tex) && tex != null) return tex;
            byte[] png;
            try { png = File.ReadAllBytes(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
            if (png.Length > ModHost.ImageBytes || !ModHost.CheckPngHeader(png, png.Length, out _)) return null;
            tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "mod image", wrapMode = TextureWrapMode.Clamp };
            if (!ImageConversion.LoadImage(tex, png, true) || tex.width > ModHost.MaxImagePixels || tex.height > ModHost.MaxImagePixels) { UnityEngine.Object.Destroy(tex); return null; }
            // one picture per path: an edited file replaces the old one
            foreach (var k in new List<string>(_images.Keys))
                if (k.StartsWith(path + "|", StringComparison.Ordinal)) { UnityEngine.Object.Destroy(_images[k]); _images.Remove(k); }
            _images[key] = tex;
            return tex;
        }

        private static Color Rgba(uint c) => new Color32((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);

        // ---- following a battler ---------------------------------------------------------------------------------------

        private bool Follow(View v, Snapshot s, bool battle, ModHudView hudView)
        {
            // Lane B248 (the owner, 2026-12-10: "the monster's HP is off the top of the screen"): the window is kept whole
            // inside its layer. Lane B272 (the owner, 2026-12-13, maca02): hide when the battler is hidden by the battle
            // camera or off screen (OnScreen stays true for tall on-screen monsters whose head pokes past the top edge).
            var b = FindBattler(v.Window.Follow);
            if (b is not { OnScreen: true } at || v.Root.parent is not { } layer || layer.layout.width <= 0f)
            {
                HidePin(v);
                v.AvoidPlaced = false;
                v.AvoidOffset = default;
                return false;
            }
            float rootW = layer.layout.width, rootH = layer.layout.height, insetX = 0, insetY = 0;
            if (v.Window.Full == false && _safe.parent is { } root && root.layout.width > 0)
            {
                // the battler's place is a fraction of the whole screen: the safe layer is inset
                rootW = root.layout.width; rootH = root.layout.height;
                insetX = -_safe.layout.x; insetY = -_safe.layout.y;
            }
            if (v.Root.layout.width > 0f && v.Root.layout.height > 0f) { v.W = v.Root.layout.width; v.H = v.Root.layout.height; }

            // Lane B349: shared smooth keep-out avoidance against battle HUD, anchored mod windows, boss/fiend bars,
            // and earlier follow windows (zero allocations; skipped when the mod opted out with avoid_hud = false).
            int kc = 0;
            if (v.Window.AvoidHud)
            {
                _keepOuts.Clear();
                HudAvoidance.CollectChromeKeepOuts(layer, battle, includeMinimap: false, _keepOuts);
                CollectAnchoredKeepOuts(layer, _keepOuts);
                hudView?.CollectDrawnKeepOuts(layer, _keepOuts);
                for (int i = 0; i < _placedFollow.Count; i++)
                    _keepOuts.Add(new HudKeepOut(layer.WorldToLocal(_placedFollow[i]), HudAvoidDir.Vertical, screenEdge: false));
                kc = Math.Min(_keepOuts.Count, _keepOutArr.Length);
                for (int i = 0; i < kc; i++) _keepOutArr[i] = _keepOuts[i];
            }

            var p = FollowPlacement.Place(true, at.X * rootW + insetX + v.Window.X, at.Y * rootH + insetY + v.Window.Y,
                at.X + v.Window.X / rootW, at.Y + v.Window.Y / rootH, v.W, v.H, layer.layout.width, layer.layout.height,
                new ReadOnlySpan<HudKeepOut>(_keepOutArr, 0, kc), v.AvoidOffset, v.AvoidPlaced, _frameMotion, out Vector2 newOff);
            if (!p.Shown) { HidePin(v); v.AvoidPlaced = false; v.AvoidOffset = default; return false; }
            v.AvoidOffset = newOff;
            v.AvoidPlaced = true;
            if (v.W > 0f && v.H > 0f) _placedFollow.Add(layer.LocalToWorld(new Rect(p.X, p.Y, v.W, v.H)));

            // review B270: a translate, not left/top (see Layout): no layout pass and no new geometry as the battler moves
            var st = v.Root.style;
            var t = st.translate.value;
            if (st.translate.keyword != StyleKeyword.Undefined || Mathf.Abs(t.x.value - p.X) > 0.05f || Mathf.Abs(t.y.value - p.Y) > 0.05f)
                st.translate = new Translate(p.X, p.Y);
            PlacePin(v, p, layer);
            return true;
        }

        /// <summary>The mark beside a followed window whose battler is off the screen: at the window's edge toward it.</summary>
        private void PlacePin(View v, FollowPlacement p, VisualElement layer)
        {
            if (p.Marker == FollowPlacement.None) { HidePin(v); return; }
            if (v.Pin == null)
            {
                v.Pin = new TextElement { pickingMode = PickingMode.Ignore, name = "mod-follow-pin" };
                v.Pin.style.position = Position.Absolute;
                v.Pin.style.fontSize = 14;
                v.Pin.style.unityFontStyleAndWeight = FontStyle.Bold;
                v.Pin.style.color = Gold;
            }
            if (v.Pin.parent != layer) layer.Add(v.Pin);
            // a constant string a mark (char.ToString() would allocate one every frame a monster is off-screen)
            string mark = p.Marker switch
            {
                FollowPlacement.Up => "^", FollowPlacement.Down => "v", FollowPlacement.LeftMark => "<", _ => ">",
            };
            if (!ReferenceEquals(v.Pin.text, mark)) v.Pin.text = mark;
            float x, y;
            switch (p.Marker)
            {
                case FollowPlacement.Up: x = p.X + v.W * 0.5f - 4; y = p.Y - 15; break;
                case FollowPlacement.Down: x = p.X + v.W * 0.5f - 4; y = p.Y + v.H + 1; break;
                case FollowPlacement.LeftMark: x = p.X - 10; y = p.Y + v.H * 0.5f - 7; break;
                default: x = p.X + v.W + 1; y = p.Y + v.H * 0.5f - 7; break;
            }
            x = Mathf.Clamp(x, 0, Mathf.Max(0, layer.layout.width - 10));
            y = Mathf.Clamp(y, 0, Mathf.Max(0, layer.layout.height - 15));
            v.Pin.style.left = x;
            v.Pin.style.top = y;
            v.Pin.style.display = DisplayStyle.Flex;
        }

        private static void HidePin(View v)
        {
            if (v.Pin != null) v.Pin.style.display = DisplayStyle.None;
        }

        private ModBattler? FindBattler(int index)
        {
            var list = _host.State.Battlers;
            for (int i = 0; i < list.Count; i++) if (list[i].Index == index) return list[i];
            return null;
        }

        // ---- keys ---------------------------------------------------------------------------------------------------

        private void Keys()
        {
            if (_nameEntryOpen) return;
            if (_hover == null || !_hover.Shown || !_hover.Window.WantsKeys || Keyboard.current is not { } k) return;
            if (!k.anyKey.wasPressedThisFrame) return;
            var w = _hover.Window;
            foreach (var control in k.allKeys)
            {
                if (control == null || !control.wasPressedThisFrame) continue;
                if (control.keyCode == Key.Escape) continue;
                _host.WindowKey(w, control.keyCode.ToString());
                if (!_views.ContainsKey(w)) return;
            }
        }

        /// <summary>Where element <paramref name="index"/> of <paramref name="w"/> (row <paramref name="row"/> of a list,
        /// 1-based) is drawn, in screen pixels from the bottom left as the Input System counts them; false when it isn't
        /// drawn (for the self-test's clicks).</summary>
        internal bool ScreenPoint(ModWindow w, int index, int row, out Vector2 at)
        {
            at = default;
            if (!_views.TryGetValue(w, out var v) || !v.Shown || index < 0 || index >= v.Items.Count) return false;
            VisualElement e = v.Items[index];
            if (row > 0) { if (row > e.childCount) return false; e = e[row - 1]; }
            if (e.panel == null) return false;
            var bound = e.worldBound;
            var root = e.panel.visualTree.worldBound;
            if (bound.width < 1 || bound.height < 1 || root.width < 1 || root.height < 1) return false;
            at = new Vector2(bound.center.x * Screen.width / root.width, Screen.height - bound.center.y * Screen.height / root.height);
            return true;
        }

        /// <summary>What the game UI's panel picks at <paramref name="screen"/> (Input System pixels), for the self-test's
        /// failure line: the element's name and classes, or "(nothing)".</summary>
        internal string PickedAt(Vector2 screen)
        {
            if (_safe?.panel is not { } panel) return "(no panel)";
            var at = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            var hit = panel.Pick(at);
            if (hit == null) return $"(nothing at {at})";
            var b = new System.Text.StringBuilder();
            for (var e = hit; e != null && b.Length < 300; e = e.parent)
            {
                if (b.Length > 0) b.Append(" < ");
                b.Append(e.GetType().Name);
                if (!string.IsNullOrEmpty(e.name)) b.Append('#').Append(e.name);
                foreach (var c in e.GetClasses()) { b.Append('.').Append(c); break; }
            }
            return $"{b} at {at}";
        }

        /// <summary>The title a window shows now, or null when it isn't drawn (for the self-test).</summary>
        internal string Drawn(ModWindow w) => _views.TryGetValue(w, out var v) && v.Shown ? v.Title.text : null;

        /// <summary>True when <paramref name="w"/> is currently visible on screen.</summary>
        internal bool IsShown(ModWindow w) => _views.TryGetValue(w, out var v) && v.Shown;

        /// <summary>Live panel-space worldBound of a shown window, or null when hidden (for self-tests).</summary>
        internal Rect? WorldBoundOf(ModWindow w) => _views.TryGetValue(w, out var v) && v.Shown ? v.Root.worldBound : (Rect?)null;

        /// <summary>The pointer is over a window that takes it (click-to-move and the game leave the click alone).</summary>
        internal bool PointerOver => _hover != null && _hover.Shown && (_hover.Window.Interactive || _hover.Window.Collapsible || _hover.Window.Draggable);

        private void SyncHover() => ModKeys.PointerOverWindow = PointerOver;

        internal void Dispose()
        {
            foreach (var v in _views.Values) v.Root.RemoveFromHierarchy();
            _views.Clear();
            _full?.RemoveFromHierarchy();
            _safe?.RemoveFromHierarchy();
            _overPassword?.RemoveFromHierarchy();
            _overSphere?.RemoveFromHierarchy();
            _full = _safe = _overPassword = _overSphere = null;
            foreach (var t in _images.Values) if (t != null) UnityEngine.Object.Destroy(t);
            _images.Clear();
            _hover = null;
            ModKeys.PointerOverWindow = false;
        }
    }

    /// <summary>Window visibility rules (public so EditMode tests check them without a panel).</summary>
    public static class ModWindowVisibility
    {
        /// <summary>
        /// True when a window with <paramref name="show"/> should be visible this frame.
        /// While <paramref name="nameEntryOpen"/> is true, only windows with <see cref="ModShow.Password"/> show,
        /// and only on the airship password screen (<paramref name="passwordOpen"/>), never during character/aeon rename.
        /// While the compilation sphere's own screen is up (<paramref name="sphereOpen"/>, API 18), only windows with
        /// <see cref="ModShow.Sphere"/> show (lane B365).
        /// </summary>
        public static bool ShouldShow(ModShow show, bool baseHidden, bool nameEntryOpen, bool passwordOpen, bool battle, bool gameMenu,
            bool sphereOpen = false)
        {
            if (baseHidden) return false;
            if (sphereOpen) return (show & ModShow.Sphere) != 0;
            if (nameEntryOpen) return passwordOpen && (show & ModShow.Password) != 0;
            return gameMenu ? (show & ModShow.Menus) != 0 : battle ? (show & ModShow.Battle) != 0 : (show & ModShow.Field) != 0;
        }
    }

    /// <summary>The frame of a mod window (lane B291: public so EditMode can check it without a panel).</summary>
    public static class ModWindowFrame
    {
        /// <summary>A window's frame: bare (no panel), blitz-card look (API 21, Remastered + Classic), or padded <c>ui-panel</c>.</summary>
        public static void Apply(VisualElement root, bool bare, float width, ModWindowStyle style = ModWindowStyle.Default, bool classic = false)
        {
            var st = root.style;
            var auto = new StyleLength(StyleKeyword.Auto);
            st.width = width > 0 ? new StyleLength(width) : auto;
            if (bare)
            {
                root.RemoveFromClassList("ui-panel");
                root.RemoveFromClassList("blitz-card");
                root.RemoveFromClassList("blitz-card-classic");
                st.backgroundColor = Color.clear;
                st.paddingLeft = 0; st.paddingRight = 0; st.paddingTop = 0; st.paddingBottom = 0;
                st.minWidth = auto;
                // review B270: the ui-panel class's own limit, kept without the class
                st.maxWidth = Length.Percent(92);
                st.alignItems = Align.Center;
            }
            else if (style == ModWindowStyle.Blitz)
            {
                root.RemoveFromClassList("ui-panel");
                root.AddToClassList("blitz-card");
                root.EnableInClassList("blitz-card-classic", classic);
                st.backgroundColor = new StyleColor(StyleKeyword.Null);
                st.paddingLeft = 10; st.paddingRight = 10; st.paddingTop = 6; st.paddingBottom = 8;
                st.minWidth = width > 0 ? auto : new StyleLength(170);
                st.maxWidth = new StyleLength(StyleKeyword.Null);
                st.alignItems = new StyleEnum<Align>(StyleKeyword.Null);
            }
            else
            {
                root.RemoveFromClassList("blitz-card");
                root.RemoveFromClassList("blitz-card-classic");
                root.AddToClassList("ui-panel");
                if (classic)
                {
                    st.backgroundColor = new Color(0f, 0f, 0f, 0.78f);
                    st.borderTopColor = st.borderBottomColor = st.borderLeftColor = st.borderRightColor = new Color(1f, 1f, 1f, 0.65f);
                    st.borderTopWidth = st.borderBottomWidth = st.borderLeftWidth = st.borderRightWidth = 1f;
                    st.borderTopLeftRadius = st.borderTopRightRadius = st.borderBottomLeftRadius = st.borderBottomRightRadius = 0f;
                }
                else
                {
                    st.backgroundColor = ModWindows.Back;
                    st.borderTopColor = st.borderBottomColor = st.borderLeftColor = st.borderRightColor = new StyleColor(StyleKeyword.Null);
                    st.borderTopWidth = st.borderBottomWidth = st.borderLeftWidth = st.borderRightWidth = new StyleFloat(StyleKeyword.Null);
                    st.borderTopLeftRadius = st.borderTopRightRadius = st.borderBottomLeftRadius = st.borderBottomRightRadius = new StyleLength(StyleKeyword.Null);
                }
                st.paddingLeft = 14; st.paddingRight = 14; st.paddingTop = 8; st.paddingBottom = 10;
                st.minWidth = width > 0 ? auto : new StyleLength(160);
                st.maxWidth = new StyleLength(StyleKeyword.Null);
                // lane B291: unset (the default stretch); Auto lays children out as flex-end, so a window wider than its
                // contents (min-width 160) drew them against its right edge
                st.alignItems = new StyleEnum<Align>(StyleKeyword.Null);
            }
        }

        /// <summary>A bar's head: <paramref name="label"/> at the left, <paramref name="value"/> at the right.</summary>
        public static VisualElement BarHead(Label label, Label value)
        {
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.style.flexDirection = FlexDirection.Row;
            head.style.justifyContent = Justify.SpaceBetween;
            head.Add(label);
            // review B291: a gap, as a row's value has, so a window whose label and value fill it doesn't draw them
            // touching ("Gold Element1200 / 1200")
            value.style.marginLeft = 12;
            head.Add(value);
            return head;
        }
    }
}
