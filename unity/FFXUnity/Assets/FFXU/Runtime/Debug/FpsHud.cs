#nullable enable
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using FFXU.Runtime.Allocation;

namespace FFXU.Runtime
{
    /// <summary>Compact FPS card with a ticks/s tab: the header tabs and the plot take clicks (B408), everything
    /// else stays non-interactive.</summary>
    [DefaultExecutionOrder(10)] // After FpsOverlay records the frame and handles F9.
    public sealed class FpsHud : MonoBehaviour
    {
        private const int Quads = FrameHistory.Capacity + 2;
        private const float FastMs = 6.25f, GoodMs = 10f, PlotMaxMs = 20f;
        /// <summary>Plot tops: frame rates to 160 fps (the Fast guide), ticks/s to ×4's expected 120.</summary>
        private const float PlotMaxFps = 160f, PlotMaxTicks = 120f;
        // The card, in the 1280×720 reference units every UI panel here shares.
        private const float Left = 8, Top = 8, Width = 107, Height = 32, RowHeight = 17, PlotHeight = 12;
        /// <summary>Where the card ends; BoosterView moves its badges below it.</summary>
        internal const float BottomRef = Top + Height;
        private static readonly Color32 Fast = new Color32(112, 223, 161, 255);
        private static readonly Color32 Good = new Color32(255, 208, 103, 255);
        private static readonly Color32 Slow = new Color32(255, 113, 108, 255);
        private static readonly Color32 Guide = new Color32(154, 163, 174, 95);
        private static readonly Color32 TabActive = new Color32(241, 245, 250, 255);
        private static readonly Color32 TabIdle = new Color32(122, 130, 141, 255);

        internal const string UnitFps = "FPS", UnitMs = "MS", UnitTicks = "TK/S", UnitMsPerTick = "MS/TK";

        /// <summary>Which measure the card shows (B408): the FPS rates or the game's ticks per second.</summary>
        internal enum HudTab { Fps, Ticks }
        /// <summary>A tab's two views: the rate (FPS, ticks/s) or its time (ms per frame, ms per tick).</summary>
        internal enum HudView { Rate, Time }

        // The player's two choices live for the session: not reset with the HUD's visibility (a domain reload
        // starts fresh, which is what "for the session" means here; no saved setting, per the brief).
        private static HudTab _tab = HudTab.Fps;
        private static readonly HudView[] _views = { HudView.Rate, HudView.Rate };
        private static int _choiceVersion;
        internal static HudTab Tab => _tab;
        internal static HudView ViewOf(HudTab tab) => _views[(int)tab];
        /// <summary>Rises at every click the card takes: the header redraws when it changes.</summary>
        internal static int ChoiceVersion => _choiceVersion;
        /// <summary>Switches what the card measures; the header redraws it on its next frame.</summary>
        internal static void SelectTab(HudTab tab)
        {
            if (_tab == tab) return;
            _tab = tab;
            _choiceVersion++;
        }
        /// <summary>Clicking the plot swaps the active tab's view: FPS ↔ frame time, ticks/s ↔ ms per tick.</summary>
        internal static void SwapView()
        {
            _views[(int)_tab] = _views[(int)_tab] == HudView.Rate ? HudView.Time : HudView.Rate;
            _choiceVersion++;
        }

        /// <summary>A test seam (FpsTicksTests): both choices back to their defaults, like a fresh session.</summary>
        internal static void ResetChoices()
        {
            _tab = HudTab.Fps;
            _views[0] = _views[1] = HudView.Rate;
            _choiceVersion++;
        }

