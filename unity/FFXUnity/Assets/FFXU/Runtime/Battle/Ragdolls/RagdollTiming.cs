#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Physics on the game's clock (lane R5): fixed steps of 1/60 s for the game time that passed (the snapshot's own
    /// clock, which stops while the game is paused and runs 1.5 times as fast at ×1.5), the remainder kept for the next.
    /// Not the update number: on the real clock an update carries one tick or several.
    /// </summary>
    internal sealed class RagdollClock
    {
        public const float Step = 1f / 60;
        /// <summary>
        /// The most steps one call gives for the game time since the last, 0.8 s: an update at ×8 (0.8 s of game time at 10
        /// updates a second) keeps pace, and one at ×12 or ×16 too (lane B318) while frames take under 0.8 s (20 a second at
        /// ×16); past that (a long hitch) the rest of the time is dropped. Steps
        /// put off are made up on top (<see cref="MostMadeUp"/>): one call gives at most MostSteps + MostMadeUp, 54.
        /// </summary>
        public const int MostSteps = 48;
        /// <summary>The most steps put off (<see cref="PutOff"/>) one call makes up, on top of its own.</summary>
        public const int MostMadeUp = 6;

        private double _last = double.NaN, _owed;
        private int _putOff;
        /// <summary>Steps asked for so far.</summary>
        public long Steps { get; private set; }

        /// <summary>The steps to run now that the game's clock reads <paramref name="gameTime"/> seconds (0 while it stands still).</summary>
        public int Advance(double gameTime)
        {
            // a clock that went back (a new battle, a reload) starts afresh: nothing owed, nothing put off
            if (double.IsNaN(_last) || gameTime < _last) { _last = gameTime; _owed = 0; _putOff = 0; return 0; }
            _owed += gameTime - _last;
            _last = gameTime;
            int steps = (int)Math.Floor(_owed / Step + 1e-6);
            _owed -= steps * (double)Step;
            if (steps > MostSteps) { steps = MostSteps; _owed = 0; }
            // steps put off before are made up a few at a time (game time is never dropped for them)
            if (_putOff > 0 && steps > 0)
            {
                int back = Math.Min(_putOff, MostMadeUp);
                steps += back; _putOff -= back;
            }
            Steps += steps;
            return steps;
        }

        /// <summary>
        /// The caller runs <paramref name="steps"/> fewer than <see cref="Advance"/> gave (the first steps after a fall,
        /// which cost more): they are made up over the next calls, at most <see cref="MostMadeUp"/> a call.
        /// </summary>
        public void PutOff(int steps)
        {
            if (steps <= 0) return;
            _putOff += steps;
            Steps -= steps;
        }

        /// <summary>Forgets where the game was (a new battle: its first reading runs no step).</summary>
        public void Reset() { _last = double.NaN; _owed = 0; _putOff = 0; }
    }

    /// <summary>
    /// A revived fighter's way back (lane R5): it gets up where the body lies, runs to where the game has it and is
    /// handed back to the game's pose. Times are the game's, in seconds. The body's place is a share of the way
    /// from where it lay (1) to the game's place (0), and the pose a mix of the game's with the pose it lay in and
    /// then the run cycle; both reach the game's exactly when <see cref="Total"/> is up, so the hand-back cannot pop.
    /// </summary>
    internal struct RagdollReturn
    {
        /// <summary>The time to get up, the most the run may take, and what is left once the game needs the fighter.</summary>
        public const float RiseTime = .45f, LongestRun = 1.1f, ShortestRun = .3f, HurryTime = .25f;
        /// <summary>The run's pace, in the game's units a second (a fighter is about 18 tall).</summary>
        public const float Pace = 75f;

        public float Rise, Run;
        // Once the game needs the fighter (Hurry), planned time runs faster than the game's: from _planned at _since.
        private float _since, _planned, _rate;
        public float Total => Rise + Run;

        /// <summary>The way back over <paramref name="distance"/>: about as long as the game's own revive takes, never longer than the budget.</summary>
        public static RagdollReturn Over(float distance) => new()
        {
            Rise = RiseTime,
            Run = Mathf.Clamp(distance / Pace, ShortestRun, LongestRun),
            _rate = 1,
        };

        /// <summary>How far along the plan it is at game time <paramref name="t"/> since the revive.</summary>
        public float Planned(float t) => _planned + (t - _since) * _rate;

        /// <summary>The game needs the fighter at <paramref name="t"/>: what is left takes at most <see cref="HurryTime"/>.</summary>
        public void Hurry(float t)
        {
            float now = Planned(t), left = Total - now;
            if (left <= HurryTime || left / HurryTime <= _rate) return;
            _planned = now; _since = t; _rate = left / HurryTime;
        }

        public bool Done(float t) => Planned(t) >= Total;

        /// <summary>How much of the pose it lay in is left, 1..0 over the rise.</summary>
        public float LimpWeight(float t) => 1 - Smooth(Planned(t) / Rise);

        /// <summary>How far from the game's place it still is, as a share of the way: 1 through the rise, 0 at the end.</summary>
        public float Offset(float t) => 1 - Smooth((Planned(t) - Rise) / Run);

        /// <summary>The time the run cycle takes to fade in and out (or the whole run's half, for a short run), in planned seconds.</summary>
        public const float RunFade = .35f;

        /// <summary>
        /// How much of the run cycle shows: in over its first <see cref="RunFade"/>, out over its last, so the pose is
        /// the game's well before the hand-back (also when hurried: planned time then runs faster, and the fade with it).
        /// </summary>
        public float RunWeight(float t)
        {
            float x = Planned(t) - Rise;
            if (x <= 0 || x >= Run) return 0;
            // the fade is in planned time: hurrying runs it faster, never cuts it (every weight stays continuous)
            float fade = Mathf.Min(RunFade, Run * .5f);
            return Mathf.Min(Smooth(x / fade), Smooth((Run - x) / fade));
        }

        public static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3 - 2 * x);
        }
    }
}
