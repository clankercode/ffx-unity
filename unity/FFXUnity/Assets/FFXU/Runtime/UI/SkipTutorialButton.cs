// FFXU (lane B196, aeon-tutorial): lower-left "Skip tutorial" button while the game's story tutorial runs, plus End
// (the Skip a movie key) and L3, plus the default-on "Story tutorials: Skip" setting. All of them start the cutscene
// skip's tutorial path (CutsceneSkip), which ends the tutorial the way a player does; the game restores its own save.
#nullable enable
using FFXU.Api;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// "Skip tutorial": shown in the lower left (styled like <see cref="SkipFmvButton"/>) while the game's tutorial
    /// controller (menu slot 0x16, <see cref="CutsceneSkip.TutorialActive"/>) runs and no skip is under way. A click,
    /// End (<see cref="FfxuAction.SkipMovie"/>) or the pad's L3 calls <see cref="PauseView.SkipTutorial"/>. With
    /// <see cref="UserSettings.AutoSkipTutorials"/> on, each tutorial is skipped once as it opens (a cancel by the
    /// player's skip chord is respected: the same tutorial is not skipped again).
    /// </summary>
    [DefaultExecutionOrder(110)]
    public sealed class SkipTutorialButton : MonoBehaviour
    {
        internal const string LabelText = "Skip tutorial";
        /// <summary>Seconds the auto-skip keeps asking for a start (the controller's first updates may refuse it).</summary>
        internal const double AutoRetrySeconds = 20;

        /// <summary>For tests: overrides the auto-skip setting when non-null.</summary>
        internal static bool? ForcedAuto;

        internal static SkipTutorialButton? Instance { get; private set; }

        /// <summary>Pure visibility and auto-skip logic, free of Unity objects so EditMode tests reach every branch.</summary>
        internal sealed class Controller
        {
            private bool _wasActive;
            private bool _autoDone;
            private bool _autoWanted;
            private double _enteredAt;

            internal bool Visible { get; private set; }
            /// <summary>True once this tutorial entry has been skipped (or the auto-skip gave up).</summary>
            internal bool AutoDone => _autoDone;

            /// <summary>
            /// One frame. <paramref name="autoSetting"/> is read only on the frame the tutorial opens (it may allocate).
            /// Returns true when the auto-skip should ask for a start this frame.
            /// </summary>
            internal bool Tick(bool tutorialActive, bool skipping, bool uiBlocked, System.Func<bool>? autoSetting, double now)
            {
                if (!tutorialActive)
                {
                    _wasActive = false;
                    _autoDone = false;
                    _autoWanted = false;
                    Visible = false;
                    return false;
                }
                if (!_wasActive)
                {
                    _wasActive = true;
                    _autoDone = false;
                    _enteredAt = now;
                    _autoWanted = autoSetting != null && autoSetting();
                }
                if (skipping) _autoDone = true; // a skip runs (ours or the chord's): never start a second one
                Visible = !skipping && !uiBlocked;
                if (!_autoWanted || _autoDone || uiBlocked) return false;
                if (now - _enteredAt > AutoRetrySeconds) { _autoDone = true; return false; }
                return true;
            }

            /// <summary>The skip asked for by a press or the auto-skip started (or the tutorial ended).</summary>
            internal void Started() => _autoDone = true;
        }

        private static readonly System.Func<bool> AutoSettingGetter = AutoSetting;

        private readonly Controller _controller = new Controller();
        private PanelSettings? _settings;
        private FontAsset? _font;
        private Button? _button;
        private bool _visible;
        private bool _hovered;
        private bool _pressed;
        private Key _shownKey = Key.None;

        /// <summary>The button's label for the current Skip-a-movie binding (default: "Skip tutorial  (End / L3)").</summary>
        internal static string FormatLabel(Key key)
        {
            string name = key == Key.None ? "" : FfxuKeys.KeyName(key);
            return name.Length == 0 ? LabelText + "  (L3)" : LabelText + "  (" + name + " / L3)";
        }

        internal bool IsVisible => _visible;
        internal Controller State => _controller;
        internal int ClickCount { get; private set; }
        internal CutsceneSkip.TriggerResult LastResult { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null) return;
            new GameObject("FFXU Skip tutorial button").AddComponent<SkipTutorialButton>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        internal const double SphereMonitorGraceSeconds = 3.0;

        /// <summary>
        /// Lane B304: returns true when a tutorial was launched right out of a Sphere Monitor console, so
        /// auto-skip lets the player watch the tutorial they explicitly picked (manual Skip still works).
        /// </summary>
        internal static bool SuppressAutoSkipAfterMonitor(double now, double lastMonitorAt) =>
            now - lastMonitorAt < SphereMonitorGraceSeconds;

        /// <summary>
        /// The auto-skip decision for a tutorial that opens now: a forced value (tests, self-tests) wins; a tutorial
        /// opened within <see cref="SphereMonitorGraceSeconds"/> of a Sphere Monitor frame plays (the player picked
        /// it); otherwise the setting decides.
        /// </summary>
        internal static bool AutoSkipWanted(bool? forced, double now, double lastMonitorAt, bool setting)
        {
            if (forced.HasValue) return forced.Value;
            if (SuppressAutoSkipAfterMonitor(now, lastMonitorAt)) return false;
            return setting;
        }

        /// <summary>
        /// Review of lane B304: the Sphere Monitor stamp does not outlive the room. A room change, map load, battle,
        /// title screen or save load clears it, so a story tutorial that opens after one of those is skipped as the
        /// setting says even within the grace window.
        /// </summary>
        internal static bool MonitorStampResets(Snapshot? s) =>
            s == null || !s.Save.Valid || s.World.Battle || s.World.MapChange || s.World.MapLoading || s.World.SceneLoading;

        private static bool AutoSetting() =>
            AutoSkipWanted(ForcedAuto, Time.realtimeSinceStartupAsDouble, Arena.ArenaPage.LastSphereMonitorAt,
                UserSettings.Effective().AutoSkipTutorials);

        private void LateUpdate()
        {
            var host = GameHost.Instance;
            var s = host != null ? host.View.Current : null;
            var pause = Ui.Instance != null ? Ui.Instance.Pause : null;
            bool active = s != null && host!.Game != null && pause != null
                && (CutsceneSkip.TutorialActive(s) || CutsceneSkip.TutorialGridOpen(s));
            if (MonitorStampResets(s)) Arena.ArenaPage.LastSphereMonitorAt = Arena.ArenaPage.NoSphereMonitor;
            bool skipping = pause != null && pause.Skipping;
            bool blocked = active && UiBlocked();
            bool auto = _controller.Tick(active, skipping, blocked, AutoSettingGetter, Time.realtimeSinceStartupAsDouble);
            if (active && !skipping && !blocked)
            {
                bool pressed = auto
                    || FfxuKeys.PressedFree(host, FfxuAction.SkipMovie)
                    || FfxuKeys.PadPressedFree(host, Gamepad.current, FfxuKeys.PadLeftStick);
                if (pressed) Skip();
            }
            bool show = _controller.Visible;
            if (!show && !_visible) return;
            if (show && _button == null) CreatePanel();
            if (_button != null && show)
            {
                Key key = FfxuKeys.KeyOf(FfxuAction.SkipMovie);
                if (key != _shownKey)
                {
                    _shownKey = key;
                    _button.text = FormatLabel(key);
                }
            }
            if (_settings != null)
            {
                SafeArea.SyncReference(_settings);
                float scale = InterfaceScale.Current;
                if (Mathf.Abs(_settings.scale - scale) > 0.001f) _settings.scale = scale;
            }
            SetVisible(show);
        }

        /// <summary>Starts the tutorial skip now (button, End, L3, auto-skip). Returns what the skip did.</summary>
        internal CutsceneSkip.TriggerResult Skip()
        {
            var host = GameHost.Instance;
            var pause = Ui.Instance != null ? Ui.Instance.Pause : null;
            if (host == null || host.Game == null || pause == null) return LastResult = CutsceneSkip.TriggerResult.Ignored;
            LastResult = pause.SkipTutorial(host, host.Game);
            if (LastResult == CutsceneSkip.TriggerResult.Started) _controller.Started();
            return LastResult;
        }

        private static bool UiBlocked()
        {
            var ui = Ui.Instance;
            if (ui != null && (ui.Pause is { Blocking: true } || ui.NameEntry is { Open: true }
                || ui.OwnedSaveKind != 0 || ui.SavesPageOpen))
                return true;
            if (StateOverlay.FullOpen || RoomMap.MapView.Active) return true;
            if (GameHost.Instance is { Captured: true }) return true;
            return false;
        }

        private void CreatePanel()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = SafeArea.Reference(Screen.width, Screen.height);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.scale = InterfaceScale.Current;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = PanelSortOrder.SkipTutorial; // above Ui (the field menu pages the tutorial draws on)

            var document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = _settings;
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1;

            var font = Resources.Load<Font>("Lato-Regular");
            if (font != null)
            {
                _font = FontAsset.CreateFontAsset(font);
                if (_font != null)
                    root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
            }

            _shownKey = FfxuKeys.KeyOf(FfxuAction.SkipMovie);
            var button = new Button
            {
                name = "skip-tutorial-button",
                text = FormatLabel(_shownKey),
                focusable = false,
                pickingMode = PickingMode.Position,
                usageHints = UsageHints.DynamicColor,
            };
            button.style.position = Position.Absolute;
            button.style.left = 24;
            button.style.bottom = 24;
            button.style.marginLeft = button.style.marginRight = button.style.marginTop = button.style.marginBottom = 0;
            button.style.paddingLeft = button.style.paddingRight = 18;
            button.style.paddingTop = button.style.paddingBottom = 9;
            button.style.fontSize = 18;
            button.style.unityFontStyleAndWeight = FontStyle.Bold;
            button.style.unityTextAlign = TextAnchor.MiddleCenter;
            button.style.borderTopWidth = button.style.borderBottomWidth =
                button.style.borderLeftWidth = button.style.borderRightWidth = 1;
            button.style.borderTopLeftRadius = button.style.borderTopRightRadius =
                button.style.borderBottomLeftRadius = button.style.borderBottomRightRadius = 4;
            button.style.display = DisplayStyle.None;

            button.RegisterCallback<PointerEnterEvent>(_ => { _hovered = true; ApplyStyle(); });
            button.RegisterCallback<PointerLeaveEvent>(_ => { _hovered = false; _pressed = false; ApplyStyle(); });
            button.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                _pressed = true;
                ApplyStyle();
                GameInput.BlockHeldInput();
                e.StopPropagation();
            });
            button.RegisterCallback<PointerUpEvent>(e =>
            {
                if (e.button != 0) return;
                _pressed = false;
                ApplyStyle();
            });
            button.RegisterCallback<ClickEvent>(e =>
            {
                ClickCount++;
                if (_visible) Skip();
                e.StopPropagation();
            });

            _button = button;
            ApplyStyle();
            SafeArea.Create(root).Add(button);
        }

        private void SetVisible(bool show)
        {
            if (_visible == show) return;
            _visible = show;
            if (!show)
            {
                _hovered = false;
                _pressed = false;
                ApplyStyle();
            }
            if (_button != null)
                _button.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void ApplyStyle()
        {
            if (_button == null) return;
            Color bg = _pressed ? SkipFmvButton.PressedBg : _hovered ? SkipFmvButton.HoverBg : SkipFmvButton.NormalBg;
            Color border = (_pressed || _hovered) ? SkipFmvButton.HoverBorder : SkipFmvButton.NormalBorder;
            Color text = (_pressed || _hovered) ? SkipFmvButton.HoverText : SkipFmvButton.NormalText;
            _button.style.backgroundColor = bg;
            _button.style.borderTopColor = _button.style.borderBottomColor =
                _button.style.borderLeftColor = _button.style.borderRightColor = border;
            _button.style.color = text;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_font != null) { Destroy(_font); _font = null; }
            if (_settings != null) { Destroy(_settings); _settings = null; }
        }
    }
}
