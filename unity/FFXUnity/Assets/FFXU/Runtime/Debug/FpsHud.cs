#nullable enable
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using FFXU.Runtime.Allocation;

namespace FFXU.Runtime
{
    /// <summary>Compact, non-interactive FPS and display-frame history.</summary>
    [DefaultExecutionOrder(10)] // After FpsOverlay records the frame and handles F9.
    public sealed class FpsHud : MonoBehaviour
    {
        private const int Quads = FrameHistory.Capacity + 2;
        private const float FastMs = 6.25f, GoodMs = 10f, PlotMaxMs = 20f;
        // The card, in the 1280×720 reference units every UI panel here shares.
        private const float Left = 8, Top = 8, Width = 107, Height = 32, RowHeight = 17, PlotHeight = 12;
        /// <summary>Where the card ends; BoosterView moves its badges below it.</summary>
        internal const float BottomRef = Top + Height;
        private static readonly Color32 Fast = new Color32(112, 223, 161, 255);
        private static readonly Color32 Good = new Color32(255, 208, 103, 255);
        private static readonly Color32 Slow = new Color32(255, 113, 108, 255);
        private static readonly Color32 Guide = new Color32(154, 163, 174, 95);

        private static bool _automated, _requested;
        internal static bool IsShowing { get; private set; }
        /// <summary>Lane B349: the live FPS card element for shared HUD keep-out avoidance (null when hidden).</summary>
        internal static VisualElement? CardElement => IsShowing ? _cardInstance : null;
        private static VisualElement? _cardInstance;

        // This is the player's preference; F9 and the welcome screen only suppress the display.
        /// <summary>What the player asked for (- and Settings), even in an automated run, which never shows it
        /// (lane B54's controls check reads it).</summary>
        internal static bool Requested => _requested;
        public static bool Visible
        {
            get => !_automated && _requested;
            set => _requested = value;
        }

        private FpsOverlay _overlay = null!;
        private PanelSettings? _settings;
        private VisualElement? _card, _plot;
        private Label? _readout;
        private double _nextPlot, _nextText;
        private int _lastFps = -1;
        private Vertex[] _vertices = null!;
        private ushort[] _indices = null!;
#if !FFXU_RELEASE || UNITY_EDITOR
        // Opt-in player probe: samples only HUD-owned main-thread work, not world/UI rendering.
        private bool _measure;
        private int _frames;
        private long _ticks, _bytes, _maxBytes;
        private bool _allocKnown = true;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            var args = Environment.GetCommandLineArgs();
            _automated = Application.isBatchMode || IsAutomated(args);
            _requested = !_automated && InitialVisibility(BuildFlavor.IsDev, args);
            IsShowing = false;
        }

        /// <summary>The controls check (lane B54): in an automated run the HUD isn't installed, and with it nothing
        /// would read its key; this installs the key reader without the card (Visible stays false, Requested moves).</summary>
        internal static void InstallForTest(FpsOverlay overlay) => overlay.gameObject.AddComponent<FpsHud>()._overlay = overlay;

        internal static void Install(FpsOverlay overlay)
        {
            if (_automated) return;
            var hud = overlay.gameObject.AddComponent<FpsHud>();
            hud._overlay = overlay;
#if !FFXU_RELEASE || UNITY_EDITOR
            hud._measure = GameSettings.Flag("fps-hud-measure");
#endif
        }

