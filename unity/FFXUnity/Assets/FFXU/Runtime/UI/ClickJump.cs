// FFXU (lane menu-instant-select-lists): a click on a far entry of a game list puts the game's cursor there in one of its
// updates (GameMenuJump), with no key and no cursor sound, instead of a key an entry.
#nullable enable
using FFXU.Interop;

namespace FFXU.Runtime.UI
{
    /// <summary>The game's side of a <see cref="ClickJump"/> (a test stands in for it).</summary>
    internal interface IMenuSelect
    {
        /// <summary>As <see cref="GameMenuJump.Poll"/>.</summary>
        MenuJumpState Poll();
        /// <summary>Asks for the cursor of <paramref name="kind"/> on <paramref name="row"/> (0-based).</summary>
        void Select(GameMenuKind kind, int row);
    }

    /// <summary>The running game, while the player's own keys would reach it.</summary>
    internal sealed class HostMenuSelect : IMenuSelect
    {
        private readonly GameMenuJump _jump = new GameMenuJump();

        public MenuJumpState Poll()
        {
            var host = GameHost.Instance;
            var game = host != null && host.Started ? host.Game : null;
            var state = _jump.Poll(game);
            if (state != MenuJumpState.Free) return state;
            return game!.IsPaused || host!.PauseHolds.Held || host.Captured || host.PcCaptured ? MenuJumpState.Unavailable : state;
        }

        public void Select(GameMenuKind kind, int row) => _jump.Select(GameHost.Instance != null ? GameHost.Instance.Game : null, kind, row);
    }

    /// <summary>
    /// The way of a click to its entry, for a driver that walks the game's cursor. The driver sends nothing while
    /// <see cref="Answering"/>, and asks <see cref="Carries"/> before each step of its walk: it steps with the keys only when
    /// the answer is no. Nothing else of it changes: it confirms, or does not, once it sees the cursor on the entry, by its
    /// own checks. No allocation while no click is on its way.
    /// </summary>
    internal sealed class ClickJump
    {
        /// <summary>The game's updates after its answer in which the state read may still be an older one; and those within
        /// which a jump it did must show, before the keys take over.</summary>
        internal const int Settle = 2, SeenWithin = 8;

        internal IMenuSelect Game = new HostMenuSelect();

        /// <summary>This goal is a click's.</summary>
        internal bool Click { get; private set; }

        private bool _asked, _done;
        private uint _doneAt, _now;
        /// <summary>The entry this click asked for last: never twice, so a jump that came to nothing leaves it to the keys.</summary>
        private GameMenuKind _kind;
        private int _row = -1;

        /// <summary>A new goal of the driver's. <paramref name="click"/> false: a move the player makes with the keys, which
        /// stays a walk and keeps its one cursor sound (lane B476).</summary>
        public void Begin(bool click)
        {
            Click = click;
            _row = -1;
        }

        /// <summary>
        /// Whether a jump is on its way, this goal's or the one before: no key may be sent then, a Confirm least of all, for
        /// the game's cursor may be on another entry than the one the driver read. <paramref name="update"/>: the update of
        /// the state the driver read; one read as the game answers, or just after, may still be from before the jump.
        /// </summary>
        public bool Answering(uint update)
        {
            _now = update;
            if (_asked)
            {
                var state = Game.Poll();
                if (state == MenuJumpState.Pending) return true;
                _asked = false;
                _done = state == MenuJumpState.Done;
                _doneAt = update;
            }
            return _done && unchecked(update - _doneAt) < Settle;
        }

        /// <summary>
        /// Asks the game for its cursor on <paramref name="row"/> of <paramref name="kind"/>. False when it is there already
        /// (<paramref name="cursor"/>), and when the keys must walk it.
        /// </summary>
        public bool Carries(GameMenuKind kind, int row, int cursor)
        {
            if (!Click || kind == GameMenuKind.None || row == cursor) return false;
            if (row == _row && kind == _kind) return _done && unchecked(_now - _doneAt) < SeenWithin;
            (_kind, _row, _done) = (kind, row, false);
            if (Game.Poll() != MenuJumpState.Free) return false;
            Game.Select(kind, row);
            return _asked = true;
        }
    }
}
