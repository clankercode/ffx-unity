// FFXU (lane R10, falling-water): the shapes of the game's falls, kept from its effect draws.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using UnityEngine;

namespace FFXU.Runtime.Looks.FallingWater
{
    /// <summary>
    /// Lane R10: where the game draws its falls, as fixed shapes. The game moves its falls by changing their draws every
    /// update (a sheet's UVs scroll a little, a strip's quads slide down and start again, a flipbook steps, the battle's
    /// second sheet swaps between two UV states every update). FFXU's look keeps one shape per draw of an effect instead
    /// (each draw's fullest capture so far, every triangle with a sound vertex: the game fades a fall in by drawing more
    /// of a draw) and moves the water itself, on its own
    /// clock, so nothing steps at the game's 30 Hz and nothing flashes.
    /// <para>For the look, which keeps the game's texture, it also measures how fast each sheet's UVs scroll: the
    /// median change of each vertex's UV between captures two updates apart (so a sheet that swaps two states every
    /// update still reads its true scroll), wrapped to the nearest whole tile.</para>
    /// </summary>
    internal sealed class FallingWaterShapes
    {
        internal sealed class Shape
        {
            /// <summary>The draw slot: the effect id and the draw's place among that effect's draws (<c>bsil05-fp0#2</c>).</summary>
            public string Id = "";
            /// <summary>The effect id (<c>bsil05-fp0</c>).</summary>
            public string Effect = "";
            public FallingWaterRules.Part Part;
            public string Texture = "";
            /// <summary>The game's texture for this draw once loaded (the look samples it), and how the game blends it:
            /// 0 by alpha, 1 added by alpha, 2 added; its colour form (ClassicEffect's _Form).</summary>
            public Texture? TextureObject;
            public float Blend, Form;
            /// <summary>The game's texture address modes for this draw (ClassicEffect's _AddressU/_AddressV: 1 wrap,
            /// 2 mirror, more clamp).</summary>
            public int AddressU = 1, AddressV = 1;
            public readonly List<Vector3> Positions;
            public readonly List<Vector2> Uvs;
            public readonly List<Color> Colours;
            public readonly List<int> Triangles;
            /// <summary>UV change an update (the look's scroll), and how many measures went into it.</summary>
            public Vector2 Velocity;
            public int Measures;
            /// <summary>Captures seen, the last update seen.</summary>
            public int Seen;
            public long LastSeen;
            public Bounds Box;
            /// <summary>For the checks: the last capture's draws and triangles, and those left out (an index out of the
            /// draw, a vertex unset or out of reach).</summary>
            public int Draws, Offered, OutOfRange, Unsound;
            /// <summary>The mean vertex alpha over the triangles' vertices (how strongly the game draws it).</summary>
            public float Strength;
            /// <summary>
            /// Strips and splashes are flipbooks: a frame of picture and place each update, some updates nothing. The
            /// look keeps the last <see cref="LoopFrames"/> captures (<see cref="Loop"/>, oldest dropped; an update
            /// that drew nothing keeps an empty frame) and draws each at <c>1/LoopFrames</c>: for the game's added
            /// light, its mean picture over the loop, which holds still instead of stepping.
            /// </summary>
            public readonly List<Shape> Loop;
            public int LoopFilled;
            public long LastLoopUpdate = -1;
            public Shape(int vertCap = 0, int triCap = 0, int loopCap = 0)
            {
                Positions = new List<Vector3>(vertCap);
                Uvs = new List<Vector2>(vertCap);
                Colours = new List<Color>(vertCap);
                Triangles = new List<int>(triCap);
                Loop = new List<Shape>(loopCap);
            }
            internal void Clear()
            {
                Positions.Clear(); Uvs.Clear(); Colours.Clear(); Triangles.Clear(); Texture = ""; TextureObject = null;
                Blend = Form = 0; AddressU = AddressV = 1; LoopFilled = 0; LastLoopUpdate = -1;
            }
        }

        /// <summary>A capture as full must be this much stronger (vertex alpha) to take over: no rebuild for a flicker.</summary>
        internal const float StrongerBy = 1.05f;

