// FFXU (lane B463b round 2, airship-map-design): our own airship destination screen over the game's 3D world map
// (room 382, its overlay held hidden through the seam). Two takes, glass (the default) and the minimal readout, share
// everything but the look: the list (the game's destinations in its own order), one cursor for the mouse, the keys and
// the pad, the places marked on the map through the game's own camera, a reticle whose corner brackets travel with the
// cursor and close on its place, a compass bearing and the destination readout. Every motion is eased on the screen's
// clock, and nothing is posed once everything has settled.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.AirshipMap;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal enum AirshipUiTake
    {
        /// <summary>A: FFX menu glass with brass trim.</summary>
        Glass,
        /// <summary>The minimal take: type and hairlines on the map, bare names on the marks.</summary>
        Readout,
    }

    /// <summary>An element drawn with the painter: anti-aliased lines, rings, diamonds and chevrons the fonts lack.</summary>
    internal sealed class UiPaint : VisualElement
    {
        private readonly Action<Painter2D, Rect> _paint;

        public UiPaint(Action<Painter2D, Rect> paint)
        {
            _paint = paint;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += ctx => _paint(ctx.painter2D, contentRect);
        }
    }

    [DefaultExecutionOrder(1130)]
    internal sealed partial class AirshipUiScreen : MonoBehaviour
    {
        /// <summary>Under plugin windows (<see cref="FFXU.Runtime.UI.PanelSortOrder.ModPanels"/>,
        /// <see cref="FFXU.Runtime.UI.PanelSortOrder.GameUi"/>), the bug report, toasts and the FPS HUD.</summary>
        public const int PanelOrder = FFXU.Runtime.UI.PanelSortOrder.AirshipScreen;

        // motion (seconds): quick enough to follow the keys, slow enough to read as movement
        internal const float CursorMove = 0.16f, ScrollMove = 0.22f, ReticleMove = 0.30f, HoverIn = 0.22f, HoverOut = 0.30f;
        internal const float ChooseIn = 0.34f, ChooseOut = 0.24f, NeedleMove = 0.55f, ReadoutIn = 0.26f, ReadoutFloor = 0.35f;
        internal const float ShowIn = 0.22f, ShowOut = 0.16f;

        public AirshipUiTake Take { get; private set; }

        /// <summary>The screen's clock (seconds); unscaled real time when null. Self-tests step it per frame.</summary>
        public Func<float>? Clock;

        /// <summary>Read the keyboard, pad and mouse each frame (false: a self-test drives the screen).</summary>
        public bool ReadDevices = true;

        /// <summary>Draw a pointer where <see cref="PointerMove"/> last put it (self-test pictures: the system cursor is
        /// not in a screen capture).</summary>
        public bool ShowPointer;

        /// <summary>Raised when the player confirms the chosen row a second time: fly there.</summary>
        public event Action<int>? Flown;

        /// <summary>Raised when the player backs out with nothing chosen.</summary>
        public event Action? BackedOut;

        internal AirshipUiCursor Cursor { get; } = new AirshipUiCursor(0, 1);
        internal AirshipUiRow[] Rows { get; private set; } = Array.Empty<AirshipUiRow>();
        internal AirshipUiPlace[] Places { get; private set; } = Array.Empty<AirshipUiPlace>();

        /// <summary>Frames the screen posed anything (cost runs: a settled screen poses nothing).</summary>
        internal int Poses { get; private set; }
        /// <summary>How many times the marks were placed through the game's camera (the self-test's check that a hidden
        /// screen does no work).</summary>
        internal int Placements { get; private set; }
        // faded out and taken out of the panel's drawing: nothing is placed or posed until it is shown again
        private bool _putAway;

        private float Now => Clock?.Invoke() ?? Time.unscaledTime;

        private PanelSettings? _settings;
        private VisualElement _root = null!;
        private VisualElement _mapLayer = null!, _uiLayer = null!;

        // ---- list (the take builds it and fills these) ----
        private VisualElement? _viewport, _rowsBox, _cursorBar, _cursorPointer, _upArrow, _downArrow;
        private Label[] _rowNames = Array.Empty<Label>();
        private VisualElement?[] _rowMarks = Array.Empty<VisualElement?>();
        private Rect _listRect;
        private float _rowH = 40f;
        private int _visible = 12;
        private Color _rowDim, _rowLit, _rowChosen;
        private float _pointerX, _rowShift;

        // ---- compass ----
        private VisualElement? _needle;
        private Label? _heading;
        private static readonly string[] Degrees = MakeDegrees();

        // ---- readout ----
        private VisualElement? _readBody, _readHeadIdle, _readHeadChosen, _readLamp;
        private Label? _readName, _readSub, _readAlt;
        // the name's own size and the width it may take; a longer name is scaled down to fit (FitReadName)
        private float _readNameSize, _readNameRoom;
        private bool _readNameFit;

        // ---- map ----
        private sealed class Mark
        {
            public AirshipUiPlace Place = null!;
            /// <summary>Every list row index sharing this map point (PrimaryRow first).</summary>
            public int[] Rows = Array.Empty<int>();
            public int PrimaryRow = -1, DisplayRow = -1;
            public bool IsDiscoverable;
            public VisualElement Root = null!, Plate = null!, Leader = null!, Fill = null!;
            public VisualElement? Lit, Chosen, Glow, OuterRingHot;
            public Label Name = null!;
            public Color Text, TextLit, TextChosen;
            public float LeaderIdle = 0.7f, DiamondR, RingR;
            public LookTween Deco, Sel, Vis, Swap, LabelVis;
            public Vector2 At;
            /// <summary>In front of the camera; Clear: and not under one of the take's panels (drawn and clickable).</summary>
            public bool Front, Clear;
            /// <summary>The label pose drawn (<see cref="Shown"/>) and the one wanted (<see cref="Want"/>); a change
            /// cross-fades (<see cref="Swap"/>) and moves the geometry at the fade's midpoint.</summary>
            public LabelPose Home;
            public int Shown = AirshipUiLabels.None, Want = AirshipUiLabels.None;
            public bool Swapping, LabelWanted, LabelPendingShow;
            public int LabelPriority = 2;
            /// <summary>EditMode tests: plate size fallback when no runtime panel layout has run.</summary>
            public Vector2 TestPlateSize;
            /// <summary>The leader's three points (from the place), read by its painter.</summary>
            public Vector2 LeaderA, LeaderB, LeaderC;
            /// <summary>The take's side-dependent plate styling (a tab on the leader's side, padding).</summary>
            public Action<bool>? Sided;

            public bool ContainsRow(int row)
            {
                if (row < 0) return false;
                for (int i = 0; i < Rows.Length; i++) if (Rows[i] == row) return true;
                return false;
            }
        }

        /// <summary>A label switching poses fades out, moves and fades back in over this long (seconds).</summary>
        internal const float LabelSwap = 0.36f;
        /// <summary>Soft fade durations for rotating map labels (seconds).</summary>
        internal const float LabelFadeIn = 0.38f, LabelFadeOut = 0.32f, LabelHoverFadeOut = 0.12f;
        /// <summary>The leader's drawing box, each way from the place (longer than any pose's leader and run).</summary>
        private const float LeaderBox = 128f;
        /// <summary>Labels keep this far from the screen's edges (on top of the chooser's margin).</summary>
        private const float EdgeInset = 12f;
        private const int MaxExternalCovers = 32;

        private Mark[] _marks = Array.Empty<Mark>();
        private Vector2[] _rowAt = Array.Empty<Vector2>();
        // a row's point is in front of the camera; and clear of the take's panels (drawn, clickable, aimed at)
        private bool[] _rowFront = Array.Empty<bool>(), _rowClear = Array.Empty<bool>();
        // what the take's panels cover (panel units; an area held to the right keeps its x as the gap to the right edge,
        // one held to the bottom right its y as the gap to the bottom: AnchorTopLeft, AnchorBottomRight, AnchorTopRight)
        private readonly List<(Rect r, int anchor)> _covers = new List<(Rect, int)>();
        // live external UI rects (plugin windows, toasts, bug report) in 1080p panel units
        private readonly List<Rect> _externalCovers = new List<Rect>(MaxExternalCovers);
        private readonly List<Rect> _lastExternalCovers = new List<Rect>(MaxExternalCovers);
        // the areas a label keeps clear of, filled in place each placement (no allocation per frame)
        private Rect[] _avoid = Array.Empty<Rect>();
        private readonly AirshipUiLabelPlanner _labelPlanner = new AirshipUiLabelPlanner();
        private LabelPlanItem[] _planItems = Array.Empty<LabelPlanItem>();
        private LabelPlanOut[] _planOut = Array.Empty<LabelPlanOut>();
        private int _hoveredMark = -1, _lastLabelEpoch = int.MinValue;
        private bool _labelsPending = true;
        private Camera? _cam;
        private VisualElement? _reticle;
        private readonly VisualElement?[] _corners = new VisualElement?[4];
        private float _retClosed = 12f, _retOpen = 10f;
        private VisualElement? _pointerMark;

        /// <summary>EditMode tests: override live external UI covers (plugin windows, bug report, toasts).</summary>
        internal static Action<Vector2, List<Rect>>? ExternalCoversOverrideForTest;

        // ---- motion ----
        // the reticle travels on the board (_retU, _retV), so it stays on its place while the game's camera moves
        private LookTween _cursorY, _scrollY, _retU, _retV, _retTravel, _retAlpha, _bearing, _readFade, _chosen, _up, _down, _shown;
        private float _bearingTarget;
        private int _seenVersion = -1, _shownRow = -1, _shownChosen = -2;
        private bool _dirty = true;
        private Vector2 _lastScreen = new Vector2(-1f, -1f);
        private Vector3 _lastCamPos;
        private Quaternion _lastCamRot;
        private float _lastCamFov;

        // ---- the view (the game's camera, moved by the cursor: AirshipUiCameraHop) ----
        private AirshipUiCameraHop? _hop;
        // the cursor last moved with the pointer (a hover holds the view still under it); a place chosen on the map is
        // held where it was clicked (_pickAnchor, panel units)
        private bool _byPointer, _pickAnchored;
        private Vector2 _pickAnchor;
        // the left edge of the open map (the take's list and its shade end there): the view's eye rests midway to the right
        private float _viewLeft = 470f;
        internal const float ViewY = 500f;
        // how far the view goes: toward a row the keys step to (pull, zoom), and onto a chosen place (with a turn)
        internal const float StepPull = 0.5f, StepZoom = 0.1f, PickPull = 1f, PickZoom = 0.34f, PickSpin = 14f;

        // ---- input ----
        private AirshipUiRepeat _repeat;
        private Vector2? _lastPointer;
        // where the mouse was when it last counted as moved (panel units): it moves the globe's pace once it is
        // AimTravel from there, so a slow aim counts at any frame rate and a trembling desk does not
        private Vector2? _aimFrom;
        private const float AimTravel = 2f;
        private Vector2 _pointer = new Vector2(-100f, -100f);
        private AudioSource? _sfxSource;
        private AirshipUiCursorSoundGate _soundGate;

        /// <summary>Cursor move sounds played on this screen (self-tests and EditMode tests).</summary>
        internal int CursorSoundsPlayed { get; private set; }

        /// <summary>
        /// The screen in <paramref name="take"/>'s look. Its rows are the game's own list when one is given
        /// (<paramref name="list"/>, <paramref name="count"/> destination ids in the list's order), else every destination
        /// in the game's order (the pictures, and a game without the list read).
        /// </summary>
        internal static AirshipUiScreen Create(AirshipUiTake take, IReadOnlyList<int>? list = null, int count = 0)
        {
            var go = new GameObject("Airship UI " + take);
            var s = go.AddComponent<AirshipUiScreen>();
            s.Build(take, list, count);
            return s;
        }

        private void Build(AirshipUiTake take, IReadOnlyList<int>? list, int count)
        {
            Take = take;
            AirshipUiRow[] rows;
            AirshipUiPlace[] places;
            if (list != null) AirshipUiModel.Build(list, count, AirshipMapData.NameForBit, out rows, out places);
            else AirshipUiModel.Build(AirshipMapData.NameForBit, out rows, out places);
            Rows = rows;
            Places = places;

            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.hideFlags = HideFlags.DontSave;
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            // drawn in 1080p units: one unit is one pixel at 1080 lines, more above
            _settings.referenceResolution = new Vector2Int(1920, 1080);
            _settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            _settings.match = 1f;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = PanelOrder;
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            _root = doc.rootVisualElement;
            _root.pickingMode = PickingMode.Ignore;

            _mapLayer = UiArt.Box("airship-ui-map");
            UiArt.Fill(_mapLayer);
            _uiLayer = UiArt.Box("airship-ui");
            UiArt.Fill(_uiLayer);

            switch (take)
            {
                case AirshipUiTake.Glass: BuildGlass(); break;
                default: BuildReadout(); break;
            }
            BuildExtras();
            // the map's marks go under the panels: a label never covers the list
            _root.Add(_mapLayer);
            _root.Add(_uiLayer);

            _pointerMark = new UiPaint(PaintPointer);
            UiArt.At(_pointerMark, 0f, 0f, 22f, 28f);
            _pointerMark.style.display = DisplayStyle.None;
            _root.Add(_pointerMark);

            _sfxSource = gameObject.AddComponent<AudioSource>();
            _sfxSource.playOnAwake = false;
            _sfxSource.spatialBlend = 0f;
            _sfxSource.ignoreListenerVolume = false;
            if (GameHost.Instance is { Started: true, Game: { } game }) AirshipUiCursorSound.Warm(game);

            Cursor.Reset(Rows.Length, _visible);
            float now = Now;
            _cursorY.Snap(0f);
            _scrollY.Snap(0f);
            _retTravel.Snap(1f);
            _retAlpha.Snap(0f);
            _readFade.Snap(1f);
            _chosen.Snap(0f);
            _up.Snap(0f);
            _down.Snap(Rows.Length > _visible ? 1f : 0f);
            _bearing.Snap(0f);
            _shown.Snap(1f);
            foreach (var m in _marks) { m.Deco.Snap(0f); m.Sel.Snap(0f); m.Vis.Snap(0f); m.Swap.Snap(1f); m.LabelVis.Snap(0f); }
            SnapExtras(now);
            // the covers, external UI windows, each place's mark and label, and the ship's ring stack, ring and tag
            _avoid = new Rect[_covers.Count + MaxExternalCovers + 2 * _marks.Length + 8];
            _planItems = new LabelPlanItem[_marks.Length];
            _planOut = new LabelPlanOut[_marks.Length];
            if (Application.isPlaying && AirshipUiCameraHop.Enabled) _hop = AirshipUiCameraHop.Ensure();
            PlaceOnMap(force: true);
            Retarget(now, snap: true);
            foreach (var m in _marks) m.Vis.Snap(m.Clear ? 1f : 0f);
        }

        private void OnDestroy()
        {
            if (_settings != null)
            {
                if (Application.isPlaying) Destroy(_settings);
                else DestroyImmediate(_settings);
            }
            // a screen faded out (the look switch's old one) has already let the view go; the new one holds it now
            if (_hop != null)
            {
                if (Shown) _hop.Release();
                if (_hop.Clock == Clock) _hop.Clock = null;
            }
        }

        // ================================================================== input

        /// <summary>
        /// A pick is in flight (the board drives the game's own cursor to it): the cursor holds still on the chosen row
        /// and takes no steps, hovers, clicks or confirms. Back still leaves (the board drops the pick).
        /// </summary>
        public bool Locked { get; set; }

        /// <summary>Up (-1) or down (+1): the keys and the pad.</summary>
        internal void Step(int dir)
        {
            if (Locked) return;
            KeysMove();
            Cursor.Step(dir);
        }

        /// <summary>The keys, the pad or the wheel move the cursor: the view follows it again.</summary>
        private void KeysMove()
        {
            _byPointer = false;
            _pickAnchored = false;
            if (_hop != null) _hop.KeysMove();
        }

        /// <summary>The mouse wheel (notches &gt; 0 down): scrolls the list view (<see cref="AirshipUiCursor.Top"/>).
        /// When the pointer is over the list, updates the highlight to whichever row is now under it.</summary>
        internal void Wheel(int notches)
        {
            if (Locked) return;
            bool scrolled = Cursor.Wheel(notches);
            if (scrolled && _listRect.Contains(_pointer))
            {
                int under = ListRowAt(_pointer);
                if (under >= 0 && Cursor.Hover(under)) _byPointer = true;
            }
        }

        /// <summary>The list row under <paramref name="p"/> (panel units), using the logical scroll position
        /// (<see cref="AirshipUiCursor.Top"/>) so a wheel scroll immediately targets the row scrolling under the
        /// pointer and a small mouse move never snaps back while the scroll eases. A click uses the drawn scroll
        /// (<see cref="ListRowAtDrawn"/>): the names are still easing for 0.22 s, and the row under the pointer is
        /// the one on screen, not the one the list is scrolling toward.</summary>
        private int ListRowAt(Vector2 p) => ListRowAt(p, Cursor.Top * _rowH);

        /// <summary>The list row drawn under <paramref name="p"/>, from the eased scroll rather than <see cref="AirshipUiCursor.Top"/>.</summary>
        private int ListRowAtDrawn(Vector2 p) => ListRowAt(p, _scrollY.Value(Now));

        private int ListRowAt(Vector2 p, float scrollY)
        {
            if (_rowH <= 0f) return -1;
            int row = Mathf.FloorToInt((p.y - _listRect.y + scrollY) / _rowH);
            return (uint)row < (uint)Rows.Length ? row : -1;
        }

        /// <summary>Confirm: choose the cursor's row; confirm a chosen row again to fly there.</summary>
        internal void ConfirmKey()
        {
            if (Locked) return;
            if (Cursor.Chosen < 0) KeysMove();
            int fly = Cursor.Press();
            if (fly >= 0) Flown?.Invoke(fly);
        }

        /// <summary>Back: un-choose, else leave the screen; while a pick is in flight, leave at once.</summary>
        internal void BackKey()
        {
            if (Locked || Cursor.Back()) BackedOut?.Invoke();
        }

        /// <summary>
        /// Shows or hides the whole screen, eased (<see cref="ShowIn"/>, <see cref="ShowOut"/>). A hidden screen reads no
        /// devices; once faded out it is taken out of the panel's layout and drawing.
        /// </summary>
        internal void Show(bool on, bool snap = false)
        {
            To(ref _shown, on ? 1f : 0f, Now, on ? ShowIn : ShowOut, LookCurve.OutCubic, snap);
            if (on)
            {
                _putAway = false;
                _hoveredMark = -1;
                _aimFrom = null;
                _lastLabelEpoch = int.MinValue;
                _labelPlanner.Reset();
                _root.style.display = DisplayStyle.Flex;
                ShipAnew(Now);
            }
            _dirty = true;
            AimView(Cursor.Index, Cursor.Chosen, true, true);
        }

        /// <summary>True while the screen is shown or fading in (not while it fades out).</summary>
        internal bool Shown => _shown.Target > 0.5f;

        /// <summary>Every cursor-driven value straight to where the cursor is (an opening screen starts settled on
        /// the game's own row, not scrolling to it from the top).</summary>
        internal void SnapToCursor()
        {
            KeysMove();
            Retarget(Now, snap: true);
        }

        /// <summary>Lane menu-instant-select: the cursor on <paramref name="row"/> in one step and without its sound (a mod's
        /// selection); a choice not flown yet is let go. False while a pick is in flight, or with no such row.</summary>
        internal bool SelectRow(int row)
        {
            if (Locked || !Cursor.Place(row)) return false;
            SnapToCursor();
            return true;
        }

        /// <summary>
        /// <see cref="SnapToCursor"/> for the look switch: a place chosen on the map stays held where it was clicked
        /// (the old look's anchor), instead of gliding to the middle of the map as a key pick would.
        /// </summary>
        internal void SnapLike(AirshipUiScreen from)
        {
            SnapToCursor();
            if (Cursor.Chosen < 0 || !from._pickAnchored) return;
            _byPointer = from._byPointer;
            _pickAnchored = true;
            _pickAnchor = from._pickAnchor;
            AimView(Cursor.Index, Cursor.Chosen, false, true);
        }

        /// <summary>The pointer moved to <paramref name="p"/> (panel units). A resting pointer keeps the cursor where the keys
        /// put it; a moving one takes it to the row or place under it.</summary>
        internal void PointerMove(Vector2 p)
        {
            _pointer = p;
            if (Locked) { _lastPointer = p; return; }
            int hoverMark = MapMarkAt(p);
            if (hoverMark != _hoveredMark)
            {
                _hoveredMark = hoverMark;
                _labelsPending = true;
                _dirty = true;
            }
            int under = RowAt(p);
            int next = AirshipMapMath.PointerHover(p, _lastPointer, -1, under);
            bool aimed = _aimFrom is { } from && (p - from).sqrMagnitude > AimTravel * AimTravel;
            if (aimed || _aimFrom == null) _aimFrom = p;
            if (_hop != null && OverMap(p)) _hop.PointOverMap(aimed, hoverMark >= 0);
            _lastPointer = p;
            if (next >= 0 && Cursor.Hover(next)) _byPointer = true;
            if (ShowPointer && _pointerMark != null)
            {
                _pointerMark.style.display = DisplayStyle.Flex;
                _pointerMark.style.translate = new Translate(p.x, p.y);
            }
        }

        /// <summary>A click at <paramref name="p"/>: choose the row or place under it; click the chosen one again to fly.</summary>
        internal void Click(Vector2 p)
        {
            if (Locked) return;
            if (OverChip(p)) { SwitchKey(); return; }
            if (_hop != null && OverMap(p)) _hop.PointOverMap(true, false);
            int row = RowAt(p, drawnList: true);
            if (row >= 0 && row != Cursor.Chosen)
            {
                // a place chosen on the map stays where it was clicked while the view swings in on it
                _byPointer = true;
                bool inList = _listRect.Contains(p) || RecentAt(p, out _) >= 0;
                _pickAnchored = !inList && PlaceAt(row, out _pickAnchor);
            }
            int fly = Cursor.Click(row);
            if (fly >= 0) Flown?.Invoke(fly);
        }

        private void ReadInput(float now)
        {
            // Lane B572: through the shared screen gate, so a key typed into the bug report's box (or any focused text
            // field) never steps the list or picks a place under it. Update calls this only while the gate is open;
            // these reads say so again for the devices themselves.
            var kb = FfxuKeys.ScreenKeyboard();
            var pad = FfxuKeys.ScreenPad();
            // the bug report's own window takes the mouse too: no click or wheel picks a place under it
            var mouse = FfxuKeys.ScreenInputFree() ? Mouse.current : null;
            int dir = 0;
            bool confirm = false, back = false;
            if (kb != null)
            {
                if (kb.upArrowKey.isPressed || kb.wKey.isPressed) dir = -1;
                else if (kb.downArrowKey.isPressed || kb.sKey.isPressed) dir = 1;
                confirm |= kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame;
                back |= kb.escapeKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame;
            }
            if (pad != null)
            {
                float y = pad.leftStick.ReadValue().y;
                if (pad.dpad.up.isPressed || y > 0.55f) dir = -1;
                else if (pad.dpad.down.isPressed || y < -0.55f) dir = 1;
            }
            if (kb != null || pad != null)
            {
                // Lane B572 (4b): Confirm and Back are whatever the game's own screens take as them, from the player's
                // bindings (keyboard C / X or their rebinding in Settings › Controls, the pad's Confirm / Cancel buttons),
                // not a second hard-coded list; Enter, Space, Esc and Backspace stay as this screen's own extras.
                confirm |= GameInput.ConfirmPressedThisFrame();
                back |= GameInput.CancelPressedThisFrame();
            }
            if (confirm) ConfirmKey();
            if (back) BackKey();
            ReadExtraKeys(kb, pad);
            int step = _repeat.Update(dir, now);
            if (step != 0) Step(step);
            if (step != 0 && Cursor.LastStepWrapped) _repeat.Pause(now);
            if (mouse != null && _root.panel != null)
            {
                Vector2 sp = mouse.position.ReadValue();
                HandleMouseInput(
                    sp,
                    mouse.leftButton.wasPressedThisFrame,
                    mouse.rightButton.wasPressedThisFrame || mouse.backButton.wasPressedThisFrame,
                    mouse.scroll.ReadValue().y);
            }
        }

        /// <summary>EditMode tests: override higher-panel hit-testing (plugin windows, bug report, FPS HUD).</summary>
        internal static Func<Vector2, bool>? HigherPanelHitOverrideForTest;

        /// <summary>
        /// Lane B586: true when <paramref name="screenPos"/> (Input System screen pixels, y=0 at bottom) lies over a
        /// UI Toolkit panel sorted above this screen (plugin windows on <c>Ui</c>, Esc menu, bug report, toasts, FPS
        /// HUD, frame telemetry). Clicks, hovers and wheel events there belong to that panel, never to the airship
        /// list or map beneath it.
        /// </summary>
        internal static bool PointerOverHigherPanel(Vector2 screenPos)
        {
            if (HigherPanelHitOverrideForTest is { } testOverride) return testOverride(screenPos);
            if (FpsHud.ClaimsPress(screenPos)) return true;
            if (FrameTelemetryView.ClaimsPress(screenPos)) return true;
            var ui = FFXU.Runtime.UI.Ui.Instance;
            if (ui == null || !ui.isActiveAndEnabled) return false;
            if (ui.OverlayRoot?.panel is not { } panel) return false;
            Vector2 topLeft = new Vector2(screenPos.x, Screen.height - screenPos.y);
            Vector2 panelPos = RuntimePanelUtils.ScreenToPanel(panel, topLeft);
            return panel.Pick(panelPos) != null;
        }

        /// <summary>Processes one frame of mouse input, yielding to any higher-sorted panel under the pointer.</summary>
        internal bool HandleMouseInput(Vector2 screenPos, bool leftPressed, bool backPressed, float scrollY)
        {
            if (PointerOverHigherPanel(screenPos))
            {
                _lastPointer = null;
                _aimFrom = null;
                if (_hoveredMark >= 0) { _hoveredMark = -1; _labelsPending = true; _dirty = true; }
                ChipHover(new Vector2(-1000f, -1000f));
                return false;
            }
            Vector2 p = _root != null && _root.panel != null
                ? RuntimePanelUtils.ScreenToPanel(_root.panel, new Vector2(screenPos.x, Screen.height - screenPos.y))
                : screenPos;
            PointerMove(p);
            ChipHover(p);
            if (leftPressed) Click(p);
            if (backPressed) BackKey();
            if (scrollY > 0.01f) Wheel(-1);
            else if (scrollY < -0.01f) Wheel(1);
            return true;
        }

        /// <summary>The map mark index under <paramref name="p"/> (its ring/diamond or visible name plate), or -1.</summary>
        private int MapMarkAt(Vector2 p)
        {
            if (_listRect.Contains(p)) return -1;
            RecentAt(p, out bool inRecent);
            if (inRecent) return -1;
            if (UnderCover(p, 0f)) return -1;
            float now = Now;
            // Closest mark circle first (prevents a nearby plate from stealing direct point hits).
            int best = -1;
            float bestSq = 22f * 22f;
            for (int i = 0; i < _marks.Length; i++)
            {
                var m = _marks[i];
                if (!m.Clear || m.PrimaryRow < 0) continue;
                float sq = (p - m.At).sqrMagnitude;
                if (sq <= bestSq) { bestSq = sq; best = i; }
            }
            if (best >= 0) return best;
            for (int i = 0; i < _marks.Length; i++)
            {
                var m = _marks[i];
                if (!m.Clear || m.PrimaryRow < 0) continue;
                if (m.LabelVis.Value(now) > 0.25f && m.Plate.worldBound.Contains(p)) return i;
            }
            return -1;
        }

        /// <summary><paramref name="p"/> is on the open map: on the screen and on none of the take's panels, nor under
        /// another window.</summary>
        internal bool OverMap(Vector2 p) => OnScreen(p, PanelSize, 0f) && !_listRect.Contains(p) && !UnderCover(p, 0f);

        /// <summary>The row under <paramref name="p"/> (panel units): a list row, a recent row, or any destination's
        /// mark (its ring/diamond or visible name plate) on the map; -1 for none. Hover and the wheel use the logical
        /// list scroll; <see cref="Click"/> hit-tests the list against the drawn scroll.</summary>
        internal int RowAt(Vector2 p) => RowAt(p, drawnList: false);

        private int RowAt(Vector2 p, bool drawnList)
        {
            if (_listRect.Contains(p)) return drawnList ? ListRowAtDrawn(p) : ListRowAt(p);
            int recent = RecentAt(p, out bool inRecent);
            if (inRecent) return recent;
            int mark = MapMarkAt(p);
            if (mark >= 0)
            {
                var m = _marks[mark];
                return m.ContainsRow(Cursor.Index) ? Cursor.Index : m.PrimaryRow;
            }
            return -1;
        }

        // ================================================================== queries (self-tests)

        internal Vector2 MarkAt(int place) => _marks[place].At;
        /// <summary>The place's mark is drawn and can be pointed at: in front of the camera, on the screen and clear of
        /// the take's panels.</summary>
        internal bool MarkClear(int place) => _marks[place].Clear;
        internal Rect PlateRect(int place) => _marks[place].Plate.worldBound;
        /// <summary>The label pose the place shows: <see cref="AirshipUiLabels.Designed"/> or an index into
        /// <see cref="AirshipUiLabels.Around"/>.</summary>
        internal int LabelPoseOf(int place) => _marks[place].Shown;
        internal int MapMarkCount => _marks.Length;
        internal int HoveredMarkIndex => _hoveredMark;
        internal bool MarkLabelVisible(int markIndex) =>
            (uint)markIndex < (uint)_marks.Length && _marks[markIndex].Clear
            && _marks[markIndex].Shown != AirshipUiLabels.None && _marks[markIndex].LabelVis.Value(Now) > 0.5f;
        internal bool MarkLabelWanted(int markIndex) =>
            (uint)markIndex < (uint)_marks.Length && _marks[markIndex].LabelWanted;
        internal float MarkLabelOpacity(int markIndex) =>
            (uint)markIndex < (uint)_marks.Length ? _marks[markIndex].Plate.style.opacity.value : 0f;
        internal void ConfigureMarkForLabelTest(int markIndex, Vector2 at, Vector2 plateSize)
        {
            var m = _marks[markIndex];
            m.Clear = m.Front = true;
            m.At = at;
            m.TestPlateSize = plateSize;
        }
        internal void ApplyLabelPlanForTest(int markIndex, bool wantShown, int wantPose, int priority, bool hoverActive, float now) =>
            ApplyMarkLabelPlan(_marks[markIndex], new LabelPlanOut { WantShown = wantShown, WantPose = wantPose }, priority, hoverActive, now);
        internal void PoseForTest(float now) => Pose(now);
        /// <summary>EditMode tests: the view this screen moves (a player makes its own, <see cref="AirshipUiCameraHop.Ensure"/>).</summary>
        internal void UseHopForTest(AirshipUiCameraHop hop) => _hop = hop;
        internal int VisibleLabelCount
        {
            get
            {
                float now = Now;
                int count = 0;
                for (int i = 0; i < _marks.Length; i++)
                    if (_marks[i].Clear && _marks[i].Shown != AirshipUiLabels.None && _marks[i].LabelVis.Value(now) > 0.5f)
                        count++;
                return count;
            }
        }
        internal int MarkIndexOfRow(int row)
        {
            for (int i = 0; i < _marks.Length; i++)
                if (_marks[i].ContainsRow(row)) return i;
            return -1;
        }
        internal int CoverCount => _covers.Count;
        internal Rect CoverRect(int i) => CoverAt(i, PanelSize);

        /// <summary>
        /// Every visibly shown label on the screen, clear of the take's panels, external UI windows and of the other
        /// visible labels (the plates at their unscaled size, as placed); false and why for the first that is not. A
        /// label mid-swap is skipped.
        /// </summary>
        internal bool LabelsClear(out string why)
        {
            var panel = PanelSize;
            var screen = new Rect(0f, 0f, panel.x, panel.y);
            float now = Now;
            for (int k = 0; k < _marks.Length; k++)
            {
                var m = _marks[k];
                if (!m.Clear || m.Swapping || m.Shown == AirshipUiLabels.None || m.LabelVis.Value(now) <= 0.02f) continue;
                Rect a = PlateNow(m);
                if (!(a.width > 0f)) continue;
                if (a.xMin < 0f || a.yMin < 0f || a.xMax > screen.xMax || a.yMax > screen.yMax)
                {
                    why = m.Name.text + "'s label leaves the screen at " + a;
                    return false;
                }
                for (int c = 0; c < _covers.Count; c++)
                    if (CoverAt(c, panel).Overlaps(a))
                    {
                        why = m.Name.text + "'s label is under panel " + c + " (" + CoverAt(c, panel) + ") at " + a;
                        return false;
                    }
                for (int e = 0; e < _externalCovers.Count; e++)
                    if (_externalCovers[e].Overlaps(a))
                    {
                        why = m.Name.text + "'s label is under external window " + e + " (" + _externalCovers[e] + ") at " + a;
                        return false;
                    }
                for (int j = 0; j < k; j++)
                {
                    var o = _marks[j];
                    if (!o.Clear || o.Swapping || o.Shown == AirshipUiLabels.None || o.LabelVis.Value(now) <= 0.02f) continue;
                    if (PlateNow(o).Overlaps(a))
                    {
                        why = "the labels of " + o.Name.text + " and " + m.Name.text + " overlap";
                        return false;
                    }
                }
            }
            return ShipLabelClear(screen, panel, out why);
        }

        private static Rect PlateNow(Mark m) =>
            AirshipUiLabels.PoseOf(m.Shown, m.Home).Plate(m.At, m.Plate.layout.size);
        internal Vector2 RowCentre(int row) => new Vector2(_listRect.center.x, _listRect.y + (row + 0.5f) * _rowH - _scrollY.Value(Now));
        internal bool Settled => !_dirty && !Moving(Now);

        // ================================================================== per frame

        private void Update()
        {
            float now = Now;
            if (_hop != null && _hop.Clock != Clock) _hop.Clock = Clock;
            if (AirshipUiPrefs.Version != _recentVersion) RefreshRecent();
            if (ReadDevices && Shown) ReadInput(now);
            // before the view's LateUpdate (AirshipUiCameraHop, 110): a step aims it this frame
            if (Cursor.Version != _seenVersion) Retarget(now, snap: false);
        }

        // The marks are placed once the drawn camera stands where it is drawn this frame (StateView3D 100, the view 110,
        // the camera modes 120): placed in Update they trailed a moving view by a frame.
        private void LateUpdate()
        {
            float now = Now;
            // A hidden screen stays built (the next open shows it at once) but does nothing per frame: the game's camera
            // keeps moving on the NavMap and in every room after it, and placing marks for nobody cost every frame for
            // the rest of the session. The last pose puts it away.
            if (!Shown && _shown.Settled(now))
            {
                if (!_putAway) Pose(now);
                return;
            }
            UpdateShip(now);
            if (RefreshExternalCovers(PanelSize)) _labelsPending = true;
            if (LabelEpoch(now) != _lastLabelEpoch) _labelsPending = true;
            PlaceOnMap(force: false);
            if (_readNameFit) FitReadName();
            if (_dirty || Moving(now)) Pose(now);
        }

        private int LabelEpoch(float now) =>
            Mathf.FloorToInt(Mathf.Max(0f, now - _shownAt) / AirshipUiLabelPlanner.RotationSeconds);

        /// <summary>Where row <paramref name="row"/>'s place stands on screen now (its mark, else its point), false when
        /// it is not drawn.</summary>
        private bool PlaceAt(int row, out Vector2 at)
        {
            foreach (var m in _marks)
                if (m.ContainsRow(row) && m.Front) { at = m.At; return true; }
            if ((uint)row < (uint)_rowAt.Length && _rowFront[row]) { at = _rowAt[row]; return true; }
            at = default;
            return false;
        }

        /// <summary>
        /// The view follows the cursor: a row the keys step to draws it part way toward the row's place; a chosen place
        /// is flown in on with a turn (held where it was clicked, or in the middle of the open map); a hover with the
        /// pointer starts no move, and a glide under way eases to a stop, so the place under the pointer stays there
        /// to be clicked; letting a pointer's choice go gives the view back to the game. A hidden screen gives it back.
        /// </summary>
        private void AimView(int row, int chosen, bool rowMoved, bool choiceChanged)
        {
            var hop = _hop;
            if (hop == null) return;
            if (!Shown) { hop.Release(); return; }
            hop.SetOrbitSlow(true);
            var focus = new Vector2((_viewLeft + PanelSize.x) * 0.5f, ViewY);
            if (chosen >= 0)
            {
                if (choiceChanged && (uint)chosen < (uint)Rows.Length && Rows[chosen].HasUv)
                    hop.Aim(Rows[chosen].Uv, _pickAnchored ? _pickAnchor : focus, PickPull, PickZoom, PickSpin);
                return;
            }
            if (choiceChanged && _byPointer) { hop.LetGo(); return; }
            if (rowMoved && _byPointer) { hop.Hold(); return; }
            if ((rowMoved || choiceChanged) && !_byPointer && (uint)row < (uint)Rows.Length && Rows[row].HasUv)
                hop.Aim(Rows[row].Uv, focus, StepPull, StepZoom, 0f);
        }

        /// <summary>
        /// Where each destination stands on screen, through the game's camera, and where each place's name hangs: again
        /// only when the camera or the screen changed, or a label still waits for its size. The game's camera follows
        /// its own cursor and eases after a question, so this runs every frame of a move; nothing here snaps the
        /// cursor's eased values (the reticle travels on the board and is projected as it is posed).
        /// </summary>
        private void PlaceOnMap(bool force)
        {
            var cam = StateView3D.ClassicCamera;
            var screen = new Vector2(Screen.width, Screen.height);
            if (cam == null)
            {
                if (force) { _mapLayer.style.display = DisplayStyle.None; }
                return;
            }
            var t = cam.transform;
            if (!force && !_labelsPending && cam == _cam && screen == _lastScreen && t.position == _lastCamPos
                && t.rotation == _lastCamRot && Mathf.Approximately(cam.fieldOfView, _lastCamFov)) return;
            _cam = cam;
            Placements++;
            _lastScreen = screen;
            _lastCamPos = t.position;
            _lastCamRot = t.rotation;
            _lastCamFov = cam.fieldOfView;
            _mapLayer.style.display = DisplayStyle.Flex;
            float now = Now;
            var panel = PanelSize;

            if (_rowAt.Length != Rows.Length)
            {
                _rowAt = new Vector2[Rows.Length];
                _rowFront = new bool[Rows.Length];
                _rowClear = new bool[Rows.Length];
            }
            for (int i = 0; i < Rows.Length; i++)
            {
                _rowFront[i] = Rows[i].HasUv && ToPanel(cam, Rows[i].Uv, out _rowAt[i]);
                _rowClear[i] = _rowFront[i] && OnScreen(_rowAt[i], panel, 10f) && !UnderCover(_rowAt[i], 10f);
            }
            foreach (var m in _marks)
            {
                m.Front = ToPanel(cam, m.Place.Uv, out m.At);
                float clearance = Mathf.Max(m.DiamondR, m.RingR);
                bool clear = m.Front && OnScreen(m.At, panel, clearance + 6f) && !UnderCover(m.At, clearance + 4f);
                if (clear != m.Clear) To(ref m.Vis, clear ? 1f : 0f, now, clear ? HoverIn : HoverOut, LookCurve.OutCubic, snap: false);
                m.Clear = clear;
                m.Root.style.translate = new Translate(m.At.x, m.At.y);
                m.Root.style.display = m.Front ? DisplayStyle.Flex : DisplayStyle.None;
            }
            PlaceLabels(now, panel);

            // the cursor's place went under a panel (or came out): the reticle fades, never jumps
            int row = Cursor.Index;
            bool has = RowClear(row);
            if (has && _retAlpha.Target < 0.5f)
            {
                _retU.Snap(Rows[row].Uv.x);
                _retV.Snap(Rows[row].Uv.y);
                _retTravel.Snap(1f);
            }
            if (_seenVersion >= 0) To(ref _retAlpha, has ? 1f : 0f, now, 0.2f, LookCurve.OutCubic, snap: false);
            _dirty = true;
        }

        private bool RowClear(int row) =>
            (uint)row < (uint)Rows.Length && Rows[row].HasUv && row < _rowClear.Length && _rowClear[row];

        private static bool OnScreen(Vector2 p, Vector2 panel, float inset) =>
            p.x >= inset && p.y >= inset && p.x <= panel.x - inset && p.y <= panel.y - inset;

        /// <summary>A take's panel covers this area (panel units, from the top left).</summary>
        private void Cover(float x, float y, float w, float h) => _covers.Add((new Rect(x, y, w, h), AnchorTopLeft));

        /// <summary>A take's panel anchored to the bottom right covers this area: <paramref name="right"/> and
        /// <paramref name="bottom"/> are its gaps to the screen's edges, so it follows a wider screen.</summary>
        private void CoverRight(float right, float bottom, float w, float h) =>
            _covers.Add((new Rect(right, bottom, w, h), AnchorBottomRight));

        private Rect CoverAt(int i, Vector2 panel)
        {
            var (r, anchor) = _covers[i];
            return anchor switch
            {
                AnchorBottomRight => new Rect(panel.x - r.x - r.width, panel.y - r.y - r.height, r.width, r.height),
                AnchorTopRight => new Rect(panel.x - r.x - r.width, r.y, r.width, r.height),
                _ => r,
            };
        }

        private bool UnderCover(Vector2 p, float pad)
        {
            var panel = PanelSize;
            for (int i = 0; i < _covers.Count; i++)
            {
                var c = CoverAt(i, panel);
                if (p.x >= c.xMin - pad && p.x <= c.xMax + pad && p.y >= c.yMin - pad && p.y <= c.yMax + pad) return true;
            }
            for (int i = 0; i < _externalCovers.Count; i++)
            {
                var c = _externalCovers[i];
                if (p.x >= c.xMin - pad && p.x <= c.xMax + pad && p.y >= c.yMin - pad && p.y <= c.yMax + pad) return true;
            }
            return false;
        }

        private static readonly string[] ExternalCoverContainers =
        {
            "mod-windows-safe",
            "mod-windows-full",
            "mod-windows-over-hud",
            "mod-windows-over-hud-full",
            "mod-windows-pc",
            "save-notice-safe",
            "pc-report-layer",
        };

        /// <summary>Collects live screen rects of visible plugin windows, toasts and the bug report into
        /// <see cref="_externalCovers"/> (1080p panel units); returns true if the set changed.</summary>
        private bool RefreshExternalCovers(Vector2 panel)
        {
            _externalCovers.Clear();
            if (ExternalCoversOverrideForTest is { } testOverride)
            {
                testOverride(panel, _externalCovers);
            }
            else if (FFXU.Runtime.UI.Ui.Instance?.OverlayRoot is { } uiRoot && uiRoot.panel != null)
            {
                Rect uiBounds = uiRoot.panel.visualTree.worldBound;
                if (uiBounds.width > 1f && uiBounds.height > 1f)
                {
                    float sx = panel.x / uiBounds.width, sy = panel.y / uiBounds.height;
                    CollectExternalFrom(uiRoot, uiBounds.width, uiBounds.height, sx, sy, _externalCovers);
                }
            }
            bool changed = _externalCovers.Count != _lastExternalCovers.Count;
            if (!changed)
            {
                for (int i = 0; i < _externalCovers.Count; i++)
                {
                    Rect a = _externalCovers[i], b = _lastExternalCovers[i];
                    if (Mathf.Abs(a.x - b.x) > 1f || Mathf.Abs(a.y - b.y) > 1f
                        || Mathf.Abs(a.width - b.width) > 1f || Mathf.Abs(a.height - b.height) > 1f)
                    {
                        changed = true;
                        break;
                    }
                }
            }
            if (changed)
            {
                _lastExternalCovers.Clear();
                for (int i = 0; i < _externalCovers.Count; i++) _lastExternalCovers.Add(_externalCovers[i]);
            }
            return changed;
        }

        private static bool IsExternalCoverContainer(string? name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < ExternalCoverContainers.Length; i++)
                if (string.Equals(name, ExternalCoverContainers[i], StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Collects visible external UI obstacle boxes (plugin windows, toasts, bug report, pickup feed)
        /// from <paramref name="root"/> in 1080p panel units without per-frame UQuery allocations.</summary>
        internal static void CollectExternalFrom(VisualElement root, float uiW, float uiH, float sx, float sy, List<Rect> into)
        {
            int n = root.childCount;
            for (int i = 0; i < n && into.Count < MaxExternalCovers; i++)
            {
                var child = root[i];
                string? name = child.name;
                if (IsExternalCoverContainer(name))
                {
                    CollectContainerBoxes(child, uiW, uiH, sx, sy, into);
                    continue;
                }
                if (string.Equals(name, FFXU.Runtime.UI.SafeArea.Name, StringComparison.Ordinal))
                {
                    int sn = child.childCount;
                    for (int j = 0; j < sn && into.Count < MaxExternalCovers; j++)
                    {
                        var sc = child[j];
                        if (string.Equals(sc.name, "pickup-feed", StringComparison.Ordinal))
                            CollectContainerBoxes(sc, uiW, uiH, sx, sy, into);
                    }
                }
            }
        }

        private static void CollectContainerBoxes(VisualElement container, float uiW, float uiH, float sx, float sy, List<Rect> into)
        {
            if (container.resolvedStyle.display == DisplayStyle.None || container.resolvedStyle.opacity <= 0.01f) return;
            Rect cb = container.worldBound;
            if (cb.width > 0f && cb.height > 0f && !IntersectsViewport(cb, uiW, uiH)) return;
            float pw = cb.width > 1f ? cb.width : uiW;
            float ph = cb.height > 1f ? cb.height : uiH;
            CollectVisibleChildBoxes(container, uiW, uiH, pw, ph, sx, sy, into, depth: 0);
        }

        private static bool IntersectsViewport(Rect b, float uiW, float uiH) =>
            b.xMax > 0f && b.yMax > 0f && b.xMin < uiW && b.yMin < uiH;

        private static void CollectVisibleChildBoxes(VisualElement parent, float uiW, float uiH, float parentW, float parentH,
            float sx, float sy, List<Rect> into, int depth)
        {
            if (depth > 3 || into.Count >= MaxExternalCovers) return;
            int n = parent.childCount;
            for (int i = 0; i < n && into.Count < MaxExternalCovers; i++)
            {
                var child = parent[i];
                if (child.resolvedStyle.display == DisplayStyle.None || child.resolvedStyle.opacity <= 0.01f) continue;
                Rect b = child.worldBound;
                if (!(b.width > 8f) || !(b.height > 8f)) continue;
                if (!IntersectsViewport(b, uiW, uiH)) continue;
                // Skip transparent full-screen wrappers (SafeArea, dimmer backdrop) and transparent full-width/height
                // layout bars (look-toast-host, free-cam-toast-host, mod-stop-toast-host) and descend into their real
                // boxes so hidden off-screen toasts never leave phantom obstacle strips across the screen.
                bool fullScreen = b.width >= parentW * 0.92f && b.height >= parentH * 0.92f;
                bool transparentBar = child.childCount > 0
                    && child.pickingMode == PickingMode.Ignore
                    && child.resolvedStyle.backgroundColor.a <= 0.01f
                    && (b.width >= parentW * 0.92f || b.height >= parentH * 0.92f);
                if (fullScreen || transparentBar)
                {
                    CollectVisibleChildBoxes(child, uiW, uiH, b.width, b.height, sx, sy, into, depth + 1);
                    continue;
                }
                into.Add(new Rect(b.x * sx, b.y * sy, b.width * sx, b.height * sy));
            }
        }

        /// <summary>
        /// Plans non-overlapping map labels for all clear destinations: clear of screen edges, take panels, live
        /// plugin windows, toasts, the bug report, the ship, all destination marks and each other. A hovered map mark
        /// gets top priority, the selected/chosen row next, and remaining crowded destinations rotate smoothly across
        /// slow epochs.
        /// </summary>
        private void PlaceLabels(float now, Vector2 panel)
        {
            var screen = new Rect(EdgeInset, EdgeInset, panel.x - 2f * EdgeInset, panel.y - 2f * EdgeInset);
            int needed = _covers.Count + _externalCovers.Count + 2 * _marks.Length + 8;
            if (_avoid.Length < needed) _avoid = new Rect[needed];
            int n = 0;
            for (int i = 0; i < _covers.Count; i++) _avoid[n++] = CoverAt(i, panel);
            for (int i = 0; i < _externalCovers.Count; i++) _avoid[n++] = _externalCovers[i];
            bool pending = false;
            // the ship's tag first: the places' labels keep clear of it and of the game's rings over the ship
            PlaceShipLabel(now, screen, ref n, ref pending);

            if (_planItems.Length != _marks.Length)
            {
                _planItems = new LabelPlanItem[_marks.Length];
                _planOut = new LabelPlanOut[_marks.Length];
            }
            int selRow = Cursor.Index, chosenRow = Cursor.Chosen;
            for (int k = 0; k < _marks.Length; k++)
            {
                var m = _marks[k];
                int priority = k == _hoveredMark ? 0
                    : (m.ContainsRow(selRow) || (chosenRow >= 0 && m.ContainsRow(chosenRow))) ? 1 : 2;
                _planItems[k] = new LabelPlanItem
                {
                    Clear = m.Clear,
                    At = m.At,
                    Size = m.Plate.layout.size,
                    Home = m.Home,
                    CurrentPose = m.Want,
                    WasShown = m.LabelWanted,
                    Priority = priority,
                };
            }
            int epoch = LabelEpoch(now);
            _lastLabelEpoch = epoch;
            pending |= _labelPlanner.Plan(_planItems, _marks.Length, screen, _avoid, n, epoch, _planOut);

            bool hoverActive = _hoveredMark >= 0;
            for (int k = 0; k < _marks.Length; k++)
                ApplyMarkLabelPlan(_marks[k], _planOut[k], _planItems[k].Priority, hoverActive, now);
            _labelsPending = pending;
        }

        private void ApplyMarkLabelPlan(Mark m, LabelPlanOut o, int priority, bool hoverActive, float now)
        {
            m.LabelPriority = priority;
            if (!o.WantShown)
            {
                if (m.LabelWanted)
                {
                    m.LabelWanted = false;
                    m.LabelPendingShow = false;
                    To(ref m.LabelVis, 0f, now, hoverActive ? LabelHoverFadeOut : LabelFadeOut, LookCurve.OutCubic, snap: false);
                    _dirty = true;
                }
                return;
            }
            m.LabelWanted = true;
            float visNow = m.LabelVis.Value(now);
            if (m.Shown == AirshipUiLabels.None || (m.LabelVis.Target < 0.5f && visNow <= 0.02f))
            {
                m.LabelVis.Snap(0f);
                m.Shown = m.Want = o.WantPose;
                m.Swapping = false;
                ApplyPose(m);
                m.LabelPendingShow = true;
                _dirty = true;
                return;
            }
            if (m.LabelVis.Target < 0.5f)
            {
                // Label was fading out (> 0.02) and became wanted again: resume cleanly if same pose & unobstructed,
                // otherwise let it finish fading to 0 before reappearing at the new pose.
                if (o.WantPose == m.Shown && !m.Swapping && !BlockedByOutgoingLabel(m, o.WantPose, now))
                {
                    m.Want = o.WantPose;
                    m.LabelPendingShow = false;
                    float dur = m.LabelPriority == 0 ? HoverIn : LabelFadeIn;
                    To(ref m.LabelVis, 1f, now, dur, LookCurve.OutCubic, snap: false);
                }
                else
                {
                    m.Want = o.WantPose;
                    m.LabelPendingShow = true;
                }
                _dirty = true;
                return;
            }
            if (m.LabelPendingShow)
            {
                if (o.WantPose != m.Shown)
                {
                    m.Shown = m.Want = o.WantPose;
                    ApplyPose(m);
                    _dirty = true;
                }
                return;
            }
            if (o.WantPose != m.Want)
            {
                m.Want = o.WantPose;
                if (!m.Swapping && o.WantPose != m.Shown) StartSwap(m, now);
                _dirty = true;
            }
        }

        private static void StartSwap(Mark m, float now)
        {
            m.Swapping = true;
            m.Swap.Snap(0f);
            m.Swap.To(1f, now, LabelSwap, LookCurve.InOutQuad);
        }

        /// <summary>The shown pose onto the mark: its leader's points and where its plate hangs.</summary>
        private static void ApplyPose(Mark m)
        {
            var pose = AirshipUiLabels.PoseOf(m.Shown, m.Home);
            float startR = Mathf.Max(m.DiamondR, m.RingR);
            m.LeaderA = pose.Dir * (startR + 3f);
            m.LeaderB = pose.End;
            m.LeaderC = pose.Elbow;
            m.Leader.MarkDirtyRepaint();
            bool left = pose.Side < 0;
            m.Plate.style.left = m.LeaderC.x;
            m.Plate.style.top = m.LeaderC.y;
            m.Plate.style.translate = new Translate(left ? Length.Percent(-100) : Length.Percent(0), Length.Percent(-50));
            m.Plate.style.transformOrigin = new TransformOrigin(left ? Length.Percent(100) : Length.Percent(0), Length.Percent(50));
            m.Sided?.Invoke(left);
        }

        private static Vector2 PanelSize => new Vector2(1080f * Screen.width / Mathf.Max(1, Screen.height), 1080f);

        /// <summary>A board point's panel position through the game's camera (from its viewport point, so an upscaler's
        /// smaller target still maps to the whole screen).</summary>
        private static bool ToPanel(Camera cam, Vector2 uv, out Vector2 p)
        {
            float size = AirshipMapMath.BoardSize;
            return ToPanelWorld(cam, new Vector3(uv.x * size, 0f, uv.y * size - size), out p);
        }

        /// <summary>A world point's panel position through the game's camera; false behind it.</summary>
        private static bool ToPanelWorld(Camera cam, Vector3 world, out Vector2 p)
        {
            Vector3 v = cam.WorldToViewportPoint(world);
            Rect r = cam.targetTexture != null ? new Rect(0f, 0f, 1f, 1f) : cam.rect;
            var panel = PanelSize;
            p = new Vector2((r.x + v.x * r.width) * panel.x, (1f - (r.y + v.y * r.height)) * panel.y);
            return v.z > 0f;
        }

        /// <summary>The cursor moved, scrolled, chose or un-chose: every eased value gets its new target.</summary>
        private void Retarget(float now, bool snap)
        {
            _seenVersion = Cursor.Version;
            int row = Cursor.Index, chosen = Cursor.Chosen;
            bool rowMoved = row != _shownRow, choiceChanged = chosen != _shownChosen;
            if (snap)
            {
                _soundGate.Snap(row);
            }
            else if (rowMoved && Shown && _soundGate.ShouldPlay(row, Time.frameCount, now))
            {
                CursorSoundsPlayed++;
                AirshipUiCursorSound.Play(_sfxSource);
            }
            To(ref _cursorY, row * _rowH, now, CursorMove, LookCurve.OutCubic, snap);
            To(ref _scrollY, Cursor.Top * _rowH, now, ScrollMove, LookCurve.OutCubic, snap);
            To(ref _up, Cursor.Top > 0 ? 1f : 0f, now, 0.2f, LookCurve.OutCubic, snap);
            To(ref _down, Cursor.Top + Cursor.Visible < Cursor.Count ? 1f : 0f, now, 0.2f, LookCurve.OutCubic, snap);
            To(ref _chosen, chosen >= 0 ? 1f : 0f, now, chosen >= 0 ? ChooseIn : ChooseOut, LookCurve.OutCubic, snap);

            bool has = RowClear(row);
            if (row != _shownRow || snap)
            {
                if (has)
                {
                    // on the board, so a moving camera carries the reticle with its place
                    Vector2 uv = Rows[row].Uv;
                    if (_retAlpha.Target < 0.5f || snap) { _retU.Snap(uv.x); _retV.Snap(uv.y); _retTravel.Snap(1f); }
                    else
                    {
                        _retU.To(uv.x, now, ReticleMove, LookCurve.OutCubic);
                        _retV.To(uv.y, now, ReticleMove, LookCurve.OutCubic);
                        _retTravel.Snap(0f);
                        _retTravel.To(1f, now, ReticleMove, LookCurve.InOutQuad);
                    }
                }
                To(ref _retAlpha, has ? 1f : 0f, now, 0.2f, LookCurve.OutCubic, snap);

                if ((uint)row < (uint)Rows.Length && Rows[row].HasUv)
                {
                    float b = AirshipUiModel.Bearing(Rows[row].Uv);
                    _bearingTarget = snap ? b : _bearingTarget + Mathf.DeltaAngle(_bearingTarget, b);
                    To(ref _bearing, _bearingTarget, now, NeedleMove, LookCurve.OutBack, snap);
                }
                if (row != _shownRow) SetReadout(row);
                _shownRow = row;
                // the new name comes in from a dim, never from nothing: from 0 every step blanked the readout for a
                // frame, and stepping fast through the list made it blink
                if (!snap)
                {
                    _readFade.Snap(Mathf.Min(_readFade.Value(now), ReadoutFloor));
                    _readFade.To(1f, now, ReadoutIn, LookCurve.OutCubic);
                }
            }
            foreach (var m in _marks)
            {
                bool hot = m.ContainsRow(row), picked = chosen >= 0 && m.ContainsRow(chosen);
                int wantDisplay = hot ? row : (picked ? chosen : m.PrimaryRow);
                if (wantDisplay >= 0 && wantDisplay != m.DisplayRow && wantDisplay < Rows.Length)
                {
                    m.DisplayRow = wantDisplay;
                    m.Name.text = Rows[wantDisplay].Name;
                    _labelsPending = true;
                }
                To(ref m.Deco, hot ? 1f : 0f, now, hot ? HoverIn : HoverOut, LookCurve.OutCubic, snap);
                To(ref m.Sel, picked ? 1f : 0f, now, picked ? ChooseIn : ChooseOut, picked ? LookCurve.OutBack : LookCurve.OutCubic, snap);
            }
            if (rowMoved || choiceChanged) _labelsPending = true;
            _shownChosen = chosen;
            _dirty = true;
            RetargetExtras(now, snap, chosen, choiceChanged || snap);
            AimView(row, chosen, rowMoved || snap, choiceChanged || snap);
        }

        private static void To(ref LookTween tw, float value, float now, float duration, LookCurve curve, bool snap)
        {
            if (snap) tw.Snap(value);
            else tw.To(value, now, duration, curve);
        }

        private bool Moving(float now)
        {
            if (!_cursorY.Settled(now) || !_scrollY.Settled(now) || !_retU.Settled(now) || !_retV.Settled(now)
                || !_retTravel.Settled(now) || !_retAlpha.Settled(now) || !_bearing.Settled(now) || !_readFade.Settled(now)
                || !_chosen.Settled(now) || !_up.Settled(now) || !_down.Settled(now) || !_shown.Settled(now)) return true;
            foreach (var m in _marks)
                if (!m.Deco.Settled(now) || !m.Sel.Settled(now) || !m.Vis.Settled(now)
                    || !m.LabelVis.Settled(now) || m.LabelPendingShow || m.Swapping) return true;
            return MovingExtras(now);
        }

        private void SetReadout(int row)
        {
            if ((uint)row >= (uint)Rows.Length) return;
            var r = Rows[row];
            if (_readName != null) _readName.text = r.Name;
            if (_readSub != null) _readSub.text = Sub(r);
            if (_readAlt != null) _readAlt.text = r.AlBhed;
            _readNameFit = true;
            FitReadName();
        }

        /// <summary>The readout's place name scaled down, never up, to the width its take gives it ("Besaid -
        /// Ancient Road #2" ran off the panel). Measured at the name's own size, so the answer never depends on the
        /// scale it shows at; a scale moves no layout. Once per new name: until the label has its take's style
        /// (the frame it is made in) it waits a frame.</summary>
        private void FitReadName()
        {
            var l = _readName;
            if (l == null || _readNameRoom <= 0f || _readNameSize <= 0f) { _readNameFit = false; return; }
            if (l.panel == null || Mathf.Abs(l.resolvedStyle.fontSize - _readNameSize) > 0.01f) return;
            float w = string.IsNullOrEmpty(l.text) ? 0f
                : l.MeasureTextSize(l.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
            if (!float.IsFinite(w)) return;
            float s = w > _readNameRoom ? Mathf.Max(0.5f, _readNameRoom / w) : 1f;
            l.style.scale = new Scale(new Vector3(s, s, 1f));
            ReadNameScale = s;
            _readNameFit = false;
        }

        /// <summary>The readout name's scale and the width it was fitted to (self-test).</summary>
        internal float ReadNameScale { get; private set; } = 1f;
        internal float ReadNameRoom => _readNameRoom;
        internal float ReadNameWidth => _readName == null || string.IsNullOrEmpty(_readName.text) ? 0f
            : _readName.MeasureTextSize(_readName.text, 0f, VisualElement.MeasureMode.Undefined, 0f,
                VisualElement.MeasureMode.Undefined).x * ReadNameScale;

        private string Sub(AirshipUiRow r)
        {
            string grid = r.HasUv ? UiArt.Grid(r.Uv) : "";
            string region = r.Region.ToUpperInvariant();
            return region.Length > 0 ? region + "  ·  " + grid : grid;
        }

        /// <summary>Every eased value onto its element: transforms, opacities and colours only, no layout.</summary>
        private void Pose(float now)
        {
            _dirty = false;
            Poses++;
            float shown = Mathf.Clamp01(_shown.Value(now));
            _root.style.opacity = shown;
            if (shown <= 0f && _shown.Settled(now)) { _root.style.display = DisplayStyle.None; _putAway = true; }
            float cursor = _cursorY.Value(now), scroll = _scrollY.Value(now), chosen = Mathf.Clamp01(_chosen.Value(now));
            if (_rowsBox != null) _rowsBox.style.translate = new Translate(0f, -scroll);
            if (_cursorBar != null) _cursorBar.style.translate = new Translate(0f, cursor);
            if (_cursorPointer != null)
            {
                float y = _listRect.y + cursor - scroll + _rowH * 0.5f;
                bool inView = y > _listRect.yMin - 2f && y < _listRect.yMax + 2f;
                _cursorPointer.style.translate = new Translate(_pointerX, y);
                _cursorPointer.style.opacity = inView ? 1f : 0f;
            }
            if (_upArrow != null) _upArrow.style.opacity = _up.Value(now);
            if (_downArrow != null) _downArrow.style.opacity = _down.Value(now);
            for (int i = 0; i < _rowNames.Length; i++)
            {
                float lit = 1f - Mathf.Clamp01(Mathf.Abs(i * _rowH - cursor) / _rowH);
                Color c = Color.Lerp(_rowDim, _rowLit, lit);
                if (i == Cursor.Chosen) c = Color.Lerp(c, _rowChosen, chosen);
                _rowNames[i].style.color = c;
                var mark = _rowMarks[i];
                if (_rowShift > 0f)
                {
                    // the name slides in under the cursor; a mark after it slides with it
                    var shift = new Translate(_rowShift * lit, 0f);
                    _rowNames[i].style.translate = shift;
                    if (mark != null) mark.style.translate = shift;
                }
                if (mark != null) mark.style.opacity = 0.55f + 0.45f * lit;
            }

            if (_needle != null)
            {
                float b = _bearing.Value(now);
                _needle.style.rotate = new Rotate(new Angle(b, AngleUnit.Degree));
                if (_heading != null)
                {
                    int deg = ((int)Mathf.Round(b) % 360 + 360) % 360;
                    if (!ReferenceEquals(_heading.text, Degrees[deg])) _heading.text = Degrees[deg];
                }
            }

            float fade = _readFade.Value(now);
            if (_readBody != null)
            {
                _readBody.style.opacity = fade;
                _readBody.style.translate = new Translate(0f, (1f - fade) * 8f);
            }
            if (_readHeadIdle != null) _readHeadIdle.style.opacity = 1f - chosen;
            if (_readHeadChosen != null) _readHeadChosen.style.opacity = chosen;
            if (_readLamp != null) _readLamp.style.opacity = chosen;

            if (_reticle != null)
            {
                float travel = _retTravel.Value(now);
                float bump = Mathf.Sin(Mathf.Clamp01(travel) * Mathf.PI);
                // closed on a place, a little wider on a plain destination point; open while it travels
                bool marked = Cursor.Index >= 0 && Cursor.Index < Rows.Length && Rows[Cursor.Index].Mark >= 0;
                float s = (marked ? _retClosed : _retClosed - 2f) + _retOpen * bump - 2.5f * chosen;
                // projected as posed: the reticle rides its place while the game's camera moves
                Vector2 at = default;
                bool seen = _cam != null && ToPanel(_cam, new Vector2(_retU.Value(now), _retV.Value(now)), out at);
                if (seen) _reticle.style.translate = new Translate(at.x, at.y);
                _retAt = at;
                _retSeen = seen;
                _reticle.style.opacity = seen ? _retAlpha.Value(now) : 0f;
                Corner(0, -s, -s);
                Corner(1, s, -s);
                Corner(2, s, s);
                Corner(3, -s, s);
            }

            foreach (var m in _marks)
            {
                m.Root.style.opacity = Mathf.Clamp01(m.Vis.Value(now));
                if (m.LabelWanted && m.LabelPendingShow)
                {
                    if (m.LabelVis.Target < 0.5f && m.LabelVis.Value(now) <= 0.02f)
                    {
                        m.LabelVis.Snap(0f);
                        if (m.Shown != m.Want || m.Swapping)
                        {
                            m.Shown = m.Want;
                            m.Swapping = false;
                            ApplyPose(m);
                        }
                    }
                    if ((m.LabelVis.Target >= 0.5f || m.LabelVis.Value(now) <= 0.02f)
                        && m.Shown != AirshipUiLabels.None
                        && !BlockedByOutgoingLabel(m, m.Shown, now))
                    {
                        m.LabelPendingShow = false;
                        float dur = m.LabelPriority == 0 ? HoverIn : LabelFadeIn;
                        To(ref m.LabelVis, 1f, now, dur, LookCurve.OutCubic, snap: false);
                    }
                }
                float label = Mathf.Clamp01(m.LabelVis.Value(now)) * SwapStep(m, now, checkBlocking: true);
                m.Plate.style.opacity = label;
                float deco = Mathf.Clamp01(m.Deco.Value(now)), selRaw = m.Sel.Value(now), sel = Mathf.Clamp01(selRaw);
                if (m.Lit != null) m.Lit.style.opacity = deco * (1f - sel);
                if (m.Chosen != null) m.Chosen.style.opacity = sel;
                if (m.Glow != null) m.Glow.style.opacity = Mathf.Max(deco * 0.8f, sel);
                if (m.OuterRingHot != null) m.OuterRingHot.style.opacity = Mathf.Max(deco, sel);
                m.Fill.style.opacity = m.IsDiscoverable ? Mathf.Max(sel, 0.35f * deco) : Mathf.Max(sel, 0.55f * deco);
                float grow = 1f + 0.18f * deco + 0.12f * (selRaw - sel) * 4f + 0.08f * sel;
                m.Fill.style.scale = new Scale(new Vector2(grow, grow));
                m.Leader.style.opacity = label * (m.LeaderIdle + (1f - m.LeaderIdle) * Mathf.Max(deco, sel));
                m.Name.style.color = Color.Lerp(Color.Lerp(m.Text, m.TextLit, deco), m.TextChosen, sel);
                float lift = 1f + 0.04f * deco + 0.03f * (selRaw - sel) * 6f;
                m.Plate.style.scale = new Scale(new Vector2(lift, lift));
            }
            PoseExtras(now, chosen);
        }

        private static Rect PlateAtPose(Mark m, int pose)
        {
            Vector2 size = m.Plate.layout.size;
            if (!(size.x > 0f) || !(size.y > 0f)) size = m.TestPlateSize;
            return AirshipUiLabels.PoseOf(pose, m.Home).Plate(m.At, size);
        }

        /// <summary>True while an outgoing or mid-swap-vacating label still visibly (&gt; 0.02 opacity) overlaps
        /// <paramref name="incoming"/>'s plate at <paramref name="pose"/>, so two visible labels never overlap
        /// even mid-fade or mid-swap.</summary>
        private bool BlockedByOutgoingLabel(Mark incoming, int pose, float now)
        {
            if (pose == AirshipUiLabels.None) return false;
            Rect a = PlateAtPose(incoming, pose);
            if (!(a.width > 0f)) return false;
            a = new Rect(a.x - 2f, a.y - 2f, a.width + 4f, a.height + 4f);
            for (int i = 0; i < _marks.Length; i++)
            {
                var o = _marks[i];
                if (ReferenceEquals(o, incoming) || o.Shown == AirshipUiLabels.None) continue;
                bool vacating = !o.LabelWanted
                    || (o.Swapping && o.Shown != o.Want)
                    || (o.LabelPendingShow && o.LabelVis.Target < 0.5f);
                if (!vacating) continue;
                float oVis = Mathf.Clamp01(o.LabelVis.Value(now)) * (o.Swapping ? Mathf.Abs(1f - 2f * o.Swap.Value(now)) : 1f);
                if (oVis <= 0.02f) continue;
                if (PlateAtPose(o, o.Shown).Overlaps(a)) return true;
            }
            return false;
        }

        /// <summary>A label's swap this frame: its opacity (it fades out, moves at the middle and fades in where it now
        /// hangs); a label not yet placed (its plate's size waits for layout) is not drawn.</summary>
        private float SwapStep(Mark m, float now, bool checkBlocking)
        {
            float label = m.Shown == AirshipUiLabels.None ? 0f : 1f;
            if (!m.Swapping) return label;
            float t = m.Swap.Value(now);
            if (t >= 0.5f && m.Shown != m.Want)
            {
                if (checkBlocking && BlockedByOutgoingLabel(m, m.Want, now))
                {
                    m.Swap.Snap(0.5f);
                    m.Swap.To(1f, now, LabelSwap * 0.5f, LookCurve.InOutQuad);
                    return 0f;
                }
                m.Shown = m.Want;
                ApplyPose(m);
            }
            label = Mathf.Abs(1f - 2f * t);
            if (m.Swap.Settled(now))
            {
                if (m.Shown != m.Want) StartSwap(m, now); // it moved on again while fading in
                else { m.Swapping = false; label = 1f; }
            }
            return label;
        }

        private void Corner(int i, float x, float y)
        {
            var c = _corners[i];
            if (c != null) c.style.translate = new Translate(x, y);
        }

        private static string[] MakeDegrees()
        {
            var s = new string[360];
            for (int i = 0; i < 360; i++) s[i] = i.ToString("000", System.Globalization.CultureInfo.InvariantCulture) + "°";
            return s;
        }

        // ================================================================== shared builders

        /// <summary>The list: a clipped viewport of <paramref name="visible"/> rows of <paramref name="rowH"/>, the rows
        /// box that scrolls inside it, and the cursor bar that slides over the rows. <paramref name="row"/> builds one
        /// row's content and returns its name label and its map mark (or null).</summary>
        private void BuildList(VisualElement parent, Rect inParent, Vector2 panelOrigin, float rowH, int visible,
            VisualElement cursorBar, Func<int, VisualElement, (Label name, VisualElement? mark)> row)
        {
            _rowH = rowH;
            _visible = visible;
            _viewport = UiArt.Box("list");
            UiArt.At(_viewport, inParent.x, inParent.y, inParent.width, rowH * visible);
            _viewport.style.overflow = Overflow.Hidden;
            parent.Add(_viewport);
            _listRect = new Rect(panelOrigin.x + inParent.x, panelOrigin.y + inParent.y, inParent.width, rowH * visible);

            _rowsBox = UiArt.Box("rows");
            UiArt.At(_rowsBox, 0f, 0f, inParent.width, rowH * Rows.Length);
            _viewport.Add(_rowsBox);
            _cursorBar = cursorBar;
            _rowsBox.Add(cursorBar);

            _rowNames = new Label[Rows.Length];
            _rowMarks = new VisualElement?[Rows.Length];
            for (int i = 0; i < Rows.Length; i++)
            {
                var r = UiArt.Box();
                UiArt.At(r, 0f, i * rowH, inParent.width, rowH);
                _rowsBox.Add(r);
                var (name, mark) = row(i, r);
                _rowNames[i] = name;
                _rowMarks[i] = mark;
            }
        }

        /// <summary>A chevron pointing up or down (the list's more-rows hints).</summary>
        private static UiPaint Chevron(bool up, Color c, float w = 14f, float h = 7f, float width = 1.6f)
        {
            var e = new UiPaint((p, r) =>
            {
                p.strokeColor = c;
                p.lineWidth = width;
                p.lineJoin = LineJoin.Miter;
                p.lineCap = LineCap.Round;
                p.BeginPath();
                float cx = r.width * 0.5f, y0 = r.height * 0.5f + (up ? h * 0.5f : -h * 0.5f), y1 = r.height * 0.5f + (up ? -h * 0.5f : h * 0.5f);
                p.MoveTo(new Vector2(cx - w * 0.5f, y0));
                p.LineTo(new Vector2(cx, y1));
                p.LineTo(new Vector2(cx + w * 0.5f, y0));
                p.Stroke();
            });
            e.style.width = w + 6f;
            e.style.height = h + 6f;
            return e;
        }

        /// <summary>A diamond <paramref name="r"/> from its centre to each point, centred on its element's middle.</summary>
        private static UiPaint DiamondShape(float r, Color fill, Color edge, float edgeWidth)
        {
            var e = new UiPaint((p, rect) =>
            {
                Vector2 c = rect.center;
                p.BeginPath();
                p.MoveTo(c + new Vector2(0f, -r));
                p.LineTo(c + new Vector2(r, 0f));
                p.LineTo(c + new Vector2(0f, r));
                p.LineTo(c + new Vector2(-r, 0f));
                p.ClosePath();
                if (fill.a > 0f) { p.fillColor = fill; p.Fill(); }
                if (edgeWidth > 0f && edge.a > 0f) { p.strokeColor = edge; p.lineWidth = edgeWidth; p.lineJoin = LineJoin.Miter; p.Stroke(); }
            });
            float s = 2f * r + edgeWidth + 4f;
            UiArt.At(e, -s * 0.5f, -s * 0.5f, s, s);
            e.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50));
            return e;
        }

        /// <summary>The mark's leader: a line from its <see cref="Mark.LeaderA"/> through <see cref="Mark.LeaderB"/> to
        /// <see cref="Mark.LeaderC"/> (an elbow: the leader and its short run to the plate), read as it is drawn so a
        /// new pose only repaints it, with a darker line under it so it reads on land and sea alike. It draws in a fixed
        /// box <see cref="LeaderBox"/> each way from the place.</summary>
        private static UiPaint Elbow(Mark m, float width, Color colour, Color under, float underWidth)
        {
            var o = new Vector2(-LeaderBox, -LeaderBox);
            var e = new UiPaint((p, r) =>
            {
                p.lineJoin = LineJoin.Round;
                p.lineCap = LineCap.Round;
                if (under.a > 0f)
                {
                    p.strokeColor = under;
                    p.lineWidth = underWidth;
                    p.BeginPath(); p.MoveTo(m.LeaderA - o); p.LineTo(m.LeaderB - o); p.LineTo(m.LeaderC - o); p.Stroke();
                }
                p.strokeColor = colour;
                p.lineWidth = width;
                p.BeginPath(); p.MoveTo(m.LeaderA - o); p.LineTo(m.LeaderB - o); p.LineTo(m.LeaderC - o); p.Stroke();
            });
            UiArt.At(e, -LeaderBox, -LeaderBox, 2f * LeaderBox, 2f * LeaderBox);
            e.pickingMode = PickingMode.Ignore;
            return e;
        }

        /// <summary>The reticle: four corner brackets the pose moves apart and together, each an L drawn with a darker
        /// line under it so it reads on land, sea and cloud.</summary>
        private void BuildReticle(Color colour, float arm, float width, Color under)
        {
            _reticle = UiArt.Box("reticle");
            UiArt.At(_reticle, 0f, 0f, 0f, 0f);
            const float pad = 4f;
            for (int i = 0; i < 4; i++)
            {
                var holder = UiArt.Box();
                UiArt.At(holder, 0f, 0f, 0f, 0f);
                // the top-left L with its corner at (pad, pad), turned a quarter per corner about that point
                var l = new UiPaint((p, r) =>
                {
                    p.lineJoin = LineJoin.Miter;
                    p.lineCap = LineCap.Butt;
                    if (under.a > 0f)
                    {
                        p.strokeColor = under;
                        p.lineWidth = width + 2f;
                        p.BeginPath(); p.MoveTo(new Vector2(pad + arm, pad)); p.LineTo(new Vector2(pad, pad)); p.LineTo(new Vector2(pad, pad + arm)); p.Stroke();
                    }
                    p.strokeColor = colour;
                    p.lineWidth = width;
                    p.BeginPath(); p.MoveTo(new Vector2(pad + arm, pad)); p.LineTo(new Vector2(pad, pad)); p.LineTo(new Vector2(pad, pad + arm)); p.Stroke();
                });
                UiArt.At(l, -pad, -pad, arm + 2f * pad, arm + 2f * pad);
                l.style.transformOrigin = new TransformOrigin(pad, pad);
                l.style.rotate = new Rotate(new Angle(90f * i, AngleUnit.Degree));
                holder.Add(l);
                _corners[i] = holder;
                _reticle.Add(holder);
            }
            _mapLayer.Add(_reticle);
        }

        /// <summary>
        /// Builds one prominent, interactive mark (halo, contrasting outer ring, diamond and name tag) for every
        /// unique-UV destination on the map. Indices 0..Places.Length-1 remain 1:1 with <see cref="Places"/>.
        /// </summary>
        private void BuildAllMarks(float discoverableR, float discoverableRingR, float regularR, float regularRingR,
            Color discoverableEdge, Color discoverableRing, Color regularFill, Color regularRing,
            Color fillChosen, Color ringHot, float leaderWidth, Color leader, Color leaderUnder, Action<Mark, bool> dress)
        {
            var list = new List<Mark>(Rows.Length);
            var rowLists = new List<List<int>>(Rows.Length);

            for (int k = 0; k < Places.Length; k++)
            {
                var m = BuildMark(Places[k], discoverableR, discoverableRingR, isDiscoverable: true,
                    discoverableEdge, UiArt.A(UiArt.Night, 0.60f), fillChosen, discoverableRing, ringHot,
                    leaderWidth, leader, leaderUnder, dress);
                list.Add(m);
                rowLists.Add(new List<int> { Places[k].Row });
            }

            for (int i = 0; i < Rows.Length; i++)
            {
                if (!Rows[i].HasUv || Rows[i].Mark >= 0) continue;
                int sharedIdx = -1;
                for (int j = 0; j < list.Count; j++)
                {
                    if ((list[j].Place.Uv - Rows[i].Uv).sqrMagnitude < 1e-6f) { sharedIdx = j; break; }
                }
                if (sharedIdx >= 0)
                {
                    rowLists[sharedIdx].Add(i);
                    continue;
                }
                var home = AirshipUiModel.DefaultPoseFor(Rows[i].Uv);
                var place = new AirshipUiPlace
                {
                    Bit = -1,
                    Row = i,
                    Name = Rows[i].Name,
                    Uv = Rows[i].Uv,
                    LeaderAngle = home.Angle,
                    LeaderLength = home.Length,
                    Side = home.Side,
                };
                var m = BuildMark(place, regularR, regularRingR, isDiscoverable: false,
                    UiArt.A(UiArt.Night, 0.80f), regularFill, fillChosen, regularRing, ringHot,
                    leaderWidth, leader, leaderUnder, dress);
                list.Add(m);
                rowLists.Add(new List<int> { i });
            }

            for (int i = 0; i < list.Count; i++)
            {
                list[i].Rows = rowLists[i].ToArray();
                list[i].PrimaryRow = list[i].Place.Row;
                list[i].DisplayRow = list[i].Place.Row;
            }
            _marks = list.ToArray();
        }

        /// <summary>One map destination mark: halo, contrasting outer ring, diamond, leader and name plate.</summary>
        private Mark BuildMark(AirshipUiPlace place, float diamondR, float ringR, bool isDiscoverable,
            Color diamondEdge, Color diamondBaseFill, Color fillChosen, Color ringColour, Color ringHot,
            float leaderWidth, Color leader, Color leaderUnder, Action<Mark, bool> dress)
        {
            var m = new Mark
            {
                Place = place,
                IsDiscoverable = isDiscoverable,
                DiamondR = diamondR,
                RingR = ringR,
                Home = new LabelPose(place.LeaderAngle, place.LeaderLength, place.Side),
            };
            m.Root = UiArt.Box(isDiscoverable ? "mark-" + place.Bit : "mark-row-" + place.Row);
            UiArt.At(m.Root, 0f, 0f, 0f, 0f);

            // the designed pose until the first placement picks one (the plate's size is known only after layout)
            float startR = Mathf.Max(diamondR, ringR);
            m.LeaderA = m.Home.Dir * (startR + 3f);
            m.LeaderB = m.Home.End;
            m.LeaderC = m.Home.Elbow;
            Vector2 elbow = m.LeaderC;
            m.Leader = Elbow(m, leaderWidth, leader, leaderUnder, leaderWidth + 2.5f);
            m.Root.Add(m.Leader);

            // Soft dark backdrop halo so the mark pops clearly over bright clouds and sunlit land alike.
            var halo = UiArt.Glow(UiArt.A(UiArt.Night, 0.55f), isDiscoverable ? 12f : 10f);
            var haloBox = UiArt.Box();
            UiArt.At(haloBox, -ringR, -ringR, 2f * ringR, 2f * ringR);
            haloBox.Add(halo);
            m.Root.Add(haloBox);

            // Contrasting outer ring (dark under-stroke + bright ring) so unselected points read clearly at a glance.
            float ringBox = 2f * ringR + 10f;
            var outerRing = new UiPaint((p, r) =>
            {
                Vector2 c = r.center;
                Ring(p, c, ringR, UiArt.A(UiArt.Night, 0.78f), isDiscoverable ? 3.4f : 3.0f);
                Ring(p, c, ringR, ringColour, isDiscoverable ? 1.7f : 1.5f);
            });
            UiArt.At(outerRing, -ringBox * 0.5f, -ringBox * 0.5f, ringBox, ringBox);
            m.Root.Add(outerRing);

            var hotRing = new UiPaint((p, r) => Ring(p, r.center, ringR, ringHot, 2.0f));
            UiArt.At(hotRing, -ringBox * 0.5f, -ringBox * 0.5f, ringBox, ringBox);
            hotRing.style.opacity = 0f;
            m.OuterRingHot = hotRing;
            m.Root.Add(hotRing);

            m.Root.Add(DiamondShape(diamondR, diamondBaseFill, diamondEdge, isDiscoverable ? 1.6f : 1.2f));
            float innerR = isDiscoverable ? Mathf.Max(2f, diamondR - 2.5f) : Mathf.Max(2f, diamondR - 1.2f);
            m.Fill = DiamondShape(innerR, fillChosen, Color.clear, 0f);
            m.Root.Add(m.Fill);

            m.Plate = UiArt.Box("plate");
            m.Plate.style.position = Position.Absolute;
            m.Plate.style.left = elbow.x;
            m.Plate.style.top = elbow.y;
            m.Plate.style.flexDirection = FlexDirection.Row;
            m.Plate.style.alignItems = Align.Center;
            bool left = place.Side < 0;
            m.Plate.style.translate = new Translate(left ? Length.Percent(-100) : Length.Percent(0), Length.Percent(-50));
            m.Plate.style.transformOrigin = new TransformOrigin(left ? Length.Percent(100) : Length.Percent(0), Length.Percent(50));
            dress(m, left);
            if (!isDiscoverable) m.LeaderIdle *= 0.85f;
            m.Plate.style.opacity = 0f;
            m.Leader.style.opacity = 0f;
            m.Root.Add(m.Plate);
            _mapLayer.Add(m.Root);
            return m;
        }

        /// <summary>A key cap: a small rounded box around a key's name (the hints).</summary>
        private static VisualElement KeyCap(string key, Color text, Color edge, Color fill, string font, float size)
        {
            var cap = UiArt.Box();
            cap.style.flexDirection = FlexDirection.Row;
            cap.style.alignItems = Align.Center;
            cap.style.justifyContent = Justify.Center;
            cap.style.minWidth = size * 1.7f;
            cap.style.height = size * 1.55f;
            cap.style.paddingLeft = size * 0.42f;
            cap.style.paddingRight = size * 0.42f;
            UiArt.Border(cap, 1f, edge);
            UiArt.Radius(cap, 4f);
            cap.style.backgroundColor = fill;
            var l = UiArt.Text(key, font, size, text, 0.6f);
            cap.Add(l);
            return cap;
        }

        /// <summary>A row of hints: key caps and what they do.</summary>
        private static VisualElement Hints(Color text, Color capText, Color capEdge, Color capFill, string font, float size,
            params string[] keysAndWords)
        {
            var row = UiArt.Box();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            for (int i = 0; i + 1 < keysAndWords.Length; i += 2)
            {
                // Lato carries the arrows (the other UI faces have no ↑ ↓)
                var cap = KeyCap(keysAndWords[i], capText, capEdge, capFill, UiArt.LatoBold, size * 0.8f);
                if (i > 0) cap.style.marginLeft = size * 1.2f;
                cap.style.flexShrink = 0f;
                row.Add(cap);
                var w = UiArt.Text(keysAndWords[i + 1], font, size, text);
                w.style.marginLeft = size * 0.45f;
                w.style.flexShrink = 0f;
                row.Add(w);
            }
            return row;
        }

        /// <summary>The self-test's pointer: an arrow, white with a dark edge (the system cursor is not in a capture).</summary>
        private static void PaintPointer(Painter2D p, Rect r)
        {
            p.BeginPath();
            p.MoveTo(new Vector2(1f, 1f));
            p.LineTo(new Vector2(1f, 21f));
            p.LineTo(new Vector2(6.5f, 16f));
            p.LineTo(new Vector2(10.5f, 25f));
            p.LineTo(new Vector2(14f, 23.5f));
            p.LineTo(new Vector2(10f, 14.5f));
            p.LineTo(new Vector2(17f, 14.5f));
            p.ClosePath();
            p.fillColor = Color.white;
            p.Fill();
            p.strokeColor = new Color(0.05f, 0.06f, 0.1f, 1f);
            p.lineWidth = 1.4f;
            p.lineJoin = LineJoin.Round;
            p.Stroke();
        }

        /// <summary>A compass dial: ticks every 10° (long ones every 30°), north marked in <paramref name="north"/>.</summary>
        private static void PaintTicks(Painter2D p, Vector2 c, float outer, float shortLen, float longLen, Color tick, Color longTick,
            Color north, float width)
        {
            p.lineCap = LineCap.Butt;
            for (int d = 0; d < 360; d += 10)
            {
                bool isLong = d % 30 == 0;
                float rad = d * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad));
                float len = isLong ? longLen : shortLen;
                p.strokeColor = d == 0 ? north : isLong ? longTick : tick;
                p.lineWidth = d == 0 ? width + 1f : width;
                p.BeginPath();
                p.MoveTo(c + dir * outer);
                p.LineTo(c + dir * (outer - len));
                p.Stroke();
            }
        }

        private static void Ring(Painter2D p, Vector2 c, float r, Color colour, float width)
        {
            p.strokeColor = colour;
            p.lineWidth = width;
            p.BeginPath();
            p.Arc(c, r, 0f, 360f);
            p.Stroke();
        }

        private static void Disc(Painter2D p, Vector2 c, float r, Color colour)
        {
            p.fillColor = colour;
            p.BeginPath();
            p.Arc(c, r, 0f, 360f);
            p.Fill();
        }

        /// <summary>The compass letters N, E, S, W around <paramref name="c"/> at radius <paramref name="r"/>.</summary>
        private static void Cardinals(VisualElement parent, Vector2 c, float r, string font, float size, Color colour, Color north)
        {
            string[] letters = { "N", "E", "S", "W" };
            for (int i = 0; i < 4; i++)
            {
                float rad = i * 90f * Mathf.Deg2Rad;
                var at = c + new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad)) * r;
                var l = UiArt.Text(letters[i], font, size, i == 0 ? north : colour);
                l.style.position = Position.Absolute;
                l.style.left = at.x;
                l.style.top = at.y;
                l.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                parent.Add(l);
            }
        }
    }
}
