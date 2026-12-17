// FFXU (lane B464, autobattle-editor): the rule-flow graph behind the API 48 "flow" window item: plain data
// (nodes, edges) and its layout, which is a pure function of that data, so EditMode tests check it without a
// panel and the view draws exactly where the layout says. A graph is a top-to-bottom flow: every node sits in
// a row (its longest path from a root), roots are centred, children sit under their parents, and nodes with
// no way in or out are centred in their row. The layout is deterministic: the same graph always lands on the
// same places, so an unchanged graph redraws nothing.
using System;
using System.Collections.Generic;

namespace FFXU.Modding
{
    /// <summary>A node's shape: a round-ended start, a box, a decision diamond, a round-ended end.</summary>
    public enum FlowShape { Start, Box, Diamond, End }

    /// <summary>An edge's tone: plain, the taken/good branch, the bad one.</summary>
    public enum FlowTone { Plain, Good, Bad, Gold }

    /// <summary>One node of a <see cref="FlowGraph"/> (Cx/Cy/W/H are its laid-out centre and size, in px).</summary>
    public sealed class FlowNode
    {
        public string Id = "", Label = "";
        public FlowShape Shape;
        public uint Color;
        public bool Muted;
        public int W = 120, H = 26;
        public float Cx, Cy;
        internal int Row, Order;
        internal readonly List<FlowNode> Parents = new List<FlowNode>(2);
        internal readonly List<FlowNode> Children = new List<FlowNode>(2);

        public bool SameAs(FlowNode o) =>
            o != null && Id == o.Id && Label == o.Label && Shape == o.Shape && Color == o.Color
            && Muted == o.Muted && W == o.W && H == o.H;
    }

    /// <summary>One edge of a <see cref="FlowGraph"/> (From/To are node indexes once resolved).</summary>
    public sealed class FlowEdge
    {
        public string FromId = "", ToId = "", Label = "";
        public FlowTone Tone;
        public int From = -1, To = -1;

        public bool SameAs(FlowEdge o) =>
            o != null && From == o.From && To == o.To && Label == o.Label && Tone == o.Tone;
    }

    /// <summary>A flow graph as plain data: nodes and edges by id, resolved to indexes by <see cref="Resolve"/>.</summary>
    public sealed class FlowGraph
    {
        /// <summary>The canvas size the graph was laid out for, in px (set by <see cref="FlowLayout.Compute"/>).</summary>
        public int Width, Height;
        /// <summary>
        /// How many nodes / edges of the mod's graph the host did not keep, past
        /// <see cref="ModHost.MaxFlowNodes"/> and <see cref="ModHost.MaxFlowEdges"/> (edges to a node that was cut
        /// count as cut too). 0 for a whole graph; the view says so under the last row.
        /// </summary>
        public int CutNodes, CutEdges;
        public readonly List<FlowNode> Nodes = new List<FlowNode>(8);
        public readonly List<FlowEdge> Edges = new List<FlowEdge>(8);
        private readonly Dictionary<string, int> _byId = new Dictionary<string, int>(StringComparer.Ordinal);

        public void AddNode(FlowNode node)
        {
            _byId[node.Id] = Nodes.Count;
            Nodes.Add(node);
        }

        public void AddEdge(FlowEdge edge) => Edges.Add(edge);

        public FlowNode Node(string id) => _byId.TryGetValue(id, out int i) ? Nodes[i] : null;

        /// <summary>Resolves every edge's ids to indexes; false, naming the unknown id, when one is missing.</summary>
        public bool Resolve(out string unknown)
        {
            unknown = null;
            foreach (var n in Nodes) { n.Parents.Clear(); n.Children.Clear(); }
            foreach (var e in Edges)
            {
                if (!_byId.TryGetValue(e.FromId, out int from)) { unknown = e.FromId; return false; }
                if (!_byId.TryGetValue(e.ToId, out int to)) { unknown = e.ToId; return false; }
                e.From = from;
                e.To = to;
                Nodes[from].Children.Add(Nodes[to]);
                Nodes[to].Parents.Add(Nodes[from]);
            }
            return true;
        }

        public bool SameAs(FlowGraph o)
        {
            if (o == null || Nodes.Count != o.Nodes.Count || Edges.Count != o.Edges.Count
                || CutNodes != o.CutNodes || CutEdges != o.CutEdges) return false;
            for (int i = 0; i < Nodes.Count; i++) if (!Nodes[i].SameAs(o.Nodes[i])) return false;
            for (int i = 0; i < Edges.Count; i++) if (!Edges[i].SameAs(o.Edges[i])) return false;
            return true;
        }
    }

    /// <summary>
    /// The flow layout: rows by longest path from a root, then x by a leaf-ordering pass (children centred over
    /// their parents, siblings kept apart), then every connected run shifted so its middle sits over the
    /// canvas centre. Pure, allocation-free after the graph's own lists, and deterministic.
    /// </summary>
    public static class FlowLayout
    {
        public const float RowGap = 26f, ColGap = 18f, PadX = 12f, PadY = 10f;

