// FFXU (lane B95, load-hold): holds the game update boundary and audio while an incoming room loads.
#nullable enable
using System;

namespace FFXU.Runtime
{
    /// <summary>
    /// Decides when to hold the game's frame boundary (<see cref="GameHost.HoldPause"/>) and sound
    /// (<see cref="AudioPause"/>) while FFXU imports, reads, or instantiates the incoming room's map or placed
    /// characters, so cutscenes and voice never play unseen beneath the loading screen or room cover.
    ///
    /// Pure and allocation-free per frame for EditMode tests; <see cref="StateView3D"/> applies each
    /// <see cref="Decision"/> to <see cref="GameHost"/> and <see cref="AudioPause"/>.
    /// </summary>
    internal sealed class RoomLoadHold
    {
        /// <summary>Maximum wall seconds one room load may hold the game before releasing and showing what there is.</summary>
        internal const double DefaultLimitSeconds = 15.0;

        /// <summary>Fallback wait for the room's setup tick if a room never sets EventFrame, PlayerControl, or actors.</summary>
        internal const double InitWaitSeconds = 0.15;

        internal enum Decision
        {
            None,
            Hold,
            Release,
            TimedOutRelease,
        }

        internal readonly double LimitSeconds;
        private string _level = "";
        private string _timedOutLevel = "";
        private double _heldSince = -1;
        private double _readyWaitSince = -1;

        internal bool Holding { get; private set; }
        internal bool HasTimedOut => _timedOutLevel.Length > 0;
        internal double LastHoldMs { get; private set; }
        internal string HeldLevel => Holding ? _level : "";

        internal RoomLoadHold(double limitSeconds = DefaultLimitSeconds) =>
            LimitSeconds = limitSeconds > 0 ? limitSeconds : DefaultLimitSeconds;

        internal bool TimedOutFor(string level) => level.Length > 0 && level == _timedOutLevel;

        /// <summary>
        /// Evaluates the hold state for the current frame after <c>UpdateMap</c> (and first-frame reveal if shown).
        /// A room that finishes loading and reveals on the first frame it arrives has
        /// <paramref name="shownLevel"/> == <paramref name="targetLevel"/> and is never held.
        /// </summary>
        internal Decision Step(
            string targetLevel,
            string shownLevel,
            bool isMapLevel,
            bool gameLoading,
            bool roomInitialized,
            bool waitingForAssets,
            bool suppressed,
            double now)
        {
            if (!isMapLevel || targetLevel == shownLevel)
            {
                if (_timedOutLevel.Length > 0 && targetLevel != _timedOutLevel) _timedOutLevel = "";
                _level = targetLevel;
                _readyWaitSince = -1;
                return Stop(now, timedOut: false);
            }

            if (_level != targetLevel)
            {
                _level = targetLevel;
                _readyWaitSince = -1;
                if (_timedOutLevel != targetLevel) _timedOutLevel = "";
                if (Holding)
                {
                    if (suppressed || gameLoading || !waitingForAssets || !roomInitialized)
                        return Stop(now, timedOut: false);
                    _heldSince = now;
                }
            }

            if (suppressed || gameLoading || !waitingForAssets || _timedOutLevel == targetLevel)
            {
                _readyWaitSince = -1;
                return Stop(now, timedOut: false);
            }

            // Let the room's own setup tick run once after TkInitScene so its actors and opening camera exist
            // (fallback after InitWaitSeconds for rooms that never advance EventFrame or place actors).
            if (!roomInitialized)
            {
                if (_readyWaitSince < 0) _readyWaitSince = now;
                if (now - _readyWaitSince < InitWaitSeconds) return Stop(now, timedOut: false);
            }

            if (!Holding)
            {
                Holding = true;
                _heldSince = now;
                return Decision.Hold;
            }

            if (now - _heldSince >= LimitSeconds)
            {
                _timedOutLevel = targetLevel;
                return Stop(now, timedOut: true);
            }

            return Decision.None;
        }

        internal Decision ForceRelease(double now) => Stop(now, timedOut: false);

        private Decision Stop(double now, bool timedOut)
        {
            if (!Holding) return Decision.None;
            Holding = false;
            LastHoldMs = _heldSince >= 0 ? Math.Max(0, (now - _heldSince) * 1000.0) : 0;
            _heldSince = -1;
            return timedOut ? Decision.TimedOutRelease : Decision.Release;
        }
    }
}