        /// <summary>
        /// A flipbook's loop: as many captures as its longest cycle seen at Besaid (4 to 8 updates, with the updates
        /// that draw nothing), so the mean over them is the game's mean.
        /// </summary>
        internal const int LoopFrames = 8;
        /// <summary>The loop is rebuilt once more after this many captures (its steady cycle).</summary>
        internal const int SettledAfter = 4 * LoopFrames;

        /// <summary>
        /// Takes a flipbook's capture this update into its loop (<paramref name="staged"/> may have no triangles: the
        /// game drew nothing). Whether the loop was still filling (the look is rebuilt); once full, the oldest frame
        /// is replaced in place and nothing is rebuilt, so the picture holds still.
        /// </summary>
        internal bool AddToLoop(Shape kept, Shape staged)
        {
            if (kept.LoopFilled >= SettledAfter) return false;
            bool filling = kept.Loop.Count < LoopFrames;
            Shape frame;
            if (filling)
            {
                frame = TakeLoop();
                kept.Loop.Add(frame);
            }
            else
            {
                frame = kept.Loop[kept.LoopFilled % LoopFrames];
                frame.Clear();
            }
            CopyGeometry(staged, frame);
            kept.LoopFilled++;
            // the first frames may be the effect starting (or a capture between rooms): once the loop has turned over
            // a few times it is the effect's steady cycle, drawn from then on
            return filling || kept.LoopFilled == SettledAfter;
        }

        private static void CopyList<T>(List<T> src, List<T> dst)
        {
            int n = src.Count;
            if (n == 0) return;
            int need = dst.Count + n;
            if (dst.Capacity < need) dst.Capacity = EffectDrawView.NextCapacity(dst.Capacity, need);
            for (int i = 0; i < n; i++) dst.Add(src[i]);
        }

        private static void CopyGeometry(Shape src, Shape dst)
        {
            CopyList(src.Positions, dst.Positions);
            CopyList(src.Uvs, dst.Uvs);
            CopyList(src.Colours, dst.Colours);
            CopyList(src.Triangles, dst.Triangles);
        }

        /// <summary>A vertex's colour must grow this much for the look to be rebuilt (it settles within a cycle).</summary>
        internal const float EnvelopeStep = .02f;

        /// <summary>
        /// Raises each of <paramref name="kept"/>'s vertex colours to <paramref name="staged"/>'s where that is stronger
        /// (the same draw laid out the same: as many vertices). Whether any grew by <see cref="EnvelopeStep"/>.
        /// </summary>
        internal static bool Envelope(Shape kept, Shape staged)
        {
            if (kept.Colours.Count != staged.Colours.Count) return false;
            bool grew = false;
            for (int i = 0; i < kept.Colours.Count; i++)
            {
                Color k = kept.Colours[i], s = staged.Colours[i];
                if (EffectDrawView.Unset(s) || s.a <= k.a) continue;
                if (s.a - k.a >= EnvelopeStep) grew = true;
                kept.Colours[i] = new Color(Mathf.Max(k.r, s.r), Mathf.Max(k.g, s.g), Mathf.Max(k.b, s.b), s.a);
            }
            if (grew) kept.Strength = StrengthOf(kept);
            return grew;
        }

        /// <summary>The mean alpha of the vertices the shape's triangles use.</summary>
        internal static float StrengthOf(Shape s)
        {
            if (s.Triangles.Count == 0) return 0;
            double sum = 0;
            foreach (int i in s.Triangles) sum += s.Colours[i].a;
            return (float)(sum / s.Triangles.Count);
        }

        /// <summary>A shape the game stopped drawing this many updates ago is dropped.</summary>
        internal const int DropAfter = 20;
        /// <summary>UVs beyond this are the game's unset values, not a place on the texture (shared with <see cref="EffectDrawView.UvLimit"/>).</summary>
        internal const float UvLimit = EffectDrawView.UvLimit;
        internal const int MeasuresKept = 30;

