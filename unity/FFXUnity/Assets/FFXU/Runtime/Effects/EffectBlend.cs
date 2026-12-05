// FFXU (lane B27, game-frames): an effect's geometry moved between the game's updates instead of in steps.
using System;
using System.Collections.Generic;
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
        private Vector3[] _keptPositions = new Vector3[1024];
        private Color[] _keptColours = new Color[1024];
        private readonly List<KeptDraw> _keptDraws = new(256);
        private uint _keptUpdate;
        private bool _hasKept;
        // the capture this one is blended from (the kept one, set aside when a new capture is shown)
        private Vector3[] _fromPositions = new Vector3[1024];
        private Color[] _fromColours = new Color[1024];

        /// <summary>The blended vertices this frame (valid while <see cref="Blending"/>).</summary>
        internal Vector3[] Positions = new Vector3[1024];
        internal Color[] Colours = new Color[1024];

        /// <summary>For each draw of the shown capture, the first vertex of its match in the one before (-1: none).</summary>
        private int[] _match = new int[256];
        private int _draws, _vertices;
        private readonly Dictionary<(ulong, int), int> _at = new();
        private readonly Dictionary<ulong, int> _nth = new();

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
        /// A new capture is shown: its draws are matched to the one shown before, which it then replaces. A matched draw
        /// whose middle moved more than <paramref name="warp"/> since (a draw the game reused for another particle, a
        /// teleport) is drawn as the game has it: lane B36, no smear across a jump.
        /// </summary>
        internal void Begin(EffectDrawView.Frame now, bool blend, float warp = float.PositiveInfinity)
        {
            // not blended (switched off, or 1× with --no-smooth-3d): nothing is kept either (no copy of every capture),
            // so the first blended capture starts afresh
            if (!blend) { Reset(); return; }
            Blending = false; Matched = 0;
            _draws = now.Draws.Count; _vertices = now.VertexCount;
            EffectDrawView.Grow(ref _match, _draws);
            if (_hasKept && now.Update > _keptUpdate && now.Update - _keptUpdate <= MostApart)
            {
                Matched = Match(_keptDraws, now.Draws, _match, _at, _nth);
                if (Matched > 0 && !float.IsPositiveInfinity(warp)) Matched -= Unwarp(_keptPositions, now, _match, warp);
                Blending = Matched > 0;
            }
            if (Blending)
            {
                // the kept vertices become this blend's start; the other buffers take the new capture's copy
                (_fromPositions, _keptPositions) = (_keptPositions, _fromPositions);
                (_fromColours, _keptColours) = (_keptColours, _fromColours);
                EffectDrawView.Grow(ref Positions, _vertices); EffectDrawView.Grow(ref Colours, _vertices);
            }
            EffectDrawView.Grow(ref _keptPositions, _vertices); EffectDrawView.Grow(ref _keptColours, _vertices);
            Array.Copy(now.Positions, _keptPositions, _vertices);
            Array.Copy(now.Colours, _keptColours, _vertices);
            _keptDraws.Clear(); _nth.Clear();
            foreach (var d in now.Draws)
            {
                _nth.TryGetValue(d.Key, out int n); _nth[d.Key] = n + 1;
                _keptDraws.Add(new KeptDraw(d.Key, n, d.First, d.Vertices, d.Texture ?? ""));
            }
            _keptUpdate = now.Update; _hasKept = true;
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

        /// <summary>
        /// Lane B36: un-matches each matched draw whose valid vertices' middle moved more than <paramref name="warp"/>
        /// between <paramref name="before"/> and <paramref name="now"/>; returns how many it un-matched.
        /// </summary>
        internal static int Unwarp(Vector3[] before, EffectDrawView.Frame now, int[] match, float warp)
        {
            int dropped = 0;
            float most = warp * warp;
            for (int i = 0; i < now.Draws.Count; i++)
            {
                int from = match[i];
                if (from < 0) continue;
                var d = now.Draws[i];
                Vector3 a = Vector3.zero, b = Vector3.zero;
                int n = 0;
                for (int k = 0; k < d.Vertices; k++)
                {
                    Vector3 p = before[from + k], q = now.Positions[d.First + k];
                    if (!EffectDrawView.ValidPoint(p) || !EffectDrawView.ValidPoint(q)) continue;
                    a += p; b += q; n++;
                }
                if (n == 0 || ((b - a) / n).sqrMagnitude <= most) continue;
                match[i] = -1;
                dropped++;
            }
            return dropped;
        }

        /// <summary>The blend's start per vertex for the GPU (<see cref="Starts"/>): positions and colours.</summary>
        internal Vector3[] StartPositions = new Vector3[1024];
        internal Vector4[] StartColours = new Vector4[1024];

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
            for (int v = 0; v < _vertices; v++) StartColours[v] = now.Colours[v];
            if (!Blending) return;
            for (int i = 0; i < _draws && i < now.Draws.Count; i++)
            {
                int from = _match[i];
                if (from < 0) continue;
                var d = now.Draws[i];
                for (int k = 0; k < d.Vertices; k++)
                {
                    var p = _fromPositions[from + k];
                    var c = _fromColours[from + k];
                    if (!EffectDrawView.Blendable(p, c)) continue;
                    StartPositions[d.First + k] = p;
                    StartColours[d.First + k] = c;
                }
            }
        }

        /// <summary>
        /// This frame's vertices: a matched draw's positions and colours <paramref name="t"/> of the way from the
        /// capture before to its own (1: the capture as it is), every other vertex as it is.
        /// </summary>
        internal void Blend(EffectDrawView.Frame now, float t)
        {
            if (!Blending) return;
            t = Mathf.Clamp01(t);
            Array.Copy(now.Positions, Positions, _vertices);
            Array.Copy(now.Colours, Colours, _vertices);
            for (int i = 0; i < _draws && i < now.Draws.Count; i++)
            {
                int from = _match[i];
                if (from < 0) continue;
                var d = now.Draws[i];
                for (int k = 0; k < d.Vertices; k++)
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