        private static bool _automated, _requested;
        internal static bool IsShowing { get; private set; }
        /// <summary>Lane B349: the live FPS card element for shared HUD keep-out avoidance (null when hidden).</summary>
        internal static VisualElement? CardElement => IsShowing ? _cardInstance : null;
        private static VisualElement? _cardInstance;
        // The pickable parts, for ClaimsPress (the poll and click-to-move check it before the UI's events run).
        private static VisualElement? _plotInstance, _tabFpsInstance, _tabTicksInstance;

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
        private Label? _readout, _unit, _tabFps, _tabTicks;
        private readonly TickMeter _tickMeter = new();
        private float _expectedTicks; // the running speed's expected ticks/s, for the plot's guide and colours
        // Whether the last reading found the game paused: a pause or a resume restarts the open window.
        private bool _wasPaused;
        private double _nextPlot, _nextText;
        private int _lastChoiceVersion = -1;
        private int _lastKey = -1;
        private string? _lastUnit;
        private Vertex[] _vertices = null!;
        private ushort[] _indices = null!;
#if !FFXU_RELEASE || UNITY_EDITOR
        // Opt-in player probe: samples only HUD-owned main-thread work, not world/UI rendering.
        private bool _measure;
        private int _frames;
        private long _ticks, _bytes, _maxBytes;
        private bool _allocKnown = true;
#endif

        /// <summary>Start of the session. Not named Reset: that is an editor message, and Unity tried to send it to
        /// this static method whenever a test added the component (an error in the log).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Initialize()
        {
            var args = Environment.GetCommandLineArgs();
            _automated = Application.isBatchMode || IsAutomated(args);
            _requested = !_automated && WantsCard(BuildFlavor.IsDev, args);
            IsShowing = false;
        }

        /// <summary>
        /// Whether the card starts shown: the session's wish (<see cref="InitialVisibility"/>: the dev default or
        /// <c>--fps</c>/<c>--no-fps</c>), or a <c>--fps-card=</c> preset, which <c>--no-fps</c> still overrides.
        /// </summary>
        internal static bool WantsCard(bool dev, string[] args)
        {
            // Read the preset first: `dev || ApplyPreset(args)` skipped it in every dev build.
            bool preset = ApplyPreset(args);
            return InitialVisibility(dev || preset, args);
        }

