// FFXU (lane B463b, airship-map-design): the stage-1 prototype stage. One look at a time on its own layer (26), drawn
// by its own camera into a 4x MSAA screen-size texture shown on its own panel over the game's UI, with the look's labels
// and title on the same panel. Builds each look's diorama from the LookField (the game's world map, read at run time):
// the paper look's cut cards, walls, sea card, greyboard edge, pins and linen table; the drawn looks' one relief sheet
// on its table. The camera eases between the overview and a place, in real time.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.Looks.AmbientOcclusion;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace FFXU.Runtime.AirshipMapLooks
{
    /// <summary>A place on the stage: its board uv, the ground under it and the point its label hangs from.</summary>
    internal sealed class LookPlace
    {
        public string Id = "";
        public string Name = "";
        public Vector2 Uv;
        public Vector3 Ground;
        public Vector3 Anchor;
        public int State;
    }

    [DefaultExecutionOrder(1140)]
    internal sealed class LookStage : MonoBehaviour
    {
        public const int Layer = 26;
        public const float CameraDepth = 48f;
        public const int PanelOrder = 12;
        public const float Fov = 30f;
        public const float OverviewElevation = 54f;
        public const float PlaceElevation = 50f;

        private Camera? _cam;
        private GameObject? _world;
        private LookDiorama? _diorama;
        private RenderTexture? _rt;
        private PanelSettings? _settings;
        private VisualElement? _root, _picture;
        private LookLabels? _labels;
        private Action<Texture?>? _put;
        private Texture? _shownTexture;
        /// <summary>The stage's clock (seconds): the real unscaled time unless a recorder steps it frame by frame (a clip
        /// at exactly 1/60 s a frame, however slow the capture is).</summary>
        public Func<float>? Clock;
        private float Now => Clock != null ? Clock() : Time.unscaledTime;
        private Func<Texture?>? _redraw;
        private Action<ScriptableRenderContext, Camera>? _begin, _end;
        private bool _aoWas, _aoTouched;
        // The stage's picture changes only when its camera moves, the screen's size changes, a pin eases (the paper look)
        // or its texture is made again: nothing in its shaders runs on time. Its camera draws only then (and one frame
        // after), and the texture keeps the last picture in between (the stage-1 cost run drew it every frame: +1.4-2.1 ms
        // GPU and +3 ms main thread at 1440p for a still view).
        private int _drawFrames;
        private Vector3 _drawnPos;
        private Quaternion _drawnRot;
        private int _drawnW = -1, _drawnH = -1;
        private bool _pinsEasing = true;
        /// <summary>Frames the stage camera drew since the look was shown (for the cost run's report).</summary>
        public int DrawnFrames { get; private set; }

        private LookTween _cx, _cz, _dist, _az, _el;
        private float _overviewDistance = 150f;
        private Vector3 _overviewCentre;

        public LookDesign? Design { get; private set; }
        public LookField? Field { get; private set; }
        public LookPlace[] Places { get; private set; } = new LookPlace[0];
        public LookLabels? Labels => _labels;
        public RenderTexture? Target => _rt;
        public Camera? Cam => _cam;
        /// <summary>A look is built and its live texture is the one on the screen's element (what the player sees, not only
        /// what the camera draws into).</summary>
        public bool Shown => _world != null && _rt != null && LivePicture.Live(_rt) && ReferenceEquals(_shownTexture, _rt)
            && _root != null && _root.style.display == DisplayStyle.Flex;

        public static LookStage Create()
        {
            var go = new GameObject("FFXU airship look stage") { hideFlags = HideFlags.DontSave };
            return go.AddComponent<LookStage>();
        }

        private void Awake()
        {
            _put = PutPicture;
            _redraw = Redraw;
            _begin = BeginCamera;
            _end = EndCamera;
            RenderPipelineManager.beginCameraRendering += _begin;
            RenderPipelineManager.endCameraRendering += _end;

            var camGo = new GameObject("FFXU airship look camera") { layer = Layer, hideFlags = HideFlags.DontSave };
            camGo.transform.SetParent(transform, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.cullingMask = 1 << Layer;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.depth = CameraDepth;
            _cam.allowHDR = false;
            _cam.allowMSAA = true;
            _cam.fieldOfView = Fov;
            _cam.nearClipPlane = 2f;
            _cam.farClipPlane = 900f;
            _cam.enabled = false;
            var add = _cam.GetUniversalAdditionalCameraData();
            add.renderType = CameraRenderType.Base;
            add.renderPostProcessing = false;
            add.renderShadows = false;
            add.requiresDepthOption = CameraOverrideOption.Off;
            add.requiresColorOption = CameraOverrideOption.Off;
            add.antialiasing = AntialiasingMode.None;
            // the game's world camera never draws the stage
            if (StateView3D.ClassicCamera is { } world) world.cullingMask &= ~(1 << Layer);

            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.hideFlags = HideFlags.DontSave;
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            // the looks are drawn in 1080p pixels: one panel unit is one pixel at 1080 lines, more above
            _settings.referenceResolution = new Vector2Int(1920, 1080);
            _settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            _settings.match = 1f;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = PanelOrder; // over the game's UI (Ui, 10), under the developer overlays (40+)
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            _root = doc.rootVisualElement;
            _root.pickingMode = PickingMode.Ignore;
            _root.style.display = DisplayStyle.None;
            _picture = new VisualElement { name = "airship-look-stage", pickingMode = PickingMode.Ignore };
            _picture.style.position = Position.Absolute;
            _picture.style.left = 0; _picture.style.top = 0; _picture.style.right = 0; _picture.style.bottom = 0;
            _picture.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            _root.Add(_picture);
        }

        private void OnDestroy()
        {
            if (_begin != null) RenderPipelineManager.beginCameraRendering -= _begin;
            if (_end != null) RenderPipelineManager.endCameraRendering -= _end;
            if (_picture != null) LivePicture.Unbind(_picture);
            Hide();
            ReleaseTarget();
            if (_settings != null) Destroy(_settings);
        }

        // The pipeline's screen-space AO runs for every camera and multiplies the colour after the opaques: never for the
        // stage (its shaders bake their own contact shade and have no depth-normals pass). Off for this camera only, put
        // back as it was when the camera is done.
        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _cam) return;
            var ao = AmbientOcclusionRuntime.FindFeature();
            if (ao == null) return;
            _aoWas = ao.isActive;
            _aoTouched = true;
            if (_aoWas) ao.SetActive(false);
        }

        private void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _cam || !_aoTouched) return;
            _aoTouched = false;
            var ao = AmbientOcclusionRuntime.FindFeature();
            if (ao != null && _aoWas) ao.SetActive(true);
        }

        private void PutPicture(Texture? texture)
        {
            _shownTexture = texture;
            if (_picture == null) return;
            _picture.style.backgroundImage = texture is RenderTexture rt
                ? new StyleBackground(Background.FromRenderTexture(rt)) : new StyleBackground(StyleKeyword.None);
        }

        private Texture? Redraw() => _world != null ? EnsureTarget(Screen.width, Screen.height) : null;

        private RenderTexture? EnsureTarget(int width, int height)
        {
            if (_cam == null || width <= 0 || height <= 0) return null;
            if (_rt != null && _rt.width == width && _rt.height == height && _rt.IsCreated())
            {
                if (_cam.targetTexture != _rt) _cam.targetTexture = _rt;
                return _rt;
            }
            ReleaseTarget();
            // 8-bit sRGB: the looks' shaders dither in its own steps (a float target has 5-6 bits of mantissa)
            var desc = new RenderTextureDescriptor(width, height, GraphicsFormat.R8G8B8A8_SRGB, 24) { msaaSamples = 4, useMipMap = false };
            int samples = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
            desc.msaaSamples = samples > 0 ? samples : 1;
            _rt = new RenderTexture(desc)
            {
                name = "FFXU airship look stage", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            if (!_rt.Create())
            {
                ReleaseTarget();
                return null;
            }
            _cam.targetTexture = _rt;
            // a new texture is empty: draw into it this frame
            RequestDraw();
            if (_cam != null && _world != null) _cam.enabled = true;
            return _rt;
        }

        private void ReleaseTarget()
        {
            if (_cam != null) _cam.targetTexture = null;
            if (_rt != null)
            {
                _rt.Release();
                Destroy(_rt);
            }
            _rt = null;
        }

        /// <summary>Builds <paramref name="design"/> over <paramref name="field"/> with <paramref name="places"/> (id, name,
        /// uv) and shows it at the overview. The previous look is taken down first.</summary>
        public void Show(LookDesign design, LookField field, IList<LookPlace> places)
        {
            Hide();
            Design = design;
            Field = field;
            _diorama = new LookDiorama(design, field, places, transform, Layer);
            _world = _diorama.Root;
            Places = _diorama.Places;
            if (_cam != null) _cam.backgroundColor = design.Clear;
            _labels = new LookLabels(_root!, design, Places);
            FrameOverview();
            Overview(snap: true);
            DrawnFrames = 0;
            _drawnW = _drawnH = -1;
            _pinsEasing = true;
            RequestDraw();
            if (_cam != null) _cam.enabled = true;
            if (_root != null) _root.style.display = DisplayStyle.Flex;
            Present();
            LateUpdate();
        }

        public void Hide()
        {
            if (_cam != null) _cam.enabled = false;
            _labels?.Dispose();
            _labels = null;
            _diorama?.Dispose();
            _diorama = null;
            _world = null;
            if (_root != null) _root.style.display = DisplayStyle.None;
            // through LivePicture, never straight onto the element: its slot remembers the texture it put there and takes
            // the next Show with the same texture as "already on" (round 1: every look after the first drew no stage)
            if (_picture != null) LivePicture.Show(_picture, null, _put, _redraw);
            _shownTexture = null;
            Design = null;
        }

        private void Present()
        {
            if (_picture == null || _world == null) return;
            var rt = EnsureTarget(Screen.width, Screen.height);
            LivePicture.Show(_picture, rt, _put, _redraw);
        }

        // ---- camera ----

        /// <summary>The land (the board's open sea round it cropped), eased (or at once).</summary>
        public void Overview(bool snap)
        {
            MoveCamera(_overviewCentre, _overviewDistance, 0f, OverviewElevation, snap ? 0f : LookDesign.CameraMove);
        }

        /// <summary>Toward place <paramref name="index"/>: closer, the place a little below the screen's middle.</summary>
        public void Focus(int index, bool snap)
        {
            if ((uint)index >= (uint)Places.Length) return;
            var g = Places[index].Ground;
            // keep the land mostly in view: most of the way from the overview's centre to the place, a little over half the
            // distance, the place a little below the screen's middle
            var centre = Vector3.Lerp(_overviewCentre, new Vector3(g.x, 0f, g.z), 0.7f) + new Vector3(0f, 0f, 4f);
            MoveCamera(centre, _overviewDistance * 0.56f, 0f, PlaceElevation, snap ? 0f : LookDesign.CameraMove);
        }

        private void MoveCamera(Vector3 centre, float distance, float az, float el, float duration)
        {
            float now = Now;
            if (duration <= 0f)
            {
                _cx.Snap(centre.x); _cz.Snap(centre.z); _dist.Snap(distance); _az.Snap(az); _el.Snap(el);
            }
            else
            {
                _cx.To(centre.x, now, duration, LookCurve.InOutCubic);
                _cz.To(centre.z, now, duration, LookCurve.InOutCubic);
                _dist.To(distance, now, duration, LookCurve.InOutCubic);
                _az.To(az, now, duration, LookCurve.InOutCubic);
                _el.To(el, now, duration, LookCurve.InOutCubic);
            }
            PoseCamera(now);
        }

        public bool CameraSettled => _cx.Settled(Now) && _dist.Settled(Now) && _el.Settled(Now);

        private void PoseCamera(float now)
        {
            if (_cam == null) return;
            var centre = new Vector3(_cx.Value(now), 0f, _cz.Value(now));
            _cam.transform.position = centre + AirshipMapMath.OrbitOffset(_az.Value(now), _el.Value(now), _dist.Value(now));
            _cam.transform.LookAt(centre, Vector3.up);
        }

        /// <summary>Frames the land with <see cref="LandMargin"/> of sea round it (the board's far corners may fall off the
        /// picture: round 1 framed the whole board and the island took a third of the screen) and a clear edge on every
        /// side, the title block's tenth kept at the top.</summary>
        private void FrameOverview()
        {
            float half = LookField.StageSize * 0.5f + LookDiorama.Margin;
            var land = Field != null ? Field.LandUv : new Rect(0f, 0f, 1f, 1f);
            Vector3 a = LookField.Stage(land.xMin, land.yMin, 0f), b = LookField.Stage(land.xMax, land.yMax, 0f);
            float x0 = Mathf.Max(a.x - LandMargin, -half), x1 = Mathf.Min(b.x + LandMargin, half);
            float z0 = Mathf.Max(a.z - LandMargin, -half), z1 = Mathf.Min(b.z + LandMargin, half);
            _overviewCentre = new Vector3((x0 + x1) * 0.5f, 0f, (z0 + z1) * 0.5f);
            var pts = new[]
            {
                new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1),
            };
            float h = Mathf.Max(Screen.height, 1), w = Mathf.Max(Screen.width, 1);
            // a little more room under the board's near edge (round 2: it sat 15 px off the bottom at 1080p)
            float d = AirshipMapMath.FitDistance(pts, null, null, h * 0.10f, h * 0.03f, h * 0.04f, _overviewCentre, 0f,
                OverviewElevation, Fov, w, h);
            _overviewDistance = d > 1f ? d : 150f;
        }

        /// <summary>Sea kept round the land's bounds in the overview (stage units).</summary>
        public const float LandMargin = 5f;

        /// <summary>The stage's picture changed: its camera draws this frame and the next.</summary>
        private void RequestDraw() => _drawFrames = Math.Max(_drawFrames, 2);

        private void LateUpdate()
        {
            if (_world == null || _cam == null) return;
            float now = Now;
            PoseCamera(now);
            var t = _cam.transform;
            bool moved = t.position != _drawnPos || t.rotation != _drawnRot;
            bool resized = Screen.width != _drawnW || Screen.height != _drawnH;
            if (moved || resized)
            {
                _drawnPos = t.position; _drawnRot = t.rotation;
                _drawnW = Screen.width; _drawnH = Screen.height;
                LookDiorama.SetPixelScale(Screen.height);
                RequestDraw();
            }
            Present();
            // the paper look's pins swell and take their state's colour as the labels ease, and once more when they settle
            // (the stage-2 cost run: re-asking a draw whenever one was pending kept the paper stage drawing every frame)
            if (_diorama != null && _diorama.HasPins && _labels != null)
            {
                bool easing = !_labels.Settled(now);
                if (easing || _pinsEasing || moved || resized)
                {
                    _diorama.PosePins(_labels, now);
                    RequestDraw();
                }
                _pinsEasing = easing;
            }
            _labels?.Tick(now, _cam, moved || resized);
            bool draw = _drawFrames > 0;
            if (_cam.enabled != draw) _cam.enabled = draw;
            if (draw)
            {
                _drawFrames--;
                DrawnFrames++;
            }
        }

        // ---- states ----

        /// <summary>Sets place <paramref name="index"/>'s label state (0 idle, 1 hover, 2 active, 3 selected), eased.</summary>
        public void SetState(int index, int state, bool snap = false)
        {
            if ((uint)index >= (uint)Places.Length) return;
            Places[index].State = state;
            _labels?.SetState(index, state, Now, snap);
        }
    }
}
