// FFXU (lane B118, test-timing): one shared real-time virtual-input helper for self-tests.
#nullable enable
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// Shared virtual keyboard / gamepad helper for self-tests. Key and button taps are timed in real seconds rather
    /// than frame counts, so a double tap still lands inside <see cref="Operations.DoubleTap.DefaultWindow"/> (0.35 s)
    /// on a busy 15 fps box while staying held long enough for both Unity's frame loop and the 30 Hz native core on a
    /// fast 300 fps box.
    /// </summary>
    internal sealed class SelfTestInput : IDisposable
    {
        /// <summary>
        /// Default key hold duration in seconds (50 ms), measured from the delivery frame. At 300 fps this holds
        /// ~53 ms (> 1.5 native 30 Hz ticks); at 15 fps (66.7 ms/frame) two taps land ~267 ms apart (well inside
        /// the 350 ms double-tap window), and a delivery-frame hitch cannot collapse the hold to a single fast frame.
        /// </summary>
        public const double DefaultHoldSeconds = 0.05;

        /// <summary>
        /// Default post-release settle duration in seconds (40 ms), measured from the release delivery frame.
        /// Guarantees > 1 native 30 Hz tick released at high FPS while keeping a double tap inside 0.35 s down to 12 fps.
        /// </summary>
        public const double DefaultReleaseSeconds = 0.04;

        /// <summary>
        /// Hold duration for a single tap meant for the 30 Hz native game core (e.g. V for the field menu, E/Q/R in
        /// field controls): ~3.6 native updates so even a loaded core samples the press.
        /// </summary>
        public const double GameHoldSeconds = 0.12;

        /// <summary>Default real-time timeout for <see cref="WaitUntil"/> (matches the 5 s stall rule).</summary>
        public const double DefaultWaitTimeoutSeconds = 5.0;

        /// <summary>
        /// Optional test frame-rate cap from <c>--fps-cap=N</c> (1..1000), or null when not requested or when the run
        /// is not a non-benchmark self-test. Used by slow-box self-test checks (e.g. <c>--fps-cap=15</c>).
        /// </summary>
        public static int? FpsCap =>
            AllowsFpsCap(Environment.GetCommandLineArgs()) ? ParseFpsCap(GameSettings.Arg("fps-cap")) : null;

        /// <summary>
        /// True when <paramref name="args"/> launch a non-benchmark self-test (at least one <c>--selftest*</c> trigger,
        /// excluding modifiers like <c>--selftest-timeout=</c> and excluding benchmark, cost, and background-power
        /// runs). Keeps <c>--fps-cap=N</c> strictly scoped to self-tests so it never caps a normal player run or a
        /// benchmark and never fights the game's own frame-limit / VSync settings.
        /// </summary>
        internal static bool AllowsFpsCap(string[] args)
        {
            bool hasSelfTest = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.IsNullOrEmpty(a) || !a.StartsWith("--", StringComparison.Ordinal)) continue;
                int eq = a.IndexOf('=');
                string name = eq >= 0 ? a.Substring(0, eq) : a;
                string value = eq >= 0 ? a.Substring(eq + 1) : "";

                if (name == "--bench"
                    || name == "--look-test"
                    || name == "--world-frame-times"
                    || name == "--selftest-background"
                    || name.EndsWith("-bench", StringComparison.Ordinal)
                    || name.Contains("-bench-", StringComparison.Ordinal)
                    || name.EndsWith("-cost", StringComparison.Ordinal)
                    || name.Contains("-cost-", StringComparison.Ordinal))
                    return false;

                if (name == "--selftest" || name.StartsWith("--selftest-", StringComparison.Ordinal))
                {
                    if (name == "--selftest-timeout" || name == "--selftest-save-scale") continue;
                    if (value.Equals("bench", StringComparison.OrdinalIgnoreCase)
                        || value.Equals("cost", StringComparison.OrdinalIgnoreCase))
                        return false;
                    hasSelfTest = true;
                }
            }
            return hasSelfTest;
        }

        /// <summary>
        /// A run asked for a self-test: an argument <c>--selftest</c>, <c>--selftest-...</c> or <c>--selftest=...</c>.
        /// </summary>
        internal static bool SelfTestRun(string[] args)
        {
            const string prefix = "--selftest";
            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                if (a.StartsWith(prefix, StringComparison.Ordinal)
                    && (a.Length == prefix.Length || a[prefix.Length] == '-' || a[prefix.Length] == '=')) return true;
            }
            return false;
        }

        /// <summary>
        /// A self-test's virtual devices ignore the window's focus, whichever helper adds them. The Input System's
        /// default (<c>ResetAndDisableNonBackgroundDevices</c>) disables a device that is added while Unity reports the
        /// window unfocused and drops its events until a focus event that may never come: on the hidden test box the
        /// window lost the focus at a movie's end, the movie checks' keyboard was added after that, and its Esc never
        /// arrived (lane B212). Applied once at the start of such a run.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void DevicesIgnoreFocus()
        {
            if (SelfTestRun(Environment.GetCommandLineArgs()))
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        }

        /// <summary>
        /// <c>--focus-drop</c> (lane B212): every press that starts from all keys up first takes the window's focus
        /// away, as a window manager can just before a key (<see cref="GameHost.ForceFocusForTest"/>). The pressed key
        /// is then the first after a focus flap and must still act: a key pressed in the window proves the focus again
        /// (<see cref="GameHost.Focused"/>). It makes the owner's "Esc sometimes doesn't open the PC menu during a
        /// movie" happen on every run instead of some, so a fix is shown by <c>--focus-drop</c> passing:
        /// <c>--selftest-movie --movie-natural --media-menu-pause --devsave=22 --focus-drop</c>.
        /// </summary>
        private static bool DropFocus => GameSettings.Flag("focus-drop");

        private readonly string? _keyboardName;
        private readonly string? _padName;
        private readonly Func<double> _clock;
        private readonly Action<Key[]>? _sendKeysOverride;
        private readonly Action<GamepadState>? _sendPadOverride;

        private Keyboard? _keys;
        private Gamepad? _pad;
        private bool _down;

        /// <summary>Creates a virtual-input helper backed by Unity InputSystem devices.</summary>
        public SelfTestInput(string? keyboardName = null, string? padName = null)
        {
            _keyboardName = keyboardName;
            _padName = padName;
            _clock = () => Time.realtimeSinceStartupAsDouble;
        }

        /// <summary>Pure constructor for EditMode tests: custom clock and event sinks, no InputSystem devices.</summary>
        internal SelfTestInput(Action<Key[]> sendKeys, Func<double> clock, Action<GamepadState>? sendPad = null)
        {
            _sendKeysOverride = sendKeys ?? throw new ArgumentNullException(nameof(sendKeys));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _sendPadOverride = sendPad;
        }

        /// <summary>The underlying virtual keyboard (created on first use, or null in pure EditMode tests).</summary>
        public Keyboard? Keyboard => _keys;

        /// <summary>The underlying virtual gamepad (created on first use, or null in pure EditMode tests).</summary>
        public Gamepad? Pad => _pad;

        /// <summary>Parses a <c>--fps-cap=</c> value (1..1000); returns null for missing or out-of-range values.</summary>
        internal static int? ParseFpsCap(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (!int.TryParse(raw.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int value)) return null;
            return value is >= 1 and <= 1000 ? value : null;
        }

        /// <summary>
        /// Applies <paramref name="defaultFps"/> unless <c>--fps-cap=N</c> is active (in which case the command-line
        /// cap wins). Always clears VSync so <see cref="Application.targetFrameRate"/> takes effect.
        /// </summary>
        public static void ApplyFrameCap(int defaultFps)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = FpsCap ?? defaultFps;
        }

        /// <summary>
        /// Pure wait predicate: true while <paramref name="now"/> has not yet reached
        /// <paramref name="start"/> + <paramref name="duration"/> (with 1 µs slack for binary float rounding, and safe
        /// against a backwards clock).
        /// </summary>
        internal static bool ShouldKeepWaiting(double start, double now, double duration) =>
            duration > 0 && now >= start && now - start + 1e-6 < duration;

        /// <summary>Ensures the virtual keyboard exists and is currently added to InputSystem.</summary>
        public Keyboard EnsureKeyboard()
        {
            if (_keys == null || !_keys.added)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _keys = string.IsNullOrEmpty(_keyboardName)
                    ? InputSystem.AddDevice<Keyboard>()
                    : InputSystem.AddDevice<Keyboard>(_keyboardName);
            }
            return _keys;
        }

        /// <summary>Ensures the virtual gamepad exists and is currently added to InputSystem.</summary>
        public Gamepad EnsurePad()
        {
            if (_pad == null || !_pad.added)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _pad = string.IsNullOrEmpty(_padName)
                    ? InputSystem.AddDevice<Gamepad>()
                    : InputSystem.AddDevice<Gamepad>(_padName);
            }
            return _pad;
        }

        /// <summary>Queues a virtual keyboard state with <paramref name="keys"/> pressed (or all released when empty).</summary>
        public void Press(params Key[] keys)
        {
            if (_sendKeysOverride != null)
            {
                _sendKeysOverride(keys);
                return;
            }
            if (keys.Length > 0 && !_down && DropFocus) GameHost.Instance?.ForceFocusForTest(false);
            var kb = EnsureKeyboard();
            kb.MakeCurrent();
            InputSystem.QueueStateEvent(kb, new KeyboardState(keys));
            _down = keys.Length > 0;
        }

        /// <summary>Releases all keys on the virtual keyboard if one has been created (or when using a test sink).</summary>
        public void ReleaseKeys()
        {
            if (_sendKeysOverride != null)
            {
                _sendKeysOverride(Array.Empty<Key>());
                return;
            }
            if (_keys == null || !_keys.added) return;
            _keys.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState());
            _down = false;
        }

        /// <summary>Queues a virtual gamepad state.</summary>
        public void SendPad(GamepadState state)
        {
            if (_sendPadOverride != null)
            {
                _sendPadOverride(state);
                return;
            }
            var pad = EnsurePad();
            pad.MakeCurrent();
            InputSystem.QueueStateEvent(pad, state);
        }

        /// <summary>Releases all buttons/sticks on the virtual gamepad if one has been created.</summary>
        public void ReleasePad()
        {
            if (_sendPadOverride != null)
            {
                _sendPadOverride(new GamepadState());
                return;
            }
            if (_pad == null || !_pad.added) return;
            _pad.MakeCurrent();
            InputSystem.QueueStateEvent(_pad, new GamepadState());
        }

        /// <summary>
        /// Taps <paramref name="key"/> using real time: queues press, waits for the delivery frame, then holds for at
        /// least <paramref name="holdSeconds"/> from delivery before releasing and waiting at least
        /// <paramref name="releaseSeconds"/> from the release delivery frame. Measuring from delivery guarantees a
        /// hitch on the delivery frame cannot collapse a hold or release to a single fast frame.
        /// </summary>
        public IEnumerator Tap(Key key, double holdSeconds = DefaultHoldSeconds,
            double releaseSeconds = DefaultReleaseSeconds, Action? onFrame = null)
        {
            Press(key);
            yield return null;
            onFrame?.Invoke();
            double deliveredAt = _clock();
            while (ShouldKeepWaiting(deliveredAt, _clock(), holdSeconds))
            {
                yield return null;
                onFrame?.Invoke();
            }

            ReleaseKeys();
            yield return null;
            onFrame?.Invoke();
            double releasedAt = _clock();
            while (ShouldKeepWaiting(releasedAt, _clock(), releaseSeconds))
            {
                yield return null;
                onFrame?.Invoke();
            }
        }

        /// <summary>Two real-time taps of <paramref name="key"/> back to back (for double-tap bindings such as <c>\</c>).</summary>
        public IEnumerator DoubleTap(Key key, double holdSeconds = DefaultHoldSeconds,
            double releaseSeconds = DefaultReleaseSeconds, Action? onFrame = null)
        {
            var first = Tap(key, holdSeconds, releaseSeconds, onFrame);
            while (first.MoveNext()) yield return first.Current;
            var second = Tap(key, holdSeconds, releaseSeconds, onFrame);
            while (second.MoveNext()) yield return second.Current;
        }

        /// <summary>
        /// Taps <paramref name="key"/> and then waits in real time until <paramref name="landed"/> returns true (or
        /// <paramref name="timeoutSeconds"/> elapse). Returns immediately after the tap if <paramref name="landed"/> is
        /// already true.
        /// </summary>
        public IEnumerator TapAndWait(Key key, Func<bool> landed, double timeoutSeconds = DefaultWaitTimeoutSeconds,
            double holdSeconds = DefaultHoldSeconds, double releaseSeconds = DefaultReleaseSeconds, Action? onFrame = null)
        {
            var tap = Tap(key, holdSeconds, releaseSeconds, onFrame);
            while (tap.MoveNext()) yield return tap.Current;
            var wait = WaitUntilCore(landed, timeoutSeconds, _clock, onFrame);
            while (wait.MoveNext()) yield return wait.Current;
        }

        /// <summary>
        /// Double-taps <paramref name="key"/> and waits in real time until <paramref name="landed"/> returns true (or
        /// <paramref name="timeoutSeconds"/> elapse).
        /// </summary>
        public IEnumerator DoubleTapAndWait(Key key, Func<bool> landed, double timeoutSeconds = DefaultWaitTimeoutSeconds,
            double holdSeconds = DefaultHoldSeconds, double releaseSeconds = DefaultReleaseSeconds, Action? onFrame = null)
        {
            var dt = DoubleTap(key, holdSeconds, releaseSeconds, onFrame);
            while (dt.MoveNext()) yield return dt.Current;
            var wait = WaitUntilCore(landed, timeoutSeconds, _clock, onFrame);
            while (wait.MoveNext()) yield return wait.Current;
        }

        /// <summary>Taps a virtual gamepad button using real time (measured from each delivery frame).</summary>
        public IEnumerator TapPad(GamepadButton button, double holdSeconds = DefaultHoldSeconds,
            double releaseSeconds = DefaultReleaseSeconds, Action? onFrame = null)
        {
            SendPad(new GamepadState().WithButton(button));
            yield return null;
            onFrame?.Invoke();
            double deliveredAt = _clock();
            while (ShouldKeepWaiting(deliveredAt, _clock(), holdSeconds))
            {
                yield return null;
                onFrame?.Invoke();
            }

            ReleasePad();
            yield return null;
            onFrame?.Invoke();
            double releasedAt = _clock();
            while (ShouldKeepWaiting(releasedAt, _clock(), releaseSeconds))
            {
                yield return null;
                onFrame?.Invoke();
            }
        }

        /// <summary>
        /// Waits in real time until <paramref name="condition"/> returns true or <paramref name="timeoutSeconds"/>
        /// elapse. Checks <paramref name="condition"/> before yielding so an already-satisfied condition costs zero
        /// extra frames.
        /// </summary>
        public IEnumerator WaitUntil(Func<bool> condition, double timeoutSeconds = DefaultWaitTimeoutSeconds,
            Action? onFrame = null) =>
            WaitUntilCore(condition, timeoutSeconds, _clock, onFrame);

        /// <summary>Static real-time wait until <paramref name="condition"/> is true or <paramref name="timeoutSeconds"/> elapse.</summary>
        public static IEnumerator WaitFor(Func<bool> condition, double timeoutSeconds = DefaultWaitTimeoutSeconds,
            Action? onFrame = null) =>
            WaitUntilCore(condition, timeoutSeconds, () => Time.realtimeSinceStartupAsDouble, onFrame);

        /// <summary>Waits <paramref name="seconds"/> of real time (at least one frame when positive).</summary>
        public IEnumerator WaitSeconds(double seconds, Action? onFrame = null) =>
            WaitSecondsCore(seconds, _clock, onFrame);

        /// <summary>Static real-time wait for <paramref name="seconds"/> (at least one frame when positive).</summary>
        public static IEnumerator DelaySeconds(double seconds, Action? onFrame = null) =>
            WaitSecondsCore(seconds, () => Time.realtimeSinceStartupAsDouble, onFrame);

        private static IEnumerator WaitUntilCore(Func<bool> condition, double timeoutSeconds, Func<double> clock, Action? onFrame)
        {
            double start = clock();
            while (!condition() && ShouldKeepWaiting(start, clock(), timeoutSeconds))
            {
                onFrame?.Invoke();
                yield return null;
            }
        }

        private static IEnumerator WaitSecondsCore(double seconds, Func<double> clock, Action? onFrame)
        {
            if (seconds <= 0) yield break;
            double start = clock();
            do
            {
                onFrame?.Invoke();
                yield return null;
            } while (ShouldKeepWaiting(start, clock(), seconds));
        }

        /// <summary>Creates a mouse <see cref="PointerMoveEvent"/> at <paramref name="at"/> for synthetic UI hover.</summary>
        internal static PointerMoveEvent CreateHoverEvent(Vector2 at)
        {
            var systemEvent = new Event
            {
                type = EventType.MouseMove,
                button = 0,
                mousePosition = at,
            };
            return PointerMoveEvent.GetPooled(systemEvent);
        }

        /// <summary>
        /// Dispatches a synthetic pointer hover or click to a UI Toolkit <see cref="VisualElement"/>. Hover sends
        /// <see cref="PointerMoveEvent"/> (matching <see cref="UI.MenuList"/>'s B21 move-only hover handler); touch
        /// clicks send <see cref="PointerDownEvent"/> + <see cref="PointerUpEvent"/>; mouse clicks send
        /// <see cref="ClickEvent"/>.
        /// </summary>
        public static void SendPointer(VisualElement element, bool click, string pointerType)
        {
            if (element == null) return;
            var at = element.worldBound.center;
            if (click)
            {
                if (pointerType == UnityEngine.UIElements.PointerType.touch)
                {
                    var touch = new Touch { fingerId = 0, phase = UnityEngine.TouchPhase.Began, tapCount = 1, position = at, rawPosition = at };
                    using var down = PointerDownEvent.GetPooled(touch, default(EventModifiers));
                    down.target = element;
                    element.SendEvent(down);
                    touch.phase = UnityEngine.TouchPhase.Ended;
                    using var up = PointerUpEvent.GetPooled(touch, default(EventModifiers));
                    up.target = element;
                    element.SendEvent(up);
                }
                else
                {
                    var systemEvent = new Event { type = EventType.MouseUp, button = 0, mousePosition = at };
                    using var evt = ClickEvent.GetPooled(systemEvent);
                    evt.target = element;
                    element.SendEvent(evt);
                }
            }
            else
            {
                using var evt = CreateHoverEvent(at);
                evt.target = element;
                element.SendEvent(evt);
            }
        }

        /// <summary>
        /// Lane B313: queues one update-paced tap of <paramref name="scan"/> only when no tap of that key is already
        /// queued, held, in its release gap, or active as a wall-timed tap (<see cref="GameHost.IsScanTapBusy"/>).
        /// Returns true when a press was queued, so timed re-tap loops only advance their retry clock when a press
        /// actually went out and cannot double-queue a toggle/confirm on a slow box.
        /// </summary>
        public static bool TapIfIdle(GameHost host, int scan, int updates = 2) =>
            host.TapUpdatesIfIdle(scan, updates);

        internal static bool TapIfIdle(GameInput input, int scan, int updates = 2) =>
            input.TapUpdatesIfIdle(scan, updates);

        internal static bool TapIfIdle(GameInput input, int scan, int updates, double now) =>
            input.TapUpdatesIfIdle(scan, updates, now);

        /// <summary>
        /// Update-paced retry gate for self-tests that inject a DirectInput scan tap (via
        /// <see cref="GameHost.TapUpdates"/>) or a UI pointer action and wait for the game to act on it. A single tap
        /// can land while a menu is still fading in (for example <c>TkMenuCtrlMain</c>'s 28-tick fade or
        /// <c>Pause_Update</c>'s fade-in) and be ignored; this helper re-fires only after both enough game updates and
        /// enough real time have elapsed for the previous press + release to settle, or after
        /// <see cref="PausedRetrySeconds"/> while the game is paused and updates are stopped. Bounded by the test's
        /// <see cref="SelfTestProgress"/> stall rule.
        /// </summary>
        internal sealed class ScanTapRetry
        {
            public const uint DefaultRetryUpdates = 12;
            public const double DefaultRetrySeconds = 0.35;
            public const double PausedRetrySeconds = 0.6;

            private bool _sent;
            private int _step;
            private int _scan;
            private uint _lastUpdate;
            private double _lastTime;

            public void Reset() => _sent = false;

            public bool ShouldFire(int step, int scan, uint update, double now,
                uint retryUpdates = DefaultRetryUpdates, double retrySeconds = DefaultRetrySeconds)
            {
                if (!_sent || _step != step || _scan != scan || now < _lastTime)
                {
                    _sent = true;
                    _step = step;
                    _scan = scan;
                    _lastUpdate = update;
                    _lastTime = now;
                    return true;
                }
                double elapsed = now - _lastTime;
                uint deltaUpdates = unchecked(update - _lastUpdate);
                bool ready = (deltaUpdates >= retryUpdates && elapsed >= retrySeconds)
                    || (deltaUpdates == 0 && elapsed >= PausedRetrySeconds);
                if (!ready) return false;
                _lastUpdate = update;
                _lastTime = now;
                return true;
            }

            public bool TryTap(GameHost host, int step, int scan, uint update, double now,
                int holdUpdates = 3, uint retryUpdates = DefaultRetryUpdates, double retrySeconds = DefaultRetrySeconds)
                => TryTap(host.Input, step, scan, update, now, holdUpdates, retryUpdates, retrySeconds);

            internal bool TryTap(GameInput input, int step, int scan, uint update, double now,
                int holdUpdates = 3, uint retryUpdates = DefaultRetryUpdates, double retrySeconds = DefaultRetrySeconds)
            {
                if (input.IsScanTapBusy(scan, now)) return false;
                if (!ShouldFire(step, scan, update, now, retryUpdates, retrySeconds)) return false;
                return input.TapUpdatesIfIdle(scan, holdUpdates, now);
            }
        }

        /// <summary>Releases and removes the virtual gamepad if one has been created.</summary>
        public void RemovePad()
        {
            if (_pad != null)
            {
                if (_pad.added)
                {
                    InputSystem.QueueStateEvent(_pad, new GamepadState());
                    InputSystem.RemoveDevice(_pad);
                }
                _pad = null;
            }
        }

        /// <summary>Releases and removes any virtual devices created by this helper.</summary>
        public void Dispose()
        {
            if (_keys != null)
            {
                if (_keys.added)
                {
                    InputSystem.QueueStateEvent(_keys, new KeyboardState());
                    InputSystem.RemoveDevice(_keys);
                }
                _keys = null;
            }
            RemovePad();
        }
    }

    /// <summary>
    /// Enforces <c>--fps-cap=N</c> for slow-box self-test runs. Installed only when the flag is passed, so normal
    /// runs pay nothing.
    /// </summary>
    [DefaultExecutionOrder(2000)]
    internal sealed class SelfTestFpsCap : MonoBehaviour
    {
        private int _cap;
        private int _frames;
        private double _startedAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? raw = GameSettings.Arg("fps-cap");
            bool bareFlag = raw == null && GameSettings.Flag("fps-cap");
            if (raw == null && !bareFlag) return;
            if (bareFlag || SelfTestInput.ParseFpsCap(raw) is not { } cap)
            {
                Debug.LogWarning($"ffx selftest: ignoring invalid --fps-cap{(bareFlag ? "" : "=" + raw)} (expected 1..1000)");
                return;
            }
            if (!SelfTestInput.AllowsFpsCap(Environment.GetCommandLineArgs()))
            {
                Debug.LogWarning($"ffx selftest: ignoring --fps-cap={cap} (self-tests only; ignored on normal runs, benchmarks and background-power checks)");
                return;
            }
            var go = new GameObject("SelfTest FPS cap") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            var runner = go.AddComponent<SelfTestFpsCap>();
            runner._cap = cap;
        }

        private void Start()
        {
            _startedAt = Time.realtimeSinceStartupAsDouble;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = _cap;
            Debug.Log($"ffx selftest: fps cap {_cap} (--fps-cap={_cap})");
        }

        private void LateUpdate()
        {
            _frames++;
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != _cap) Application.targetFrameRate = _cap;
        }

        private void OnApplicationQuit()
        {
            double elapsed = Time.realtimeSinceStartupAsDouble - _startedAt;
            if (elapsed > 0.1 && _frames > 0)
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "ffx selftest: fps cap {0} observed {1:F1} fps ({2} frames in {3:F1} s)",
                    _cap, _frames / elapsed, _frames, elapsed));
        }
    }
}