        /// <summary>
        /// <c>--fps-card=[fps|ticks][,rate|time]</c> names the tab and view the card opens on (the tab first, then
        /// its view), for screenshots and checks that cannot click. The last one on the command line wins.
        /// </summary>
        internal static bool ApplyPreset(string[] args)
        {
            const string prefix = "--fps-card=";
            for (int i = args.Length - 1; i > 0; i--)
            {
                if (!args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                ApplyPreset(args[i].Substring(prefix.Length));
                return true;
            }
            return false;
        }

        /// <summary>Sets what a <c>--fps-card=</c> value names; a word it does not know changes nothing.</summary>
        internal static void ApplyPreset(string value)
        {
            foreach (string word in value.Split(','))
            {
                switch (word.Trim().ToLowerInvariant())
                {
                    case "fps": _tab = HudTab.Fps; break;
                    case "ticks": _tab = HudTab.Ticks; break;
                    case "rate": _views[(int)_tab] = HudView.Rate; break;
                    case "time": _views[(int)_tab] = HudView.Time; break;
                }
            }
            _choiceVersion++;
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

        private static class MsTextCache
        {
            internal static readonly string[] Values = Create();
            private static string[] Create()
            {
                var values = new string[1000];
                for (int i = 0; i < values.Length; i++)
                    values[i] = (i / 10f).ToString("F1", CultureInfo.InvariantCulture);
                return values;
            }
        }

        public static string FpsText(int fps) => TextCache.Values[Mathf.Clamp(fps, 0, 999)];

        /// <summary>A time in whole tenths of a ms ("6.9"), from the same kind of cached table (B408).</summary>
        public static string MsText(int tenths) => MsTextCache.Values[Mathf.Clamp(tenths, 0, 999)];

        private static int MsKey(float ms) =>
            Mathf.RoundToInt(Mathf.Clamp(ms, 0f, 99.9f) * 10f);

        public static Color32 BarColor(float ms) => ms <= FastMs ? Fast : ms <= GoodMs ? Good : Slow;

        /// <summary>
        /// Ticks per second as whole ms per tick, two digits at most (review of B408): tenths ("33.3") push the
        /// TK/S tab off the 107-wide card. No rate reads as the clamp, 99.
        /// </summary>
        internal static int TickMsKey(float ticksPerSecond) =>
            Mathf.Clamp(Mathf.RoundToInt(ticksPerSecond > 0.01f ? 1000f / ticksPerSecond : 999.9f), 0, 99);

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
                if (show)
                {
                    // Fresh showing: the tick history across the hidden gap would plot a false rate.
                    _tickMeter.Reset();
                    _lastChoiceVersion = -1;
                    _lastKey = -1;
                    _lastUnit = null;
                }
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
            var game = GameHost.Instance?.Game;
            if (game != null) Feed(_tickMeter, game.SnapshotTick, now, game.IsPaused, _expectedTicks, ref _wasPaused);
            // The plot is only ~145 px wide at 1080p. Keep all 240 samples,
            // but don't rebuild the mesh on every high-refresh display frame.
            if (now >= _nextPlot)
            {
                _nextPlot = now + 1.0 / 60;
                _plot!.MarkDirtyRepaint();
            }
            // The numbers refresh 4 times a second; a click on a tab or on the plot shows on the next frame.
            if (now < _nextText && _lastChoiceVersion == _choiceVersion) return;
            _nextText = now + .25;
            _expectedTicks = game != null ? TickMath.ExpectedRate((float)game.RunningSpeed) : 0f;
            UpdateHeader(_overlay.History.FpsOver(.5f));
        }

        /// <summary>
        /// One display frame's reading for the tick plot: the counter (a cheap read, no parse). The game's running
        /// speed keeps its value while the game is paused, so the HUD itself tells the meter that a paused game
        /// expects no ticks, and ends the open window at each pause and resume: no bar spans the change. Review
        /// seam for FpsTicksTests; the HUD's only path into its <see cref="TickMeter"/>.
        /// </summary>
        internal static void Feed(TickMeter meter, long ticks, double time, bool paused, float expectedRunning,
            ref bool wasPaused)
        {
            if (paused != wasPaused) meter.RestartWindow();
            wasPaused = paused;
            meter.Sample(ticks, time, paused ? 0f : expectedRunning);
        }

        /// <summary>The colour of the meter's sample <paramref name="i"/>: its rate against the ticks/s it was
        /// expected to run at.</summary>
        internal static Color32 BarColorFor(TickMeter meter, int i) =>
            TickMath.BarColor(meter[i], meter.ExpectedAt(i));

        private void UpdateHeader(float fps)
        {
            if (_lastChoiceVersion != _choiceVersion)
            {
                _lastChoiceVersion = _choiceVersion;
                SyncTabColors(_tabFps, _tabTicks);
                _lastKey = -1;
            }
            bool tickTab = _tab == HudTab.Ticks, rate = ViewOf(_tab) == HudView.Rate;
            int key;
            string unit;
            if (tickTab)
            {
                float rateOver = _tickMeter.RateOver(.5f);
                if (rate) { key = Mathf.RoundToInt(Mathf.Min(999f, rateOver)); unit = UnitTicks; }
                else
                {
                    key = TickMsKey(rateOver);
                    unit = UnitMsPerTick;
                }
            }
            else
            {
                if (rate) { key = Mathf.RoundToInt(Mathf.Min(999f, fps)); unit = UnitFps; }
                else { key = MsKey(fps > 0.01f ? 1000f / fps : 999.9f); unit = UnitMs; }
            }
            if (key == _lastKey && unit == _lastUnit) return;
            _lastKey = key;
            _lastUnit = unit;
            _readout!.text = rate || tickTab ? FpsText(key) : MsText(key); // whole tick time, tenths of frame time
            _unit!.text = unit;
        }

        private static void SyncTabColors(Label tabFps, Label tabTicks)
        {
            tabFps.style.color = (Color)(_tab == HudTab.Fps ? TabActive : TabIdle);
            tabTicks.style.color = (Color)(_tab == HudTab.Ticks ? TabActive : TabIdle);
        }

        private void CreatePanel()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = UI.SafeArea.Reference(Screen.width, Screen.height);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.sortingOrder = FFXU.Runtime.UI.PanelSortOrder.FpsHud;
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
            var parts = BuildCard();
            _card = _cardInstance = parts.Root;
            _plot = _plotInstance = parts.Plot;
            _readout = parts.Readout;
            _unit = parts.Unit;
            _tabFpsInstance = parts.TabFps;
            _tabTicksInstance = parts.TabTicks;
            _tabFps = parts.TabFps;
            _tabTicks = parts.TabTicks;
            safe.Add(parts.Root);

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
            _plot.generateVisualContent += Draw;
        }

