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
    /// Lane B271: one exception. Seymour's battle (mcyt06) draws Shiva's cold air as sprites that cross-fade between
    /// animation frames: one quad on a frame, two quads at the same place between frames (4, 8, 8, 4, 4, 8 vertices).
    /// Holding each re-growth hid half the sprite's light on every cross-fade, an every-update flicker at 1.5x (owner
    /// report 1606_2). So a draw that grows back exactly to the most it was drawn whole with within
    /// <see cref="RecentlyWhole"/> updates, and whose every new vertex lies on the kept vertex of the same place in the
    /// draw (<see cref="Overlaps"/>), is drawn whole. Neither part proves the new slots were written (the game's fill
    /// buffers are a ring that resets every frame), but together they pick out the cross-fade: 401 of the 406 held
    /// cold-air draws in the census, and none of the kami00 mist growths in B248's censuses 3-9 (their new vertices are
    /// new places), which stay held as before.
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
        /// Lane B271: how many updates a draw's most drawn-whole size is remembered for the cross-fade exception. Shiva's
        /// cold-air sprites grow back 2-7 updates after they shrank (mcyt06 census: 190 at 2, 147 at 4, 19 at 5-7).
        /// </summary>
        internal const uint RecentlyWhole = 8;

        /// <summary>Lane B271: how far (units, each axis) a cross-fade's new vertex may lie from the kept vertex it repeats.</summary>
        internal const float SamePlace = 1e-3f;

        /// <summary>Developer flag <c>--fx-hold-last-only</c>: the rule before B271 (no cross-fade exception), for before/after runs.</summary>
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

        /// <summary>
        /// Lane B296: the indices (in <see cref="Apply"/>'s frame) of the draws the quad-by-quad exception drew whole in the
        /// last capture gone through, for the falling-water probe's census of which rooms the exception changes.
        /// </summary>
        internal List<int> PairedDraws { get; } = new(16);
        /// <summary>Lane B296: whether the last <see cref="Visible"/> call was drawn whole by the quad-by-quad exception.</summary>
        internal bool LastPaired { get; private set; }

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
            _now.Clear(); _nth.Clear(); Held = 0; PairedDraws.Clear();
        }

        /// <summary>
        /// How many of draw <paramref name="key"/>'s <paramref name="vertices"/> vertices to draw this update (its first
        /// ones): all, or, when it has grown since the update compared, only the vertices it had then. The draw's points
        /// (<paramref name="positions"/> from <paramref name="first"/>) are needed for the B271 cross-fade exception;
        /// without them every growth is held. The draw's colours (<paramref name="colours"/>, the same indices) are needed for
        /// the B296 quad-by-quad exception (<see cref="PairedQuads"/>).
        /// </summary>
        internal int Visible(ulong key, string? texture, int vertices, Vector3[]? positions = null, int first = 0, Color[]? colours = null)
        {
            LastPaired = false;
            _nth.TryGetValue(key, out int n); _nth[key] = n + 1;
            string tex = texture ?? "";
            var id = (key, n);
            if (!_compare || key == 0 || !_older.TryGetValue(id, out var was) || was.Texture != tex)
            {
                _now[id] = (vertices, tex, vertices, _update);
                return vertices;
            }
            int had = was.Vertices;
            int visible = vertices <= had || had == 0 ? vertices : had;
            // B271: the most it was drawn whole with lately, if that is still remembered
            bool recentWhole = was.High > 0 && _update - was.HighAt <= RecentlyWhole;
            if (visible < vertices && !LastOnly && recentWhole && vertices == was.High && Overlaps(positions, first, had, vertices))
                visible = vertices;
            // B296: a flipbook sprite batch cross-fading quad by quad (every new quad on its neighbour) is drawn whole
            if (visible < vertices && !LastOnly && PairedQuads(positions, colours, first, had, vertices))
            { visible = vertices; LastPaired = true; }
            if (visible < vertices) Held++;
            // only a count drawn whole counts: a held growth that shrinks and grows again is held again
            (int high, uint at) = recentWhole ? (was.High, was.HighAt) : (0, 0u);
            if (visible == vertices && vertices >= high) (high, at) = (vertices, _update);
            _now[id] = (vertices, tex, high, at);
            return visible;
        }

        /// <summary>
        /// Lane B271: whether vertices <paramref name="had"/>..<paramref name="vertices"/> of a draw (from
        /// <paramref name="first"/> in <paramref name="positions"/>) each lie on the vertex <paramref name="had"/> before
        /// them, as a sprite's second quad does while it cross-fades to the next animation frame.
        /// </summary>
        internal static bool Overlaps(Vector3[]? positions, int first, int had, int vertices)
        {
            int added = vertices - had;
            if (positions == null || had <= 0 || added <= 0 || added > had || first < 0 || first + vertices > positions.Length)
                return false;
            for (int k = 0; k < added; k++)
            {
                Vector3 a = positions[first + k], b = positions[first + had + k];
                if (!(Math.Abs(a.x - b.x) <= SamePlace && Math.Abs(a.y - b.y) <= SamePlace && Math.Abs(a.z - b.z) <= SamePlace))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Lane B296: how far (each axis, as a share of the quad's own size) a cross-fading quad's points may lie from the
        /// quad it repeats. The waterfall-foot splashes in bvyt00/bvyt10 repeat theirs within 0.8% while the game moves
        /// them (1-2 units on quads 14-70 wide); a mist sheet's new rows are a whole row away.
        /// </summary>
        internal const float PairedShare = .02f;

        /// <summary>A quad smaller than this (units, its longest diagonal axis) is no sprite: leftover memory reads as one point.</summary>
        internal const float SmallestQuad = 1e-2f;

        /// <summary>
        /// Lane B296: whether draw vertices <paramref name="had"/>..<paramref name="vertices"/> (from <paramref name="first"/>
        /// in <paramref name="positions"/> and <paramref name="colours"/>) are whole quads that each lie on the quad just
        /// before or after them, within <see cref="PairedShare"/> of their size, with the very same colours: a batch of
        /// flipbook sprites cross-fading quad by quad, each sprite drawn twice in a row (this frame of the strip and the
        /// next, the game giving both the sprite's colour). Slots the game has placed but not yet written (B248) hold
        /// what the memory held before, so their colours are not their neighbour's. The waterfall-foot splashes in
        /// Bevelle (bvyt00 fp2-4 and fp9-12, bvyt10 fp1-3) go round 32, 60, 36, 64 vertices so; held, every other update
        /// lost half their light, the owner's "flashing water clouds". Unlike <see cref="Overlaps"/> (B271: the new tail repeats the head) the pairs
        /// sit side by side anywhere in the draw, and a size need not have been drawn whole before.
        /// </summary>
        internal static bool PairedQuads(Vector3[]? positions, Color[]? colours, int first, int had, int vertices)
        {
            if (positions == null || colours == null || had <= 0 || vertices <= had || had % 4 != 0 || vertices % 4 != 0 || first < 0
                || first + vertices > positions.Length || first + vertices > colours.Length)
                return false;
            int quads = vertices / 4;
            for (int q = had / 4; q < quads; q++)
            {
                int at = first + 4 * q;
                float size = 0;
                for (int k = 0; k < 4; k++)
                {
                    Vector3 p = positions[at + k];
                    if (!EffectDrawView.ValidPoint(p)) return false;
                    for (int j = k + 1; j < 4; j++)
                    {
                        Vector3 d = p - positions[at + j];
                        size = Math.Max(size, Math.Max(Math.Abs(d.x), Math.Max(Math.Abs(d.y), Math.Abs(d.z))));
                    }
                }
                if (!(size >= SmallestQuad)) return false;
                float near = size * PairedShare;
                if (!(q > 0 && SameQuad(positions, colours, at, at - 4, near))
                    && !(q + 1 < quads && SameQuad(positions, colours, at, at + 4, near)))
                    return false;
            }
            return true;
        }

        private static bool SameQuad(Vector3[] positions, Color[] colours, int a, int b, float near)
        {
            for (int k = 0; k < 4; k++)
            {
                Vector3 p = positions[a + k], o = positions[b + k];
                if (!(Math.Abs(p.x - o.x) <= near && Math.Abs(p.y - o.y) <= near && Math.Abs(p.z - o.z) <= near)) return false;
                if (colours[a + k] != colours[b + k]) return false;
            }
            return true;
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
                int visible = Visible(d.Key, d.Texture, whole, frame.Positions, d.First, frame.Colours);
                d.HeldVertices = whole - visible;
                if (LastPaired) PairedDraws.Add(i);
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
        internal void Reset() { _older.Clear(); _last.Clear(); _now.Clear(); _hasOlder = _hasLast = false; Held = 0; PairedDraws.Clear(); }
    }
}
