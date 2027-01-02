// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/MapLayers.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: renderers and async glTF scenes.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Runtime.Rooms3D;
using LayerRuntimeState = FFXU.Interop.LayerRuntimeState;
using UnityEngine;

namespace FFXU.Runtime
{
    internal sealed class MapLayers
    {
        public static readonly int[] BlendedMaps = { 0xa0, 0xa1, 0x101, 0x16c };
        /// <summary>
        /// Lane B51 (<c>room-aspect</c>): the PC game's target aspect (16:9). Squeezed 2D rooms keep the PS2's 4:3
        /// camera aspect across a 4/3 vertical squeeze, giving horizontal scale (4/3) / (16/9) = 3/4 against height;
        /// unsqueezed 2D screens also fill the 16:9 frame. Scaling layer x by <see cref="HorizontalScale"/> matches
        /// <see cref="StateView3D"/>'s 3D Hor+ projection at every window shape.
        /// </summary>
        internal const float PaintingAspect = 16f / 9f;

        /// <summary>
        /// Lane B437 (npc-over-2d): the order the painted layers draw in, far first: the larger depth (mesh z; the
        /// game draws a layer at view depth <c>10 z</c>) first, then the lower layer id. With depth testing on, an
        /// actor is hidden only by a layer nearer than itself, so a counter painted into a far backdrop layer (genk06
        /// scene 0: layer 1 at z 280) cannot hide one standing behind it; only a cut-out layer can.
        /// </summary>
        internal static int FarFirst(float depthA, int idA, float depthB, int idB)
        {
            int cmp = depthB.CompareTo(depthA);
            return cmp != 0 ? cmp : idA.CompareTo(idB);
        }

        /// <summary>
        /// Lane B437: the render queue of the <paramref name="farFirstIndex"/>-th layer (far first). Room layers queue
        /// from 2501, after the opaque map (2000, far shell 1990) and the rebuilt room's planes (2010+) and floor
        /// (2450): the game's own order, the 2D pass after the opaque world, depth sorting the rest. UI prerender
        /// overlays queue from 3900, after the world's effects.
        /// </summary>
        internal static int LayerQueue(int farFirstIndex, bool uiOverlay) => (uiOverlay ? 3900 : 2501) + farFirstIndex;
        private static readonly Regex LayerName = new(@"scene(\d+)layer(\d+)", RegexOptions.CultureInvariant);
        private string _wanted = "", _pending = "", _ready = "", _shown = "", _logicalLevel = "";
        // The painted import kept beside the one shown: the 3D view's parked room, so a battle return does not
        // re-read it. Anything older is unloaded. Empty when nothing is parked.
        private string _parkedPainted = "";
        private string _dropLater = "";
        private int _dropGen;
        private Task<ClassicLibrary.Instance?>? _task;
        private ClassicLibrary.Instance? _readyModel, _model;
        /// <summary>One painted layer of the shown room, with what its renderer was last given (lane B214).</summary>
        private sealed class Layer
        {
            public Renderer? Renderer;
            public int Scene, Id;
            public float Depth;
            /// <summary>Lane B380: PS2 pixel bounds (0..512, 0..448) from mesh local bounds (<c>px = -x</c>, <c>py = y</c>).</summary>
            public float PxMin, PxMax, PyMin, PyMax;
            /// <summary><c>enabled</c> as last set: -1 not yet, 0 off, 1 on (a fresh model's are the import's).</summary>
            public int Enabled = -1;
            /// <summary>A property block was applied, holding <see cref="HasState"/>, <see cref="State"/> and <see cref="AppliedOffsetX"/>.</summary>
            public bool BlockApplied, HasState;
            public LayerRuntimeState State;
            public float AppliedOffsetX;
        }
        private readonly List<Layer> _layers = new();
        private readonly List<Renderer> _visible = new();
        private readonly Dictionary<Renderer, Mesh> _meshes = new();
        private readonly FFXU.Interop.LayerStates _layerStates = new();
        private readonly MaterialPropertyBlock _layerBlock = new();
        // lane B214: the states are read when the plug-in's change counter moves since the states held were read
        // (the counter is asked once a game update); what each layer's renderer was given is kept, so a quiet room
        // sets nothing
        private long _statesUpdate = -1;
        private bool _statesHeld, _statesVersioned;
        private uint _statesVersion;
        private GameStateView.CameraFrame _window;
        private int _noCameraFrames; // task #67: ticks of the shown room so far without a game camera
        private bool _overlaySaid;
        private RoomSideFill? _sideFill;
        private int _map = -1;
        private bool _lastUiOverlay;
        // lane B380: structural overlay layout detected from the shown room's layer bounds
        private bool _hasLeftSidebar, _isFullScreenSingleOverlay;
        // lane R13: the room rebuilt in 3D (Remastered; never made in a Classic-only run, so the sweep's frames are untouched)
        private RebuiltRoom? _rebuilt;
        private bool _rebuiltOrdered, _hasRoomPainting, _hasSceneryBounds;
        private Vector4 _lastRoomPainting, _lastSceneryBounds;
        private readonly List<Renderer> _farFirst = new();
        private static readonly int RoomPaintingId = Shader.PropertyToID("_FfxuRoomPainting");
        private static readonly int SceneryBoundsId = Shader.PropertyToID("_FfxuSceneryBounds");
        private static readonly int LayerTransformId = Shader.PropertyToID("_LayerTransform");
        private static readonly int LayerAlphaId = Shader.PropertyToID("_LayerAlpha");
        private static readonly int LayerOffsetXId = Shader.PropertyToID("_LayerOffsetX");
        private static readonly Vector4 IdentityTransform = new Vector4(1f, 1f, 0f, 0f);
        /// <summary>Lane B164: true while a UI prerender overlay (e.g. S.S. Winno / S.S. Liki travel map, Airship NavMap) is drawing.</summary>
        internal static bool UiOverlayActive { get; private set; }
        /// <summary>Lane B380: true while a left-docked UI prerender overlay (e.g. Airship NavMap <c>hiku21</c>) is docked flush left at ultrawide (&gt; 16:9).</summary>
        internal static bool UiOverlayLeftDocked { get; private set; }

        /// <summary>Lane B435: true while the UI prerender overlay shown has the left sidebar (the Airship NavMap).</summary>
        internal static bool UiOverlayHasSidebar { get; private set; }

