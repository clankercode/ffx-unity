// FFXU (lane B497, free-cam-keys): the free camera's own hold on the game, behind a seam the tests drive.
#nullable enable

namespace FFXU.Runtime.Cameras
{
    /// <summary>What <see cref="FreeCamPause"/> asks of the game: hold it for an owner or let it go
    /// (<see cref="GameHost.HoldPause(object, bool, out bool)"/> in the game; a recording fake in the tests).</summary>
    internal interface IFreeCamPauseHost
    {
        /// <summary>True when this owner's hold changed (not: the game is held); <paramref name="refused"/>: the game
        /// refused to change its native pause (it is not running).</summary>
        bool HoldPause(object owner, bool on, out bool refused);

        /// <summary>Lane B520 item 5: the player's input is the camera's (GameInput.HoldAll in the game; a field in
        /// a test) — the wiring StepBattleFree and Leave drive together with the hold.</summary>
        bool HoldAll { get; set; }

        /// <summary>Lane B520 item 5: what the player still holds stays until let go (GameInput.BlockHeldInput in
        /// the game; a counter in a test).</summary>
        void BlockHeldInput();
    }

    /// <summary>
    /// The free camera's pause (the owner, 2026-12-17). F turning Free on in the field holds the game, as P does; in a
    /// battle it doesn't. P holds and lets go while Free is drawn, in both. Turning Free off lets go of this hold only:
    /// if P let the game run, F off asks nothing of the game. Other holds (the Esc menu, a minimized window) are their
    /// owners' and never touched here.
    /// </summary>
    internal sealed class FreeCamPause
    {
        // named, so F12's "still held by ..." and the input-state line of a bug report say who holds the game
        private readonly PauseHolds.Owner _owner = new("the free camera");

        /// <summary>Free holds the game now (F's hold in the field, or P's).</summary>
        internal bool Holding { get; private set; }

        /// <summary>How many times this asked the game to hold or let go (the live self-tests log it).</summary>
        internal int Asks { get; private set; }

        /// <summary>The game refused the last ask (it is not running): nothing is held (the pause key's log line says
        /// so).</summary>
        internal bool Refused { get; private set; }

        /// <summary>Free turned on: in the field the game is held, in a battle nothing is asked.</summary>
        internal void Enter(IFreeCamPauseHost? host, bool battleFree)
        {
            if (!CameraModes.EnterHolds(battleFree) || host == null) return;
            Hold(host, true);
        }

        /// <summary>P: hold the game, or let it run; returns the new state.</summary>
        internal bool Toggle(IFreeCamPauseHost host)
        {
            Hold(host, !Holding);
            return Holding;
        }

        /// <summary>Free turned off: lets go of this hold if it is still in force, else asks nothing.</summary>
        internal void Leave(IFreeCamPauseHost? host)
        {
            if (Holding && host != null) Hold(host, false);
            Holding = false;
        }

        /// <summary>
        /// One ask, the same from Enter, from the pause key and from leaving (lane B497's review): the hold is claimed
        /// only when the game took it. <see cref="IFreeCamPauseHost.HoldPause"/> says in <c>refused</c> when the game
        /// would not change its native pause (it is not running) and still counts the owner, so as every other holder
        /// does the hold is taken back at once: Free never has the game "held" while it runs, and never shows the
        /// paused toast of a running game.
        /// </summary>
        private void Hold(IFreeCamPauseHost host, bool on)
        {
            Asks++;
            host.HoldPause(_owner, on, out bool refused);
            Refused = refused;
            Holding = on && !refused;
            if (on && refused) host.HoldPause(_owner, false, out _);
        }
    }
}
