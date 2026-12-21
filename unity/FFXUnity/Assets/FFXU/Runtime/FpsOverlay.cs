#nullable enable
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    public sealed class FpsOverlay : MonoBehaviour
    {
        private readonly FrameHistory _history = new FrameHistory();
        internal FrameHistory History => _history;
        internal bool IsShowing => _visible;
        private PanelSettings? _settings;
        private VisualElement? _card, _plot;
        private Label? _readout;
        private double _nextText;
        private bool _visible, _live;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance is not { } host || GameSettings.Arg("shot") != null || GameSettings.Arg("bench") != null) return;
            var overlay = host.gameObject.AddComponent<FpsOverlay>();
            overlay._live = true;
            FpsHud.Install(overlay);
            // lane B44: F9's frame times in the debug launcher (~)
            DebugTools.LauncherEntries.Toggle("frame-times", "Frame times (F9)", "The last 240 frames: FPS, mean, p50, p99 and worst.",
                () => overlay._visible, _ => overlay.ToggleFrameTimes());
        }

        private void Update()
        {
            // Boot adds its own copy for no-game; the host's copy takes over when the game starts.
            if (_live != (GameHost.Instance?.Started == true)) return;
            _history.Add(Time.unscaledDeltaTime);
            var keys = Keyboard.current;
            bool shift = keys != null && (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed);
            if (!shift && FfxuKeys.PressedFree(GameHost.Instance, FfxuAction.FrameTimes)) ToggleFrameTimes();
            if (!_visible || _plot == null || _readout == null) return;
            DevPanelScale.Apply(_settings, Screen.width, Screen.height);
            _plot.MarkDirtyRepaint();
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextText) return;
            _nextText = now + .25;
            var s = _history.Stats;
            _readout.text = $"{s.Fps:F1} fps   ·   {s.Count} frames\nMean {s.Mean:F2}   P50 {s.P50:F2}   P99 {s.P99:F2}   Worst {s.Max:F2} ms";
            if (Effects.EffectsRuntime.Instance is { } effects)
                _readout.text += $"\nEffects {effects.EffectCpu.Mean:F3} ms · Cloth {effects.ClothCpu.Mean:F3} ms · "
                    + (effects.AllocatedBytes < 0 ? "allocation: not measurable in this build" : effects.AllocatedBytes + " B in last tick");
        }

        /// <summary>F9 (and the debug launcher's entry, lane B44): shows or hides the frame times.</summary>
        internal void ToggleFrameTimes()
        {
            _visible = !_visible;
            if (_visible && _card == null) CreatePanel();
            if (_card != null) _card.style.display = _visible ? DisplayStyle.Flex : DisplayStyle.None;
            _nextText = 0;
        }

        private void CreatePanel()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            DevPanelScale.Apply(_settings, Screen.width, Screen.height);
            _settings.sortingOrder = UI.PanelSortOrder.FpsOverlay;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("StateOverlayTheme");
            var layer = new GameObject("Frame-time panel");
            layer.SetActive(false);
            layer.transform.SetParent(transform, false);
            var doc = layer.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            layer.SetActive(true);
            var root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            var safe = UI.SafeArea.Create(root); // lane B11
            var card = _card = new VisualElement { pickingMode = PickingMode.Ignore };
            card.style.position = Position.Absolute;
            card.style.left = 12;
            card.style.top = 12;
            card.style.width = 420;
            card.style.paddingLeft = card.style.paddingRight = 10;
            card.style.paddingTop = card.style.paddingBottom = 8;
            card.style.backgroundColor = (Color)new Color32(25, 25, 25, 250);
            card.style.color = (Color)new Color32(233, 239, 244, 255);
            var title = new Label("FRAME TIME  /  F9") { pickingMode = PickingMode.Ignore };
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            card.Add(title);
            _readout = new Label { pickingMode = PickingMode.Ignore };
            card.Add(_readout);
            _plot = new VisualElement { pickingMode = PickingMode.Ignore };
            _plot.style.height = 104;
            _plot.generateVisualContent += Draw;
            card.Add(_plot);
            AxisLabel("10 ms  ·  100 fps", 10);
            AxisLabel("6.25 ms  ·  160 fps", 6.25f);
            card.Add(new Label("Oldest  →  Newest    ·    Plot capped at 16.7 ms") { pickingMode = PickingMode.Ignore });
            safe.Add(card);
        }

        private const float PlotMax = 16.7f, PlotHeight = 104;
        private static float HeightAt(float ms) => PlotHeight * (1 - Mathf.Clamp01(ms / PlotMax));

        private void AxisLabel(string text, float ms)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            label.style.top = HeightAt(ms) - 8;
            label.style.right = 0;
            label.style.fontSize = 10;
            _plot!.Add(label);
        }

        private void Draw(MeshGenerationContext context)
        {
            float width = _plot!.contentRect.width - 105;
            if (width <= 0) return;
            var p = context.painter2D;
            p.strokeColor = new Color32(115, 124, 134, 255);
            p.lineWidth = 1;
            p.BeginPath();
            Line(6.25f); Line(10);
            p.Stroke();
            int count = _history.Stats.Count;
            if (count < 2) return;
            p.strokeColor = new Color32(56, 146, 186, 255);
            p.lineWidth = 2;
            p.BeginPath();
            float dx = width / (FrameHistory.Capacity - 1);
            int first = FrameHistory.Capacity - count;
            p.MoveTo(new Vector2(first * dx, HeightAt(_history[0])));
            for (int i = 1; i < count; i++) p.LineTo(new Vector2((first + i) * dx, HeightAt(_history[i])));
            p.Stroke();

            void Line(float ms)
            {
                float y = HeightAt(ms);
                p.MoveTo(new Vector2(0, y));
                p.LineTo(new Vector2(width, y));
            }
        }

        private void OnDisable()
        {
            _visible = false;
            if (_card != null) _card.style.display = DisplayStyle.None;
        }
        private void OnDestroy() { if (_settings != null) Destroy(_settings); }
    }
}
