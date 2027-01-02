using System;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    internal sealed class GameInput : IDisposable
    {
        private readonly bool[] _sentKeys = new bool[256];
        private readonly bool[] _blockedKeys = new bool[256];
        private readonly bool[] _blockedMouse = new bool[5];
        private readonly PadState[] _blockedPads = new PadState[4];
        private bool _pcCaptured;
        private readonly double[] _taps = new double[256];
        private readonly bool[] _mouseButtons = new bool[5];
        private readonly Gamepad[] _pads = new Gamepad[4];
        private readonly PadState[] _sentPads = new PadState[4];
        private readonly PadVibration[] _sentVibration = new PadVibration[4];
        // Lane B333 (double-input-speed): per-event transition tracking so a release+press or press+release
        // inside one Unity frame is never swallowed; all fixed arrays (0 bytes allocated per frame).
        private readonly bool[] _eventKeyLast = new bool[256];
        private readonly bool[] _eventKeySawRelease = new bool[256];
        private readonly bool[] _eventKeySawPress = new bool[256];
        private readonly bool[] _frameRepressed = new bool[256];
        private readonly bool[] _frameSubframe = new bool[256];
        private Keyboard _eventKeyboard;
        private bool _hasEventKeyTransitions;
        private bool _hasFrameKeyTransitions;
        private bool _hasPendingKeyTransitions;
        private long _pollUpdate = -1;
        private double _pollNow;
        private readonly long[] _repressReleaseUntil = new long[256];
        private readonly double[] _repressReleaseAt = new double[256];
        private readonly bool[] _repressPending = new bool[256];
        private readonly long[] _subframeHoldUntil = new long[256];
        private readonly double[] _subframeHoldAt = new double[256];
        private readonly ushort[] _eventPadLast = new ushort[4];
        private readonly ushort[] _eventPadSawRelease = new ushort[4];
        private readonly ushort[] _eventPadSawPress = new ushort[4];
        private readonly ushort[] _padRepressMask = new ushort[4];
        private readonly ushort[] _padRepressPending = new ushort[4];
        private readonly long[] _padRepressUntil = new long[4];
        private readonly double[] _padRepressAt = new double[4];
        private readonly ushort[] _padSubframeMask = new ushort[4];
        private readonly long[] _padSubframeUntil = new long[4];
        private readonly double[] _padSubframeAt = new double[4];
        private bool _disposed;
        internal static int ActiveEventSubscriptions { get; private set; }

        internal GameInput()
        {
            InputSystem.onEvent += OnInputEvent;
            ActiveEventSubscriptions++;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _eventKeyboard = null;
            InputSystem.onEvent -= OnInputEvent;
            ActiveEventSubscriptions--;
        }

        private void OnInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (_disposed) return;
            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) return;
            if (device is Keyboard kb)
            {
                if (!kb.enabled) return;
                if (!ReferenceEquals(kb, _eventKeyboard))
                {
                    // InputSystem.onEvent fires before ProcessEvent updates Keyboard.current and applies the event,
                    // so key.isPressed is still kb's exact pre-event state. Only switch keyboards when an unwithheld
                    // key actually changes state, so idle background keyboards never clobber the active one.
                    bool anyChanged = false;
                    foreach (var key in kb.allKeys)
                    {
                        if (OwnKey(key.keyCode) || ScanCode.Of(key.keyCode) is not int source) continue;
                        if (!InputControlExtensions.ReadValueFromEvent(key, eventPtr, out float v)) continue;
                        if ((v >= 0.5f) != key.isPressed) { anyChanged = true; break; }
                    }
                    if (!anyChanged) return;
                    Array.Clear(_eventKeyLast, 0, _eventKeyLast.Length);
                    foreach (var key in kb.allKeys)
                        if (!OwnKey(key.keyCode) && ScanCode.Of(key.keyCode) is int source)
                            _eventKeyLast[source] = key.isPressed;
                    _eventKeyboard = kb;
                }
                foreach (var key in kb.allKeys)
                {
                    if (OwnKey(key.keyCode) || ScanCode.Of(key.keyCode) is not int source) continue;
                    if (!InputControlExtensions.ReadValueFromEvent(key, eventPtr, out float v)) continue;
                    bool down = v >= 0.5f;
                    bool prev = _eventKeyLast[source];
                    if (down == prev) continue;
                    _eventKeyLast[source] = down;
                    if (down) _eventKeySawPress[source] = true;
                    else _eventKeySawRelease[source] = true;
                    _hasEventKeyTransitions = true;
                }
            }
            else if (device is Gamepad pad)
            {
                int slot = Array.IndexOf(_pads, pad);
                if (slot < 0)
                {
                    var all = Gamepad.all;
                    for (int i = 0; i < all.Count && i < _pads.Length; i++)
                        if (all[i] == pad) { slot = i; break; }
                }
                if ((uint)slot >= (uint)_pads.Length) return;
                ushort prev = _eventPadLast[slot];
                ushort mask = ReadPadButtonsFromEvent(pad, eventPtr, prev);
                if (mask == prev) return;
                _eventPadLast[slot] = mask;
                _eventPadSawRelease[slot] |= (ushort)(prev & ~mask);
                _eventPadSawPress[slot] |= (ushort)(~prev & mask);
            }
        }

        private static ushort ReadPadButtonsFromEvent(Gamepad p, InputEventPtr eventPtr, ushort current)
        {
            static void Bit(ButtonControl b, int bit, InputEventPtr ev, ref ushort m)
            {
                if (!InputControlExtensions.ReadValueFromEvent(b, ev, out float v)) return;
                if (v >= 0.5f) m |= (ushort)bit;
                else m &= (ushort)~bit;
            }
            ushort m = current;
            Bit(p.dpad.up, 1, eventPtr, ref m);
            Bit(p.dpad.down, 2, eventPtr, ref m);
            Bit(p.dpad.left, 4, eventPtr, ref m);
            Bit(p.dpad.right, 8, eventPtr, ref m);
            Bit(p.startButton, 0x10, eventPtr, ref m);
            Bit(p.selectButton, 0x20, eventPtr, ref m);
            Bit(p.leftStickButton, 0x40, eventPtr, ref m);
            Bit(p.rightStickButton, 0x80, eventPtr, ref m);
            Bit(p.leftShoulder, 0x100, eventPtr, ref m);
            Bit(p.rightShoulder, 0x200, eventPtr, ref m);
            Bit(p.buttonSouth, 0x1000, eventPtr, ref m);
            Bit(p.buttonEast, 0x2000, eventPtr, ref m);
            Bit(p.buttonWest, 0x4000, eventPtr, ref m);
            Bit(p.buttonNorth, 0x8000, eventPtr, ref m);
            return m;
        }
        private bool _syntheticPadActive;
        private PadState _syntheticPadSent;
        private bool _lastHorizontalListNav;
        private bool _lastSuppressDirectionalInput;
        private bool _lastSuppressGameMouse;
        private bool _mouseInside;
        private Vector2Int _mousePosition;

        // Update-paced taps (TapUpdates): queued presses per key, the game update a press holds until, and the update
        // a released key stays up until, so the game samples every press down and every release up whatever the
        // frame rate or the machine's load.
        private readonly int[] _queued = new int[256];
        private readonly int[] _queuedHold = new int[256];
        // Lane B476 (menu-cursor-sound): which of a key's queued presses are extra taps of a walk FFXU makes for the
        // player (a bit per press, in queue order), and whether the one held now is. Such a tap is fed quiet: one walk
        // of the game's cursor is one move of the player's and sounds once.
        private readonly uint[] _queuedQuiet = new uint[256];
        private readonly bool[] _holdQuiet = new bool[256];
        /// <summary>Lane B476: presses of each scan code fed to the game as a quiet extra tap of a walk, for the checks.</summary>
        internal static readonly int[] QuietTapsFed = new int[256];
        private readonly long[] _holdUntil = new long[256];
        private readonly long[] _holdLastUpdate = new long[256];
        private readonly long[] _upUntil = new long[256];
        private readonly long[] _upLastUpdate = new long[256];
        // Wall-clock caps on the same: a press that pauses the game (Start, a menu that halts the field) stops the
        // update number, so the release would never come by updates alone. While the game is running (not paused) and
        // has not stepped an update yet (a load/GC hitch), hold up to HitchHoldCap / HitchUpCap so a hitch cannot
        // eat a press or collapse the release gap between two queued presses.
        private readonly double[] _holdLastProgress = new double[256];
        private readonly double[] _upLastProgress = new double[256];
        internal const double HoldCapBase = 0.25, UpCap = 0.1;
        internal const double HitchHoldCap = 2.0, HitchUpCap = 1.0;

        // ---- lane B26 (ops-cameras): the operations menu and the camera modes ----
        /// <summary>Presses of each scan code sent to the game so far (the operations check counts the backslash's).</summary>
        internal static readonly int[] PressesSent = new int[256];
        internal bool SentKeyForTest(int scan) => (uint)scan < (uint)_sentKeys.Length && _sentKeys[scan];
        internal ushort SentPadButtonsForTest(int slot) => (uint)slot < (uint)_sentPads.Length ? _sentPads[slot].Buttons : (ushort)0;
        internal PadState SentPadForTest(int slot) => (uint)slot < (uint)_sentPads.Length ? _sentPads[slot] : default;
        private static readonly bool[] WithholdPending = new bool[256];
        private static bool _hasWithholdPending;
        private static ushort _withholdPadButtonsPending;
        private static bool _blockHeldPending;
        /// <summary>Keeps the player's <paramref name="scan"/> key from the game until it is let go (for views that
        /// consume a game key press themselves, e.g. Confirm during a grid walk or Sphere Grid shortcuts).</summary>
        internal static void WithholdUntilReleased(int scan) { if ((uint)scan < 256) { WithholdPending[scan] = true; _hasWithholdPending = true; } }
        // lane B520 item 2: the cameras ask (after Poll, in their Update) for the pause key to be withheld from the
        // game while Free is drawn; the next Poll takes the ask up before the key loop, as WithholdUntilReleased's
        // pending entries are, and a held key then stays blocked until let go (the loop's own release rule)
        private static bool _withholdPauseKeyPending;
        /// <summary>Lane B520 item 2: withhold the free camera's pause key (as bound) from the game next Poll, until
        /// released. Asked each frame Free is drawn; a no-op outside it (no ask is made).</summary>
        internal static void WithholdPauseKeyNow() => _withholdPauseKeyPending = true;
        /// <summary>Lane B520 item 2: tests: no ask stands.</summary>
        internal static void ClearPauseKeyWithholdForTest() => _withholdPauseKeyPending = false;
        /// <summary>Keeps the player's pad button bit(s) in <paramref name="mask"/> from the game until released.</summary>
        internal static void WithholdPadButtonUntilReleased(ushort mask) { _withholdPadButtonsPending |= mask; }
        /// <summary>Keeps every key, button and pad control held now from the game until it is let go (a menu that
        /// closes while the player still holds Enter or an arrow).</summary>
        internal static void BlockHeldInput() => _blockHeldPending = true;
        /// <summary>None of the player's keys, mouse or pads reach the game (the free camera); views' taps still do.</summary>
        internal static bool HoldAll;
        /// <summary>
        /// The camera modes' input turn (Third and First person): the player's direction (x right, y up) taken into the
        /// game camera's frame as (x', y') = (Turn.x x + Turn.y y, Turn.z x + Turn.w y), for the arrow actions, the d-pad
        /// and the left stick. <see cref="TurnIdentity"/> leaves them as they are.
        /// </summary>
        // TurnIdentity first: static initialisers run in textual order, and Turn set from it while it was still the zero
        // vector turned every arrow into nothing until a camera mode's change (lane B42, the owner's save 41)
        internal static readonly Vector4 TurnIdentity = new Vector4(1, 0, 0, 1);
        internal static Vector4 Turn = TurnIdentity;
        /// <summary>
        /// While a horizontal character selection screen (PartyPicker Select / single-target Target) is active, Left/Right
        /// (keyboard arrow actions, D-pad, and left analog stick) map onto Up/Down (previous/next member) while keeping
        /// Up/Down working as well. Turning this off installs a directional release barrier so a held Left/Right cannot
        /// leak into the next menu's tabs or columns.
        /// </summary>
        internal static bool HorizontalListNav;
        /// <summary>
        /// Lane B293: while a page redraws a game grid in another shape (Overdrive Set Mode's 17-mode grid, or a
        /// multi-row PartyPicker card grid), withholds raw directional controls (arrow keys, rebound directions, WASD
        /// in own-mode, D-pad, and left stick) from reaching the game directly while still allowing the page's driver
        /// to send synthetic taps (<see cref="TapUpdates"/>) and still forwarding Confirm/Cancel/L1/R1. Turning this
        /// off installs a directional release barrier so a held arrow cannot leak into the next menu.
        /// </summary>
        internal static bool SuppressDirectionalInput;
        /// <summary>
        /// While an interactive FFXU canvas owns mouse drag/scroll/click (e.g. Sphere Grid), suppresses raw mouse
        /// forwarding to FFX.exe so dragging/zooming/clicking UI never leaks native mouse events into the game.
        /// </summary>
        internal static bool SuppressGameMouse;
        /// <summary>The arrow actions and the XInput d-pad bits share one layout here: up 1, down 2, left 4, right 8.</summary>
        private const int ArrowUp = 0xc8, ArrowDown = 0xd0, ArrowLeft = 0xcb, ArrowRight = 0xcd;
        private const int StickNavDeadzone = 6000;

        /// <summary>The pad actions the game takes as Confirm, Cancel, L1 and R1.</summary>
        internal const int PadConfirmAction = 0x1000, PadCancelAction = 0x2000, PadL1Action = 0x100, PadR1Action = 0x200;
        internal const int L1Action = 0x1f, R1Action = 0x20;
        internal const int L2Action = 0xc9, R2Action = 0xd1;

        /// <summary>Whether a keyboard action is one the game's menus take as Confirm (its Confirm key, C, or Enter, the
        /// scan the menu drivers tap).</summary>
        internal static bool IsConfirmKeyAction(int action) => action is ConfirmAction or 0x1c;

        /// <summary>Whether a keyboard action is the game's Cancel action (X, Q in own-mode, or a rebound Cancel key).</summary>
        internal static bool IsCancelKeyAction(int action) => action == CancelAction;

        /// <summary>
        /// Lane B293 review: whether the player pressed, this frame, a key or pad button the game would take as
        /// Confirm (after the player's bindings and own-mode keys). Zero allocation.
        /// </summary>
        internal static bool ConfirmPressedThisFrame() => FfxuKeys.ScreenInputFree() && ScanConfirm(withhold: false, includeHeld: false);

        /// <summary>
        /// Keeps every Confirm control pressed this frame from the game until it is let go (a page that answers the
        /// press itself, e.g. by walking the game's cursor to the drawn highlight first). Call before <see cref="Poll"/>.
        /// </summary>
        internal static void WithholdConfirmPress() => ScanConfirm(withhold: true, includeHeld: false);

        /// <summary>
        /// Lane B374 review: keeps every Confirm control currently held (keyboard or any connected pad) from reaching
        /// the game until released, so a Confirm held across an unpause or menu open cannot emit a rising edge at 0 gil.
        /// </summary>
        internal static void WithholdHeldConfirm() => ScanConfirm(withhold: true, includeHeld: true);

        /// <summary>Lane B392: whether the player pressed a game Cancel key or pad button this frame. Zero allocation.</summary>
        internal static bool CancelPressedThisFrame() => FfxuKeys.ScreenInputFree() && ScanCancel(withhold: false);

        /// <summary>Lane B392: keeps every Cancel control pressed this frame from the game until released. Call before <see cref="Poll"/>.</summary>
        internal static void WithholdCancelPress() => ScanCancel(withhold: true);

        private static bool IsOwnModeWalkKey(Key keyCode)
        {
            if (!OwnModeDrawn && Turn == TurnIdentity) return false;
            for (int i = 0; i < WasdArrows.Length; i++)
                if (FfxuKeys.KeyOf(WasdArrows[i].Item1) == keyCode) return true;
            return false;
        }

        /// <summary>
        /// Lane B392: returns -1 (L1) or +1 (R1) if the player pressed a shoulder key or pad button this frame (0 none),
        /// optionally withholding it from the game until released. Zero allocation.
        /// </summary>
        internal static int ReadShoulderPress(bool withhold, bool includeHeld = false)
        {
            if (!FfxuKeys.ScreenInputFree()) return 0; // lane B572 review: the screen gate
            int dir = 0;
            var prefs = UserSettings.Current;
            var kb = Keyboard.current;
            if (kb != null && !SpeedChord(kb))
            {
                foreach (var key in kb.allKeys)
                {
                    if (!(key.wasPressedThisFrame || (includeHeld && key.isPressed)) || OwnKey(key.keyCode) || IsOwnModeWalkKey(key.keyCode) || ScanCode.Of(key.keyCode) is not int source) continue;
                    int own = OwnModeKeys ? OwnModeAction(source) : -1;
                    int action = own >= 0 ? own : ActionOf(prefs, source, false);
                    if (action == L1Action)
                    {
                        if (dir == 0) dir = -1;
                        if (withhold) WithholdUntilReleased(source);
                    }
                    else if (action == R1Action)
                    {
                        if (dir == 0) dir = 1;
                        if (withhold) WithholdUntilReleased(source);
                    }
                }
            }
            var pads = Gamepad.all;
            for (int p = 0; p < pads.Count; p++)
            {
                var pad = pads[p];
                if (pad == null) continue;
                for (int bit = 0; bit < PadCount; bit++)
                {
                    int source = 1 << bit;
                    int target = ActionOf(prefs, source, true);
                    if (target != PadL1Action && target != PadR1Action) continue;
                    var btn = PadButton(pad, source);
                    if (btn == null || !(btn.wasPressedThisFrame || (includeHeld && btn.isPressed))) continue;
                    if (dir == 0) dir = target == PadL1Action ? -1 : 1;
                    if (withhold) WithholdPadButtonUntilReleased((ushort)source);
                }
            }
            return dir;
        }

        private static byte _withholdTriggersPending;

        /// <summary>
        /// Lane B509: withholds the pad's L2 (left) and R2 (right) triggers from the game until each is released.
        /// The game reads any non-zero trigger as L2 / R2, so a held trigger stays at 0 until it is fully let go.
        /// </summary>
        internal static void WithholdPadTriggers(bool left, bool right)
        {
            if (left) _withholdTriggersPending |= 1;
            if (right) _withholdTriggersPending |= 2;
        }

        /// <summary>
        /// Lane B509: -1 (L2) or +1 (R2) if the player pressed a page key this frame (0: none): a key bound to L2 or
        /// R2, or the pad's triggers. <paramref name="withhold"/> keeps it from the game until released, for a page
        /// that pages a list its own way. Zero allocation.
        /// </summary>
        internal static int ReadPagePress(bool withhold)
        {
            if (!FfxuKeys.ScreenInputFree()) return 0; // lane B572 review: the screen gate
            int dir = 0;
            var prefs = UserSettings.Current;
            var kb = Keyboard.current;
            if (kb != null && !SpeedChord(kb))
            {
                foreach (var key in kb.allKeys)
                {
                    if (!key.wasPressedThisFrame || OwnKey(key.keyCode) || IsOwnModeWalkKey(key.keyCode)
                        || ScanCode.Of(key.keyCode) is not int source) continue;
                    int own = OwnModeKeys ? OwnModeAction(source) : -1;
                    int action = own >= 0 ? own : ActionOf(prefs, source, false);
                    if (action != L2Action && action != R2Action) continue;
                    if (dir == 0) dir = action == L2Action ? -1 : 1;
                    if (withhold) WithholdUntilReleased(source);
                }
            }
            var pads = Gamepad.all;
            bool left = false, right = false;
            for (int p = 0; p < pads.Count; p++)
            {
                var pad = pads[p];
                if (pad == null) continue;
                left |= !ModWindowInput.LeftTrigger && pad.leftTrigger.wasPressedThisFrame; // lane B610
                right |= !ModWindowInput.RightTrigger && pad.rightTrigger.wasPressedThisFrame;
            }
            if (left || right)
            {
                if (dir == 0) dir = left ? -1 : 1;
                if (withhold) WithholdPadTriggers(left, right);
            }
            return dir;
        }

        /// <summary>Lane B392: withholds currently pressed Left/Right keys and D-pad bits from the game until released.</summary>
        internal static void WithholdHorizontalPress()
        {
            var prefs = UserSettings.Current;
            var kb = Keyboard.current;
            if (kb != null && !SpeedChord(kb))
            {
                foreach (var key in kb.allKeys)
                {
                    if (!key.isPressed || OwnKey(key.keyCode) || ScanCode.Of(key.keyCode) is not int source) continue;
                    int own = OwnModeKeys ? OwnModeAction(source) : -1;
                    int scan = own >= 0 ? own : ActionOf(prefs, source, false);
                    if (scan == ArrowLeft || scan == ArrowRight) WithholdUntilReleased(source);
                }
                if (OwnModeDrawn)
                {
                    if (FfxuKeys.Held(kb, FfxuAction.MoveLeft))
                    {
                        int sc = FfxuKeys.ScanOf(FfxuAction.MoveLeft);
                        if (sc > 0) WithholdUntilReleased(sc);
                    }
                    if (FfxuKeys.Held(kb, FfxuAction.MoveRight))
                    {
                        int sc = FfxuKeys.ScanOf(FfxuAction.MoveRight);
                        if (sc > 0) WithholdUntilReleased(sc);
                    }
                }
            }
            var pads = Gamepad.all;
            for (int p = 0; p < pads.Count; p++)
            {
                var pad = pads[p];
                if (pad == null) continue;
                for (int bit = 0; bit < PadCount; bit++)
                {
                    int source = 1 << bit;
                    int target = ActionOf(prefs, source, true);
                    if (target != 4 && target != 8) continue;
                    var btn = PadButton(pad, source);
                    if (btn != null && btn.isPressed) WithholdPadButtonUntilReleased((ushort)source);
                }
            }
        }

        /// <summary>Lane B597: whether a pad button the player has on <paramref name="action"/> (<see cref="PadConfirmAction"/>,
        /// <see cref="PadCancelAction"/>) went down this frame, on any pad. No gate of its own. Zero allocation.</summary>
        internal static bool PadPressedThisFrame(int action)
        {
            var prefs = UserSettings.Current;
            var pads = Gamepad.all;
            for (int p = 0; p < pads.Count; p++)
            {
                if (pads[p] is not { } pad) continue;
                for (int bit = 0; bit < PadCount; bit++)
                    if (ActionOf(prefs, 1 << bit, true) == action && PadButton(pad, 1 << bit)?.wasPressedThisFrame == true) return true;
            }
            return false;
        }

        private static bool ScanCancel(bool withhold)
        {
            bool any = false;
            var prefs = UserSettings.Current;
            var kb = Keyboard.current;
            if (kb != null && !SpeedChord(kb))
            {
                foreach (var key in kb.allKeys)
                {
                    if (!key.wasPressedThisFrame || OwnKey(key.keyCode) || IsOwnModeWalkKey(key.keyCode) || ScanCode.Of(key.keyCode) is not int source) continue;
                    int own = OwnModeKeys ? OwnModeAction(source) : -1;
                    int action = own >= 0 ? own : ActionOf(prefs, source, false);
                    if (!IsCancelKeyAction(action)) continue;
                    any = true;
                    if (withhold) WithholdUntilReleased(source);
                }
            }
            var pads = Gamepad.all;
            for (int p = 0; p < pads.Count; p++)
            {
                var pad = pads[p];
                if (pad == null) continue;
                for (int bit = 0; bit < PadCount; bit++)
                {
                    int source = 1 << bit;
                    if (ActionOf(prefs, source, true) != PadCancelAction) continue;
                    var btn = PadButton(pad, source);
                    if (btn == null || !btn.wasPressedThisFrame) continue;
                    any = true;
                    if (withhold) WithholdPadButtonUntilReleased((ushort)source);
                }
            }
            return any;
        }

        private static bool ScanConfirm(bool withhold, bool includeHeld)
        {
            bool any = false;
            var prefs = UserSettings.Current;
            var kb = Keyboard.current;
            if (kb != null && !SpeedChord(kb))
            {
                foreach (var key in kb.allKeys)
                {
                    if (!(key.wasPressedThisFrame || (includeHeld && key.isPressed)) || OwnKey(key.keyCode) || IsOwnModeWalkKey(key.keyCode) || ScanCode.Of(key.keyCode) is not int source) continue;
                    int own = OwnModeKeys ? OwnModeAction(source) : -1;
                    int action = own >= 0 ? own : ActionOf(prefs, source, false);
                    if (!IsConfirmKeyAction(action)) continue;
                    any = true;
                    if (withhold) WithholdUntilReleased(source);
                }
            }
            var pads = Gamepad.all;
            for (int p = 0; p < pads.Count; p++)
            {
                var pad = pads[p];
                if (pad == null) continue;
                for (int bit = 0; bit < PadCount; bit++)
                {
                    int source = 1 << bit;
                    if (ActionOf(prefs, source, true) != PadConfirmAction) continue;
                    var btn = PadButton(pad, source);
                    if (btn == null || !(btn.wasPressedThisFrame || (includeHeld && btn.isPressed))) continue;
                    any = true;
                    if (withhold) WithholdPadButtonUntilReleased((ushort)source);
                }
            }
            return any;
        }

        /// <summary>The pad control behind a raw pad bit (the mapping <see cref="ReadPad"/> uses), or null.</summary>
        internal static ButtonControl? PadButton(Gamepad p, int bit) => bit switch
        {
            0x1 => p.dpad.up, 0x2 => p.dpad.down, 0x4 => p.dpad.left, 0x8 => p.dpad.right,
            0x10 => p.startButton, 0x20 => p.selectButton, 0x40 => p.leftStickButton, 0x80 => p.rightStickButton,
            0x100 => p.leftShoulder, 0x200 => p.rightShoulder,
            0x1000 => p.buttonSouth, 0x2000 => p.buttonEast, 0x4000 => p.buttonWest, 0x8000 => p.buttonNorth,
            _ => null,
        };

        /// <summary>Clears directional bits (D-pad 0..3) and left stick from a pad packet (lane B293).</summary>
        internal static void SuppressPadDirections(ref PadState state)
        {
            state.Buttons &= unchecked((ushort)~0x0f);
            state.ThumbLX = 0;
            state.ThumbLY = 0;
        }

        /// <summary>
        /// Reads the player's currently-held cardinal direction from keyboard (arrow actions, rebound arrow controls,
        /// WASD in own-mode, ignoring Ctrl+Shift speed chords) and gamepad (D-pad and left stick), zero allocation.
        /// </summary>
        internal static UI.FieldMenu.MenuNavDirection ReadHeldDirection()
        {
            if (!FfxuKeys.ScreenInputFree()) return UI.FieldMenu.MenuNavDirection.None; // lane B572 review: the screen gate
            bool up = false, dn = false, lt = false, rt = false;
            var kb = Keyboard.current;
            var prefs = UserSettings.Current;
            if (kb != null && !SpeedChord(kb))
            {
                foreach (var key in kb.allKeys)
                {
                    if (!key.isPressed || OwnKey(key.keyCode) || ScanCode.Of(key.keyCode) is not int source) continue;
                    int own = OwnModeKeys ? OwnModeAction(source) : -1;
                    int scan = own >= 0 ? own : ActionOf(prefs, source, false);
                    if (scan == ArrowUp) up = true;
                    else if (scan == ArrowDown) dn = true;
                    else if (scan == ArrowLeft) lt = true;
                    else if (scan == ArrowRight) rt = true;
                }
                if (OwnModeDrawn)
                {
                    if (FfxuKeys.Held(kb, FfxuAction.MoveForward)) up = true;
                    if (FfxuKeys.Held(kb, FfxuAction.MoveBack)) dn = true;
                    if (FfxuKeys.Held(kb, FfxuAction.MoveLeft)) lt = true;
                    if (FfxuKeys.Held(kb, FfxuAction.MoveRight)) rt = true;
                }
            }
            var pad = Gamepad.current;
            if (pad != null)
            {
                var raw = ReadPad(pad);
                for (int bit = 0; bit < PadCount; bit++)
                {
                    int source = 1 << bit;
                    if ((raw.Buttons & source) == 0) continue;
                    int target = ActionOf(prefs, source, true);
                    if (target == 1) up = true;
                    else if (target == 2) dn = true;
                    else if (target == 4) lt = true;
                    else if (target == 8) rt = true;
                }
                int ax = Math.Abs((int)raw.ThumbLX);
                int ay = Math.Abs((int)raw.ThumbLY);
                if (ax > StickNavDeadzone || ay > StickNavDeadzone)
                {
                    if (ay >= ax)
                    {
                        if (raw.ThumbLY > 0) up = true; else dn = true;
                    }
                    else
                    {
                        if (raw.ThumbLX < 0) lt = true; else rt = true;
                    }
                }
            }
            if (up && !dn) return UI.FieldMenu.MenuNavDirection.Up;
            if (dn && !up) return UI.FieldMenu.MenuNavDirection.Down;
            if (lt && !rt) return UI.FieldMenu.MenuNavDirection.Left;
            if (rt && !lt) return UI.FieldMenu.MenuNavDirection.Right;
            return UI.FieldMenu.MenuNavDirection.None;
        }
        internal static void ProjectHorizontalDirections(ref bool up, ref bool down, ref bool left, ref bool right)
        {
            if (left) up = true;
            if (right) down = true;
            left = false;
            right = false;
        }

        /// <summary>Projects XInput D-pad Left/Right (bits 4/8) onto Up/Down (bits 1/2), clearing Left/Right.</summary>
        internal static ushort ProjectHorizontalDpad(ushort buttons)
        {
            bool left = (buttons & 4) != 0;
            bool right = (buttons & 8) != 0;
            if (left) buttons |= 1;
            if (right) buttons |= 2;
            return (ushort)(buttons & ~(4 | 8));
        }

        /// <summary>
        /// Projects left-stick horizontal deflection onto vertical axis (Left -> +Y/Up, Right -> -Y/Down) when horizontal
        /// exceeds vertical and deadzone, clearing X so stray horizontal tilt never leaks.
        /// </summary>
        internal static void ProjectHorizontalStick(ref short lx, ref short ly)
        {
            int ax = Math.Abs((int)lx);
            int ay = Math.Abs((int)ly);
            if (ax > StickNavDeadzone && ax >= ay)
            {
                int mappedY = Math.Clamp(-(int)lx, short.MinValue, short.MaxValue);
                ly = (short)mappedY;
                lx = 0;
            }
            else if (ax > StickNavDeadzone)
            {
                lx = 0;
            }
        }
        // lane B54: the walk keys are FFXU's table's (W/A/S/D by default, rebindable)
        private static readonly (FfxuAction, int)[] WasdArrows =
        {
            (FfxuAction.MoveForward, ArrowUp), (FfxuAction.MoveLeft, ArrowLeft),
            (FfxuAction.MoveBack, ArrowDown), (FfxuAction.MoveRight, ArrowRight),
        };

        /// <summary>
        /// Lane B41: Third or First person is asked. Tab is then FFXU's (the camera lock), and E, Q and R press the
        /// game's confirm, cancel and triangle (the actions C, X and V send; a rebound key's action is replaced, as
        /// WASD's is). The game's default table binds nothing to Tab, E or R; Q is its PC button 39 (bit 0x10000000,
        /// with A, Home and End the PC-only extras), which these modes take over as they take A for walking.
        /// </summary>
        internal static bool OwnModeKeys;
        /// <summary>Lane B41: Third or First person is drawn (with the camera lock on, also through a talk, when the
        /// input turn is off): W/A/S/D stay the arrows there, so they move a choice's cursor rather than sending the
        /// game's booster, L1 and R1.</summary>
        internal static bool OwnModeDrawn;
        internal const int ConfirmAction = 0x2e, CancelAction = 0x2d, TriangleAction = 0x2f;
        /// <summary>The action an own-mode key (by its scan code: E 0x12, Q 0x10, R 0x13, Tab 0x0f) sends instead of
        /// its binding (0: nothing, Tab), or -1 when the key is not one of them.</summary>
        internal static int OwnModeAction(int scan) => FfxuKeys.ModeAction(scan); // lane B54: the table's keys

        // ---- lane B70 (click-to-move): synthetic analog left stick and field click take-over ----
        /// <summary>Analog left stick (x right, y forward in active view frame, [-1, 1]) driven by click-to-move;
        /// merged into pad 0 before <see cref="Turn"/> is applied. Any real key or pad input wins.</summary>
        internal static Vector2 SyntheticStick;
        /// <summary>Lane B588 (diagnostics): <see cref="Poll"/> calls so far, and what held the player's input back at the
        /// last one, as bits: 1 unfocused, 2 a view captures it, 4 the PC menu, 8 <see cref="HoldAll"/>, 16 a real pad 0
        /// (the synthetic stick rides on it), 32 directions suppressed. 0: the stick reaches the game.</summary>
        internal static int Polls, LastPollGates;
        /// <summary>Invoked right before polling mouse buttons so click-to-move can claim a field click before the game sees it.
        /// Lane B587: several screens hook it (click-to-move, the airship top menu): add and remove with += and -=.</summary>
        internal static Action? BeforeMousePoll;
        private static int _withholdMouseMaskPending;
        /// <summary>
        /// A non-owned key cancels a click-to-move walk only when it went down this frame (the control, or the same-frame
        /// press collector). A key already held — Shift, a resting finger — does not. WASD and the arrows still cancel
        /// when they are pressed, because that press is a new one.
        /// </summary>
        internal static bool KeyCancelsWalk(bool blocked, bool wasPressedThisFrame, bool sawPressEvent) =>
            !blocked && (wasPressedThisFrame || sawPressEvent);

        /// <summary>A press inside an open overlay's laid-out bounds (panel space). A hidden or empty layer claims nothing.</summary>
        internal static bool OverlayPressInside(bool open, Rect bounds, Vector2 panelPoint) =>
            open && bounds.width > 1f && bounds.height > 1f && bounds.Contains(panelPoint);

        /// <summary>
        /// Whether a left press at <paramref name="screenPos"/> (Input System, y up) is inside an open menu overlay's
        /// full-screen layer, so <see cref="MousePoll"/> must not forward it to the game.
        /// </summary>
        internal static bool ClaimsOverlayPress(bool open, VisualElement layer, Vector2 screenPos)
        {
            if (!open || layer == null || layer.panel == null) return false;
            if (layer.resolvedStyle.display == DisplayStyle.None) return false;
            if (layer.pickingMode != PickingMode.Position) return false;
            var at = RuntimePanelUtils.ScreenToPanel(layer.panel, new Vector2(screenPos.x, Screen.height - screenPos.y));
            return OverlayPressInside(true, layer.worldBound, at);
        }

        /// <summary>Withholds mouse button 0 (left click) from the game until it is released.</summary>
        internal static void WithholdLeftMouse() => WithholdMouseButton(0);
        /// <summary>Withholds mouse button <paramref name="index"/> (0..4) from the game until released.</summary>
        internal static void WithholdMouseButton(int index) { if ((uint)index < 5) _withholdMouseMaskPending |= 1 << index; }
        /// <summary>Whether the last <see cref="Poll"/> saw a real player key go down (not a key already held), a real pad stick, or a real pad button/trigger.</summary>
        internal static bool LastPollHadRealKey { get; private set; }
        internal static bool LastPollHadRealStick { get; private set; }
        internal static bool LastPollHadRealPadButton { get; private set; }
        /// <summary>Wheel messages sent to the game (a mod window under the pointer keeps them: <see cref="ModWindowInput"/>).</summary>
        internal static int WheelsSent { get; private set; }
        /// <summary>Count of left-mouse button press transitions sent to the game (for click-takeover verification).</summary>
        internal static int LeftMousePressesSent { get; private set; }
        /// <summary>Synthetic pad-0 packets sent (review: a player who never clicks must send none, so slot 0 never
        /// attaches and no device-arrival message reaches the game).</summary>
        internal static int SyntheticPadPackets { get; private set; }

        /// <summary>What holds the player's input back now (lane B42's self-check and its log lines).</summary>
        internal string Describe()
        {
            int blocked = 0;
            foreach (bool b in _blockedKeys) if (b) blocked++;
            int sent = 0;
            foreach (bool b in _sentKeys) if (b) sent++;
            return $"pcCaptured {_pcCaptured}, holdAll {HoldAll}, turn {Turn}, blocked keys {blocked}, keys sent down {sent}, " +
                $"up sent {_sentKeys[ArrowUp]}, blockHeldPending {_blockHeldPending}";
        }

        public void Tap(int scan, double until)
        {
            if ((uint)scan > 255 || scan <= 1 || _pcCaptured) return;
            _taps[scan] = Math.Max(until, _taps[scan]);
        }

        /// <summary>
        /// The one scan code whose update-paced taps (<see cref="TapUpdates"/>) are dropped instead of queued; -1,
        /// always, unless a self-test plants a stall (lane B213: <c>--selftest-cutscene-skip --skip-plant-stall</c>
        /// drops Confirm, so a line that waits for it never advances and the check's stall rule must fail). A test
        /// seam, never a setting: nothing else writes it.
        /// </summary>
        internal static int DroppedTapScan = -1;

        /// <summary>
        /// Queues one press of <paramref name="scan"/> held for <paramref name="updates"/> of the game's updates, then
        /// released for at least two before the next queued press of the same key: taps measured in the game's
        /// updates, not wall time, so none is missed when updates come slowly.
        /// </summary>
        public void TapUpdates(int scan, int updates) => TapUpdates(scan, updates, quiet: false);

        /// <summary>
        /// The same press. Lane B476: <paramref name="quiet"/> queues an extra tap of a walk FFXU makes of the game's
        /// cursor for the player; the game's cursor sound is not started for it
        /// (<see cref="StepPacedTap(int, long, double, bool, bool, out bool)"/>).
        /// </summary>
        public void TapUpdates(int scan, int updates, bool quiet)
        {
            if ((uint)scan > 255 || scan <= 1 || _pcCaptured || scan == DroppedTapScan) return;
            if (quiet) _queuedQuiet[scan] |= 1u << Math.Min(_queued[scan], 31); // the tap's place in the queue
            _queued[scan]++;
            _queuedHold[scan] = Math.Max(1, updates);
        }

        /// <summary>Clears any queued or held synthetic tap for <paramref name="scan"/>.</summary>
        public void ClearTap(int scan)
        {
            if ((uint)scan > 255) return;
            _taps[scan] = 0;
            _queued[scan] = 0;
            _queuedQuiet[scan] = 0;
            _holdQuiet[scan] = false;
            _holdUntil[scan] = 0;
            _holdLastUpdate[scan] = 0;
            _holdLastProgress[scan] = 0;
        }

        /// <summary>True while <paramref name="scan"/> has a queued, held, release-gap, or wall-timed synthetic tap in flight.</summary>
        internal bool IsScanTapBusy(int scan) => IsScanTapBusy(scan, Time.realtimeSinceStartupAsDouble);

        /// <summary>Pure overload of <see cref="IsScanTapBusy(int)"/> with an explicit clock for EditMode tests.</summary>
        internal bool IsScanTapBusy(int scan, double now) =>
            (uint)scan < 256 && (_queued[scan] > 0 || _holdUntil[scan] > 0 || _upUntil[scan] > 0 || _taps[scan] > now);

        /// <summary>
        /// Queues one update-paced press of <paramref name="scan"/> only when no synthetic tap of that key is already
        /// queued, held, in its release gap, or active as a wall-timed tap (<see cref="IsScanTapBusy(int, double)"/>).
        /// Returns true when a press was queued; false when <paramref name="scan"/> was busy or out of range, and when
        /// <see cref="TapUpdates"/> drops the press (the game holds the PC's input, or <see cref="DroppedTapScan"/> is
        /// that scan).
        /// </summary>
        internal bool TapUpdatesIfIdle(int scan, int updates = 2) =>
            TapUpdatesIfIdle(scan, updates, Time.realtimeSinceStartupAsDouble);

        internal bool TapUpdatesIfIdle(int scan, int updates, double now) =>
            TapUpdatesIfIdle(scan, updates, quiet: false, now);

        /// <summary>
        /// The same press. Lane B476: <paramref name="quiet"/> queues an extra tap of a walk FFXU makes of the game's
        /// cursor for the player (<see cref="TapUpdates(int, int, bool)"/>).
        /// </summary>
        internal bool TapUpdatesIfIdle(int scan, int updates, bool quiet) =>
            TapUpdatesIfIdle(scan, updates, quiet, Time.realtimeSinceStartupAsDouble);

        /// <summary>The same, with the clock given for EditMode tests.</summary>
        internal bool TapUpdatesIfIdle(int scan, int updates, bool quiet, double now)
        {
            if ((uint)scan > 255 || scan <= 1 || IsScanTapBusy(scan, now)) return false;
            int queued = _queued[scan];
            TapUpdates(scan, updates, quiet);
            return _queued[scan] > queued;
        }

        /// <summary>
        /// Steps one update-paced synthetic tap (<see cref="TapUpdates"/>) for <paramref name="scan"/> and returns
        /// whether the key should be held down on this frame. Pure state transition so EditMode tests can verify
        /// hitch-safe hold/release pacing without a native game handle. <paramref name="focused"/> says whether taps
        /// may go to the game at all (<see cref="Gates"/>: the window's focus, or FFXU's own input).
        /// </summary>
        internal bool StepPacedTap(int scan, long update, double now, bool focused, bool paused) =>
            StepPacedTap(scan, update, now, focused, paused, out _);

        /// <summary>
        /// Lane B476: <paramref name="quiet"/> is true when this call began the hold of a press that was queued quiet
        /// (<see cref="TapUpdates(int, int, bool)"/>): the frontend then keeps the game's cursor sound from starting
        /// for that tap.
        /// </summary>
        internal bool StepPacedTap(int scan, long update, double now, bool focused, bool paused, out bool quiet)
        {
            quiet = false;
            bool paced = false;
            if (_holdUntil[scan] != 0)
            {
                bool holdExpired = false;
                if (update >= _holdUntil[scan]) holdExpired = true;
                else if (update != _holdLastUpdate[scan] || now < _holdLastProgress[scan])
                {
                    _holdLastUpdate[scan] = update;
                    _holdLastProgress[scan] = now;
                }
                else holdExpired = now - _holdLastProgress[scan] >= (paused ? HoldCapBase : HitchHoldCap);

                if (holdExpired)
                {
                    _holdUntil[scan] = 0;
                    _holdQuiet[scan] = false; // the quiet was the held tap's: nothing pressed after it is the walk's
                    _upUntil[scan] = update + 2;
                    _upLastUpdate[scan] = update;
                    _upLastProgress[scan] = now;
                }
                else paced = true;
            }
            bool upDone;
            if (_upUntil[scan] == 0 || update >= _upUntil[scan])
            {
                _upUntil[scan] = 0;
                upDone = true;
            }
            else if (update != _upLastUpdate[scan] || now < _upLastProgress[scan])
            {
                _upLastUpdate[scan] = update;
                _upLastProgress[scan] = now;
                upDone = false;
            }
            else
            {
                upDone = now - _upLastProgress[scan] >= (paused ? UpCap : HitchUpCap);
                if (upDone) _upUntil[scan] = 0;
            }
            if (_holdUntil[scan] == 0 && _queued[scan] > 0 && update >= 0 && upDone && focused)
            {
                _queued[scan]--;
                _holdQuiet[scan] = (_queuedQuiet[scan] & 1) != 0;
                _queuedQuiet[scan] >>= 1;
                quiet = _holdQuiet[scan];
                _holdUntil[scan] = update + _queuedHold[scan];
                _holdLastUpdate[scan] = update;
                _holdLastProgress[scan] = now;
                paced = true;
            }
            return focused && paced;
        }

        /// <summary>
        /// FFXU's own keys, never the game's: Escape (the PC menu, or back), Minus (the FPS HUD), and gd-ffx's
        /// F7 (RemasterKey), F8 (Replacements.Key), F9 (FpsKey), F10 (OptionsKey), F11 (FullscreenKey),
        /// F12 (DebugKey). F1 to F4 are the game's boosters. The game binds nothing to Minus by default.
        /// [ and ] step the game speed (the game's default table binds neither, DIK 0x1a and 0x1b).
        /// F6 is the quick save (lane B14): the game's default tables bind nothing to it (DIK 0x40; F5 is its HUD toggle).
        /// </summary>
        /// <remarks>Lane B54: the keys are FFXU's table's (<see cref="FfxuKeys"/>), so a rebound action's new key is
        /// kept from the game and its old key goes to the game again. M (the room map, lane B12) is one of them.</remarks>
        public static bool OwnKey(Key key) => FfxuKeys.Withheld(key);

        /// <summary>Ctrl+Shift with Up, Down or Right controls game speed and cutscene skip: while both modifiers are down, the arrows are FFXU's.</summary>
        internal static bool SpeedChord(Keyboard k) => k != null && k.ctrlKey.isPressed && k.shiftKey.isPressed;
        private static bool IsArrow(Key key) => key is Key.UpArrow or Key.DownArrow or Key.LeftArrow or Key.RightArrow;

        private static readonly int[] PadBits = { 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 4096, 8192, 16384, 32768 };
        private static readonly string[] PadNames = { "D-pad up", "D-pad down", "D-pad left", "D-pad right", "Start", "Select", "Left stick", "Right stick", "L1", "R1", "South", "East", "West", "North" };
        internal static int PressedPad(Gamepad pad)
        {
            if (pad == null) return 0;
            if (pad.dpad.up.wasPressedThisFrame) return 1;
            if (pad.dpad.down.wasPressedThisFrame) return 2;
            if (pad.dpad.left.wasPressedThisFrame) return 4;
            if (pad.dpad.right.wasPressedThisFrame) return 8;
            if (pad.startButton.wasPressedThisFrame) return 16;
            if (pad.selectButton.wasPressedThisFrame) return 32;
            if (pad.leftStickButton.wasPressedThisFrame) return 64;
            if (pad.rightStickButton.wasPressedThisFrame) return 128;
            if (pad.leftShoulder.wasPressedThisFrame) return 256;
            if (pad.rightShoulder.wasPressedThisFrame) return 512;
            if (pad.buttonSouth.wasPressedThisFrame) return 4096;
            if (pad.buttonEast.wasPressedThisFrame) return 8192;
            if (pad.buttonWest.wasPressedThisFrame) return 16384;
            return pad.buttonNorth.wasPressedThisFrame ? 32768 : 0;
        }

        /// <summary>Held directional input from D-pad or left stick (1 Up, 2 Down, 4 Left, 8 Right, 0 None; lane B359).</summary>
        internal static int HeldPadDir(Gamepad pad)
        {
            int mask = HeldPadDirMask(pad);
            if ((mask & 1) != 0) return 1;
            if ((mask & 2) != 0) return 2;
            if ((mask & 4) != 0) return 4;
            if ((mask & 8) != 0) return 8;
            return 0;
        }

        /// <summary>Bitmask of held directional inputs from D-pad or left stick (1 Up, 2 Down, 4 Left, 8 Right; lane B359).</summary>
        internal static int HeldPadDirMask(Gamepad pad)
        {
            if (pad == null) return 0;
            int mask = 0;
            var stick = pad.leftStick.ReadValue();
            if (pad.dpad.up.isPressed || stick.y > 0.55f) mask |= 1;
            else if (pad.dpad.down.isPressed || stick.y < -0.55f) mask |= 2;
            if (pad.dpad.left.isPressed || stick.x < -0.55f) mask |= 4;
            else if (pad.dpad.right.isPressed || stick.x > 0.55f) mask |= 8;
            return mask;
        }

        /// <summary>Bitmask of freshly pressed directional inputs from D-pad or left stick (1 Up, 2 Down, 4 Left, 8 Right; lane B359).</summary>
        internal static int FreshPadDirMask(Gamepad pad)
        {
            if (pad == null) return 0;
            int mask = 0;
            if (pad.dpad.up.wasPressedThisFrame || pad.leftStick.up.wasPressedThisFrame) mask |= 1;
            if (pad.dpad.down.wasPressedThisFrame || pad.leftStick.down.wasPressedThisFrame) mask |= 2;
            if (pad.dpad.left.wasPressedThisFrame || pad.leftStick.left.wasPressedThisFrame) mask |= 4;
            if (pad.dpad.right.wasPressedThisFrame || pad.leftStick.right.wasPressedThisFrame) mask |= 8;
            return mask;
        }

        /// <summary>The game's actions on the Controls page's Gameplay column, by their default key (harness.md, "Input
        /// facts"): the scan code each sends.</summary>
        internal static readonly (int Action, string Name)[] KeyActions =
        {
            (0xc8, "Up"), (0xd0, "Down"), (0xcb, "Left"), (0xcd, "Right"), (0x2e, "Confirm"), (0x2d, "Cancel"),
            (0x2c, "Square"), (0x2f, "Field menu"), (0x30, "Start"), (0x31, "Select"), (0x1f, "L1"), (0x20, "R1"), (0xc9, "L2"), (0xd1, "R2"),
        };
        /// <summary>The game's pad buttons on the Gameplay column (the PS2 pad word's bits).</summary>
        internal static readonly (int Action, string Name)[] PadActions =
        {
            (1, "Up"), (2, "Down"), (4, "Left"), (8, "Right"), (0x10, "Start"), (0x20, "Select"), (0x100, "L1"), (0x200, "R1"),
            (0x1000, "South"), (0x2000, "East"), (0x4000, "West"), (0x8000, "North"),
        };

        // Bindings. The settings keep, per physical control (a scan code, or a pad bit's index), the action it sends:
        // 0 its own default, -1 nothing, else the action's control. Bind keeps one control per action: an action moved
        // onto a control that another action held swaps them, so no action is ever left without its control.
        private const int KeyCount = 256, PadCount = 16;
        // Release 185: a negative action reached Index, and a pad row shifted -1 right forever (the EditMode run hung for an
        // hour); a key row read table[-1]. Every entry point checks Valid first: a key is a scan code 1..255, a pad
        // control one of the 16 bits. An out-of-range value reads as unbound and is reported once.
        private static bool Valid(int control, bool pad) =>
            pad ? control > 0 && control <= 0x8000 && (control & (control - 1)) == 0 : control > 0 && control < KeyCount;
        private static bool _invalidReported;
        private static bool Check(int control, bool pad, string where)
        {
            if (Valid(control, pad)) return true;
            if (control != 0 && !_invalidReported) // 0 is "none", not a fault
            {
                _invalidReported = true;
                Debug.LogWarning($"ffx input: {where} got an out-of-range {(pad ? "pad" : "key")} value {control}; treated as unbound");
            }
            return false;
        }
        private static int Index(int control, bool pad) { if (!pad) return control; int i = 0; while ((control >>= 1) != 0) i++; return i; }
        private static int ControlAt(int index, bool pad) => pad ? 1 << index : index;
        private static int[] Table(UserSettings prefs, bool pad)
        {
            var table = pad ? prefs.PadButtons : prefs.Keys;
            int size = pad ? PadCount : KeyCount;
            if (table.Length != size)
            {
                Array.Resize(ref table, size);
                if (pad) prefs.PadButtons = table; else prefs.Keys = table;
            }
            return table;
        }
        /// <summary>The action a physical control sends with these settings (0: nothing).</summary>
        internal static int ActionOf(UserSettings prefs, int control, bool pad)
        {
            if (!Check(control, pad, "ActionOf")) return 0;
            var table = pad ? prefs.PadButtons : prefs.Keys;
            int index = Index(control, pad);
            int value = index < table.Length ? table[index] : 0;
            return value == 0 ? control : value < 0 ? 0 : value;
        }
        /// <summary>The control that sends <paramref name="action"/> (0: none).</summary>
        internal static int ControlOf(UserSettings prefs, int action, bool pad)
        {
            if (!Check(action, pad, "ControlOf")) return 0;
            var table = pad ? prefs.PadButtons : prefs.Keys;
            for (int i = 0; i < table.Length; i++) if (table[i] == action) return ControlAt(i, pad);
            int own = Index(action, pad);
            return own < table.Length && table[own] != 0 ? 0 : action;
        }
        internal static void Bind(int action, int control, bool pad) => Bind(UserSettings.Current, action, control, pad);
        /// <summary>
        /// Makes <paramref name="control"/> send <paramref name="action"/>. The action that control sent before takes
        /// the action's old control (a swap); with no old control it is left unbound.
        /// </summary>
        internal static void Bind(UserSettings prefs, int action, int control, bool pad)
        {
            if (!Check(action, pad, "Bind") || !Check(control, pad, "Bind")) return;
            var table = Table(prefs, pad);
            int from = ControlOf(prefs, action, pad);
            int displaced = ActionOf(prefs, control, pad);
            if (from == control) return;
            Set(table, control, action, pad);
            if (from != 0) Set(table, from, displaced, pad);
        }
        private static void Set(int[] table, int control, int action, bool pad)
        {
            int index = Index(control, pad);
            if (index >= table.Length) return;
            table[index] = action == control ? 0 : action == 0 ? -1 : action;
        }
        internal static void ResetBindings() { var prefs = UserSettings.Current; prefs.Keys = Array.Empty<int>(); prefs.PadButtons = Array.Empty<int>(); }
        internal static string BindingName(int action, bool pad) => BindingName(UserSettings.Current, action, pad);
        internal static string BindingName(UserSettings prefs, int action, bool pad)
        {
            int control = ControlOf(prefs, action, pad);
            return control == 0 ? "Unbound" : ControlName(control, pad);
        }
        private static readonly System.Collections.Generic.Dictionary<int, string> KeyNames = new();
        private static string ControlName(int control, bool pad)
        {
            if (pad)
            {
                int index = Array.IndexOf(PadBits, control);
                return index < 0 ? "Unbound" : PadNames[index];
            }
            if (KeyNames.TryGetValue(control, out var name)) return name;
            name = $"Scan {control:X2}";
            // The layout's name (displayName asks the OS; not in batch mode, where there is no display to ask).
            if (Keyboard.current is { } k)
                foreach (var key in k.allKeys)
                    if (ScanCode.Of(key.keyCode) == control)
                    { name = Application.isBatchMode ? key.keyCode.ToString() : key.displayName; break; }
            if (name.StartsWith("Scan", StringComparison.Ordinal))
                foreach (Key key in Enum.GetValues(typeof(Key)))
                    if (ScanCode.Of(key) == control) { name = key.ToString(); break; }
            return KeyNames[control] = name;
        }

        /// <summary>
        /// Lane B322: what may reach the game this frame, as two separate answers. <c>Player</c>: the player's own
        /// keys, mouse and pads, only while the window has the focus and nobody holds them (a capturing view, the PC
        /// menu, the free camera). <c>Taps</c>: FFXU's own presses (<see cref="Tap"/>, <see cref="TapUpdates"/>: the
        /// cutscene skip's Confirm), while the window has the focus or while FFXU itself is sending input
        /// (<paramref name="ffxuInput"/>: <see cref="GameHost.AutoInputHeld"/>), so a skip goes on in the background
        /// and the player's keys still wait for the window.
        /// </summary>
        internal static (bool Player, bool Taps) Gates(bool focused, bool captured, bool pcCaptured, bool holdAll, bool ffxuInput) =>
            (focused && !captured && !pcCaptured && !holdAll, focused || ffxuInput);

        /// <summary>
        /// Lane B497 review: whether FFXU's own helpers that read the player's keys before <see cref="Poll"/> stand down
        /// this frame (the field's list navigation, the shop's guard, the battle's favourites-first list and its gil
        /// guard). They do whenever the player's input could not reach the game anyway (the window unfocused, a start-up
        /// load, a capturing view, the PC menu, the room map, the state overlay) and while <paramref name="holdAll"/>
        /// holds it (<see cref="HoldAll"/>: the free camera has the keys, in the field or in a battle): a key pressed
        /// for the camera is then nobody's navigation. Pure, for EditMode tests.
        /// </summary>
        internal static bool NavigationBlocked(bool focused, bool startupPackPending, int captors, bool pauseBlocking,
            bool mapActive, bool overlayFullOpen, bool holdAll) =>
            !focused || startupPackPending || captors != 0 || pauseBlocking || mapActive || overlayFullOpen || holdAll;

        /// <summary>
        /// The frame's input turn. <paramref name="focused"/>: the player's window has the focus. <paramref name="captured"/>:
        /// a view holds the player's input (its own taps still go). <paramref name="ffxuInput"/> (lane B322): FFXU itself is
        /// sending input, which goes whether or not the window is focused (<see cref="Gates"/>).
        /// </summary>
        public void Poll(FfxGame game, bool focused, bool captured, long update, bool paused = false, bool ffxuInput = false)
        {
            // lane B520 item 2: take up the cameras' ask from last frame's Update before the key loop below
            if (_withholdPauseKeyPending)
            {
                _withholdPauseKeyPending = false;
                int pauseScan = FfxuKeys.ScanOf(FfxuAction.PauseGame);
                if (pauseScan > 0) WithholdUntilReleased(pauseScan);
            }
            var keyboard = Keyboard.current;
            if (_blockHeldPending) { _blockHeldPending = false; BlockHeld(); }
            bool horizontalNav = HorizontalListNav;
            if (horizontalNav != _lastHorizontalListNav)
            {
                bool exiting = _lastHorizontalListNav && !horizontalNav;
                _lastHorizontalListNav = horizontalNav;
                if (exiting) BlockDirectionalHeld();
            }
            bool suppressDir = SuppressDirectionalInput;
            if (suppressDir != _lastSuppressDirectionalInput)
            {
                bool exiting = _lastSuppressDirectionalInput && !suppressDir;
                _lastSuppressDirectionalInput = suppressDir;
                if (exiting) BlockDirectionalHeld();
            }
            var (player, taps) = Gates(focused, captured, _pcCaptured, HoldAll, ffxuInput);
            bool canSend = player;
            Polls++;
            LastPollGates = (focused ? 0 : 1) | (captured ? 2 : 0) | (_pcCaptured ? 4 : 0) | (HoldAll ? 8 : 0)
                | (_pads[0] != null ? 16 : 0) | (SuppressDirectionalInput ? 32 : 0);
            double now = Time.realtimeSinceStartupAsDouble;
            _pollUpdate = update;
            _pollNow = now;
            // Track the union of real and synthetic downs, and release on device removal.
            Span<bool> down = stackalloc bool[256];
            down.Clear();
            bool chord = SpeedChord(keyboard);
            bool anyRealKey = false;
            if (keyboard != null)
                foreach (var key in keyboard.allKeys)
                    if (!OwnKey(key.keyCode) && ScanCode.Of(key.keyCode) is int source)
                    {
                        // Lane B343: a previously withheld/blocked key that was released during this frame (even if
                        // re-pressed before frame end) is no longer the withheld press.
                        if (_eventKeySawRelease[source]) _blockedKeys[source] = false;
                        // An arrow pressed with Ctrl+Shift stays withheld until released (no stray cursor move after).
                        if (chord && IsArrow(key.keyCode))
                        {
                            if (key.isPressed) _blockedKeys[source] = true;
                            _eventKeySawPress[source] = false;
                            _eventKeySawRelease[source] = false;
                        }
                        // Keep a key a view consumed itself (e.g. Confirm during a grid walk, Cloister offer, Sphere Grid) withheld until released.
                        if (WithholdPending[source])
                        {
                            WithholdPending[source] = false;
                            if (key.isPressed) _blockedKeys[source] = true;
                            _eventKeySawPress[source] = false;
                            _eventKeySawRelease[source] = false;
                        }
                        _blockedKeys[source] &= key.isPressed;
                        if (canSend && key.isPressed && !_blockedKeys[source])
                        {
                            // Held keys still reach the game. Only a press this frame cancels a click-to-move walk
                            // (a Shift already down must not eat the click; a new WASD or arrow press still does).
                            if (KeyCancelsWalk(_blockedKeys[source], key.wasPressedThisFrame, _eventKeySawPress[source]))
                                anyRealKey = true;
                            int own = OwnModeKeys ? OwnModeAction(source) : -1;
                            int scan = own >= 0 ? own : ActionOf(UserSettings.Current, source, false);
                            if (scan is > 1 and < 256) down[scan] = true;
                        }
                    }
            if (!canSend && _hasPendingKeyTransitions) ClearPendingKeyTransitions();
            CollectSameFrameKeyTransitions(keyboard, canSend, suppressDir, horizontalNav, ref anyRealKey);
            if (_hasWithholdPending) { _hasWithholdPending = false; Array.Clear(WithholdPending, 0, WithholdPending.Length); }
            LastPollHadRealKey = anyRealKey;
            // lane B26: the player's own arrows (not the views' taps, merged below) turned into the game camera's frame
            if (Turn != TurnIdentity || OwnModeDrawn)
            {
                // Third and First person: WASD walks too (owner, 2026-12-05), not with the game's camera, where the
                // game's own layout holds (A is its booster, S and D are L1 and R1). Here W/A/S/D are walking only.
                if (canSend && keyboard != null)
                {
                    foreach (var (walk, arrow) in WasdArrows)
                        if (FfxuKeys.Held(keyboard, walk) && ScanCode.Of(FfxuKeys.KeyOf(walk)) is int wasd && !_blockedKeys[wasd])
                        {
                            down[arrow] = true;
                            int bound = ActionOf(UserSettings.Current, wasd, false);
                            if (bound is > 1 and < 256 && bound != arrow) down[bound] = false;
                        }
                }
                int bits = (down[ArrowUp] ? 1 : 0) | (down[ArrowDown] ? 2 : 0) | (down[ArrowLeft] ? 4 : 0) | (down[ArrowRight] ? 8 : 0);
                if (bits != 0)
                {
                    bits = Cameras.CameraMath.TurnDirections(bits, Turn);
                    down[ArrowUp] = (bits & 1) != 0; down[ArrowDown] = (bits & 2) != 0;
                    down[ArrowLeft] = (bits & 4) != 0; down[ArrowRight] = (bits & 8) != 0;
                }
            }
            if (suppressDir && canSend)
            {
                down[ArrowUp] = down[ArrowDown] = down[ArrowLeft] = down[ArrowRight] = false;
            }
            else if (horizontalNav && canSend)
            {
                bool up = down[ArrowUp], dn = down[ArrowDown], lt = down[ArrowLeft], rt = down[ArrowRight];
                ProjectHorizontalDirections(ref up, ref dn, ref lt, ref rt);
                down[ArrowUp] = up; down[ArrowDown] = dn; down[ArrowLeft] = lt; down[ArrowRight] = rt;
            }
            for (int i = 1; i < down.Length; i++)
            {
                // Gameplay views may send their own taps while capturing. The PC menu clears them. Lane B322: with FFXU
                // sending input, the taps go on in an unfocused window (down[] is empty there: the player's keys wait).
                bool next = KeyThisFrame(i, down[i], taps, update, now, paused);
                if (next == _sentKeys[i]) continue;
                if (next)
                {
                    PressesSent[i]++;
                    // Lane B476: an extra tap of a walk FFXU makes for the player goes down quiet, unless the player is
                    // holding that key too: then the press is theirs, and sounds.
                    if (_holdQuiet[i] && !down[i])
                    {
                        QuietTapsFed[i]++;
                        game.CursorSoundQuiet();
                    }
                }
                game.ScanInput(i, _sentKeys[i] = next);
            }
            if (_hasFrameKeyTransitions)
            {
                _hasFrameKeyTransitions = false;
                Array.Clear(_frameRepressed, 0, _frameRepressed.Length);
                Array.Clear(_frameSubframe, 0, _frameSubframe.Length);
            }
            MousePoll(game, canSend ? Mouse.current : null);
            PadPoll(game, canSend);
        }

        /// <summary>
        /// The state key <paramref name="scan"/> is sent this frame, and the only place it is worked out (lane B322
        /// review: apart from the native game, so EditMode tests can check the two gates apart). <paramref name="playerDown"/>:
        /// the player's own key is held and <see cref="Gates"/> let the player's keys go (<c>Poll</c> passes false
        /// otherwise). <paramref name="taps"/> (<c>Gates.Taps</c>): FFXU's own presses go, a wall-timed <see cref="Tap"/>
        /// or an update-paced <see cref="TapUpdates"/> press, which is stepped here whatever the answer. So in an unfocused
        /// window while FFXU is sending input only FFXU's taps go, and without that nothing does.
        /// </summary>
        internal bool KeyThisFrame(int scan, bool playerDown, bool taps, long update, double now, bool paused) =>
            KeyThisFrame(scan, playerDown, _frameRepressed[scan], _frameSubframe[scan], taps, update, now, paused);

        private void CollectSameFrameKeyTransitions(Keyboard keyboard, bool active, bool suppressDir, bool horizontalNav, ref bool anyRealKey)
        {
            if (!_hasEventKeyTransitions) return;
            _hasEventKeyTransitions = false;
            if (active && keyboard != null)
            {
                bool useWasd = Turn != TurnIdentity || OwnModeDrawn;
                foreach (var key in keyboard.allKeys)
                {
                    if (OwnKey(key.keyCode) || ScanCode.Of(key.keyCode) is not int source) continue;
                    if (_blockedKeys[source]) continue;
                    bool sawRel = _eventKeySawRelease[source];
                    bool sawPrs = _eventKeySawPress[source];
                    if (!sawPrs) continue;
                    int scan = -1;
                    if (useWasd)
                    {
                        foreach (var (walk, arrow) in WasdArrows)
                            if (FfxuKeys.KeyOf(walk) == key.keyCode) { scan = arrow; break; }
                    }
                    if (scan < 0)
                    {
                        int own = OwnModeKeys ? OwnModeAction(source) : -1;
                        scan = own >= 0 ? own : ActionOf(UserSettings.Current, source, false);
                    }
                    if (scan is <= 1 or >= 256) continue;
                    if (key.isPressed)
                    {
                        if (sawRel) { _frameRepressed[scan] = true; _hasFrameKeyTransitions = true; }
                    }
                    else
                    {
                        anyRealKey = true;
                        _frameSubframe[scan] = true;
                        _hasFrameKeyTransitions = true;
                    }
                }
                if (_hasFrameKeyTransitions)
                {
                    TransformDirectionFlags(_frameRepressed, suppressDir, horizontalNav);
                    TransformDirectionFlags(_frameSubframe, suppressDir, horizontalNav);
                }
            }
            Array.Clear(_eventKeySawRelease, 0, _eventKeySawRelease.Length);
            Array.Clear(_eventKeySawPress, 0, _eventKeySawPress.Length);
        }

        private static void TransformDirectionFlags(bool[] flags, bool suppressDir, bool horizontalNav)
        {
            if (Turn != TurnIdentity)
            {
                int bits = (flags[ArrowUp] ? 1 : 0) | (flags[ArrowDown] ? 2 : 0) | (flags[ArrowLeft] ? 4 : 0) | (flags[ArrowRight] ? 8 : 0);
                if (bits != 0)
                {
                    bits = Cameras.CameraMath.TurnDirections(bits, Turn);
                    flags[ArrowUp] = (bits & 1) != 0; flags[ArrowDown] = (bits & 2) != 0;
                    flags[ArrowLeft] = (bits & 4) != 0; flags[ArrowRight] = (bits & 8) != 0;
                }
            }
            if (suppressDir)
            {
                flags[ArrowUp] = flags[ArrowDown] = flags[ArrowLeft] = flags[ArrowRight] = false;
            }
            else if (horizontalNav)
            {
                bool up = flags[ArrowUp], dn = flags[ArrowDown], lt = flags[ArrowLeft], rt = flags[ArrowRight];
                ProjectHorizontalDirections(ref up, ref dn, ref lt, ref rt);
                flags[ArrowUp] = up; flags[ArrowDown] = dn; flags[ArrowLeft] = lt; flags[ArrowRight] = rt;
            }
        }

        private void ClearPendingKeyForScan(int scan)
        {
            _repressReleaseUntil[scan] = 0;
            _repressPending[scan] = false;
            _subframeHoldUntil[scan] = 0;
        }

        private void ClearPendingKeyTransitions()
        {
            _hasPendingKeyTransitions = false;
            Array.Clear(_repressReleaseUntil, 0, _repressReleaseUntil.Length);
            Array.Clear(_repressReleaseAt, 0, _repressReleaseAt.Length);
            Array.Clear(_repressPending, 0, _repressPending.Length);
            Array.Clear(_subframeHoldUntil, 0, _subframeHoldUntil.Length);
            Array.Clear(_subframeHoldAt, 0, _subframeHoldAt.Length);
        }

        private void ClearPendingPadTransitions()
        {
            Array.Clear(_padRepressMask, 0, _padRepressMask.Length);
            Array.Clear(_padRepressPending, 0, _padRepressPending.Length);
            Array.Clear(_padRepressUntil, 0, _padRepressUntil.Length);
            Array.Clear(_padRepressAt, 0, _padRepressAt.Length);
            Array.Clear(_padSubframeMask, 0, _padSubframeMask.Length);
            Array.Clear(_padSubframeUntil, 0, _padSubframeUntil.Length);
            Array.Clear(_padSubframeAt, 0, _padSubframeAt.Length);
        }

        internal bool KeyThisFrame(int scan, bool playerDown, bool playerRepressed, bool playerSubframeTap, bool taps, long update, double now, bool paused)
        {
            if (playerDown && playerRepressed && _sentKeys[scan] && _repressReleaseUntil[scan] == 0)
            {
                _repressReleaseUntil[scan] = update >= 0 ? update + 1 : 0;
                _repressReleaseAt[scan] = now;
                _repressPending[scan] = true;
                _hasPendingKeyTransitions = true;
            }
            if (!playerDown && playerSubframeTap && !_sentKeys[scan] && _subframeHoldUntil[scan] == 0 && _repressReleaseUntil[scan] == 0)
            {
                _subframeHoldUntil[scan] = update >= 0 ? update + 1 : 0;
                _subframeHoldAt[scan] = now;
                _hasPendingKeyTransitions = true;
            }
            if (_repressReleaseUntil[scan] != 0)
            {
                if (update < 0 || update >= _repressReleaseUntil[scan] || now - _repressReleaseAt[scan] >= HitchUpCap)
                {
                    _repressReleaseUntil[scan] = 0;
                }
                else
                {
                    StepPacedTap(scan, update, now, taps, paused);
                    return false;
                }
            }
            if (_repressPending[scan])
            {
                _repressPending[scan] = false;
                if (!playerDown && _subframeHoldUntil[scan] == 0)
                {
                    _subframeHoldUntil[scan] = update >= 0 ? update + 1 : 0;
                    _subframeHoldAt[scan] = now;
                    _hasPendingKeyTransitions = true;
                }
            }
            bool subHold = false;
            if (_subframeHoldUntil[scan] != 0)
            {
                if (update < 0 || update >= _subframeHoldUntil[scan] || now - _subframeHoldAt[scan] >= HoldCapBase)
                    _subframeHoldUntil[scan] = 0;
                else
                    subHold = true;
            }
            bool paced = StepPacedTap(scan, update, now, taps, paused);
            return playerDown || subHold || (taps && _taps[scan] > now) || paced;
        }

        /// <summary>Lets go of the player's keys, mouse buttons and pads for a capturing view; its taps run on (also
        /// FFXU's own while it is sending input, lane B322).</summary>
        public void ReleaseForCapture(FfxGame game, bool focused, long update, bool ffxuInput = false) =>
            Poll(game, focused, true, update, false, ffxuInput);

        /// <summary>Lets go of everything, the taps included (focus loss, leaving Play).</summary>
        public void SetPcCapture(FfxGame game, bool on)
        {
            if (_pcCaptured == on) return;
            _pcCaptured = on;
            if (on) { ReleaseHeld(game); return; }
            Array.Clear(_blockedKeys, 0, _blockedKeys.Length);
            BlockHeld();
        }

        /// <summary>Withholds what the player holds now (keys, mouse buttons, pads) until each is let go.</summary>
        private void BlockHeld()
        {
            if (Keyboard.current is { } k)
                foreach (var key in k.allKeys)
                    if (!OwnKey(key.keyCode) && key.isPressed && ScanCode.Of(key.keyCode) is int scan) _blockedKeys[scan] = true;
            var m = Mouse.current;
            _blockedMouse[0] = m?.leftButton.isPressed == true;
            _blockedMouse[1] = m?.rightButton.isPressed == true;
            _blockedMouse[2] = m?.middleButton.isPressed == true;
            _blockedMouse[3] = m?.backButton.isPressed == true;
            _blockedMouse[4] = m?.forwardButton.isPressed == true;
            for (int i = 0; i < _pads.Length; i++)
                _blockedPads[i] = _pads[i] != null ? ReadPad(_pads[i]) : default;
            // Clear same-frame transitions so a button pressed+released inside a closing FFXU menu cannot leak.
            _hasEventKeyTransitions = false;
            Array.Clear(_eventKeySawRelease, 0, _eventKeySawRelease.Length);
            Array.Clear(_eventKeySawPress, 0, _eventKeySawPress.Length);
            Array.Clear(_eventPadSawRelease, 0, _eventPadSawRelease.Length);
            Array.Clear(_eventPadSawPress, 0, _eventPadSawPress.Length);
            if (_hasPendingKeyTransitions) ClearPendingKeyTransitions();
            ClearPendingPadTransitions();
        }

        /// <summary>
        /// Withholds currently-held directional controls (arrows, their rebound controls, WASD in own-mode, D-pad, and
        /// left stick) until released, without swallowing Confirm/Cancel presses across a horizontal-picker exit.
        /// </summary>
        private void BlockDirectionalHeld()
        {
            if (Keyboard.current is { } k)
            {
                var prefs = UserSettings.Current;
                foreach (var key in k.allKeys)
                {
                    if (OwnKey(key.keyCode) || ScanCode.Of(key.keyCode) is not int source) continue;
                    int action = ActionOf(prefs, source, false);
                    bool isDir = action is ArrowUp or ArrowDown or ArrowLeft or ArrowRight
                        || source is ArrowUp or ArrowDown or ArrowLeft or ArrowRight;
                    if (!isDir && (OwnModeDrawn || Turn != TurnIdentity))
                    {
                        foreach (var (walk, _) in WasdArrows)
                            if (FfxuKeys.KeyOf(walk) == key.keyCode) { isDir = true; break; }
                    }
                    if (!isDir) continue;
                    // Only block directions already held before the exit frame; a fresh press on the closing frame
                    // (e.g. moving in the Main Menu as Aeons finishes closing) must not be eaten.
                    if (key.wasPressedThisFrame || _eventKeySawPress[source]) continue;
                    if (key.isPressed) _blockedKeys[source] = true;
                    _eventKeySawPress[source] = false;
                    _eventKeySawRelease[source] = false;
                }
            }
            ClearPendingKeyForScan(ArrowUp);
            ClearPendingKeyForScan(ArrowDown);
            ClearPendingKeyForScan(ArrowLeft);
            ClearPendingKeyForScan(ArrowRight);
            for (int i = 0; i < _pads.Length; i++)
            {
                ushort freshDir = (ushort)(_eventPadSawPress[i] & 0x0f);
                if (_pads[i] != null)
                {
                    for (int bit = 1; bit <= 8; bit <<= 1)
                    {
                        var btn = PadButton(_pads[i], bit);
                        if (btn != null && btn.wasPressedThisFrame) freshDir |= (ushort)bit;
                    }
                }
                ushort blockMask = (ushort)(0x0f & ~freshDir);
                _eventPadSawPress[i] &= (ushort)~blockMask;
                _eventPadSawRelease[i] &= (ushort)~blockMask;
                _padRepressMask[i] &= unchecked((ushort)~0x0f);
                _padRepressPending[i] &= unchecked((ushort)~0x0f);
                if (_padRepressMask[i] == 0) _padRepressUntil[i] = 0;
                _padSubframeMask[i] &= unchecked((ushort)~0x0f);
                if (_padSubframeMask[i] == 0) _padSubframeUntil[i] = 0;
                if (_pads[i] == null) continue;
                var cur = ReadPad(_pads[i]);
                _blockedPads[i].Buttons |= (ushort)(cur.Buttons & blockMask);
                if (Math.Abs((int)cur.ThumbLX) > StickNavDeadzone || Math.Abs((int)cur.ThumbLY) > StickNavDeadzone)
                {
                    _blockedPads[i].ThumbLX = cur.ThumbLX;
                    _blockedPads[i].ThumbLY = cur.ThumbLY;
                }
            }
        }

        public void ReleaseHeld(FfxGame game)
        {
            SyntheticStick = Vector2.zero;
            _withholdMouseMaskPending = 0;
            _withholdPadButtonsPending = 0;
            _lastHorizontalListNav = false;
            SuppressDirectionalInput = false;
            _lastSuppressDirectionalInput = false;
            SuppressGameMouse = false;
            _lastSuppressGameMouse = false;
            Array.Clear(_taps, 0, _taps.Length);
            Array.Clear(_queued, 0, _queued.Length);
            // Lane B476: the quiet of the dropped taps goes with them, or the next taps queued of the same key read it.
            Array.Clear(_queuedQuiet, 0, _queuedQuiet.Length);
            Array.Clear(_holdQuiet, 0, _holdQuiet.Length);
            Array.Clear(_holdUntil, 0, _holdUntil.Length);
            Array.Clear(_holdLastUpdate, 0, _holdLastUpdate.Length);
            Array.Clear(_upUntil, 0, _upUntil.Length);
            Array.Clear(_upLastUpdate, 0, _upLastUpdate.Length);
            Array.Clear(_holdLastProgress, 0, _holdLastProgress.Length);
            Array.Clear(_upLastProgress, 0, _upLastProgress.Length);
            Array.Clear(_eventKeySawRelease, 0, _eventKeySawRelease.Length);
            Array.Clear(_eventKeySawPress, 0, _eventKeySawPress.Length);
            Array.Clear(_frameRepressed, 0, _frameRepressed.Length);
            Array.Clear(_frameSubframe, 0, _frameSubframe.Length);
            _hasEventKeyTransitions = false;
            _hasFrameKeyTransitions = false;
            ClearPendingKeyTransitions();
            Array.Clear(_eventPadSawRelease, 0, _eventPadSawRelease.Length);
            Array.Clear(_eventPadSawPress, 0, _eventPadSawPress.Length);
            ClearPendingPadTransitions();
            Poll(game, false, false, -1, false);
        }

        private void MousePoll(FfxGame game, Mouse mouse)
        {
            bool suppress = SuppressGameMouse;
            if (suppress)
            {
                _lastSuppressGameMouse = true;
                if (_mouseInside) { _mouseInside = false; game.MouseExited(); }
                for (int i = 0; i < 5; i++) Button(game, i, null, false);
                return;
            }
            if (_lastSuppressGameMouse)
            {
                _lastSuppressGameMouse = false;
                var heldMouse = Mouse.current;
                _blockedMouse[0] = heldMouse?.leftButton.isPressed == true;
                _blockedMouse[1] = heldMouse?.rightButton.isPressed == true;
                _blockedMouse[2] = heldMouse?.middleButton.isPressed == true;
                _blockedMouse[3] = heldMouse?.backButton.isPressed == true;
                _blockedMouse[4] = heldMouse?.forwardButton.isPressed == true;
            }
            var p = mouse != null ? mouse.position.ReadValue() : new Vector2(-1, -1);
            bool inside = p.x >= 0 && p.y >= 0 && p.x < Screen.width && p.y < Screen.height;
            if (inside)
            {
                var pos = new Vector2Int((int)p.x, Screen.height - 1 - (int)p.y);
                var delta = mouse.delta.ReadValue();
                if (!_mouseInside || pos != _mousePosition || delta.sqrMagnitude > 0)
                    game.MouseInput(new MouseEvent { Kind = MouseEvent.Motion, X = pos.x, Y = pos.y,
                        Dx = Mathf.RoundToInt(delta.x), Dy = -Mathf.RoundToInt(delta.y) });
                _mousePosition = pos;
                // Input System's default is normalized notches; raw Windows input is already in DI units.
                bool rawWindows = Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor
                    && InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.KeepPlatformSpecificInputRange;
                int wheel = Mathf.RoundToInt(mouse.scroll.ReadValue().y * (rawWindows ? 1f : 120f));
                if (wheel != 0 && !ModWindowInput.Wheel) // lane B610: over a mod window it is the window's
                {
                    WheelsSent++;
                    game.MouseInput(new MouseEvent { Kind = MouseEvent.Wheel, Dy = wheel });
                }
            }
            else if (_mouseInside) game.MouseExited();
            _mouseInside = inside;
            var physical = Mouse.current;
            if (mouse != null) BeforeMousePoll?.Invoke();
            // owner 2026-12-15: a click on the minimap opens the room map; the game never gets that press
            if (physical != null && physical.leftButton.wasPressedThisFrame && RoomMap.MapView.ClaimsPress(physical.position.ReadValue()))
                _blockedMouse[0] = true;
            // owner 2026-12-15 (B408/B433): a click on the FPS card or Frame Telemetry panel stays theirs; the game never sees that press
            if (physical != null && physical.leftButton.wasPressedThisFrame
                && (FpsHud.ClaimsPress(physical.position.ReadValue()) || FrameTelemetryView.ClaimsPress(physical.position.ReadValue())))
                _blockedMouse[0] = true;
            // A press on an FFXU menu that replaces the game's (shop, items, gear, abilities, arena, formation, party
            // picker), including the full-screen layer around the panel, stays ours. So does a click that only dismisses
            // an Auto-fill preview: that press must not confirm the game's move-target screen.
            if (physical != null && physical.leftButton.wasPressedThisFrame)
            {
                Vector2 at = physical.position.ReadValue();
                if (UI.FieldMenuView.ClaimsMenuPress(at) || UI.Shop.ShopView.ClaimsPress(at)
                    || UI.SphereGridView.ClaimsPreviewPress())
                    _blockedMouse[0] = true;
            }
            if (ModKeys.PointerOverWindow && physical != null)
            {
                if (physical.leftButton.wasPressedThisFrame) _blockedMouse[0] = true;
                if (physical.rightButton.wasPressedThisFrame) _blockedMouse[1] = true;
                if (physical.middleButton.wasPressedThisFrame) _blockedMouse[2] = true;
            }
            if (_withholdMouseMaskPending != 0)
            {
                int mask = _withholdMouseMaskPending;
                _withholdMouseMaskPending = 0;
                if ((mask & 1) != 0 && physical?.leftButton.isPressed == true) _blockedMouse[0] = true;
                if ((mask & 2) != 0 && physical?.rightButton.isPressed == true) _blockedMouse[1] = true;
                if ((mask & 4) != 0 && physical?.middleButton.isPressed == true) _blockedMouse[2] = true;
                if ((mask & 8) != 0 && physical?.backButton.isPressed == true) _blockedMouse[3] = true;
                if ((mask & 16) != 0 && physical?.forwardButton.isPressed == true) _blockedMouse[4] = true;
            }
            Button(game, 0, physical?.leftButton, inside);
            Button(game, 1, physical?.rightButton, inside);
            Button(game, 2, physical?.middleButton, inside);
            // the back button is FFXU's "back" in every menu (PcMenuRouting.MouseBack), never the game's button 4
            Button(game, 3, null, inside);
            Button(game, 4, physical?.forwardButton, inside);
        }

        private void Button(FfxGame game, int index, ButtonControl? button, bool active)
        {
            bool pressed = button != null && button.isPressed;
            _blockedMouse[index] &= pressed;
            bool down = active && pressed && !_blockedMouse[index];
            if (_mouseButtons[index] == down) return;
            _mouseButtons[index] = down;
            if (index == 0 && down) LeftMousePressesSent++;
            game.MouseInput(new MouseEvent { Kind = MouseEvent.Button, ButtonId = index + 1, Pressed = down ? 1 : 0 });
        }

        private void PadPoll(FfxGame game, bool active)
        {
            long update = _pollUpdate;
            double now = _pollNow;
            LastPollHadRealStick = false;
            LastPollHadRealPadButton = false;
            for (int i = 0; i < _pads.Length; i++)
                if (_pads[i] != null && !_pads[i].added)
                {
                    game.PadRemoved(i);
                    _pads[i] = null;
                    _sentPads[i] = default;
                    _blockedPads[i] = default;
                    _sentVibration[i] = default;
                    _eventPadLast[i] = 0;
                    _eventPadSawRelease[i] = 0;
                    _eventPadSawPress[i] = 0;
                    _padRepressMask[i] = 0;
                    _padRepressPending[i] = 0;
                    _padRepressUntil[i] = 0;
                    _padSubframeMask[i] = 0;
                    _padSubframeUntil[i] = 0;
                }
            foreach (var pad in Gamepad.all)
            {
                if (Array.IndexOf(_pads, pad) >= 0) continue;
                int i = Array.IndexOf(_pads, null);
                if (i < 0) break;
                _pads[i] = pad;
                uint nextPacket = i == 0 ? unchecked(_syntheticPadSent.PacketNumber + 1) : 1u;
                if (nextPacket == 0) nextPacket = 1u;
                if (i == 0) _syntheticPadActive = false;
                _sentPads[i] = new PadState { PacketNumber = nextPacket };
                game.PadState(i, _sentPads[i]);
            }
            bool wantSynth = active && SyntheticStick.sqrMagnitude > 1e-6f;
            if (_pads[0] == null)
            {
                if (wantSynth)
                {
                    var next = new PadState
                    {
                        ThumbLX = StickAxis(SyntheticStick.x),
                        ThumbLY = StickAxis(SyntheticStick.y),
                    };
                    if (Turn != TurnIdentity) Cameras.CameraMath.TurnStick(ref next.ThumbLX, ref next.ThumbLY, Turn);
                    if (!_syntheticPadActive || next.ThumbLX != _syntheticPadSent.ThumbLX || next.ThumbLY != _syntheticPadSent.ThumbLY)
                    {
                        next.PacketNumber = unchecked(_syntheticPadSent.PacketNumber + 1);
                        if (next.PacketNumber == 0) next.PacketNumber = 1;
                        game.PadState(0, next);
                        SyntheticPadPackets++;
                        _syntheticPadSent = next;
                        _syntheticPadActive = true;
                    }
                }
                else if (_syntheticPadActive)
                {
                    var neutral = new PadState { PacketNumber = unchecked(_syntheticPadSent.PacketNumber + 1) };
                    if (neutral.PacketNumber == 0) neutral.PacketNumber = 1;
                    game.PadState(0, neutral);
                    _syntheticPadSent = neutral;
                    _syntheticPadActive = false;
                }
            }
            ushort withholdPad = _withholdPadButtonsPending;
            byte withholdTriggers = _withholdTriggersPending;
            for (int i = 0; i < _pads.Length; i++)
            {
                if (_pads[i] == null) continue;
                // A parked game (native pause) holds its last motor speeds; the pads go quiet meanwhile.
                var vibration = active && !game.IsPaused ? game.GetPadVibration(i) : default;
                var previous = _sentVibration[i];
                if (vibration.LowFrequency != previous.LowFrequency || vibration.HighFrequency != previous.HighFrequency)
                {
                    _pads[i].SetMotorSpeeds(vibration.LowFrequency / 65535f, vibration.HighFrequency / 65535f);
                    _sentVibration[i] = vibration;
                }
                ushort sawRel = _eventPadSawRelease[i];
                ushort sawPrs = _eventPadSawPress[i];
                _eventPadSawRelease[i] = 0;
                _eventPadSawPress[i] = 0;
                PadState next;
                if (active)
                {
                    var raw = ReadPad(_pads[i]);
                    // lane B610: what a mod window takes of the pad never reaches the game; a trigger it took stays from the
                    // game until it is let go
                    if (ModWindowInput.RightStick) raw.ThumbRX = raw.ThumbRY = 0;
                    if (ModWindowInput.LeftTrigger && raw.LeftTrigger != 0) _blockedPads[i].LeftTrigger = 1;
                    if (ModWindowInput.RightTrigger && raw.RightTrigger != 0) _blockedPads[i].RightTrigger = 1;
                    // Lane B343: clear any previously blocked button that was released during this frame (even if
                    // re-pressed before frame end), before applying this frame's new withholds.
                    _blockedPads[i].Buttons &= (ushort)~sawRel;
                    if (withholdPad != 0) _blockedPads[i].Buttons |= (ushort)(raw.Buttons & withholdPad);
                    // lane B509: a trigger held back stays at 0 until it is released (FilterPad keeps the barrier)
                    if ((withholdTriggers & 1) != 0 && raw.LeftTrigger != 0) _blockedPads[i].LeftTrigger = 1;
                    if ((withholdTriggers & 2) != 0 && raw.RightTrigger != 0) _blockedPads[i].RightTrigger = 1;
                    next = FilterPad(raw, ref _blockedPads[i]);
                    ushort unblocked = (ushort)~(_blockedPads[i].Buttons | withholdPad);
                    ushort repressRaw = (ushort)(raw.Buttons & sawRel & sawPrs & unblocked);
                    ushort subframeRaw = (ushort)(~raw.Buttons & sawPrs & unblocked);
                    ushort repressMapped = repressRaw != 0 ? RemapPadButtons(repressRaw) : (ushort)0;
                    ushort subframeMapped = subframeRaw != 0 ? RemapPadButtons(subframeRaw) : (ushort)0;
                    next.Buttons = StepPadButtonTransitions(i, next.Buttons, repressMapped, subframeMapped, update, now);
                }
                else
                {
                    _blockedPads[i].Buttons &= (ushort)~sawRel;
                    if (withholdPad != 0) _blockedPads[i].Buttons |= (ushort)(ReadPad(_pads[i]).Buttons & withholdPad);
                    _padRepressMask[i] = 0;
                    _padRepressPending[i] = 0;
                    _padRepressUntil[i] = 0;
                    _padSubframeMask[i] = 0;
                    _padSubframeUntil[i] = 0;
                    next = default;
                }
                bool realBtn = active && (next.Buttons != 0 || next.LeftTrigger != 0 || next.RightTrigger != 0);
                bool realStick = active && (Math.Abs((int)next.ThumbLX) > 6000 || Math.Abs((int)next.ThumbLY) > 6000
                    || Math.Abs((int)next.ThumbRX) > 6000 || Math.Abs((int)next.ThumbRY) > 6000);
                if (realBtn) LastPollHadRealPadButton = true;
                if (realStick) LastPollHadRealStick = true;
                if (i == 0 && wantSynth && !realBtn && !realStick)
                {
                    next.ThumbLX = StickAxis(SyntheticStick.x);
                    next.ThumbLY = StickAxis(SyntheticStick.y);
                }
                // lane B26: the d-pad and the left stick turned into the game camera's frame (Third and First person)
                if (active && Turn != TurnIdentity)
                {
                    int dpad = next.Buttons & 0xf;
                    if (dpad != 0) next.Buttons = (ushort)(next.Buttons & ~0xf | Cameras.CameraMath.TurnDirections(dpad, Turn));
                    Cameras.CameraMath.TurnStick(ref next.ThumbLX, ref next.ThumbLY, Turn);
                }
                if (active && SuppressDirectionalInput)
                {
                    SuppressPadDirections(ref next);
                }
                else if (active && HorizontalListNav)
                {
                    next.Buttons = ProjectHorizontalDpad(next.Buttons);
                    ProjectHorizontalStick(ref next.ThumbLX, ref next.ThumbLY);
                }
                var old = _sentPads[i];
                if (next.Buttons == old.Buttons && next.LeftTrigger == old.LeftTrigger && next.RightTrigger == old.RightTrigger
                    && next.ThumbLX == old.ThumbLX && next.ThumbLY == old.ThumbLY && next.ThumbRX == old.ThumbRX && next.ThumbRY == old.ThumbRY) continue;
                next.PacketNumber = unchecked(old.PacketNumber + 1);
                game.PadState(i, next);
                _sentPads[i] = next;
            }
            if (withholdPad != 0) _withholdPadButtonsPending = 0;
            if (withholdTriggers != 0) _withholdTriggersPending = 0;
        }

        private static ushort RemapPadButtons(ushort rawMask)
        {
            var prefs = UserSettings.Current;
            int buttons = 0;
            for (int bit = 0; bit < PadCount; ++bit)
            {
                int source = 1 << bit;
                if ((rawMask & source) == 0) continue;
                int target = ActionOf(prefs, source, true);
                if (target is > 0 and <= 32768) buttons |= target;
            }
            return (ushort)buttons;
        }

        private ushort StepPadButtonTransitions(int slot, ushort buttons, ushort repressed, ushort subframe, long update, double now)
        {
            ushort activeRepress = (ushort)(repressed & _sentPads[slot].Buttons);
            if (activeRepress != 0)
            {
                _padRepressMask[slot] |= activeRepress;
                _padRepressPending[slot] |= activeRepress;
                if (_padRepressUntil[slot] == 0)
                {
                    _padRepressUntil[slot] = update >= 0 ? update + 1 : 0;
                    _padRepressAt[slot] = now;
                }
            }
            ushort activeSub = (ushort)(subframe & ~_sentPads[slot].Buttons & ~_padRepressMask[slot]);
            if (activeSub != 0)
            {
                _padSubframeMask[slot] |= activeSub;
                if (_padSubframeUntil[slot] == 0)
                {
                    _padSubframeUntil[slot] = update >= 0 ? update + 1 : 0;
                    _padSubframeAt[slot] = now;
                }
            }
            if (_padRepressUntil[slot] != 0)
            {
                if (update < 0 || update >= _padRepressUntil[slot] || now - _padRepressAt[slot] >= HitchUpCap)
                {
                    _padRepressUntil[slot] = 0;
                    _padRepressMask[slot] = 0;
                }
                else
                {
                    buttons &= (ushort)~_padRepressMask[slot];
                }
            }
            if (_padRepressUntil[slot] == 0 && _padRepressPending[slot] != 0)
            {
                ushort needHold = (ushort)(_padRepressPending[slot] & ~buttons);
                _padRepressPending[slot] = 0;
                if (needHold != 0)
                {
                    _padSubframeMask[slot] |= needHold;
                    _padSubframeUntil[slot] = update >= 0 ? update + 1 : 0;
                    _padSubframeAt[slot] = now;
                }
            }
            if (_padSubframeUntil[slot] != 0)
            {
                if (update < 0 || update >= _padSubframeUntil[slot] || now - _padSubframeAt[slot] >= HoldCapBase)
                {
                    _padSubframeUntil[slot] = 0;
                    _padSubframeMask[slot] = 0;
                }
                else
                {
                    buttons |= _padSubframeMask[slot];
                }
            }
            return buttons;
        }

        private static short StickAxis(float x) => (short)Mathf.RoundToInt(Mathf.Clamp(x, -1f, 1f) * (x < 0 ? 32768 : 32767));

        private static PadState FilterPad(PadState state, ref PadState barrier)
        {
            barrier.Buttons &= state.Buttons;
            state.Buttons &= (ushort)~barrier.Buttons;
            var prefs = UserSettings.Current;
            int buttons = 0;
            for (int bit = 0; bit < PadCount; ++bit)
            {
                int source = 1 << bit;
                if ((state.Buttons & source) == 0) continue;
                int target = ActionOf(prefs, source, true);
                if (target is > 0 and <= 32768) buttons |= target;
            }
            state.Buttons = (ushort)buttons;
            // The game reads any non-zero trigger as L2/R2: a held trigger stays at 0 until it is fully released.
            if (state.LeftTrigger == 0) barrier.LeftTrigger = 0;
            if (state.RightTrigger == 0) barrier.RightTrigger = 0;
            if (barrier.LeftTrigger != 0) state.LeftTrigger = 0;
            if (barrier.RightTrigger != 0) state.RightTrigger = 0;
            HoldStick(ref state.ThumbLX, ref state.ThumbLY, ref barrier.ThumbLX, ref barrier.ThumbLY);
            HoldStick(ref state.ThumbRX, ref state.ThumbRY, ref barrier.ThumbRX, ref barrier.ThumbRY);
            return state;
        }

        private static void HoldStick(ref short x, ref short y, ref short bx, ref short by)
        {
            if (Math.Abs((int)x) <= 6000 && Math.Abs((int)y) <= 6000) bx = by = 0;
            if (Math.Abs((int)bx) > 6000 || Math.Abs((int)by) > 6000) x = y = 0;
        }

        private static PadState ReadPad(Gamepad p)
        {
            static int Mask(ButtonControl b, int bit) => b.isPressed ? bit : 0;
            static byte Trigger(ButtonControl b) => (byte)Mathf.RoundToInt(Mathf.Clamp01(b.ReadValue()) * 255);
            static short Axis(float x) => (short)Mathf.RoundToInt(Mathf.Clamp(x, -1, 1) * (x < 0 ? 32768 : 32767));
            var l = p.leftStick.ReadUnprocessedValue();
            var r = p.rightStick.ReadUnprocessedValue();
            return new PadState
            {
                Buttons = (ushort)(Mask(p.dpad.up, 1) | Mask(p.dpad.down, 2) | Mask(p.dpad.left, 4) | Mask(p.dpad.right, 8)
                    | Mask(p.startButton, 0x10) | Mask(p.selectButton, 0x20) | Mask(p.leftStickButton, 0x40) | Mask(p.rightStickButton, 0x80)
                    | Mask(p.leftShoulder, 0x100) | Mask(p.rightShoulder, 0x200)
                    | Mask(p.buttonSouth, 0x1000) | Mask(p.buttonEast, 0x2000) | Mask(p.buttonWest, 0x4000) | Mask(p.buttonNorth, 0x8000)),
                LeftTrigger = Trigger(p.leftTrigger), RightTrigger = Trigger(p.rightTrigger),
                ThumbLX = Axis(l.x), ThumbLY = Axis(l.y), ThumbRX = Axis(r.x), ThumbRY = Axis(r.y)
            };
        }
    }
}