        /// <summary>The card's elements, as <see cref="BuildCard"/> makes them (for the HUD, or for a test).</summary>
        internal sealed class CardParts
        {
            internal VisualElement Root = null!, Row = null!, Plot = null!;
            internal Label Readout = null!, Unit = null!, TabFps = null!, TabTicks = null!;
        }

        /// <summary>
        /// Builds the card, unattached: 107×32 reference units, a 17-high header row (the readout, its unit, then the
        /// two tabs at its right) over the 12-high plot. Everything is non-pickable but the tabs and the plot.
        /// </summary>
        internal static CardParts BuildCard()
        {
            var parts = new CardParts();
            var card = parts.Root = new VisualElement { pickingMode = PickingMode.Ignore };
            card.style.position = Position.Absolute;
            card.style.left = Left;
            card.style.top = Top;
            card.style.width = Width;
            card.style.height = Height;
            card.style.paddingLeft = card.style.paddingRight = 5;
            card.style.backgroundColor = (Color)new Color32(18, 22, 29, 226);
            card.style.color = (Color)new Color32(241, 245, 250, 255);

            // The theme's default label margins and padding pushed the digits below the row and into the
            // plot. Without them the text fits, and the fixed, clipped row keeps it above the plot.
            var row = parts.Row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.height = RowHeight;
            row.style.flexShrink = 0;
            row.style.overflow = Overflow.Hidden;
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexEnd;
            parts.Readout = HeaderLabel(row, string.Empty, 14);
            parts.Readout.style.unityFontStyleAndWeight = FontStyle.Bold;
            parts.Unit = HeaderLabel(row, "FPS", 8);
            parts.Unit.style.marginLeft = 3;
            parts.Unit.style.color = (Color)new Color32(177, 187, 199, 255);
            var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
            spacer.style.flexGrow = 1f;
            row.Add(spacer);
            // The tabs (B408): minimal text, the active one bright; a click switches what the card measures.
            parts.TabFps = HeaderLabel(row, "FPS", 8);
            parts.TabFps.style.marginLeft = 4;
            MakeClickable(parts.TabFps, () => SelectTab(HudTab.Fps));
            parts.TabTicks = HeaderLabel(row, "TK/S", 8);
            parts.TabTicks.style.marginLeft = 4;
            MakeClickable(parts.TabTicks, () => SelectTab(HudTab.Ticks));
            SyncTabColors(parts.TabFps, parts.TabTicks);
            card.Add(row);

            parts.Plot = new VisualElement { pickingMode = PickingMode.Ignore };
            parts.Plot.style.height = PlotHeight;
            // B408: the plot takes a left click to swap the active tab's view (rate ↔ time).
            MakeClickable(parts.Plot, SwapView);
            card.Add(parts.Plot);
            return parts;
        }

