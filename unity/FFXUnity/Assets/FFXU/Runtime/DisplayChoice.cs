// How a run picks its window: the command line wins for that run and is never written back over the saved choice.
// Width/Height 0 and WindowMode/Monitor -1 mean Current: leave whatever the window opened at.
using System;
using System.Globalization;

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
        internal void HoldCurrent(int width, int height)
        {
            _opened = true;
            _openW = width;
            _openH = height;
            _openSince = 0;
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
    /// <see cref="ExpireSeconds"/> pass. Then give up, and do not save that size. The same configure is answered
    /// once, so a window the compositor will not resize is not fought every frame. Already there: no call (a second one flashes).
    /// </summary>
    internal struct WindowApply
    {
        internal const double ExpireSeconds = 2;
        internal int Width, Height, Mode;
        internal bool Pending;
        private double _until;
        private int _answeredW, _answeredH, _answeredMode;
        private bool _answered;

        internal bool Request(int width, int height, int mode, int screenW, int screenH, int screenMode, double now)
        {
            Width = width;
            Height = height;
            Mode = mode;
            if (screenW == width && screenH == height && screenMode == mode) { Pending = false; return false; }
            Pending = true;
            _until = now + ExpireSeconds;
            _answered = false;
            return true;
        }

        /// <summary>True when this configure undid the request and has not already been answered.</summary>
        internal bool OnConfigure(int screenW, int screenH, int screenMode, double now)
        {
            if (!Pending) return false;
            if (screenW == Width && screenH == Height && screenMode == Mode) { Pending = false; return false; }
            if (now >= _until) { Pending = false; return false; }
            if (_answered && _answeredW == screenW && _answeredH == screenH && _answeredMode == screenMode) return false;
            _answered = true;
            _answeredW = screenW;
            _answeredH = screenH;
            _answeredMode = screenMode;
            return true;
        }
    }
}
