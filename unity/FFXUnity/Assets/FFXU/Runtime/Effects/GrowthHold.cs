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

        /// <summary>Lane B393: maximum relative size change for a tail quad carried over from the update before.</summary>
        internal const float CarriedSizeShare = .08f;

        /// <summary>Lane B393: maximum per-axis centre step (share of quad size, with a 1.5 u floor) for a carried tail quad.</summary>
        internal const float CarriedMoveShare = .12f;

        /// <summary>Lane B393: minimum per-axis centre step tolerance (units) for small carried quads.</summary>
        internal const float CarriedMoveFloor = 1.5f;

        /// <summary>Lane B393: maximum per-channel RGB and alpha change for a carried tail quad.</summary>
        internal const float CarriedRgbDelta = .025f, CarriedAlphaDelta = .12f;

        private struct QuadSummary
        {
            public Vector3 Center;
            public float Size;
            public Color C0, C1, C2, C3;
        }

        // the sizes of the capture before the last one built (what that one was compared with), of the last one built,
        // and of the one being built
        // High/HighAt (B271): the most vertices the draw was drawn whole with lately, and the last update it was
        // QuadStart/QuadCount (B393): slice of the corresponding *_Quads array holding summaries of this draw's drawn quads
        private Dictionary<(ulong Key, int Nth), (int Vertices, string Texture, int High, uint HighAt, int QuadStart, int QuadCount)> _older = new(256),
            _last = new(256), _now = new(256);
        private QuadSummary[] _olderQuads = new QuadSummary[1024], _lastQuads = new QuadSummary[1024], _nowQuads = new QuadSummary[1024];
        private int _olderQuadCount, _lastQuadCount, _nowQuadCount;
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
        /// <summary>
        /// Lane B393: the indices (in <see cref="Apply"/>'s frame) of the draws the carried-quad exception drew whole in
        /// the last capture gone through (ring-buffer particle pools whose insertion shifted live quads into the tail).
        /// </summary>
        internal List<int> CarriedDraws { get; } = new(16);
        /// <summary>Lane B393: whether the last <see cref="Visible"/> call was drawn whole by the carried-quad exception.</summary>
        internal bool LastCarried { get; private set; }

        /// <summary>Starts a capture (update <paramref name="update"/>): its draws are then given in order to <see cref="Visible"/>.</summary>
        internal void Begin(uint update)
        {
            // a new capture: the last one built becomes what it is compared with; the same capture built again (a look
            // change, a rebuild) is compared with what its first build was, so both hold back the same draws
            if (!_hasLast || update != _lastUpdate)
            {
                (_older, _last) = (_last, _older);
                (_olderQuads, _lastQuads) = (_lastQuads, _olderQuads);
                _olderQuadCount = _lastQuadCount;
                _olderUpdate = _lastUpdate; _hasOlder = _hasLast;
                _hasLast = false;
            }
            _compare = _hasOlder && update > _olderUpdate && update - _olderUpdate <= MostApart;
            _update = update;
            _now.Clear(); _nowQuadCount = 0; _nth.Clear(); Held = 0; PairedDraws.Clear(); CarriedDraws.Clear();
        }

        /// <summary>
        /// How many of draw <paramref name="key"/>'s <paramref name="vertices"/> vertices to draw this update (its first
        /// ones): all, or, when it has grown since the update compared, only the vertices it had then. The draw's points
        /// (<paramref name="positions"/> from <paramref name="first"/>) are needed for the B271 cross-fade exception;
        /// without them every growth is held. The draw's colours (<paramref name="colours"/>, the same indices) are needed for
        /// the B296 quad-by-quad exception (<see cref="PairedQuads"/>) and the B393 carried-quad exception
        /// (<see cref="CarriedQuads"/>).
        /// </summary>
        internal int Visible(ulong key, string? texture, int vertices, Vector3[]? positions = null, int first = 0, Color[]? colours = null, bool isQuads = true)
        {
            LastPaired = false;
            LastCarried = false;
            _nth.TryGetValue(key, out int n); _nth[key] = n + 1;
            string tex = texture ?? "";
            var id = (key, n);
            if (!_compare || key == 0 || !_older.TryGetValue(id, out var was) || was.Texture != tex)
            {
                int qs = _nowQuadCount, qc = 0;
                if (isQuads) RecordQuads(positions, colours, first, vertices, out qs, out qc);
                _now[id] = (vertices, tex, vertices, _update, qs, qc);
                return vertices;
            }
            int had = was.Vertices;
            int visible = vertices <= had || had == 0 ? vertices : had;
            // B271: the most it was drawn whole with lately, if that is still remembered
            bool recentWhole = was.High > 0 && _update - was.HighAt <= RecentlyWhole;
            if (visible < vertices && !LastOnly && recentWhole && vertices == was.High && Overlaps(positions, first, had, vertices))
                visible = vertices;
            // B296: a flipbook sprite batch cross-fading quad by quad (every new quad on its neighbour) is drawn whole
            if (visible < vertices && !LastOnly && isQuads && PairedQuads(positions, colours, first, had, vertices))
            { visible = vertices; LastPaired = true; }
            // B393: a ring-buffer particle emitter inserting into an earlier free slot shifts already-live quads into
            // the tail; when every tail quad matches a drawn quad from the previous capture, draw whole
            if (visible < vertices && !LastOnly && isQuads && was.QuadCount > 0
                && CarriedQuads(_olderQuads, was.QuadStart, was.QuadCount, positions, colours, first, had, vertices,
                    Math.Clamp(_update - _olderUpdate, 1u, MostApart)))
            { visible = vertices; LastCarried = true; }
            if (visible < vertices) Held++;
            // only a count drawn whole counts: a held growth that shrinks and grows again is held again
            (int high, uint at) = recentWhole ? (was.High, was.HighAt) : (0, 0u);
            if (visible == vertices && vertices >= high) (high, at) = (vertices, _update);
            // Record only visible (drawn) quads so held tail slots can never chain-carry on the next update.
            int quadStart = _nowQuadCount, quadCount = 0;
            if (isQuads) RecordQuads(positions, colours, first, visible, out quadStart, out quadCount);
            _now[id] = (vertices, tex, high, at, quadStart, quadCount);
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

        private void RecordQuads(Vector3[]? positions, Color[]? colours, int first, int vertices, out int start, out int count)
        {
            start = _nowQuadCount;
            count = 0;
            if (positions == null || colours == null || vertices < 4 || vertices % 4 != 0
                || first < 0 || first + vertices > positions.Length || first + vertices > colours.Length)
                return;
            int quads = vertices / 4;
            int need = _nowQuadCount + quads;
            if (need > _nowQuads.Length)
            {
                int cap = _nowQuads.Length;
                while (cap < need) cap *= 2;
                Array.Resize(ref _nowQuads, cap);
            }
            for (int q = 0; q < quads; q++)
            {
                if (TrySummarizeQuad(positions, colours, first + 4 * q, out var summary))
                    _nowQuads[_nowQuadCount++] = summary;
            }
            count = _nowQuadCount - start;
        }

        private static bool TrySummarizeQuad(Vector3[] positions, Color[] colours, int at, out QuadSummary summary)
        {
            summary = default;
            Vector3 p0 = positions[at], p1 = positions[at + 1], p2 = positions[at + 2], p3 = positions[at + 3];
            if (!EffectDrawView.ValidPoint(p0) || !EffectDrawView.ValidPoint(p1)
                || !EffectDrawView.ValidPoint(p2) || !EffectDrawView.ValidPoint(p3))
                return false;
            Color c0 = colours[at], c1 = colours[at + 1], c2 = colours[at + 2], c3 = colours[at + 3];
            if (EffectDrawView.Unset(c0) || EffectDrawView.Unset(c1) || EffectDrawView.Unset(c2) || EffectDrawView.Unset(c3))
                return false;
            if (!(c0.a > 0f || c1.a > 0f || c2.a > 0f || c3.a > 0f))
                return false;
            float size = 0;
            for (int k = 0; k < 4; k++)
            {
                Vector3 pk = positions[at + k];
                for (int j = k + 1; j < 4; j++)
                {
                    Vector3 d = pk - positions[at + j];
                    size = Math.Max(size, Math.Max(Math.Abs(d.x), Math.Max(Math.Abs(d.y), Math.Abs(d.z))));
                }
            }
            if (!(size >= SmallestQuad)) return false;
            summary = new QuadSummary
            {
                Center = (p0 + p1 + p2 + p3) * 0.25f,
                Size = size,
                C0 = c0,
                C1 = c1,
                C2 = c2,
                C3 = c3,
            };
            return true;
        }

        /// <summary>
        /// Lane B393: whether every newly grown tail quad (<paramref name="had"/>..<paramref name="vertices"/>) is an
        /// already-live quad carried over from the same draw's previous capture (<paramref name="prevQuads"/>), as happens
        /// when a ring-buffer particle emitter (<c>pppDrawShapeField*</c>, <c>pppDrawShapeCamera*</c>) inserts a newborn
        /// particle into an earlier free ring slot before an expired slot retires, shifting live quads up by +4 vertices.
        /// Stale unwritten tail slots (B248 <c>kami00</c> mist sheets, <c>azit03</c>) hold leftover colours and/or new
        /// geometry not present in the previous capture and stay held.
        /// </summary>
        private const int MaxCarriedPrevQuads = 16384;

        private static bool CarriedQuads(QuadSummary[] prevQuads, int prevStart, int prevCount,
            Vector3[]? positions, Color[]? colours, int first, int had, int vertices, uint updateSpan)
        {
            if (positions == null || colours == null || prevCount <= 0 || had <= 0 || vertices <= had
                || had % 4 != 0 || vertices % 4 != 0 || first < 0
                || first + vertices > positions.Length || first + vertices > colours.Length)
                return false;
            int prevEnd = Math.Min(prevStart + prevCount, prevQuads.Length);
            int prevLen = prevEnd - prevStart;
            int quads = vertices / 4;
            int addedQuads = (vertices - had) / 4;
            if (prevLen <= 0 || addedQuads > prevLen || prevLen > MaxCarriedPrevQuads)
                return false;
            float span = Math.Clamp(updateSpan, 1u, MostApart);
            float sizeShare = Math.Min(CarriedSizeShare * span, 0.25f);
            float moveShare = Math.Min(CarriedMoveShare * span, 0.36f);
            float moveFloor = CarriedMoveFloor * span;
            float alphaDelta = Math.Min(CarriedAlphaDelta * span, 0.35f);
            Span<ulong> used = stackalloc ulong[(prevLen + 63) >> 6];
            for (int q = had / 4; q < quads; q++)
            {
                if (!TrySummarizeQuad(positions, colours, first + 4 * q, out var cur)) return false;
                int best = -1;
                float bestDistSq = float.PositiveInfinity;
                for (int i = 0; i < prevLen; i++)
                {
                    if ((used[i >> 6] & (1UL << (i & 63))) != 0) continue;
                    ref readonly var prev = ref prevQuads[prevStart + i];
                    if (!MatchesCarried(in prev, in cur, sizeShare, moveShare, moveFloor, alphaDelta)) continue;
                    float dx = cur.Center.x - prev.Center.x;
                    float dy = cur.Center.y - prev.Center.y;
                    float dz = cur.Center.z - prev.Center.z;
                    float distSq = dx * dx + dy * dy + dz * dz;
                    if (distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        best = i;
                    }
                }
                if (best < 0) return false;
                used[best >> 6] |= 1UL << (best & 63);
            }
            return true;
        }

        private static bool MatchesCarried(in QuadSummary prev, in QuadSummary cur,
            float sizeShare, float moveShare, float moveFloor, float alphaDelta)
        {
            if (!(Math.Abs(cur.Size - prev.Size) <= prev.Size * sizeShare)) return false;
            float move = Math.Max(prev.Size * moveShare, moveFloor);
            if (!(Math.Abs(cur.Center.x - prev.Center.x) <= move
                && Math.Abs(cur.Center.y - prev.Center.y) <= move
                && Math.Abs(cur.Center.z - prev.Center.z) <= move))
                return false;
            return SameCarriedColour(prev.C0, cur.C0, alphaDelta) && SameCarriedColour(prev.C1, cur.C1, alphaDelta)
                && SameCarriedColour(prev.C2, cur.C2, alphaDelta) && SameCarriedColour(prev.C3, cur.C3, alphaDelta);
        }

        private static bool SameCarriedColour(Color prev, Color cur, float alphaDelta) =>
            prev.a >= 0f && cur.a >= 0f
            && Math.Abs(cur.r - prev.r) <= CarriedRgbDelta
            && Math.Abs(cur.g - prev.g) <= CarriedRgbDelta
            && Math.Abs(cur.b - prev.b) <= CarriedRgbDelta
            && Math.Abs(cur.a - prev.a) <= alphaDelta;

        /// <summary>Ends the capture: its draw sizes are what the next capture is compared with.</summary>
        internal void End()
        {
            (_last, _now) = (_now, _last);
            (_lastQuads, _nowQuads) = (_nowQuads, _lastQuads);
            _lastQuadCount = _nowQuadCount;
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
                bool isQuads = !d.LineList && (d.IndexCount == 0 || whole * 3 == d.IndexCount * 2);
                int visible = Visible(d.Key, d.Texture, whole, frame.Positions, d.First, frame.Colours, isQuads);
                d.HeldVertices = whole - visible;
                if (LastPaired) PairedDraws.Add(i);
                if (LastCarried) CarriedDraws.Add(i);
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

        /// <summary>Lane B479: <c>--fx-blend-unwritten</c> turns <see cref="WithholdUndrawn"/> off (the old blend, for before/after runs).</summary>
        internal static readonly bool BlendUnwritten = GameSettings.Flag("fx-blend-unwritten");

        // lane B479: which vertices of the draw being looked at are corners of a drawn primitive (grown, never shrunk)
        private static bool[] _drawn = new bool[1024];

        /// <summary>
        /// Lane B479: withholds, in a kept capture's blend arrays, every vertex that no primitive drawn from it uses: the
        /// same rule as <see cref="EffectDrawView.AppendPrimitives(EffectDrawView.Frame, EffectDrawView.Draw, int[], int, byte[], bool, bool, bool)"/>
        /// (each corner's point valid, its colour set where the look reads it, its UV a place on the texture where the
        /// draw is textured, flat ground-special corners excepted). A slot the game has placed but not finished writing
        /// is never seen, so it is never a blend start either. Without this the next capture, the same size and matched,
        /// faded the slot in from its leftover colours: kami04's mist sheets grow a row of eight columns inside the same
        /// vertex count, alpha 1.0 green and violet over the whole view for one frame, every second or so after
        /// entering the room. A UV check alone missed part of it: some leftover corners hold UVs in range ((0,-16),
        /// (0.25,0.25)) next to an unwritten one, so their triangle is dropped but they were still blended from.
        /// <paramref name="atOne"/>: the always-1x mix's rule (colour always read, no ground exception). A draw without
        /// indices is left alone. Returns how many vertices were withheld.
        /// </summary>
        internal static int WithholdUndrawn(EffectDrawView.Frame frame, Vector3[]? positions, byte[]? flags = null, bool atOne = false)
        {
            if (positions == null || frame.Uvs == null || BlendUnwritten || EffectDrawView.KeepUnset) return 0;
            int withheld = 0;
            byte[] vf = frame.VertexFlags();
            var uvs = frame.Uvs;
            var at = frame.Positions;
            int[] wire = frame.Indices;
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                int stride = d.LineList ? 2 : 3;
                int visible = Math.Min(d.VisibleVertices, Math.Min(frame.VertexCount, Math.Min(uvs.Length, positions.Length)) - d.First);
                if (visible <= 0 || d.IndexCount < stride) continue;
                var look = EffectDrawView.LookOf(d, frame.Blends);
                bool testUv = look.Textured;
                bool ground = !atOne && look.IsGroundSpecial;
                int need = atOne || !look.IgnoresVertexColour ? EffectDrawView.Frame.PointValid | EffectDrawView.Frame.ColourSet
                    : EffectDrawView.Frame.PointValid;
                EffectDrawView.Grow(ref _drawn, visible);
                Array.Clear(_drawn, 0, visible);
                int end = d.IndexFirst + d.IndexCount - stride, vertices = d.VisibleVertices;
                for (int k = d.IndexFirst; k <= end; k += stride)
                {
                    int a = wire[k], b = wire[k + 1], c = d.LineList ? a : wire[k + 2];
                    if (a >= vertices || b >= vertices || c >= vertices || a == b || !d.LineList && (a == c || b == c)) continue;
                    if (!Drawn(d.First + a) || !Drawn(d.First + b) || !d.LineList && !Drawn(d.First + c)) continue;
                    if (a < visible) _drawn[a] = true;
                    if (b < visible) _drawn[b] = true;
                    if (c < visible) _drawn[c] = true;
                }
                for (int k = 0; k < visible; k++)
                {
                    if (_drawn[k]) continue;
                    int v = d.First + k;
                    positions[v] = NeverBlend;
                    if (flags != null && v < flags.Length) flags[v] = 0;
                    withheld++;
                }

                bool Drawn(int v) => (vf[v] & need) == need
                    && (!testUv || ground && Math.Abs(at[v].y) <= 0.1f || EffectDrawView.UvSet(uvs[v]));
            }
            return withheld;
        }

        /// <summary>Forgets every draw (a room change, the look switched off): the next capture is drawn whole.</summary>
        internal void Reset()
        {
            _older.Clear(); _last.Clear(); _now.Clear();
            _olderQuadCount = _lastQuadCount = _nowQuadCount = 0;
            _hasOlder = _hasLast = false; Held = 0; PairedDraws.Clear(); CarriedDraws.Clear();
        }
    }
}
