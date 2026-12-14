// FFXU (lane B359, hold-repeat): single shared directional hold-repeat rule used by every FFXU
// menu and mirrored into the native input repeat pacer (native/ffx-unity-core/src/input_timing.rs).
//
// Presets (Settings › Controls › "Menu repeat speed", default Fast):
//   0 = Normal  : 233 ms delay, 100 ms base (10.0 Hz), after 1.00 s -> 50 ms   (20.0 Hz, 2.0x)
//   1 = Fast    : 200 ms delay,  75 ms base (13.3 Hz), after 0.90 s -> 37.5 ms (26.7 Hz, 2.0x)
//   2 = Fastest : 170 ms delay,  50 ms base (20.0 Hz), after 0.75 s -> 33.3 ms (30.0 Hz, 1.5x)
//
// All presets keep InitialDelay >= 170 ms (safely above normal single taps at x1-x16) and
// AccelInterval >= 1/30 s (deliverable cleanly at x1 30 Hz).
using System;
using FFXU.Interop;

namespace FFXU.Runtime
{
    public enum MenuRepeatSpeed
    {
        Normal = 0,
        Fast = 1,
        Fastest = 2,
    }

    public readonly struct MenuRepeatProfile
    {
        public readonly double InitialDelay;
        public readonly double BaseInterval;
        public readonly double AccelAfter;
        public readonly double AccelInterval;

        public MenuRepeatProfile(double initialDelay, double baseInterval, double accelAfter, double accelInterval)
        {
            InitialDelay = initialDelay;
            BaseInterval = baseInterval;
            AccelAfter = accelAfter;
            AccelInterval = accelInterval;
        }

        public double IntervalFor(double holdElapsed) => holdElapsed >= AccelAfter ? AccelInterval : BaseInterval;
    }

    /// <summary>
    /// Zero-allocation value-type directional hold-repeat state shared by every FFXU menu.
    /// Fires immediately on a fresh press or direction change, waits <see cref="MenuRepeatProfile.InitialDelay"/>,
    /// repeats at <see cref="MenuRepeatProfile.BaseInterval"/>, and accelerates to
    /// <see cref="MenuRepeatProfile.AccelInterval"/> after <see cref="MenuRepeatProfile.AccelAfter"/> seconds.
    /// </summary>
    public struct MenuRepeatState
    {
        private const double Epsilon = 1e-4;
        private int _held;
        private double _startedAt;
        private double _nextAt;

        public int Held => _held;

        public void Reset()
        {
            _held = 0;
            _startedAt = 0.0;
            _nextAt = 0.0;
        }

        public bool Step(int direction, double now) => Step(direction, now, false, MenuRepeat.CurrentProfile);

        public bool Step(int direction, double now, in MenuRepeatProfile profile) => Step(direction, now, false, in profile);

        public bool Step(int direction, double now, bool freshPress) => Step(direction, now, freshPress, MenuRepeat.CurrentProfile);

