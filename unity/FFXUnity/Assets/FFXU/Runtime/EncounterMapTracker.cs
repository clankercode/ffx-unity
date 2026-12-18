// FFXU (lane B547): the map number a room's random encounters roll by, looked up once a room and shared.
#nullable enable
using System;
using FFXU.Interop;

namespace FFXU.Runtime
{
    /// <summary>
    /// The map number the current room's random encounters roll by. It is not always the room's event map number
    /// (<c>World.Map</c>): the game rolls by a later map number of its own, read by <c>FfxGame.EncounterMaps()</c>
    /// (lane B535: the arena helper's region list was keyed by the event map number, and named the wrong fiends).
    /// One answer per room: the lookup is made once the player controls the field (one native call a room, never on a
    /// frame that only reads), and every reader takes it: the arena helper's region read (API 41) and the enemy editor's
    /// field list, which keyed its "current map" by the event map number until lane B547.
    /// </summary>
    internal sealed class EncounterMapTracker
    {
        /// <summary>The session's tracker: one lookup for every reader.</summary>
        internal static readonly EncounterMapTracker Shared = new EncounterMapTracker();

        /// <summary>No room: no game is running, or none is loaded (the title).</summary>
        internal const int NoRoom = -1;

        private int _room = NoRoom;
        private bool _asked;
        private int _map;

        /// <summary>The room the answer is for (its event map number; <see cref="NoRoom"/> for none).</summary>
        internal int Room => _room;
        /// <summary>Whether the lookup was made for <see cref="Room"/>. Until then <see cref="Map"/> is 0.</summary>
        internal bool Asked => _asked;
        /// <summary>
        /// The map number the room's encounters roll by. 0 until the lookup was made, and when the game has no encounter
        /// map for the room (a town, an interior): then <see cref="Asked"/> is true and nothing is current.
        /// </summary>
        internal int Map => _map;

        /// <summary>
        /// Each time a reader looks: a new room (another map number, or none) starts over, and while the player has no
        /// control there nothing is asked. Returns <see cref="Map"/>.
        /// </summary>
        internal int Step(FfxGame? game, int room, bool control)
        {
            Enter(room);
            if (ShouldAsk(control))
            {
                _asked = true;
                _map = game != null && game.EncounterMaps() is { } encounters ? encounters.Map : 0;
            }
            return _map;
        }

#if UNITY_EDITOR
        /// <summary>Tests: <see cref="Step"/> with the lookup's answer given instead of a game (null: the game has
        /// no encounter map for the room).</summary>
        internal int StepForTest(int room, bool control, Func<int?> ask)
        {
            Enter(room);
            if (ShouldAsk(control)) { _asked = true; _map = ask() ?? 0; }
            return _map;
        }
#endif

        private bool ShouldAsk(bool control) => !_asked && control && _room != NoRoom;

        /// <summary>A room is its map number, above 0: none (or the title's 0) is no room, and nothing is asked for it.</summary>
        private void Enter(int room)
        {
            if (room <= 0) room = NoRoom;
            if (room == _room) return;
            _room = room;
            _asked = false;
            _map = 0;
        }

        /// <summary>Forgets the room and its answer (the next reader in a room asks again).</summary>
        internal void Reset()
        {
            _room = NoRoom;
            _asked = false;
            _map = 0;
        }
    }
}
