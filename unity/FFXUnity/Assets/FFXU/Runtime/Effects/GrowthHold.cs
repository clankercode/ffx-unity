// FFXU lane B248 review (item 1): a game effect draw's vertices it gained since the last update, held back one update.
#nullable enable

using System.Collections.Generic;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Lane B248 review: when a game effect draw grows (Thunder Plains' mist sheets in kami00 add 16 or 32 vertices at a
    /// time, D159F8 736 → 768, D2C0E8 16 → 32), the capture can hold the new slots before the game has written them:
    /// their points are placed but their colours and UVs are what the memory held before (colours like (0, 1, 0.25, 1)
    /// and UVs inside 0..1 that pass every per-vertex check). Drawn, they were the owner's green and purple bars across
    /// the screen, after battles at 21:9 and in the field. One update later the same slots hold the game's mist.
    /// So a draw that grew since the update before (the same key, the n-th of it, the same texture) draws only the
    /// vertices it had then, for this one update; a new draw, a shrunk one or one of the same size is drawn whole.
    /// Holding back a part for one update (33 ms) is all it costs: the mist's new slots fade in from alpha 0.01.
    /// </summary>
    internal sealed class GrowthHold
    {
        /// <summary>Two captures further apart than this are not compared (a pause, a skip, a room change).</summary>
        internal const uint MostApart = 4;

        // the sizes of the capture before the last one built (what that one was compared with), of the last one built,
        // and of the one being built
        private Dictionary<(ulong Key, int Nth), (int Vertices, string Texture)> _older = new(256), _last = new(256),
            _now = new(256);
        private readonly Dictionary<ulong, int> _nth = new(256);
        private uint _olderUpdate, _lastUpdate, _update;
        private bool _hasOlder, _hasLast, _compare;

        /// <summary>Draws held back in the last capture gone through (for the census and the checks).</summary>
        internal int Held { get; private set; }

        /// <summary>Starts a capture (update <paramref name="update"/>): its draws are then given in order to <see cref="Visible"/>.</summary>
        internal void Begin(uint update)
        {
            // a new capture: the last one built becomes what it is compared with; the same capture built again (a look
            // change, a rebuild) is compared with what its first build was, so both hold back the same draws
            if (!_hasLast || update != _lastUpdate)
            {
                (_older, _last) = (_last, _older);
                _olderUpdate = _lastUpdate; _hasOlder = _hasLast;
                _hasLast = false;
            }
            _compare = _hasOlder && update > _olderUpdate && update - _olderUpdate <= MostApart;
            _update = update;
            _now.Clear(); _nth.Clear(); Held = 0;
        }

        /// <summary>
        /// How many of draw <paramref name="key"/>'s <paramref name="vertices"/> vertices to draw this update (its first
        /// ones): all, or only those it had at the update before when it has grown since.
        /// </summary>
        internal int Visible(ulong key, string? texture, int vertices)
        {
            _nth.TryGetValue(key, out int n); _nth[key] = n + 1;
            string tex = texture ?? "";
            var id = (key, n);
            _now[id] = (vertices, tex);
            if (!_compare || key == 0 || !_older.TryGetValue(id, out var was) || was.Texture != tex) return vertices;
            if (vertices <= was.Vertices || was.Vertices == 0) return vertices;
            Held++;
            return was.Vertices;
        }

        /// <summary>Ends the capture: its draw sizes are what the next capture is compared with.</summary>
        internal void End()
        {
            (_last, _now) = (_now, _last);
            _lastUpdate = _update; _hasLast = true;
        }

        /// <summary>Forgets every draw (a room change, the look switched off): the next capture is drawn whole.</summary>
        internal void Reset() { _older.Clear(); _last.Clear(); _now.Clear(); _hasOlder = _hasLast = false; Held = 0; }
    }
}
