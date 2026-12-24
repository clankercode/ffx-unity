// FFXU (lane menu-instant-select): what a pick on our airship screens cost the game's own list, for the live self-tests
// (AirshipUiBoardSelfTest, AirshipMapSelfTest.RunLockStep): the row its question is about, the direction keys the game
// was given and the cursor sounds it started. A pick is one selection, so no key and no sound for the rows between.
#nullable enable
using FFXU.Interop;

namespace FFXU.Runtime.AirshipMap
{
    /// <summary>The counters when the pick was made.</summary>
    internal readonly struct AirshipCursorSteps
    {
        private const int Up = 0xc8, Down = 0xd0;
        /// <summary>The question sounds the cursor once when it opens, after the player's own Confirm too.</summary>
        internal const int QuestionSounds = 1;

        private readonly int _presses;
        private readonly long _sounds;

        private AirshipCursorSteps(int presses, long sounds) { _presses = presses; _sounds = sounds; }

        private static int Presses => GameInput.PressesSent[Up] + GameInput.PressesSent[Down];

        internal static AirshipCursorSteps Now(FfxGame? game) => new AirshipCursorSteps(Presses, game?.CursorSoundStats().Played ?? -1);

        /// <summary>With the game's question up: what is wrong with a pick of <paramref name="row"/>, "" when nothing is.</summary>
        internal string Wrong(FfxGame? game, int row, out string counted)
        {
            int keys = Presses - _presses;
            long sounds = (game?.CursorSoundStats().Played ?? -1) - _sounds;
            counted = $"{keys} direction keys, {sounds} cursor sounds";
            if (game == null || !game.ReadGameMenu(out var menu) || menu.Kind != GameMenuKind.AirshipConfirm)
                return "the game's question is not read";
            return Judge(menu.Picked, row, keys, sounds);
        }

        internal static string Judge(int picked, int row, int keys, long sounds)
        {
            if (picked != row) return $"the game asks about row {picked}, the pick was row {row}";
            if (keys != 0) return $"{keys} direction keys walked the game's cursor to row {row}";
            return sounds > QuestionSounds ? $"{sounds} cursor sounds on the way to row {row}" : "";
        }
    }
}
