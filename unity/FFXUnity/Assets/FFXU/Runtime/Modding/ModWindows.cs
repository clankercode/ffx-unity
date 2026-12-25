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
    public sealed partial class ModWindows
    {
        internal static readonly Color Back = new Color32(13, 36, 45, 255), BackOpaque = new Color32(13, 36, 45, 255), Edge = new Color32(66, 106, 112, 255),
            Top = new Color32(132, 200, 186, 255), TitleColor = new Color32(177, 220, 204, 255),
            TextColor = new Color32(244, 245, 236, 255), Muted = new Color32(163, 173, 174, 255),
            BarBack = new Color32(42, 74, 82, 255), BarFill = new Color32(132, 200, 186, 255),
            Selected = new Color32(33, 70, 77, 255), SelectedText = new Color32(255, 225, 170, 255), Gold = new Color32(243, 199, 135, 255),
            ButtonBack = new Color32(30, 62, 70, 255), ButtonHover = new Color32(39, 83, 91, 255);

        private sealed class View
        {
            internal ModWindow Window;
            internal VisualElement Root, Body;
            /// <summary>Round 3 (lead): a max_height window's body scrolls inside the cap — this wraps
            /// <see cref="Body"/> when the window has one; null for plain windows (no behaviour change).</summary>
            internal ScrollView BodyScroll;
            /// <summary>Lane B506 (API 50): whether the body was swapped to a scroll view (a resizable window's
            /// one). The body element itself is then the scroll's content container — a plain VisualElement — so
            /// the type cannot be tested again; the swap state lives here.</summary>
            internal bool BodyIsScroll;
            internal Label Title;
            /// <summary>Lane B460: the title's fold mark (a drawn chevron in a fixed box, so the words never move).</summary>
            internal FoldMark.Mark FoldMark;
            internal WindowDrag.Controller Drag;
            /// <summary>Lane B506 (API 50): the resize grip of a resizable window and its controller.</summary>
            internal VisualElement Grip;
            /// <summary>Lane B610: the corner the grip was last put in (<see cref="PlaceGrip"/>; 0 none yet).</summary>
            internal int GripCorner;
            internal WindowResize.Controller Resize;
            /// <summary>Lane B422 (API 35): the [×] of a closable window, made when the window first is one.</summary>
            internal Button Close;
            /// <summary>Lane B422: a table built this frame measures its text once more the next frame (styles resolve with the first layout).</summary>
            internal bool Remeasure;
            internal readonly List<VisualElement> Items = new List<VisualElement>();
            internal readonly List<ModItemKind> Kinds = new List<ModItemKind>();
            internal readonly List<int> CardScrollVersions = new List<int>();
            /// <summary>API 48 (lane B464): one flow renderer a flow item, kept beside the others (null elsewhere).</summary>
            internal readonly List<FlowView> FlowViews = new List<FlowView>();
            internal bool Shown;
            internal bool FrameClassic;
            /// <summary>Lead review B422: the frame was last applied opaque (on the Esc menu's layer).</summary>
            internal bool FrameOpaque;
            /// <summary>Lane B248: the mark beside a window that follows a battler which is off the screen.</summary>
            internal TextElement Pin;
            /// <summary>The window's size when it was last laid out (0 before the first layout).</summary>
            internal float W, H;
            /// <summary>Lane B421: last layer and window sizes used to clamp a dragged or max-height window (re-clamps on UI scale / aspect / content growth).</summary>
            internal Vector2 ClampedLayerSize;
            internal Vector2 ClampedWinSize;
            /// <summary>Lane B349: temporally eased avoidance offset in the parent layer's local coordinates.</summary>
            internal Vector2 AvoidOffset;
            internal Vector2 AppliedAvoidOffset;
            internal Vector2 AvoidLayerSize;
            internal bool AvoidPlaced;
            internal bool HasAppliedAvoid;
            internal Rect PlacedLocal;
            /// <summary>B464 review: the cascade offset walked to when the stepped window would cover a title bar
            /// (<see cref="ClearOfTitleBars"/>), and what it was computed from.</summary>
            internal Vector2 CascadeOff;
            internal uint CascadeSig;
            internal bool CascadeCached;
            /// <summary>B464 review: the window's size its anchor translate was last written for (0 before the first layout).</summary>
            internal Vector2 AnchoredSize;
            /// <summary>Lane B400: warned once about drawing wholly off-screen (until it is back on-screen).</summary>
            internal bool OffScreenWarned;
            /// <summary>Lane B526: the last place the minimap put this window (layer-local, before X/Y offsets).</summary>
            internal Vector2 UnderMinimapMemory;
            internal bool HasUnderMinimapMemory;
            /// <summary>B464 review: the list item (1-based; 0 none) whose selected row is to be scrolled into view once its
            /// layout is done, with the selection (and the list it is in) that was last brought into view.</summary>
            internal int RevealList;
            internal int RevealRow, RevealRowList = -1;
            /// <summary>B464 review: the window has a list or a chart, which is given the room the rest of its body leaves it
            /// (<see cref="FitRoomItems"/>); set with its items.</summary>
            internal bool HasRoomItem;
            /// <summary>B523 review: how tall the HUD lets this window be while a bottom-anchored piece of it (the battle's
            /// party panel) stands under the window's columns (<see cref="UpdateRoomCap"/>): what fits between the screen's
            /// top and that panel.</summary>
            internal float RoomCap;
            /// <summary>Whether <see cref="RoomCap"/> is on: false while no HUD piece stands under the window, or while the
            /// window fits in the room as it is.</summary>
            internal bool HasRoomCap;

            // ---- API 66 (ModWindows.Api66.cs) ----
            /// <summary>The look it was last drawn in; null for a window of an older mod, which has the colours below.</summary>
            internal ModUiLook Look;
            /// <summary>The elements of each item, and the same beside <see cref="Items"/>.</summary>
            internal readonly Dictionary<ModItem, Part> PartOf = new Dictionary<ModItem, Part>();
            internal readonly List<Part> Parts = new List<Part>();
            internal int Pass;
            /// <summary>For how many frames more the label columns are measured.</summary>
            internal int MeasureLabels;
            /// <summary>API 66: the width of the layer it was last laid out in as wide as what it holds; 0 for a window of a width.</summary>
            internal float FreeRoom;
            /// <summary>The lists whose picked row is new, and the frames until they are laid out.</summary>
            internal readonly List<Part> Reveals = new List<Part>();
            internal int RevealIn;
            /// <summary>The item the pointer is on, and the element of it.</summary>
            internal Part Over;
            internal VisualElement OverElement;
        }

        private static readonly Color CardBack = new Color32(19, 48, 58, 220),
            CardHighlightBack = new Color32(36, 67, 68, 235),
            CardSelectedBack = new Color32(33, 70, 77, 245),
            CardBorder = new Color32(58, 96, 104, 210),
            ChipBack = new Color32(25, 58, 68, 230),
            ChipMutedBack = new Color32(20, 38, 46, 175),
            ChipBorder = new Color32(84, 146, 148, 210),
            ChipMutedBorder = new Color32(72, 86, 92, 160),
            SectionBack = new Color32(24, 54, 64, 225),
            SectionDisabledBack = new Color32(22, 36, 42, 175),
            TabBack = new Color32(22, 50, 58, 225),
            TabActiveBack = new Color32(39, 83, 91, 245),
            TabDisabledBack = new Color32(20, 34, 40, 165);

        private readonly ModHost _host;
        private readonly Dictionary<ModWindow, View> _views = new Dictionary<ModWindow, View>();
        private readonly List<ModWindow> _gone = new List<ModWindow>();
        private readonly Dictionary<string, Texture2D> _images = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private readonly List<HudKeepOut> _keepOuts = new List<HudKeepOut>(32);
        private readonly HudKeepOut[] _keepOutArr = new HudKeepOut[32];
        /// <summary>EditMode tests: keep-outs standing in for the game's HUD (a battle's party panel, say), in the attached
        /// layer's local pixels, read by the windows that keep out of the HUD's way. Null in the game.</summary>
        public List<HudKeepOut> KeepOutsForTest;
        private readonly List<Rect> _placedAnchored = new List<Rect>(8);
        private readonly Rect[] _cascadeHolders = new Rect[CascadeMaxHolders];
        private readonly List<Rect> _placedFollow = new List<Rect>(16);
        private readonly float[] _colWidths = new float[ModHost.MaxTableColumns];
        private VisualElement _safe, _full, _overPassword, _overSphere, _overPc, _overHud, _overHudFull;
        private int _version = -1;
        private bool _hidden, _nameEntryOpen, _passwordOpen, _passwordActive, _sphereOpen, _sphereActive, _classic, _testAttached;
        private bool _pcOpen, _pcOtherHidden, _pcActive;
        private bool _overHudOn;
        private View _hover, _draggingView;
        private double _lastNow = double.NaN;
        private float _frameMotion = 1f;
        private int _anchoredShown;

        /// <summary>The windows shown now (for the self-test).</summary>
        internal int Shown { get; private set; }

        public ModWindows(ModHost host) { _host = host; _texts = new ModTextFields(host); }

        /// <summary>API 58 (lane B597): the windows' text fields.</summary>
        private readonly ModTextFields _texts;
        internal ModTextFields TextsForTest => _texts;
        /// <summary>EditMode tests: the name and password screen (they have no <see cref="Ui.Instance"/>).</summary>
        internal NameEntryView NameEntryForTest;
        private NameEntryView NameEntry => NameEntryForTest ?? Ui.Instance?.NameEntry;
        /// <summary>One of the fields had the keys: over the password screen its own box gets them back afterwards.</summary>
        private bool _nameEntryOwed;

        /// <summary>A click on a window beside the password screen leaves the keys with the screen's box, unless a text
        /// field of a window has them.</summary>
        private void KeepNameEntryKeys()
        {
            // (not to a screen under a question the click just asked: it gets them back when that is over)
            if (_passwordActive && _texts.Focused == null && !ModKeys.QuestionHasKeys) NameEntry?.RestoreFocusAfterOverlayClick();
        }

        /// <summary>After the fields' own tick: the field over the password screen let go, so the screen's box types again.</summary>
        private void ReturnNameEntryKeys()
        {
            if (_texts.Focused != null) { _nameEntryOwed = true; return; }
            if (!_passwordOpen) _nameEntryOwed = false;
            // not while something else types (the bug report's box): then it gets them once that is done
            if (!_nameEntryOwed || !_passwordActive || !FfxuKeys.ScreenInputFree()) return;
            _nameEntryOwed = false;
            NameEntry?.RestoreFocusAfterOverlayClick();
        }

        internal bool Has(ModWindow w) => _views.ContainsKey(w);

        /// <summary>EditMode tests: attaches directly to a test layer without a live UIDocument.</summary>
        public void AttachForTest(VisualElement layer, VisualElement pcLayer = null)
        {
            _safe = _full = layer;
            _overPc = pcLayer;
            _testAttached = layer != null;
        }

        /// <summary>EditMode tests: the root VisualElement of <paramref name="w"/>, if built.</summary>
        public VisualElement RootOfForTest(ModWindow w) => _views.TryGetValue(w, out var v) ? v.Root : null;

        /// <summary>EditMode tests (API 48): how often a flow item's kept boxes were restyled for a new path.</summary>
        public int FlowRedrawsForTest(ModWindow w)
        {
            if (!_views.TryGetValue(w, out var v)) return 0;
            foreach (var f in v.FlowViews) if (f != null) return f.Redraws;
            return 0;
        }

        /// <summary>EditMode tests and the live self-test (API 48): a click on one node of a flow item, as the player's pointer would make it.</summary>
        public void ClickFlowNodeForTest(ModWindow w, int index, string nodeId)
        {
            if (!_views.TryGetValue(w, out var v) || index < 0 || index >= v.FlowViews.Count) return;
            v.FlowViews[index]?.ClickNode(nodeId);
}

        /// <summary>EditMode tests: feed the place a minimap at local (<paramref name="x"/>, <paramref name="y"/>) would give.</summary>
        public void PlaceUnderMinimapForTest(ModWindow w, float x, float y)
        {
            if (_views.TryGetValue(w, out var v)) { v.UnderMinimapMemory = new Vector2(x, y + UnderGap); v.HasUnderMinimapMemory = true; }
        }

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
            // Lane B422 (API 35): "pc_menu" windows over FFXU's Esc menu: a front layer, placed right above the menu's own
            // layer each frame while one shows (that layer may not exist yet here)
            _overPc = new VisualElement { name = UiOrder.PcOverlayLayerName, pickingMode = PickingMode.Ignore };
            SafeArea.Attach(_overPc, root);
            UiOrder.AddFront(root, _overPc);
            // B464 review: in battle, a window the player is working in (it has things to click) draws over the battle HUD:
            // the party panel used to paint over the rule editor's buttons. Out of battle no window is put there.
            CreateOverHud(root);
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

        /// <summary>
        /// Lane B422 (API 35), each frame: FFXU's Esc menu is open (<paramref name="open"/>) and whether another screen that
        /// hides mod windows is up (<paramref name="otherHidden"/>: a movie, the map, a save screen, the game's own Esc menu).
        /// With the menu alone, "pc_menu" windows show over it, on their own layer. Public for the tests.
        /// </summary>
        public void SetPcMenu(bool open, bool otherHidden)
        {
            _pcOpen = open;
            _pcOtherHidden = otherHidden;
        }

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
            _texts.Now = now;
            _texts.BeginMoves(); // lane B597: a window moved in the tree keeps its typed-in field's focus
            UnderMinimapRoom(s);
            _hidden = hidden || (_nameEntryOpen && !_passwordOpen);
            _passwordActive = _passwordOpen && !hidden;
            _sphereActive = _sphereOpen && !hidden;
            // Lane B422 (API 35): over FFXU's Esc menu alone (the pc layer sits right above the menu's own layer)
            _pcActive = _pcOpen && !_pcOtherHidden && !_nameEntryOpen && !_sphereOpen;
            if (_pcActive && _overPc != null && Ui.Instance?.Pause?.Layer is { } pauseLayer) UiOrder.PlaceAfter(_overPc, pauseLayer);
            // B464 review: over the battle HUD in battle only (the results and the field's menus keep painting over mod windows)
            _overHudOn = battle && (_overHud != null || MakeOverHudForTest());
            if (_overHudOn) UiOrder.PlaceOverGameUi(_overHudFull, _overHud);
            if (_sphereActive && _overSphere != null) UiOrder.PlaceUnderFront(_overSphere);
            if (_passwordActive && _overPassword != null && Ui.Instance?.NameEntry?.Layer is { } neLayer)
                UiOrder.PlaceAfter(_overPassword, neLayer);
            double dt = 0.0;
            if (!double.IsNaN(_lastNow)) dt = paused ? 0.0 : Math.Max(0.0, Math.Min(0.25, now - _lastNow));
            _lastNow = now;
            _frameMotion = HudAvoidance.EaseAlpha(dt);

            if (_version != _host.WindowsVersion) Relist();
            _classic = FFXU.Runtime.Looks.LiveLook.Classic;
            StepHeld(now);
            int shown = 0;
            _placedAnchored.Clear();
            var windows = _host.Windows;
            for (int i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                if (w.Follow >= 0 || !_views.TryGetValue(w, out var v)) continue;
                bool want = ModWindowVisibility.ShouldShow(w.Show, hidden, _nameEntryOpen, _passwordOpen, battle, gameMenu, _sphereActive, _pcActive, _pcOtherHidden);
                if (want)
                {
                    var targetLayer = LayerFor(w);
                    if (v.Root.parent != targetLayer) targetLayer.Add(v.Root);
                    bool opaque = targetLayer == _overPc;
                    if (!w.Bare && (v.FrameClassic != _classic || v.FrameOpaque != opaque) && !w.LayoutDirty)
                    {
                        ModWindowFrame.Apply(v.Root, w.Bare, w.CurrentWidth, w.Style, _classic, opaque, w.Collapsed);
                        v.FrameClassic = _classic;
                        v.FrameOpaque = opaque;
                    }
                }
                if (want) Look66(v);
                if (want && w.LayoutDirty) Layout(v);
                if (want && w.Dirty) Content(v);
                if (want && w.Modern) Settle66(v);
                // B464 review: a list drawn last frame has its layout now: its selected row is brought into view
                if (want && v.RevealList > 0 && !w.LayoutDirty && !w.Dirty) { int list = v.RevealList - 1; v.RevealList = 0; RevealSelected(v, list); }
                if (v.Remeasure)
                {
                    // Lane B422: a table built this frame measured its text before its styles were resolved: once more, next frame
                    v.Remeasure = false;
                    for (int ti = 0; ti < w.Items.Count; ti++)
                        if (w.Items[ti].Kind == ModItemKind.Table) { w.Items[ti].Dirty = true; w.Dirty = true; }
                }
                if (want && w.Anchor == ModAnchor.UnderMinimap && !w.HasDragPos) UnderMinimap(v); // lane B610: a dragged one is the player's
                if (want && w.Resizable) PlaceGrip(v);
                if (want != v.Shown)
                {
                    v.Shown = want;
                    v.Root.style.display = want ? DisplayStyle.Flex : DisplayStyle.None;
                    if (!want)
                    {
                        v.Drag?.Cancel();
                        if (_draggingView == v) _draggingView = null;
                        v.AvoidPlaced = false; v.AvoidOffset = default; v.HasAppliedAvoid = false; v.AppliedAvoidOffset = default; v.PlacedLocal = default;
                        // B464 review: a cascade step is where the window was put beside a neighbour, not where it sits.
                        // Hidden, it is back on its anchor: shown again as the first of its anchor (the neighbour closed
                        // meanwhile), it must not keep the old step. (A dragged window keeps its corner, without the move the
                        // HUD's keep-out gave it there: shown again, it is moved clear afresh.)
                        v.Root.style.translate = w.HasDragPos ? new Translate(0f, 0f) : AnchoredTranslate(w.Anchor, Vector2.zero, Vector2.zero);
                        if (!w.HasDragPos) v.AnchoredSize = v.Root.layout.size;
                        v.CascadeCached = false;
                    }
                    SyncHover();
                }
                if (want)
                {
                    if (w.HasDragPos || w.MaxHeight > 0f || w.HasSize || v.HasRoomCap) ClampDraggedOrHeight(v);
                    // B464 review: a list or a chart takes the room the rest of the window's first screen leaves it
                    if (v.HasRoomItem) FitRoomItems(v);
                    // B523 review: from its anchor and from the corner the player dragged it to alike. Before, a dragged one
                    // was left anywhere, the party panel included (the lead's still after a drag).
                    if (w.AvoidHud)
                    {
                        AvoidAnchored(v, battle);
                        WarnOffScreen(v);
                    }
                    else if (!w.HasDragPos && CascadeAnchored(v, i, out var placedLocal))
                    {
                        var layer = LayerFor(w);
                        if (layer != null) _placedAnchored.Add(layer.LocalToWorld(placedLocal));
                    }
                    else
                    {
                        var wb = v.Root.worldBound;
                        if (wb.width > 1f && wb.height > 1f) _placedAnchored.Add(wb);
                        WarnOffScreen(v);
                    }
                    if (!w.HasDragPos) ReAnchor(v);
                    shown++;
                }
            }
            _anchoredShown = shown;
            _texts.EndMoves();
        }

        /// <summary>
        /// Lane B349 pass 2 (after <see cref="ModHudView"/>): places battler-following windows (<c>ronso-hint</c>,
        /// <c>encounters</c> HP bars, user follow windows), smoothly avoiding battle HUD, anchored mod windows,
        /// <see cref="ModHudView"/> boss/fiend bars, and earlier follow windows.
        /// </summary>
        internal void TickFollow(Snapshot s, bool hidden, bool battle, bool gameMenu, ModHudView hudView)
        {
            if (!Attach()) return;
            _texts.BeginMoves();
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
                    bool opaque = targetLayer == _overPc;
                    if (!w.Bare && (v.FrameClassic != _classic || v.FrameOpaque != opaque) && !w.LayoutDirty)
                    {
                        ModWindowFrame.Apply(v.Root, w.Bare, w.CurrentWidth, w.Style, _classic, opaque, w.Collapsed);
                        v.FrameClassic = _classic;
                        v.FrameOpaque = opaque;
                    }
                }
                if (want) Look66(v);
                if (want && w.LayoutDirty) Layout(v);
                if (want && w.Dirty) Content(v);
                if (want && w.Modern) Settle66(v);
                // B464 review: the same for a window that follows a battler
                if (want && v.HasRoomItem) FitRoomItems(v);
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
            _texts.EndMoves();
            _texts.Settle(this);
            ReturnNameEntryKeys();
            Keys();
            GamepadScroll();
            Help66();
            ModKeys.WindowKeys = _readKeys ??= ReadKeys;
        }

        private VisualElement LayerFor(ModWindow w) =>
            _pcActive && _overPc != null && (w.Show & ModShow.PcMenu) != 0 ? _overPc
            : _sphereActive && _overSphere != null && (w.Show & ModShow.Sphere) != 0 ? _overSphere
            : _passwordActive && _overPassword != null && (w.Show & ModShow.Password) != 0 ? _overPassword
            : OverHudLayerFor(w) ?? (w.Full ? _full : _safe);

        /// <summary>B464 review: the layer over the battle HUD for a mod window the player is working in, in battle; null for
        /// every other window and out of battle (those sit under the game's UI, where Scan, the battle HUD and the game's
        /// menus paint over them, as UiOrderTests pins).</summary>
        private VisualElement OverHudLayerFor(ModWindow w) =>
            _overHudOn && PlayerWorksIn(w) ? (w.Full && _overHudFull != null ? _overHudFull : _overHud) : null;

        /// <summary>B464 review: a framed, screen-anchored window with something to click in it (a button, a list with
        /// <c>on_select</c>, a tab): one the player opens to work in, not a counter or a bar that merely sits on the HUD.
        /// A window that asks <c>avoid_hud</c> stays under the HUD as well: it has said the HUD comes first (the first
        /// still of a battle with this layer had the autobattle panel's quick rules over the party's HP and MP).</summary>
        private static bool PlayerWorksIn(ModWindow w)
        {
            if (w.Follow < 0 && w.Layer != ModWindowLayer.Host) return w.Layer == ModWindowLayer.Over; // API 66: its mod says
            if (w.Follow >= 0 || w.Bare || !w.Interactive || w.AvoidHud) return false;
            for (int i = 0; i < w.Count; i++)
                if (w.Items[i].Handler != null || w.Items[i].Kind is ModItemKind.TextInput or ModItemKind.Checkbox or ModItemKind.Choice or ModItemKind.Number) return true;
            return false;
        }

        /// <summary>The two layers over the battle HUD (<see cref="UiOrder.OverHudFullLayerName"/>, then
        /// <see cref="UiOrder.OverHudLayerName"/>), placed over the game's UI tier. They hold nothing out of battle.</summary>
        private void CreateOverHud(VisualElement root)
        {
            _overHudFull = new VisualElement { name = UiOrder.OverHudFullLayerName, pickingMode = PickingMode.Ignore };
            _overHudFull.style.position = Position.Absolute;
            _overHudFull.style.left = 0; _overHudFull.style.top = 0; _overHudFull.style.right = 0; _overHudFull.style.bottom = 0;
            root.Add(_overHudFull);
            _overHud = new VisualElement { name = UiOrder.OverHudLayerName, pickingMode = PickingMode.Ignore };
            SafeArea.Attach(_overHud, root);
            UiOrder.PlaceOverGameUi(_overHudFull, _overHud);
        }

        /// <summary>An EditMode test that attaches its layer to a root built like the game's gets the same layers over the
        /// battle HUD as the game's root gets; a test layer that stands alone gets none (its windows stay where they were).</summary>
        private bool MakeOverHudForTest()
        {
            if (!_testAttached || _safe == null || !(_safe.parent is { } root) || _safe.panel != null) return false;
            CreateOverHud(root);
            return true;
        }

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

        /// <summary>
        /// B464 review: a centred window is moved back by half its own size, and UI Toolkit works a percent translate out
        /// against the size the window had when it last placed the window on the screen. A change of size on its own (rows
        /// given to a list, a rule deleted, the height cap put on a layout late) does not make it do that again: in the live
        /// player a window that grew from 6 rows to 96 kept the top edge the small window had and ran 165 px off the bottom
        /// of the screen (.scratch/autobattle-editor/still/grow-before/grow-at-22.png). So each frame a window on a centre anchor has
        /// its laid-out size compared with the one its translate was written for; changed, the translate is written again in
        /// pixels. At most one frame stands between the two. Windows the player dragged are where they put them.
        /// </summary>
        private void ReAnchor(View v)
        {
            var w = v.Window;
            if (w.Anchor == ModAnchor.UnderMinimap) return;
            int col = (int)w.Anchor % 3, row = (int)w.Anchor / 3;
            if (col != 1 && row != 1) return;
            var size = v.Root.layout.size;
            if (float.IsNaN(size.x) || float.IsNaN(size.y) || size.x <= 1f || size.y <= 1f) return;
            if (Mathf.Abs(size.x - v.AnchoredSize.x) < 0.01f && Mathf.Abs(size.y - v.AnchoredSize.y) < 0.01f) return;
            Vector2 off = v.HasAppliedAvoid ? v.AppliedAvoidOffset : Vector2.zero;
            v.Root.style.translate = new Translate(
                col == 1 ? new Length(-size.x * 0.5f + off.x) : new Length(off.x),
                row == 1 ? new Length(-size.y * 0.5f + off.y) : new Length(off.y));
            v.AnchoredSize = size;
        }

        /// <summary>How far a later window on a taken anchor steps, in UI pixels: more than a title bar (title 16 px +
        /// its 4 px gap + 8 px of top padding) plus the [×], so the window behind keeps both on show (B464).</summary>
        private const float CascadeStep = 40f;

        /// <summary>The top of a framed window that holds its title and its [×] (title 16 px + its 4 px gap + 8 px of top
        /// padding): what a later window on the same anchor must leave on show.</summary>
        internal const float TitleBand = 28f;

        /// <summary>How many windows behind one cascading window are kept to a tick (more on one anchor is not a case anyone lays out).</summary>
        private const int CascadeMaxHolders = 16;

        /// <summary>Room the walk (<see cref="ClearOfTitleBars"/>) leaves between the window and a title bar it came past:
        /// a window this close to one counts as on it, so two windows of a stack end apart, not edge to edge.</summary>
        private const float CascadeGap = 8f;

        /// <summary>
        /// Lane B464: a newly opened window must not land on one that already holds its anchor. The first window
        /// keeps the anchor. Each later one steps toward the free side of the screen (right and down, or inward
        /// from a right or bottom edge), and the step is clamped so the window stays in the layer. A window the
        /// player has dragged is left where they put it, and does not count as holding the anchor. Lane B610: neither does
        /// one that <c>x</c> and <c>y</c> put beside this one: only a window this one would lie on, at that one's own place or
        /// where its step took it. Not the <c>avoid_hud</c> opt-in: every anchored window does this.
        /// Review: when that step, clamped, would cover the title bar of a window it steps from, the window walks
        /// along x instead (<see cref="ClearOfTitleBars"/>).
        /// </summary>
        private bool CascadeAnchored(View v, int index, out Rect placedLocal)
        {
            placedLocal = default;
            var w = v.Window;
            if (w.HasDragPos) return false;
            int taken = 0, holders = 0;
            var own = AnchoredBaseRect(w.Anchor, v.Root.layout);
            var windows = _host.Windows;
            for (int j = 0; j < index; j++)
            {
                var o = windows[j];
                if (o.Follow >= 0 || o.HasDragPos || o.Anchor != w.Anchor) continue;
                if (!_views.TryGetValue(o, out var ov) || !ov.Shown) continue;
                var held = HeldRect(o, ov);
                if (holders < CascadeMaxHolders && held.width > 1f && held.height > 1f) _cascadeHolders[holders++] = held;
                // where it stands, and where it would without its own step: windows lower than a step that share one place
                // each go a step further than the one before
                if (HudAvoidance.Intersects(own, held) || HudAvoidance.Intersects(own, AnchoredBaseRect(o.Anchor, ov.Root.layout))) taken++;
            }
            if (taken == 0)
            {
                if (v.HasAppliedAvoid)
                {
                    var ly0 = v.Root.layout;
                    if (ly0.width > 1f && ly0.height > 1f)
                        v.Root.style.translate = AnchoredTranslate(w.Anchor, new Vector2(ly0.width, ly0.height), Vector2.zero);
                        v.AnchoredSize = ly0.size;
                    v.HasAppliedAvoid = false;
                    v.AppliedAvoidOffset = default;
                    v.AvoidOffset = default;
                }
                return false;
            }
            var layer = LayerFor(w);
            if (layer == null || layer.layout.width <= 1f || layer.layout.height <= 1f) return false;
            var ly = v.Root.layout;
            if (float.IsNaN(ly.width) || float.IsNaN(ly.height) || ly.width <= 1f || ly.height <= 1f) return false;

            var dir = CascadeDir(w.Anchor);
            var off = dir * (CascadeStep * taken);
            var baseRect = AnchoredBaseRect(w.Anchor, ly);
            const float inset = 8f;
            var viewport = new Rect(inset, inset,
                Math.Max(0f, layer.layout.width - 2f * inset), Math.Max(0f, layer.layout.height - 2f * inset));
            var clamped = HudAvoidance.ClampToViewport(
                new Rect(baseRect.x + off.x, baseRect.y + off.y, baseRect.width, baseRect.height), viewport);
            var newOff = new Vector2(clamped.x - baseRect.x, clamped.y - baseRect.y);
            if (newOff.sqrMagnitude < 1f)
            {
                off = -dir * (CascadeStep * taken);
                clamped = HudAvoidance.ClampToViewport(
                    new Rect(baseRect.x + off.x, baseRect.y + off.y, baseRect.width, baseRect.height), viewport);
                newOff = new Vector2(clamped.x - baseRect.x, clamped.y - baseRect.y);
            }
            newOff = ClearOfTitleBars(v, baseRect, newOff, viewport, dir, holders);
            if (!v.HasAppliedAvoid || (newOff - v.AppliedAvoidOffset).sqrMagnitude > 0.01f)
            {
                v.Root.style.translate = AnchoredTranslate(w.Anchor, new Vector2(ly.width, ly.height), newOff);
                v.AppliedAvoidOffset = newOff;
                v.HasAppliedAvoid = true;
                v.AnchoredSize = ly.size;
            }
            v.AvoidOffset = newOff;
            placedLocal = new Rect(baseRect.x + newOff.x, baseRect.y + newOff.y, baseRect.width, baseRect.height);
            return true;
        }

        /// <summary>Toward the free side of the screen: right and down, except a right edge steps left and a bottom edge steps up.</summary>
        private static Vector2 CascadeDir(ModAnchor anchor)
        {
            bool under = anchor == ModAnchor.UnderMinimap;
            int col = under ? 0 : (int)anchor % 3, row = under ? 0 : (int)anchor / 3;
            return new Vector2(col == 2 ? -1f : 1f, row == 2 ? -1f : 1f);
        }

        /// <summary>Where a shown window that holds its anchor sits in its layer: its base rect and the offset the cascade
        /// or the HUD avoidance gave it (<see cref="View.Root"/>'s layout is the rect before that offset).</summary>
        private static Rect HeldRect(ModWindow o, View ov)
        {
            var r = AnchoredBaseRect(o.Anchor, ov.Root.layout);
            return ov.HasAppliedAvoid ? new Rect(r.x + ov.AppliedAvoidOffset.x, r.y + ov.AppliedAvoidOffset.y, r.width, r.height) : r;
        }

        /// <summary>How much of the title bars (<see cref="TitleBand"/>) of the first <paramref name="holders"/> windows of
        /// <c>_cascadeHolders</c> the window at <paramref name="offset"/> covers, in square pixels, a window within
        /// <see cref="CascadeGap"/> of a title bar's side counting as on it.</summary>
        private float TitleAreaCovered(Rect baseRect, Vector2 offset, int holders)
        {
            float x0 = baseRect.x + offset.x, y0 = baseRect.y + offset.y;
            float x1 = x0 + baseRect.width, y1 = y0 + baseRect.height;
            float area = 0f;
            for (int i = 0; i < holders; i++)
            {
                var h = _cascadeHolders[i];
                float ox = Mathf.Min(x1, h.xMax + CascadeGap) - Mathf.Max(x0, h.x - CascadeGap);
                float oy = Mathf.Min(y1, h.y + Mathf.Min(TitleBand, h.height)) - Mathf.Max(y0, h.y);
                if (ox > 0f && oy > 0f) area += ox * oy;
            }
            return area;
        }

        /// <summary>
        /// Review of lane B464: the diagonal step, once the layer's edge has clamped it, is no step for windows nearly
        /// as tall as the layer. The editor's three (320, 460 and 480 px wide, 696 of 720 px tall) each came back onto
        /// the one before it, its title bar and [×] under it; at 1080 px the chart buried the manager the same way.
        /// When <paramref name="diagonal"/> covers the title bar of a window behind, the window walks along x instead, a
        /// <see cref="CascadeStep"/> at a time: toward the free side of the screen first, then the other way, to the first
        /// place where every title bar behind it is on show, or where none is, to the place with the most of them on show.
        /// The walk runs again only when the windows behind, the layer or this window's own size change: an idle frame
        /// costs the cascade one pass over the windows behind it, as before.
        /// </summary>
        private Vector2 ClearOfTitleBars(View v, Rect baseRect, Vector2 diagonal, Rect viewport, Vector2 dir, int holders)
        {
            if (holders == 0) return diagonal;
            float total = 0f;
            uint sig = Mix(Mix(Mix(0x811C9DC5u, baseRect), viewport), holders);
            for (int i = 0; i < holders; i++)
            {
                var h = _cascadeHolders[i];
                total += h.width * Mathf.Min(TitleBand, h.height);
                sig = Mix(sig, h);
            }
            if (TitleAreaCovered(baseRect, diagonal, holders) <= 0.5f)
            {
                v.CascadeCached = false;
                return diagonal;
            }
            if (v.CascadeCached && v.CascadeSig == sig) return v.CascadeOff;

            float bestClear = total - TitleAreaCovered(baseRect, diagonal, holders);
            Vector2 best = diagonal;
            float wantClear = total - 0.5f;
            int steps = (int)(viewport.width / CascadeStep) + 2;
            for (int side = 0; side < 2 && bestClear < wantClear; side++)
            {
                float sx = side == 0 ? dir.x : -dir.x;
                for (int k = 1; k <= steps && bestClear < wantClear; k++)
                {
                    float want = baseRect.x + CascadeStep * k * sx;
                    var rect = HudAvoidance.ClampToViewport(new Rect(want, baseRect.y + diagonal.y, baseRect.width, baseRect.height), viewport);
                    var at = new Vector2(rect.x - baseRect.x, rect.y - baseRect.y);
                    float clear = total - TitleAreaCovered(baseRect, at, holders);
                    if (clear > bestClear + 0.5f) { bestClear = clear; best = at; }
                    if (Mathf.Abs(rect.x - want) > 0.01f) break; // at the layer's edge: a further step lands here again
                }
            }
            v.CascadeOff = best;
            v.CascadeSig = sig;
            v.CascadeCached = true;
            return best;
        }

        // A quarter of a pixel is a change here: a window eased along by the HUD avoidance mixes a new value a frame
        // until it settles, and anything stiller does not.
        private static uint Mix(uint h, Rect r) => Mix(Mix(Mix(Mix(h, r.x), r.y), r.width), r.height);
        private static uint Mix(uint h, float f) => (h ^ (uint)(int)Mathf.Round((f + 8192f) * 4f)) * 16777619u;
        private static uint Mix(uint h, int i) => (h ^ (uint)i) * 16777619u;

        private void AvoidAnchored(View v, bool battle)
        {
            var w = v.Window;
            var layer = LayerFor(w);
            if (layer == null || layer.layout.width <= 1f || layer.layout.height <= 1f) return;
            var layerSize = layer.layout.size;
            if (v.AvoidPlaced && (Mathf.Abs(layerSize.x - v.AvoidLayerSize.x) > 0.5f || Mathf.Abs(layerSize.y - v.AvoidLayerSize.y) > 0.5f))
                v.AvoidPlaced = false;
            v.AvoidLayerSize = layerSize;
            // B523 review: while the player holds the window it follows the pointer exactly (pushed clear of the HUD it
            // would leave the pointer, and jump back at the next move); where it is dropped, it is moved clear. The
            // windows after it still find it where it is drawn.
            if (w.HasDragPos && v.Drag != null && v.Drag.IsDragging)
            {
                var held = v.Root.worldBound;
                if (held.width > 1f && held.height > 1f) _placedAnchored.Add(held);
                return;
            }
            // v.Root.layout is the un-translated Yoga rect in layer-local coordinates (never mutates when style.translate changes).
            var ly = v.Root.layout;
            if (float.IsNaN(ly.width) || float.IsNaN(ly.height) || ly.width <= 1f || ly.height <= 1f) return;

            // B523 review: a window the player dragged is moved from the corner they chose, an anchored one from its anchor.
            bool dragged = w.HasDragPos;
            var baseRect = dragged ? ly : AnchoredBaseRect(w.Anchor, ly);
            _keepOuts.Clear();
            HudAvoidance.CollectChromeKeepOuts(layer, battle, includeMinimap: w.Anchor != ModAnchor.UnderMinimap, _keepOuts);
            if (KeepOutsForTest != null) for (int t = 0; t < KeepOutsForTest.Count; t++) _keepOuts.Add(KeepOutsForTest[t]);
            int hudCount = _keepOuts.Count;
            if (!dragged)
            {
                // (other mod windows do not move one the player placed: the corner is its place)
                for (int i = 0; i < _placedAnchored.Count; i++)
                    _keepOuts.Add(new HudKeepOut(layer.WorldToLocal(_placedAnchored[i]), HudAvoidDir.Down, screenEdge: false));
            }
            UpdateRoomCap(v, baseRect.x, baseRect.xMax, hudCount);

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
                v.Root.style.translate = dragged ? new Translate(newOff.x, newOff.y) : AnchoredTranslate(w.Anchor, new Vector2(ly.width, ly.height), newOff);
                v.AppliedAvoidOffset = newOff;
                v.HasAppliedAvoid = true;
                v.AnchoredSize = ly.size;
            }
            v.AvoidOffset = newOff;
            v.AvoidPlaced = true;
            v.PlacedLocal = new Rect(baseRect.x + newOff.x, baseRect.y + newOff.y, baseRect.width, baseRect.height);
            _placedAnchored.Add(layer.LocalToWorld(v.PlacedLocal));
        }

        /// <summary>Room left between the window and a piece of the HUD that holds its bottom up (the gap the avoidance
        /// leaves), and the least such a room may be to be worth capping a window to.</summary>
        private const float RoomGap = 8f, RoomInset = 8f, RoomCapMin = 80f;

        /// <summary>How much shorter than the room a capped window's whole content must be before the cap comes off again:
        /// a body that scrolls may lay its rows out a few pixels otherwise (a scrollbar's room), which must not toggle it.</summary>
        private const float RoomSlack = 16f;

        /// <summary>
        /// B523 review (B464's follow-up h): a window that keeps out of the HUD's way was taller than the screen has above the
        /// battle's party panel at 720 px; pushed up to clear the panel it came back down at the screen's top edge, and its
        /// last rows ran under the panel. Such a window is no taller than the room the panel leaves above it: a bottom-anchored
        /// keep-out under the window's columns (and what stands over it: the screen's top, a top piece of the HUD, an earlier
        /// window it steps below). The cap is a max height like the spec's <c>max_height</c>, so its body scrolls in what is
        /// left (<see cref="Layout"/>), and it comes on only while the window is taller than the room: one that fits is laid
        /// out exactly as it was. <paramref name="hudCount"/> is how many of <c>_keepOuts</c> are the game's HUD's (the
        /// earlier mod windows that follow are not the HUD's: where they stand changes with what is open).
        /// </summary>
        private void UpdateRoomCap(View v, float xMin, float xMax, int hudCount)
        {
            float bottom = float.PositiveInfinity, top = RoomInset;
            for (int i = 0; i < hudCount && i < _keepOuts.Count; i++)
            {
                var k = _keepOuts[i];
                if (!k.IsValid || k.Bounds.xMax <= xMin || k.Bounds.xMin >= xMax) continue;
                if (k.Dir == HudAvoidDir.Up) bottom = Mathf.Min(bottom, k.Bounds.yMin - RoomGap);
                else if (k.Dir == HudAvoidDir.Down) top = Mathf.Max(top, k.Bounds.yMax + RoomGap);
            }
            float room = float.IsInfinity(bottom) ? float.NaN : bottom - top;
            if (!float.IsNaN(room) && room < RoomCapMin) room = float.NaN;
            if (!float.IsNaN(room))
            {
                float natural = NaturalHeight(v);
                room = Mathf.Round(room);
                bool need = v.HasRoomCap ? natural > room - RoomSlack : natural > room + 0.5f;
                if (!need) room = float.NaN;
            }
            bool has = !float.IsNaN(room);
            if (has == v.HasRoomCap && (!has || Mathf.Abs(room - v.RoomCap) < 0.5f)) return;
            v.HasRoomCap = has;
            v.RoomCap = has ? room : 0f;
            // Layout writes the cap (and gives the window a scrolling body, or takes it away) on the next tick
            if (v.Window != null) v.Window.LayoutDirty = true;
        }

        /// <summary>
        /// The window's height with no cap of the room's on it, for <see cref="UpdateRoomCap"/>: the player's own size where the
        /// window has one; its own while its body is a plain box (a list is then as tall as its rows); with a body that
        /// scrolls (a max_height window's), its frame and title plus the body's whole content with each list and free chart at
        /// its whole rows, as <see cref="FitRoomItems"/> counts them.
        /// </summary>
        private static float NaturalHeight(View v)
        {
            var w = v.Window;
            if (w == null) return 0f;
            if (w.HasSize) return w.SizeH;
            if (w.Modern && w.Height > 0f && !w.Collapsed) return w.MaxHeight > 0f ? Mathf.Min(w.Height, w.MaxHeight) : w.Height; // whatever it holds: its body scrolls
            float height = v.Root.layout.height;
            var body = BodyScrollOf(v);
            if (body == null || float.IsNaN(height)) return height;
            float screen = body.contentViewport.layout.height;
            if (float.IsNaN(screen) || screen < ListMinHeight) return height;
            float whole = height - screen + body.contentContainer.layout.height;
            var items = w.Items;
            int count = Math.Min(Math.Min(v.Kinds.Count, v.Items.Count), items.Count);
            for (int i = 0; i < count; i++)
            {
                if (!(v.Items[i] is ScrollView item) || !IsRoomItem(v, i)) continue;
                if (v.Kinds[i] == ModItemKind.Flow && items[i].MaxHeight > 0f) continue;
                whole += item.contentContainer.layout.height - item.layout.height;
            }
            return whole;
        }

        /// <summary>
        /// Puts a dragged window's corner at <paramref name="pos"/> and keeps the move the HUD's keep-out gave it on show:
        /// <see cref="WindowDrag.ApplyTopLeft"/> clears a translate, and without this the window would jump to its corner for
        /// the frames until the next tick moves it clear again.
        /// </summary>
        private static void PlaceDragged(View v, Vector2 pos)
        {
            WindowDrag.ApplyTopLeft(v.Root, pos);
            if (v.HasAppliedAvoid) v.Root.style.translate = new Translate(v.AppliedAvoidOffset.x, v.AppliedAvoidOffset.y);
        }

        /// <summary>A drag begins: from here the window's corner is where the pointer takes it, so the move the HUD's keep-out
        /// gave it is not kept on top (the start position the drag controller took already has it).</summary>
        private static void BeginDrag(View v)
        {
            v.AvoidOffset = Vector2.zero;
            v.AppliedAvoidOffset = Vector2.zero;
            v.HasAppliedAvoid = false;
            v.AvoidPlaced = false;
        }

        /// <summary>
        /// Lane B400: an anchored window that ends wholly off-screen is silent for the player and puzzling for the
        /// mod author (a positive x/y on a right/bottom anchor translates away from the screen — the offsets are a
        /// plain translate, positive is right/down for every anchor, so a right or bottom anchor needs a negative
        /// offset to move inward; docs/modding.md says so). One warning per showing; the flag clears as soon as the
        /// window is back on-screen, so a window that moves on and off warns again each time it goes away.
        /// </summary>
        private void WarnOffScreen(View v)
        {
            var w = v.Window;
            var wb = v.Root.worldBound;
            if (wb.width <= 1f || wb.height <= 1f) return;
            // worldBound lives in the panel's coordinate space, which maps onto the screen with a scale factor
            // (ScreenPoint does the same conversion the other way); "off-screen" therefore means wholly outside
            // the panel's own visible rect, not outside Screen.width/height.
            if (v.Root.panel?.visualTree.worldBound is not { } vis || vis.width <= 1f || vis.height <= 1f) return;
            bool off = wb.xMax <= vis.xMin || wb.xMin >= vis.xMax || wb.yMax <= vis.yMin || wb.yMin >= vis.yMax;
            if (off == v.OffScreenWarned) return;
            v.OffScreenWarned = off;
            if (off)
                Debug.Log($"mod windows: '{w.Id}' (mod '{w.ModId}') drew wholly off-screen at {Screen.width}x{Screen.height} "
                    + $"(anchor {w.Anchor}, x {w.X:F0}, y {w.Y:F0} — right/bottom anchors need a negative offset to move inward)");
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
                if (_draggingView != null && _draggingView.Window == w) { _draggingView = null; SyncHover(); }
                Forget66(w, _views[w]);
                _views[w].Drag?.Dispose();
                _views[w].Resize?.Dispose();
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
                    v.FoldMark = FoldMark.Attach(v.Title, FoldBox);
                    v.Root.Add(v.Title);
                    // Lane B395 + B399 + B421: non-draggable collapsible windows fold immediately on PointerDown
                    // (through _host.ToggleFold for API 27 on_fold); draggable windows use WindowDrag (drag >= 4px
                    // moves, click < 4px folds via _host.ToggleFold).
                    var title = v.Title;
                    title.RegisterCallback<PointerDownEvent>(e =>
                    {
                        if (e.button != 0 || v.Window == null || !v.Window.Collapsible || v.Window.Draggable) return;
                        e.StopPropagation();
                        _host.ToggleFold(v.Window);
                        ApplyFold(v);
                    });
                    v.Drag = WindowDrag.Attach(
                        v.Title,
                        v.Root,
                        () => v.Window != null ? LayerFor(v.Window) : null,
                        () => v.Window != null && v.Window.Draggable,
                        pos =>
                        {
                            if (v.Window == null) return;
                            // B523 review: a drag only now under way drops the move the HUD's keep-out gave the window (the
                            // place the drag started from has it in it already)
                            if (_draggingView != v) { _draggingView = v; SyncHover(); BeginDrag(v); }
                            v.Window.HasDragPos = true;
                            v.Window.DragX = pos.x;
                            v.Window.DragY = pos.y;
                            PlaceDragged(v, pos);
                        },
                        pos =>
                        {
                            if (_draggingView == v) { _draggingView = null; SyncHover(); }
                            if (v.Window == null) return;
                            v.Window.HasDragPos = true;
                            v.Window.DragX = pos.x;
                            v.Window.DragY = pos.y;
                            PlaceDragged(v, pos);
                            // dropped: where it meets the HUD's keep-out, it is moved clear from here in a smooth step
                            v.AvoidPlaced = true;
                            _host.WindowMoved(v.Window, pos.x, pos.y);
                        },
                        () =>
                        {
                            if (v.Window == null || !v.Window.Collapsible || !v.Window.Draggable) return;
                            _host.ToggleFold(v.Window);
                            ApplyFold(v);
                        });
                    v.Body = new VisualElement { pickingMode = PickingMode.Ignore };
                    v.BodyIsScroll = false;
                    v.Root.Add(v.Body);
                    var root = v.Root;
                    root.RegisterCallback<PointerEnterEvent>(_ => { _hover = v; SyncHover(); });
                    root.RegisterCallback<PointerLeaveEvent>(_ => { if (_hover == v) { _hover = null; SyncHover(); } v.Over = null; v.OverElement = null; });
                    if (w.Modern)
                    {
                        root.RegisterCallback<PointerOverEvent>(e => PointerOn(v, e.target as VisualElement));
                        root.RegisterCallback<GeometryChangedEvent>(e => { if (e.oldRect.width != e.newRect.width && v.MeasureLabels == 0) v.MeasureLabels = 1; });
                    }
                    root.RegisterCallback<PointerDownEvent>(_ => { if (v.Window != null) _texts.WindowPressed(v.Window); }, TrickleDown.TrickleDown);
                    root.RegisterCallback<PointerUpEvent>(_ => KeepNameEntryKeys());
                    // lane B610: what takes the pointer for a press (the title, the grip, the [×], a scrollbar, a chart's node) keeps
                    // its release from the root, which hears it let the pointer go
                    root.RegisterCallback<PointerCaptureOutEvent>(_ => KeepNameEntryKeys(), TrickleDown.TrickleDown);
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

        /// <summary>Lane B547 (B526): the room the under-minimap places were learned in (its map number and level name).</summary>
        private int _underMinimapRoom = -1;
        private string _underMinimapLevel = "";

        /// <summary>
        /// Lane B547 (B526): the place a window under the minimap remembers belongs to the room it was learned in. A new
        /// room (another map number or level name) starts over, for every such window: until this room's minimap gives a
        /// place the window takes the top left corner, as it does before any minimap was seen. A battle arena is not a
        /// room: a battle that returns into the room it was fought in keeps the place, one that ends in another room
        /// forgets it (review B547).
        /// </summary>
        private void UnderMinimapRoom(Snapshot s)
        {
            string level = s.World.Level ?? "";
            // the arena's level is loaded before the battle starts and stays until the field is back: neither is a room
            if (s.World.Battle || FFXU.Runtime.Setup.LoadingWaitRule.IsBattleLevel(level)) return;
            if (s.World.Map == _underMinimapRoom && string.Equals(level, _underMinimapLevel, StringComparison.Ordinal)) return;
            _underMinimapRoom = s.World.Map;
            _underMinimapLevel = level;
            foreach (var v in _views.Values)
                if (v.HasUnderMinimapMemory) v.HasUnderMinimapMemory = false;
        }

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
            // review B526: a minimap the player turned off is not coming back: no place to remember
            if (Runtime.RoomMap.MapView.MinimapSettingOff) v.HasUnderMinimapMemory = false;
            // Lane B526: no minimap this frame → the last place it gave (never a jump to top-left after placement)
            float x = v.HasUnderMinimapMemory ? v.UnderMinimapMemory.x : margin;
            float y = v.HasUnderMinimapMemory ? v.UnderMinimapMemory.y : margin;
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
                v.UnderMinimapMemory = new Vector2(x, y);
                v.HasUnderMinimapMemory = true;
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
            // B523 review: a dragged window keeps the move the HUD's keep-out gave it across a layout (its rows changed):
            // resetting it here slid the window back to its corner for a frame each time one did.
            bool dragged = w.Follow < 0 && w.HasDragPos;
            if (!dragged)
            {
                v.AvoidOffset = default;
                v.AvoidPlaced = false;
                v.AppliedAvoidOffset = default;
                v.HasAppliedAvoid = false;
            }
            v.CascadeCached = false;
            v.AnchoredSize = v.Root.layout.size;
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
            if (dragged)
            {
                Vector2 layerSize = layer != null ? layer.layout.size : Vector2.zero;
                Vector2 winSize = new Vector2(w.CurrentWidth > 0 ? w.CurrentWidth : v.Root.layout.width, v.Root.layout.height);
                Vector2 clamped = layerSize.x > 1f && layerSize.y > 1f
                    ? WindowDrag.Clamp(new Vector2(w.DragX, w.DragY), winSize, layerSize)
                    : new Vector2(w.DragX, w.DragY);
                w.DragX = clamped.x;
                w.DragY = clamped.y;
                PlaceDragged(v, clamped);
                v.ClampedLayerSize = layerSize;
                v.ClampedWinSize = (v.Root.layout.width > 1f && v.Root.layout.height > 1f) ? v.Root.layout.size : Vector2.zero;
            }
            else if (w.Follow < 0)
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
            v.FrameOpaque = _overPc != null && v.Root.parent == _overPc;
            ModWindowFrame.Apply(v.Root, w.Bare, w.CurrentWidth, w.Style, _classic, v.FrameOpaque, w.Collapsed);
            v.FrameClassic = _classic;
            if (w.HasSize)
            {
                // Lane B506 (API 50): the player's size, with the window's minimum and maximum and the layer's room
                // re-checked here (the remembered size itself stays: a bigger screen brings it back whole)
                float capW = Math.Min(w.MaxWidth > 0f ? w.MaxWidth : 1600f, layer != null && layer.layout.width > 40f ? layer.layout.width - 24f : 1600f);
                float capH = Math.Min(w.MaxHeight > 0f ? w.MaxHeight : 1200f, layer != null && layer.layout.height > 40f ? layer.layout.height - 24f : 1200f);
                if (v.HasRoomCap) capH = Math.Min(capH, v.RoomCap);
                st.width = w.SizeW;
                st.maxWidth = Math.Max(capW, w.MinWidth);
                st.maxHeight = Math.Max(capH, w.MinHeight);
                v.ClampedLayerSize = layer != null ? layer.layout.size : Vector2.zero;
            }
            else
            {
                // back to the spec's size (the frame applied it above; a size the grip dropped returns here too)
                st.width = w.Width > 0 ? new StyleLength(w.Width) : auto;
                if (w.MaxHeight > 0f || v.HasRoomCap)
                {
                    // B523 review: the room the HUD leaves the window (UpdateRoomCap) caps it as the spec's max_height does
                    float cap = w.MaxHeight > 0f ? w.MaxHeight : float.PositiveInfinity;
                    if (layer != null && layer.layout.height > 40f) cap = Math.Min(cap, layer.layout.height - 24f);
                    if (v.HasRoomCap) cap = Math.Min(cap, v.RoomCap);
                    st.maxHeight = cap;
                    v.ClampedLayerSize = layer != null ? layer.layout.size : Vector2.zero;
                }
                else st.maxHeight = new StyleLength(StyleKeyword.None);
            }
            st.overflow = Overflow.Hidden;
            // Round 3 (lead): a max_height window's body must scroll inside the cap (the checklist's
            // unfolded primers group once ran past the screen bottom with no way to reach the rest), so
            // wrap the body in a vertical ScrollView — the mouse wheel scrolls it natively and
            // GamepadScroll also targets it. Windows without max_height keep the plain body.
            // Lane B506 (API 50): a resizable window's body is swapped for its own scroll view (SwapBody, below), so
            // this wrap is for the capped windows that are not resizable. Wrapped first, that swap took the wrap out
            // of the tree and the view kept a dead scroll view, which the pad's stick chose over a cards list.
            // B523 review: a window capped to the room the HUD leaves it (View.RoomCap) is capped the same way.
            // API 66: and so is one of a height of its own, which may be less than what it holds (an open choice makes it more); a bare
            // one, which has nothing to press, is cut as it was: it shows no scrollbar.
            bool capped = (w.MaxHeight > 0f || v.HasRoomCap || w.Modern && w.Height > 0f && !w.Bare) && !w.Resizable;
            // One that is no longer resizable has its plain body back before the wrap: swapped after it, the body stood outside
            // the scroll area it had just been put in, and what did not fit could not be reached.
            if (v.BodyIsScroll && !w.Resizable)
            {
                if (!capped) ReleaseRoomItems(v);
                SwapBody(v, false);
            }
            if (capped && v.BodyScroll == null)
            {
                v.BodyScroll = new ScrollView(ScrollViewMode.Vertical)
                {
                    name = "mod-body-scroll",
                    focusable = false,
                    horizontalScrollerVisibility = ScrollerVisibility.Hidden,
                    verticalScrollerVisibility = ScrollerVisibility.Auto,
                    mouseWheelScrollSize = 28f,
                    style = { flexGrow = 1f, flexShrink = 1f },
                };
                if (w.Modern) Unfocused(v.BodyScroll);
                v.Body.RemoveFromHierarchy();
                v.BodyScroll.contentContainer.Add(v.Body);
                v.Root.Insert(v.Root.IndexOf(v.Title) + 1, v.BodyScroll);
            }
            else if (!capped && v.BodyScroll != null)
            {
                // B523 review: the room FitRoomItems wrote on its lists was for the body that scrolled; left on, a window
                // whose cap came off (the battle's party panel gone) stood at its capped height for good. A plain body
                // leaves a list's height to the flow again.
                ReleaseRoomItems(v);
                v.Body.RemoveFromHierarchy();
                v.Root.Insert(v.Root.IndexOf(v.Title) + 1, v.Body);
                v.BodyScroll.RemoveFromHierarchy();
                v.BodyScroll = null;
            }
            // (the wrap's own display while folded is ApplyFold's, below, with the body's)
            if (w.Style == ModWindowStyle.Blitz)
            {
                v.Title.RemoveFromClassList("ui-title");
                v.Title.AddToClassList("blitz-card-subhead");
                v.Title.style.fontSize = 14;
            }
            else
            {
                v.Title.RemoveFromClassList("blitz-card-subhead");
                v.Title.AddToClassList("ui-title");
                v.Title.style.fontSize = 16;
            }
            // Lane B422 (API 35): a closable window's [×], over its title's right end
            v.Title.style.paddingRight = w.Closable ? CloseSize + 4f : 0f;
            if (w.Closable)
            {
                if (v.Close == null) v.Close = MakeClose(v);
                if (v.Close.parent != v.Root) v.Root.Add(v.Close);
            }
            else if (v.Close != null) v.Close.RemoveFromHierarchy();
            v.Root.pickingMode = w.Interactive || w.Collapsible || w.Draggable || w.Closable || w.Resizable ? PickingMode.Position : PickingMode.Ignore;
            if (_hover == v) SyncHover();
            // Lane B506 (API 50): a resizable window's body is a scroll view, so its content lays out to the size a
            // player drags it to (a list scrolls when it does not fit); the plain flow for the windows that were.
            if (w.Resizable && !v.BodyIsScroll) SwapBody(v, true);
            if (w.Resizable)
            {
                if (v.Grip == null) MakeGrip(v);
                if (v.Grip.parent != v.Root)
                {
                    // Lane B538: in a collapsed bar the grip's corner meets the [×]'s; the cross stays over it
                    int cross = v.Close != null && v.Close.parent == v.Root ? v.Root.IndexOf(v.Close) : v.Root.childCount;
                    if (cross < v.Root.childCount) v.Root.Insert(cross, v.Grip); else v.Root.Add(v.Grip);
                }
            }
            else if (v.Grip != null && v.Grip.parent != null) v.Grip.RemoveFromHierarchy();
            PlaceBodyBar(v);
            // After the body swap: a window that opens folded (the mod's ask, or a remembered fold on a reopen) gets its
            // scroll body here, and the fold hides it (lane B538). The title's gap over the body, the frame under the title
            // and the height are all the fold's.
            ApplyFold(v);
            // the elements: rebuilt where their kind changed, kept where it didn't (API 66: they go with their items)
            if (w.Modern) Items66(v);
            else for (int i = 0; i < w.Count; i++)
            {
                var kind = w.Items[i].Kind;
                if (i < v.Items.Count && v.Kinds[i] == kind) continue;
                while (v.FlowViews.Count <= i) v.FlowViews.Add(null);
                v.FlowViews[i] = null;
                var e = Make(v, i, kind); // a chart's view goes in FlowViews[i] here (lane B610: it was cleared again after)
                if (i < v.Items.Count) { v.Body.Insert(i, e); v.Items[i].RemoveFromHierarchy(); v.Items[i] = e; v.Kinds[i] = kind; v.CardScrollVersions[i] = 0; }
                else { v.Body.Add(e); v.Items.Add(e); v.Kinds.Add(kind); v.CardScrollVersions.Add(0); }
                w.Items[i].Dirty = true;
                w.Dirty = true;
            }
            while (v.Items.Count > w.Count)
            {
                int last = v.Items.Count - 1;
                v.Items[last].RemoveFromHierarchy();
                v.Items.RemoveAt(last);
                v.Kinds.RemoveAt(last);
                v.CardScrollVersions.RemoveAt(last);
                v.FlowViews.RemoveAt(last);
            }
            // B464 review: whether a list, a chart or a cards list in this window is given the room the rest of the body
            // leaves it (FitRoomItems)
            v.HasRoomItem = false;
            for (int i = 0; i < v.Kinds.Count; i++)
                if (IsRoomItem(v, i) && v.Items[i] is ScrollView) v.HasRoomItem = true;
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
                    // B464: the value gives up width (the label keeps its own) so a long value wraps inside the
                    // window instead of running past its right edge
                    value.style.flexShrink = 1;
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
                    // B523 review: a label too long for the button wraps inside it (the same rule as a list's rows); on one
                    // line it was cut at the button's edges, mid-word
                    button.style.whiteSpace = WhiteSpace.Normal;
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
                    // B464 review: a list is its own scroll area. It was a plain box: in a window of a fixed height UI Toolkit
                    // squeezes the boxes that can give up height to the room the rest leaves, and the rows went on painting
                    // below the squeezed box, over what came next (a 63-rule profile: rows 10 to 17 through the rule's
                    // buttons). The list gives up the height down to ListMinHeight, clips what does not fit, and scrolls; in
                    // a window whose body scrolls FitRoomItems gives it its room instead (nothing squeezes it there).
                    var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "mod-list", focusable = false };
                    scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                    scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
                    scroll.mouseWheelScrollSize = 28f;
                    scroll.style.marginTop = 2; scroll.style.marginBottom = 2;
                    scroll.style.flexShrink = 1;
                    scroll.style.minHeight = ListMinHeight;
                    scroll.style.overflow = Overflow.Hidden;
                    // the viewport shrinks with the list and is the clip: nothing of a row paints outside the list's box
                    scroll.contentViewport.style.flexShrink = 1;
                    scroll.contentViewport.style.minHeight = 0;
                    scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(ListGeometry);
                    return scroll;
                }
                case ModItemKind.Space:
                {
                    var space = new VisualElement { pickingMode = PickingMode.Ignore };
                    return space;
                }
                case ModItemKind.Tabs:
                {
                    var tabs = new VisualElement { name = "mod-tabs", pickingMode = PickingMode.Ignore };
                    tabs.style.flexDirection = FlexDirection.Row;
                    tabs.style.flexWrap = Wrap.Wrap;
                    tabs.style.marginTop = 2; tabs.style.marginBottom = 4;
                    return tabs;
                }
                case ModItemKind.Section:
                {
                    var sec = new VisualElement { name = "mod-section", pickingMode = PickingMode.Position };
                    sec.style.flexDirection = FlexDirection.Row;
                    sec.style.justifyContent = Justify.SpaceBetween;
                    sec.style.alignItems = Align.Center;
                    sec.style.marginTop = 4; sec.style.marginBottom = 3;
                    sec.style.paddingLeft = 8; sec.style.paddingRight = 8;
                    sec.style.paddingTop = 4; sec.style.paddingBottom = 4;
                    sec.style.borderLeftWidth = 3;
                    Round(sec, 3);
                    var head = TextLabel(13, TitleColor);
                    head.style.unityFontStyleAndWeight = FontStyle.Bold;
                    FoldMark.Attach(head, SectionFoldBox);
                    var hint = TextLabel(11, Muted);
                    hint.style.marginLeft = 8;
                    hint.style.unityTextAlign = TextAnchor.MiddleRight;
                    sec.Add(head);
                    sec.Add(hint);
                    var w = v.Window;
                    OnClick(sec, () =>
                    {
                        int idx = v.Items.IndexOf(sec);
                        if (idx >= 0) _host.ToggleSection(w, idx);
                    });
                    return sec;
                }
                case ModItemKind.Cards:
                {
                    var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "mod-cards" };
                    scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                    scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
                    scroll.mouseWheelScrollSize = 28f;
                    scroll.style.marginTop = 2; scroll.style.marginBottom = 2;
                    scroll.style.flexShrink = 1;
                    scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(ListGeometry); // lane B610: as wide as the other items
                    // Lane B537: given room like a list (FitRoomItems), so its viewport may be shorter than its cards and is
                    // what clips them — it takes the space the ScrollView has, as a list's does
                    scroll.contentViewport.style.flexShrink = 1;
                    scroll.contentViewport.style.minHeight = 0;
                    return scroll;
                }
                case ModItemKind.Table:
                {
                    var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "mod-table", focusable = false };
                    scroll.horizontalScrollerVisibility = ScrollerVisibility.Auto;
                    scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
                    scroll.mouseWheelScrollSize = 28f;
                    scroll.style.marginTop = 2; scroll.style.marginBottom = 2;
                    scroll.style.flexShrink = 0;
                    return scroll;
                }
                case ModItemKind.Flow:
                {
                    var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "mod-flow-scroll" };
                    scroll.horizontalScrollerVisibility = ScrollerVisibility.Auto;
                    scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
                    scroll.mouseWheelScrollSize = 28f;
                    scroll.style.marginTop = 2; scroll.style.marginBottom = 2;
                    scroll.style.flexShrink = 1;
                    var w = v.Window;
                    int idx = index;
                    var flow = new FlowView(nodeId => _host.ClickNode(w, idx, nodeId));
                    v.FlowViews[idx] = flow; // Layout made its place
                    return scroll;
                }
                case ModItemKind.TextInput:
                {
                    // the place alone: the field in it goes with its id (ModTextFields)
                    var place = new VisualElement { name = "mod-text-input", pickingMode = PickingMode.Ignore };
                    place.style.marginTop = 3; place.style.marginBottom = 3;
                    place.style.maxWidth = Length.Percent(100);
                    place.style.flexShrink = 0;
                    return place;
                }
                default: return TextLabel(15, TextColor);
            }
        }

        /// <summary>
        /// Lane B610: <paramref name="act"/> runs when the left button, pressed on <paramref name="e"/>, is let go on it again, as
        /// a button's does; sections and cards acted on the press. A press that was dragged (as far as moves a window by its
        /// title: <see cref="WindowDrag.DefaultThreshold"/>) or let go elsewhere does nothing. With another button down as well
        /// UI Toolkit sends the left one's release as a move (PointerUp is for the last button up only), so a move without
        /// the left button is that release. The window's root hears neither while <paramref name="e"/> has the pointer, so the
        /// password screen's box gets its keys back here.
        /// </summary>
        private void OnClick(VisualElement e, Action act)
        {
            int pointer = -1;
            Vector2 start = default;
            bool dragged = false;
            e.RegisterCallback<PointerDownEvent>(d =>
            {
                if (d.button != 0) return;
                d.StopPropagation();
                if (pointer >= 0) return;
                pointer = d.pointerId;
                start = d.position;
                dragged = false;
                e.CapturePointer(pointer);
            });
            e.RegisterCallback<PointerMoveEvent>(m =>
            {
                if (m.pointerId != pointer) return;
                if ((m.pressedButtons & 1) == 0) { LetGo(m.position, true); return; }
                if (!dragged) dragged = WindowDrag.MovedPastThreshold(start, m.position);
            });
            e.RegisterCallback<PointerUpEvent>(u =>
            {
                if (u.pointerId == pointer) LetGo(u.position, u.button == 0);
            });
            e.RegisterCallback<PointerCancelEvent>(c =>
            {
                if (c.pointerId != pointer) return;
                pointer = -1;
                if (e.HasPointerCapture(c.pointerId)) e.ReleasePointer(c.pointerId);
            });
            e.RegisterCallback<PointerCaptureOutEvent>(c => { if (c.pointerId == pointer) pointer = -1; });

            void LetGo(Vector2 at, bool left)
            {
                bool click = left && !dragged && !WindowDrag.MovedPastThreshold(start, at) && e.worldBound.Contains(at);
                int held = pointer;
                pointer = -1;
                if (e.HasPointerCapture(held)) e.ReleasePointer(held);
                if (click) act();
                KeepNameEntryKeys();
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

        /// <summary>The title's gap over the body: 4 px under a 16 px title, 3 under a blitz card's 14 px one.</summary>
        private static float TitleGap(ModWindow w) => w.Style == ModWindowStyle.Blitz ? 3 : 4;

        /// <summary>Lane B395 + B421: the title shows a fold mark and drag border; body hides while collapsed. Lane B538
        /// (the owner, build 243): a collapsed window is then its title bar alone. The frame closes under the title (no
        /// gap over a body that is not drawn) and the height is the bar's own, where a window with a height of its own
        /// (the spec's, the player's size) kept that height before: an empty frame. The height stays on the window
        /// (<see cref="ModWindow.Height"/>, <see cref="ModWindow.SizeH"/>) and is written back when it expands. Layout
        /// and every fold call this, so the bar and its height change together with the click.</summary>
        private static void ApplyFold(View v)
        {
            var w = v.Window;
            bool hasTitle = w.Title.Length > 0;
            bool fold = w.Collapsible && hasTitle;
            bool drag = w.Draggable && hasTitle;
            bool collapsed = w.Collapsed;
            v.Title.pickingMode = (fold || drag) ? PickingMode.Position : PickingMode.Ignore;
            v.Title.style.display = hasTitle ? DisplayStyle.Flex : DisplayStyle.None;
            v.Title.style.borderBottomWidth = drag ? 1 : 0;
            v.Title.style.borderBottomColor = drag ? Of(v, ModUiColor.Outline, Edge) : Color.clear;
            v.Title.style.paddingBottom = drag ? 4 : 0;
            // Lane B460: the mark is a drawn chevron in its own box left of the words (not a "> "/"v " glyph of two
            // widths), so the title's words sit at one x folded and open
            if (v.Title.text != w.Title) v.Title.text = w.Title;
            FoldMark.Set(v.FoldMark, fold, !w.Collapsed);
            // the body and, where it sits in one (a resizable or a capped window's), the scroll area that holds it: a bar
            // has neither in it
            var shown = collapsed ? DisplayStyle.None : DisplayStyle.Flex;
            v.Body.style.display = shown;
            var holder = v.Body;
            while (holder.parent != null && holder.parent != v.Root) holder = holder.parent;
            holder.style.display = shown;
            v.Title.style.marginBottom = collapsed ? 0 : TitleGap(w);
            if (!w.Bare) v.Root.style.paddingBottom = ModWindowFrame.BottomPadding(w.Style == ModWindowStyle.Blitz, collapsed);
            ApplyHeight(v);
        }

        /// <summary>Lane B538: the window's height as drawn. Collapsed, it is the title bar's own: the height the window
        /// would have (the spec's, or the size the player gave it) is not kept as an empty frame. Expanded, it is that
        /// height again. The width is never the fold's to change.</summary>
        private static void ApplyHeight(View v)
        {
            var w = v.Window;
            var st = v.Root.style;
            if (w.Collapsed) st.height = new StyleLength(StyleKeyword.Auto);
            else if (w.HasSize) st.height = w.SizeH;
            else st.height = w.Height > 0f ? new StyleLength(w.Height) : new StyleLength(StyleKeyword.Auto);
        }

        // ---- resize (lane B506, API 50) --------------------------------------------------------------------------------

        /// <summary>The grip's faint corner mark, so a mouse player sees where to grab.</summary>
        private static readonly Color GripEdge = new Color32(177, 220, 204, 90);

        /// <summary>The body of a resizable window is a vertical scroll view; the others keep the plain flow.</summary>
        private static ScrollView MakeScroll()
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "mod-body-scroll" };
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            scroll.mouseWheelScrollSize = 28f;
            scroll.style.flexGrow = 1;
            scroll.style.flexShrink = 1;
            scroll.style.minHeight = 0;
            scroll.contentContainer.style.paddingLeft = 0;
            scroll.contentContainer.style.paddingRight = 0;
            scroll.contentContainer.style.paddingTop = 0;
            scroll.contentContainer.style.paddingBottom = 0;
            return scroll;
        }

        /// <summary>
        /// Lane B610: the body's scrollbar stands in the frame's right padding (14 px, a blitz card's 10; the bar is 10), so the
        /// content keeps its width when it comes and goes: it took its room from the content, which jumped sideways. A bare
        /// window has no padding: its bar stays beside its content.
        /// </summary>
        private static void PlaceBodyBar(View v)
        {
            if (!(BodyScrollOf(v) is { } scroll)) return;
            var w = v.Window;
            var st = scroll.verticalScroller.style;
            if (w.Bare)
            {
                st.position = new StyleEnum<Position>(StyleKeyword.Null);
                st.top = st.bottom = st.right = new StyleLength(StyleKeyword.Null);
                return;
            }
            st.position = Position.Absolute;
            st.top = 0;
            st.bottom = w.Resizable ? 6 : 0; // above the grip
            st.right = w.Style == ModWindowStyle.Blitz ? -10 : -12;
        }

        /// <summary>Swaps the body container, keeping every element in its order (a resize is mouse-only, so a swap
        /// happens at most once a spec change; the items come with it).</summary>
        private void SwapBody(View v, bool scroll)
        {
            var old = v.Body;
            // the element that sits in the root: a scroll body's container lives under the scroll's viewport, so the
            // holder is the body's ancestor in the root, not the body itself
            var oldHolder = old;
            while (oldHolder.parent != null && oldHolder.parent != v.Root) oldHolder = oldHolder.parent;
            int at = v.Root.IndexOf(oldHolder);
            VisualElement next = scroll ? MakeScroll() : new VisualElement { pickingMode = PickingMode.Ignore };
            if (v.Window != null && v.Window.Modern) Unfocused(next);
            if (oldHolder.parent == v.Root) v.Root.Remove(oldHolder);
            if (at < 0) v.Root.Add(next); else v.Root.Insert(at, next);
            v.Body = scroll ? ((ScrollView)next).contentContainer : next;
            v.BodyIsScroll = scroll;
            if (v.Window != null && v.Window.Modern) while (old.childCount > 0) v.Body.Add(old[0]); // the rest is in sections and lines
            else for (int i = 0; i < v.Items.Count; i++) v.Body.Add(v.Items[i]);
            if (v.Window != null) v.Window.Dirty = true;
        }

        /// <summary>The edges a window keeps while its size changes: its anchor's (<see cref="WindowResize.Grow(int, int)"/>'s
        /// column and row), or its top left corner once it was dragged and under the minimap.</summary>
        private static void Pinned(ModWindow w, out int col, out int row)
        {
            bool corner = w == null || w.HasDragPos || w.Anchor == ModAnchor.UnderMinimap;
            col = corner ? 0 : (int)w.Anchor % 3;
            row = corner ? 0 : (int)w.Anchor / 3;
        }

        /// <summary>
        /// Lane B610: the grip sits in the corner that moves. It was always the lower right one, which a window on a right or
        /// bottom anchor keeps still: pulled outwards the window shrank from its other side, away from the pointer. Beside
        /// a [×] in the same corner it stands left of it. Written when the corner changes (a layout, a drag), not each frame.
        /// </summary>
        private static void PlaceGrip(View v)
        {
            if (v.Grip == null) return;
            var w = v.Window;
            Pinned(w, out int col, out int row);
            bool left = col == 2, top = row == 2, beside = top && !left && w.Closable;
            int corner = 1 + (left ? 1 : 0) + (top ? 2 : 0) + (beside ? 4 : 0);
            if (corner == v.GripCorner) return;
            v.GripCorner = corner;
            var auto = new StyleLength(StyleKeyword.Auto);
            var st = v.Grip.style;
            st.left = left ? 2 : auto; st.right = left ? auto : beside ? CloseSize + 8f : 2f;
            st.top = top ? 2 : auto; st.bottom = top ? auto : 2;
            st.borderLeftWidth = left ? 0 : 7; st.borderRightWidth = left ? 7 : 0;
            st.borderTopWidth = top ? 0 : 7; st.borderBottomWidth = top ? 7 : 0;
        }

        /// <summary>The grip at the window's free corner (<see cref="PlaceGrip"/>); its drag is the title's, with sizes in place of positions.</summary>
        private void MakeGrip(View v)
        {
            var grip = new VisualElement { name = "mod-window-resize", pickingMode = PickingMode.Position };
            grip.style.position = Position.Absolute;
            grip.style.width = 14;
            grip.style.height = 14;
            grip.style.borderTopColor = GripEdge; grip.style.borderBottomColor = GripEdge;
            grip.style.borderLeftColor = GripEdge; grip.style.borderRightColor = GripEdge;
            v.Grip = grip;
            v.Resize = WindowResize.Attach(
                grip,
                v.Root,
                () => v.Window != null ? LayerFor(v.Window) : null,
                () => v.Window != null && v.Window.Resizable,
                () => { var w = v.Window; return w != null ? new Vector2(w.MinWidth, w.MinHeight) : new Vector2(96f, 64f); },
                () =>
                {
                    var w = v.Window;
                    return w != null
                        ? new Vector2(w.MaxWidth > 0f ? w.MaxWidth : 1600f, w.MaxHeight > 0f ? w.MaxHeight : 1200f)
                        : new Vector2(1600f, 1200f);
                },
                () => ResizeAvail(v),
                size =>
                {
                    // lane B538: a collapsed window has no body to size; the drag unfolds it first, to the height it had
                    if (UnfoldToResize(v)) return;
                    ApplyResized(v, size);
                },
                size =>
                {
                    ApplyResized(v, size);
                    if (v.Window != null) _host.WindowResized(v.Window, size.x, size.y);
                },
                grow: () => { Pinned(v.Window, out int col, out int row); return WindowResize.Grow(col, row); });
            v.GripCorner = 0;
            PlaceGrip(v);
        }

        /// <summary>Lane B538: the grip's drag (or a test's resize) on a collapsed window unfolds it first, as the player's
        /// own fold (through <see cref="ModHost.ToggleFold"/>): the mod's on_fold hears it and a window that remembers keeps
        /// it. True when it unfolded. Review B538: the drag then goes on from the height the window had (the spec's or the
        /// player's size), not from the bar, so a resize that starts on a folded bar never throws that height away; a
        /// window whose height is its content's has none to keep and is sized from the bar.</summary>
        private bool UnfoldToResize(View v)
        {
            var w = v.Window;
            if (w == null || !w.Collapsed) return false;
            _host.ToggleFold(w);
            ApplyFold(v);
            float kept = w.HasSize ? w.SizeH : w.Height;
            if (kept > 0f) v.Resize?.RebaseHeight(kept);
            return true;
        }

        /// <summary>Applies a size from the grip (or a test) to the window and its element; the caps are re-checked by
        /// <see cref="Layout"/> and <see cref="ClampDraggedOrHeight"/> (the remembered size itself keeps, so a bigger
        /// screen brings the window back whole).</summary>
        private static void ApplyResized(View v, Vector2 size)
        {
            var w = v.Window;
            if (w == null) return;
            w.HasSize = true;
            w.SizeW = size.x;
            w.SizeH = size.y;
            v.Root.style.width = size.x;
            ApplyHeight(v);
        }

        /// <summary>The room the window still has in its layer, per axis from its pinned edge: a dragged (or
        /// under-minimap) window grows right/down from its top-left corner; an anchored window's pinned side is
        /// its anchor's, so a right/bottom anchor grows left/up (room from the layer's far edge to the pinned
        /// edge) and a center anchor grows both ways. Lane B506: <c>ResizeAvail</c> counted only the room right
        /// of the window's top-left corner, so a right-anchored resizable window (the Arena window) could not
        /// grow wider than itself.</summary>
        private Vector2 ResizeAvail(View v)
        {
            var w = v.Window;
            var layer = LayerFor(w);
            Vector2 layerSize = layer != null ? layer.layout.size : Vector2.zero;
            const float m = 8f;
            Pinned(w, out int col, out int row);
            var wb = v.Root.worldBound;
            if (layer != null && !float.IsNaN(wb.x) && !float.IsNaN(wb.y) && !float.IsNaN(wb.xMax) && !float.IsNaN(wb.yMax) && wb.width > 1f)
            {
                Vector2 tl = layer.WorldToLocal(new Vector2(wb.x, wb.y));
                Vector2 br = layer.WorldToLocal(new Vector2(wb.xMax, wb.yMax));
                float roomX = col switch
                {
                    2 => br.x - m,                                              // right-pinned: the free side is the layer's left edge
                    1 => (br.x - tl.x) + 2f * Mathf.Min(tl.x - m, layerSize.x - br.x - m), // center: grows evenly both ways
                    _ => layerSize.x - tl.x - m,                                // left-pinned: the free side is the layer's right edge
                };
                float roomY = row switch
                {
                    2 => br.y - m,
                    1 => (br.y - tl.y) + 2f * Mathf.Min(tl.y - m, layerSize.y - br.y - m),
                    _ => layerSize.y - tl.y - m,
                };
                return new Vector2(Mathf.Max(0f, roomX), Mathf.Max(0f, roomY));
            }
            if (w != null && w.HasDragPos) return WindowResize.Available(layerSize, new Vector2(w.DragX, w.DragY), m);
            return WindowResize.Available(layerSize, Vector2.zero, m);
        }

        private void ClampDraggedOrHeight(View v)
        {
            var w = v.Window;
            var layer = LayerFor(w);
            if (layer == null || layer.layout.width <= 1f || layer.layout.height <= 1f) return;
            Vector2 layerSize = layer.layout.size;
            float curW = v.Root.layout.width > 1f ? v.Root.layout.width : w.Width;
            float curH = v.Root.layout.height > 1f ? v.Root.layout.height : 0f;
            bool layerChanged = Mathf.Abs(layerSize.x - v.ClampedLayerSize.x) >= 0.5f || Mathf.Abs(layerSize.y - v.ClampedLayerSize.y) >= 0.5f;
            bool winChanged = curH > 1f && (Mathf.Abs(curW - v.ClampedWinSize.x) >= 0.5f || Mathf.Abs(curH - v.ClampedWinSize.y) >= 0.5f);
            if (!layerChanged && !winChanged) return;
            v.ClampedLayerSize = layerSize;
            if (curH > 1f) v.ClampedWinSize = new Vector2(curW, curH);
            if (layerChanged && w.HasSize)
            {
                // Lane B506: the screen shrank under a resized window — the styles re-clamp so it stays whole; the
                // remembered size itself keeps, so a bigger screen brings it back
                float capW = Math.Min(w.MaxWidth > 0f ? w.MaxWidth : 1600f, Math.Max(80f, layerSize.x - 24f));
                float capH = Math.Min(w.MaxHeight > 0f ? w.MaxHeight : 1200f, Math.Max(80f, layerSize.y - 24f));
                if (v.HasRoomCap) capH = Math.Min(capH, v.RoomCap);
                if (Mathf.Abs(v.Root.style.maxWidth.value.value - Math.Max(capW, w.MinWidth)) > 0.5f) v.Root.style.maxWidth = Math.Max(capW, w.MinWidth);
                if (Mathf.Abs(v.Root.style.maxHeight.value.value - Math.Max(capH, w.MinHeight)) > 0.5f) v.Root.style.maxHeight = Math.Max(capH, w.MinHeight);
            }
            if ((layerChanged || winChanged) && (w.MaxHeight > 0f || v.HasRoomCap))
            {
                // B464 review: the cap is put on again whenever the layer's or the window's size changed, not only when
                // the layer did (the lane's rule): on the lane's code a 760 px window stood in a 720 px layer. max_height
                // is the whole window (UI Toolkit sizes a window with its frame in it), so nothing comes off it; a window
                // the player resized keeps its minimum, as in Layout.
                // B523 review: the room the HUD leaves the window (View.RoomCap) is among the caps, as in Layout. Alone it
                // leaves the window's own top alone: moved clear of what holds it up, the window takes the whole room.
                float cap = Math.Min(w.MaxHeight > 0f ? w.MaxHeight : 1200f, Math.Max(80f, layerSize.y - 24f));
                if (v.HasRoomCap) cap = Math.Min(cap, v.RoomCap);
                if (w.MaxHeight > 0f)
                {
                    // Round 3 (lead, lane B400): a window whose top sits low (the checklist docks at panel y≈256) stops at the
                    // visible panel's own bottom edge: its room is the visible rect's bottom less the window's drawn top. One
                    // hung from the bottom edge is measured from its own bottom, and a centred one is not measured here at all:
                    // its top moves with its height, and a cap read from where it was drawn a frame ago would chase it. Both
                    // sides are worldBound panel coordinates, never screen pixels.
                    int row = w.HasDragPos || w.Anchor == ModAnchor.UnderMinimap ? 0 : (int)w.Anchor / 3;
                    var drawn = v.Root.worldBound;
                    if (row != 1 && v.Root.panel?.visualTree.worldBound is { } vis && vis.width > 1f && vis.height > 1f
                        && curH > 1f && drawn.width > 1f && drawn.height > 1f)
                        cap = Math.Min(cap, Math.Max(80f, row == 2 ? drawn.yMax - vis.yMin - 4f : vis.yMax - drawn.yMin - 4f));
                    for (int i = 0; i < v.Kinds.Count && i < w.Count; i++)
                    {
                        if ((v.Kinds[i] == ModItemKind.Cards || v.Kinds[i] == ModItemKind.Table) && w.Items[i].MaxHeight > 0
                            && v.Items[i] is ScrollView sv)
                        {
                            float cardCap = Math.Min(w.Items[i].MaxHeight, Math.Max(90f, layerSize.y * 0.52f));
                            if (Mathf.Abs(sv.style.maxHeight.value.value - cardCap) > 0.5f) sv.style.maxHeight = cardCap;
                        }
                    }
                }
                if (w.HasSize) cap = Math.Max(cap, w.MinHeight);
                if (Mathf.Abs(v.Root.style.maxHeight.value.value - cap) > 0.5f) v.Root.style.maxHeight = cap;
            }
            if (w.HasDragPos)
            {
                Vector2 winSize = new Vector2(curW, curH);
                Vector2 clamped = WindowDrag.Clamp(new Vector2(w.DragX, w.DragY), winSize, layerSize);
                if (Mathf.Abs(clamped.x - w.DragX) > 0.5f || Mathf.Abs(clamped.y - w.DragY) > 0.5f)
                {
                    w.DragX = clamped.x;
                    w.DragY = clamped.y;
                    PlaceDragged(v, clamped);
                }
            }
        }

        /// <summary>EditMode &amp; live self-tests (lane B432): moves <paramref name="w"/> by <paramref name="dx"/>, <paramref name="dy"/>
        /// through <see cref="WindowDrag"/> clamping and invokes <c>on_move</c>.</summary>
        public bool DragWindowForTest(ModWindow w, float dx, float dy)
        {
            if (w == null || !w.Draggable || !_views.TryGetValue(w, out var v)) return false;
            var layer = LayerFor(w);
            Vector2 layerSize = layer != null ? layer.layout.size : Vector2.zero;
            Vector2 winSize = new Vector2(v.Root.layout.width > 1f ? v.Root.layout.width : w.Width, v.Root.layout.height > 1f ? v.Root.layout.height : 0f);
            Vector2 cur = w.HasDragPos
                ? new Vector2(w.DragX, w.DragY)
                : (v.Root.layout.width > 1f ? v.Root.layout.position : new Vector2(w.X, w.Y));
            // B523 review: as the drag controller starts one, from where the window is drawn (a window the HUD's keep-out
            // moved is not drawn at its layout position)
            if (!w.HasDragPos && v.HasAppliedAvoid) cur += v.AppliedAvoidOffset;
            Vector2 next = WindowDrag.Clamp(cur + new Vector2(dx, dy), winSize, layerSize);
            w.HasDragPos = true;
            w.DragX = next.x;
            w.DragY = next.y;
            BeginDrag(v);
            PlaceDragged(v, next);
            v.AvoidPlaced = true;
            _host.WindowMoved(w, next.x, next.y);
            return true;
        }

        /// <summary>EditMode &amp; live self-tests (lane B506): resizes <paramref name="w"/> to <paramref name="tw"/> × <paramref name="th"/>
        /// through <see cref="WindowResize"/> clamping (min/max/layer), like a grip drag. Saves the size when the
        /// window remembers, as a grip drop does.</summary>
        public bool ResizeWindowForTest(ModWindow w, float tw, float th)
        {
            if (w == null || !w.Resizable || !_views.TryGetValue(w, out var v)) return false;
            var min = new Vector2(Mathf.Max(16f, w.MinWidth), Mathf.Max(16f, w.MinHeight));
            var max = new Vector2(
                Mathf.Max(min.x, w.MaxWidth > 0f ? w.MaxWidth : WindowResize.DefaultMaxWidth),
                Mathf.Max(min.y, w.MaxHeight > 0f ? w.MaxHeight : WindowResize.DefaultMaxHeight));
            var avail = ResizeAvail(v);
            Vector2 cur = new Vector2(
                v.Root.layout.width > 1f ? v.Root.layout.width : w.Width,
                v.Root.layout.height > 1f ? v.Root.layout.height : (w.Height > 0f ? w.Height : min.y));
            // as the grip's drag does on a collapsed window (lane B538): it unfolds first, and the size asked for is
            // measured from the height the window had, not from the bar's
            bool unfolded = UnfoldToResize(v);
            float kept = w.HasSize ? w.SizeH : w.Height;
            if (unfolded && kept > 0f) cur.y = kept;
            Vector2 next = WindowResize.Step(cur, Vector2.zero, new Vector2(tw - cur.x, th - cur.y), min, max, avail);
            ApplyResized(v, next);
            _host.WindowResized(w, next.x, next.y);
            return true;
        }

        /// <summary>A click on an element: its index in the window found from the element (it may have moved).</summary>
        private void Clicked(ModWindow w, VisualElement e, int row)
        {
            if (!_views.TryGetValue(w, out var v)) return;
            int index = v.Items.IndexOf(e);
            if (index >= 0) _host.Click(w, index, row);
            KeepNameEntryKeys();
        }

        // ---- content -------------------------------------------------------------------------------------------------

        private void Content(View v)
        {
            var w = v.Window;
            if (w.Modern) { Content66(v); return; }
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
                    case ModItemKind.List: List(v, (ScrollView)e, i, item); break;
                    case ModItemKind.Space: e.style.height = (float)item.Number; break;
                    case ModItemKind.Tabs: RenderTabs(v, e, item); break;
                    case ModItemKind.Section: RenderSection(e, item); break;
                    case ModItemKind.Cards: RenderCards(v, i, (ScrollView)e, item); break;
                    case ModItemKind.Table: RenderTable(v, (ScrollView)e, item); break;
                    case ModItemKind.TextInput: _texts.Place(w, item, e); break;
                    case ModItemKind.Flow:
                    {
                        var scroll = (ScrollView)e;
                        var flow = i < v.FlowViews.Count ? v.FlowViews[i] : null;
                        if (item.MaxHeight > 0) scroll.style.maxHeight = item.MaxHeight; else scroll.style.maxHeight = new StyleLength(StyleKeyword.None);
                        if (flow != null)
                        {
                            var canvas = flow.Element(item);
                            if (canvas.parent != scroll.contentContainer) { scroll.contentContainer.Clear(); scroll.contentContainer.Add(canvas); }
                            else if (canvas.parent.childCount > 1) { /* canvas only */ }
                        }
                        break;
                    }
                }
            }
        }

        private void RenderTabs(View v, VisualElement host, ModItem item)
        {
            var w = v.Window;
            DropCut(host);
            while (host.childCount > item.Tabs.Count) host.RemoveAt(host.childCount - 1);
            while (host.childCount < item.Tabs.Count)
            {
                var b = new Button { focusable = false };
                b.style.marginLeft = 0; b.style.marginRight = 4; b.style.marginTop = 1; b.style.marginBottom = 2;
                b.style.paddingLeft = 8; b.style.paddingRight = 8; b.style.paddingTop = 2; b.style.paddingBottom = 2;
                b.style.fontSize = 12;
                b.style.borderLeftWidth = 1; b.style.borderRightWidth = 1; b.style.borderTopWidth = 1; b.style.borderBottomWidth = 2;
                Round(b, 3);
                b.clicked += () =>
                {
                    if (b.userData is string tabId && tabId.Length > 0)
                    {
                        int idx = v.Items.IndexOf(host);
                        if (idx >= 0) _host.ClickTab(w, idx, tabId);
                    }
                    KeepNameEntryKeys();
                };
                host.Add(b);
            }
            for (int i = 0; i < item.Tabs.Count; i++)
            {
                var tab = item.Tabs[i];
                var b = (Button)host[i];
                b.text = tab.Label;
                b.userData = tab.Disabled ? "" : tab.Id;
                b.SetEnabled(!tab.Disabled);
                Color accent = tab.Color != 0 ? Rgba(tab.Color) : Gold;
                if (tab.Disabled)
                {
                    b.style.backgroundColor = TabDisabledBack;
                    b.style.color = Muted;
                    b.style.borderLeftColor = ChipMutedBorder; b.style.borderRightColor = ChipMutedBorder;
                    b.style.borderTopColor = ChipMutedBorder; b.style.borderBottomColor = ChipMutedBorder;
                    b.style.opacity = 0.55f;
                    b.style.unityFontStyleAndWeight = FontStyle.Normal;
                }
                else if (tab.Active)
                {
                    b.style.backgroundColor = TabActiveBack;
                    b.style.color = SelectedText;
                    b.style.borderLeftColor = accent; b.style.borderRightColor = accent;
                    b.style.borderTopColor = accent; b.style.borderBottomColor = accent;
                    b.style.opacity = 1f;
                    b.style.unityFontStyleAndWeight = FontStyle.Bold;
                }
                else
                {
                    b.style.backgroundColor = TabBack;
                    b.style.color = tab.Color != 0 ? accent : TextColor;
                    b.style.borderLeftColor = Edge; b.style.borderRightColor = Edge;
                    b.style.borderTopColor = Edge; b.style.borderBottomColor = Edge;
                    b.style.opacity = 1f;
                    b.style.unityFontStyleAndWeight = FontStyle.Normal;
                }
            }
            if (item.Cut > 0) SayCut(host, "+" + item.Cut);
        }

        private const string CutName = "mod-cut";

        /// <summary>Lane B610: takes the note of an earlier draw (<see cref="SayCut"/>) off the end of an item's rows, before the
        /// rows are counted.</summary>
        private static void DropCut(VisualElement rows)
        {
            int last = rows.childCount - 1;
            if (last >= 0 && rows[last].name == CutName) rows.RemoveAt(last);
        }

        /// <summary>Lane B610: the last line of an item's rows says what its cap left out (it went without a word).</summary>
        private static void SayCut(VisualElement rows, string text)
        {
            var note = TextLabel(12, Muted);
            note.name = CutName;
            note.text = text;
            note.style.unityTextAlign = TextAnchor.MiddleLeft;
            note.style.marginTop = 2;
            rows.Add(note);
        }

        private static void RenderSection(VisualElement sec, ModItem item)
        {
            var head = (Label)sec[0];
            var hint = (Label)sec[1];
            bool folded = item.Disabled || item.Collapsed;
            // Lane B460: a drawn chevron in a fixed box (FoldMark), not a "> "/"v " glyph, so the words never move
            if (head.text != item.Text) head.text = item.Text;
            var mark = FoldMark.Of(head);
            FoldMark.Set(mark, true, !folded);
            hint.text = item.Hint;
            hint.style.display = item.Hint.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (item.Disabled)
            {
                sec.style.backgroundColor = SectionDisabledBack;
                sec.style.borderLeftColor = ChipMutedBorder;
                head.style.color = Muted;
                FoldMark.Tint(mark, Muted);
                sec.style.opacity = 0.58f;
            }
            else
            {
                sec.style.backgroundColor = SectionBack;
                sec.style.borderLeftColor = item.Color != 0 ? Rgba(item.Color) : Top;
                head.style.color = item.Color != 0 ? Rgba(item.Color) : TitleColor;
                FoldMark.Tint(mark, item.Color != 0 ? Rgba(item.Color) : TitleColor);
                sec.style.opacity = 1f;
            }
        }

        // ---- API 35: the table (lane B422) ---------------------------------------------------------------------------

        /// <summary>Lane B460: the fold mark's box in a window title (16 px text) and in a section row (13 px text).</summary>
        private const float FoldBox = 18f, SectionFoldBox = 15f, ListFoldBox = 24f, ListPad = 8f;

        private const float CloseSize = 20f, CellPad = 4f, BarHeight = 4f, FirstColumnMin = 56f;
        private static readonly Color RowStripe = new Color32(255, 255, 255, 14);
        private static readonly Color Transparent = new Color(0f, 0f, 0f, 0f);

        /// <summary>
        /// Lane B422 (API 35): a table item as drawn: a head, then a row a record, each a line of cells with one width a column
        /// (the column's own, or as wide as its widest text; the first column takes what the table has left and wraps there), its
        /// label left, centre or right as the column says, and a bar under a cell that has one. Only the lines that changed
        /// are drawn again; the elements are kept.
        /// </summary>
        private void RenderTable(View v, ScrollView scroll, ModItem item)
        {
            var w = v.Window;
            if (item.MaxHeight > 0)
            {
                var layer = LayerFor(w);
                float cap = layer != null && layer.layout.height > 120f
                    ? Math.Min(item.MaxHeight, Math.Max(90f, layer.layout.height * 0.52f))
                    : item.MaxHeight;
                scroll.style.maxHeight = cap;
            }
            else scroll.style.maxHeight = new StyleLength(StyleKeyword.None);

            int cols = item.Columns.Count, rows = item.Table.Count;
            int size = item.Size > 0 ? item.Size : 13;
            var content = scroll.contentContainer;
            DropCut(content);
            bool fresh = content.childCount == 0;
            while (content.childCount < rows + 1)
            {
                var rowEl = new VisualElement
                {
                    name = content.childCount == 0 ? "mod-table-head" : "mod-table-row",
                    pickingMode = PickingMode.Ignore,
                };
                rowEl.AddToClassList("mod-table-row");
                rowEl.style.flexDirection = FlexDirection.Row;
                rowEl.style.paddingLeft = 6; rowEl.style.paddingRight = 6;
                rowEl.style.paddingTop = 2; rowEl.style.paddingBottom = 2;
                content.Add(rowEl);
                fresh = true;
            }
            while (content.childCount > rows + 1) content.RemoveAt(content.childCount - 1);
            for (int r = 0; r <= rows; r++)
            {
                var rowEl = content[r];
                while (rowEl.childCount < cols)
                {
                    var cellEl = new VisualElement { name = "mod-table-cell", pickingMode = PickingMode.Ignore };
                    cellEl.style.flexDirection = FlexDirection.Column;
                    cellEl.style.paddingLeft = CellPad; cellEl.style.paddingRight = CellPad;
                    cellEl.Add(TextLabel(size, TextColor));
                    rowEl.Add(cellEl);
                    fresh = true;
                }
                while (rowEl.childCount > cols) rowEl.RemoveAt(rowEl.childCount - 1);
            }

            // a column's width: its own, or as wide as its widest text (the head's, and every row's that has no bar under it)
            for (int c = 0; c < cols; c++)
            {
                var col = item.Columns[c];
                float width = col.Width;
                if (width <= 0)
                {
                    var headLabel = (Label)content[0][c][0];
                    headLabel.style.fontSize = size;
                    headLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                    float widest = TextWidth(headLabel, col.Label);
                    for (int r = 0; r < rows; r++)
                    {
                        var data = item.Table[r];
                        if (c >= data.Cells.Count || data.Cells[c].HasBar) continue;
                        var label = (Label)content[r + 1][c][0];
                        label.style.fontSize = size;
                        label.style.unityFontStyleAndWeight = FontStyle.Normal;
                        float text = TextWidth(label, data.Cells[c].Text);
                        if (text > widest) widest = text;
                    }
                    width = (float)Math.Ceiling(widest) + 2f * CellPad + 2f;
                }
                _colWidths[c] = width;
            }

            bool flexible = cols > 0 && item.Columns[0].Width <= 0;
            for (int r = 0; r <= rows; r++)
            {
                var rowEl = content[r];
                var data = r == 0 ? null : item.Table[r - 1];
                rowEl.style.backgroundColor = data == null ? CardHighlightBack
                    : data.Highlight ? CardHighlightBack : (r & 1) == 0 ? RowStripe : Transparent;
                rowEl.style.opacity = data != null && data.Muted ? 0.56f : 1f;
                for (int c = 0; c < cols; c++)
                {
                    var col = item.Columns[c];
                    var cellEl = rowEl[c];
                    var label = (Label)cellEl[0];
                    var cell = data != null && c < data.Cells.Count ? data.Cells[c] : default;
                    bool first = c == 0 && flexible;
                    cellEl.style.width = _colWidths[c];
                    cellEl.style.flexGrow = first ? 1f : 0f;
                    cellEl.style.flexShrink = first ? 1f : 0f;
                    cellEl.style.minWidth = first ? FirstColumnMin : _colWidths[c];
                    label.style.fontSize = size;
                    label.style.unityTextAlign = col.Align == 1 ? TextAnchor.MiddleCenter
                        : col.Align == 2 ? TextAnchor.MiddleRight : TextAnchor.UpperLeft;
                    label.style.whiteSpace = first ? WhiteSpace.Normal : WhiteSpace.NoWrap;
                    if (data == null)
                    {
                        label.text = col.Label;
                        label.style.unityFontStyleAndWeight = FontStyle.Bold;
                        label.style.color = TitleColor;
                    }
                    else
                    {
                        label.text = cell.Text;
                        label.style.unityFontStyleAndWeight = FontStyle.Normal;
                        label.style.color = cell.Color != 0 ? Rgba(cell.Color) : data.Muted ? Muted
                            : data.Color != 0 ? Rgba(data.Color) : TextColor;
                    }
                    // the bar under a cell that has one (every cell keeps its track: a row's height holds without one)
                    while (cellEl.childCount < 2)
                    {
                        var bar = new VisualElement { name = "mod-table-bar", pickingMode = PickingMode.Ignore };
                        bar.style.height = BarHeight; bar.style.marginTop = 3; bar.style.marginBottom = 2;
                        bar.style.backgroundColor = BarBack;
                        Round(bar, 2);
                        var fill = new VisualElement { name = "mod-table-fill", pickingMode = PickingMode.Ignore };
                        fill.style.height = Length.Percent(100); fill.style.backgroundColor = BarFill;
                        Round(fill, 2);
                        bar.Add(fill);
                        cellEl.Add(bar);
                        fresh = true;
                    }
                    var track = cellEl[1];
                    var fillEl = track[0];
                    if (cell.HasBar)
                    {
                        track.style.display = DisplayStyle.Flex;
                        fillEl.style.width = Length.Percent((float)(cell.Fill * 100));
                        fillEl.style.backgroundColor = cell.Color != 0 ? Rgba(cell.Color) : BarFill;
                    }
                    else track.style.display = DisplayStyle.None;
                }
            }
            if (item.Cut > 0 || item.CutColumns > 0)
            {
                string note = item.Cut > 0 ? ModHost.CutNote(item.Cut, "row", "a table keeps its first " + ModHost.MaxTableRows) : "";
                if (item.CutColumns > 0)
                    note += (note.Length > 0 ? " " : "") + ModHost.CutNote(item.CutColumns, "column", "a table keeps its first " + ModHost.MaxTableColumns);
                SayCut(content, note);
            }
            if (fresh) v.Remeasure = true;
        }

        /// <summary>The width of <paramref name="text"/> in <paramref name="label"/> as it is styled now (0 for none).</summary>
        private static float TextWidth(Label label, string text)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            float width = label.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
            return float.IsNaN(width) || width <= 0f ? text.Length * label.resolvedStyle.fontSize * 0.6f : width;
        }

        /// <summary>Lane B422 (API 35): a closable window's [×], over its title's right end; a click closes the window and tells the mod (on_close).</summary>
        private Button MakeClose(View v)
        {
            var cross = new Button
            {
                name = "mod-window-close",
                text = "×",
                tooltip = "Close this window",
                focusable = false,
                usageHints = UsageHints.DynamicColor,
            };
            cross.style.position = Position.Absolute;
            cross.style.right = 6; cross.style.top = 6;
            cross.style.width = CloseSize; cross.style.height = CloseSize;
            cross.style.paddingLeft = 0; cross.style.paddingRight = 0; cross.style.paddingTop = 0; cross.style.paddingBottom = 0;
            cross.style.marginLeft = 0; cross.style.marginRight = 0; cross.style.marginTop = 0; cross.style.marginBottom = 0;
            cross.style.fontSize = 14;
            cross.style.unityFontStyleAndWeight = FontStyle.Bold;
            StyleClose(v, cross);
            cross.RegisterCallback<PointerEnterEvent>(_ => cross.style.backgroundColor = Of(v, ModUiColor.ButtonHover, ButtonHover));
            cross.RegisterCallback<PointerLeaveEvent>(_ => cross.style.backgroundColor = Of(v, ModUiColor.Button, ButtonBack));
            cross.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); _host.CloseByPlayer(v.Window); });
            return cross;
        }

        private static void StyleClose(View v, VisualElement cross)
        {
            Color edge = Of(v, ModUiColor.Outline, Edge);
            cross.style.color = Of(v, ModUiColor.Text, TextColor);
            cross.style.backgroundColor = Of(v, ModUiColor.Button, ButtonBack);
            cross.style.borderLeftWidth = 1; cross.style.borderRightWidth = 1;
            cross.style.borderTopWidth = 1; cross.style.borderBottomWidth = 1;
            cross.style.borderLeftColor = edge; cross.style.borderRightColor = edge;
            cross.style.borderTopColor = edge; cross.style.borderBottomColor = edge;
            Round(cross, v.Look != null ? v.Look.Corner : 3);
        }

        private void RenderCards(View v, int itemIndex, ScrollView scroll, ModItem item)
        {
            var w = v.Window;
            if (item.MaxHeight > 0)
            {
                var layer = LayerFor(w);
                float cap = layer != null && layer.layout.height > 120f
                    ? Math.Min(item.MaxHeight, Math.Max(90f, layer.layout.height * 0.52f))
                    : item.MaxHeight;
                scroll.style.maxHeight = cap;
            }
            else scroll.style.maxHeight = new StyleLength(StyleKeyword.None);

            var content = scroll.contentContainer;
            DropCut(content);
            while (content.childCount > item.Cards.Count) content.RemoveAt(content.childCount - 1);
            while (content.childCount < item.Cards.Count)
            {
                int rowNum = content.childCount + 1;
                var card = new VisualElement { name = "mod-card", pickingMode = PickingMode.Position };
                card.style.marginBottom = 4;
                card.style.paddingLeft = 7; card.style.paddingRight = 7;
                card.style.paddingTop = 4; card.style.paddingBottom = 4;
                card.style.borderLeftWidth = 3;
                card.style.borderTopWidth = 1; card.style.borderRightWidth = 1; card.style.borderBottomWidth = 1;
                Round(card, 3);

                var topLine = new VisualElement { pickingMode = PickingMode.Ignore };
                topLine.style.flexDirection = FlexDirection.Row;
                topLine.style.alignItems = Align.Center;
                topLine.style.justifyContent = Justify.SpaceBetween;

                var leftHead = new VisualElement { pickingMode = PickingMode.Ignore };
                leftHead.style.flexDirection = FlexDirection.Row;
                leftHead.style.alignItems = Align.Center;
                leftHead.style.flexShrink = 1;

                var badge = TextLabel(11, Color.black);
                badge.name = "mod-card-badge";
                badge.style.unityFontStyleAndWeight = FontStyle.Bold;
                badge.style.unityTextAlign = TextAnchor.MiddleCenter;
                badge.style.minWidth = 20;
                badge.style.paddingLeft = 5; badge.style.paddingRight = 5;
                badge.style.paddingTop = 1; badge.style.paddingBottom = 1;
                badge.style.marginRight = 6;
                badge.style.flexShrink = 0;
                Round(badge, 3);

                var title = TextLabel(14, TextColor);
                title.name = "mod-card-title";
                title.style.unityFontStyleAndWeight = FontStyle.Bold;
                title.style.flexShrink = 1;

                leftHead.Add(badge);
                leftHead.Add(title);

                var mark = TextLabel(11, Top);
                mark.name = "mod-card-mark";
                mark.style.unityFontStyleAndWeight = FontStyle.Bold;
                mark.style.marginLeft = 8;
                mark.style.flexShrink = 0;

                topLine.Add(leftHead);
                topLine.Add(mark);

                var chips = new VisualElement { name = "mod-card-chips", pickingMode = PickingMode.Ignore };
                chips.style.flexDirection = FlexDirection.Row;
                chips.style.flexWrap = Wrap.Wrap;
                chips.style.marginTop = 3;

                var sub = TextLabel(11, Muted);
                sub.name = "mod-card-sub";
                sub.style.marginTop = 2;

                card.Add(topLine);
                card.Add(chips);
                card.Add(sub);

                OnClick(card, () =>
                {
                    int idx = v.Items.IndexOf(scroll);
                    if (idx >= 0) _host.ClickCard(w, idx, rowNum);
                });
                content.Add(card);
            }

            for (int i = 0; i < item.Cards.Count; i++)
            {
                var data = item.Cards[i];
                var card = content[i];
                bool selected = item.Selected == i + 1;
                Color bg = selected ? CardSelectedBack : data.Highlight ? CardHighlightBack : CardBack;
                Color leftCol = selected ? Gold : data.Highlight ? Gold : (data.BadgeColor != 0 ? Rgba(data.BadgeColor) : Edge);
                card.style.backgroundColor = bg;
                card.style.borderLeftColor = leftCol;
                card.style.borderTopColor = CardBorder;
                card.style.borderRightColor = CardBorder;
                card.style.borderBottomColor = CardBorder;
                card.style.opacity = data.Muted ? 0.56f : 1f;

                var topLine = card[0];
                var leftHead = topLine[0];
                var badge = (Label)leftHead[0];
                var title = (Label)leftHead[1];
                var mark = (Label)topLine[1];
                var chips = card[1];
                var sub = (Label)card[2];

                bool hasBadge = data.Badge.Length > 0;
                badge.style.display = hasBadge ? DisplayStyle.Flex : DisplayStyle.None;
                if (hasBadge)
                {
                    badge.text = data.Badge;
                    badge.style.backgroundColor = data.BadgeColor != 0 ? Rgba(data.BadgeColor) : Top;
                    badge.style.color = data.BadgeTextColor != 0 ? Rgba(data.BadgeTextColor) : (Color)new Color32(10, 18, 22, 255);
                }

                title.text = data.Title;
                title.style.color = selected ? SelectedText : data.Muted ? Muted : TextColor;

                bool hasMark = data.Mark.Length > 0;
                mark.style.display = hasMark ? DisplayStyle.Flex : DisplayStyle.None;
                if (hasMark)
                {
                    mark.text = data.Mark;
                    mark.style.color = data.MarkColor != 0 ? Rgba(data.MarkColor) : Top;
                }

                bool hasChips = data.Chips.Count > 0;
                chips.style.display = hasChips ? DisplayStyle.Flex : DisplayStyle.None;
                DropCut(chips);
                while (chips.childCount > data.Chips.Count) chips.RemoveAt(chips.childCount - 1);
                while (chips.childCount < data.Chips.Count)
                {
                    var chip = TextLabel(11, TextColor);
                    chip.style.paddingLeft = 5; chip.style.paddingRight = 5;
                    chip.style.paddingTop = 1; chip.style.paddingBottom = 1;
                    chip.style.marginRight = 4; chip.style.marginBottom = 2;
                    chip.style.borderLeftWidth = 1; chip.style.borderRightWidth = 1;
                    chip.style.borderTopWidth = 1; chip.style.borderBottomWidth = 1;
                    chip.style.whiteSpace = WhiteSpace.NoWrap;
                    Round(chip, 3);
                    chips.Add(chip);
                }
                for (int c = 0; c < data.Chips.Count; c++)
                {
                    var cd = data.Chips[c];
                    var cl = (Label)chips[c];
                    cl.text = cd.Text;
                    cl.style.backgroundColor = cd.Muted ? ChipMutedBack : ChipBack;
                    Color bc = cd.Color != 0 ? Rgba(cd.Color) : (cd.Muted ? ChipMutedBorder : ChipBorder);
                    cl.style.borderLeftColor = bc; cl.style.borderRightColor = bc;
                    cl.style.borderTopColor = bc; cl.style.borderBottomColor = bc;
                    cl.style.color = cd.Muted ? Muted : (cd.Color != 0 ? Rgba(cd.Color) : TextColor);
                }
                if (data.CutChips > 0) SayCut(chips, "+" + data.CutChips);

                bool hasSub = data.Sub.Length > 0;
                sub.style.display = hasSub ? DisplayStyle.Flex : DisplayStyle.None;
                if (hasSub) sub.text = data.Sub;
            }
            if (item.Cut > 0) SayCut(content, ModHost.CutNote(item.Cut, "card", "cards keep their first " + ModHost.MaxCards));

            if (itemIndex < v.CardScrollVersions.Count && v.CardScrollVersions[itemIndex] != item.ScrollVersion)
            {
                v.CardScrollVersions[itemIndex] = item.ScrollVersion;
                float delta = item.ScrollDelta;
                item.ScrollDelta = 0f;
                ScrollCardsBy(scroll, delta);
            }
        }

        private static void ScrollCardsBy(ScrollView scroll, float delta)
        {
            if (Mathf.Abs(delta) < 0.01f) return;
            var off = scroll.scrollOffset;
            float maxY = scroll.verticalScroller != null ? Math.Max(0f, scroll.verticalScroller.highValue) : float.MaxValue;
            off.y = Mathf.Clamp(off.y + delta, 0f, maxY);
            scroll.scrollOffset = off;
        }

        private bool _padL2Held, _padR2Held;

        /// <summary>Test seam: the pad scroll's frame time, where an EditMode test has no frames (null: the game's
        /// unscaled delta). Read once per scroll, boxed nowhere. Public like the other ForTest seams: this assembly
        /// has no InternalsVisibleTo for the EditMode tests.</summary>
        public static float? PadScrollFrameForTest;

        /// <summary>
        /// Lane B421: gamepad Right Stick Y scrolls the visible scrollable <c>cards</c> list (B464 review: or a <c>list</c>
        /// or <c>flow</c> with more to show than the window's body) without touching D-pad,
        /// left stick, or face buttons (which FFX's Mix grid uses); L2 collapses/expands a collapsible window, R2 pages.
        /// Lane B610: what the window would take is said each frame (<see cref="ModWindowInput"/>), so the game and the cameras
        /// leave it alone from the first frame of a push. Zero allocations.
        /// </summary>
        private void GamepadScroll()
        {
            if (ModKeys.QuestionHasKeys)
            {
                // the stick scrolls the question, not the window under it; a trigger held since then is no press afterwards
                _padL2Held = _padR2Held = true;
                ModWindowInput.SetWheel(false);
                ModWindowInput.SetPad(false, false, false);
                return;
            }
            ModWindowInput.SetWheel(_hover != null && _hover.Shown && Scrolls(_hover));
            // Lane B400 (review): over FFXU's Esc menu alone the overlays count as hidden and a "pc_menu" window is up
            // all the same, so the stick scrolls its body there too (a capped checklist). The triggers stay the menu's.
            bool overMenu = _hidden && _pcActive;
            if (_nameEntryOpen || (_hidden && !overMenu)) { ModWindowInput.SetPad(false, false, false); return; }
            var pad = FfxuKeys.WindowPad();
            if (pad == null) { _padL2Held = _padR2Held = false; ModWindowInput.SetPad(false, false, false); return; }
            float rsy = pad.rightStick.y.ReadValue();
            bool l2 = pad.leftTrigger.ReadValue() > 0.5f;
            bool r2 = pad.rightTrigger.ReadValue() > 0.5f;
            bool l2Edge = l2 && !_padL2Held;
            bool r2Edge = r2 && !_padR2Held;
            _padL2Held = l2;
            _padR2Held = r2;
            if (overMenu) l2Edge = r2Edge = false;
            if (DeveloperScreenHasPad) { ModWindowInput.SetPad(false, false, false); return; }

            var target = PadTarget(out var scroll);
            bool folds = target != null && target.Window.Collapsible && !overMenu;
            bool scrolls = target != null && !target.Window.Collapsed && MoreToShow(scroll) > 0.5f;
            ModWindowInput.SetPad(scrolls, folds, scrolls && !overMenu);
            if (l2Edge && folds)
            {
                _host.ToggleFold(target.Window);
                ApplyFold(target);
            }
            if (!scrolls || target.Window.Collapsed) return;
            if (r2Edge) ScrollCardsBy(scroll, 140f);
            else if (Mathf.Abs(rsy) >= 0.2f)
            {
                float dt = PadScrollFrameForTest ?? Math.Min(0.05f, Time.unscaledDeltaTime);
                ScrollCardsBy(scroll, -rsy * 360f * dt);
            }
        }

        /// <summary>Lane B610: the Room graph and the ATEL view cover the windows, which are not hidden under them, and work with the
        /// right stick and the triggers themselves. Not every screen that holds the game's input
        /// (<see cref="GameHost.Captured"/>): the airship map does, and gives a window over it the pad.</summary>
        private static bool DeveloperScreenHasPad => FFXU.Runtime.DebugTools.RoomGraphView.Open || FFXU.Runtime.DebugTools.AtelView.Open;

        /// <summary>The top-most shown window the pad works (null for none), and what of it scrolls: a cards list, a list or a
        /// chart with more than fits, or its body.</summary>
        private View PadTarget(out ScrollView scroll)
        {
            var windows = _host.Windows;
            for (int i = windows.Count - 1; i >= 0; i--)
            {
                var w = windows[i];
                if (!_views.TryGetValue(w, out var v) || !v.Shown) continue;
                // Round 3 (lead): a max_height window's body is itself a scroll view (the checklist's unfolded rows), so the
                // stick scrolls it too when the window has no Cards list; lane B610: a resizable window's as well.
                var body = BodyScrollOf(v);
                for (int k = 0; k < v.Kinds.Count; k++)
                {
                    if (ScrollAt(v, k) is { } sv && ((v.Kinds[k] == ModItemKind.Cards && (body == null || MoreToShow(sv) > 0.5f || !(MoreToShow(body) > 0.5f)))
                        // B464 review: a list or a chart with more than fits takes the stick as a cards list does, unless the
                        // window's body has more to show than it does (a list cut a little, over a long text); one that fits
                        // leaves the stick to the body
                        || ((IsRoomItem(v, k) || k < v.Parts.Count) && MoreToShow(sv) > 0.5f && (body == null || MoreToShow(sv) >= MoreToShow(body)))))
                    {
                        scroll = sv;
                        return v;
                    }
                }
                if (body != null && (w.Collapsible || MoreToShow(body) > 0.5f)) { scroll = body; return v; }
            }
            scroll = null;
            return null;
        }

        /// <summary>Lane B610: something in the window has more than it shows, so the wheel over it scrolls.</summary>
        private static bool Scrolls(View v)
        {
            if (v.Window.Collapsed) return false;
            if (BodyScrollOf(v) is { } body && MoreToShow(body) > 0.5f) return true;
            for (int k = 0; k < v.Items.Count; k++)
                if (ScrollAt(v, k) is { } sv && MoreToShow(sv) > 0.5f) return true;
            return false;
        }

        /// <summary>B464 review: the least a list keeps of its rows when the window it is in runs out of room (about three).</summary>
        private const float ListMinHeight = 80f;

        private void List(View v, ScrollView scroll, int index, ModItem item)
        {
            var w = v.Window;
            var list = scroll.contentContainer;
            DropCut(list);
            while (list.childCount > item.Rows.Count) list.RemoveAt(list.childCount - 1);
            while (list.childCount < item.Rows.Count)
            {
                int row = list.childCount + 1;
                var b = new Button { focusable = false };
                // B523 review: a row's words wrap inside the list (at its spaces; a word too long for the row breaks and
                // goes on) and the row is as tall as its lines. A button keeps its words on one line: a rule's label wider
                // than the list was cut at the list's edge, mid-word ("(malboro_sv").
                b.style.whiteSpace = WhiteSpace.Normal;
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                b.style.marginLeft = 0; b.style.marginRight = 0; b.style.marginTop = 0; b.style.marginBottom = 0;
                b.style.paddingTop = 3; b.style.paddingBottom = 3; b.style.paddingLeft = ListPad; b.style.paddingRight = ListPad;
                b.style.borderLeftWidth = 3; b.style.borderRightWidth = 0; b.style.borderTopWidth = 0;
                b.style.borderBottomWidth = 1; b.style.borderBottomColor = (Color)new Color32(52, 89, 96, 255);
                b.style.fontSize = 15;
                b.style.backgroundColor = new Color(0, 0, 0, 0);
                b.RegisterCallback<PointerEnterEvent>(_ => { if (b.userData is not true) b.style.backgroundColor = ButtonHover; });
                b.RegisterCallback<PointerLeaveEvent>(_ => { if (b.userData is not true) b.style.backgroundColor = new Color(0, 0, 0, 0); });
                b.clicked += () => Clicked(w, scroll, row);
                FoldMark.Attach(b, ListFoldBox);
                list.Add(b);
            }
            for (int i = 0; i < item.Rows.Count; i++)
            {
                var b = (Button)list[i];
                bool selected = item.Selected == i + 1;
                // Lane B460: a row that starts with "▸ "/"▾ " (a region that opens, say) draws a chevron in a fixed box
                // and the rest of its words, so they sit at one x folded and open
                string text = item.Rows[i];
                bool folds = FoldMark.Split(text, out bool open, out string rest);
                var mark = FoldMark.Of(b);
                FoldMark.Set(mark, folds, open, ListPad);
                if (folds) text = rest;
                if (b.text != text) b.text = text;
                if (folds) FoldMark.Tint(mark, selected ? SelectedText : TextColor);
                b.userData = selected;
                b.style.backgroundColor = selected ? Selected : new Color(0, 0, 0, 0);
                b.style.borderLeftColor = selected ? Gold : new Color(0, 0, 0, 0);
                b.style.color = selected ? SelectedText : TextColor;
            }
            if (item.Cut > 0) SayCut(list, ModHost.CutNote(item.Cut, "row", "a list keeps its first " + ModHost.MaxListRows));
            // B464 review: once this is laid out, a selected row that is new to the list is brought into view (it may be under
            // the fold); one the list had before is left where the player scrolled to
            if (item.Selected != v.RevealRow || index != v.RevealRowList)
            {
                v.RevealRow = item.Selected;
                v.RevealRowList = index;
                v.RevealList = index + 1;
            }
        }

        /// <summary>B464 review: scrolls the list item at <paramref name="index"/> so its selected row is on show: one the list
        /// was given selected, or one picked while the list was scrolled. Called from the tick after the list was drawn, when
        /// its layout is the new one. Nothing to do while every row fits.</summary>
        private static void RevealSelected(View v, int index)
        {
            if (index < 0 || index >= v.Items.Count || !(v.Items[index] is ScrollView scroll)) return;
            var item = v.Window.Items[index];
            RevealRow(scroll, item.Selected);
        }

        private static void RevealRow(ScrollView scroll, int number)
        {
            var list = scroll.contentContainer;
            if (number < 1 || number > list.childCount) return;
            var row = list[number - 1];
            float top = scroll.scrollOffset.y;
            float bottom = top + scroll.contentViewport.layout.height;
            if (row.layout.yMin < top) scroll.scrollOffset = new Vector2(scroll.scrollOffset.x, row.layout.yMin);
            else if (row.layout.yMax > bottom) scroll.scrollOffset = new Vector2(scroll.scrollOffset.x, row.layout.yMax - scroll.contentViewport.layout.height);
        }

        private const float ScrollbarGap = 4f;

        /// <summary>B464 review: a list (or cards) that scrolls keeps the last 4 px of its rows clear of its scrollbar; one
        /// that fits keeps the width it always had. Runs when the list's own boxes change, not each frame.</summary>
        private static void ListGeometry(GeometryChangedEvent e)
        {
            // (the scroll view is further up than the viewport's parent: a box for the viewport and the scrollbar is between)
            if (!(e.target is VisualElement target) || !(target.GetFirstAncestorOfType<ScrollView>() is { } scroll)) return;
            float want = scroll.contentContainer.layout.height > scroll.contentViewport.layout.height + 0.5f ? ScrollbarGap : 0f;
            if (Mathf.Abs(scroll.contentContainer.resolvedStyle.paddingRight - want) > 0.01f) scroll.contentContainer.style.paddingRight = want;
        }

        /// <summary>The scroll area a window's body is in where the body scrolls: a max_height window's since lane B400's
        /// round 3 (the body is the scroll's one child), a resizable window's since lane B506 (the body is the scroll's
        /// content). Found as the scroll area above the body, so it is either's. Null where the body is a plain box.</summary>
        private static ScrollView BodyScrollOf(View v)
        {
            var body = v.Body;
            if (body == null) return null;
            for (var e = body.parent; e != null && e != v.Root; e = e.parent)
                if (e is ScrollView scroll) return scroll;
            return null;
        }

        /// <summary>B464 review: the height FitRoomItems wrote on a scroll area, in pixels; NaN where it wrote none. An unset
        /// Length reads as 0 px, which is never a height this file wrote.</summary>
        private static float ScrollRoomOf(ScrollView scroll)
        {
            var st = scroll.style.height;
            return st.keyword == StyleKeyword.Undefined && st.value.unit == LengthUnit.Pixel && st.value.value > 0.5f ? st.value.value : float.NaN;
        }

        /// <summary>A list, a chart or a cards list: an item that is a scroll area as tall as its content when nothing bounds
        /// it, so it is given room (<see cref="FitRoomItems"/>), unless a chart has a max_height of its own. A cards list
        /// with one keeps it as its ceiling (lane B537: a cards list was never given room, so it stood at a mod's fixed cap
        /// in a tall window with the panel empty under it).</summary>
        /// <remarks>One inside a section or a column (API 66) has a height of its own (<see cref="HalfScreen"/>).</remarks>
        private static bool IsRoomItem(View v, int i) =>
            (v.Kinds[i] == ModItemKind.List || v.Kinds[i] == ModItemKind.Flow || v.Kinds[i] == ModItemKind.Cards) && !Nested(v, i);

        /// <summary>B464 review: what a scroll area has below its box, in pixels (0 where everything fits).</summary>
        private static float MoreToShow(ScrollView scroll) =>
            scroll.contentContainer.layout.height - scroll.contentViewport.layout.height;

        /// <summary>B464 review: the share of a window's first screen that what follows a list may take whole. A rest that
        /// asks for no more is shown whole and the list takes what is left; a taller rest gets this much, is cut there (the
        /// window's body scrolls) and the list keeps the other part: a list is never crushed for a rest that is cut anyway.
        /// At 720 px the screen is 642: the editor's detail section and its buttons are 333 (52%) and stay whole beside a
        /// long rule list, which keeps 309; the checklist's member rows are cut at 353 and its eleven groups (308) keep
        /// 289, the last of them under the list's own fold (GamepadScroll gives the stick to the body there).</summary>
        private const float RestShare = 0.55f;

        /// <summary>B523 review: takes back the height <see cref="FitRoomItems"/> wrote on each list and chart of a window
        /// whose body no longer scrolls (see <see cref="Layout"/>).</summary>
        private static void ReleaseRoomItems(View v)
        {
            var items = v.Window.Items;
            int count = Math.Min(Math.Min(v.Kinds.Count, v.Items.Count), items.Count);
            for (int i = 0; i < count; i++)
            {
                if (!(v.Items[i] is ScrollView scroll) || !IsRoomItem(v, i)) continue;
                if (!float.IsNaN(ScrollRoomOf(scroll))) ReleaseRoom(scroll);
            }
        }

        /// <summary>Takes the height <see cref="FitRoomItems"/> wrote off a scroll area, so it is as tall as its content again,
        /// as an item never given room is. <see cref="StyleKeyword.Null"/> is the style the tree had before anything was
        /// written; <see cref="StyleKeyword.Undefined"/> lays the area out at 0 px (B523 review: a list that fitted again
        /// stood at its 80 px minimum, and a window whose cap came off kept that for its list).</summary>
        private static void ReleaseRoom(ScrollView scroll) => scroll.style.height = new StyleLength(StyleKeyword.Null);

        /// <summary>
        /// B464 review: in a window whose body scrolls nothing gives a list room: the body's content is as tall as its items.
        /// Left so, a 63-rule list stood 2,000 px tall in a 696 px window and the rule's own section and buttons were that far
        /// down the body's scroll. A list here (and a chart without a max_height of its own, which was squeezed the same way
        /// before bodies scrolled) takes the room that leaves everything else on the window's first screen, and never more
        /// than its own rows; more than one share what is left levelly, one that fits keeping its rows. What follows the
        /// list is shown whole while it asks for no more than <see cref="RestShare"/> of that screen; a taller rest gets that
        /// much and the list keeps the rest, down to <see cref="ListMinHeight"/>. A cards list (lane B537) has the same room
        /// and two rules more: in a window of a height of its own it is as tall as its room under a few cards too, and it is
        /// never given less than three of its rows. The screen is the body's at the window's
        /// most (its max_height, the layer's room, a height of its own) or at its whole content, whichever is less — in a
        /// window of a height of its own, at its most whatever its content — and not the window as it stands, which is only as tall as what it shows, so a list fitted to that would never grow back when
        /// the layer grows. It clips and scrolls inside that. The height is written as the item's height, not a max height: a
        /// height lays its own boxes out inside it, so its scrollbar has the rows to scroll. In a plain body nothing is
        /// written: there UI Toolkit's own squeeze gives a list what the rest leaves (a window of a fixed height). Read from
        /// the layout of the frame before, so a window just shown or just given rows stands one frame at most unbounded.
        /// </summary>
        private static void FitRoomItems(View v)
        {
            var body = BodyScrollOf(v);
            if (body == null) return;
            float screen = body.contentViewport.layout.height;
            if (float.IsNaN(screen) || screen < ListMinHeight) return;
            var root = v.Root;
            var items = v.Window.Items;
            int count = Math.Min(Math.Min(v.Kinds.Count, v.Items.Count), items.Count);
            // a chart with a max_height of its own keeps its box: it is the rest
            bool Fitted(int i) => v.Items[i] is ScrollView && IsRoomItem(v, i) && !(v.Kinds[i] == ModItemKind.Flow && items[i].MaxHeight > 0f);
            // the window's frame and title: what it has outside its body's screen
            float chrome = root.layout.height - screen;
            float rest = body.contentContainer.layout.height, rowsAll = 0f;
            int lists = 0;
            for (int i = 0; i < count; i++)
            {
                if (!Fitted(i)) continue;
                var item = (ScrollView)v.Items[i];
                rest -= item.layout.height;
                rowsAll += item.contentContainer.layout.height;
                lists++;
            }
            // The body's screen with nothing fitted: the least of the window's most (max_height, the layer's room, a height of
            // its own) and its whole content. Less what the rest takes (RestShare), that is what the lists have to share.
            var cap = root.style.maxHeight;
            float most = cap.keyword == StyleKeyword.Undefined && cap.value.unit == LengthUnit.Pixel ? cap.value.value : float.PositiveInfinity;
            var own = root.style.height;
            // a window of a height of its own (a size the player dragged it to, or the mod's): its content can be shorter than it
            bool sized = own.keyword == StyleKeyword.Undefined && own.value.unit == LengthUnit.Pixel && own.value.value > 0.5f;
            if (sized) most = Mathf.Min(most, own.value.value);
            // A window of a height of its own (lane B537) has its screen whatever its content: there a cards list fills it.
            float whole = sized ? most - chrome : Mathf.Min(most, chrome + rest + rowsAll) - chrome;
            float left = whole - Mathf.Min(rest, RestShare * whole);
            // The level they share at: a list with fewer rows than the level keeps them, the others share what is left. Each
            // turn the level rises and settles at least one list, so there are never more turns than lists.
            float level = lists > 0 ? left / lists : 0f;
            for (int turn = 0; turn < count; turn++)
            {
                float used = 0f;
                int over = 0;
                for (int i = 0; i < count; i++)
                {
                    if (!Fitted(i)) continue;
                    float rows = ((ScrollView)v.Items[i]).contentContainer.layout.height;
                    if (rows <= level + 0.5f) used += rows; else over++;
                }
                if (over == 0 || over == lists) break;
                float next = (left - used) / over;
                bool same = Mathf.Abs(next - level) < 0.01f;
                level = next;
                lists = over;
                if (same) break;
            }
            float room = Mathf.Max(ListMinHeight, level);
            for (int i = 0; i < count; i++)
            {
                if (!Fitted(i)) continue;
                var scroll = (ScrollView)v.Items[i];
                float rows = scroll.contentContainer.layout.height;
                float has = ScrollRoomOf(scroll);
                // Lane B537: a cards list is given room like a list, with two rules of its own. In a window of a height of its
                // own it fills its room with three cards or thirty: its box ends where the window's content does (it stood at a
                // mod's fixed cap in a tall window, the panel empty under it). And whatever follows it never takes the room of
                // three of its rows: a picked card's detail may have most of the first screen, not the cards it belongs to.
                float here = room;
                bool cards = v.Kinds[i] == ModItemKind.Cards;
                if (cards)
                {
                    // three of its rows: the third of what is in it from the top, or three of its average card, the taller
                    var content = scroll.contentContainer;
                    int n = content.childCount;
                    if (n > 0)
                    {
                        float three = 3f * rows / n;
                        if (n >= 3) three = Mathf.Max(three, content[2].layout.yMax - content[0].layout.yMin);
                        here = Mathf.Max(here, Mathf.Min(three, Mathf.Min(rows, whole)));
                    }
                }
                if ((cards && sized) || rows > here + 0.5f)
                {
                    // (NaN is never more than anything: "no height yet" is written too)
                    if (float.IsNaN(has) || Mathf.Abs(has - here) > 0.5f) scroll.style.height = here;
                }
                else if (!float.IsNaN(has)) ReleaseRoom(scroll);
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

        /// <summary>The pointer is over a window whose <c>on_key</c> hears the keys now (over the Esc menu they stay the menu's:
        /// lane B422).</summary>
        private bool HoverHearsKeys => !_nameEntryOpen && !_pcOpen && _hover != null && _hover.Shown && _hover.Window.WantsKeys;

        /// <summary>Lane B610: a key pressed now goes to a window of <paramref name="modId"/> (its <c>on_key</c>), so the
        /// mod's own bound key is not raised for it as well.</summary>
        /// <remarks>API 66: a window that only names keys (<c>keys</c>) takes those, while the mouse is in use, and leaves the mod's others.</remarks>
        internal bool TakesKeysOf(string modId, Key key) => HoverHearsKeys && string.Equals(_hover.Window.ModId, modId, StringComparison.Ordinal)
            && (_hover.Window.NamedKeys.ContainsKey(key) ? PointerInUse(Now66) : _hover.Window.OnKey != null);

        private void Keys()
        {
            if (!HoverHearsKeys || FfxuKeys.ScreenKeyboard() is not { } k) return;
            if (!k.anyKey.wasPressedThisFrame) return;
            var w = _hover.Window;
            foreach (var control in k.allKeys)
            {
                if (control == null || !control.wasPressedThisFrame) continue;
                if (control.keyCode == Key.Escape || w.NamedKeys.ContainsKey(control.keyCode)) continue; // (a named one: ReadKeys)
                _host.WindowKey(w, control.keyCode.ToString());
                if (!_views.ContainsKey(w) || ModKeys.QuestionHasKeys) return; // closed, or it asked: the next key is the question's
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

        /// <summary>Lane B460: a shown window's fold mark: null when it has none, true pointing down (open), false right
        /// (folded); null too when the window isn't drawn (for the self-tests).</summary>
        internal bool? DrawnFold(ModWindow w) => _views.TryGetValue(w, out var v) && v.Shown ? FoldMark.State(v.FoldMark) : null;

        /// <summary>True when <paramref name="w"/> is currently visible on screen.</summary>
        internal bool IsShown(ModWindow w) => _views.TryGetValue(w, out var v) && v.Shown;

        /// <summary>EditMode &amp; live self-tests (lane B506): how many card rows of item
        /// <paramref name="itemIndex"/> sit fully inside the shown window's bounds and, where the item is a scroll area,
        /// inside its own box too (lane B537), 0 when it isn't drawn. A card scrolled or cut off does not count.</summary>
        public int VisibleCardRowsForTest(ModWindow w, int itemIndex) => VisibleCardRows(w, itemIndex, out _);

        private int VisibleCardRows(ModWindow w, int itemIndex, out List<string> titles)
        {
            titles = null;
            if (!_views.TryGetValue(w, out var v) || !v.Shown || itemIndex < 0 || itemIndex >= v.Items.Count) return 0;
            var root = v.Root.worldBound;
            var host = v.Items[itemIndex];
            // a Cards item is a ScrollView (API 50): its rows live in the content container, not among
            // the scroll view's own children
            var content = host is ScrollView scroll ? scroll.contentContainer : host;
            // Lane B537 (the lead's review of the stills): a row the list's own box cuts off, or that is scrolled out of
            // it, is not shown though it lies inside the window. It counted, so "13 of 13 cards show" passed over a list
            // three cards tall with the panel empty under it.
            var clip = root;
            if (host is ScrollView sc)
            {
                var box = sc.contentViewport.worldBound;
                clip = Rect.MinMaxRect(Mathf.Max(root.xMin, box.xMin), Mathf.Max(root.yMin, box.yMin),
                    Mathf.Min(root.xMax, box.xMax), Mathf.Min(root.yMax, box.yMax));
            }
            titles = new List<string>();
            int n = 0;
            for (int i = 0; i < content.childCount; i++)
            {
                var b = content[i].worldBound;
                if (b.width < 1f || b.height < 1f || content[i].name == CutName) continue;
                if (b.yMin >= clip.yMin - 0.5f && b.yMax <= clip.yMax + 0.5f)
                {
                    n++;
                    var title = content[i].Q<TextElement>(name: "mod-card-title");
                    if (title != null) titles.Add(title.text);
                }
            }
            return n;
        }

        /// <summary>Lane B537: the titles of the cards of item <paramref name="itemIndex"/> that are whole inside the
        /// list's own box (the self-test's scrolled-to-the-end check names the last card); null where it is no cards
        /// list or the window isn't drawn.</summary>
        public List<string> VisibleCardTitlesForTest(ModWindow w, int itemIndex)
        {
            VisibleCardRows(w, itemIndex, out var titles);
            return titles;
        }

        /// <summary>Lane B537 (the lead's review of the stills): how many panel units of a shown window's content bottom are
        /// left empty under item <paramref name="itemIndex"/> (0 where its box ends there, negative where it passes it; a
        /// list's own bottom margin is a few), where the item is a scroll area in a window whose body scrolls (a cards
        /// list takes that room, <see cref="FitRoomItems"/>). NaN when the window isn't drawn or is folded, or has
        /// neither.</summary>
        public float CardsFillGapForTest(ModWindow w, int itemIndex)
        {
            if (!_views.TryGetValue(w, out var v) || !v.Shown || w.Collapsed || itemIndex < 0 || itemIndex >= v.Items.Count
                || !(v.Items[itemIndex] is ScrollView scroll) || BodyScrollOf(v) == null) return float.NaN;
            return BodyScrollOf(v).contentViewport.worldBound.yMax - scroll.contentViewport.worldBound.yMax;
        }

        /// <summary>Lane B537: how far item <paramref name="itemIndex"/>'s scroll area has left to scroll down, in panel
        /// units (0 at its end, and where everything fits); NaN where it is no scroll area or the window isn't drawn.</summary>
        public float CardsScrollRemainForTest(ModWindow w, int itemIndex)
        {
            if (!_views.TryGetValue(w, out var v) || !v.Shown || itemIndex < 0 || itemIndex >= v.Items.Count
                || !(v.Items[itemIndex] is ScrollView scroll)) return float.NaN;
            // what its scroller may still give: its most, less where it is (MoreToShow is all that lies below the box, at
            // the end of a scroll as much as at its top)
            return Mathf.Max(0f, scroll.verticalScroller.highValue - scroll.scrollOffset.y);
        }

        /// <summary>Lane B537: scrolls item <paramref name="itemIndex"/>'s scroll area by <paramref name="by"/> panel
        /// units as the wheel does (clamped to what it has); false where it is no scroll area or the window isn't drawn.</summary>
        public bool ScrollCardsForTest(ModWindow w, int itemIndex, float by)
        {
            if (!_views.TryGetValue(w, out var v) || !v.Shown || itemIndex < 0 || itemIndex >= v.Items.Count
                || !(v.Items[itemIndex] is ScrollView scroll)) return false;
            ScrollCardsBy(scroll, by);
            return true;
        }

        /// <summary>Review B535: how many of the top-level drawn rows of item <paramref name="itemIndex"/>
        /// (the item's direct children — its labels, not row buttons) sit fully inside the shown window's
        /// bounds, 0 when it isn't drawn. An item below the window's fold counts nothing — the unfolded
        /// fiends of lane B535 rendered below the fold of the default-height window while their item list
        /// said "unfolded".</summary>
        public int VisibleRowsForTest(ModWindow w, int itemIndex)
        {
            if (!_views.TryGetValue(w, out var v) || !v.Shown || itemIndex < 0 || itemIndex >= v.Items.Count) return 0;
            var root = v.Root.worldBound;
            VisualElement host = v.Items[itemIndex];
            // a leaf item (a Text heading draws as the label itself) has no children to count: test the
            // element itself; a row item's direct children are its labels (descendants would count each
            // label's own inner text element too, inflating one row to many)
            int n = 0;
            if (host.childCount == 0)
            {
                var b = host.worldBound;
                if (b.width >= 1f && b.height >= 1f && b.yMin >= root.yMin - 0.5f && b.yMax <= root.yMax + 0.5f) n++;
                return n;
            }
            for (int i = 0; i < host.childCount; i++)
            {
                var b = host[i].worldBound;
                if (b.width < 1f || b.height < 1f) continue;
                if (b.yMin >= root.yMin - 0.5f && b.yMax <= root.yMax + 0.5f) n++;
            }
            return n;
        }

        /// <summary>Live panel-space worldBound of a shown window, or null when hidden (for self-tests).</summary>
        internal Rect? WorldBoundOf(ModWindow w) => _views.TryGetValue(w, out var v) && v.Shown ? v.Root.worldBound : (Rect?)null;
        /// <summary>For the self-tests (lane B610): a shown resizable window's grip, in panel coordinates.</summary>
        internal Rect? GripBound(ModWindow w) => _views.TryGetValue(w, out var v) && v.Shown && v.Grip?.parent != null ? v.Grip.worldBound : (Rect?)null;
        /// <summary>For the self-tests: how far a window's body is scrolled, in panel pixels (0 for one that does not).</summary>
        internal float BodyScrolled(ModWindow w) => _views.TryGetValue(w, out var v) && BodyScrollOf(v) is { } body ? body.scrollOffset.y : 0f;
        /// <summary>For the self-tests: a point of the windows' panel in the Input System's screen pixels (from the bottom left).</summary>
        internal Vector2 ScreenOf(Vector2 panel)
        {
            var root = _safe.panel.visualTree.worldBound;
            return new Vector2(panel.x * Screen.width / root.width, Screen.height - panel.y * Screen.height / root.height);
        }
        /// <summary>The visible area a shown window's UI panel draws into, in the same panel coordinates as
        /// WorldBoundOf (NOT screen pixels — the panel maps onto the screen with a scale factor; the self-test's
        /// off-screen checks compare a drawn bound against this, never against Screen.width/height).</summary>
        internal Rect? VisibleBoundOf(ModWindow w) =>
            _views.TryGetValue(w, out var v) && v.Shown && v.Root.panel?.visualTree.worldBound is { } r && r.width > 1f && r.height > 1f
                ? r : (Rect?)null;

        /// <summary>The row texts a shown window draws now, in draw order: a list item contributes each row button's
        /// text (a fold mark draws separately, so a folded group row reads "Al Bhed Primers (0/26)" without its
        /// chevron), the other items their labels; null when the window isn't drawn. The self-test's drawn-window
        /// check reads this, not the mod's log line — the lead's rule: the screen, not what the mod says it drew.</summary>
        internal List<string> DrawnRows(ModWindow w)
        {
            if (!_views.TryGetValue(w, out var v) || !v.Shown) return null;
            var rows = new List<string>();
            for (int i = 0; i < v.Items.Count; i++)
            {
                // Lane B537: braced on purpose. Unbraced, the else below bound to the row test inside the for loop, so
                // no item but a list ever gave a row (a window of plain text read as empty: the live counter check).
                if (v.Kinds[i] == ModItemKind.List)
                {
                    for (int r = 0; r < v.Items[i].childCount; r++)
                        if (v.Items[i][r] is Button { } b) rows.Add(b.text);
                }
                else if (v.Items[i] is TextElement own) rows.Add(own.text); // a bare label item (a chip's count) is its own element
                else if (i < v.Parts.Count && v.Parts[i].Holder != null) // what it holds are items of their own
                {
                    if (v.Parts[i].Item.Text.Length > 0) rows.Add(v.Parts[i].Item.Text);
                }
                else
                {
                    foreach (var t in v.Items[i].Query<TextElement>().ToList()) rows.Add(t.text);
                }
            }
            return rows;
        }

        /// <summary>EditMode tests: <see cref="DrawnRows"/>, the texts a shown window draws now.</summary>
        public List<string> DrawnRowsForTest(ModWindow w) => DrawnRows(w);

        /// <summary>EditMode tests: true when pointer is over or actively dragging an interactive/draggable window.</summary>
        public bool PointerOverForTest => PointerOver;

        /// <summary>The pointer is over a window that takes it (click-to-move and the game leave the click alone).</summary>
        internal bool PointerOver =>
            (_draggingView != null && _draggingView.Shown && _draggingView.Drag is { IsDragging: true })
            || (_hover != null && _hover.Shown && (_hover.Window.Interactive || _hover.Window.Collapsible || _hover.Window.Draggable || _hover.Window.Closable || _hover.Window.Resizable));

        private void SyncHover() => ModKeys.PointerOverWindow = PointerOver;

        internal void Dispose()
        {
            _texts.Dispose();
            Dispose66();
            foreach (var v in _views.Values) { v.Drag?.Dispose(); v.Root.RemoveFromHierarchy(); }
            _views.Clear();
            _full?.RemoveFromHierarchy();
            _safe?.RemoveFromHierarchy();
            _overPassword?.RemoveFromHierarchy();
            _overSphere?.RemoveFromHierarchy();
            _overPc?.RemoveFromHierarchy();
            _overHud?.RemoveFromHierarchy();
            _overHudFull?.RemoveFromHierarchy();
            _full = _safe = _overPassword = _overSphere = _overPc = _overHud = _overHudFull = null;
            foreach (var t in _images.Values) if (t != null) UnityEngine.Object.Destroy(t);
            _images.Clear();
            ModWindowInput.Clear();
            _hover = null;
            _draggingView = null;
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
        /// Over FFXU's Esc menu (<paramref name="pcMenuOpen"/>, API 35, lane B422) only windows with
        /// <see cref="ModShow.PcMenu"/> show, and not while <paramref name="pcOtherHidden"/> (a movie, the map, a save screen
        /// or the game's own Esc menu) is true.
        /// </summary>
        public static bool ShouldShow(ModShow show, bool baseHidden, bool nameEntryOpen, bool passwordOpen, bool battle, bool gameMenu,
            bool sphereOpen = false, bool pcMenuOpen = false, bool pcOtherHidden = false)
        {
            if (baseHidden)
            {
                // Lane B422 (API 35): over FFXU's Esc menu alone a "pc_menu" window stays up; a movie, the map, a save screen or
                // the game's own Esc menu hides it with the rest, as do a name entry and the sphere screen
                if (pcMenuOpen && (show & ModShow.PcMenu) != 0) return !pcOtherHidden && !nameEntryOpen && !sphereOpen;
                return false;
            }
            if (sphereOpen) return (show & ModShow.Sphere) != 0;
            if (nameEntryOpen) return passwordOpen && (show & ModShow.Password) != 0;
            return gameMenu ? (show & ModShow.Menus) != 0 : battle ? (show & ModShow.Battle) != 0 : (show & ModShow.Field) != 0;
        }
    }

    /// <summary>The frame of a mod window (lane B291: public so EditMode can check it without a panel).</summary>
    public static class ModWindowFrame
    {
        /// <summary>A window's frame: bare (no panel), blitz-card look (API 21, Remastered + Classic), or padded <c>ui-panel</c>.</summary>
        /// <param name="opaque">Kept from B422 (over FFXU's Esc menu). B464 makes every framed window opaque in both
        /// looks: a see-through frame lets the window behind read through, so the parameter no longer changes the alpha.</param>
        /// <param name="collapsed">Lane B538: the window is folded to its title bar, so the frame closes under the title.</param>
        public static void Apply(VisualElement root, bool bare, float width, ModWindowStyle style = ModWindowStyle.Default, bool classic = false,
            bool opaque = false, bool collapsed = false)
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
                st.backgroundColor = classic ? Color.black : (Color)new Color32(8, 20, 40, 255);
                st.paddingLeft = 10; st.paddingRight = 10; st.paddingTop = 6; st.paddingBottom = BottomPadding(true, collapsed);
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
                    st.backgroundColor = Color.black;
                    st.borderTopColor = st.borderBottomColor = st.borderLeftColor = st.borderRightColor = new Color(1f, 1f, 1f, 0.65f);
                    st.borderTopWidth = st.borderBottomWidth = st.borderLeftWidth = st.borderRightWidth = 1f;
                    st.borderTopLeftRadius = st.borderTopRightRadius = st.borderBottomLeftRadius = st.borderBottomRightRadius = 0f;
                }
                else
                {
                    st.backgroundColor = ModWindows.BackOpaque;
                    st.borderTopColor = st.borderBottomColor = st.borderLeftColor = st.borderRightColor = new StyleColor(StyleKeyword.Null);
                    st.borderTopWidth = st.borderBottomWidth = st.borderLeftWidth = st.borderRightWidth = new StyleFloat(StyleKeyword.Null);
                    st.borderTopLeftRadius = st.borderTopRightRadius = st.borderBottomLeftRadius = st.borderBottomRightRadius = new StyleLength(StyleKeyword.Null);
                }
                st.paddingLeft = 14; st.paddingRight = 14; st.paddingTop = 8; st.paddingBottom = BottomPadding(false, collapsed);
                st.minWidth = width > 0 ? auto : new StyleLength(160);
                st.maxWidth = new StyleLength(StyleKeyword.Null);
                // lane B291: unset (the default stretch); Auto lays children out as flex-end, so a window wider than its
                // contents (min-width 160) drew them against its right edge
                st.alignItems = new StyleEnum<Align>(StyleKeyword.Null);
            }
        }

        /// <summary>The frame's bottom padding: 10 under a default frame's body, 8 under a blitz card's. A collapsed
        /// window's is its top's (8, 6), so its title bar holds the title with as much room under it as over it (lane
        /// B538).</summary>
        internal static float BottomPadding(bool blitz, bool collapsed) => collapsed ? (blitz ? 6f : 8f) : (blitz ? 8f : 10f);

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
