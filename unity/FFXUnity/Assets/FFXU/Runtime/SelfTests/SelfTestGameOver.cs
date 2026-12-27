#nullable enable
namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B544: the one outcome of a battle no self-test can wait out. A self-test that asked the game for a battle
    /// asks <see cref="Line"/> while it waits: the result is the FAIL line to end the run with while the battle's
    /// game over runs, and null while the battle can still go on. The game says so itself: its load code is 11
    /// (<see cref="LoadCode"/>) while a battle's game over runs (<c>CameraModes</c> lets its battle free camera go
    /// on the same code; <c>LoadRoute</c> refuses a load with "Not during game over"). Once that is over the battle
    /// flag drops and the game is back at a field (or the title, though a flee also lands there). The title alone
    /// cannot say "game over": a flee returns to the pre-battle field, and from a field a load's title return -- or
    /// a battle requested from a scripting state on the title map itself -- lands on the same map without a loss.
    /// So the title-map half needs the game's own memory of this battle (<see cref="Watch"/>): <see cref="Lost"/>
    /// is true only when code 11 was seen in <em>this</em> battle, and <see cref="Line"/> stays the stateless core
    /// it was, gated in the not-in-battle case on that memory. Ask only after <c>FfxGame.RequestBattle</c> said
    /// yes, and reset the watch per request (<see cref="Watch.Reset"/>).
    /// </summary>
    internal static class SelfTestGameOver
    {
        /// <summary>The title's map: the game is back there once a lost battle's game over is over.</summary>
        public const int TitleMap = 0x17;

        /// <summary><see cref="FFXU.Interop.FfxGame.LoadAvailability"/> while a battle's game over runs.</summary>
        public const int LoadCode = 11;

        /// <summary>
        /// The FAIL detail for the battle <paramref name="battle"/> (as it was given to <c>--battle</c>) on the
        /// developer save <paramref name="save"/> ("" when none was named), or null while the battle can still go
        /// on. <paramref name="inBattle"/> is the snapshot's battle flag, <paramref name="loadCode"/> the game's
        /// load code and <paramref name="map"/> the snapshot's map, all as read this frame.
        /// </summary>
        public static string? Line(bool inBattle, int loadCode, int map, string battle, string save)
        {
            if (inBattle ? loadCode != LoadCode : map != TitleMap) return null;
            string on = save.Length == 0 ? "" : " (devsave " + save + ")";
            return "game over in battle " + battle + on + ": the party lost it, so nothing more can be checked";
        }

        /// <summary>
        /// One battle's memory (lane B544 review): whether its game over has been seen. Feed it every frame from
        /// the battle request on (<see cref="Note"/>), reset it per request (<see cref="Reset"/>), and the title-map
        /// half of <see cref="Line"/> then fires only for a battle that really was lost: a flee (no code 11 ever),
        /// a won battle's results and return (no code 11), and a story-forced loss the script handles (no code 11
        /// in the snapshot either) each stay null. While code 11 runs, <see cref="Lost"/> is already true, so the
        /// FAIL lands at once, not at the title.
        /// </summary>
        internal struct Watch
        {
            private bool _seen;
            /// <summary>Forgets this battle (a new request): the next battle's loss is its own to remember.</summary>
            public void Reset() => _seen = false;
            /// <summary>Notes this frame: in a battle at load code 11, the game over is running.</summary>
            public void Note(bool inBattle, int loadCode)
            {
                if (inBattle && loadCode == LoadCode) _seen = true;
            }
            /// <summary>Whether this battle's game over has been seen (code 11, in battle).</summary>
            public bool Lost => _seen;
            /// <summary>The FAIL line for a battle this watch saw lost, or null: code 11 in battle, or (the game
            /// over over, battle flag dropped) after <see cref="Lost"/> at the title map. The stateless
            /// <see cref="Line"/> with the memory gate on its title half.</summary>
            public string? Line(bool inBattle, int loadCode, int map, string battle, string save) =>
                inBattle ? SelfTestGameOver.Line(true, loadCode, map, battle, save)
                    : _seen ? SelfTestGameOver.Line(false, loadCode, map, battle, save) : null;
        }
    }
}
