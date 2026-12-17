// FFXU (lane B497, free-cam-keys): the free camera's own hold on the game, behind a seam the tests drive.
#nullable enable

namespace FFXU.Runtime.Cameras
{
    /// <summary>What <see cref="FreeCamPause"/> asks of the game: hold it for an owner or let it go
    /// (<see cref="GameHost.HoldPause(object, bool)"/> in the game; a recording fake in the tests).</summary>
    internal interface IFreeCamPauseHost
    {
        /// <summary>True when this owner's hold changed; <paramref name="refused"/>: the game refused to change its
        /// native pause (it is not running), as <see cref="GameHost.HoldPause(object, bool, out bool)"/> says.</summary>
        bool HoldPause(object owner, bool on, out bool refused);
    }

    /// <summary>
    /// The free camera's pause (the owner, 2026-12-17). F turning Free on in the field holds the game, as P does; in a
    /// battle it doesn't. P holds and lets go while Free is drawn, in both. Turning Free off lets go of this hold only:
    /// if P let the game run, F off asks nothing of the game. Other holds (the Esc menu, a minimized window) are their
    /// owners' and never touched here.
    /// </summary>
    internal sealed class FreeCamPause
    {
        private readonly object _owner = new object();

        /// <summary>Free holds the game now (F's hold in the field, or P's).</summary>
        internal bool Holding { get; private set; }

        /// <summary>How many times this asked the game to hold or let go (the live self-tests log it).</summary>
        internal int Asks { get; private set; }

        /// <summary>Free turned on: in the field the game is held, in a battle nothing is asked.</summary>
        internal void Enter(IFreeCamPauseHost? host, bool battleFree)
        {
            if (!CameraModes.EnterHolds(battleFree) || host == null) return;
            Asks++;
            Holding = host.HoldPause(_owner, true, out _) || Holding;
        }

        /// <summary>P: hold the game, or let it run; returns the new state.</summary>
        internal bool Toggle(IFreeCamPauseHost host)
        {
            bool hold = !Holding;
            Asks++;
            host.HoldPause(_owner, hold, out _);
            Holding = hold;
            return hold;
        }

        /// <summary>Free turned off: lets go of this hold if it is still in force, else asks nothing.</summary>
        internal void Leave(IFreeCamPauseHost? host)
        {
            if (Holding && host != null) { Asks++; host.HoldPause(_owner, false, out _); }
            Holding = false;
        }
    }
}
