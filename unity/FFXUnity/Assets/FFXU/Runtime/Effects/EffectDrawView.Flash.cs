// FFXU (lane B405, sin-clouds-flash): diagnostics for sprites that flash for one update (dev self-test only).
using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    public sealed partial class EffectDrawView
    {
        /// <summary>
        /// Lane B405 (diagnostic): for every draw whose texture contains <paramref name="texture"/>, how many quads the
        /// shown capture draws, how many of them are "flash" quads (drawn with a corner alpha at least
        /// <paramref name="hot"/> while the draw's typical (median) quad alpha is under half of that), and, while the
        /// capture is blended, how many drawn quads fade in from a start at least <paramref name="hot"/> brighter than
        /// themselves (the sins02 cloud flash: a new puff at alpha 0 blended from a slot's leftover alpha 1).
        /// </summary>
        internal (int Quads, int Flashes, int HotStarts) FlashQuads(string texture, float hot = 0.9f)
        {
            var c = Capture;
            bool starts = _blend.Blending && _startsUploaded;
            int quads = 0, flashes = 0, hotStarts = 0;
            for (int i = 0; i < c.Draws.Count; i++)
            {
                var d = c.Draws[i];
                if (d.Texture == null || d.Texture.IndexOf(texture, StringComparison.Ordinal) < 0) continue;
                var l = LookOf(d, c.Blends);
                // one alpha per quad, grown for any draw (dev self-test only: never on the draw path)
                if (_flashAlphas.Length < d.VisibleVertices / 4) _flashAlphas = new float[d.VisibleVertices / 4];
                var alphas = _flashAlphas;
                if (_dumpIdx.Length < 3 * d.IndexCount + 3) _dumpIdx = new int[3 * d.IndexCount + 3];
                if (_dumpUsed.Length < d.Vertices) _dumpUsed = new byte[d.Vertices];
                Array.Clear(_dumpUsed, 0, d.Vertices);
                int kept = AppendPrimitives(c, d, _dumpIdx, 0);
                for (int k = 0; k < kept; k++) { int v = _dumpIdx[k] - d.First; if ((uint)v < (uint)d.Vertices) _dumpUsed[v] = 1; }
                int n = 0;
                for (int q = 0; q + 4 <= d.VisibleVertices; q += 4)
                {
                    if (!QuadDrawn(c, d, q, l) || _dumpUsed[q] + _dumpUsed[q + 1] + _dumpUsed[q + 2] + _dumpUsed[q + 3] == 0) continue;
                    float a = QuadAlpha(c, d.First + q);
                    alphas[n++] = a;
                    if (starts && _blend.StartColours.Length >= d.First + q + 4 && StartAlpha(d.First + q) - a >= hot) hotStarts++;
                }
                quads += n;
                if (n == 0) continue;
                Array.Sort(alphas, 0, n);
                float median = alphas[n / 2];
                if (median >= hot * 0.5f) continue;
                for (int k = 0; k < n; k++) if (alphas[k] >= hot) flashes++;
            }
            return (quads, flashes, hotStarts);
        }

        private float StartAlpha(int at)
        {
            float a = 0;
            for (int k = 0; k < 4; k++)
                if (EffectDrawView.Blendable(_blend.StartPositions[at + k], _blend.StartColours[at + k])) a = Mathf.Max(a, _blend.StartColours[at + k].w);
            return a;
        }

        private float[] _flashAlphas = Array.Empty<float>();
        private int[] _dumpIdx = new int[0];
        private byte[] _dumpUsed = new byte[0];

        /// <summary>
        /// Lane B405 (census): for every textured draw of the shown capture, its drawn triangles (as
        /// <see cref="AppendPrimitives(Frame, Draw, int[], int)"/> keeps them) and how many of them have no UV area (all
        /// three UVs the same: one texel stretched over the triangle), with the highest corner alpha among those and how
        /// many sit at UV (0, 0). Keyed by texture.
        /// </summary>
        internal void FlatUvCensus(System.Collections.Generic.Dictionary<string, (int Flat, int All, float MaxA, int Zero, int Draws)> into)
        {
            var c = Capture;
            for (int i = 0; i < c.Draws.Count; i++)
            {
                var d = c.Draws[i];
                var l = LookOf(d, c.Blends);
                if (!l.Textured || d.LineList || string.IsNullOrEmpty(d.Texture)) continue;
                int vertices = d.VisibleVertices, flat = 0, all = 0, zero = 0;
                float maxA = 0;
                for (int k = 0; k + 3 <= d.IndexCount; k += 3)
                {
                    int a = c.Indices[d.IndexFirst + k], b = c.Indices[d.IndexFirst + k + 1], e = c.Indices[d.IndexFirst + k + 2];
                    if (a >= vertices || b >= vertices || e >= vertices || a == b || a == e || b == e) continue;
                    a += d.First; b += d.First; e += d.First;
                    if (!ValidVertex(c, a, true, !l.IgnoresVertexColour, l.IsGroundSpecial) || !ValidVertex(c, b, true, !l.IgnoresVertexColour, l.IsGroundSpecial)
                        || !ValidVertex(c, e, true, !l.IgnoresVertexColour, l.IsGroundSpecial)) continue;
                    all++;
                    if (c.Uvs[a] != c.Uvs[b] || c.Uvs[a] != c.Uvs[e]) continue;
                    flat++;
                    if (c.Uvs[a] == Vector2.zero) zero++;
                    maxA = Mathf.Max(maxA, Mathf.Max(c.Colours[a].a, Mathf.Max(c.Colours[b].a, c.Colours[e].a)));
                }
                if (all == 0) continue;
                into.TryGetValue(d.Texture, out var t);
                into[d.Texture] = (t.Flat + flat, t.All + all, Mathf.Max(t.MaxA, maxA), t.Zero + zero, t.Draws + (flat > 0 ? 1 : 0));
            }
        }

        private static bool QuadDrawn(Frame c, Draw d, int q, Look l)
        {
            for (int k = 0; k < 4; k++)
                if (!ValidVertex(c, d.First + q + k, l.Textured, !l.IgnoresVertexColour, l.IsGroundSpecial)) return false;
            return QuadSize(c.Positions, d.First + q) > 1e-3f;
        }

        private static float QuadAlpha(Frame c, int at)
        {
            float a = 0;
            for (int k = 0; k < 4; k++) a = Mathf.Max(a, c.Colours[at + k].a);
            return a;
        }

        private static float QuadSize(Vector3[] p, int at)
        {
            float s = 0;
            for (int k = 0; k < 4; k++)
                for (int j = k + 1; j < 4; j++) s = Mathf.Max(s, (p[at + k] - p[at + j]).magnitude);
            return s;
        }

        /// <summary>
        /// Lane B405 (diagnostic): one line per quad of every draw whose texture contains <paramref name="texture"/>:
        /// the draw's key and n-th, the quad's slot, whether it is drawn, its size and centre, its corners' alpha range,
        /// and, while the capture is blended, the size and alpha range it is blended from.
        /// </summary>
        internal void DumpQuads(string texture, StringBuilder sb)
        {
            var c = Capture;
            bool starts = _blend.Blending && _startsUploaded;
            for (int i = 0; i < c.Draws.Count; i++)
            {
                var d = c.Draws[i];
                if (d.Texture == null || d.Texture.IndexOf(texture, StringComparison.Ordinal) < 0) continue;
                var l = LookOf(d, c.Blends);
                // which of the draw's vertices a kept primitive uses (what Build draws)
                if (_dumpIdx.Length < 3 * d.IndexCount + 3) _dumpIdx = new int[3 * d.IndexCount + 3];
                if (_dumpUsed.Length < d.Vertices) _dumpUsed = new byte[d.Vertices];
                Array.Clear(_dumpUsed, 0, d.Vertices);
                int kept = AppendPrimitives(c, d, _dumpIdx, 0);
                for (int k = 0; k < kept; k++) { int v = _dumpIdx[k] - d.First; if ((uint)v < (uint)d.Vertices) _dumpUsed[v] = 1; }
                sb.AppendFormat(CultureInfo.InvariantCulture, " draw {0} id={1} key={2:X} verts={3} held={4} idx={5} src={6} dst={7}\n",
                    i, IdOf(i) ?? "-", d.Key, d.Vertices, d.HeldVertices, d.IndexCount, l.Src, l.Dst);
                for (int q = 0; q + 4 <= d.Vertices; q += 4)
                {
                    int at = d.First + q;
                    float lo = 9, hi = -9;
                    Vector3 ctr = Vector3.zero;
                    for (int k = 0; k < 4; k++) { lo = Mathf.Min(lo, c.Colours[at + k].a); hi = Mathf.Max(hi, c.Colours[at + k].a); ctr += c.Positions[at + k]; }
                    ctr *= 0.25f;
                    bool drawn = q + 4 <= d.VisibleVertices && QuadDrawn(c, d, q, l);
                    int usedCorners = _dumpUsed[q] + _dumpUsed[q + 1] + _dumpUsed[q + 2] + _dumpUsed[q + 3];
                    sb.AppendFormat(CultureInfo.InvariantCulture, "  q{0:D2} {1} idx={8} sz={2:F2} ctr=({3:F1},{4:F1},{5:F1}) a={6:F3}..{7:F3}",
                        q / 4, drawn ? "D" : "-", QuadSize(c.Positions, at), ctr.x, ctr.y, ctr.z, lo, hi, usedCorners);
                    if (starts && _blend.StartColours.Length >= at + 4)
                    {
                        float slo = 9, shi = -9;
                        for (int k = 0; k < 4; k++) { slo = Mathf.Min(slo, _blend.StartColours[at + k].w); shi = Mathf.Max(shi, _blend.StartColours[at + k].w); }
                        sb.AppendFormat(CultureInfo.InvariantCulture, " from sz={0:F2} a={1:F3}..{2:F3}", QuadSize(_blend.StartPositions, at), slo, shi);
                    }
                    sb.Append('\n');
                    float shiA = -9;
                    if (starts && _blend.StartColours.Length >= at + 4)
                        for (int k = 0; k < 4; k++) shiA = Mathf.Max(shiA, _blend.StartColours[at + k].w);
                    if (q == 0 || hi > 0.45f || shiA > 0.45f)
                    {
                        // every corner's colour and UV (the first quad of each draw, for comparison, and any hot quad)
                        for (int k = 0; k < 4; k++)
                        {
                            var cc = c.Colours[at + k]; var uv = c.Uvs[at + k];
                            sb.AppendFormat(CultureInfo.InvariantCulture, "    c{0}=({1:F3},{2:F3},{3:F3},{4:F3}) uv=({5:F3},{6:F3})",
                                k, cc.r, cc.g, cc.b, cc.a, uv.x, uv.y);
                            if (starts && _blend.StartColours.Length > at + k)
                            {
                                var s0 = _blend.StartColours[at + k]; var p0 = _blend.StartPositions[at + k]; var p1 = c.Positions[at + k];
                                sb.AppendFormat(CultureInfo.InvariantCulture, " s=({0:F3},{1:F3},{2:F3},{3:F3}) dp={4:F1}", s0.x, s0.y, s0.z, s0.w, (p1 - p0).magnitude);
                            }
                            sb.Append('\n');
                        }
                    }
                }
            }
        }
    }
}
