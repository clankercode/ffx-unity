// FFXU (lane menu-instant-select): one selection in the game's own menu, as a view asks for it: the cursor on a row in
// one of the game's updates, with no direction key and no cursor sound (FfxGame.SelectGameMenu), instead of a key a row.
#nullable enable
using FFXU.Interop;

namespace FFXU.Runtime
{
    /// <summary>What a view's rules know of its selection this frame.</summary>
    internal enum MenuJumpState
    {
        /// <summary>No selection can be made (an older native library, no game): the keys are the only way.</summary>
        Unavailable,
        /// <summary>One can be asked for.</summary>
        Free,
        /// <summary>Asked: the game answers in one of its next updates.</summary>
        Pending,
        /// <summary>The game did it. Said for one frame.</summary>
        Done,
        /// <summary>The game or FFXU refused it (<see cref="GameMenuJump.Why"/>). Said for one frame.</summary>
        Refused,
    }

    /// <summary>
    /// A view's selection: <see cref="Poll"/> once a frame, <see cref="Trigger"/> when its rules want one. No allocation while
    /// none is asked.
    /// </summary>
    internal sealed class GameMenuJump
    {
        private long _ticket;
        private bool _refused;

        /// <summary>Why the last one was refused ("" otherwise).</summary>
        public string Why { get; private set; } = "";

        /// <summary>This frame's state; <see cref="MenuJumpState.Done"/> and <see cref="MenuJumpState.Refused"/> once.</summary>
        public MenuJumpState Poll(FfxGame? game)
        {
            if (_refused) { _refused = false; return MenuJumpState.Refused; }
            if (game == null) { _ticket = 0; return MenuJumpState.Unavailable; }
            if (_ticket == 0) return game.SelectsGameMenus ? MenuJumpState.Free : MenuJumpState.Unavailable;
            var answer = game.GameMenuSelection(_ticket, out string why);
            if (answer == GameMenuAnswer.Pending) return MenuJumpState.Pending;
            _ticket = 0;
            Why = answer == GameMenuAnswer.Unknown ? "the request was lost" : why;
            return answer == GameMenuAnswer.Done ? MenuJumpState.Done : MenuJumpState.Refused;
        }

        /// <summary>Asks for a Confirm on <paramref name="row"/> (0-based) of menu <paramref name="kind"/>.</summary>
        public void Trigger(FfxGame? game, GameMenuKind kind, int row) => Ask(game, kind, row, true);

        /// <summary>Asks for the cursor on <paramref name="row"/> alone.</summary>
        public void Select(FfxGame? game, GameMenuKind kind, int row) => Ask(game, kind, row, false);

        private void Ask(FfxGame? game, GameMenuKind kind, int row, bool trigger)
        {
            string why = "the game is not running";
            _ticket = game?.SelectGameMenu(kind, row, trigger, out why) ?? 0;
            _refused = _ticket == 0;
            Why = _refused ? why : "";
        }
    }
}