        private static readonly Shape EmptyFrame = new Shape();
        private readonly Dictionary<string, Shape> _shapes = new(16, StringComparer.Ordinal);
        private readonly Dictionary<string, Shape> _staging = new(16, StringComparer.Ordinal);
        private readonly Stack<Shape> _pool = new(16);
        private readonly Stack<Shape> _loopPool = new(64);
        // the raw UVs of each id over the last captures (update, uvs), for the scroll measure
        private readonly Dictionary<string, List<(long Update, Vector2[] Uvs, int Count)>> _history = new(16, StringComparer.Ordinal);
        private readonly Stack<List<(long Update, Vector2[] Uvs, int Count)>> _historyPool = new(16);
        private readonly List<Vector2[]> _uvPool = new(48);
        private readonly Stack<List<Vector2>> _rawUvPool = new(16);
        private readonly List<float> _dx = new(256), _dy = new(256);
        private readonly Dictionary<string, List<Vector2>> _rawUvs = new(16, StringComparer.Ordinal);
        private readonly Dictionary<string, int> _nth = new(16, StringComparer.Ordinal);
        // each effect's draw slot ids (effect#0, effect#1, ...), made once: no new string a draw an update
        private readonly Dictionary<string, List<string>> _slotIds = new(16, StringComparer.Ordinal);
        private readonly List<string> _gone = new(16);
        private string? _level;
        private long _update = -1;

        internal FallingWaterShapes()
        {
            for (int i = 0; i < 16; i++) _pool.Push(new Shape(256, 384, LoopFrames));
            for (int i = 0; i < 64; i++) _loopPool.Push(new Shape(256, 384, 0));
            for (int i = 0; i < 8; i++) _historyPool.Push(new List<(long, Vector2[], int)>(3));
            for (int i = 0; i < 8; i++) _rawUvPool.Push(new List<Vector2>(256));
            for (int i = 0; i < 24; i++) _uvPool.Add(new Vector2[256]);
        }

        /// <summary>Bumps when a shape is added, chosen again or dropped (the look rebuilds its meshes).</summary>
        internal int Revision { get; private set; }
        internal string? Level => _level;
        internal IReadOnlyCollection<Shape> All => _shapes.Values;
        internal int Count => _shapes.Count;

        internal void Clear()
        {
            if (_shapes.Count != 0) Revision++;
            foreach (var s in _shapes.Values) Recycle(s);
            foreach (var s in _staging.Values) Recycle(s);
            foreach (var h in _history.Values)
            {
                for (int i = 0; i < h.Count; i++) _uvPool.Add(h[i].Uvs);
                h.Clear();
                _historyPool.Push(h);
            }
            foreach (var raw in _rawUvs.Values) { raw.Clear(); _rawUvPool.Push(raw); }
            _shapes.Clear(); _staging.Clear(); _history.Clear(); _rawUvs.Clear();
            _level = null;
            _update = -1;
        }

        private void Recycle(Shape s)
        {
            for (int i = 0; i < s.Loop.Count; i++) RecycleLoop(s.Loop[i]);
            s.Loop.Clear();
            s.Clear(); s.Seen = 0; s.Measures = 0; s.Velocity = default; _pool.Push(s);
        }
        private void RecycleLoop(Shape f)
        {
            f.Clear(); f.Seen = 0; f.Measures = 0; f.Velocity = default; _loopPool.Push(f);
        }
        private Shape Take() => _pool.Count > 0 ? _pool.Pop() : new Shape(256, 384, LoopFrames);
        private Shape TakeLoop() => _loopPool.Count > 0 ? _loopPool.Pop() : new Shape(256, 384, 0);

        private Vector2[] TakeUv(int needed)
        {
            for (int i = _uvPool.Count - 1; i >= 0; i--)
            {
                var arr = _uvPool[i];
                if (arr.Length >= needed)
                {
                    int last = _uvPool.Count - 1;
                    _uvPool[i] = _uvPool[last];
                    _uvPool.RemoveAt(last);
                    return arr;
                }
            }
            return new Vector2[EffectDrawView.NextCapacity(0, needed)];
        }

        private void RecycleHistory(string id)
        {
            if (!_history.TryGetValue(id, out var h)) return;
            for (int i = 0; i < h.Count; i++) _uvPool.Add(h[i].Uvs);
            h.Clear();
            _historyPool.Push(h);
            _history.Remove(id);
        }

