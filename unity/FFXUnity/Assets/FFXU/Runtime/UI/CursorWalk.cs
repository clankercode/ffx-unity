// FFXU (lane B476, menu-cursor-sound): one walk FFXU makes of the game's cursor is one move of the player's.
#nullable enable
namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B476: a walk FFXU makes of the game's cursor for one move of the player's (a press on a list FFXU shows in
    /// another order than the game's, a click on a far row). The game plays its cursor sound for every direction key it
    /// takes, so a walk of N taps was N sounds for one move. The rule: the walk's first direction tap the game answers
    /// keeps the sound; every direction tap after that is fed quiet (<see cref="GameHost.TapUpdates"/>'s
    /// <c>quiet</c>, and the game's cursor sound is not started for it). A tap the game did not answer (a window still
    /// opening) is not counted: the next one sounds. Keys that are not cursor moves (Confirm, Cancel) are never quiet.
    /// Zero allocation; each driver holds one.
    /// </summary>
    internal struct CursorWalk
    {
        private int _a, _b, _c, _d;
        private bool _seen, _stepped, _sounded;

        /// <summary>A new walk: the player made a move.</summary>
        public void Begin()
        {
            _seen = false;
            _stepped = false;
            _sounded = false;
        }

        /// <summary>
        /// Where the game's cursor is now: up to four values that change when it moves (its row, its page, ...). The first
        /// call of a walk only records them. A negative value is not known and changes nothing.
        /// </summary>
        public void Observe(int a, int b = -1, int c = -1, int d = -1)
        {
            if (!_seen)
            {
                _seen = true;
                _a = a; _b = b; _c = c; _d = d;
                return;
            }
            bool moved = Changed(ref _a, a) | Changed(ref _b, b) | Changed(ref _c, c) | Changed(ref _d, d);
            if (moved && _stepped) _sounded = true;
        }

        private static bool Changed(ref int was, int now)
        {
            if (now < 0 || now == was) return false;
            was = now;
            return true;
        }

        /// <summary>
        /// The walk's next tap: whether it is an extra one, to be fed quiet. <paramref name="moves"/>: the key moves the
        /// game's cursor.
        /// </summary>
        public bool Quiet(bool moves)
        {
            if (!moves) return false;
            bool quiet = _sounded;
            _stepped = true;
            return quiet;
        }

        /// <summary>The game's cursor keys: Up, Down, Left, Right (DirectInput scan codes).</summary>
        public static bool MovesCursor(int scan) => scan == 0xc8 || scan == 0xd0 || scan == 0xcb || scan == 0xcd;
    }
}