        /// <summary>
        /// Lane B435: the horizontal clip-space scale (<see cref="UiOverlayEffectiveScaleX"/>) the overlay's art was last
        /// drawn with. Names over a route map use it (<see cref="UiOverlayViewX"/>): the `TOWideWindowX` box is 512 x H/416
        /// wide, 1.44 times narrower than the art at 16:9, so on genk10 every name stood 300-400 px right of its mark.
        /// </summary>
        internal static float UiOverlayScaleX { get; private set; } = 1f;

        /// <summary>Review of lane B435: true while the overlay is one layer over the whole canvas (a uniform screen).</summary>
        internal static bool UiOverlayWholeScreen { get; private set; }

        /// <summary>Tests (lane B435): an overlay is drawing (or not), its art drawn with <paramref name="scaleX"/>.</summary>
        internal static void UiOverlayForTest(bool active, float scaleX = 1f, bool sidebar = false, bool wholeScreen = false)
        {
            UiOverlayActive = active; UiOverlayScaleX = scaleX; UiOverlayHasSidebar = sidebar; UiOverlayWholeScreen = wholeScreen;
        }

        // lane B463b (airship-map-design): the owners holding the layers of UI prerender overlays hidden, each with the
        // predicate keeping layers on (null: none). Static: a hold outlives the MapLayers instance that reads it.
        private static readonly Dictionary<object, Predicate<int>?> OverlayHolds = new();

        /// <summary>Lane B463b: true while any owner holds the layers of UI prerender overlays hidden (<see cref="SetUiOverlayHidden"/>).</summary>
        internal static bool UiOverlayHidden => OverlayHolds.Count > 0;

        /// <summary>
        /// Lane B463b (airship-map-design): <paramref name="owner"/> holds the 2D layers of UI prerender overlay rooms hidden
        /// (<paramref name="hidden"/> false releases its hold): e.g. the Airship NavMap's sidebar, buttons and list give way
        /// to the 3D scene they are drawn over. Only a layer whose id <paramref name="keepLayerId"/> keeps draws meanwhile.
        /// Several owners may hold at once, and their keeps are combined strictly: a layer draws only while every holder
        /// keeps it (a holder without a predicate keeps nothing), so no owner gets a layer it asked to hide. A room without
        /// an overlay is never touched, and the 3D scene under an overlay is not a layer: it stays.
        /// </summary>
        internal static void SetUiOverlayHidden(object owner, bool hidden, Predicate<int>? keepLayerId = null)
        {
            if (owner == null) return;
            if (hidden) OverlayHolds[owner] = keepLayerId;
            else OverlayHolds.Remove(owner);
        }

        /// <summary>
        /// Lane B463b: whether overlay layer <paramref name="layerId"/> is one every holder keeps on
        /// (<see cref="SetUiOverlayHidden"/>). True while nothing is held: nothing is hidden then.
        /// </summary>
        internal static bool UiOverlayLayerKept(int layerId)
        {
            foreach (var keep in OverlayHolds.Values)
                if (keep == null || !keep(layerId)) return false;
            return true;
        }

        /// <summary>Tests (lane B463b): no owner holds the overlay hidden.</summary>
        internal static void ClearUiOverlayHoldsForTest() => OverlayHolds.Clear();

        /// <summary>Lane R13: the room is drawn rebuilt in 3D this frame (planes and a walk-mesh floor, not flat layers).</summary>
        internal bool RebuiltDrawing => _rebuilt?.Drawing == true;
        /// <summary>Lane R13: the rebuild of the shown room (null: none, Classic-only, or not a 2D room).</summary>
        internal RebuiltRoom? Rebuilt => _rebuilt;
        // lane B19: the shown layers' texture animations (null: this room's layers have none)
        private TextureAnimations? _animations;
        private ClassicLibrary? _lib;
        internal TextureAnimations? Animations => _animations;
        /// <summary>Lane B11: true while this room has 2D painted layers (so CutsceneCap stays off).</summary>
        internal bool HasLayers => _layers.Count > 0;

