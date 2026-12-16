// FFXU (lane B27, game-frames): an effect's geometry moved between the game's updates instead of in steps.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// The effects come from the game once an update, as finished vertices (no particle or emitter state), so they move
    /// in steps: at 30 Hz at 1× (13 updates a second in Baaj, lane B36), in bursts above 1×. This blends a capture's positions and colours from the capture shown
    /// before it, draw by draw, where the two draws are the same one: the same instance key, the n-th draw of that key,
    /// the same vertex count and the same texture. A draw with no match (just started, or its vertex count changed) is
    /// drawn as the game has it. UVs are never blended: a texture frame is the game's own (an atlas cell), and a mix of
    /// two would show neither. The capture itself is left as it is; the blend writes its own arrays.
    /// </summary>
    internal sealed class EffectBlend
    {
        internal readonly struct KeptDraw
        {
            public readonly ulong Key;
            public readonly int Nth, First, Vertices;
            public readonly string Texture;
            public KeptDraw(ulong key, int nth, int first, int vertices, string texture)
            { Key = key; Nth = nth; First = first; Vertices = vertices; Texture = texture; }
        }

        /// <summary>Captures further apart than this many updates are not blended.</summary>
        internal const uint MostApart = 4;

        // the last capture shown, copied (the view decodes the next one into the same arrays)
        private Vector3[] _keptPositions = new Vector3[EffectDrawView.InitialVertices];
        private Color[] _keptColours = new Color[EffectDrawView.InitialVertices];
        private readonly List<KeptDraw> _keptDraws = new(256);
        private uint _keptUpdate;
        private bool _hasKept;
        // the capture this one is blended from (the kept one, set aside when a new capture is shown)
        private Vector3[] _fromPositions = new Vector3[EffectDrawView.InitialVertices];
        private Color[] _fromColours = new Color[EffectDrawView.InitialVertices];
        // lane B76: the kept and the blended-from capture's vertex flags (EffectDrawView.Frame.VertexFlags), taken
        // with their positions: whether a vertex may be blended from is known without testing it again
        private byte[] _keptFlags = new byte[EffectDrawView.InitialVertices], _fromFlags = new byte[EffectDrawView.InitialVertices];

        /// <summary>The blended vertices this frame (valid while <see cref="Blending"/>; lazily grown by CPU <see cref="Blend"/> only).</summary>
        internal Vector3[] Positions = Array.Empty<Vector3>();
        internal Color[] Colours = Array.Empty<Color>();

        /// <summary>For each draw of the shown capture, the first vertex of its match in the one before (-1: none).</summary>
        private int[] _match = new int[256];
        private int _draws, _vertices;
        private readonly Dictionary<(ulong, int), int> _at = new(256);
        private readonly Dictionary<ulong, int> _nth = new(256);

        /// <summary>Draws of the shown capture with a match in the one before.</summary>
        internal int Matched { get; private set; }
        /// <summary>Whether the shown capture is blended (one shown a few updates before it, and some draw matched).</summary>
        internal bool Blending { get; private set; }

        /// <summary>Whether a capture is kept to blend the next one from.</summary>
        internal bool Kept => _hasKept;

        /// <summary>
        /// The blend stops (back at 1×, or switched off): forgets the capture shown. True when the shown capture was
        /// blended, so what is drawn is a blended moment and must be drawn again as the game has it.
        /// </summary>
        internal bool Stop()
        {
            bool was = Blending;
            Reset();
            return was;
        }

        /// <summary>Forgets the capture shown (a new room, or the speed back at 1×): the next one is not blended.</summary>
        internal void Reset() { _hasKept = false; Blending = false; Matched = 0; }

        /// <summary>
        /// A new capture is shown: its draws are matched to the one shown before, which it then replaces. A particle of
        /// a matched draw (its four vertices, or the whole draw where it is not made of quads) any of whose vertices
        /// moved more than <paramref name="warp"/> since (a particle the game respawned in the same draw, a teleport) is
        /// drawn as the game has it: lane B36, no smear across a jump (see <see cref="Group"/>).
        /// </summary>
        internal void Begin(EffectDrawView.Frame now, bool blend, float warp = float.PositiveInfinity)
        {
            // not blended (switched off, or 1× with --no-smooth-3d): nothing is kept either (no copy of every capture),
            // so the first blended capture starts afresh
            if (!blend) { Reset(); return; }
            Blending = false; Matched = 0;
            _warp2 = float.IsPositiveInfinity(warp) ? float.PositiveInfinity : warp * warp;
            _draws = now.Draws.Count; _vertices = now.VertexCount;
            EffectDrawView.Grow(ref _match, _draws);
            if (_hasKept && now.Update > _keptUpdate && now.Update - _keptUpdate <= MostApart)
            {
                Matched = Match(_keptDraws, now.Draws, _match, _at, _nth);
                Blending = Matched > 0;
            }
            if (Blending)
            {
                // the kept vertices become this blend's start; the other buffers take the new capture's copy
                (_fromPositions, _keptPositions) = (_keptPositions, _fromPositions);
                (_fromColours, _keptColours) = (_keptColours, _fromColours);
                (_fromFlags, _keptFlags) = (_keptFlags, _fromFlags);
            }
            EffectDrawView.Grow(ref _keptPositions, _vertices); EffectDrawView.Grow(ref _keptColours, _vertices);
            EffectDrawView.Grow(ref _keptFlags, _vertices);
            Array.Copy(now.Positions, _keptPositions, _vertices);
            Array.Copy(now.Colours, _keptColours, _vertices);
            Array.Copy(now.VertexFlags(), _keptFlags, _vertices);
            _keptDraws.Clear(); _nth.Clear();
            foreach (var d in now.Draws)
            {
                _nth.TryGetValue(d.Key, out int n); _nth[d.Key] = n + 1;
                _keptDraws.Add(new KeptDraw(d.Key, n, d.First, d.Vertices, d.Texture ?? ""));
            }
            _keptUpdate = now.Update; _hasKept = true;
            // lane B261: withhold any slots held back by GrowthHold on this capture right when it is kept
            GrowthHold.WithholdHeld(now.Draws, _keptPositions, _keptFlags);
            // lane B479: nor from a vertex no primitive Build draws uses (kami04's mist rows, left over until written)
            UnwrittenWithheld = GrowthHold.WithholdUndrawn(now, _keptPositions, _keptFlags);
        }

        /// <summary>Lane B479: how many vertices of the last kept capture were withheld as undrawn (census).</summary>
        internal int UnwrittenWithheld { get; private set; }

        /// <summary>
        /// Lane B248 review / B261: vertices <paramref name="first"/>.. (<paramref name="count"/> of them) of the capture just
        /// kept were held back (<see cref="GrowthHold"/>: slots the game had not written yet), so the next capture never
        /// blends from them: they start at their own place and colour. Without this the next capture, the same size,
        /// matched and blended its new slots in from the stale colours for one more frame of bars.
        /// </summary>
        internal void Withhold(int first, int count)
        {
            if (!_hasKept) return;
            GrowthHold.Withhold(_keptPositions, _keptFlags, first, count);
        }

        /// <summary>Lane B261: withholds every draw's held tail slots in the kept capture (used when <see cref="GrowthHold.Apply"/> runs after <see cref="Begin"/>).</summary>
        internal void WithholdHeld(List<EffectDrawView.Draw> draws)
        {
            if (!_hasKept) return;
            GrowthHold.WithholdHeld(draws, _keptPositions, _keptFlags);
        }

        /// <summary>
        /// Matches the draws of <paramref name="now"/> to those of <paramref name="before"/>: the n-th draw of a key to
        /// the n-th of the same key, when both have the same vertex count and texture (a key of 0 never matches). Writes
        /// each draw's match's first vertex (-1: none) and returns how many matched.
        /// </summary>
        internal static int Match(List<KeptDraw> before, List<EffectDrawView.Draw> now, int[] match,
            Dictionary<(ulong, int), int> at, Dictionary<ulong, int> nth)
        {
            at.Clear(); nth.Clear();
            for (int i = 0; i < before.Count; i++) at[(before[i].Key, before[i].Nth)] = i;
            int matched = 0;
            for (int i = 0; i < now.Count; i++)
            {
                var d = now[i];
                nth.TryGetValue(d.Key, out int n); nth[d.Key] = n + 1;
                match[i] = -1;
                if (d.Key == 0 || !at.TryGetValue((d.Key, n), out int j)) continue;
                var b = before[j];
                if (b.Vertices != d.Vertices || b.Texture != (d.Texture ?? "")) continue;
                match[i] = b.First;
                matched++;
            }
            return matched;
        }

        // lane B36: the warp limit squared, set by Begin (infinite: no limit)
        private float _warp2 = float.PositiveInfinity;

        /// <summary>
        /// Lane B36 / B383: the vertices that blend or not together under the warp limit. A draw made of quads (4
        /// vertices and 6 indices per quad, or a synthetic unindexed test draw whose count is a multiple of 4) is
        /// checked a quad at a time so one respawned particle does not smear while the others still move. Any other
        /// draw (a triangle mesh such as Shiva's 384-vert crystals or Anima's 768-vert DTT rings, or Baaj's 63-vert
        /// rocks) is one whole group so 3-vertex triangles are never split across 4-vertex boundaries.
        /// </summary>
        internal static int Group(int vertices) => vertices % 4 == 0 ? 4 : Math.Max(vertices, 1);

        internal static int Group(in EffectDrawView.Draw d) =>
            !d.LineList && d.Vertices > 0 && d.Vertices % 4 == 0
            && (d.IndexCount == 0 || d.Vertices * 3 == d.IndexCount * 2)
                ? 4
                : Math.Max(d.Vertices, 1);

        /// <summary>
        /// Lane B383: detects compacted / re-sorted triangle streams (Shiva's backface-culled ice crystals, Anima's
        /// floor/DTT meshes, Yojimbo's portal waves) where vertex slot <c>k</c> holds different triangles on consecutive
        /// updates. Because vertex jumps stay within the mesh's diameter (10-40 units &lt; WarpDistance), naive per-vertex
        /// lerping tears every triangle apart. Checks triangle coherence in-place with zero allocations.
        /// </summary>
        internal static bool TrianglesScrambled(EffectDrawView.Frame now, in EffectDrawView.Draw d,
            Vector3[] fromPositions, Color[] fromColours, int from, byte[] fromFlags, int need, bool useFlags)
        {
            if (d.LineList || d.IndexCount < 3) return false;
            int visible = d.VisibleVertices;
            if (visible < 3) return false;
            var indices = now.Indices;
            var positions = now.Positions;
            int first = d.First;
            int end = Math.Min(d.IndexFirst + d.IndexCount, indices.Length) - 3;
            int fromLimit = Math.Min(fromPositions.Length, useFlags ? fromFlags.Length : fromColours.Length);
            int bad = 0;
            for (int k = d.IndexFirst; k <= end; k += 3)
            {
                int ia = indices[k], ib = indices[k + 1], ic = indices[k + 2];
                if ((uint)ia >= (uint)visible || (uint)ib >= (uint)visible || (uint)ic >= (uint)visible) continue;
                if (ia == ib || ib == ic || ia == ic) continue;
                int fa = from + ia, fb = from + ib, fc = from + ic;
                if (fa >= fromLimit || fb >= fromLimit || fc >= fromLimit) continue;
                if (useFlags)
                {
                    if ((fromFlags[fa] & need) != need || (fromFlags[fb] & need) != need || (fromFlags[fc] & need) != need)
                        continue;
                }
                else if (!EffectDrawView.Blendable(fromPositions[fa], fromColours[fa])
                    || !EffectDrawView.Blendable(fromPositions[fb], fromColours[fb])
                    || !EffectDrawView.Blendable(fromPositions[fc], fromColours[fc]))
                {
                    continue;
                }
                ref readonly var pa = ref positions[first + ia];
                ref readonly var pb = ref positions[first + ib];
                ref readonly var pc = ref positions[first + ic];
                ref readonly var qa = ref fromPositions[fa];
                ref readonly var qb = ref fromPositions[fb];
                ref readonly var qc = ref fromPositions[fc];
                float eNow2 = MaxEdgeSq(pa, pb, pc);
                float eFrom2 = MaxEdgeSq(qa, qb, qc);
                if (eNow2 < 1e-6f && eFrom2 < 1e-6f) continue;
                // A visible triangle (> 1 unit wide) emerging from a collapsed zero-area tail slot: repacked stream.
                if (eFrom2 < 1e-6f && eNow2 > 1f) return true;
                float dax = pa.x - qa.x, day = pa.y - qa.y, daz = pa.z - qa.z;
                float dbx = pb.x - qb.x, dby = pb.y - qb.y, dbz = pb.z - qb.z;
                float dcx = pc.x - qc.x, dcy = pc.y - qc.y, dcz = pc.z - qc.z;
                float d01x = dax - dbx, d01y = day - dby, d01z = daz - dbz;
                float d12x = dbx - dcx, d12y = dby - dcy, d12z = dbz - dcz;
                float d20x = dcx - dax, d20y = dcy - day, d20z = dcz - daz;
                float dd2 = Math.Max(d01x * d01x + d01y * d01y + d01z * d01z,
                    Math.Max(d12x * d12x + d12y * d12y + d12z * d12z, d20x * d20x + d20y * d20y + d20z * d20z));
                float refEdge2 = Math.Max(eNow2, eFrom2);
                // Severe single-triangle tear (> 1.5x edge length and > 4 units): immediate reject.
                if (dd2 > Math.Max(16f, 2.25f * refEdge2)) return true;
                // Moderate incoherent deformation (> 0.75x edge length and > 2 units) on 2+ triangles: repacked stream.
                if (dd2 > Math.Max(4f, 0.5625f * refEdge2) && ++bad >= 2) return true;
            }
            return false;
        }

        private static float MaxEdgeSq(in Vector3 a, in Vector3 b, in Vector3 c)
        {
            float abx = b.x - a.x, aby = b.y - a.y, abz = b.z - a.z;
            float bcx = c.x - b.x, bcy = c.y - b.y, bcz = c.z - b.z;
            float cax = a.x - c.x, cay = a.y - c.y, caz = a.z - c.z;
            return Math.Max(abx * abx + aby * aby + abz * abz,
                Math.Max(bcx * bcx + bcy * bcy + bcz * bcz, cax * cax + cay * cay + caz * caz));
        }

        /// <summary>
        /// Lane B36: whether any vertex of the group at <paramref name="at"/> (in the shown capture; <paramref name="from"/>
        /// in the one before) moved further than the warp limit. A vertex not blended from (<see cref="EffectDrawView.Blendable"/>)
        /// does not count.
        /// </summary>
        private bool Jumped(EffectDrawView.Frame now, int from, int at, int count)
        {
            if (float.IsPositiveInfinity(_warp2)) return false;
            for (int k = 0; k < count; k++)
            {
                var p = _fromPositions[from + k];
                if (EffectDrawView.Blendable(p, _fromColours[from + k]) && (now.Positions[at + k] - p).sqrMagnitude > _warp2) return true;
            }
            return false;
        }

        /// <summary>The blend's start per vertex for the GPU (<see cref="Starts"/>): positions and colours.</summary>
        internal Vector3[] StartPositions = new Vector3[EffectDrawView.InitialVertices];
        internal Vector4[] StartColours = new Vector4[EffectDrawView.InitialVertices];

        /// <summary>
        /// Each vertex's blend start, for the shader to lerp from once a drawn frame (no upload between captures): a
        /// matched draw's vertex starts where the capture before had it (when that one can be blended from), every other
        /// vertex at its own place, so it does not move whatever the weight. <see cref="Blend"/> at weight t is exactly
        /// the lerp from these to the capture.
        /// </summary>
        internal void Starts(EffectDrawView.Frame now)
        {
            EffectDrawView.Grow(ref StartPositions, _vertices); EffectDrawView.Grow(ref StartColours, _vertices);
            Array.Copy(now.Positions, StartPositions, _vertices);
            // Color and Vector4 are the same four floats: one block copy, not a conversion per vertex
            MemoryMarshal.Cast<Color, Vector4>(now.Colours.AsSpan(0, _vertices)).CopyTo(StartColours);
            if (!Blending) return;
            // lane B76: the blended-from vertices' flags (taken by Begin) instead of Blendable per vertex, twice
            int need = EffectDrawView.BlendableFlags;
            var flags = _fromFlags;
            var fromPositions = _fromPositions; var fromColours = _fromColours;
            var startPositions = StartPositions; var startColours = StartColours;
            for (int i = 0; i < _draws && i < now.Draws.Count; i++)
            {
                int from = _match[i];
                if (from < 0) continue;
                var d = now.Draws[i];
                int group = Group(in d);
                if (!float.IsPositiveInfinity(_warp2) && group > 4
                    && TrianglesScrambled(now, in d, fromPositions, fromColours, from, flags, need, useFlags: true))
                    continue;
                for (int g = 0; g + group <= d.Vertices; g += group)
                {
                    if (Jumped(now, from + g, d.First + g, group, flags, need)) continue;
                    for (int k = g; k < g + group; k++)
                    {
                        if ((flags[from + k] & need) != need) continue;
                        startPositions[d.First + k] = fromPositions[from + k];
                        // Color to Vector4: the same four floats (Unity's conversion, written out)
                        ref readonly var c = ref fromColours[from + k];
                        ref var s = ref startColours[d.First + k];
                        s.x = c.r; s.y = c.g; s.z = c.b; s.w = c.a;
                    }
                }
            }
        }

        /// <summary>
        /// Lane B76, for the checks: <see cref="Starts"/> as it was before the lane (<see cref="EffectDrawView.Blendable"/>
        /// tested per vertex), into <paramref name="positions"/> and <paramref name="colours"/>.
        /// </summary>
        internal void StartsReference(EffectDrawView.Frame now, ref Vector3[] positions, ref Vector4[] colours)
        {
            EffectDrawView.Grow(ref positions, _vertices); EffectDrawView.Grow(ref colours, _vertices);
            Array.Copy(now.Positions, positions, _vertices);
            for (int i = 0; i < _vertices; i++) colours[i] = now.Colours[i];
            if (!Blending) return;
            for (int i = 0; i < _draws && i < now.Draws.Count; i++)
            {
                int from = _match[i];
                if (from < 0) continue;
                var d = now.Draws[i];
                int group = Group(in d);
                if (!float.IsPositiveInfinity(_warp2) && group > 4
                    && TrianglesScrambled(now, in d, _fromPositions, _fromColours, from, _fromFlags, 0, useFlags: false))
                    continue;
                for (int g = 0; g + group <= d.Vertices; g += group)
                {
                    if (Jumped(now, from + g, d.First + g, group)) continue;
                    for (int k = g; k < g + group; k++)
                    {
                        var p = _fromPositions[from + k];
                        var c = _fromColours[from + k];
                        if (!EffectDrawView.Blendable(p, c)) continue;
                        positions[d.First + k] = p;
                        colours[d.First + k] = c;
                    }
                }
            }
        }

        /// <summary>Lane B76, for the checks: the vertices this blend starts from (valid while <see cref="Blending"/>).</summary>
        internal int StartVertices => _vertices;

        /// <summary>Lane B76: <see cref="Jumped(EffectDrawView.Frame, int, int, int)"/> by the vertices' flags.</summary>
        private bool Jumped(EffectDrawView.Frame now, int from, int at, int count, byte[] flags, int need)
        {
            if (float.IsPositiveInfinity(_warp2)) return false;
            var positions = now.Positions; var fromPositions = _fromPositions;
            float warp2 = _warp2;
            for (int k = 0; k < count; k++)
            {
                if ((flags[from + k] & need) != need) continue;
                // (now - from).sqrMagnitude, written out: the same float operations in the same order
                ref readonly var a = ref positions[at + k];
                ref readonly var b = ref fromPositions[from + k];
                float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
                if (x * x + y * y + z * z > warp2) return true;
            }
            return false;
        }

        /// <summary>
        /// This frame's vertices: a matched draw's positions and colours <paramref name="t"/> of the way from the
        /// capture before to its own (1: the capture as it is), every other vertex as it is.
        /// </summary>
        internal void Blend(EffectDrawView.Frame now, float t)
        {
            if (!Blending) return;
            EffectDrawView.Grow(ref Positions, _vertices); EffectDrawView.Grow(ref Colours, _vertices);
            t = Mathf.Clamp01(t);
            Array.Copy(now.Positions, Positions, _vertices);
            Array.Copy(now.Colours, Colours, _vertices);
            for (int i = 0; i < _draws && i < now.Draws.Count; i++)
            {
                int from = _match[i];
                if (from < 0) continue;
                var d = now.Draws[i];
                int group = Group(in d);
                if (!float.IsPositiveInfinity(_warp2) && group > 4
                    && TrianglesScrambled(now, in d, _fromPositions, _fromColours, from, _fromFlags, 0, useFlags: false))
                    continue;
                for (int g = 0; g + group <= d.Vertices; g += group)
                {
                    // lane B36: a particle that jumped is drawn as the game has it (the same rule as Starts)
                    if (Jumped(now, from + g, d.First + g, group)) continue;
                    for (int k = g; k < g + group; k++)
                    {
                        // a vertex the capture before had unset (out of range, never drawn there) is not blended from:
                        // a mix with it would land far off, or be zeroed to the origin and stretch its triangles there
                        var p = _fromPositions[from + k];
                        var c = _fromColours[from + k];
                        if (!EffectDrawView.Blendable(p, c)) continue;
                        Positions[d.First + k] = Vector3.LerpUnclamped(p, now.Positions[d.First + k], t);
                        Colours[d.First + k] = Color.LerpUnclamped(c, now.Colours[d.First + k], t);
                    }
                }
            }
        }
    }
}
