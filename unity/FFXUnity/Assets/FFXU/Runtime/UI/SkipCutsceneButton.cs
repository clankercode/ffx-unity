// FFXU (lane B344, cutscene-skip-fast): lower-left "Skip cutscene" button over in-engine cutscenes (like Skip FMV).
#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Shows a "Skip cutscene" button in the lower left, styled like <see cref="SkipFmvButton"/>, over an in-engine
    /// cutscene that has run <see cref="Controller.MinSceneSeconds"/> (4 s): only while the mouse moves, hidden again
    /// after the same idle delay as Skip FMV. A click starts the same skip as Ctrl+Shift+Right
    /// (<see cref="PauseView.TriggerCutsceneSkip"/>). Never shown while a movie plays (Skip FMV's place), while the
    /// tutorial's "Skip tutorial" button is up, while a skip already runs, or where the skip itself would refuse to
    /// start (a choice, a menu, a battle, the pause; <see cref="CutsceneSkip.CanStartInEngine"/>). Settings: Graphics ›
    /// Movies › "Skip cutscene button" (<see cref="UserSettings.SkipCutsceneButton"/>), <c>--skip-cutscene-button=on|off</c>.
    /// Stays in C#: it is one more lower-left Skip button beside two C# ones and drives the C# skip controller.
    /// </summary>
    [DefaultExecutionOrder(110)]
    public sealed class SkipCutsceneButton : MonoBehaviour
    {
        internal const string LabelText = "Skip cutscene";
        private const float PointerMoveEpsilonSqr = 0.25f;

        private static readonly string? CommandLineArg = GameSettings.Arg("skip-cutscene-button");

        /// <summary>For tests: overrides the setting and command line when non-null.</summary>
        internal static bool? ForcedEnabled;

        internal static SkipCutsceneButton? Instance { get; private set; }

        /// <summary><c>--skip-cutscene-button=on|off</c> overrides <see cref="UserSettings.SkipCutsceneButton"/>.</summary>
        internal static bool SettingEnabled(bool saved, string? arg) =>
            arg != null ? UserSettings.Switch(arg, saved) : saved;

        internal static bool Enabled => ForcedEnabled ?? SettingEnabled(UserSettings.Current.SkipCutsceneButton, CommandLineArg);

        /// <summary>
        /// True while an in-engine cutscene runs that the skip could start on: the scene's own rule
        /// (<see cref="CutsceneSkip.CanStartInEngine"/>) with no movie, nothing of FFXU's over it, no tutorial (its own
        /// button), no map change or scene load.
        /// </summary>
        internal static bool InEngineCutscene(Snapshot? s, bool movieActive, bool uiBlocked, int minigame = 0) =>
            s != null
            && !s.World.MapChange && !s.World.SceneLoading
            && !CutsceneSkip.TutorialActive(s) && !CutsceneSkip.TutorialGridOpen(s)
            && CutsceneSkip.CanStartInEngine(s, movieActive, uiBlocked, minigame);

        /// <summary>Pure visibility and click logic, free of Unity objects so EditMode tests reach every branch.</summary>
        internal sealed class Controller
        {
            /// <summary>Seconds an in-engine cutscene must have run before the button may show (owner report 1542).</summary>
            internal const double MinSceneSeconds = 4.0;
            internal const double IdleHideSeconds = SkipFmvButton.Controller.IdleHideSeconds;
            /// <summary>
            /// Seconds the scene may look interrupted (a choice opening and closing, a frame of control) before its 4 s
            /// clock starts again: one blink is the same cutscene.
            /// </summary>
            internal const double GapSeconds = 0.5;

            private bool _inScene;
            private double _sceneSince;
            private double _sceneLastSeen;
            private bool _seenMove;
            private double _lastMoveAt;

            internal bool Visible { get; private set; }

            /// <summary>
            /// One frame. <paramref name="cutscene"/>: an in-engine cutscene the skip could start on (see
            /// <see cref="InEngineCutscene"/>); <paramref name="otherSkipShown"/>: the Skip FMV or Skip tutorial button
            /// is up (or a movie plays); <paramref name="skipping"/>: a skip already runs.
            /// </summary>
            internal bool Tick(bool cutscene, bool settingEnabled, bool otherSkipShown, bool skipping, bool pointerMoved, double now)
            {
                if (cutscene)
                {
                    if (!_inScene || now - _sceneLastSeen > GapSeconds)
                    {
                        _sceneSince = now;
                        if (!_inScene) _seenMove = false;
                    }
                    _inScene = true;
                    _sceneLastSeen = now;
                }
                else if (_inScene && now - _sceneLastSeen > GapSeconds)
                {
                    _inScene = false;
                    _seenMove = false;
                }
                if (pointerMoved)
                {
                    _seenMove = true;
                    _lastMoveAt = now;
                }
                Visible = cutscene && settingEnabled && !otherSkipShown && !skipping
                    && now - _sceneSince >= MinSceneSeconds
                    && _seenMove && now - _lastMoveAt < IdleHideSeconds;
                return Visible;
            }

            /// <summary>A click: starts the skip only while the button shows (and the scene still allows it).</summary>
            internal bool Click(bool cutscene, bool settingEnabled, bool otherSkipShown, bool skipping, double now, Func<bool>? skip)
            {
                if (!Visible || !cutscene || !settingEnabled || otherSkipShown || skipping) return false;
                _lastMoveAt = now;
                return skip != null && skip();
            }
        }

        private readonly Controller _controller = new Controller();
        private PanelSettings? _settings;
        private FontAsset? _font;
        private Button? _button;
        private bool _visible;
        private bool _hovered;
        private bool _pressed;
        private bool _hasLastPointer;
        private Vector2 _lastPointer;

        internal bool IsVisible => _visible;
        internal int ClickCount { get; private set; }
        internal bool LastClickAccepted { get; private set; }
        internal Button? ButtonElement => _button;
        internal Controller State => _controller;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null) return;
            new GameObject("FFXU Skip cutscene button").AddComponent<SkipCutsceneButton>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        private void LateUpdate()
        {
            if (Logging) MoveProbeMouse();
            bool cutscene = ReadCutscene(out bool otherSkipShown, out bool skipping);
            bool enabled = Enabled;
            bool moved = PollPointerMoved(cutscene && enabled);
            bool show = _controller.Tick(cutscene, enabled, otherSkipShown, skipping, moved, Time.realtimeSinceStartupAsDouble);
            if (!show && !_visible)
            {
                if (Logging) LogState(cutscene, otherSkipShown, skipping, Time.realtimeSinceStartupAsDouble);
                return;
            }
            if (show && _button == null) CreatePanel();
            if (_settings != null)
            {
                SafeArea.SyncReference(_settings);
                float scale = InterfaceScale.Current;
                if (Mathf.Abs(_settings.scale - scale) > 0.001f) _settings.scale = scale;
            }
            SetVisible(show);
            if (Logging) LogState(cutscene, otherSkipShown, skipping, Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>
        /// Lane B385: <c>--skip-button-log</c> (a developer run) logs the button's state once a second
        /// (<c>ffx skip-button: visible .. scene .. map .. mg ..</c>, the mini-game marker's reason last) and keeps a
        /// mouse of its own moving, so an unattended
        /// run shows the button wherever the scene rule lets it (<c>--selftest-blitz --blitz-skip-button</c> holds the
        /// half-time screens for it).
        /// </summary>
        private static readonly bool Logging = GameSettings.Flag("skip-button-log");
        private Mouse? _probeMouse;
        private bool _probeFlip;
        private double _nextLogAt = -1;

        /// <summary>Lane B385: a second mouse, current from here on, moves two pixels to and fro every frame.</summary>
        private void MoveProbeMouse()
        {
            if (_probeMouse == null)
            {
                _probeMouse = InputSystem.AddDevice<Mouse>();
                _probeMouse.MakeCurrent();
            }
            _probeFlip = !_probeFlip;
            InputSystem.QueueStateEvent(_probeMouse, new MouseState
            {
                position = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f),
                delta = new Vector2(_probeFlip ? 2f : -2f, 0f),
            });
        }

        private void LogState(bool cutscene, bool otherSkipShown, bool skipping, double now)
        {
            if (now < _nextLogAt) return;
            _nextLogAt = now + 1;
            var host = GameHost.Instance;
            var s = host != null ? host.View.Current : null;
            var game = host != null ? host.Game : null;
            int minigame = MinigameReason(game);
            Debug.Log(s == null
                ? "ffx skip-button: visible False scene False (no snapshot)"
                : $"ffx skip-button: visible {_visible} scene {cutscene} map {s.World.Map} event {s.World.Event}"
                    + $" ctl {s.World.PlayerControl} mask 0x{s.Menus.MainMask:x} msgs {s.Messages.Count}"
                    + $" choice {CutsceneSkip.HasChoice(s)} menu {CutsceneSkip.HasBlockingMenu(s)}"
                    + $" otherSkip {otherSkipShown} skipping {skipping} mg {minigame}");
        }

        /// <summary>
        /// Lane B385: the native mini-game marker of the newest update (<see cref="FfxGame.MinigameState"/>, the reason
        /// in the low byte), 0 while no game runs. The skip's callers hand it to <see cref="CutsceneSkip"/>: a
        /// mini-game's loop is not a cutscene, even where the player has no control (<see cref="CutsceneSkip.MinigameLoop"/>).
        /// </summary>
        internal static int MinigameReason(FfxGame? game) =>
            game != null && game.IsRunning ? (int)(game.MinigameState() & 0xff) : 0;

        /// <summary>The frame's inputs: an in-engine cutscene the skip could start on, another Skip button (or a movie)
        /// up in the same corner, a skip already running.</summary>
        private static bool ReadCutscene(out bool otherSkipShown, out bool skipping)
        {
            var host = GameHost.Instance;
            var ui = Ui.Instance;
            var pause = ui != null ? ui.Pause : null;
            bool movieActive = Media.MovieView.Instance is { IsActive: true };
            otherSkipShown = movieActive
                || SkipFmvButton.Instance is { IsVisible: true }
                || SkipTutorialButton.Instance is { IsVisible: true };
            skipping = pause != null && pause.Skipping;
            if (host == null || host.Game == null || pause == null || !pause.Warm) return false;
            return InEngineCutscene(host.View.Current, movieActive, UiBlocked(host, ui!), MinigameReason(host.Game));
        }

        /// <summary>The skip's own refusals (<c>PauseView.TriggerCutsceneSkip</c>) and every FFXU screen over the game.</summary>
        private static bool UiBlocked(GameHost host, Ui ui)
        {
            if (ui.Pause is { Blocking: true } || ui.NameEntry is { Open: true } || ui.OwnedSaveKind != 0 || ui.SavesPageOpen)
                return true;
            if (StateOverlay.FullOpen || RoomMap.MapView.Active) return true;
            if (host.Captured || PcMenuRouting.Claimed) return true;
            if (host.Game is { } game && game.SaveScreen != 0) return true;
            return ui.Cloister?.SkipActive == true;
        }

        private bool PollPointerMoved(bool track)
        {
            if (!track)
            {
                _hasLastPointer = false;
                return false;
            }
            var mouse = Mouse.current;
            if (mouse == null) return false;
            Vector2 delta = mouse.delta.ReadValue();
            Vector2 position = mouse.position.ReadValue();
            if (!_hasLastPointer)
            {
                _hasLastPointer = true;
                _lastPointer = position;
                return delta.sqrMagnitude > 0f;
            }
            bool moved = delta.sqrMagnitude > 0f || (position - _lastPointer).sqrMagnitude > PointerMoveEpsilonSqr;
            _lastPointer = position;
            return moved;
        }

        private void CreatePanel()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = SafeArea.Reference(Screen.width, Screen.height);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.scale = InterfaceScale.Current;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = PanelSortOrder.SkipButton; // as Skip FMV: below Ui (subtitles, Esc menu)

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

            var button = new Button
            {
                name = "skip-cutscene-button",
                text = LabelText,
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
                OnButtonClick();
                e.StopPropagation();
            });

            _button = button;
            ApplyStyle();
            SafeArea.Create(root).Add(button);
        }

        private void OnButtonClick()
        {
            ClickCount++;
            bool cutscene = ReadCutscene(out bool otherSkipShown, out bool skipping);
            LastClickAccepted = _controller.Click(cutscene, Enabled, otherSkipShown, skipping,
                Time.realtimeSinceStartupAsDouble, StartSkip);
            if (LastClickAccepted) SetVisible(false);
        }

        /// <summary>The same start as Ctrl+Shift+Right.</summary>
        private static bool StartSkip()
        {
            var host = GameHost.Instance;
            var pause = Ui.Instance != null ? Ui.Instance.Pause : null;
            if (host == null || host.Game == null || pause == null) return false;
            return pause.StartCutsceneSkipFromButton(host, host.Game) == CutsceneSkip.TriggerResult.Started;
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
