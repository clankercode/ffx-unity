// FFXU (lane B27, game-frames): which game update a drawn frame shows of what steps once an update.
#nullable enable

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// What changes once a game update and can't be blended (an effect's texture frame, a texture animation's frame) is
    /// shown update by update, in order, rather than the newest update each drawn frame. At a game speed above 1×,
    /// updates come in bursts (0, 1 or 2 between two drawn frames at ×2 and 60 fps), and drawing the newest skips the
    /// one in between, so a texture animation loses frames. The cursor steps one update a drawn frame and stays at
    /// most <see cref="MaxBehind"/> update behind the newest, so where the display keeps up with the game every update
    /// is shown once; where the game outruns the display, it shows every other update or so, evenly. It jumps straight
    /// to the newest after a long gap (<see cref="LongGap"/> updates: a load, a stall), and
    /// when the newest goes back (a new room, a load). At ×1 and below (<see cref="Steps"/>) it always shows the
    /// newest, as before.
    /// </summary>
    public struct UpdateCursor
    {
        /// <summary>How far behind the newest update the cursor may stay.</summary>
        public const long MaxBehind = 1;

        /// <summary>A jump of more updates than this between two drawn frames (a load, a stall) is not stepped through.</summary>
        public const long LongGap = 8;

        /// <summary>The update shown (-1 before the first).</summary>
        public long Shown { get; private set; }

        public static UpdateCursor Start => new UpdateCursor { Shown = -1 };

        /// <summary>
        /// Whether the game runs fast enough for the cursor (and the effects' blend) to step: above 1×. At 1× and
        /// below, and paused, the newest update is shown each frame, as before lane B27, even when the host hands over
        /// two updates between drawn frames (a late update at 1× is caught up at once, not a frame later).
        /// </summary>
        public static bool Steps(double speed) => speed > 1.001;

        /// <summary>
        /// The update to show this drawn frame, given the newest the game has handed over and the speed it runs at
        /// (<see cref="Steps"/>: the newest at 1×). Call once a drawn frame.
        /// </summary>
        public long Next(long newest, double speed)
        {
            if (Steps(speed)) return Next(newest);
            if (newest >= 0) Shown = newest;
            return Shown;
        }

        /// <summary>
        /// The update to show this drawn frame, given the newest the game has handed over. Call once a drawn frame.
        /// </summary>
        public long Next(long newest)
        {
            if (newest < 0) return Shown;
            if (Shown < 0 || newest < Shown || newest - Shown > LongGap) Shown = newest;
            else if (Shown < newest) Shown = System.Math.Max(Shown + 1, newest - MaxBehind);
            return Shown;
        }

        /// <summary>The update actually shown was another (the one asked for was no longer kept): go on from there.</summary>
        public void Showed(long update) => Shown = update;

        /// <summary>Starts again (a map change): the next frame shows the newest.</summary>
        public void Reset() => Shown = -1;
    }

    /// <summary>
    /// Lane B27: the speed the game runs at (<c>FfxGame.RunningSpeed</c>, an export call), read a few times a second
    /// and shared by the views that step or blend above 1× (<see cref="UpdateCursor.Steps"/>).
    /// </summary>
    internal static class RunningSpeedNow
    {
        private static double _speed = 1, _at = double.NegativeInfinity;
        private static Interop.FfxGame? _game;

        internal static double Of(Interop.FfxGame? game)
        {
            if (game == null) return 1;
            double now = UnityEngine.Time.realtimeSinceStartupAsDouble;
            if (ReferenceEquals(game, _game) && now - _at < .25) return _speed;
            _game = game; _at = now;
            try { _speed = game.RunningSpeed; } catch (System.Exception) { _speed = 1; }
            return _speed;
        }
    }
}