        /// <summary>
        /// For the game's mouse poll and click-to-move (both run before the UI's events): a left press at this
        /// screen point (Input System coordinates, y up) is on the card's tabs or plot, so it is the card's click
        /// and never reaches them.
        /// </summary>
        internal static bool ClaimsPress(Vector2 screenPos)
        {
            if (!IsShowing || _plotInstance == null || _plotInstance.panel is not { } panel) return false;
            var at = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPos.x, Screen.height - screenPos.y));
            return ClaimsAt(at);
        }

        /// <summary>
        /// Whether a point of the card's panel space is on its tabs or plot, whichever card is attached (the pickable
        /// parts; the readout and the unit are not, so a press there stays the game's, as the whole card was).
        /// </summary>
        internal static bool ClaimsAt(Vector2 panelPoint) =>
            _plotInstance?.worldBound.Contains(panelPoint) == true
            || _tabFpsInstance?.worldBound.Contains(panelPoint) == true
            || _tabTicksInstance?.worldBound.Contains(panelPoint) == true;

        /// <summary>Tests: the card whose tabs and plot <see cref="ClaimsAt"/> answers for (null: none).</summary>
        internal static void AttachForTest(FpsHud.CardParts? parts)
        {
            _plotInstance = parts?.Plot;
            _tabFpsInstance = parts?.TabFps;
            _tabTicksInstance = parts?.TabTicks;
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

        /// <summary>The card's one interactive element kind: a left press is ours (withheld from the game and
        /// click-to-move) and runs <paramref name="clicked"/>; only the tabs and the plot get this.</summary>
        private static void MakeClickable(VisualElement element, Action clicked)
        {
            element.pickingMode = PickingMode.Position;
            element.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                GameInput.WithholdMouseButton(0);
                clicked();
                e.StopPropagation();
            });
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
            bool tickTab = _tab == HudTab.Ticks, rate = ViewOf(_tab) == HudView.Rate;
            var history = _overlay.History;
            int count = tickTab ? _tickMeter.Count : history.Stats.Count;
            var mesh = context.Allocate(_vertices.Length, _indices.Length);
            float dx = rect.width / FrameHistory.Capacity;
            for (int i = 0; i < count; i++)
            {
                int slot = FrameHistory.Capacity - count + i;
                float height; Color32 color;
                if (tickTab)
                {
                    float r = _tickMeter[i];
                    color = BarColorFor(_tickMeter, i);
                    height = rate
                        ? Mathf.Clamp(r / PlotMaxTicks * rect.height, 0.5f, rect.height)
                        : Mathf.Clamp(r > 0.01f ? 1000f / r / (2f * ExpectedTickMs()) * rect.height : rect.height,
                            0.5f, rect.height);
                }
                else
                {
                    float ms = history[i];
                    color = BarColor(ms);
                    height = rate
                        ? Mathf.Clamp(1000f / ms / PlotMaxFps * rect.height, 0.5f, rect.height)
                        : Mathf.Clamp(ms / PlotMaxMs * rect.height, 0.5f, rect.height);
                }
                Quad(slot, slot * dx, rect.height - height, (slot + 1) * dx, rect.height, color);
            }
            float g1, g2; // guide lines, as fractions of the plot height from its bottom
            if (!tickTab)
            {
                if (rate) { g1 = 1f; g2 = 1000f / GoodMs / PlotMaxFps; } // FastMs is the plot top (160 fps)
                else { g1 = FastMs / PlotMaxMs; g2 = GoodMs / PlotMaxMs; }
            }
            else
            {
                g1 = rate ? Mathf.Clamp01(_expectedTicks / PlotMaxTicks) : .5f; // the time view's top is 2× expected
                g2 = g1;
            }
            float y = rect.height - g1 * rect.height;
            Quad(FrameHistory.Capacity, 0, y, rect.width, y + .5f, Guide);
            y = rect.height - g2 * rect.height;
            Quad(FrameHistory.Capacity + 1, 0, y, rect.width, y + .5f, Guide);
            // Slots before the first sample are zeroed, degenerate quads. Keeping the mesh
            // size fixed lets UI Toolkit copy both buffers in bulk, without per-index calls.
            mesh.SetAllVertices(_vertices);
            mesh.SetAllIndices(_indices);
        }

        private float ExpectedTickMs() => _expectedTicks > .5f ? 1000f / _expectedTicks : 1000f / 30f;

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
            _plotInstance = _tabFpsInstance = _tabTicksInstance = null;
            if (_settings != null) Destroy(_settings);
        }
    }
}