        /// <summary>Checks only (lane B249): each layer's renderer, view depth (10 z), on, queue, depth write and cut.</summary>
        internal string DescribeLayers()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var l in _layers)
            {
                if (l.Renderer == null) continue;
                var m = l.Renderer.sharedMaterial;
                sb.Append("  layer ").Append(l.Renderer.name).Append(" depth ").Append((10 * l.Depth).ToString("F1"))
                    .Append(" on ").Append(l.Renderer.enabled && l.Renderer.gameObject.activeInHierarchy);
                if (m != null)
                    sb.Append(" q ").Append(m.renderQueue).Append(" zw ").Append(m.GetFloat("_ZWrite").ToString("F0"))
                        .Append(" cut ").Append(m.GetFloat("_AlphaThreshold").ToString("F2")).Append(" dst ").Append(m.GetFloat("_DstBlend").ToString("F0"));
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Checks only (lane B249): the layers' materials (the x-ray's depth-write switch).</summary>
        internal IEnumerable<Material> LayerMaterials()
        {
            foreach (var l in _layers)
                if (l.Renderer != null)
                    foreach (var m in l.Renderer.sharedMaterials)
                        if (m != null) yield return m;
        }
        internal bool Ready(string level) => level == _ready;
        /// <summary>
        /// Lane B19: the layers of <paramref name="level"/> are still imported or read, or are read and not shown yet.
        /// A room is not complete before: a held picture taken then shows it without its layers.
        /// </summary>
        internal bool Pending(string level) => IsPending(level, _ready, _readyModel != null, _readyModel == _model);
        /// <summary>The rule behind <see cref="Pending"/>: not ready for this level, or read and not the one shown.</summary>
        internal static bool IsPending(string level, string ready, bool hasReadyModel, bool readyIsShown) =>
            level != ready || hasReadyModel && !readyIsShown;
        /// <summary>Lane B19: the layers' texture animations take the frames the game shows (nothing in a room without them).</summary>
        internal void Animate(FFXU.Interop.FfxGame game, long decoded, long update, bool held)
        {
            if (_animations == null) return;
            _animations.Tick(game, decoded, update, held, _lib?.TextureRequests);
            _rebuilt?.SyncTextures();
        }
        /// <summary>
        /// Horizontal clip-space scale for 2D layers at <paramref name="windowAspect"/>: <c>PaintingAspect / windowAspect</c>.
        /// Exactly 1 at 16:9, wider than 1 (cropping sides to match 3D) below 16:9, narrower than 1 above 16:9.
        /// </summary>
        internal static float HorizontalScale(float windowAspect) =>
            float.IsFinite(windowAspect) && windowAspect > 1e-4f ? Viewport.LayerScaleX(Viewport.For(windowAspect)) : 1f;
        /// <summary>The <c>_ffx_layer_window</c> global vector: (offsetY, scaleY, shiftX, shiftY).</summary>
        internal static Vector4 LayerWindow(GameStateView.CameraFrame c) => c.Squeezed
            ? new Vector4(.33333337f - 2 * c.Pan, 4f / 3, c.Shift.x, c.Shift.y) : new Vector4(0, 1, c.Shift.x, c.Shift.y);
        /// <summary>
        /// Lane B11: <see cref="LayerWindow"/> at <paramref name="windowAspect"/>. Narrower than 4:3 the 3D grows its
        /// vertical field of view (Vert-, <see cref="Viewport"/>), so the painting's clip y (scale y and offset x) shrinks
        /// by the same factor; from 4:3 up it is <see cref="LayerWindow"/> unchanged.
        /// </summary>
        internal static Vector4 LayerWindow(GameStateView.CameraFrame c, float windowAspect)
        {
            var w = LayerWindow(c);
            float sy = Viewport.LayerScaleY(Viewport.For(windowAspect));
            return new Vector4(w.x * sy, w.y * sy, w.z, w.w);
        }
        /// <summary>
        /// Lane B164: <c>_ffx_layer_window</c> for UI prerender overlays (<c>PhyreScene_DrawUIPrerenderScene</c>):
        /// unsqueezed orthographic camera (no squeeze, pan or shift), respecting Vert- scaling below 4:3.
        /// </summary>
        internal static Vector4 LayerWindowUiOverlay(float windowAspect)
        {
            float sy = Viewport.LayerScaleY(Viewport.For(windowAspect));
            return new Vector4(0f, sy, 0f, 0f);
        }
        /// <summary>
        /// Lane B164: whether 2D layers draw this frame. Normal 2D rooms use <paramref name="drawn"/>; UI prerender
        /// overlays (<paramref name="uiOverlay"/> = <c>PhyreScene +0x93d</c>) draw when loaded and
        /// <c>DrawUIPrerenderScene</c> is enabled (<paramref name="uiPrerenderDrawn"/>).
        /// </summary>
        internal static bool ShouldDrawLayers(bool loaded, bool uiOverlay, bool drawn, bool uiPrerenderDrawn) =>
            uiOverlay ? loaded && uiPrerenderDrawn : drawn;
        /// <summary>
        /// Lane B341: <see cref="ShouldDrawLayers(bool, bool, bool, bool)"/> with the Phyre draw-link gate:
        /// <c>PhyreScene_resetMapObjects_0065f0e0</c> (<c>Native_802d</c>) clears <c>*(*(mesh + 0x1c) + 0x1c)</c>
        /// without touching <c>SCENE_2D_TABLE</c>'s <c>shown</c> byte, so unlinked 2D layers must not draw.
        /// </summary>
        internal static bool ShouldDrawLayers(bool loaded, bool uiOverlay, bool drawn, bool uiPrerenderDrawn, bool layersUnlinked) =>
            !layersUnlinked && ShouldDrawLayers(loaded, uiOverlay, drawn, uiPrerenderDrawn);
        /// <summary>
        /// Review (lane B341): true when an already-drawing <see cref="RebuiltRoom"/> must be turned off even though
        /// <see cref="TickRebuilt"/> is skipped (camera-less or UI-overlay frame), so its walk-mesh floor, flat-layer
        /// reassignment, and SSAO suppression never stay active while 2D layers are hidden.
        /// </summary>
        internal static bool ShouldHideRebuilt(bool uiOverlay, bool hasCamera, bool rebuiltDrawing, bool layersDrawn) =>
            (uiOverlay || !hasCamera) && rebuiltDrawing && (uiOverlay || !layersDrawn);
        /// <summary>
        /// Lane B463b: whether a 2D layer draws past the owners' hold (<see cref="SetUiOverlayHidden"/>). A room without an
        /// overlay (<paramref name="uiOverlay"/>) is never touched. While an overlay is held hidden (<paramref name="hidden"/>),
        /// only a layer every holder keeps (<paramref name="kept"/>) draws.
        /// </summary>
        internal static bool ShouldDrawOverlayLayer(bool uiOverlay, bool hidden, bool kept) =>
            !uiOverlay || !hidden || kept;
        /// <summary>
        /// Lane B463b: <see cref="UiOverlayActive"/> from the frame: the room is a UI prerender overlay and at least one of
        /// its layers is on. With every layer off (all hidden by owners, or none shown by the game) it is false, and
        /// ClassicPost then enqueues no overlay pass: a hidden overlay costs nothing.
        /// </summary>
        internal static bool OverlayActive(bool uiOverlay, int visibleCount) => uiOverlay && visibleCount > 0;
        /// <summary>The painting's horizontal clip-space edges (-scaleX + shiftX, +scaleX + shiftX).</summary>
        internal static (float LeftX, float RightX) PaintingBoundsNdcFromScale(float scaleX, float shiftX) =>
            (-scaleX + shiftX, scaleX + shiftX);
        /// <summary>The painting's horizontal clip-space edges at <paramref name="windowAspect"/> and <paramref name="shiftX"/>.</summary>
        internal static (float LeftX, float RightX) PaintingBoundsNdc(float windowAspect, float shiftX) =>
            PaintingBoundsNdcFromScale(HorizontalScale(windowAspect), shiftX);
        /// <summary>True when the window is wider than the 16:9 painting and at least one side strip is visible.</summary>
        internal static bool NeedsSideFill(float windowAspect, float shiftX)
        {
            float scaleX = HorizontalScale(windowAspect);
            if (scaleX >= 1f - 1e-4f) return false;
            var (leftX, rightX) = PaintingBoundsNdcFromScale(scaleX, shiftX);
            return leftX > -1f || rightX < 1f;
        }
        /// <summary>Lane B11: the painting's vertical clip-space edges (bottomY, topY) from <see cref="LayerWindow(GameStateView.CameraFrame, float)"/>.</summary>
        internal static (float BottomY, float TopY) PaintingVerticalBoundsNdc(Vector4 window) =>
            ((-1f + window.w) * window.y + window.x, (1f + window.w) * window.y + window.x);
        /// <summary>Lane B11: true when side strips (Hor+) or top/bottom strips (Vert- below 4:3) are exposed outside the painting.</summary>
        internal static bool NeedsFill(float windowAspect, Vector4 window)
        {
            if (NeedsSideFill(windowAspect, window.z)) return true;
            var (bottomY, topY) = PaintingVerticalBoundsNdc(window);
            return bottomY > -1f + 1e-4f || topY < 1f - 1e-4f;
        }
        /// <summary>
        /// Lane B164 (water-edges): true when a 2D painted room needs <see cref="RoomSideFill"/> and 3D scenery clipping.
        /// UI prerender overlays over a 3D world (<paramref name="uiOverlay"/>, e.g. swin02/slik00 travel map) never
        /// activate side fill or clip the 3D scene behind them.
        /// </summary>
        internal static bool ShouldShowSideFill(int visibleCount, bool uiOverlay, float windowAspect, Vector4 window) =>
            visibleCount > 0 && !uiOverlay && NeedsFill(windowAspect, window);
        /// <summary>
        /// Lane B164 (water-edges): logical NDC clip bounds <c>(leftX, rightX, bottomY, topY)</c> for 3D scenery,
        /// water, flora and effects in a 2D room while <see cref="RoomSideFill"/> is active; <see cref="Vector4.zero"/>
        /// (disabled: <c>rightX &lt;= leftX</c>) everywhere else. Characters (<c>FFX_CHARACTER</c>) are never clipped
        /// and may still walk over the fill.
        /// </summary>
        internal static Vector4 SceneryClipBounds(bool active, bool uiOverlay, float windowAspect, Vector4 window)
        {
            if (!active || uiOverlay || !NeedsFill(windowAspect, window)) return Vector4.zero;
            float scaleX = HorizontalScale(windowAspect);
            var (leftX, rightX) = PaintingBoundsNdcFromScale(scaleX, window.z);
            var (bottomY, topY) = PaintingVerticalBoundsNdc(window);
            bool horiz = scaleX < 1f - 1e-4f && (leftX > -1f || rightX < 1f);
            bool vert = bottomY > -1f + 1e-4f || topY < 1f - 1e-4f;
            if (!horiz && !vert) return Vector4.zero;
            return new Vector4(horiz ? leftX : -2f, horiz ? rightX : 2f, vert ? bottomY : -2f, vert ? topY : 2f);
        }
        private void SetSceneryBounds(Vector4 bounds)
        {
            if (_hasSceneryBounds && bounds == _lastSceneryBounds) return;
            _lastSceneryBounds = bounds;
            _hasSceneryBounds = true;
            Shader.SetGlobalVector(SceneryBoundsId, bounds);
        }
        /// <summary>
        /// Lane B380: true when a 2D overlay layer is a full-height left-edge sidebar (touches <c>px &lt;= 2</c>,
        /// narrower than half the 512 px frame, and spans at least 400 of 448 vertical px — across all 27 overlay rooms,
        /// uniquely identifies the Airship NavMap <c>hiku21..hiku30</c> without per-room hardcoding).
        /// </summary>
        internal static bool IsLeftSidebarLayer(float pxMin, float pxMax, float pyMin, float pyMax) =>
            pxMin <= 2f && pxMax > 10f && pxMax < 256f && (pyMax - pyMin) >= 400f;

