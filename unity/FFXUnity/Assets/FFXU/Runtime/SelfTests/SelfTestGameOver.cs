#nullable enable
namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B544: the one outcome of a battle no self-test can wait out. A self-test that asked the game for a battle
    /// asks <see cref="Line"/> while it waits: the result is the FAIL line to end the run with while the battle's
    /// game over runs, and null while the battle can still go on. The game says so itself: its load code is 11
    /// (<see cref="LoadCode"/>) while a battle's game over runs (<c>CameraModes</c> lets its battle free camera go
    /// on the same code), and once that is over the game is back at the title map (<see cref="TitleMap"/>). The title
    /// is where a run starts, so ask only after <c>FfxGame.RequestBattle</c> said yes.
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
    }
}
