// FFXU lane B248 review (item 1): a game effect draw's vertices it gained since the last update, held back one update.
#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Lane B248 review / B261: when a game effect draw grows (Thunder Plains' mist sheets in kami00 add 16 or 32
    /// vertices at a time, D159F8 736 → 768, D2C0E8 16 → 32), the capture can hold the new slots before the game has
    /// written them: their points are placed but their colours and UVs are what the memory held before (colours like
    /// (0, 1, 0.25, 1) and UVs inside 0..1 that pass every per-vertex check). Drawn, they were the owner's green and
    /// purple bars across the screen, after battles at 21:9 and in the field. One update later the same slots hold the
    /// game's mist.
    /// So a draw that grew since the update before (the same key, the n-th of it, the same texture) draws only the
    /// vertices it had then, for this one update; a new draw, a shrunk one or one of the same size is drawn whole.
    /// Lane B271: "had then" is the most the draw was drawn whole with within <see cref="RecentlyWhole"/> updates,
    /// not only at the update before. Seymour's battle (mcyt06) draws Shiva's cold air as sprites that cross-fade between animation frames:
    /// one quad on a frame, two quads at the same place between frames (4, 8, 8, 4, 4, 8 vertices). The second quad's
    /// slots were filled by the game one or two updates before, so they are not unwritten memory; holding them hid half
    /// the sprite's light on every cross-fade, an every-update flicker at 1.5x (owner report 1606_2). The Thunder Plains
    /// sheets only ever grow to sizes they never had (16, 48, 80; 160, 768, 1472), so they are held as before.
    /// <see cref="Apply"/> stamps each draw's <see cref="EffectDrawView.Draw.HeldVertices"/> on the capture once so
    /// every consumer (<c>Build</c>, always-1x <c>AtOne</c>, <c>FallingWaterShapes</c>, <c>Ui2dOverlay</c>,
    /// <c>FireScreenProbe</c>, per-draw replacements) sees the exact same held count, and <see cref="WithholdHeld"/>
    /// marks the held slots unblendable in both <see cref="EffectBlend"/> and always-1x <c>AtOne</c> states.
    /// </summary>
    internal sealed class GrowthHold
    {
        /// <summary>Two captures further apart than this are not compared (a pause, a skip, a room change).</summary>
        internal const uint MostApart = 4;

        /// <summary>
        /// Lane B271: a draw drawn whole with at least this many vertices within this many updates has had those slots
        /// written by the game, so growing back to them is not held. Shiva's cold-air sprites grow back 2-7 updates
        /// after they shrank (mcyt06 census: 190 at 2, 147 at 4, 19 at 5-7).
        /// </summary>
        internal const uint RecentlyWhole = 8;

        /// <summary>Developer flag <c>--fx-hold-last-only</c>: the rule before B271 (compare with the update before only), for before/after runs.</summary>
        internal static bool LastOnly = GameSettings.Flag("fx-hold-last-only");

        /// <summary>Out-of-range sentinel position (fails <see cref="EffectDrawView.ValidPoint"/>) for withheld blend slots.</summary>
        internal static readonly Vector3 NeverBlend = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);

        // the sizes of the capture before the last one built (what that one was compared with), of the last one built,
        // and of the one being built
        // High/HighAt (B271): the most vertices the draw was drawn whole with lately, and the last update it was
        private Dictionary<(ulong Key, int Nth), (int Vertices, string Texture, int High, uint HighAt)> _older = new(256),
            _last = new(256), _now = new(256);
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
        /// ones): all, or, when it has grown past the most it was drawn whole with lately, only that many.
        /// </summary>
        internal int Visible(ulong key, string? texture, int vertices)
        {
            _nth.TryGetValue(key, out int n); _nth[key] = n + 1;
            string tex = texture ?? "";
            var id = (key, n);
            if (!_compare || key == 0 || !_older.TryGetValue(id, out var was) || was.Texture != tex)
            {
                _now[id] = (vertices, tex, vertices, _update);
                return vertices;
            }
            // the most it was drawn whole with within RecentlyWhole updates (B271), else what it had at the update compared
            bool recentWhole = !LastOnly && was.High > 0 && _update - was.HighAt <= RecentlyWhole;
            int had = recentWhole && was.High > was.Vertices ? was.High : was.Vertices;
            int visible = vertices <= had || had == 0 ? vertices : had;
            if (visible < vertices) Held++;
            // only a count drawn whole counts as had: a held growth that shrinks and grows again is held again
            (int high, uint at) = recentWhole ? (was.High, was.HighAt) : (0, 0u);
            if (visible == vertices && vertices >= high) (high, at) = (vertices, _update);
            _now[id] = (vertices, tex, high, at);
            return visible;
        }

        /// <summary>Ends the capture: its draw sizes are what the next capture is compared with.</summary>
        internal void End()
        {
            (_last, _now) = (_now, _last);
            _lastUpdate = _update; _hasLast = true;
        }

        /// <summary>
        /// Lane B261: runs <see cref="Begin"/>/<see cref="Visible"/>/<see cref="End"/> once over <paramref name="frame"/>,
        /// stamping <see cref="EffectDrawView.Draw.HeldVertices"/> on every draw while keeping <c>Vertices</c> whole so
        /// blend matching between this capture and the next still pairs draws of the same size.
        /// </summary>
        internal void Apply(EffectDrawView.Frame frame)
        {
            Begin(frame.Update);
            var draws = frame.Draws;
            for (int i = 0; i < draws.Count; i++)
            {
                var d = draws[i];
                int whole = d.Vertices;
                int visible = Visible(d.Key, d.Texture, whole);
                d.HeldVertices = whole - visible;
                draws[i] = d;
            }
            End();
        }

        /// <summary>
        /// Lane B261: marks vertices <paramref name="first"/>.. (<paramref name="count"/> of them) in a kept blend buffer
        /// as never blended from (not <see cref="EffectDrawView.ValidPoint"/>, and vertex flags zeroed when provided).
        /// Shared by <see cref="EffectBlend"/> and always-1x <c>AtOne</c>.
        /// </summary>
        internal static void Withhold(Vector3[]? positions, byte[]? flags, int first, int count)
        {
            if (positions == null || first < 0 || count <= 0) return;
            int end = Math.Min(first + count, positions.Length);
            if (flags != null)
            {
                int flagEnd = Math.Min(end, flags.Length);
                for (int i = first; i < flagEnd; i++) { flags[i] = 0; positions[i] = NeverBlend; }
                for (int i = flagEnd; i < end; i++) positions[i] = NeverBlend;
            }
            else
            {
                for (int i = first; i < end; i++) positions[i] = NeverBlend;
            }
        }

        /// <summary>
        /// Lane B261: withholds every draw's held tail slots (<see cref="EffectDrawView.Draw.HeldVertices"/>) in a kept
        /// capture's blend arrays, so the next capture never blends from slots that were held back here.
        /// </summary>
        internal static void WithholdHeld(List<EffectDrawView.Draw> draws, Vector3[]? positions, byte[]? flags = null)
        {
            if (positions == null) return;
            for (int i = 0; i < draws.Count; i++)
            {
                var d = draws[i];
                if (d.HeldVertices > 0) Withhold(positions, flags, d.First + d.VisibleVertices, d.HeldVertices);
            }
        }

        /// <summary>Forgets every draw (a room change, the look switched off): the next capture is drawn whole.</summary>
        internal void Reset() { _older.Clear(); _last.Clear(); _now.Clear(); _hasOlder = _hasLast = false; Held = 0; }
    }
}
