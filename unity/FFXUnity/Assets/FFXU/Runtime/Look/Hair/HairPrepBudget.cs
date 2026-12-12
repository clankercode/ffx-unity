// FFXU (lane B246, hair-cold-prep): what one frame may spend on preparing hair.
#nullable enable
using System;
using System.Diagnostics;
using UnityEngine;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// Lane B246: hair preparation runs in small steps on the main thread, and every step asks first whether the
    /// frame has spent its share (<see cref="Step"/>). A step that has begun is finished, so a frame spends at most
    /// its share plus one step. A preparation an instance is waiting for has the foreground share
    /// (<see cref="ForegroundMs"/>); one nobody waits for (a prewarm) has a smaller share (<see cref="BackgroundMs"/>)
    /// and gives way to the foreground, so that it is lost in the noise of play.
    /// <para>
    /// While playing, the share is per frame (<see cref="Time.frameCount"/>); two polls in a frame share it. In the
    /// editor and in tests every poll is a frame of its own, so a job asked there runs its steps one after another.
    /// </para>
    /// </summary>
    internal static class HairPrepBudget
    {
        /// <summary>A frame's share, in milliseconds, of preparation an instance is waiting for.</summary>
        internal static double ForegroundMs = 1.0;
        /// <summary>A frame's share, in milliseconds, of preparation nobody is waiting for.</summary>
        internal static double BackgroundMs = 0.25;

        private static int _frame = int.MinValue;
        private static int _editorFrame;
        private static double _foreground, _background;

        /// <summary>Tests: every step runs, whatever the frame has spent.</summary>
        internal static bool Unlimited;

        /// <summary>What the frame has spent so far (tests).</summary>
        internal static double SpentMs => _foreground + _background;

        /// <summary>True when a step may begin now: the frame has not spent its share.</summary>
        internal static bool Step(bool background)
        {
            if (Unlimited) return true;
            int frame = Application.isPlaying ? Time.frameCount : ++_editorFrame;
            if (frame != _frame)
            {
                _frame = frame;
                _foreground = 0;
                _background = 0;
            }
            return background
                ? _background < BackgroundMs && _foreground + _background < ForegroundMs
                : _foreground + _background < ForegroundMs;
        }

        /// <summary>Counts what a step took since <paramref name="from"/> (<see cref="HairPrepCost.Mark"/>) against the frame's share, and returns it in milliseconds.</summary>
        internal static double Spend(long from, bool background)
        {
            double ms = (Stopwatch.GetTimestamp() - from) * 1000d / Stopwatch.Frequency;
            if (background) _background += ms;
            else _foreground += ms;
            return ms;
        }

        /// <summary>Tests: a new frame.</summary>
        internal static void NewFrame() => _frame = int.MinValue;
    }
}
