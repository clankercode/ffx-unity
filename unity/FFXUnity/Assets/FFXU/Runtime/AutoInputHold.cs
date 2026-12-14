// FFXU (lane B332, auto-input-unfocused): one view's hold on the host's auto-input.
#nullable enable
namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B332: a run of FFXU's own input (a Sphere Grid sweep, a cloister skip, the load's way out of the game's
    /// menus) holds the host's auto-input (<see cref="GameHost.HoldAutoInput"/>) while it runs: the native game is
    /// then told its window is active and the run's taps go on in an unfocused window, while the player's own keys,
    /// mouse and pads still wait for the focus (<see cref="GameInput.Gates"/>). The owner asks each tick whether the
    /// run still goes (<see cref="Sync"/>): the hold is taken the tick the run starts and given back the tick it ends,
    /// is cancelled, is blocked or its view closes, so no way out needs to remember it; <see cref="Release"/> gives it
    /// back at once (a view's end). When the host fails nothing ticks again, so the host drops every hold itself
    /// (<see cref="GameHost.DropAutoInput"/>); the next <see cref="Sync"/> that still wants the hold takes it again.
    /// Allocates nothing per tick (the host writes one log line when the first owner takes the hold and the last lets go).
    /// </summary>
    internal sealed class AutoInputHold
    {
        private readonly PauseHolds.Owner _owner;
        private GameHost? _host;
        /// <summary>True while this hold is taken (kept in step with the host by <see cref="Sync"/>).</summary>
        internal bool Held { get; private set; }
        /// <param name="name">Who holds, for the host's log lines and F12's input line (e.g. "the Sphere Grid").</param>
        internal AutoInputHold(string name) { _owner = new PauseHolds.Owner(name); }
        internal string Name => _owner.Name;

        /// <summary>
        /// Keeps the hold in step with <paramref name="want"/>: wanted, it is taken from <paramref name="host"/> (again
        /// if the host changed or dropped it); not wanted, it is let go. A tick that changes nothing costs a compare.
        /// </summary>
        internal void Sync(GameHost? host, bool want)
        {
            if (want)
            {
                if (Held && ReferenceEquals(_host, host) && (host == null || host.AutoInputHeldBy(_owner))) return;
                Release();
                Held = true;
                _host = host;
                host?.HoldAutoInput(_owner, true);
            }
            else Release();
        }

        /// <summary>Lets the hold go, whatever the owner last asked (a view's end).</summary>
        internal void Release()
        {
            var host = _host;
            _host = null;
            if (!Held) return;
            Held = false;
            host?.HoldAutoInput(_owner, false);
        }
    }
}