        /// <summary>
        /// Lane B380: true for left-docked HUD layers in a sidebar overlay (<c>pxMin &lt; 150</c>: sidebar, top HELP bar,
        /// main buttons, radar, list panel/rows, search coords). Layers with <c>pxMin &gt;= 150</c> (bottom ticker bar,
        /// center popups) stay unshifted so they center in the open viewport to the right of the docked sidebar.
        /// </summary>
        internal static bool IsLeftDockedGroupLayer(float pxMin) => pxMin < 150f;

        /// <summary>
        /// Lane B380: true for a full-frame screen overlay layer covering the entire 512×448 canvas (used to expand
        /// single-layer uniform screen overlays such as <c>bjyt05</c>/<c>bsil00</c>/<c>znkd03..07</c> across ultrawide).
        /// </summary>
        internal static bool IsFullScreenOverlayLayer(float pxMin, float pxMax, float pyMin, float pyMax) =>
            pxMin <= 2f && pxMax >= 510f && pyMin <= 2f && pyMax >= 446f;

        /// <summary>
        /// Lane B380: per-layer NDC horizontal shift (<c>_LayerOffsetX</c>) for UI prerender overlays at ultrawide
        /// (<paramref name="scaleX"/> &lt; 1). Docks left-group HUD layers flush to <c>NDC x = -1</c> with zero stretching
        /// while keeping 4:3, 16:9, centered route maps, and open-viewport controls unshifted.
        /// </summary>
        internal static float UiOverlayLayerOffsetX(bool uiOverlay, bool hasLeftSidebar, float pxMin, float scaleX) =>
            uiOverlay && hasLeftSidebar && scaleX < 1f - 1e-4f && IsLeftDockedGroupLayer(pxMin) ? scaleX - 1f : 0f;

        /// <summary>
        /// Lane B380: effective horizontal clip-space scale for UI prerender overlays. Single-layer full-screen overlays
        /// expand to full viewport width (<c>1</c>) above 16:9 so no side strips leak; all other overlays and 4:3/16:9
        /// keep <paramref name="scaleX"/> unchanged.
        /// </summary>
        internal static float UiOverlayEffectiveScaleX(bool uiOverlay, bool fullScreenSingle, float scaleX) =>
            uiOverlay && fullScreenSingle && scaleX < 1f - 1e-4f ? 1f : scaleX;

        /// <summary>
        /// Lane B435: the view x of a UI prerender overlay's art pixel <paramref name="px"/> (0..512) in a view
        /// <paramref name="view"/> wide, the art drawn with <paramref name="scaleX"/> (<see cref="UiOverlayScaleX"/>): where
        /// <see cref="LayerToNdc"/> puts it. A name the script set at a TO x belongs at this x (the same pixel), so
        /// MessageView.AnchorBorderless lays names out with it over such an overlay. Review of lane B435: <paramref name="docked"/>
        /// is a layer lane B380 docks flush left above 16:9 (<see cref="UiOverlayLayerOffsetX"/>), as the NavMap's HELP bar is.
        /// </summary>
        internal static float UiOverlayViewX(float px, float view, float windowAspect, float scaleX, bool docked = false) =>
            (view - 512f * UiOverlayUnit(view, windowAspect, scaleX)) * 0.5f + px * UiOverlayUnit(view, windowAspect, scaleX)
            + (docked ? (scaleX - 1f) * 0.5f * view : 0f);