        /// <summary>A capture's draws are about to be gone through (<c>EffectDrawView.Build</c>; the same capture may come again).</summary>
        internal void Begin(string? level, long update)
        {
            if (level != _level) { Clear(); _level = level; }
            _update = update;
            foreach (var s in _staging.Values) Recycle(s);
            _staging.Clear();
            foreach (var l in _rawUvs.Values) l.Clear();
            _nth.Clear();
        }

        /// <summary>One of the capture's draws of a listed fall: its sound triangles are added to the id's staging shape.</summary>
        internal void Note(string effect, FallingWaterRules.Part part, EffectDrawView.Frame capture, EffectDrawView.Draw d,
            Texture? texture, float blend, float form)
        {
            string id = SlotId(effect);
            if (!_staging.TryGetValue(id, out var s))
            {
                s = Take(); s.Id = id; s.Effect = effect; s.Part = part; s.Blend = blend; s.Form = form; _staging[id] = s;
                s.AddressU = d.AddressU; s.AddressV = d.AddressV;
                s.Draws = s.Offered = s.OutOfRange = s.Unsound = 0;
            }
            s.Draws++;
            if (s.Texture.Length == 0 && d.Texture is { Length: > 0 } t) s.Texture = t;
            if (s.TextureObject == null && texture != null) s.TextureObject = texture;
            int visible = d.VisibleVertices;
            int end = Math.Min(d.First + visible, capture.VertexCount);
            if (part == FallingWaterRules.Part.Sheet && (!_shapes.TryGetValue(id, out var existing) || existing.Measures < MeasuresKept))
            {
                if (!_rawUvs.TryGetValue(id, out var raw))
                    _rawUvs[id] = raw = _rawUvPool.Count > 0 ? _rawUvPool.Pop() : new List<Vector2>(256);
                for (int k = d.First; k < end; k++) raw.Add(capture.Uvs[k]);
            }
            if (d.LineList) return;
            int baseIndex = s.Positions.Count;
            for (int k = d.First; k < end; k++)
            {
                s.Positions.Add(capture.Positions[k]); s.Uvs.Add(capture.Uvs[k]); s.Colours.Add(capture.Colours[k]);
            }
            for (int k = 0; k + 2 < d.IndexCount; k += 3)
            {
                int a = capture.Indices[d.IndexFirst + k], b = capture.Indices[d.IndexFirst + k + 1], c = capture.Indices[d.IndexFirst + k + 2];
                s.Offered++;
                if (a >= visible || b >= visible || c >= visible || a == b || b == c || a == c) { s.OutOfRange++; continue; }
                if (!Sound(capture, d.First + a) || !Sound(capture, d.First + b) || !Sound(capture, d.First + c)) { s.Unsound++; continue; }
                s.Triangles.Add(baseIndex + a); s.Triangles.Add(baseIndex + b); s.Triangles.Add(baseIndex + c);
            }
        }

