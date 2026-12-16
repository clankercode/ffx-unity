// FFXU (lane B478, captured-last-fiend): a clock that a long frame does not run ahead.
namespace FFXU.Modding
{
    /// <summary>
    /// Lane B478: real time with hitches taken out. Each call moves the clock on by the wall time since the last one,
    /// but a step longer than <see cref="MaxStepSec"/> counts as that: the player saw nothing of the rest of a long
    /// frame, so it is not time a fiend was off the screen for. While held (the game paused) the wall time passes and
    /// the clock does not: the rule of a float word's own clock (<c>ModHudView.AdvanceClock</c>). The first call, or
    /// one at a time before the last, starts the clock at that moment. A struct: nothing is allocated.
    /// </summary>
    internal struct HitchFreeClock
    {
        /// <summary>The longest step taken for one frame (a longer frame is a hitch).</summary>
        public const double MaxStepSec = 0.25;

        private double _wall, _at;
        private bool _started;

        /// <summary>The clock's time at wall time <paramref name="wallNow"/>.</summary>
        public double At(double wallNow)
        {
            if (!_started || !(wallNow >= _wall))
            {
                _started = true;
                _wall = _at = wallNow;
                return _at;
            }
            _at += System.Math.Min(MaxStepSec, wallNow - _wall);
            _wall = wallNow;
            return _at;
        }

        /// <summary>Wall time <paramref name="wallNow"/> passed with the clock held: it does not count when time runs on.</summary>
        public void Hold(double wallNow)
        {
            if (!_started) At(wallNow);
            else if (wallNow >= _wall) _wall = wallNow;
        }
    }
}
