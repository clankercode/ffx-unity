// FFXU (lane B246, hair-cold-prep): what one frame may spend on preparing hair.
#nullable enable
using System;
using System.Diagnostics;
using UnityEngine;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// Lane B246: hair preparation runs in small steps on the main thread, and every step asks first whether the
    /// frame has spent its share. A step that has begun is finished, so a frame spends at most its share plus one
    /// step. A preparation an instance is waiting for has the foreground share (<see cref="ForegroundMs"/>); one
    /// nobody waits for (a prewarm) has a smaller share (<see cref="BackgroundMs"/>) and gives way to the foreground,
    /// so that it is lost in the noise of play. Swapping a prepared variant onto an actor is a step of the same frame
    /// share (<see cref="ApplyMs"/>): the first swap of a frame always goes, another only while the frame is under it.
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
        /// <summary>A frame's share, in milliseconds, of swapping prepared variants onto actors (the first always goes).</summary>
        internal static double ApplyMs = 1.0;

        private static int _frame = int.MinValue;
        private static int _editorFrame;
        private static double _foreground, _background, _apply;

        /// <summary>Tests: every step runs, whatever the frame has spent.</summary>
        internal static bool Unlimited;

        /// <summary>What the frame has spent so far (tests).</summary>
        internal static double SpentMs => _foreground + _background + _apply;

        /// <summary>Starts a new frame's count when the frame has changed.</summary>
        private static void Roll()
        {
            int frame = Application.isPlaying ? Time.frameCount : ++_editorFrame;
            if (frame == _frame) return;
            _frame = frame;
            _foreground = 0;
            _background = 0;
            _apply = 0;
        }

        /// <summary>True when a step may begin now: the frame has not spent its share.</summary>
        internal static bool Step(bool background)
        {
            if (Unlimited) return true;
            Roll();
            double spent = _foreground + _background + _apply;
            return background
                ? _background < BackgroundMs && spent < ForegroundMs
                : spent < ForegroundMs;
        }

        /// <summary>True when a prepared variant may go onto another actor this frame.</summary>
        internal static bool ApplyStep()
        {
            if (Unlimited) return true;
            Roll();
            return _foreground + _background + _apply < ApplyMs;
        }

        /// <summary>Counts what a step took since <paramref name="from"/> (<see cref="HairPrepCost.Mark"/>) against the frame's share, and returns it in milliseconds.</summary>
        internal static double Spend(long from, bool background)
        {
            double ms = HairPrepCost.MsSince(from);
            if (background) _background += ms;
            else _foreground += ms;
            return ms;
        }

        /// <summary>Counts what a swap took since <paramref name="from"/> against the frame's share.</summary>
        internal static double SpendApply(long from)
        {
            double ms = HairPrepCost.MsSince(from);
            _apply += ms;
            return ms;
        }

        /// <summary>Tests: a new frame.</summary>
        internal static void NewFrame() => _frame = int.MinValue;
    }
}
