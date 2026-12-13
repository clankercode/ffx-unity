// FFXU (lane B95, load-hold; lane B279, load-audio): holds the game update boundary while an incoming room loads; sound keeps playing.
#nullable enable
using System;

namespace FFXU.Runtime
{
    /// <summary>
    /// Decides when to hold the game's frame boundary (<see cref="GameHost.HoldPause"/>) while FFXU imports, reads,
    /// or instantiates the incoming room's map or placed characters, so cutscenes and voice never start unseen beneath
    /// the loading screen or room cover. Sound is never paused here (lane B279): music and ambience play on as in the
    /// base game while parked updates prevent new scenes or voice lines from starting early.
    ///
    /// Pure and allocation-free per frame for EditMode tests; <see cref="StateView3D"/> applies each
    /// <see cref="Decision"/> to <see cref="GameHost"/>.
    /// </summary>
    internal sealed class RoomLoadHold
    {
        /// <summary>Maximum wall seconds one room load may hold the game before releasing and showing what there is.</summary>
        internal const double DefaultLimitSeconds = 15.0;

        /// <summary>
        /// Fallback wait once the room has advanced at least one game update if it never sets a non-zero camera,
        /// places actors, or grants PlayerControl (e.g. a 2D-only room).
        /// </summary>
        internal const double InitWaitAfterTickSeconds = 0.15;

        /// <summary>
        /// Absolute safety fallback if a room stalls on its very first update without setting camera/actors/control.
        /// Longer than observed single-tick setup hitches (~283 ms on klyt00) so we do not park on eye=(0,0,0).
        /// </summary>
        internal const double InitWaitSameTickSeconds = 0.50;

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
        private long _enterUpdate = -1;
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
            long update,
            double now)
        {
            if (!isMapLevel || targetLevel == shownLevel)
            {
                // The timed-out room is shown (or left): forget it, so a shown room costs no hold check per frame.
                _timedOutLevel = "";
                _level = targetLevel;
                _enterUpdate = -1;
                _readyWaitSince = -1;
                return Stop(now, timedOut: false);
            }

            if (_level != targetLevel)
            {
                _level = targetLevel;
                _enterUpdate = update;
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

            // Let the room's own setup tick run once after TkInitScene so its placed actors and opening camera
            // exist (fallback after InitWaitAfterTickSeconds once an update passes, or InitWaitSameTickSeconds).
            if (!roomInitialized)
            {
                if (_readyWaitSince < 0) _readyWaitSince = now;
                double limit = update != _enterUpdate ? InitWaitAfterTickSeconds : InitWaitSameTickSeconds;
                if (now - _readyWaitSince < limit) return Stop(now, timedOut: false);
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