        public bool Step(int direction, double now, bool freshPress, in MenuRepeatProfile profile)
        {
            if (direction == 0)
            {
                Reset();
                return false;
            }
            if (freshPress || direction != _held)
            {
                _held = direction;
                _startedAt = now;
                _nextAt = now + profile.InitialDelay;
                return true;
            }
            if (now + Epsilon >= _nextAt)
            {
                double interval = profile.IntervalFor(now - _startedAt);
                // Preserve sub-frame phase under steady polling; re-anchor after a frame hitch so recovery never bursts.
                _nextAt = (now - _nextAt) > interval ? now + interval : _nextAt + interval;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Zero-allocation 4-way directional hold-repeat state (bit 0=Up/1, bit 1=Down/2, bit 2=Left/4, bit 3=Right/8).
    /// Each axis repeats independently so tapping another axis while holding a key fires immediately without being
    /// swallowed, releasing the tapped axis never re-triggers the held axis, and same-frame release+repress restarts
    /// cleanly (matching native <c>RepeatPacer16</c>).
    /// </summary>
    public struct MenuRepeatDirections
    {
        private MenuRepeatState _up, _down, _left, _right;

        public void Reset()
        {
            _up.Reset();
            _down.Reset();
            _left.Reset();
            _right.Reset();
        }

        public int StepMask(int heldMask, int freshMask, double now) =>
            StepMask(heldMask, freshMask, now, MenuRepeat.CurrentProfile);

        public int StepMask(int heldMask, int freshMask, double now, in MenuRepeatProfile profile)
        {
            int stepped = 0;
            if (StepAxis(ref _up, (heldMask & 1) != 0, (freshMask & 1) != 0, now, in profile)) stepped |= 1;
            if (StepAxis(ref _down, (heldMask & 2) != 0, (freshMask & 2) != 0, now, in profile)) stepped |= 2;
            if (StepAxis(ref _left, (heldMask & 4) != 0, (freshMask & 4) != 0, now, in profile)) stepped |= 4;
            if (StepAxis(ref _right, (heldMask & 8) != 0, (freshMask & 8) != 0, now, in profile)) stepped |= 8;
            return stepped;
        }

        private static bool StepAxis(ref MenuRepeatState ch, bool held, bool fresh, double now, in MenuRepeatProfile profile)
        {
            if (held) return ch.Step(1, now, fresh, in profile);
            ch.Reset();
            return fresh;
        }
    }

    /// <summary>
    /// Shared hold-repeat configuration for every FFXU menu and the native input repeat pacer.
    /// </summary>
    public static class MenuRepeat
    {
        public const MenuRepeatSpeed DefaultSpeed = MenuRepeatSpeed.Fast;
        public static readonly string[] Labels = { "Normal", "Fast", "Fastest" };

        // Keep identical to RepeatProfile::for_speed in native/ffx-unity-core/src/input_timing.rs.
        public static readonly MenuRepeatProfile[] Profiles =
        {
            new MenuRepeatProfile(0.233, 0.100, 1.00, 0.050),
            new MenuRepeatProfile(0.200, 0.075, 0.90, 0.0375),
            new MenuRepeatProfile(0.170, 0.050, 0.75, 1.0 / 30.0),
        };

        private static MenuRepeatSpeed _current = DefaultSpeed;
        internal static string CliOverrideArgForTest;

        public static MenuRepeatSpeed Current => _current;
        public static MenuRepeatProfile CurrentProfile => Profiles[(int)_current];
        public static MenuRepeatProfile ProfileOf(MenuRepeatSpeed speed) => Profiles[(int)Clamp((int)speed)];
        public static MenuRepeatSpeed? CliOverride => Parse(CliOverrideArgForTest ?? GameSettings.Arg("menu-repeat"));

        public static MenuRepeatSpeed Clamp(int value) =>
            value <= (int)MenuRepeatSpeed.Normal ? MenuRepeatSpeed.Normal
            : value >= (int)MenuRepeatSpeed.Fastest ? MenuRepeatSpeed.Fastest
            : (MenuRepeatSpeed)value;

        public static MenuRepeatSpeed? Parse(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return value.Trim().ToLowerInvariant() switch
            {
                "normal" or "0" => MenuRepeatSpeed.Normal,
                "fast" or "1" => MenuRepeatSpeed.Fast,
                "fastest" or "2" => MenuRepeatSpeed.Fastest,
                _ => null,
            };
        }

        public static string LabelOf(MenuRepeatSpeed speed) => Labels[(int)Clamp((int)speed)];

        public static void Apply(MenuRepeatSpeed speed)
        {
            var clamped = Clamp((int)speed);
            _current = clamped;
            FfxGame.SetMenuRepeatSpeed((int)clamped);
        }

        public static void Apply(int speed) => Apply(Clamp(speed));

        internal static void ResetForTest()
        {
            CliOverrideArgForTest = null;
            _current = DefaultSpeed;
            FfxGame.SetMenuRepeatSpeed((int)_current);
        }
    }
}
