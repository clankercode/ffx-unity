// FFXU (lane B418, pause-menu-polish): the pause card and its glass fade with the game's own pause transition.
using System;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The owner, 2026-12-15: "the game's pause (when start is pressed) takes a few moments ... to transition in/out. in
    /// that time, we should fade in the glass bg (with subtle blur) + fade in the 'Cutscene Paused / Resume' window ...
    /// We should match whatever timing the game uses."
    /// <para>The game's Start pause steps its fade by 4 an update from 0x80 to 0x40 (<see cref="Updates"/> = 16 updates
    /// in, 16 out; ffx-rust <c>pause_enter</c> / <c>pause_update</c>), so 0.533 s at ×1, 0.267 s at ×2, 0.133 s at ×4.
    /// The native side publishes how far in it is (<c>ffxu_pause_fade</c>, 0..<see cref="FullDepth"/>), and the card's
    /// alpha follows it. Between the game's updates the alpha moves on at the game's own rate (never faster than
    /// <see cref="CatchUp"/> × it), so 30 steps a second look like one smooth fade at any frame rate, without lagging
    /// behind the game by more than a step. A library without the call (-1) times the 16 updates itself.</para>
    /// </summary>
    internal sealed class PauseCardFade
    {
        /// <summary>The game's pause transition, each way, in updates (0x80 → 0x40 by 4).</summary>
        internal const int Updates = 16;
        /// <summary>The game's depth when fully paused (0x80 − 0x40).</summary>
        internal const int FullDepth = 64;
        /// <summary>The game's update rate at ×1.</summary>
        internal const double UpdatesPerSecond = 30;
        /// <summary>How much faster than the game's own rate the alpha may move to catch the newest step.</summary>
        internal const double CatchUp = 2;

        /// <summary>The transition's length at <paramref name="speed"/>, in seconds (0.533 s at ×1).</summary>
        internal static double Seconds(double speed) => Updates / (UpdatesPerSecond * Math.Max(speed, 0.05));

        /// <summary>The card's alpha now (0 gone, 1 fully shown).</summary>
        internal float Alpha { get; private set; }
        /// <summary>The game is fully paused (its own Start press is read only then): the card takes Confirm.</summary>
        internal bool Settled { get; private set; }

        /// <summary>
        /// One frame. <paramref name="depth"/>: the game's (0..64), or -1 when unknown; <paramref name="paused"/>: the
        /// world says paused (the fallback's only cue); <paramref name="dt"/>: seconds since the last frame.
        /// </summary>
        internal float Tick(int depth, bool paused, double speed, double dt)
        {
            double rate = 1 / Seconds(speed); // alpha per second at the game's own pace
            float target;
            if (depth >= 0)
            {
                target = Math.Clamp(depth, 0, FullDepth) / (float)FullDepth;
                Settled = depth >= FullDepth;
                rate *= CatchUp;
            }
            else
            {
                target = paused ? 1 : 0;
                Settled = paused && Alpha >= 1;
            }
            float step = (float)(rate * Math.Max(dt, 0));
            Alpha = Alpha < target ? Math.Min(target, Alpha + step) : Math.Max(target, Alpha - step);
            if (depth < 0 && paused && Alpha >= 1) Settled = true;
            return Alpha;
        }

        internal void Reset()
        {
            Alpha = 0;
            Settled = false;
        }
    }
}
