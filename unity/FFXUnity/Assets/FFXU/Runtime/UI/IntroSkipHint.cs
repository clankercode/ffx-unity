// FFXU (lane B323, intro-skip-hint): polished "Press <key/pad> to skip" hint during skippable intro and FMV phases.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>The skippable intro / FMV phase currently on screen, if any.</summary>
    internal enum IntroSkipPhase : byte
    {
        None,
        /// <summary>Start-up autosave notice (<c>OpeningScreen.swf</c>) behind <see cref="OpeningView"/>'s curtain.</summary>
        StartupNotice,
        /// <summary>Project logo (<c>0x15c</c>, <c>memochek</c>) or campfire opening / attract (<c>0x15d</c>, <c>loopdemo</c>).</summary>
        IntroMap,
        /// <summary>Skippable full-screen FMV (including <c>OPN_us</c>).</summary>
        Movie,
    }

    /// <summary>What a single pressed control means while a skippable phase is active.</summary>
    internal enum IntroInputKind : byte
    {
        /// <summary>System hotkey, modifier, or unrelated input: neither skips nor triggers the hint.</summary>
        Ignore,
        /// <summary>The real skip input for this phase.</summary>
        Skip,
        /// <summary>A non-skip press: show or refresh the skip hint and withhold the press from the game.</summary>
        NonSkip,
    }

    /// <summary>
    /// Pure phase-detection, input-classification, and binding-label rules for <see cref="IntroSkipHintView"/>.
    /// Free of Unity scene objects so EditMode tests exercise every branch directly.
    /// </summary>
    internal static class IntroSkipRules
    {
        /// <summary>The game's Start DirectInput scan code (default key B).</summary>
        internal const int StartScan = 0x30;
        /// <summary>The game's Start XInput button bit (Start / Menu / Options).</summary>
        internal const int StartPadBit = 0x10;
        /// <summary>The game's Select / View XInput button bit (opens the PC menu on intro maps).</summary>
        internal const int SelectPadBit = 0x20;
        /// <summary>The one map where the game sets <c>g_FMVPlayerManager +0x74e</c> and forbids skipping FMVs.</summary>
        internal const int NoSkipMovieMap = MovieView.TheaterMap; // 0xb8: the Luca Theater's movie-sphere room (lane B435 names it)
        /// <summary>All XInput button bits polled on a gamepad (mirrors <see cref="GameInput"/>).</summary>
        internal static readonly int[] AllPadBits =
        {
            0x1, 0x2, 0x4, 0x8, 0x10, 0x20, 0x40, 0x80, 0x100, 0x200, 0x1000, 0x2000, 0x4000, 0x8000,
        };

        /// <summary>
        /// Decides which skippable phase (if any) is active right now.
        /// Mirrors the WASM port's map rule (348/349, no battle, no FMV) plus FFXU's own startup notice and
        /// skippable FMV playback, while staying silent whenever auto-skip or any modal/blocking UI is up.
        /// </summary>
        internal static IntroSkipPhase DetectPhase(
            bool startupNoticeShowing,
            bool autoSkippingLogo,
            bool movieActive,
            bool movieSkippable,
            int map,
            bool battle,
            bool mapChange,
            bool uiBlocked)
        {
            if (uiBlocked) return IntroSkipPhase.None;
            if (movieActive) return movieSkippable ? IntroSkipPhase.Movie : IntroSkipPhase.None;
            if (startupNoticeShowing) return IntroSkipPhase.StartupNotice;
            if (!battle && !mapChange && !autoSkippingLogo
                && (map == OpeningView.ProjectLogoMap || map == OpeningView.LoopDemoMap))
                return IntroSkipPhase.IntroMap;
            return IntroSkipPhase.None;
        }

        /// <summary>True for modifiers and non-game utility keys that never mean "skip" or "failed skip".</summary>
        internal static bool IsModifierOrSystemKey(Key key) => key switch
        {
            Key.None or Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
                or Key.LeftAlt or Key.RightAlt or Key.LeftMeta or Key.RightMeta
                or Key.ContextMenu or Key.CapsLock or Key.NumLock or Key.ScrollLock
                or Key.PrintScreen or Key.Pause => true,
            _ => false,
        };

        /// <summary>Classifies a newly pressed keyboard key during <paramref name="phase"/>.</summary>
        internal static IntroInputKind ClassifyKey(
            IntroSkipPhase phase,
            Key key,
            int scanCode,
            int boundStartScan,
            Key boundMovieSkipKey,
            bool isWithheldFfxuKey,
            bool isSpeedChordArrow)
        {
            if (phase == IntroSkipPhase.None || IsModifierOrSystemKey(key)) return IntroInputKind.Ignore;
            if (isSpeedChordArrow) return IntroInputKind.Ignore;

            if (phase == IntroSkipPhase.Movie)
            {
                if (boundMovieSkipKey != Key.None && key == boundMovieSkipKey) return IntroInputKind.Skip;
                if (isWithheldFfxuKey) return IntroInputKind.Ignore;
                return IntroInputKind.NonSkip;
            }

            // StartupNotice and IntroMap both skip with Start (default B, scan 0x30).
            if (boundStartScan != 0 && scanCode == boundStartScan) return IntroInputKind.Skip;
            if (isWithheldFfxuKey) return IntroInputKind.Ignore;
            return IntroInputKind.NonSkip;
        }

        /// <summary>Classifies a newly pressed gamepad button bit during <paramref name="phase"/>.</summary>
        internal static IntroInputKind ClassifyPadButton(
            IntroSkipPhase phase,
            int padBit,
            int boundStartPadBit,
            bool opensPcMenu)
        {
            if (phase == IntroSkipPhase.None || padBit == 0) return IntroInputKind.Ignore;
            if (boundStartPadBit != 0 && padBit == boundStartPadBit) return IntroInputKind.Skip;
            if (opensPcMenu) return IntroInputKind.Ignore;
            return IntroInputKind.NonSkip;
        }

        /// <summary>Classifies a newly pressed mouse button during <paramref name="phase"/>.</summary>
        internal static IntroInputKind ClassifyMouseClick(IntroSkipPhase phase, bool overSkipFmvButton)
        {
            if (phase == IntroSkipPhase.None) return IntroInputKind.Ignore;
            if (phase == IntroSkipPhase.Movie && overSkipFmvButton) return IntroInputKind.Ignore;
            return IntroInputKind.NonSkip;
        }

        /// <summary>
        /// The real skip control's short badge label for <paramref name="phase"/> and <paramref name="device"/>,
        /// reading the player's current bindings (<see cref="GameInput"/> and <see cref="FfxuKeys"/>).
        /// Returns empty string when the skip action is unbound (no misleading "?" hint is shown).
        /// </summary>
        internal static string SkipBadgeLabel(UserSettings prefs, IntroSkipPhase phase, PromptDevice device, Key movieSkipKey)
        {
            if (phase == IntroSkipPhase.None) return "";
            if (phase == IntroSkipPhase.Movie && device == PromptDevice.Keyboard)
            {
                return movieSkipKey == Key.None ? "" : FfxuKeys.KeyName(movieSkipKey);
            }
            if (device == PromptDevice.Keyboard)
            {
                int scan = GameInput.ControlOf(prefs, StartScan, false);
                return scan == 0 ? "" : ButtonGlyphs.KeyName(scan);
            }
            int padBit = GameInput.ControlOf(prefs, StartPadBit, true);
            return padBit == 0 ? "" : ButtonGlyphs.PadName(padBit, device == PromptDevice.PlayStation);
        }

        /// <summary>Whether the player pressed the bound pad Start button this frame (for <see cref="MovieView"/>).</summary>
        internal static bool PadMovieSkipPressed(GameHost? host, Gamepad? pad)
        {
            if (pad == null || !FfxuKeys.HotkeysFree(host)) return false;
            int bit = GameInput.ControlOf(UserSettings.Current, StartPadBit, true);
            if (bit == 0) return false;
            var ctrl = GameInput.PadButton(pad, bit);
            return ctrl != null && ctrl.wasPressedThisFrame
                && !FfxuKeys.IsPadBlocked((ushort)bit, ctrl.isPressed, ctrl.wasPressedThisFrame, Time.frameCount);
        }
    }

    /// <summary>
    /// Pure fade-in / hold / fade-out state machine for the intro skip hint.
    /// Hidden until a non-skip press arrives; fades in quickly, holds a few seconds, and fades out smoothly.
    /// Pressing again refreshes the hold (ramping smoothly up from current opacity if fading out) without stacking.
    /// </summary>
    internal sealed class IntroSkipHintController
    {
        internal const double FadeInSeconds = 0.25;
        internal const double HoldSeconds = 5.0;
        internal const double FadeOutSeconds = 0.50;

        internal enum Stage : byte { Hidden, FadeIn, Hold, FadeOut }

        private Stage _stage = Stage.Hidden;
        private double _stageStart;
        private double _holdUntil;
        private float _fadeFrom;
        private IntroSkipPhase _phase = IntroSkipPhase.None;
        private int _phaseMap = -1;

        internal Stage CurrentStage => _stage;
        internal IntroSkipPhase ActivePhase => _phase;
        internal float Alpha { get; private set; }
        internal bool Visible => _stage != Stage.Hidden && Alpha > 0.001f;
        internal bool MouseFmvHint { get; private set; }
        internal int ShowCount { get; private set; }
        internal int RefreshCount { get; private set; }

        /// <summary>Resets immediately to hidden (zero opacity).</summary>
        internal void HideImmediate()
        {
            _stage = Stage.Hidden;
            Alpha = 0f;
            MouseFmvHint = false;
        }

        /// <summary>
        /// Synchronizes the current phase and map. Leaving a skippable phase hides the hint immediately so it never
        /// lingers on the Title menu or gameplay. Entering the opening (<c>0x15d</c>) directly from the project logo
        /// (<c>0x15c</c>) refreshes an already-visible hint's hold. Returns true when transitioning OUT of a skippable
        /// phase (callers use this to install a held-input release barrier).
        /// </summary>
        internal bool SyncPhase(IntroSkipPhase phase, int map, double now = double.NaN)
        {
            bool wasSkippable = _phase != IntroSkipPhase.None;
            bool leftSkippable = wasSkippable && phase == IntroSkipPhase.None;
            if (phase == IntroSkipPhase.None || phase != _phase)
            {
                HideImmediate();
            }
            else if (phase == IntroSkipPhase.IntroMap && _phaseMap >= 0 && map != _phaseMap
                && _stage != Stage.Hidden && !double.IsNaN(now))
            {
                NotifyNonSkip(now, MouseFmvHint);
            }
            _phase = phase;
            _phaseMap = map;
            return leftSkippable;
        }

        /// <summary>Triggers or refreshes the hint on a non-skip press at <paramref name="now"/>.</summary>
        internal void NotifyNonSkip(double now, bool mouseClickOnFmv = false)
        {
            if (_phase == IntroSkipPhase.None) return;
            MouseFmvHint = mouseClickOnFmv && _phase == IntroSkipPhase.Movie;
            if (_stage == Stage.Hidden)
            {
                _stage = Stage.FadeIn;
                _stageStart = now;
                _fadeFrom = 0f;
                _holdUntil = now + FadeInSeconds + HoldSeconds;
                Alpha = 0.01f; // start visible on the press frame so the fade-in begins immediately
                ShowCount++;
            }
            else if (_stage == Stage.FadeOut)
            {
                // Ramp smoothly back up from current alpha without popping.
                _stage = Stage.FadeIn;
                _fadeFrom = Alpha;
                double remaining = FadeInSeconds * (1.0 - Alpha);
                _stageStart = now - Alpha * FadeInSeconds;
                _holdUntil = now + remaining + HoldSeconds;
                RefreshCount++;
            }
            else if (_stage == Stage.FadeIn)
            {
                double remaining = Math.Max(0.0, FadeInSeconds - (now - _stageStart));
                _holdUntil = now + remaining + HoldSeconds;
                RefreshCount++;
            }
            else // Stage.Hold
            {
                _holdUntil = now + HoldSeconds;
                RefreshCount++;
            }
        }

        /// <summary>Advances fade/hold animation to <paramref name="now"/>. Zero allocation.</summary>
        internal float Tick(double now)
        {
            if (_phase == IntroSkipPhase.None || _stage == Stage.Hidden)
            {
                _stage = Stage.Hidden;
                Alpha = 0f;
                return 0f;
            }

            if (_stage == Stage.FadeIn)
            {
                double elapsed = Math.Max(0.0, now - _stageStart);
                if (elapsed + 1e-6 >= FadeInSeconds)
                {
                    Alpha = 1f;
                    _stage = Stage.Hold;
                }
                else
                {
                    float t = (float)(elapsed / FadeInSeconds);
                    // Smoothstep ease-out for crisp entry.
                    Alpha = Math.Max(0.01f, Math.Max(_fadeFrom, t * (2f - t)));
                    return Alpha;
                }
            }

            if (_stage == Stage.Hold)
            {
                if (now >= _holdUntil)
                {
                    _stage = Stage.FadeOut;
                    _stageStart = _holdUntil;
                    _fadeFrom = 1f;
                }
                else
                {
                    Alpha = 1f;
                    return 1f;
                }
            }

            if (_stage == Stage.FadeOut)
            {
                double elapsed = Math.Max(0.0, now - _stageStart);
                if (elapsed + 1e-6 >= FadeOutSeconds)
                {
                    HideImmediate();
                    return 0f;
                }
                float t = (float)(elapsed / FadeOutSeconds);
                Alpha = _fadeFrom * (1f - t) * (1f - t);
                return Alpha;
            }

            return Alpha;
        }
    }

    /// <summary>
    /// Live UI view and pre-poll input handler for the intro / FMV skip hint.
    /// Lives on <see cref="Ui"/>'s front-tier safe area (bottom-right, clear of subtitles and <see cref="SkipFmvButton"/>),
    /// uses <see cref="UsageHints.DynamicTransform"/> + <see cref="UsageHints.DynamicColor"/> with off-screen translate,
    /// and allocates 0 B/frame in steady state.
    /// </summary>
    internal sealed class IntroSkipHintView
    {
        internal const string LayerName = "intro-skip-hint-safe";
        private const string PrefixText = "Press";
        private const string SuffixText = "to skip";
        private const string SuffixMovieMouseText = "to skip  ·  or click Skip FMV";

        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);

        private readonly VisualElement _layer, _box;
        private readonly Label _prefix, _badge, _suffix;
        private readonly IntroSkipHintController _controller = new IntroSkipHintController();

        private bool _shown;
        private bool _classicApplied;
        private float _appliedAlpha = -1f;
        private IntroSkipPhase _labelPhase = IntroSkipPhase.None;
        private PromptDevice _labelDevice = PromptDevice.Keyboard;
        private int _labelGlyphVersion = -1;
        private int _labelFfxuVersion = -1;
        private bool _labelMouseFmv;
        private bool _hadLeftTrigger, _hadRightTrigger;
        private bool _startSkipQueued;
        private PromptDevice? _mouseDeviceOverride;

        internal VisualElement Layer => _layer;
        internal VisualElement Box => _box;
        internal IntroSkipHintController Controller => _controller;
        internal bool Visible => _shown && _controller.Visible;
        internal float Alpha => _controller.Alpha;
        internal IntroSkipPhase ActivePhase => _controller.ActivePhase;
        internal string BadgeText => _badge.text;
        internal string SuffixLabelText => _suffix.text;
        internal Rect Bounds => _box.worldBound;
        internal bool ClassicLook => _classicApplied;
        internal int SkipsTriggered { get; private set; }

        internal IntroSkipHintView(VisualElement root)
        {
            _layer = UiOrder.MarkFront(SafeArea.Attach(
                new VisualElement { name = LayerName, pickingMode = PickingMode.Ignore }, root));
            _box = new VisualElement { name = "intro-skip-hint", pickingMode = PickingMode.Ignore };
            _box.AddToClassList("intro-skip-hint");
            _box.usageHints = UsageHints.DynamicTransform | UsageHints.DynamicColor;
            _layer.Add(_box);

            _prefix = Ui.Label(_box, "intro-skip-text", PrefixText);
            _badge = Ui.Label(_box, "intro-skip-key", "B");
            _suffix = Ui.Label(_box, "intro-skip-text", SuffixText);

            _box.style.translate = OffScreen;
            _box.style.opacity = 0f;
            _appliedAlpha = 0f;
        }

        /// <summary>
        /// Runs in <see cref="GameHost.Update"/> right after <see cref="PauseView.ReadOpenInput"/> and BEFORE
        /// <see cref="GameInput.Poll"/> so non-skip presses are withheld on the same frame and held inputs never
        /// leak into the Title menu. Zero allocation per frame.
        /// </summary>
        internal void ReadInput(GameHost host, FfxGame game, OpeningView? opening, bool uiBlocked, double now)
        {
            var s = host.View.Current;
            var movie = MovieView.Instance;
            bool movieActive = movie != null && movie.IsActive;
            bool movieSkippable = movieActive
                && !movie!.Skipping
                && movie.Playback.playing
                && !movie.Playback.ended
                && !movie.Playback.skip_applied
                && !movie.Playback.skip_rejected
                && (s == null || s.World.Map != IntroSkipRules.NoSkipMovieMap);
            bool noticeShowing = opening != null && opening.NoticeShowing;
            bool autoSkipLogo = opening != null && opening.WillAutoSkipLogo(host);
            int map = s != null ? s.World.Map : 0;
            bool battle = s != null && s.World.Battle;
            bool mapChange = s != null && s.World.MapChange;

            var phase = IntroSkipRules.DetectPhase(
                noticeShowing,
                autoSkipLogo,
                movieActive,
                movieSkippable,
                map,
                battle,
                mapChange,
                uiBlocked || !host.Focused);

            bool leftPhase = _controller.SyncPhase(phase, map, now);
            if (leftPhase)
            {
                // Drop any pending Start tap immediately and block held keys so nothing leaks into the Title menu.
                if (_startSkipQueued)
                {
                    host.ClearTap(IntroSkipRules.StartScan);
                    _startSkipQueued = false;
                }
                GameInput.BlockHeldInput();
                _hadLeftTrigger = false;
                _hadRightTrigger = false;
                ApplyVisual(0f, false);
                return;
            }

            if (phase == IntroSkipPhase.None)
            {
                if (_startSkipQueued)
                {
                    host.ClearTap(IntroSkipRules.StartScan);
                    _startSkipQueued = false;
                }
                _hadLeftTrigger = false;
                _hadRightTrigger = false;
                return;
            }

            var kb = FfxuKeys.ScreenKeyboard();
            var pad = FfxuKeys.ScreenPad();
            var mouse = Mouse.current;
            ButtonGlyphs.Observe(kb, pad, Time.frameCount);

            var prefs = UserSettings.Current;
            int boundStartScan = GameInput.ControlOf(prefs, IntroSkipRules.StartScan, false);
            int boundStartPad = GameInput.ControlOf(prefs, IntroSkipRules.StartPadBit, true);
            Key movieSkipKey = FfxuKeys.KeyOf(FfxuAction.SkipMovie);
            bool speedChord = kb != null && GameInput.SpeedChord(kb);

            bool skipPressed = false;
            bool nonSkipPressed = false;
            bool nonSkipFromKeyboard = false;
            bool nonSkipFromPad = false;
            bool nonSkipFromMouse = false;
            bool mouseClickOnFmv = false;

            if (kb != null)
            {
                var all = kb.allKeys;
                for (int i = 0; i < all.Count; i++)
                {
                    var ctrl = all[i];
                    if (!ctrl.wasPressedThisFrame) continue;
                    Key key = ctrl.keyCode;
                    if (FfxuKeys.IsKeyBlocked(kb, key)) continue;
                    int scan = ScanCode.Of(key) ?? 0;
                    bool chordArrow = speedChord && (key is Key.UpArrow or Key.DownArrow or Key.LeftArrow or Key.RightArrow);
                    var kind = IntroSkipRules.ClassifyKey(
                        phase, key, scan, boundStartScan, movieSkipKey, FfxuKeys.Withheld(key), chordArrow);
                    if (kind == IntroInputKind.Skip)
                    {
                        skipPressed = true;
                        if (scan != 0 && phase != IntroSkipPhase.IntroMap) GameInput.WithholdUntilReleased(scan);
                    }
                    else if (kind == IntroInputKind.NonSkip)
                    {
                        nonSkipPressed = true;
                        nonSkipFromKeyboard = true;
                        if (scan != 0) GameInput.WithholdUntilReleased(scan);
                    }
                }
            }

            if (pad != null)
            {
                bool selectOpensMenu = s != null && PcMenuRouting.PadOpens(PcMenuRouting.Route(s, false));
                var bits = IntroSkipRules.AllPadBits;
                for (int i = 0; i < bits.Length; i++)
                {
                    int bit = bits[i];
                    var ctrl = GameInput.PadButton(pad, bit);
                    if (ctrl == null || !ctrl.wasPressedThisFrame) continue;
                    if (FfxuKeys.IsPadBlocked((ushort)bit, ctrl.isPressed, ctrl.wasPressedThisFrame, Time.frameCount)) continue;
                    bool opensMenu = bit == IntroSkipRules.SelectPadBit && selectOpensMenu;
                    var kind = IntroSkipRules.ClassifyPadButton(phase, bit, boundStartPad, opensMenu);
                    if (kind == IntroInputKind.Skip)
                    {
                        skipPressed = true;
                        if (phase != IntroSkipPhase.IntroMap) GameInput.WithholdPadButtonUntilReleased((ushort)bit);
                    }
                    else if (kind == IntroInputKind.NonSkip)
                    {
                        nonSkipPressed = true;
                        nonSkipFromPad = true;
                        GameInput.WithholdPadButtonUntilReleased((ushort)bit);
                    }
                }
                bool lt = pad.leftTrigger.ReadValue() > 0.5f;
                bool rt = pad.rightTrigger.ReadValue() > 0.5f;
                if ((lt && !_hadLeftTrigger) || (rt && !_hadRightTrigger))
                {
                    nonSkipPressed = true;
                    nonSkipFromPad = true;
                    GameInput.BlockHeldInput();
                }
                _hadLeftTrigger = lt;
                _hadRightTrigger = rt;
            }
            else
            {
                _hadLeftTrigger = false;
                _hadRightTrigger = false;
            }

            if (mouse != null)
            {
                bool leftDown = mouse.leftButton.wasPressedThisFrame;
                bool rightDown = mouse.rightButton.wasPressedThisFrame;
                bool middleDown = mouse.middleButton.wasPressedThisFrame;
                if (leftDown || rightDown || middleDown)
                {
                    Vector2 pos = mouse.position.ReadValue();
                    bool inside = pos.x >= 0f && pos.y >= 0f && pos.x < Screen.width && pos.y < Screen.height;
                    if (inside)
                    {
                        bool overSkipFmv = phase == IntroSkipPhase.Movie && IsPointerOverSkipFmv(pos);
                        if (IntroSkipRules.ClassifyMouseClick(phase, overSkipFmv) == IntroInputKind.NonSkip)
                        {
                            nonSkipPressed = true;
                            nonSkipFromMouse = true;
                            mouseClickOnFmv = phase == IntroSkipPhase.Movie && SkipFmvButton.Enabled;
                            if (leftDown) GameInput.WithholdMouseButton(0);
                            if (rightDown) GameInput.WithholdMouseButton(1);
                            if (middleDown) GameInput.WithholdMouseButton(2);
                        }
                    }
                }
            }

            if (skipPressed)
            {
                SkipsTriggered++;
                _controller.HideImmediate();
                if (phase == IntroSkipPhase.StartupNotice)
                {
                    opening?.SkipNotice(game);
                    GameInput.BlockHeldInput();
                }
                else if (phase == IntroSkipPhase.IntroMap && !mapChange)
                {
                    // Queue a single update-paced Start tap so a fast 1-frame press at high FPS is never missed by the
                    // 30 Hz native core, without stacking multiple taps if Start is spammed. Cleared immediately on
                    // phase exit so it cannot leak into the Title menu.
                    if (host.TapUpdatesIfIdle(IntroSkipRules.StartScan, 3))
                        _startSkipQueued = true;
                }
                // For IntroSkipPhase.Movie, MovieView.LateUpdate handles SkipMovie / PadMovieSkipPressed via MovieView.Skip().
                ApplyVisual(0f, false);
                return;
            }

            if (nonSkipPressed && !(_startSkipQueued && host.IsScanTapBusy(IntroSkipRules.StartScan)))
            {
                if (nonSkipFromPad)
                    _mouseDeviceOverride = pad is DualShockGamepad ? PromptDevice.PlayStation : PromptDevice.Xbox;
                else if (nonSkipFromMouse && !nonSkipFromKeyboard)
                    _mouseDeviceOverride = PromptDevice.Keyboard;
                else if (nonSkipFromKeyboard)
                    _mouseDeviceOverride = null;

                PromptDevice device = _mouseDeviceOverride ?? ButtonGlyphs.Current;
                // Verify a valid skip label exists before showing a hint (never promise an unbound key).
                SyncLabel(prefs, phase, device, movieSkipKey, mouseClickOnFmv);
                if (_badge.text.Length > 0)
                    _controller.NotifyNonSkip(now, mouseClickOnFmv);
            }
        }

        /// <summary>Updates opacity, classic/remastered styling, and visibility once per frame. Zero allocation.</summary>
        internal void TickVisual(double now, bool classic, VisualElement? bootCurtain)
        {
            if (_classicApplied != classic)
            {
                _classicApplied = classic;
                _box.EnableInClassList("intro-skip-classic", classic);
            }

            float alpha = _controller.Tick(now);
            if (_controller.Visible)
            {
                SyncLabel(
                    UserSettings.Current,
                    _controller.ActivePhase,
                    _mouseDeviceOverride ?? ButtonGlyphs.Current,
                    FfxuKeys.KeyOf(FfxuAction.SkipMovie),
                    _controller.MouseFmvHint);
                if (bootCurtain != null) UiOrder.PlaceAfter(_layer, bootCurtain);
            }
            else
            {
                _mouseDeviceOverride = null;
            }
            ApplyVisual(alpha, _controller.Visible);
        }

        /// <summary>For EditMode tests: exercises label sync + visual tick with explicit state and zero allocations.</summary>
        internal void TickForTest(
            IntroSkipPhase phase,
            int map,
            bool nonSkipPress,
            bool mouseFmvHint,
            PromptDevice device,
            Key movieSkipKey,
            bool classic,
            double now)
        {
            _controller.SyncPhase(phase, map, now);
            if (nonSkipPress)
            {
                SyncLabel(UserSettings.Current, phase, device, movieSkipKey, mouseFmvHint);
                if (_badge.text.Length > 0)
                    _controller.NotifyNonSkip(now, mouseFmvHint);
            }
            if (_classicApplied != classic)
            {
                _classicApplied = classic;
                _box.EnableInClassList("intro-skip-classic", classic);
            }
            float alpha = _controller.Tick(now);
            if (_controller.Visible)
                SyncLabel(UserSettings.Current, _controller.ActivePhase, device, movieSkipKey, _controller.MouseFmvHint);
            ApplyVisual(alpha, _controller.Visible);
        }

        private void SyncLabel(UserSettings prefs, IntroSkipPhase phase, PromptDevice device, Key movieSkipKey, bool mouseFmvHint)
        {
            int gv = ButtonGlyphs.Version;
            int fv = FfxuKeys.Version;
            if (phase == _labelPhase && device == _labelDevice && gv == _labelGlyphVersion
                && fv == _labelFfxuVersion && mouseFmvHint == _labelMouseFmv)
                return;
            _labelPhase = phase;
            _labelDevice = device;
            _labelGlyphVersion = gv;
            _labelFfxuVersion = fv;
            _labelMouseFmv = mouseFmvHint;
            string badge = IntroSkipRules.SkipBadgeLabel(prefs, phase, device, movieSkipKey);
            Ui.Text(_badge, badge);
            Ui.Text(_suffix, mouseFmvHint ? SuffixMovieMouseText : SuffixText);
        }

        private void ApplyVisual(float alpha, bool show)
        {
            if (_shown != show)
            {
                _shown = show;
                var at = show ? OnScreen : OffScreen;
                if (_box.style.translate.value.x.value != at.x.value) _box.style.translate = at;
            }
            float clamped = show ? Mathf.Clamp01(alpha) : 0f;
            if (Mathf.Abs(_appliedAlpha - clamped) > 0.002f)
            {
                _appliedAlpha = clamped;
                _box.style.opacity = clamped;
            }
        }

        private static bool IsPointerOverSkipFmv(Vector2 screenPos)
        {
            var btn = SkipFmvButton.Instance;
            if (btn == null || !btn.IsVisible || btn.ButtonElement == null || btn.ButtonElement.panel == null) return false;
            var root = btn.ButtonElement.panel.visualTree.worldBound;
            if (root.width <= 0f || root.height <= 0f || Screen.width <= 0 || Screen.height <= 0) return false;
            var panelPos = new Vector2(
                screenPos.x * root.width / Screen.width,
                (Screen.height - screenPos.y) * root.height / Screen.height);
            return btn.ButtonElement.worldBound.Contains(panelPos);
        }
    }
}