        /// <summary>Lane B435: view pixels per art pixel of an overlay's layer drawn with <paramref name="scaleX"/>.</summary>
        internal static float UiOverlayUnit(float view, float windowAspect, float scaleX) =>
            scaleX / HorizontalScale(windowAspect) * (view * HorizontalScale(windowAspect)) / 512f;

        private void ClearSideFill()
        {
            _sideFill?.SetInactive();
            SetSceneryBounds(Vector4.zero);
            UiOverlayActive = false;
            UiOverlayLeftDocked = false;
        }
        /// <summary>
        /// Maps a 2D layer PS2 pixel (<paramref name="px"/> in 0..512, <paramref name="py"/> in 0..448) to logical
        /// NDC, mirroring <c>ClassicSurface.hlsl</c>'s <c>FFX_LAYER</c> vertex block.
        /// </summary>
        internal static Vector2 LayerToNdc(float px, float py, GameStateView.CameraFrame c, float windowAspect)
        {
            float scaleX = HorizontalScale(windowAspect);
            var w = LayerWindow(c, windowAspect);
            float x = (px - 256f) / 256f * scaleX + w.z;
            float y = (-(py - 224f) / 224f + w.w) * w.y + w.x;
            return new Vector2(x, y);
        }
        /// <summary>
        /// The 3D camera projection <see cref="StateView3D"/> builds for <paramref name="c"/> at
        /// <paramref name="windowAspect"/>, exposed here for mapping tests.
        /// </summary>
        internal static Matrix4x4 Projection3D(GameStateView.CameraFrame c, float windowAspect, float near, float far) =>
            Viewport.Projection(Viewport.For(windowAspect), c.FovY, c.Squeezed ? 4f / 3f : 1f, c.Shift,
                c.Squeezed ? c.OffsetY : 0f, near, far);
        private static float CurrentAspect()
        {
            if (StateView3D.ClassicCamera is { } cam && cam.pixelHeight > 0) return cam.aspect;
            return Screen.height > 0 ? Screen.width / (float)Screen.height : PaintingAspect;
        }
        /// <summary>
        /// Lane R13: makes the shown room's rebuild once its layers are shown (Remastered parts stay resident in a
        /// switchable run; nothing is made when the run is Classic-only) and lets it decide whether it draws this frame.
        /// </summary>
        private void TickRebuilt(Snapshot s, GameStateView.CameraFrame c, float far, bool layersDrawn)
        {
            if (_rebuilt == null)
            {
                if (_layers.Count == 0 || Looks.LiveLook.ClassicOnly || RebuildOff || _shown.Length == 0) return;
                if (GameHost.Instance?.Game is not { } game) return;
                var sources = new List<RebuiltRoom.Source>(_layers.Count);
                foreach (var l in _layers)
                    if (l.Renderer is { } r && _meshes.TryGetValue(r, out var mesh))
                        sources.Add(new RebuiltRoom.Source(r, mesh, l.Scene, l.Id));
                _rebuilt = new RebuiltRoom(_logicalLevel.Length > 0 ? _logicalLevel : _shown, s.World.Map, sources, game);
                _rebuiltOrdered = false;
            }
            _rebuilt.Tick(s, c, StateView3D.ClassicCamera, Looks.LiveLook.Classic, far, layersDrawn);
            if (_rebuilt.Built && !_rebuiltOrdered) { _rebuilt.Order(_farFirst); _rebuiltOrdered = true; }
        }
        /// <summary>Lane R13: <c>--no-rooms-3d</c> keeps every painted room flat (comparisons, a fallback).</summary>
        internal static bool RebuildOff => GameSettings.Flag("no-rooms-3d");
        internal void Dispose()
        {
            _animations?.Dispose(); _animations = null;
            ClearSideFill();
            _sideFill?.Dispose(); _sideFill = null;
            _rebuilt?.Dispose(); _rebuilt = null; _hasRoomPainting = false;
        }
        /// <summary>EditMode tests: records an unload instead of asking the library.</summary>
        internal Func<string, bool>? UnloadPaintedForTest;
        /// <summary>EditMode tests: "animations-disposed" then "unload:&lt;level&gt;", so restore is seen to run first.</summary>
        internal Action<string>? TraceForTest;

        /// <summary>
        /// The painted import <paramref name="level"/> may be dropped: it is not the one shown, not the one parked,
        /// and no instantiate of it is in flight (the same rule as a 3D map's abandoned instantiate).
        /// </summary>
        internal static bool MayUnloadPainted(
            string level, string shown, string parked, string inFlightLevel, int instantiating,
            int generationAtDrop, int generationNow)
        {
            if (level.Length == 0 || level == shown || level == parked) return false;
            if (instantiating > 0 || generationNow != generationAtDrop) return false;
            if (inFlightLevel.Length > 0 && level == inFlightLevel) return false;
            return true;
        }

        /// <summary>EditMode tests: an instantiate of <paramref name="level"/> is still running.</summary>
        internal void HoldInstantiateForTest(string level)
        {
            _pending = level;
            _task = new TaskCompletionSource<ClassicLibrary.Instance?>().Task;
        }

        /// <summary>EditMode tests: the room already shown, with the animations leaving it must restore.</summary>
        internal void SeedShownForTest(string level, TextureAnimations? animations)
        {
            _shown = level;
            _animations = animations;
        }

        /// <summary>A deferred painted unload, once its instantiate has finished. Called every frame.</summary>
        internal void RetryRelease()
        {
            if (_dropLater.Length == 0) return;
            var level = _dropLater;
            int gen = _dropGen;
            _dropLater = "";
            var held = _lib?.Held("map2d", level);
            if (held != null && held.InstantiateGeneration != gen)
            {
                if (held.Instantiating > 0) { DeferPainted(level, held.InstantiateGeneration); return; }
            }
            ReleasePainted(level);
        }

        private void DeferPainted(string level, int generation)
        {
            _dropLater = level;
            _dropGen = generation;
        }