        // The one list lives in Boot (SelfEndingFlags): --shot-dir= (UiSelfTest) and --bench-log=/--bench-json=
        // (ClassicFrameTimes, BenchTest) take pictures or time runs too, so prefix matching is intentional.
        public static bool IsAutomated(string[] args)
        {
            for (int i = 1; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.Equals("-batchmode", StringComparison.OrdinalIgnoreCase)) return true;
                if (Boot.IsSelfEndingArg(arg)) return true;
            }
            return false;
        }

        public static bool InitialVisibility(bool dev, string[] args)
        {
            if (IsAutomated(args)) return false;
            for (int i = args.Length - 1; i > 0; i--)
            {
                if (args[i] == "--fps") return true;
                if (args[i] == "--no-fps") return false;
            }
            return dev;
        }

        private static class TextCache
        {
            internal static readonly string[] Values = Create();
            private static string[] Create()
            {
                var values = new string[1000];
                for (int i = 0; i < values.Length; i++) values[i] = i.ToString(CultureInfo.InvariantCulture);
                return values;
            }
        }

        public static string FpsText(int fps) => TextCache.Values[Mathf.Clamp(fps, 0, 999)];

        public static Color32 BarColor(float ms) => ms <= FastMs ? Fast : ms <= GoodMs ? Good : Slow;

        private void Update()
        {
            var host = GameHost.Instance;
            bool started = host is { Started: true };
            // The wish itself is flipped (Visible reads false in an automated run, which never shows the card, so
            // flipping that would only ever switch it on; lane B54's controls check reads the wish).
            if (started && FfxuKeys.PressedFree(host, FfxuAction.FpsHud)) _requested = !_requested;
            bool show = Visible && started && !_overlay.IsShowing;
            if (show != IsShowing)
            {
                if (show && _card == null) CreatePanel();
                if (_card != null)
                {
                    _card.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                    if (show) _cardInstance = _card;
                }
                IsShowing = show;
                _nextPlot = _nextText = 0;
            }
            if (!show) return;
            UI.SafeArea.SyncReference(_settings);

#if !FFXU_RELEASE || UNITY_EDITOR
            if (_measure)
            {
                if (_frames == 900)
                    {
                        if (_allocKnown && AllocCounter.Available)
                            Debug.Log($"FFXU FPS HUD: 300 frames, {_bytes} B total, {_maxBytes} B max per callback, " +
                                $"{1000.0 * _ticks / System.Diagnostics.Stopwatch.Frequency / 300:F4} ms/frame (refresh + mesh)");
                        else
                            Debug.Log($"FFXU FPS HUD: 300 frames, {AllocCounter.NotMeasurable}, " +
                                $"{1000.0 * _ticks / System.Diagnostics.Stopwatch.Frequency / 300:F4} ms/frame (refresh + mesh)");
                    }
                if (_frames < 901) _frames++;
                if (Measuring)
                {
                    long bytes = AllocCounter.TotalBytes();
                    long ticks = System.Diagnostics.Stopwatch.GetTimestamp();
                    Refresh();
                    Record(bytes, ticks);
                    return;
                }
            }
#endif
            Refresh();
        }

        private void Refresh()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            // The plot is only ~145 px wide at 1080p. Keep all 240 samples,
            // but don't rebuild the mesh on every high-refresh display frame.
            if (now >= _nextPlot)
            {
                _nextPlot = now + 1.0 / 60;
                _plot!.MarkDirtyRepaint();
            }
            if (now < _nextText) return;
            _nextText = now + .25;
            int fps = Mathf.RoundToInt(Mathf.Min(999f, _overlay.History.FpsOver(.5f)));
            if (_lastFps == fps) return;
            _lastFps = fps;
            _readout!.text = FpsText(fps);
        }

        private void CreatePanel()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = UI.SafeArea.Reference(Screen.width, Screen.height);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.sortingOrder = 40;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("StateOverlayTheme");

            var layer = new GameObject("FPS HUD");
            layer.SetActive(false);
            layer.transform.SetParent(transform, false);
            var document = layer.AddComponent<UIDocument>();
            document.panelSettings = _settings;
            layer.SetActive(true);
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            var safe = UI.SafeArea.Create(root); // lane B11
            var card = _card = _cardInstance = new VisualElement { pickingMode = PickingMode.Ignore };
            card.style.position = Position.Absolute;
            card.style.left = Left;
            card.style.top = Top;
            card.style.width = Width;
            card.style.height = Height;
            card.style.paddingLeft = card.style.paddingRight = 5;
            card.style.backgroundColor = (Color)new Color32(18, 22, 29, 226);
            card.style.color = (Color)new Color32(241, 245, 250, 255);
            safe.Add(card);

            // The theme's default label margins and padding pushed the digits below the row and into
            // the plot. Without them the text fits, and the fixed, clipped row keeps it above the plot.
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.height = RowHeight;
            row.style.flexShrink = 0;
            row.style.overflow = Overflow.Hidden;
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexEnd;
            _readout = HeaderLabel(row, string.Empty, 14);
            _readout.style.unityFontStyleAndWeight = FontStyle.Bold;
            var unit = HeaderLabel(row, "FPS", 8);
            unit.style.marginLeft = 3;
            unit.style.color = (Color)new Color32(177, 187, 199, 255);
            card.Add(row);

            _vertices = new Vertex[Quads * 4];
            _indices = new ushort[Quads * 6];
            for (int q = 0; q < Quads; q++)
            {
                int i = q * 6;
                ushort v = (ushort)(q * 4);
                _indices[i] = v;
                _indices[i + 1] = (ushort)(v + 1);
                _indices[i + 2] = _indices[i + 3] = (ushort)(v + 2);
                _indices[i + 4] = (ushort)(v + 3);
                _indices[i + 5] = v;
            }
            _plot = new VisualElement { pickingMode = PickingMode.Ignore };
            _plot.style.height = PlotHeight;
            _plot.generateVisualContent += Draw;
            card.Add(_plot);
        }

        private static Label HeaderLabel(VisualElement row, string text, float size)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = size;
            label.style.marginTop = label.style.marginRight = label.style.marginBottom = label.style.marginLeft = 0;
            label.style.paddingTop = label.style.paddingRight = label.style.paddingBottom = label.style.paddingLeft = 0;
            row.Add(label);
            return label;
        }

        private void Draw(MeshGenerationContext context)
        {
#if !FFXU_RELEASE || UNITY_EDITOR
            if (_measure && Measuring)
            {
                long bytes = AllocCounter.TotalBytes();
                long ticks = System.Diagnostics.Stopwatch.GetTimestamp();
                DrawPlot(context);
                Record(bytes, ticks);
                return;
            }
#endif
            DrawPlot(context);
        }

