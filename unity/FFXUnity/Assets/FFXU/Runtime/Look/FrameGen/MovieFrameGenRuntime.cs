#nullable enable
using System;

namespace FFXU.Runtime.Looks.FrameGen
{
    /// <summary>
    /// Process-wide live movie frame-generation state bridging Settings, CLI <c>--movie-fg=off|fsr3</c>,
    /// <see cref="LiveLook"/> (Remastered only), and <see cref="Media.MovieView"/>.
    /// </summary>
    public static class MovieFrameGenRuntime
    {
        private static bool _cliRead;
        private static MovieFrameGenMode? _cliOverride;
        private static MovieFrameGenMode? _testOverride;
        private static bool _savedEnabled;

        /// <summary>Event fired whenever the effective mode may have changed (settings edit, F7 look switch, or test override).</summary>
        public static event Action<MovieFrameGenMode>? Changed;

        /// <summary>CLI override parsed from <c>--movie-fg=off|fsr3</c>, or null if unset.</summary>
        public static MovieFrameGenMode? CliOverride
        {
            get
            {
                if (!_cliRead)
                {
                    _cliRead = true;
                    _cliOverride = MovieFrameGenSettings.ParseOverride(GameSettings.Arg("movie-fg"));
                }
                return _cliOverride;
            }
        }

        /// <summary>Effective mode right now (Classic always forces Off).</summary>
        public static MovieFrameGenMode Effective =>
            _testOverride.HasValue
                ? (LiveLook.Classic ? MovieFrameGenMode.Off : _testOverride.Value)
                : MovieFrameGenSettings.EffectiveMode(LiveLook.Classic, _savedEnabled, CliOverride);

        /// <summary>Applies the saved preference (called from OptionsPanel on start-up and toggle).</summary>
        public static void Apply(bool savedEnabled)
        {
            var prev = Effective;
            _savedEnabled = savedEnabled;
            var next = Effective;
            if (next != prev)
                Changed?.Invoke(next);
        }

        /// <summary>Temporary runtime override used by self-tests and benchmarks (null restores normal precedence).</summary>
        internal static void SetTestOverride(MovieFrameGenMode? mode)
        {
            var prev = Effective;
            _testOverride = mode;
            var next = Effective;
            if (next != prev)
                Changed?.Invoke(next);
        }

        /// <summary>Display label for Settings › Graphics › Movies › "60 fps movies (experimental)".</summary>
        public static string Label(UserSettings settings, bool gpuSupported = true)
        {
            if (LiveLook.Classic) return "Off (classic look)";
            if (!gpuSupported) return "Off (unsupported)";
            if (CliOverride is { } cli)
                return (cli != MovieFrameGenMode.Off ? "On" : "Off") + " (this run)";
            return settings.MovieFrameGen ? "On" : "Off";
        }

        /// <summary>EditMode test helper: resets cached CLI state.</summary>
        internal static void ResetForTest(MovieFrameGenMode? cliOverride = null, bool savedEnabled = false)
        {
            _cliRead = true;
            _cliOverride = cliOverride;
            _testOverride = null;
            _savedEnabled = savedEnabled;
        }
    }
}
