// FFXU (lane B60, skip-fmv): lower-left "Skip FMV" button while a movie plays (hidden until mouse moves, both looks).
#nullable enable
using System;
using FFXU.Runtime.Media;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Shows a "Skip FMV" button in the lower left while a movie is on screen (<see cref="MovieView.IsActive"/>).
    /// Hidden until the mouse moves, hidden again after sitting still, and hidden while <see cref="UserSettings.SkipFmvButton"/>
    /// is off (or <c>--skip-fmv=off</c>). A click calls <see cref="MovieView.Skip"/>; if the game refuses, both the
    /// button and the movie stay. Active in both Classic and Remastered looks.
    /// </summary>
    [DefaultExecutionOrder(110)]
    public sealed class SkipFmvButton : MonoBehaviour
    {
        internal const string LabelText = "Skip FMV";

        /// <summary>
        /// Lane B435: what the lower left offers for the film that is on. The Luca Theater's films the game ends itself
        /// (the owner: "B will cancel the playback"), and the engine refuses to skip, so they get the line
        /// "<see cref="CancelHintText"/>" and never the button; any other film keeps the button until the engine refuses
        /// a skip, then nothing for the rest of it (a button that cannot work is not offered twice).
        /// </summary>
        internal enum Offer { None, Button, CancelHint }

        /// <summary>The pad's B and the keyboard's X, the game's own cancel (<see cref="PcMenuRouting.CancelScan"/>).</summary>
        internal const string CancelHintText = "X / B cancels";

        /// <summary>A theater film's line stands from its first frame (a pad never moves the pointer), then as the button does.</summary>
        internal const float CancelHintSeconds = 8f;

        internal static Offer OfferFor(bool movieActive, bool settingEnabled, bool uiBlocked, bool theater, bool refused) =>
            !movieActive || !settingEnabled || uiBlocked ? Offer.None
            : theater ? Offer.CancelHint
            : refused ? Offer.None
            : Offer.Button;
        private const float PointerMoveEpsilonSqr = 0.25f;

        internal static readonly Color NormalBg = new Color(0.051f, 0.141f, 0.176f, 0.86f);
        internal static readonly Color NormalBorder = new Color(0.298f, 0.467f, 0.478f, 0.95f);
        internal static readonly Color NormalText = new Color(0.945f, 0.914f, 0.804f, 1f);
        internal static readonly Color HoverBg = new Color(0.153f, 0.325f, 0.357f, 0.94f);
        internal static readonly Color HoverBorder = new Color(0.953f, 0.780f, 0.529f, 1f);
        internal static readonly Color HoverText = new Color(1f, 0.882f, 0.667f, 1f);
        internal static readonly Color PressedBg = new Color(0.204f, 0.416f, 0.447f, 0.96f);

        private static readonly string? CommandLineArg = GameSettings.Arg("skip-fmv");

        /// <summary>For tests: overrides the setting and command line when non-null.</summary>
        internal static bool? ForcedEnabled;

        internal static SkipFmvButton? Instance { get; private set; }

        /// <summary>Pure setting check: <c>--skip-fmv=on|off</c> overrides <see cref="UserSettings.SkipFmvButton"/>.
        /// Independent of <see cref="Looks.LiveLook.Classic"/> (active in both looks).</summary>
        internal static bool SettingEnabled(bool saved, string? arg) =>
            arg != null ? UserSettings.Switch(arg, saved) : saved;

        /// <summary>Whether the button is enabled for this run (allocates nothing per frame).</summary>
        internal static bool Enabled => ForcedEnabled ?? SettingEnabled(UserSettings.Current.SkipFmvButton, CommandLineArg);

        /// <summary>Pure visibility and click logic, free of Unity objects so EditMode tests exercise every branch.</summary>
        internal sealed class Controller
        {
            internal const double IdleHideSeconds = CursorPolicy.HideAfter;

            private bool _wasActive;
            private bool _seenMove;
            private double _lastMoveAt;

            internal bool Visible { get; private set; }

            internal bool Tick(bool movieActive, bool settingEnabled, bool uiBlocked, bool pointerMoved, double now)
            {
                if (!movieActive)
                {
                    _wasActive = false;
                    _seenMove = false;
                    Visible = false;
                    return false;
                }
                if (!_wasActive)
                {
                    _wasActive = true;
                    _seenMove = false;
                }
                if (!settingEnabled || uiBlocked)
                {
                    _seenMove = false;
                    Visible = false;
                    return false;
                }
                if (pointerMoved)
                {
                    _seenMove = true;
                    _lastMoveAt = now;
                }
                Visible = _seenMove && now - _lastMoveAt < IdleHideSeconds;
                return Visible;
            }

            internal bool Click(bool movieActive, bool settingEnabled, bool uiBlocked, double now, Func<bool>? skip)
            {
                if (!Visible || !movieActive || !settingEnabled || uiBlocked) return false;
                _seenMove = true;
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
        private Label? _cancelHint;
        private bool _hintShown;
        private bool _hadMovie;
        private double _movieSince;
        /// <summary>For tests: the "cancels" line is on screen.</summary>
        internal bool HintVisible => _hintShown;
        private Vector2 _lastPointer;

        internal bool IsVisible => _visible;
        internal int ClickCount { get; private set; }
        internal bool LastClickAccepted { get; private set; }
        internal Button? ButtonElement => _button;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null) return;
            new GameObject("FFXU Skip FMV button").AddComponent<SkipFmvButton>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        private void LateUpdate()
        {
            bool movieActive = IsMovieActive();
            var movie = MovieView.Instance;
            bool theater = movieActive && movie != null && movie.TheaterMovie;
            bool refused = movieActive && movie != null && movie.SkipRefused;
            bool enabled = Enabled;
            bool blocked = UiBlocked();
            bool moved = PollPointerMoved(movieActive && enabled && !blocked);
            double now = Time.realtimeSinceStartupAsDouble;
            var offer = OfferFor(movieActive, enabled, blocked, theater, refused);
            if (movieActive && !_hadMovie) _movieSince = now;
            _hadMovie = movieActive;
            bool byPointer = _controller.Tick(offer != Offer.None, enabled, blocked, moved, now);
            bool show = offer == Offer.Button && byPointer;
            _hintShown = offer == Offer.CancelHint && (now - _movieSince < CancelHintSeconds || byPointer);
            if ((show || _hintShown) && _button == null) CreatePanel();
            if (_settings != null)
            {
                SafeArea.SyncReference(_settings);
                float scale = InterfaceScale.Current;
                if (Mathf.Abs(_settings.scale - scale) > 0.001f) _settings.scale = scale;
            }
            SetVisible(show);
            if (_cancelHint != null) _cancelHint.style.display = _hintShown ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static bool IsMovieActive()
        {
            var movie = MovieView.Instance;
            return movie != null && movie.IsActive && !movie.Playback.skip_applied;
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
            _settings.sortingOrder = PanelSortOrder.SkipButton; // above MovieView, below Ui (subtitles, Esc menu)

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
                name = "skip-fmv-button",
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
            // lane B435: the Luca Theater's films end on the game's cancel (B on a pad, X on the keyboard); the line takes
            // the button's place there
            var hint = new Label
            {
                name = "skip-fmv-cancel-hint",
                text = CancelHintText,
                pickingMode = PickingMode.Ignore,
                usageHints = UsageHints.DynamicColor,
            };
            hint.style.position = Position.Absolute;
            hint.style.left = 148;
            hint.style.bottom = 31;
            hint.style.marginLeft = hint.style.marginRight = hint.style.marginTop = hint.style.marginBottom = 0;
            hint.style.paddingLeft = hint.style.paddingRight = 14;
            hint.style.paddingTop = hint.style.paddingBottom = 8;
            hint.style.fontSize = 16;
            hint.style.color = NormalText;
            hint.style.backgroundColor = NormalBg;
            hint.style.borderTopWidth = hint.style.borderBottomWidth = hint.style.borderLeftWidth = hint.style.borderRightWidth = 1;
            hint.style.borderTopColor = hint.style.borderBottomColor = hint.style.borderLeftColor = hint.style.borderRightColor = NormalBorder;
            hint.style.borderTopLeftRadius = hint.style.borderTopRightRadius = hint.style.borderBottomLeftRadius = hint.style.borderBottomRightRadius = 4;
            hint.style.display = DisplayStyle.None;
            _cancelHint = hint;
            var safeArea = SafeArea.Create(root);
            safeArea.Add(button); // lane B11
            safeArea.Add(hint);
        }

        private void OnButtonClick()
        {
            ClickCount++;
            LastClickAccepted = _controller.Click(
                IsMovieActive(),
                Enabled,
                UiBlocked(),
                Time.realtimeSinceStartupAsDouble,
                () => MovieView.Instance?.Skip() == true);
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
            Color bg = _pressed ? PressedBg : _hovered ? HoverBg : NormalBg;
            Color border = (_pressed || _hovered) ? HoverBorder : NormalBorder;
            Color text = (_pressed || _hovered) ? HoverText : NormalText;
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
