// FFXU (lane B163, small-fixes): game speed ×1 while one of the game's timed mini-games runs.
using System;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The owner, 2026-12-08: "game speed should be 1x when doing the jecht shot (and other minigames)". The native side
    /// says when a mini-game runs, from the game's own markers (<c>ffxu_minigame_state</c>: a raw-pad loop, an Overdrive
    /// window, the PC speed booster's own maps and magic). While one runs a speed above ×1 drops to ×1; when it has been
    /// over for <see cref="ReleaseSeconds"/> the player's speed comes back, unless they chose another speed meanwhile. Only
    /// the game's running speed changes: the saved setting (<see cref="UserSettings.Speed"/>) is never written.
    /// </summary>
    internal sealed class MinigameSpeed
    {
        /// <summary>How long a mini-game must be over before the speed comes back: the Jecht Shot's worker leaves its
        /// polling loop for a moment between attempts, and a speed that flickers back and forth would help no one.</summary>
        internal const double ReleaseSeconds = 2.0;

        internal enum Action { None, Drop, Restore }

        private bool _held, _changed;
        private double _saved = 1, _quietSince = -1;

        /// <summary>A mini-game is being held at its speed.</summary>
        internal bool Held => _held;
        /// <summary>The speed to give back (the player's, when the hold began).</summary>
        internal double Saved => _saved;
        /// <summary>The reason the hold began (<c>ffxu_minigame_state</c>'s low byte).</summary>
        internal int Reason { get; private set; }

        /// <summary>
        /// One frame: <paramref name="reason"/> is the newest update's (0: none), <paramref name="speed"/> the game's speed
        /// now. Returns what to do and the speed to set in <paramref name="target"/>.
        /// </summary>
        internal Action Tick(int reason, double speed, double now, out double target)
        {
            target = speed;
            if (reason != 0)
            {
                _quietSince = -1;
                if (_held) return Action.None;
                _held = true;
                Reason = reason;
                _saved = speed;
                _changed = speed > 1 + 1e-6;
                if (!_changed) return Action.None;
                target = 1;
                return Action.Drop;
            }
            if (!_held) return Action.None;
            if (_quietSince < 0) { _quietSince = now; return Action.None; }
            if (now - _quietSince < ReleaseSeconds) return Action.None;
            bool restore = _changed && Math.Abs(speed - 1) <= 1e-6;
            Reset();
            if (!restore) return Action.None;
            target = _saved;
            return Action.Restore;
        }

        /// <summary>Forgets the hold without giving anything back (the game stopped).</summary>
        internal void Reset()
        {
            _held = false;
            _changed = false;
            _quietSince = -1;
            Reason = 0;
        }

        internal static string ReasonName(int reason) => reason switch
        {
            1 => "a raw-pad loop",
            2 => "an Overdrive window",
            3 => "a booster map",
            4 => "booster magic",
            5 => "a game clock",
            6 => "a blitzball match", // off since lane B190: blitzball runs at the player's speed
            7 => "a challenge loop",
            8 => "a patrol",
            9 => "the conveyor",
            _ => "none",
        };
    }
}