        private void ReleasePainted(string level)
        {
            if (level.Length == 0 || level == _shown || level == _parkedPainted) return;
            bool taskFlight = _task != null && _pending == level;
            var held = _lib?.Held("map2d", level);
            int generation = held?.InstantiateGeneration ?? 0;
            int instantiating = taskFlight ? 1 : held?.Instantiating ?? 0;
            if (!MayUnloadPainted(level, _shown, _parkedPainted, taskFlight ? level : "", instantiating, generation, generation))
            {
                if (!taskFlight && instantiating > 0) DeferPainted(level, generation);
                return;
            }
            TraceForTest?.Invoke("unload:" + level);
            if (!UnloadPainted(level)) DeferPainted(level, generation);
            else if (_dropLater == level) _dropLater = "";
        }

        private bool UnloadPainted(string level)
        {
            if (UnloadPaintedForTest != null) return UnloadPaintedForTest(level);
            if (_lib == null) return true;
            return _lib.Unload("map2d", level);
        }

        internal void Load(ClassicLibrary lib, Transform parent, string level, CancellationToken cancel)
        {
            _lib = lib;
            RetryRelease();
            if (_wanted != level)
            {
                string abandonedReady = _ready;
                _wanted = level; _ready = "";
                if (_readyModel != null && _readyModel != _model)
                {
                    UnityEngine.Object.Destroy(_readyModel.Root);
                    if (abandonedReady != level) ReleasePainted(abandonedReady);
                }
                _readyModel = null;
            }
            if (_task?.IsCompleted == true)
            {
                var result = _task.IsCompletedSuccessfully ? _task.Result : null;
                string pending = _pending;
                bool adopt = _pending == level;
                if (adopt) { _readyModel = result; _ready = level; }
                else if (result != null) UnityEngine.Object.Destroy(result.Root);
                _task = null;
                if (!adopt) ReleasePainted(pending);
            }
            if (level == _ready || _task != null) return;
            if (!level.StartsWith("/map/", StringComparison.Ordinal) || lib.Failed("map2d", level)) { _ready = level; return; }
            var asset = lib.Load("map2d", level, quiet: true);
            if (asset?.IsCompleted != true) return;
            if (asset.IsCompletedSuccessfully && asset.Result is { } a)
            { _pending = level; _task = a.Instantiate(parent, cancel); }
            else _ready = level;
        }
        internal void Show(string level, string? logicalLevel = null, string? parkedAsset = null)
        {
            string logical = string.IsNullOrEmpty(logicalLevel) ? level : logicalLevel!;
            string oldParked = _parkedPainted;
            if (parkedAsset != null) _parkedPainted = parkedAsset;
            // Not the room this call is about to show: its import is still the one coming on screen.
            if (oldParked != _parkedPainted && oldParked != level) ReleasePainted(oldParked);
            if (level == _shown && (_readyModel == null || _readyModel == _model))
            {
                _logicalLevel = logical;
                RetryRelease();
                return;
            }
            // task #67: a room left before its camera came still says how many of its frames had none
            if (_noCameraFrames > 0)
                Debug.Log($"ffx: 2D layers: {_noCameraFrames} frames without a game camera at {_shown} (room left)");
            bool leaving = level != _shown;
            string previous = _shown;
            _rebuilt?.Dispose(); _rebuilt = null; _rebuiltOrdered = false; _hasRoomPainting = false;
            if (_model != null) UnityEngine.Object.Destroy(_model.Root);
            // the materials are the import's and outlive the model: they get their own textures back.
            // Restore before any unload, so a parked import (and the live room) is not left on a frame texture.
            _animations?.Dispose(); _animations = null;
            TraceForTest?.Invoke("animations-disposed");
            _shown = level; _logicalLevel = logical; _layers.Clear(); _meshes.Clear(); _map = -1; _noCameraFrames = 0; _overlaySaid = false;
            _hasLeftSidebar = false; _isFullScreenSingleOverlay = false;
            _model = level == _ready ? _readyModel : null;
            if (leaving) ReleasePainted(previous);
            RetryRelease();
            if (_model == null) { ClearSideFill(); return; }
            _model.Root.SetActive(true);
            foreach (var part in _model.Parts)
            {
                var match = LayerName.Match(part.Renderer.name);
                if (!match.Success) continue;
                part.Renderer.bounds = new Bounds(Vector3.zero, Vector3.one * 2e6f);
                // each layer's blend and depth write by its effect variant (gd-ffx's FixLayers)
                foreach (var mat in part.Renderer.sharedMaterials)
                    if (mat != null) ClassicMaterials.LayerVariant(mat, mat.name, GameHost.Instance?.Game);
                var mb = part.Mesh.bounds;
                float pxMin = -mb.max.x, pxMax = -mb.min.x, pyMin = mb.min.y, pyMax = mb.max.y;
                if (IsLeftSidebarLayer(pxMin, pxMax, pyMin, pyMax)) _hasLeftSidebar = true;
                _layers.Add(new Layer
                {
                    Renderer = part.Renderer, Scene = int.Parse(match.Groups[1].Value), Id = int.Parse(match.Groups[2].Value),
                    Depth = mb.center.z,
                    PxMin = pxMin, PxMax = pxMax, PyMin = pyMin, PyMax = pyMax,
                });
                _meshes[part.Renderer] = part.Mesh;
            }
            if (_layers.Count == 1)
            {
                var single = _layers[0];
                _isFullScreenSingleOverlay = IsFullScreenOverlayLayer(single.PxMin, single.PxMax, single.PyMin, single.PyMax);
            }
            _layers.Sort((a, b) => FarFirst(a.Depth, a.Id, b.Depth, b.Id));
            _farFirst.Clear();
            foreach (var l in _layers) if (l.Renderer is { } r) _farFirst.Add(r);
            if (_lib != null) _animations = TextureAnimations.Load(_lib, "map2d", level);
        }
        /// <summary>
        /// Lane B214 (task #67): the painting's window for a frame without a game camera (a room's first frames): the
        /// snapshot's layer block carries the squeeze, the pan and the shift that
        /// <see cref="LayerWindow(GameStateView.CameraFrame, float)"/> needs, the camera's transform and lens aside.
        /// Null when the block is not valid (the window of the frame before is then kept).
        /// </summary>
        internal static GameStateView.CameraFrame? WindowFrame(bool valid, bool squeezed, float pan, float shiftX, float shiftY) =>
            valid
                ? new GameStateView.CameraFrame(default, 0f, 0f, 0f, squeezed, new Vector2(shiftX, shiftY), pan, 0f)
                : (GameStateView.CameraFrame?)null;
        /// <summary>
        /// Lane B214: whether a UI prerender overlay's layers draw. With the states (<paramref name="hasStates"/>) it is
        /// the game's <c>DrawUIPrerenderScene</c> (<see cref="FFXU.Interop.LayerStates.UiDrawn"/>); without them the game's
        /// flag is not known and they do not (B164's review: a plug-in built before it exported the states drew them always).
        /// </summary>
        internal static bool UiPrerenderDrawn(bool hasStates, bool uiActive, bool uiSuppressed, bool battle) =>
            hasStates && uiActive && (!uiSuppressed || battle);
        /// <summary>
        /// Lane B214: whether the states held are still the game's, so that they need no reading this update: they carry
        /// the plug-in's change counter as of their read (<paramref name="versioned"/>), the plug-in answered
        /// (<paramref name="exported"/>) and its counter did not move.
        /// </summary>
        internal static bool StatesUnchanged(bool held, bool versioned, bool exported, uint now, uint heldVersion) =>
            held && versioned && exported && now == heldVersion;
        /// <summary>Lane B214: whether a layer's renderer needs its property block set for a state it was not given.</summary>
        internal static bool BlockNeeded(bool blockApplied, bool has, bool appliedHas, LayerRuntimeState state, LayerRuntimeState applied) =>
            !blockApplied || has != appliedHas || has && !SameState(state, applied);
        internal static bool SameState(in LayerRuntimeState a, in LayerRuntimeState b) =>
            a.Sx == b.Sx && a.Sy == b.Sy && a.Tx == b.Tx && a.Ty == b.Ty && a.Alpha == b.Alpha;
        /// <summary>
        /// Lane B214 (review): whether a layer's state is looked for in a tick. Only a layer that draws; when the states
        /// were read this call (<paramref name="statesChanged"/>), when it never got a block
        /// (<paramref name="blockApplied"/> false), and when it just turned on (<paramref name="turnsOn"/>): a block is set
        /// only for a layer that draws, so one that was off while its alpha, offset or scale moved (hidden by the
        /// game's show table, or by a closed UI prerender gate) would come back on with the block of before and keep it
        /// until its state moved again.
        /// </summary>
        internal static bool BlockLookedFor(bool on, bool turnsOn, bool statesChanged, bool blockApplied) =>
            on && (statesChanged || !blockApplied || turnsOn);
        private static bool _warnedNoStates;
        /// <summary>
        /// Lane B214: the 2D layers' runtime states of <paramref name="s"/>, read again only when the plug-in's change
        /// counter moved since the states held were read (asked once a game update). True when they were read this
        /// call; <paramref name="hasStates"/> is whether any are held. A plug-in without the counter is asked every
        /// game update, as every tick was before.
        /// </summary>
        private bool RefreshStates(Snapshot s, out bool hasStates)
        {
            hasStates = _statesHeld;
            if (GameHost.Instance?.Game is not { } game) { _statesHeld = false; hasStates = false; return false; }
            if (s.Update == _statesUpdate) return false;
            bool again = s.Update < _statesUpdate; // the game's updates went back (a load, another game)
            _statesUpdate = s.Update;
            if (!again && _statesVersioned)
            {
                bool exported = game.LayerStatesVersion(out uint now);
                if (StatesUnchanged(_statesHeld, _statesVersioned, exported, now, _statesVersion)) return false;
                _statesVersioned = false;
            }
            hasStates = _statesHeld = game.ReadLayerStates(s.Update, _layerStates);
            _statesVersioned = _layerStates.HasVersion;
            _statesVersion = _layerStates.Version;
            return true;
        }
        private void ApplyBlock(Layer l, bool has, LayerRuntimeState state, float offsetX)
        {
            _layerBlock.SetVector(LayerTransformId, has ? new Vector4(state.Sx, state.Sy, state.Tx, state.Ty) : IdentityTransform);
            _layerBlock.SetFloat(LayerAlphaId, has ? state.Alpha : 1f);
            _layerBlock.SetFloat(LayerOffsetXId, offsetX);
            l.Renderer!.SetPropertyBlock(_layerBlock);
            l.BlockApplied = true; l.HasState = has; l.State = state; l.AppliedOffsetX = offsetX;
        }
        /// <summary>
        /// The layers of the shown room as of <paramref name="s"/>: which draw, their pass, their window, their runtime
        /// transform and alpha. <paramref name="camera"/> is the game's camera this frame, or null in a room's first
        /// frames, before the game has one (task #67): the layers need only the painting's window, which the snapshot's
        /// layer block carries then; the room's 3D rebuild needs the camera and waits for it.
        /// </summary>
        internal void Tick(Snapshot s, float far, GameStateView.CameraFrame? camera)
        {
            if (_ready == _shown && _readyModel != null && _readyModel != _model) Show(_shown, _logicalLevel);
            if (_layers.Count == 0) { ClearSideFill(); return; }
            var c = camera ?? WindowFrame(s.Layers.Valid, s.Layers.Squeezed, s.Layers.Pan, s.Layers.ShiftX, s.Layers.ShiftY) ?? _window;
            _window = c;
            var live = s.Layers.Valid ? s.Layers : null;
            bool uiOverlay = live != null && live.Off;
            if (_map != s.World.Map || _lastUiOverlay != uiOverlay)
            {
                _map = s.World.Map;
                _lastUiOverlay = uiOverlay;
                bool atc = !uiOverlay && Array.IndexOf(BlendedMaps, _map) < 0;
                for (int i = 0; i < _layers.Count; i++)
                    foreach (var mat in _layers[i].Renderer!.sharedMaterials)
                        if (mat != null) ClassicMaterials.LayerPass(mat, atc, LayerQueue(i, uiOverlay), uiOverlay);
                _rebuilt?.SyncCuts();
            }
            float aspect = CurrentAspect();
            float scaleX = HorizontalScale(aspect);
            float effectiveScaleX = UiOverlayEffectiveScaleX(uiOverlay, _isFullScreenSingleOverlay, scaleX);
            if (uiOverlay) { UiOverlayScaleX = effectiveScaleX; UiOverlayWholeScreen = _isFullScreenSingleOverlay; }
            else UiOverlayWholeScreen = false;
            var window = uiOverlay ? LayerWindowUiOverlay(aspect) : LayerWindow(c, aspect);
            Shader.SetGlobalFloat("_ffx_layer_far", far * .99f);
            Shader.SetGlobalFloat("_ffx_layer_scale_x", effectiveScaleX);
            Shader.SetGlobalVector("_ffx_layer_window", window);
            long statesProbe = BenchProbe.Begin();
            bool statesChanged = RefreshStates(s, out bool hasStates);
            BenchProbe.End("layers/states", statesProbe);
            // lane B214: once a run, why an overlay's layers stay undrawn (a level still loading has no states to miss)
            if (uiOverlay && live is { Loaded: true } && !hasStates && !_warnedNoStates)
            {
                _warnedNoStates = true;
                Debug.LogWarning(GameHost.Instance?.Game is { LayerStatesExported: false }
                    ? "ffx: 2D layer states: the plug-in does not export them (ffxu_layer_states): UI prerender overlay layers stay undrawn"
                    : "ffx: 2D layer states: none read for a UI prerender overlay room: its layers stay undrawn");
            }
            bool uiPrerenderDrawn = UiPrerenderDrawn(hasStates,
                (_layerStates.Flags & FFXU.Interop.LayerStates.FlagUiActive) != 0,
                (_layerStates.Flags & FFXU.Interop.LayerStates.FlagUiSuppressed) != 0, s.World.Battle);
            bool layersUnlinked = hasStates && _layerStates.LayersUnlinked;
            bool layersDrawn = live == null
                ? !layersUnlinked
                : ShouldDrawLayers(live.Loaded, uiOverlay, live.Drawn, uiPrerenderDrawn, layersUnlinked);
            if (!uiOverlay && camera != null) TickRebuilt(s, c, far, layersDrawn);
            else if (_rebuilt != null && ShouldHideRebuilt(uiOverlay, camera != null, _rebuilt.Drawing, layersDrawn))
                _rebuilt.Hide(uiOverlay ? "UI overlay" : "2D layers hidden");
            _visible.Clear();
            // lane B463b: an owner's hold (SetUiOverlayHidden) keeps the layers of a UI prerender overlay off but those
            // every holder keeps; the hold is read once a frame here, its predicates only while one stands
            bool overlayHeld = uiOverlay && UiOverlayHidden;
            bool blockProbe = BenchProbe.On;
            foreach (var l in _layers)
            {
                var r = l.Renderer!;
                int scene = l.Scene, id = l.Id;
                bool shown = true;
                if (live != null)
                    foreach (var e in live.Entries) if (e.Scene == scene && e.Id == id) shown = e.Shown;
                bool on = shown && scene == (live?.Scene ?? 0) && layersDrawn
                    && ShouldDrawOverlayLayer(uiOverlay, overlayHeld, overlayHeld && UiOverlayLayerKept(id));
                bool turnsOn = on && l.Enabled != 1;
                if (l.Enabled != (on ? 1 : 0)) { r.enabled = on; l.Enabled = on ? 1 : 0; }
                // lane B214: a block only for a state the renderer was not given (the material's own is the identity at
                // alpha 1); the state is looked for when the states were read this call, when the layer turns on, and
                // when its ultrawide dock offset changes on window resize (lane B380).
                float offsetX = UiOverlayLayerOffsetX(uiOverlay, _hasLeftSidebar, l.PxMin, scaleX);
                bool offsetChanged = l.BlockApplied && Mathf.Abs(offsetX - l.AppliedOffsetX) > 1e-5f;
                if (BlockLookedFor(on, turnsOn || offsetChanged, statesChanged, l.BlockApplied))
                {
                    long blockStart = blockProbe ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                    bool found = _layerStates.TryGet(scene, id, out var st), has = hasStates && found;
                    if (offsetChanged || BlockNeeded(l.BlockApplied, has, l.HasState, st, l.State)) ApplyBlock(l, has, st, offsetX);
                    if (blockProbe) BenchProbe.AddTicks("layers/blocks", System.Diagnostics.Stopwatch.GetTimestamp() - blockStart);
                }
                // lane R13: the rebuilt plane of this layer follows it (shown, picture); the flat one is then out of sight
                if (!uiOverlay) _rebuilt?.Follow(r, on);
                if (on) _visible.Add(r);
            }
            // task #67: said once a room, when it happened: the layers followed the snapshot before the game had a camera
            if (camera == null) _noCameraFrames++;
            else if (_noCameraFrames > 0)
            {
                Debug.Log($"ffx: 2D layers: {_noCameraFrames} frames without a game camera at {_shown} ({_visible.Count} drawn)");
                _noCameraFrames = 0;
            }
            // lane B214: once an overlay room, what its layers do (the states, the game's DrawUIPrerenderScene)
            if (uiOverlay && !_overlaySaid)
            {
                _overlaySaid = true;
                Debug.Log($"ffx: 2D layers: UI prerender overlay at {_shown}: {(layersDrawn ? "drawn" : "undrawn")}, " +
                    $"states {(hasStates ? "read" : "none")}, {_visible.Count} of {_layers.Count} layers on");
            }
            if (_rebuilt != null && !uiOverlay)
            {
                // lane R13: the rebuilt floor draws inside the painting only (B51's side fill draws outside it)
                var (leftX, rightX) = PaintingBoundsNdcFromScale(scaleX, window.z);
                var (bottom, top) = PaintingVerticalBoundsNdc(window);
                var painting = new Vector4(leftX, rightX, bottom, top);
                if (!_hasRoomPainting || painting != _lastRoomPainting)
                {
                    _lastRoomPainting = painting;
                    _hasRoomPainting = true;
                    Shader.SetGlobalVector(RoomPaintingId, painting);
                }
            }
            if (ShouldShowSideFill(_visible.Count, uiOverlay, aspect, window))
            {
                var (bottomY, topY) = PaintingVerticalBoundsNdc(window);
                _sideFill ??= RoomSideFill.Create();
                _sideFill?.SetActive(_visible, scaleX, window, bottomY, topY);
                SetSceneryBounds(SceneryClipBounds(true, uiOverlay, aspect, window));
                UiOverlayActive = false;
                UiOverlayLeftDocked = false;
                UiOverlayHasSidebar = false;
            }
            else
            {
                _sideFill?.SetInactive();
                SetSceneryBounds(Vector4.zero);
                UiOverlayActive = OverlayActive(uiOverlay, _visible.Count);
                UiOverlayLeftDocked = UiOverlayActive && _hasLeftSidebar && scaleX < 1f - 1e-4f;
                UiOverlayHasSidebar = UiOverlayActive && _hasLeftSidebar;
            }
        }
    }
}