        /// <summary>Lays <paramref name="g"/> out in <paramref name="width"/> px; the height it needs comes out.</summary>
        public static bool Compute(FlowGraph g, int width, out int height)
        {
            height = 0;
            if (g == null || g.Nodes.Count == 0 || width <= 0) return false;
            if (!g.Resolve(out _)) return false;
            var nodes = g.Nodes;

            // rows: the longest path from a root; a cycle never settles, so its members stay in row order
            foreach (var n in nodes) n.Row = -1;
            for (int pass = 0; pass < nodes.Count; pass++)
            {
                bool settled = true;
                foreach (var n in nodes)
                {
                    if (n.Row >= 0) continue;
                    if (n.Parents.Count == 0) { n.Row = 0; continue; }
                    int row = 0;
                    bool ready = true;
                    foreach (var p in n.Parents)
                    {
                        if (p.Row < 0) { ready = false; break; }
                        if (p.Row + 1 > row) row = p.Row + 1;
                    }
                    if (ready) n.Row = row; else settled = false;
                }
                if (settled) break;
            }
            int rows = 0;
            foreach (var n in nodes)
            {
                if (n.Row < 0) n.Row = rows;
                if (n.Row + 1 > rows) rows = n.Row + 1;
            }
            // a terminal "end" that shares its row with a sibling action drops to its own row below:
            // the fallback is where the walk finishes, under everything it was reached past
            foreach (var n in nodes)
            {
                if (n.Shape != FlowShape.End || n.Children.Count > 0) continue;
                bool shared = false;
                foreach (var o in nodes) if (o != n && o.Row == n.Row) { shared = true; break; }
                if (shared) n.Row = rows;
            }
            rows = 0;
            foreach (var n in nodes) if (n.Row + 1 > rows) rows = n.Row + 1;

            // each row's height, and the y of each row's centre
            var rowH = new float[rows];
            foreach (var n in nodes) if (n.H > rowH[n.Row]) rowH[n.Row] = n.H;
            var rowY = new float[rows];
            float y = PadY;
            for (int r = 0; r < rows; r++) { rowY[r] = y + rowH[r] * 0.5f; y += rowH[r] + RowGap; }
            height = (int)Math.Ceiling(y - RowGap + PadY);

            // x, leaves first: a post-order walk gives every node a leaf slot; a parent centres over its children
            foreach (var n in nodes) { n.Cx = 0f; n.Order = -1; }
            float slot = 0f;
            foreach (var n in nodes) if (n.Parents.Count == 0) PlaceLeaves(n, ref slot);
            foreach (var n in nodes) if (n.Order < 0) PlaceLeaves(n, ref slot);
            // parents over children, deepest first (row order reversed does it: children sit in later rows)
            for (int r = rows - 1; r >= 0; r--)
                foreach (var n in nodes)
                {
                    if (n.Row != r || n.Children.Count == 0) continue;
                    float sum = 0f;
                    foreach (var c in n.Children) sum += c.Cx;
                    float mid = sum / n.Children.Count;
                    if (mid > 0f) n.Cx = mid;
                }
            foreach (var n in nodes) if (n.Cx <= 0f) n.Cx = PadX + n.W * 0.5f;

            // keep each row's boxes apart, left to right
            var rowNodes = new List<FlowNode>(8);
            for (int r = 0; r < rows; r++)
            {
                rowNodes.Clear();
                foreach (var n in nodes) if (n.Row == r) rowNodes.Add(n);
                rowNodes.Sort((a, b) => a.Cx != b.Cx ? a.Cx.CompareTo(b.Cx) : a.Order.CompareTo(b.Order));
                float next = PadX;
                foreach (var n in rowNodes)
                {
                    float left = n.Cx - n.W * 0.5f;
                    if (left < next) { n.Cx += next - left; left = next; }
                    next = left + n.W + ColGap;
                }
            }

            // centre each row in the canvas, so a lone node (a root, a fallback) sits in the middle;
            // a row that is wider than the canvas is squeezed by moving its nodes toward the middle,
            // so nothing hangs off either edge (a squeezed gap reads as an overlap, never as boxes cut)
            for (int r = 0; r < rows; r++)
            {
                float min = float.MaxValue, max = float.MinValue;
                foreach (var n in nodes)
                {
                    if (n.Row != r) continue;
                    if (n.Cx - n.W * 0.5f < min) min = n.Cx - n.W * 0.5f;
                    if (n.Cx + n.W * 0.5f > max) max = n.Cx + n.W * 0.5f;
                }
                if (min > max) continue;
                float shift = width * 0.5f - (min + max) * 0.5f;
                foreach (var n in nodes) if (n.Row == r) n.Cx += shift;
                if (max - min <= width - 2f * PadX) continue;
                // squeeze: spread the row over the padded width with even gaps (they go negative past
                // the fit point, so a too-wide row overlaps evenly instead of losing its outer boxes)
                var inRow = new List<FlowNode>(8);
                foreach (var n in nodes) if (n.Row == r) inRow.Add(n);
                inRow.Sort((a, b) => a.Cx.CompareTo(b.Cx));
                float sumW = 0f;
                foreach (var n in inRow) sumW += n.W;
                float gap = inRow.Count > 1 ? (width - 2f * PadX - sumW) / (inRow.Count - 1) : 0f;
                float cursor = PadX;
                foreach (var n in inRow) { n.Cx = cursor + n.W * 0.5f; cursor += n.W + gap; }
            }
            foreach (var n in nodes) n.Cy = rowY[n.Row];
            g.Width = width;
            g.Height = height;
            return true;
        }

        private static void PlaceLeaves(FlowNode n, ref float slot)
        {
            if (n.Order >= 0) return;
            n.Order = 0; // a cycle back-edge stops here
            if (n.Children.Count == 0)
            {
                n.Cx = slot + n.W * 0.5f;
                slot += n.W + ColGap;
                return;
            }
            foreach (var c in n.Children) PlaceLeaves(c, ref slot);
        }
    }
}
