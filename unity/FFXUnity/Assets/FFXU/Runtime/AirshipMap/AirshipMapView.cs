// FFXU (lane B463a, airship-world-map): the greybox host view for the 3D world-map destination screen.
// Screen-space labels over the AirshipMapScene stage; pad/keys/mouse navigation; the active place is
// the row the game's own list cursor would be on (the game lock-step itself lands in step 3 — this
// step keeps its own active index and reports it). Opened by --airship-map-preview or the self-test;
// replaces the game's List screen on map 382 in step 3.
// Lane B463b (airship-map-design): it is the core's IAirshipMapScreen, the screen the board host runs unless
// AirshipMapScreens.Factory gives another.
#nullable enable
using System;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.AirshipMap
{
    [DefaultExecutionOrder(1120)]
    internal sealed class AirshipMapView : MonoBehaviour, IAirshipMapScreen
    {
        internal static AirshipMapView? Instance { get; private set; }

        private readonly AirshipMapScene _scene = new AirshipMapScene();
        private AirshipMapWorld? _world;
        private AirshipMapLook _look = AirshipMapLook.Greybox();
        private AirshipLabelRuntime[] _labels = new AirshipLabelRuntime[0];
        private Label[] _elements = new Label[0];
        private Vector2[] _screenPts = new Vector2[0];
        private bool[] _selectable = new bool[0];
        private bool[] _crowded = new bool[0];
        private Rect[] _rects = new Rect[0];
        private int[] _priorities = new int[0];
        private float[] _yOffsets = new float[0];

        private VisualElement? _layer;
        /// <summary>The stage picture: full size, behind the labels. Its own element so that while its texture is lost
        /// (<see cref="LivePicture"/> hides it) the labels stay and the layer's opaque sky shows.</summary>
        private VisualElement? _stage;
        private Label? _title;
        private bool _built;
        private bool _opaque;
        private Action<Texture?>? _putStage;
        private Func<Texture?>? _redrawStage;

        /// <summary>Camera distance limits (zoom keys, pad triggers, scroll); the overview may need the far end.</summary>
        internal const float MinDistance = 25f, MaxDistance = 400f;
        /// <summary>The overview's room around every label: its height and lift above its pin are measured, this much
        /// is kept clear of every edge, and this much below a pin for a label pushed down by a higher one.</summary>
        internal const float OverviewEdgePx = 24f, OverviewBelowPx = 80f;
        private bool _open;
        private int _active = -1;
        private int _hover = -1;
        /// <summary>Last frame's pointer (screen px, y down); null until the first frame open, so the pointer's
        /// resting place counts as a move once and hovers what is under it.</summary>
        private Vector2? _lastPointer;
        private int _selected = -1;
        private int _framesOpen;

        /// <summary>True while the screen is open.</summary>
        public bool IsOpen => _open;
        internal int ActiveIndex => _active;
        internal int SelectedIndex => _selected;
        /// <summary>The world shown: its places are what <see cref="PlaceConfirmed"/>'s index names.</summary>
        public AirshipMapWorld? World => _world;
        internal AirshipLabelRuntime[] Labels => _labels;
        internal int FramesOpen => _framesOpen;

        /// <summary>Raised when the player confirms a place (index into <see cref="AirshipMapWorld.Places"/>).</summary>
        public event Action<int>? PlaceConfirmed;

        /// <summary>
        /// Esc / pad East / mouse back while open. Null: the view closes itself (previews, the self-test). The board
        /// host sets it so backing out goes through the game's own Cancel (NavMapBoardFlow), never a bare close.
        /// </summary>
        public Action? CancelRequested { get; set; }

        private void Back()
        {
            if (CancelRequested != null) CancelRequested();
            else Close();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("airship-map-preview") || GameSettings.Flag("selftest-airship-map"))
                new GameObject("Airship map view").AddComponent<AirshipMapView>();
        }

        private void Awake()
        {
            Instance = this;
            // made once: the each-frame LivePicture call takes these, never a delegate made per frame
            _putStage = PutStage;
            _redrawStage = RedrawStage;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_stage != null) LivePicture.Unbind(_stage);
            _scene.Dispose();
        }

        private void PutStage(Texture? texture)
        {
            if (_stage == null) return;
            _stage.style.backgroundImage = texture is RenderTexture rt
                ? new StyleBackground(Background.FromRenderTexture(rt)) : new StyleBackground(StyleKeyword.None);
        }

        private Texture? RedrawStage() => _open ? _scene.EnsureTarget(Screen.width, Screen.height) : null;

        /// <summary>The stage texture is made, live and on the picture (the self-test's opaque-stage check).</summary>
        internal bool StageShown => _open && _stage != null && _scene.Target != null && LivePicture.Live(_scene.Target)
            && _stage.resolvedStyle.visibility == Visibility.Visible && _opaque;

        internal RenderTexture? StageTarget => _scene.Target;

        /// <summary>The screen's UI layer (the self-test reads its place among the root's children).</summary>
        internal VisualElement? Layer => _layer;

        internal float CameraDistance => _scene.Distance;

        /// <summary>The eased camera has reached its targets (centre and distance within <paramref name="eps"/>).</summary>
        internal bool CameraSettled(float eps = 0.25f) => _scene.Settled(eps);

        /// <summary>Opens with an explicit world and look (tests and previews).</summary>
        internal bool Open(AirshipMapWorld world, AirshipMapLook? look)
        {
            _world = world;
            _look = look ?? AirshipMapLook.Greybox();
            if (!_built && !Build()) return false;
            try
            {
                _scene.EnsureBuilt(world, _look);
                BuildLabels(world);
            }
            catch (Exception e)
            {
                Debug.LogError("ffx airship-map: the stage could not be built, the game's list stays: " + e);
                _scene.Dispose();
                return false;
            }
            _scene.SetActive(true);
            _open = true;
            _framesOpen = 0;
            _selected = -1;
            _hover = -1;
            _lastPointer = null;
            _active = FirstFound();
            SyncStates();
            ShowOverview(snap: true);
            if (_layer != null) _layer.style.display = DisplayStyle.Flex;
            ShowStage();
            Debug.Log("ffx airship-map: open look=" + _look.Id + " fromGame=" + world.FromGame
                + " places=" + world.Places.Length + " active=" + _active + " stage="
                + (_scene.Target != null ? _scene.Target.width + "x" + _scene.Target.height + " msaa=" + _scene.Target.antiAliasing
                    + " " + _scene.Target.graphicsFormat : "back-buffer (no texture)"));
            return true;
        }

        /// <summary>
        /// The stage into its texture and onto the opaque backdrop, each frame (a size change makes it anew; the same
        /// live texture costs nothing). Without a texture the camera draws to the back buffer as before and the layer
        /// stays see-through, so the map is never hidden behind its own backdrop.
        /// </summary>
        private void ShowStage()
        {
            if (_stage == null || _layer == null) return;
            PlaceOverGameUi(_layer);
            RenderTexture? rt = _scene.EnsureTarget(Screen.width, Screen.height);
            LivePicture.Show(_stage, rt, _putStage, _redrawStage);
            bool opaque = rt != null;
            if (opaque == _opaque) return;
            _opaque = opaque;
            _layer.style.backgroundColor = new StyleColor(opaque ? _look.Sky : Color.clear);
        }

        /// <summary>
        /// Keeps <paramref name="e"/> over the game's UI tier and under FFXU's front tier: right behind the first front
        /// layer after the game's safe area (where its list screen and help line are), or last when there is none. A
        /// layer added to the root later lands behind the Esc menu's tier (<see cref="UiOrder.Settle"/>), over this one,
        /// so this runs every frame the screen is open; it moves nothing (and costs one pass over the root's children)
        /// when the order is already right. True when it moved.
        /// </summary>
        internal static bool PlaceOverGameUi(VisualElement e)
        {
            var root = e?.parent;
            if (root == null) return false;
            int safe = -1;
            for (int i = 0; i < root.childCount; i++)
                if (root[i].name == SafeArea.Name) { safe = i; break; }
            VisualElement? front = null;
            for (int i = safe + 1; i < root.childCount; i++)
            {
                var c = root[i];
                if (c != e && UiOrder.IsFront(c)) { front = c; break; }
            }
            int at = root.IndexOf(e);
            if (front == null)
            {
                if (at == root.childCount - 1) return false;
                e!.BringToFront(); // order: only when not already last; UiOrder has no "over the safe area" move
                return true;
            }
            if (at == root.IndexOf(front) - 1) return false;
            e!.PlaceBehind(front); // order: only when not already right behind the first front layer over the safe area
            return true;
        }

        /// <summary>Opens over the running game with live data. False when the stage could not be built.</summary>
        public bool OpenLive() => Open(AirshipMapData.BuildWorldLive(), null);

        /// <summary>Closes the screen: the stage is let go and its layer hidden.</summary>
        public void Close()
        {
            _open = false;
            if (_stage != null)
            {
                LivePicture.Unbind(_stage);
                PutStage(null);
            }
            _scene.ReleaseTarget();
            _scene.SetActive(false);
            if (_layer != null)
            {
                _layer.style.display = DisplayStyle.None;
                _layer.style.backgroundColor = new StyleColor(Color.clear);
            }
            _opaque = false;
        }

        private int FirstFound()
        {
            if (_world == null) return -1;
            for (int i = 0; i < _world.Places.Length; i++)
                if (_world.Places[i].Found) return i;
            return _world.Places.Length > 0 ? 0 : -1;
        }

        private bool Build()
        {
            var doc = Ui.Instance?.GetComponent<UIDocument>();
            if (doc == null) return false;
            _layer = new VisualElement { name = "airship-map" };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
            _layer.pickingMode = PickingMode.Ignore;
            _layer.style.display = DisplayStyle.None;
            _stage = new VisualElement { name = "airship-map-stage" };
            _stage.style.position = Position.Absolute;
            _stage.style.left = 0; _stage.style.top = 0; _stage.style.right = 0; _stage.style.bottom = 0;
            // The screen is opaque over the game's own list window, which takes UI Toolkit clicks: the stage takes the
            // pointer so a click on the map never also picks the hidden row under it (the view reads the mouse itself).
            _stage.pickingMode = PickingMode.Position;
            // The texture is screen-size and the panel may be scaled: stretch it over the whole layer, never crop it.
            _stage.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            _layer.Add(_stage);
            _title = new Label("Airship destinations");
            _title.style.position = Position.Absolute;
            _title.style.left = 16; _title.style.top = 12;
            _title.style.fontSize = 20;
            _title.style.color = new StyleColor(new Color(0.95f, 0.95f, 0.95f, 1f));
            _layer.Add(_title);
            UiOrder.AddUnderFront(doc.rootVisualElement, _layer);
            _built = true;
            return true;
        }

        private void BuildLabels(AirshipMapWorld world)
        {
            for (int i = 0; i < _elements.Length; i++) _elements[i]?.RemoveFromHierarchy();
            int n = world.Places.Length;
            _labels = new AirshipLabelRuntime[n];
            _elements = new Label[n];
            _screenPts = new Vector2[n];
            _selectable = new bool[n];
            _crowded = new bool[n];
            _rects = new Rect[n];
            _priorities = new int[n];
            _yOffsets = new float[n];
            for (int i = 0; i < n; i++)
            {
                _labels[i] = new AirshipLabelRuntime();
                _selectable[i] = world.Places[i].Found;
                var el = MakePlaceLabel(world.Places[i].Name);
                _layer?.Add(el);
                _elements[i] = el;
            }
        }

        /// <summary>
        /// One place's label element, placed absolutely by <see cref="LayoutLabels"/>. Its margins are zero inline: the
        /// default theme gives Label a margin, and an absolute element's box starts after it (step J: every label drew
        /// 3.4 px from its layout rect at 1280x720 and at 1680x720, the theme's margin in panel units).
        /// </summary>
        internal static Label MakePlaceLabel(string name)
        {
            var el = new Label(name);
            el.style.position = Position.Absolute;
            el.style.whiteSpace = WhiteSpace.NoWrap;
            el.style.marginLeft = 0; el.style.marginRight = 0; el.style.marginTop = 0; el.style.marginBottom = 0;
            el.style.paddingLeft = 6; el.style.paddingRight = 6;
            el.style.paddingTop = 2; el.style.paddingBottom = 2;
            el.pickingMode = PickingMode.Ignore;
            return el;
        }

        /// <summary>Sets the active place (the row the game's cursor tracks); eases the camera to it.</summary>
        internal void SetActive(int index, bool snap = false)
        {
            if (_world == null || (uint)index >= (uint)_world.Places.Length) return;
            if (!_world.Places[index].Found) return;
            _active = index;
            SyncStates();
            FocusActive(snap);
        }

        public bool SelectPlace(int index)
        {
            if (!IsOpen || _world == null || (uint)index >= (uint)_world.Places.Length || !_world.Places[index].Found) return false;
            SetActive(index, snap: true);
            return true;
        }

        internal void SetHoverForTest(int index) { _hover = index; SyncStates(); }

        /// <summary>Confirms the active place (marks it Selected and reports it).</summary>
        internal bool Confirm()
        {
            if (_world == null || (uint)_active >= (uint)_world.Places.Length) return false;
            if (!_world.Places[_active].Found) return false;
            _selected = _active;
            SyncStates();
            PlaceConfirmed?.Invoke(_active);
            return true;
        }

        private void SyncStates()
        {
            if (_world == null) return;
            for (int i = 0; i < _labels.Length; i++)
            {
                _labels[i].State = i == _selected ? AirshipLabelState.Selected
                    : i == _active ? AirshipLabelState.Active
                    : i == _hover ? AirshipLabelState.Hover
                    : AirshipLabelState.Idle;
                _look.Pins?.SetState(i, _labels[i].State, _world.Places[i].Found);
            }
            if ((uint)_active < (uint)_world.Places.Length)
                _look.Routes?.SetRoute(new Vector2(0.5f, 0.5f), _world.Places[_active].Uv);
        }

        private void FocusActive(bool snap)
        {
            if (_world == null || (uint)_active >= (uint)_world.Places.Length) return;
            Vector2 uv = _world.Places[_active].Uv;
            _scene.CameraCentreTarget = AirshipMapMath.UvToWorld(uv,
                _world.HeightAt(uv.x, uv.y) * GreyboxTerrain.HeightScale, GreyboxTerrain.MapSize);
            _scene.DistanceTarget = 72f;
            _overview = false;
            if (snap) _scene.SnapCamera();
        }

        private bool _overview;
        private Vector3[] _fitPoints = new Vector3[0];
        private float[] _fitHalfWidths = new float[0];
        internal bool InOverview => _overview;

        /// <summary>
        /// The whole map: the camera eases to the centre of every place's pin and to the nearest distance at which every
        /// pin and its label lie on screen (<see cref="AirshipMapMath.FitDistance"/>). The screen opens here; Tab / pad
        /// North / Home go back to it. Two passes: label widths shrink with distance, so the second fit uses the first's
        /// label scale.
        /// </summary>
        internal void ShowOverview(bool snap)
        {
            if (_world == null || _look.Pins == null || _scene.Cam == null) return;
            int n = _world.Places.Length;
            if (n == 0) return;
            if (_fitPoints.Length != n) { _fitPoints = new Vector3[n]; _fitHalfWidths = new float[n]; }
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), max = -min;
            for (int i = 0; i < n; i++)
            {
                Vector3 a = _look.Pins.Anchor(i);
                _fitPoints[i] = a;
                min = Vector3.Min(min, a);
                max = Vector3.Max(max, a);
            }
            Vector3 centre = (min + max) * 0.5f;
            float w = Screen.width, h = Screen.height, fov = _scene.Cam.fieldOfView;
            float scale = 1f, d = 0f;
            for (int pass = 0; pass < 2; pass++)
            {
                float above = 0f;
                for (int i = 0; i < n; i++)
                {
                    AirshipLabelStyle s = _look.StyleFor(_labels.Length > i ? _labels[i].State : AirshipLabelState.Idle,
                        _world.Places[i].Found);
                    float labelScale = s.SizePx / _look.Idle.SizePx * scale;
                    _fitHalfWidths[i] = 0.5f * LabelWidth(_world.Places[i].Name, s.SizePx, labelScale);
                    above = Mathf.Max(above, LabelHeight(s.SizePx, labelScale) + LabelLift);
                }
                d = AirshipMapMath.FitDistance(_fitPoints, null, _fitHalfWidths, above, OverviewBelowPx, OverviewEdgePx,
                    centre, _scene.AzimuthTargetDeg, _scene.ElevationTargetDeg, fov, w, h);
                scale = AirshipMapMath.DistanceScale(d, _look.ReferenceDistance, _look.MinScale, _look.MaxScale);
            }
            _scene.CameraCentreTarget = centre;
            _scene.DistanceTarget = Mathf.Clamp(d, MinDistance, MaxDistance);
            _overview = true;
            if (snap) _scene.SnapCamera();
        }

        /// <summary>A label's size in screen px (the layout and the overview share it): its name at its style's size and
        /// eased scale, at least 40 px wide; 8 px of padding in its height; drawn 10 px above its pin.</summary>
        internal static float LabelWidth(string name, float sizePx, float scale)
            => Mathf.Max(40f, (name?.Length ?? 0) * sizePx * 0.62f * scale);
        internal static float LabelHeight(float sizePx, float scale) => sizePx * scale + 8f;
        internal const float LabelLift = 10f;

        private void LateUpdate()
        {
            if (!_open || _world == null || _scene.Cam == null) return;
            _framesOpen++;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            ReadInput();
            ShowStage();
            _scene.StepCamera(_look.CameraEaseRate, dt);
            LayoutLabels(dt);
        }

        private void ReadInput()
        {
            var kb = FfxuKeys.ScreenKeyboard();
            var pad = FfxuKeys.ScreenPad();
            var mouse = FfxuKeys.ScreenInputFree() ? Mouse.current : null; // lane B572 review: the mouse asks the gate too

            Vector2 dir = Vector2.zero;
            if (kb != null)
            {
                if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) dir = Vector2.left;
                else if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) dir = Vector2.right;
                else if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) dir = Vector2.down; // screen y down: up = -y
                else if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) dir = Vector2.up;
                if (kb.enterKey.wasPressedThisFrame || kb.cKey.wasPressedThisFrame) Confirm();
                if (kb.escapeKey.wasPressedThisFrame) Back();
                if (kb.pageUpKey.wasPressedThisFrame) Zoom(0.8f);
                if (kb.pageDownKey.wasPressedThisFrame) Zoom(1.25f);
                if (kb.tabKey.wasPressedThisFrame || kb.homeKey.wasPressedThisFrame) ShowOverview(snap: false);
            }
            if (pad != null)
            {
                if (pad.dpad.left.wasPressedThisFrame) dir = Vector2.left;
                else if (pad.dpad.right.wasPressedThisFrame) dir = Vector2.right;
                else if (pad.dpad.up.wasPressedThisFrame) dir = Vector2.down;
                else if (pad.dpad.down.wasPressedThisFrame) dir = Vector2.up;
                if (pad.buttonSouth.wasPressedThisFrame) Confirm();
                if (pad.buttonEast.wasPressedThisFrame) Back();
                if (pad.buttonNorth.wasPressedThisFrame) ShowOverview(snap: false);
                float zoom = (ModWindowInput.RightTrigger ? 0f : pad.rightTrigger.ReadValue()) - (ModWindowInput.LeftTrigger ? 0f : pad.leftTrigger.ReadValue());
                if (Mathf.Abs(zoom) > 0.05f) Zoom(1f - zoom * Time.unscaledDeltaTime);
            }
            if (dir != Vector2.zero && (uint)_active < (uint)_screenPts.Length)
            {
                int next = AirshipMapMath.PickInDirection(_screenPts[_active], dir, _screenPts, _selectable);
                if (next >= 0) SetActive(next);
            }
            if (mouse != null)
            {
                Vector2 pointer = mouse.position.ReadValue();
                pointer.y = Screen.height - pointer.y;
                // Hover only ever highlights a selectable (found) place: picking with no filter showed a hover
                // state on a greyed pin whose click then did nothing.
                int near = AirshipMapMath.PickNearest(pointer, _screenPts, _selectable, 60f);
                int hover = AirshipMapMath.PointerHover(pointer, _lastPointer, _hover, near);
                _lastPointer = pointer;
                if (hover != _hover) { _hover = hover; SyncStates(); }
                if (mouse.leftButton.wasPressedThisFrame && near >= 0 && _world != null && _world.Places[near].Found)
                {
                    SetActive(near);
                    Confirm();
                }
                if (UI.PcMenuRouting.MouseBackPressed(mouse)) Back(); // lane B587: right click too, the one rule
                Vector2 scroll = ModWindowInput.Wheel ? Vector2.zero : mouse.scroll.ReadValue(); // lane B610: over a mod window it is the window's
                if (Mathf.Abs(scroll.y) > 0.01f) Zoom(scroll.y > 0f ? 0.9f : 1.1f);
            }
        }

        private void Zoom(float factor)
            => _scene.DistanceTarget = Mathf.Clamp(_scene.DistanceTarget * factor, MinDistance, MaxDistance);

        private void LayoutLabels(float dt)
        {
            if (_world == null || _scene.Cam == null) return;
            var cam = _scene.Cam;
            float scale = AirshipMapMath.DistanceScale(_scene.Distance, _look.ReferenceDistance, _look.MinScale, _look.MaxScale);
            int n = _world.Places.Length;
            for (int i = 0; i < n; i++)
            {
                Vector3 anchor = _look.Pins != null ? _look.Pins.Anchor(i) : Vector3.zero;
                Vector3 vp = cam.WorldToViewportPoint(anchor);
                bool behind = vp.z <= 0f;
                Vector2 px = new Vector2(vp.x * Screen.width, (1f - vp.y) * Screen.height);
                _screenPts[i] = px;
                _priorities[i] = AirshipMapMath.Priority(_labels[i].State, _world.Places[i].Found);

                float extra = behind ? 0f : AirshipMapMath.EdgeFade(px, Screen.width, Screen.height, 60f);
                bool guarded = _labels[i].State == AirshipLabelState.Active || _labels[i].State == AirshipLabelState.Selected;
                // Delegate-free overload: the two lambdas this called with allocated per label per frame.
                if (!behind && AirshipMapMath.AnchorOccluded(_world, cam.transform.position, anchor,
                        GreyboxTerrain.MapSize, GreyboxTerrain.HeightScale))
                    extra = Mathf.Min(extra, guarded ? 0.6f : _look.OccludedAlpha);
                if (_labels[i].Crowded) extra = Mathf.Min(extra, _look.CrowdedAlpha);

                _labels[i].Step(_look, _world.Places[i].Found, scale, extra, dt);

                AirshipLabelStyle style = _look.StyleFor(_labels[i].State, _world.Places[i].Found);
                float w = LabelWidth(_world.Places[i].Name, style.SizePx, _labels[i].Scale);
                float hPx = LabelHeight(style.SizePx, _labels[i].Scale);
                _rects[i] = new Rect(px.x - w * 0.5f, px.y - hPx - LabelLift, w, hPx);
            }
            AirshipMapMath.ResolveOverlaps(_rects, _priorities, _yOffsets, _crowded, 90f);
            // Every rect above is in screen px (the anchors, overlaps, picking and the census all are); the styles take the
            // panel's units, which scale with the screen and the interface scale (Step H: written unchanged, the labels drew
            // at 0.8 of their places at scale 1.25).
            Vector2 screen = new Vector2(Screen.width, Screen.height);
            Vector2 panel = PanelSize(screen);
            float sy = screen.y > 0f ? panel.y / screen.y : 1f;
            for (int i = 0; i < n; i++)
            {
                _labels[i].Crowded = _crowded[i];
                Rect r = _rects[i];
                r.y += _yOffsets[i];
                _labels[i].ScreenRect = r;
                var el = _elements[i];
                if (el == null) continue;
                bool show = _labels[i].Alpha > 0.01f;
                el.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (!show) continue;
                Rect p = AirshipMapMath.ScreenToPanelRect(r, panel, screen);
                el.style.left = p.x;
                el.style.top = p.y;
                el.style.width = p.width;
                el.style.height = p.height;
                el.style.fontSize = Mathf.Max(6f, (r.height - 8f) * sy);
                el.style.color = new StyleColor(_labels[i].TextColor);
                Color back = _labels[i].BackColor;
                back.a *= _labels[i].Alpha;
                el.style.backgroundColor = new StyleColor(back);
                el.style.opacity = _labels[i].Alpha;
            }
        }

        /// <summary>The UI panel's size in its own units (its root's layout); the screen size until it is laid out.</summary>
        private Vector2 PanelSize(Vector2 screen)
        {
            var root = _layer?.panel?.visualTree;
            if (root == null) return screen;
            Vector2 size = root.layout.size;
            return float.IsFinite(size.x) && float.IsFinite(size.y) && size.x > 0f && size.y > 0f ? size : screen;
        }

        /// <summary>
        /// Where label <paramref name="i"/> is drawn, read back from its element's laid-out rect and turned into screen px
        /// (the self-test compares it with the rect the layout asked for). Null while hidden or not laid out yet.
        /// </summary>
        internal Rect? DrawnScreenRect(int i)
        {
            if ((uint)i >= (uint)_elements.Length || _elements[i] == null) return null;
            var el = _elements[i];
            if (el.resolvedStyle.display == DisplayStyle.None) return null;
            Rect lay = el.worldBound; // the panel's own units, from its top left
            if (!float.IsFinite(lay.width) || lay.width <= 0f) return null;
            Vector2 screen = new Vector2(Screen.width, Screen.height);
            return AirshipMapMath.PanelToScreenRect(lay, PanelSize(screen), screen);
        }
    }
}