#if !FFXU_RELEASE || UNITY_EDITOR
        private bool Measuring => _frames > 600 && _frames <= 900;

        private void Record(long bytes, long ticks)
        {
            _ticks += System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
            long allocated = AllocCounter.Since(bytes);
            if (allocated < 0) { _allocKnown = false; return; }
            _bytes += allocated;
            _maxBytes = Math.Max(_maxBytes, allocated);
        }
#endif

        private void DrawPlot(MeshGenerationContext context)
        {
            var rect = _plot!.contentRect;
            if (rect.width <= 0 || rect.height <= 0) return;
            var history = _overlay.History;
            int count = history.Stats.Count;
            var mesh = context.Allocate(_vertices.Length, _indices.Length);
            float dx = rect.width / FrameHistory.Capacity;
            float yPerMs = rect.height / PlotMaxMs;
            for (int i = 0; i < count; i++)
            {
                float ms = history[i];
                int slot = FrameHistory.Capacity - count + i;
                float height = Mathf.Clamp(ms * yPerMs, 0.5f, rect.height);
                Quad(slot, slot * dx, rect.height - height, (slot + 1) * dx, rect.height, BarColor(ms));
            }
            float y = rect.height - FastMs * yPerMs;
            Quad(FrameHistory.Capacity, 0, y, rect.width, y + .5f, Guide);
            y = rect.height - GoodMs * yPerMs;
            Quad(FrameHistory.Capacity + 1, 0, y, rect.width, y + .5f, Guide);
            // Slots before the first sample are zeroed, degenerate quads. Keeping the mesh
            // size fixed lets UI Toolkit copy both buffers in bulk, without per-index calls.
            mesh.SetAllVertices(_vertices);
            mesh.SetAllIndices(_indices);
        }

        private void Quad(int index, float l, float t, float r, float b, Color32 tint)
        {
            int i = index * 4;
            var v = new Vertex { tint = tint, position = new Vector3(l, t, Vertex.nearZ) };
            _vertices[i] = v;
            v.position.x = r; _vertices[i + 1] = v;
            v.position.y = b; _vertices[i + 2] = v;
            v.position.x = l; _vertices[i + 3] = v;
        }

        private void OnDisable()
        {
            IsShowing = false;
            if (_card != null) _card.style.display = DisplayStyle.None;
            if (ReferenceEquals(_cardInstance, _card)) _cardInstance = null;
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(_cardInstance, _card)) _cardInstance = null;
            if (_settings != null) Destroy(_settings);
        }
    }
}
