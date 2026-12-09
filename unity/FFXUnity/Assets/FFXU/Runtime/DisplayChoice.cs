// How a run picks its window: the command line wins for that run and is never written back over the saved choice.
// Width/Height 0 and WindowMode/Monitor -1 mean Current: leave whatever the window opened at.
using System;
using System.Globalization;
using UnityEngine;

namespace FFXU.Runtime
{
    internal readonly struct DisplayChoice
    {
        // WindowMode matches OptionsPanel: 0 borderless, 1 windowed, 2 exclusive. -1 is Current.
        internal readonly int Width, Height, WindowMode, Monitor;
        internal readonly bool SizeFromCommandLine, ModeFromCommandLine, MonitorFromCommandLine;

        internal DisplayChoice(int width, int height, int windowMode, int monitor, bool sizeFromCommandLine,
            bool modeFromCommandLine, bool monitorFromCommandLine)
        {
            Width = width;
            Height = height;
            WindowMode = windowMode;
            Monitor = monitor;
            SizeFromCommandLine = sizeFromCommandLine;
            ModeFromCommandLine = modeFromCommandLine;
            MonitorFromCommandLine = monitorFromCommandLine;
        }

        internal bool ForcesSize => Width >= 320 && Height >= 240;
        internal bool ForcesMode => WindowMode >= 0;
        internal bool ForcesMonitor => Monitor >= 0;
        internal bool AnyFromCommandLine => SizeFromCommandLine || ModeFromCommandLine || MonitorFromCommandLine;

        internal static DisplayChoice FromSaved(int width, int height, int windowMode, int monitor) =>
            new DisplayChoice(width, height, windowMode, monitor, false, false, false);

        internal DisplayChoice WithWindowMode(int windowMode) =>
            new DisplayChoice(Width, Height, windowMode, Monitor, SizeFromCommandLine, ModeFromCommandLine, MonitorFromCommandLine);

        /// <summary>
        /// The size, mode and monitor this run uses. A command-line value replaces the saved one for the run only.
        /// Unity's <c>-screen-width</c>, <c>-screen-height</c>, <c>-screen-fullscreen</c> and <c>-monitor</c>, and
        /// FFXU's <c>--width=</c>, <c>--height=</c>, <c>--fullscreen=</c>, <c>--window-mode=</c> and <c>--monitor=</c>.
        /// The last of each wins. A size outside 320×240..16384×16384 is ignored.
        /// </summary>
        internal static DisplayChoice Resolve(int savedWidth, int savedHeight, int savedMode, int savedMonitor, string[] args)
        {
            int? width = null, height = null, mode = null, monitor = null;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (Take(args, ref i, "-screen-width", out int w)) width = Size(w) ?? width;
                    else if (Take(args, ref i, "-screen-height", out int h)) height = Size(h) ?? height;
                    else if (Take(args, ref i, "-screen-fullscreen", out int f) && f is 0 or 1) mode = f == 0 ? 1 : 0;
                    else if (Take(args, ref i, "-monitor", out int m)) monitor = MonitorOf(m >= 1 ? m - 1 : -1) ?? monitor;
                    else if (Pref(a, "--width=", out int pw)) width = Size(pw) ?? width;
                    else if (Pref(a, "--height=", out int ph)) height = Size(ph) ?? height;
                    else if (Pref(a, "--monitor=", out int pm)) monitor = MonitorOf(pm) ?? monitor;
                    else if (a.StartsWith("--window-mode=", StringComparison.Ordinal) && ModeOf(a.Substring("--window-mode=".Length)) is { } wm)
                        mode = wm;
                    else if (a.StartsWith("--fullscreen=", StringComparison.Ordinal) && FullOf(a.Substring("--fullscreen=".Length)) is { } fs)
                        mode = fs;
                }
            }
            return new DisplayChoice(width ?? savedWidth, height ?? savedHeight, mode ?? savedMode, monitor ?? savedMonitor,
                width.HasValue || height.HasValue, mode.HasValue, monitor.HasValue);
        }

        private static int? Size(int value) => value is >= 320 and <= 16384 ? value : null;
        private static int? MonitorOf(int value) => value is >= -1 and <= 63 ? value : null;

        private static bool Take(string[] args, ref int i, string flag, out int value)
        {
            value = 0;
            if (!string.Equals(args[i], flag, StringComparison.Ordinal) || i + 1 >= args.Length) return false;
            if (!int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return false;
            i++;
            return true;
        }

        private static bool Pref(string arg, string prefix, out int value)
        {
            value = 0;
            return arg.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(arg.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static int? ModeOf(string text) => text.ToLowerInvariant() switch
        {
            "windowed" or "window" => 1,
            "borderless" => 0,
            "fullscreen" or "exclusive" => 2,
            "current" => -1,
            _ => null,
        };

        private static int? FullOf(string text) => text.ToLowerInvariant() switch
        {
            "0" or "off" or "false" => 1,
            "1" or "on" or "true" => 0,
            _ => null,
        };
    }

    /// <summary>
    /// A hand resize in windowed mode becomes the saved resolution once the size has held for
    /// <see cref="SettleSeconds"/>. The command line's own size is not saved. A fullscreen change (the OS) is not
    /// saved as the windowed size. Dragging resets the wait.
    /// </summary>
    internal sealed class WindowSizeWatch
    {
        internal const double SettleSeconds = 0.5;
        internal int SavedWidth, SavedHeight;
        internal bool Commit, Live;
        internal int LiveWidth, LiveHeight;
        private int _pendingW, _pendingH;
        private double _pendingSince;
        private bool _pending;
        private bool _cli;
        private int _cliW, _cliH;

        internal bool CommandLineOwns => _cli;
        /// <summary>This run was started with a size: nothing it does, including a drag, is written over the saved choice.</summary>
        internal void CommandLine(int width, int height) { _cli = true; _cliW = width; _cliH = height; }
        /// <summary>The player chose Current: keep that, and don't save the size the window already has.</summary>
        internal void HoldCurrent(int width, int height, double now = 0)
        {
            _opened = true;
            _openW = width;
            _openH = height;
            _openSince = now;
            SavedWidth = SavedHeight = 0;
            _pending = false;
            _expect = false;
        }

        /// <summary>A size this run applied itself. The frames before the window arrives are not a hand resize.</summary>
        internal void Expect(int width, int height) { _expect = true; _expectW = width; _expectH = height; _pending = false; }

        internal bool Dragging => _pending;

        /// <summary>True once, when a settled windowed size should be written as the chosen resolution.</summary>
        internal bool Observe(int width, int height, bool windowed, double now)
        {
            Commit = false;
            if (!windowed || width < 320 || height < 240)
            {
                _pending = false;
                Live = false;
                return false;
            }
            Live = true;
            LiveWidth = width;
            LiveHeight = height;
            // A size Settings or the start just applied: wait until the window arrives there, and don't save the in-between size.
            if (_expect)
            {
                if (width == _expectW && height == _expectH)
                {
                    _expect = false; _opened = true; _openW = width; _openH = height; _openSince = now;
                    SavedWidth = width; SavedHeight = height; _pending = false;
                }
                else if (!_pending || _pendingW != width || _pendingH != height)
                { _pending = true; _pendingW = width; _pendingH = height; _pendingSince = now; }
                else if (now - _pendingSince >= WindowApply.ExpireSeconds)
                {
                    // The window never arrived at the size we applied. That is the compositor, not a choice,
                    // and it must not block a later hand resize. Same wait as the apply: a configure can undo
                    // SetResolution for a moment, and that moment is not a give-up.
                    _expect = false; _opened = true; _openW = width; _openH = height; _openSince = now; _pending = false;
                }
                return false;
            }
            // Current: the size the window opened at, and a window-manager nudge in the first half-second, is not a choice.
            if (SavedWidth <= 0 && !_opened) { _opened = true; _openW = width; _openH = height; _openSince = now; return false; }
            if (SavedWidth <= 0 && now - _openSince < SettleSeconds)
            {
                if (width != _openW || height != _openH) { _openW = width; _openH = height; _openSince = now; }
                return false;
            }
            // A command-line run never saves, even when the window manager gives a different size.
            if (_cli || (SavedWidth <= 0 && width == _openW && height == _openH)) { _pending = false; return false; }
            if (width == SavedWidth && height == SavedHeight && SavedWidth > 0) { _pending = false; return false; }
            if (!_pending || _pendingW != width || _pendingH != height)
            {
                _pending = true;
                _pendingW = width;
                _pendingH = height;
                _pendingSince = now;
                return false;
            }
            if (now - _pendingSince < SettleSeconds) return false;
            SavedWidth = width;
            SavedHeight = height;
            _openW = width;
            _openH = height;
            _pending = false;
            Commit = true;
            return true;
        }

        private bool _opened, _expect;
        private double _openSince;
        private int _openW, _openH, _expectW, _expectH;
    }

    /// <summary>
    /// A size this run asked the window for. The compositor's configure is the authority: after
    /// <c>SetResolution</c>, a configure already in the queue can put the opening size back. Re-apply when a
    /// configure reports a size that is not the request, until the window reports the request or
    /// <see cref="ExpireSeconds"/> pass. Then give up, and do not save that size. A sample at the moment of the
    /// apply is not a new configure. A later sample is, even with the same numbers. Already there: no call (a second one flashes).
    /// </summary>
    internal struct WindowApply
    {
        internal const double ExpireSeconds = 2;
        internal int Width, Height, Mode;
        internal bool Pending;
        private double _until, _appliedAt;

        internal bool Request(int width, int height, int mode, int screenW, int screenH, int screenMode, double now)
        {
            Width = width;
            Height = height;
            Mode = mode;
            if (screenW == width && screenH == height && screenMode == mode) { Pending = false; return false; }
            Pending = true;
            _until = now + ExpireSeconds;
            _appliedAt = now;
            return true;
        }

        /// <summary>
        /// True when a sample later than the apply reports a size that is not the request. The same moment is not a
        /// new configure (the apply has not been answered yet). A later sample is, even when the numbers match the
        /// last one: the compositor sent the opening size again.
        /// </summary>
        internal bool OnConfigure(int screenW, int screenH, int screenMode, double now)
        {
            if (!Pending) return false;
            if (screenW == Width && screenH == Height && screenMode == Mode) { Pending = false; return false; }
            if (now >= _until) { Pending = false; return false; }
            if (now <= _appliedAt) return false;
            _appliedAt = now;
            return true;
        }
    }

    /// <summary>
    /// Lane B155 (f11-movie-fill): remembers the last windowed size and position, and computes the next mode and
    /// target resolution when F11 toggles between windowed and borderless fullscreen. Pure, for EditMode tests.
    /// </summary>
    internal struct FullscreenToggle
    {
        internal const int DefaultWindowedWidth = 1280, DefaultWindowedHeight = 720;

        internal bool HasLastWindowed;
        internal int LastWindowedWidth, LastWindowedHeight;
        internal bool HasLastWindowedPosition;
        internal int LastWindowedX, LastWindowedY;
        internal bool RestorePositionPending;
        private double _restorePositionUntil;

        internal static bool IsFullscreen(FullScreenMode mode) =>
            mode == FullScreenMode.FullScreenWindow || mode == FullScreenMode.ExclusiveFullScreen;

        /// <summary>Remembers a live windowed size and position whenever the window is in windowed mode.</summary>
        internal void ObserveWindowed(int width, int height, bool windowed, bool hasPosition, int x, int y)
        {
            if (!windowed || width < 320 || height < 240) return;
            HasLastWindowed = true;
            LastWindowedWidth = width;
            LastWindowedHeight = height;
            if (hasPosition)
            {
                HasLastWindowedPosition = true;
                LastWindowedX = x;
                LastWindowedY = y;
            }
        }

        internal readonly struct Target
        {
            internal readonly int Width, Height;
            /// <summary>Settings › Display index: 0 borderless, 1 windowed.</summary>
            internal readonly int WindowMode;
            internal readonly FullScreenMode ScreenMode;
            internal readonly bool RestorePosition;
            internal readonly int RestoreX, RestoreY;

            internal Target(int width, int height, int windowMode, FullScreenMode screenMode,
                bool restorePosition, int restoreX, int restoreY)
            {
                Width = width;
                Height = height;
                WindowMode = windowMode;
                ScreenMode = screenMode;
                RestorePosition = restorePosition;
                RestoreX = restoreX;
                RestoreY = restoreY;
            }
        }

        /// <summary>
        /// Computes the target mode and size when F11 is pressed:
        /// windowed → borderless fullscreen at the monitor's size (keeping the current windowed size and place);
        /// fullscreen → windowed at the last windowed size (falling back to the saved size, then a safe default) and place.
        /// </summary>
        internal Target Toggle(FullScreenMode currentMode, int screenW, int screenH,
            int monitorW, int monitorH, int savedWidth, int savedHeight,
            bool hasPosition, int posX, int posY, double now)
        {
            if (!IsFullscreen(currentMode))
            {
                ObserveWindowed(screenW, screenH, windowed: true, hasPosition, posX, posY);
                RestorePositionPending = false;
                int w = monitorW >= 320 ? monitorW : Math.Max(320, screenW);
                int h = monitorH >= 240 ? monitorH : Math.Max(240, screenH);
                return new Target(w, h, windowMode: 0, FullScreenMode.FullScreenWindow, false, 0, 0);
            }

            int targetW, targetH;
            if (HasLastWindowed && LastWindowedWidth >= 320 && LastWindowedHeight >= 240)
            {
                targetW = LastWindowedWidth;
                targetH = LastWindowedHeight;
            }
            else if (savedWidth >= 320 && savedHeight >= 240)
            {
                targetW = savedWidth;
                targetH = savedHeight;
            }
            else
            {
                targetW = DefaultWindowedWidth;
                targetH = DefaultWindowedHeight;
                if (monitorW >= 320 && monitorH >= 240 && (targetW >= monitorW || targetH >= monitorH))
                {
                    targetW = Math.Max(320, (monitorW * 3) / 4);
                    targetH = Math.Max(240, (monitorH * 3) / 4);
                }
            }

            bool restore = HasLastWindowedPosition;
            RestorePositionPending = restore;
            _restorePositionUntil = restore ? now + WindowApply.ExpireSeconds : 0;
            return new Target(targetW, targetH, windowMode: 1, FullScreenMode.Windowed,
                restore, LastWindowedX, LastWindowedY);
        }

        /// <summary>
        /// True once the window has settled back into Windowed mode and should be moved to its remembered place.
        /// </summary>
        internal bool ShouldRestorePosition(bool applyPending, FullScreenMode currentMode, double now, out int x, out int y)
        {
            x = LastWindowedX;
            y = LastWindowedY;
            if (!RestorePositionPending) return false;
            if (now >= _restorePositionUntil) { RestorePositionPending = false; return false; }
            if (applyPending || IsFullscreen(currentMode)) return false;
            RestorePositionPending = false;
            return true;
        }
    }
}
