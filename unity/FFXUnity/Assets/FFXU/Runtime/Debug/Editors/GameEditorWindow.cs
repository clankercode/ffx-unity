// FFXU (lane B138, kernel-text-editor): the window every in-game editor shares (Enemies, Kernel
// tables, Text), pulled out of B134's EnemyEditorView: a full-screen layer built at the first open,
// input captured while open and until the closing key is let go, Esc (or ~) closes it unless a text
// field has focus, the Esc menu stays shut while it is open, and nothing runs per frame while closed.
#nullable enable
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using FFXU.Interop;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Base of the editor windows on the <c>~</c> launcher. A window builds its layer at its first open
    /// (<see cref="BuildContent"/>), loads its data on each open (<see cref="OnOpened"/>), and does no work at all while
    /// closed: <see cref="Update"/> returns at once, so a closed editor costs nothing per frame.
    /// </summary>
    public abstract class GameEditorWindow : MonoBehaviour
    {
        private bool _open, _captured, _built;
        private Func<bool>? _previousClaim, _claim;
        private VisualElement? _layer;
        private Label? _statusLabel;
        private int _loadGen, _pendingLoadGen;
        private Task<Action?>? _pendingLoad;
        private long _loadStartTicks;
        private bool _loadCold;

        /// <summary>The layer's name on the UI root (unique per window).</summary>
        protected abstract string LayerName { get; }
        /// <summary>The name in the log lines (<c>ffx kernel-editor: opened</c>).</summary>
        protected abstract string LogName { get; }

        public bool IsOpen => _open;
        /// <summary>Open, or still holding input until the closing key is let go.</summary>
        public bool Active => _open || _captured;
        protected VisualElement? Layer => _layer;
        internal string StatusText => _statusLabel?.text ?? "";
        /// <summary>Main-thread milliseconds the last open took (build when cold, plus starting the load).</summary>
        internal double LastOpenMs { get; private set; }
        /// <summary>Main-thread milliseconds applying the async open load's parsed result took.</summary>
        internal double LastApplyMs { get; private set; }
        /// <summary>Total wall-clock milliseconds from open start until the async open load finished applying.</summary>
        internal double LastLoadTotalMs { get; private set; }
        internal bool LastOpenCold { get; private set; }
        /// <summary>True while an async open load is running on a worker thread.</summary>
        internal bool IsLoading => _pendingLoad != null;

        /// <summary>The game folder, the folder that holds <c>ffxu-editor/</c>, and the player's text language.</summary>
        protected static string GameDir => GameHost.Instance?.GameDirectory ?? Paths.Game ?? "";
        protected static string ModsDir => FileModDiscovery.ResolveModsFolder(GameSettings.Arg);
        protected static string LanguageCode
        {
            get
            {
                string lang = UserSettings.Effective().TextLanguage;
                if (!string.IsNullOrWhiteSpace(lang)) return lang;
                if (GameHost.Instance?.View.Current is { } snap)
                    return MessageView.LanguageCode(snap.World.Language);
                return "en";
            }
        }

        protected virtual void Awake()
        {
            _previousClaim = PcMenuRouting.EscapeClaimed;
            _claim = () => Active || _previousClaim?.Invoke() == true;
            PcMenuRouting.EscapeClaimed = _claim;
        }

        protected virtual void OnDestroy()
        {
            BlurDescendant(_layer);
            if (GameHost.Instance is { } host) host.Capture(this, false);
            _layer?.RemoveFromHierarchy();
            if (PcMenuRouting.EscapeClaimed == _claim) PcMenuRouting.EscapeClaimed = _previousClaim;
        }

        /// <summary>Blurs keyboard focus if it currently lives inside <paramref name="subtree"/>.</summary>
        internal static void BlurDescendant(VisualElement? subtree)
        {
            if (subtree == null) return;
            var focused = subtree.panel?.focusController?.focusedElement as VisualElement;
            if (focused != null && (focused == subtree || subtree.Contains(focused)))
                focused.Blur();
        }

        /// <summary>Shows or hides an editor layer: when hidden, blurs any focused child, disables the subtree so
        /// hidden text fields can never take keyboard focus (B139), and sets <c>display: none</c>.</summary>
        internal static void SetLayerVisible(VisualElement layer, bool visible)
        {
            if (!visible) BlurDescendant(layer);
            layer.SetEnabled(visible);
            Ui.Show(layer, visible);
        }

        /// <summary>Opens the window over the game: builds it the first time, then loads its data.</summary>
        internal void Show(GameHost host)
        {
            if (_open || Ui.Instance is not { } ui) return;
            long t0 = Stopwatch.GetTimestamp();
            bool cold = !_built;
            if (!_built && !Build(ui.GetComponent<UIDocument>()?.rootVisualElement)) return;
            _open = true;
            LastOpenCold = cold;
            LastApplyMs = 0;
            LastLoadTotalMs = 0;
            if (!_captured) { _captured = true; host.Capture(this, true); }
            UiOrder.Forward(_layer!);
            SetLayerVisible(_layer!, true);
            OnOpened();
            LastOpenMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            Debug.Log($"ffx {LogName}: opened ({(cold ? "cold" : "warm")}, {LastOpenMs:F1} ms main thread) {OpenSummary()}");
        }

        internal void Close()
        {
            if (!_open) return;
            _open = false;
            _loadGen++;
            _pendingLoad = null;
            OnClosed();
            if (_layer != null) SetLayerVisible(_layer, false);
            Debug.Log($"ffx {LogName}: closed");
        }

        /// <summary>Runs native reads and JSON parsing on a worker thread while the window already shows
        /// "Loading…", then applies the returned UI update on the main thread if the window is still open.</summary>
        protected void BeginAsyncLoad(Func<Action> backgroundWork)
        {
            int gen = ++_loadGen;
            _pendingLoadGen = gen;
            _loadStartTicks = Stopwatch.GetTimestamp();
            _loadCold = LastOpenCold;
            SetStatus("Loading…");
            _pendingLoad = Task.Run<Action?>(() =>
            {
                try { return backgroundWork(); }
                catch (Exception e) { return (Action)(() => SetStatus("Load failed: " + e.Message)); }
            });
        }

        private bool Build(VisualElement? root)
        {
            if (root == null) return false;
            _layer = EditorUi.MakeLayer(root, LayerName);
            BuildContent(_layer);
            var footer = EditorUi.MakeRow(EditorUi.BarBg, 28);
            footer.style.marginTop = 8;
            footer.style.paddingLeft = 10; footer.style.paddingRight = 10;
            footer.style.borderTopWidth = 1; footer.style.borderTopColor = EditorUi.SubtleBorder;
            _statusLabel = EditorUi.MakeLabel(DefaultStatus, 12, EditorUi.TextSub);
            _statusLabel.style.whiteSpace = WhiteSpace.Normal;
            footer.Add(_statusLabel);
            _layer.Add(footer);
            SetLayerVisible(_layer, false);
            _built = true;
            return true;
        }

        /// <summary>The footer's text before anything happened.</summary>
        protected virtual string DefaultStatus => "Edits save to <data>/mods/ffxu-editor/files/... — never the game folder.";

        /// <summary>Adds the window's top bar and body to <paramref name="layer"/> (the footer follows).</summary>
        protected abstract void BuildContent(VisualElement layer);
        /// <summary>Loads the window's data; runs at every open, after the layer is shown.</summary>
        protected abstract void OnOpened();
        /// <summary>Lets go of what only an open window needs (previews, textures).</summary>
        protected virtual void OnClosed() { }
        /// <summary>Work an open window does each frame (none by default).</summary>
        protected virtual void TickOpen() { }
        protected virtual string OpenSummary() => "";

        protected void SetStatus(string text)
        {
            if (_statusLabel != null) _statusLabel.text = text;
        }

        private void Update()
        {
            // Zero per-frame work while closed.
            if (!_open && !_captured) return;

            var host = GameHost.Instance;
            if (!_open)
            {
                var keys = Keyboard.current;
                var pad = Gamepad.current;
                var mouse = Mouse.current;
                bool held = keys != null && (keys.escapeKey.isPressed || FfxuKeys.Held(keys, FfxuAction.DebugLauncher))
                    || pad != null && pad.buttonEast.isPressed
                    || mouse != null && mouse.leftButton.isPressed;
                if (!held)
                {
                    _captured = false;
                    host?.Capture(this, false);
                    GameInput.BlockHeldInput();
                }
                return;
            }

            if (_pendingLoad is { IsCompleted: true } task)
            {
                int gen = _pendingLoadGen;
                _pendingLoad = null;
                if (gen == _loadGen && task.IsCompletedSuccessfully && task.Result is { } apply)
                {
                    long a0 = Stopwatch.GetTimestamp();
                    apply();
                    LastApplyMs = (Stopwatch.GetTimestamp() - a0) * 1000.0 / Stopwatch.Frequency;
                    LastLoadTotalMs = (Stopwatch.GetTimestamp() - _loadStartTicks) * 1000.0 / Stopwatch.Frequency;
                    Debug.Log($"ffx {LogName}: ready ({(_loadCold ? "cold" : "warm")}, open {LastOpenMs:F1} ms + apply {LastApplyMs:F1} ms main thread, {LastLoadTotalMs:F1} ms total) {OpenSummary()}");
                }
            }

            TickOpen();

            if (BugReports.Active || ModKeys.TextInputFocused) return; // lanes B183, B597: the bug report box, a mod's text field
            var kb = Keyboard.current;
            var focused = _layer?.panel?.focusController?.focusedElement;
            bool typing = focused is TextField || (focused is VisualElement ve && ve.GetFirstAncestorOfType<TextField>() != null);
            if (!typing && kb != null && (kb.escapeKey.wasPressedThisFrame || FfxuKeys.Pressed(kb, FfxuAction.DebugLauncher)))
                Close();
            else if (typing && kb != null && kb.escapeKey.wasPressedThisFrame)
                focused?.Blur();
        }

        /// <summary>One editor request through the shared backend (<c>ffxu_editor_call</c>) for the player's language.</summary>
        protected static string Call(Newtonsoft.Json.Linq.JObject request) =>
            FfxGame.EditorCall(GameDir, ModsDir, LanguageCode, request);

        /// <summary>Thread-safe editor request with paths already captured on the main thread.</summary>
        protected static string Call(string gameDir, string modsDir, string language, Newtonsoft.Json.Linq.JObject request) =>
            FfxGame.EditorCall(gameDir, modsDir, language, request);

        /// <summary>The top bar: a title, then whatever the window adds, a spacer, the mod badge and Close.</summary>
        protected VisualElement MakeTopBar(string title)
        {
            var bar = EditorUi.MakeRow(EditorUi.BarBg, 40);
            bar.style.paddingLeft = 12; bar.style.paddingRight = 10;
            bar.style.borderBottomWidth = 1; bar.style.borderBottomColor = EditorUi.BorderColor;
            bar.style.marginBottom = 8;
            var t = EditorUi.MakeLabel(title, 17, EditorUi.TextGold, bold: true);
            t.style.marginRight = 16;
            bar.Add(t);
            return bar;
        }

        protected Button MakeCloseButton() => EditorUi.MakeButton("× Close", Close);
    }
}
