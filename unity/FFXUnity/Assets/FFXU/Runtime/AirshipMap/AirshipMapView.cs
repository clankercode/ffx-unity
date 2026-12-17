// FFXU (lane B463a, airship-world-map): the greybox host view for the 3D world-map destination screen.
// Screen-space labels over the AirshipMapScene stage; pad/keys/mouse navigation; the active place is
// the row the game's own list cursor would be on (the game lock-step itself lands in step 3 — this
// step keeps its own active index and reports it). Opened by --airship-map-preview or the self-test;
// replaces the game's List screen on map 382 in step 3.
#nullable enable
using System;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.AirshipMap
{
    [DefaultExecutionOrder(1120)]
    internal sealed class AirshipMapView : MonoBehaviour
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
        private Label? _title;
        private bool _built;
        private bool _open;
        private int _active = -1;
        private int _hover = -1;
        /// <summary>Last frame's pointer (screen px, y down); null until the first frame open, so the pointer's
        /// resting place counts as a move once and hovers what is under it.</summary>
        private Vector2? _lastPointer;
        private int _selected = -1;
        private int _framesOpen;

        internal bool IsOpen => _open;
        internal int ActiveIndex => _active;
        internal int SelectedIndex => _selected;
        internal AirshipMapWorld? World => _world;
        internal AirshipLabelRuntime[] Labels => _labels;
        internal int FramesOpen => _framesOpen;

        /// <summary>Raised when the player confirms a place (index into <see cref="AirshipMapWorld.Places"/>).</summary>
        public event Action<int>? PlaceConfirmed;

        /// <summary>
        /// Esc / pad East / mouse back while open. Null: the view closes itself (previews, the self-test). The board
        /// host sets it so backing out goes through the game's own Cancel (NavMapBoardFlow), never a bare close.
        /// </summary>
        internal Action? CancelRequested;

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

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _scene.Dispose();
        }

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
            FocusActive(snap: true);
            if (_layer != null)
            {
                _layer.style.display = DisplayStyle.Flex;
                UiOrder.Forward(_layer);
            }
            Debug.Log("ffx airship-map: open look=" + _look.Id + " fromGame=" + world.FromGame
                + " places=" + world.Places.Length + " active=" + _active);
            return true;
        }

        /// <summary>Opens over the running game with live data.</summary>
        internal bool OpenLive() => Open(AirshipMapData.BuildWorldLive(), null);

        internal void Close()
        {
            _open = false;
            _scene.SetActive(false);
            if (_layer != null) _layer.style.display = DisplayStyle.None;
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
            _title = new Label("Airship destinations");
            _title.style.position = Position.Absolute;
            _title.style.left = 16; _title.style.top = 12;
            _title.style.fontSize = 20;
            _title.style.color = new StyleColor(new Color(0.95f, 0.95f, 0.95f, 1f));
            _layer.Add(_title);
            doc.rootVisualElement.Add(_layer);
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
                var el = new Label(world.Places[i].Name);
                el.style.position = Position.Absolute;
                el.style.whiteSpace = WhiteSpace.NoWrap;
                el.style.paddingLeft = 6; el.style.paddingRight = 6;
                el.style.paddingTop = 2; el.style.paddingBottom = 2;
                el.pickingMode = PickingMode.Ignore;
                _layer?.Add(el);
                _elements[i] = el;
            }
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
            if (snap) _scene.SnapCamera();
        }

        private void LateUpdate()
        {
            if (!_open || _world == null || _scene.Cam == null) return;
            _framesOpen++;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            ReadInput();
            _scene.StepCamera(_look.CameraEaseRate, dt);
            LayoutLabels(dt);
        }

        private void ReadInput()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            var mouse = Mouse.current;

            Vector2 dir = Vector2.zero;
            if (kb != null)
            {
                if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) dir = Vector2.left;
                else if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) dir = Vector2.right;
                else if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) dir = Vector2.down; // screen y down: up = -y
                else if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) dir = Vector2.up;
                if (kb.enterKey.wasPressedThisFrame || kb.cKey.wasPressedThisFrame) Confirm();
                if (kb.escapeKey.wasPressedThisFrame) Back();
                if (kb.pageUpKey.wasPressedThisFrame) _scene.DistanceTarget = Mathf.Clamp(_scene.DistanceTarget * 0.8f, 25f, 220f);
                if (kb.pageDownKey.wasPressedThisFrame) _scene.DistanceTarget = Mathf.Clamp(_scene.DistanceTarget * 1.25f, 25f, 220f);
            }
            if (pad != null)
            {
                if (pad.dpad.left.wasPressedThisFrame) dir = Vector2.left;
                else if (pad.dpad.right.wasPressedThisFrame) dir = Vector2.right;
                else if (pad.dpad.up.wasPressedThisFrame) dir = Vector2.down;
                else if (pad.dpad.down.wasPressedThisFrame) dir = Vector2.up;
                if (pad.buttonSouth.wasPressedThisFrame) Confirm();
                if (pad.buttonEast.wasPressedThisFrame) Back();
                float zoom = pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();
                if (Mathf.Abs(zoom) > 0.05f)
                    _scene.DistanceTarget = Mathf.Clamp(_scene.DistanceTarget * (1f - zoom * Time.unscaledDeltaTime), 25f, 220f);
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
                int near = AirshipMapMath.PickNearest(pointer, _screenPts, null, 60f);
                int hover = AirshipMapMath.PointerHover(pointer, _lastPointer, _hover, near);
                _lastPointer = pointer;
                if (hover != _hover) { _hover = hover; SyncStates(); }
                if (mouse.leftButton.wasPressedThisFrame && near >= 0 && _world != null && _world.Places[near].Found)
                {
                    SetActive(near);
                    Confirm();
                }
                if (mouse.backButton.wasPressedThisFrame) Back();
                Vector2 scroll = mouse.scroll.ReadValue();
                if (Mathf.Abs(scroll.y) > 0.01f)
                    _scene.DistanceTarget = Mathf.Clamp(_scene.DistanceTarget * (scroll.y > 0f ? 0.9f : 1.1f), 25f, 220f);
            }
        }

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
                if (!behind && AirshipMapMath.AnchorOccluded(_world, cam.transform.position, anchor,
                        p => AirshipMapMath.WorldToUv(p, GreyboxTerrain.MapSize),
                        h => h * GreyboxTerrain.HeightScale))
                    extra = Mathf.Min(extra, guarded ? 0.6f : _look.OccludedAlpha);
                if (_labels[i].Crowded) extra = Mathf.Min(extra, _look.CrowdedAlpha);

                _labels[i].Step(_look, _world.Places[i].Found, scale, extra, dt);

                AirshipLabelStyle style = _look.StyleFor(_labels[i].State, _world.Places[i].Found);
                float w = Mathf.Max(40f, _world.Places[i].Name.Length * style.SizePx * 0.62f * _labels[i].Scale);
                float hPx = style.SizePx * _labels[i].Scale + 8f;
                _rects[i] = new Rect(px.x - w * 0.5f, px.y - hPx - 10f, w, hPx);
            }
            AirshipMapMath.ResolveOverlaps(_rects, _priorities, _yOffsets, _crowded, 90f);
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
                el.style.left = r.x;
                el.style.top = r.y;
                el.style.width = r.width;
                el.style.height = r.height;
                el.style.fontSize = Mathf.Max(8f, r.height - 8f);
                el.style.color = new StyleColor(_labels[i].TextColor);
                Color back = _labels[i].BackColor;
                back.a *= _labels[i].Alpha;
                el.style.backgroundColor = new StyleColor(back);
                el.style.opacity = _labels[i].Alpha;
            }
        }
    }
}