        /// <summary>This capture's next draw slot of <paramref name="effect"/> (<c>bsil05-fp0#2</c>: its third draw).</summary>
        private string SlotId(string effect)
        {
            _nth.TryGetValue(effect, out int n);
            _nth[effect] = n + 1;
            if (!_slotIds.TryGetValue(effect, out var ids)) _slotIds[effect] = ids = new List<string>();
            while (ids.Count <= n) ids.Add(effect + "#" + ids.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return ids[n];
        }

        private static bool Sound(EffectDrawView.Frame capture, int i)
        {
            if (i >= capture.VertexCount) return false;
            return EffectDrawView.Blendable(capture.Positions[i], capture.Colours[i]) && EffectDrawView.UvSet(capture.Uvs[i]);
        }

        /// <summary>The capture's draws are done: each id's staging shape is kept when it is the first or a fuller one.</summary>
        internal void End()
        {
            foreach (var kv in _staging)
            {
                var staged = kv.Value;
                Measure(kv.Key, staged);
                _shapes.TryGetValue(kv.Key, out var kept);
                staged.Strength = StrengthOf(staged);
                // a flipbook: every update goes into its loop, the empty ones too (the look draws the loop)
                if (kept != null && kept.LastLoopUpdate != _update && staged.Part != FallingWaterRules.Part.Sheet)
                {
                    kept.LastLoopUpdate = _update;
                    if (AddToLoop(kept, staged)) Revision++;
                }
                if (staged.Triangles.Count == 0) continue;
                // a texture still loading when the shape was kept: it is drawn once it is there
                if (kept != null && kept.TextureObject == null && staged.TextureObject != null) { kept.TextureObject = staged.TextureObject; Revision++; }
                if (kept != null && kept.LastSeen == _update) continue; // the same capture again
                // the game moves a band of strength down a sheet through its vertices' colours: the look keeps each
                // vertex at the strongest it has been (a draw laid out the same), so the whole fall shows, still
                // (sheets only: the strips and splashes are flipbooks the game fades on purpose)
                if (kept != null && staged.Part == FallingWaterRules.Part.Sheet && staged.Triangles.Count <= kept.Triangles.Count
                    && Envelope(kept, staged)) Revision++;
                // a fuller capture takes over at any time (the game fades a fall in by drawing more of it: the
                // battle's second sheet draws 6 triangles, then 58; and by its vertices' alpha: the field's stream);
                // one as full is never taken again (no rebuild)
                if (kept == null || staged.Triangles.Count > kept.Triangles.Count
                    || staged.Triangles.Count == kept.Triangles.Count && staged.Strength > kept.Strength * StrongerBy + .002f)
                {
                    bool isNew = kept == null;
                    if (isNew)
                    {
                        kept = Take();
                        kept.Id = staged.Id; kept.Effect = staged.Effect; kept.Part = staged.Part;
                        _shapes[kv.Key] = kept;
                    }
                    else
                    {
                        kept!.Positions.Clear(); kept.Uvs.Clear(); kept.Colours.Clear(); kept.Triangles.Clear();
                    }
                    kept.Texture = staged.Texture;
                    kept.TextureObject = staged.TextureObject != null ? staged.TextureObject : kept.TextureObject;
                    kept.Blend = staged.Blend; kept.Form = staged.Form; kept.Strength = staged.Strength;
                    kept.AddressU = staged.AddressU; kept.AddressV = staged.AddressV;
                    kept.Draws = staged.Draws; kept.Offered = staged.Offered; kept.OutOfRange = staged.OutOfRange; kept.Unsound = staged.Unsound;
                    CopyGeometry(staged, kept);
                    if (isNew && kept.Part != FallingWaterRules.Part.Sheet) { AddToLoop(kept, staged); kept.LastLoopUpdate = _update; }
                    kept.Box = Box(kept);
                    Revision++;
                }
                kept.Seen++;
                kept.LastSeen = _update;
            }
            // Lane B142 (water-3): flipbooks (strips and splashes) that drew nothing on this update were absent from
            // _staging; push an empty frame into their loop so their time-averaged brightness matches the game's duty
            // cycle instead of packing only active frames into LoopFrames.
            foreach (var kv in _shapes)
            {
                var kept = kv.Value;
                if (kept.Part == FallingWaterRules.Part.Sheet || _staging.ContainsKey(kv.Key) || kept.LastLoopUpdate == _update)
                    continue;
                kept.LastLoopUpdate = _update;
                if (AddToLoop(kept, EmptyFrame)) Revision++;
            }
            // the game stopped drawing a fall (a script, a cut): it goes
            _gone.Clear();
            foreach (var kv in _shapes)
                if (_update - kv.Value.LastSeen > DropAfter || _update < kv.Value.LastSeen) _gone.Add(kv.Key);
            for (int i = 0; i < _gone.Count; i++)
            {
                string id = _gone[i];
                Recycle(_shapes[id]); _shapes.Remove(id); RecycleHistory(id); Revision++;
            }
        }

        private static Bounds Box(Shape s)
        {
            var box = new Bounds(s.Positions[s.Triangles[0]], Vector3.zero);
            foreach (int i in s.Triangles) box.Encapsulate(s.Positions[i]);
            return box;
        }

        /// <summary>The UV scroll of an id's sheet: against the capture two updates before, when it has as many vertices.</summary>
        private void Measure(string id, Shape staged)
        {
            if (staged.Part != FallingWaterRules.Part.Sheet) return;
            if (_shapes.TryGetValue(id, out var kept) && kept.Measures >= MeasuresKept) { RecycleHistory(id); return; }
            if (!_rawUvs.TryGetValue(id, out var raw) || raw.Count == 0) return;
            if (!_history.TryGetValue(id, out var h))
                _history[id] = h = _historyPool.Count > 0 ? _historyPool.Pop() : new List<(long, Vector2[], int)>(3);
            if (h.Count > 0 && h[h.Count - 1].Update == _update) return;
            if (kept != null && kept.Measures < MeasuresKept)
                foreach (var (u, uvs, n) in h)
                {
                    if (u != _update - 2 || n != raw.Count) continue;
                    if (ScrollOf(uvs, raw, _dx, _dy) is { } step)
                    {
                        kept.Velocity = (kept.Velocity * kept.Measures + step / 2) / (kept.Measures + 1);
                        kept.Measures++;
                    }
                }
            if (kept != null && kept.Measures >= MeasuresKept) { RecycleHistory(id); return; }
            // keep the last three captures' UVs, reusing the oldest array (or a pooled one)
            Vector2[] keep;
            if (h.Count >= 3) { keep = h[0].Uvs; h.RemoveAt(0); }
            else keep = TakeUv(raw.Count);
            if (keep.Length < raw.Count) { _uvPool.Add(keep); keep = TakeUv(raw.Count); }
            raw.CopyTo(keep);
            h.Add((_update, keep, raw.Count));
        }

        /// <summary>
        /// The median change of a vertex's UV from <paramref name="before"/> to <paramref name="now"/>, each change wrapped
        /// to the nearest whole tile (the game wraps a vertex's UV by whole tiles now and then); null with no sound pair.
        /// </summary>
        internal static Vector2? ScrollOf(IReadOnlyList<Vector2> before, IReadOnlyList<Vector2> now, List<float> dx, List<float> dy)
        {
            dx.Clear(); dy.Clear();
            int n = Math.Min(before.Count, now.Count);
            for (int i = 0; i < n; i++)
            {
                Vector2 a = before[i], b = now[i];
                if (!EffectDrawView.UvSet(a) || !EffectDrawView.UvSet(b)) continue;
                float x = b.x - a.x, y = b.y - a.y;
                dx.Add(x - Mathf.Round(x)); dy.Add(y - Mathf.Round(y));
            }
            if (dx.Count == 0) return null;
            SortFloats(dx); SortFloats(dy);
            return new Vector2(dx[dx.Count / 2], dy[dy.Count / 2]);
        }

        // In-place O(n log n) heapsort: Unity Mono's List<float>.Sort() allocates 144 B/call via Comparison<T>.
        private static void SortFloats(List<float> a)
        {
            int n = a.Count;
            if (n <= 1) return;
            for (int start = (n >> 1) - 1; start >= 0; start--) SiftDown(a, start, n);
            for (int end = n - 1; end > 0; end--)
            {
                float tmp = a[0]; a[0] = a[end]; a[end] = tmp;
                SiftDown(a, 0, end);
            }
        }

        private static void SiftDown(List<float> a, int root, int end)
        {
            while (true)
            {
                int child = (root << 1) + 1;
                if (child >= end) return;
                int swap = root;
                if (a[swap] < a[child]) swap = child;
                if (child + 1 < end && a[swap] < a[child + 1]) swap = child + 1;
                if (swap == root) return;
                float tmp = a[root]; a[root] = a[swap]; a[swap] = tmp;
                root = swap;
            }
        }

        /// <summary>
        /// The horizontal axis a shape spreads along (its points' main direction over the ground), for the look's streaks
        /// across the fall.
        /// </summary>
        internal static Vector2 AcrossAxis(IReadOnlyList<Vector3> points, IReadOnlyList<int> used)
        {
            if (used.Count == 0) return Vector2.right;
            double cx = 0, cz = 0;
            foreach (int i in used) { cx += points[i].x; cz += points[i].z; }
            cx /= used.Count; cz /= used.Count;
            double xx = 0, xz = 0, zz = 0;
            foreach (int i in used)
            {
                double x = points[i].x - cx, z = points[i].z - cz;
                xx += x * x; xz += x * z; zz += z * z;
            }
            if (xx + zz < 1e-6) return Vector2.right;
            double angle = .5 * Math.Atan2(2 * xz, xx - zz);
            return new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
        }
    }
}
