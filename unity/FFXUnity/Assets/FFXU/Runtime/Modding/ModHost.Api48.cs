// FFXU (lane B464, autobattle-editor): mod API 48 — the "flow" window item: a rule-flow chart drawn by the
// reusable <see cref="FlowView"/> from plain data ({ nodes, edges, path }), lighting the route a decision
// took, and reporting a click on a node to the mod. The graph and its layout are <see cref="FlowGraph"/> /
// <see cref="FlowLayout"/>; this file only turns Lua tables into them, and back.
// Mod API numbers: 46 B516 (magic-urn-helper), 47 B518 (save-editor-5: blitzball), 48 B464.
using System;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>
        /// What one flow keeps of a mod's graph. A graph past either is cut to its first nodes and edges, the chart
        /// says so (<see cref="FlowGraph.CutNodes"/> / <see cref="FlowGraph.CutEdges"/>), and the mod runs on. The
        /// first caps here were 48 and 64, with an edge to a cut node stopping the mod: the bundled rule chart is two
        /// nodes a rule, so Smarter Autobattle stopped at 24 (B464 review).
        /// </summary>
        public const int MaxFlowNodes = 240, MaxFlowEdges = 240;

        private static readonly string[] FlowShapeNames = { "start", "box", "diamond", "end" };
        private static readonly string[] FlowToneNames = { "plain", "good", "bad", "gold" };

        /// <summary>
        /// Reads a flow item's second value (<c>{ width, height, nodes, edges, path, on_click }</c>) into the item.
        /// Reading the same nodes and edges again keeps the graph the item holds (no layout, no new boxes for the
        /// view); a changed graph is laid out, and only a changed graph or path marks the item dirty.
        /// <paramref name="set"/>: the graph comes from <c>ffxu.ui.set</c>, so what it does not name of the item's own (its
        /// <c>on_click</c>, its <c>width</c>, the <c>height</c> asked for) stays as it was (lane B610).
        /// </summary>
        private bool ReadFlowItem(Mod m, ModItem item, Table t, Where where, bool set = false)
        {
            var specValue = t.Get(2);
            if (specValue.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a flow's second value must be its graph, a table");
            var spec = specValue.Table;
            int width = (int)Clamp(Number(spec, "width", set && item.FlowWidth > 0 ? item.FlowWidth : 300), 120, 900);
            int height = (int)Clamp(Number(spec, "height", set ? item.FlowAskedHeight : 0), 0, 1200);
            int asked = height;
            var handler = Function(spec, "on_click", where);
            if (set && handler == null) handler = item.Handler;

            var nodesValue = spec.Get("nodes");
            if (nodesValue.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a flow needs its nodes, a table");
            var edgesValue = spec.Get("edges");
            if (!edgesValue.IsNil() && edgesValue.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a flow's edges must be a table");

            int nodeTotal = nodesValue.Table.Length;
            int edgeTotal = edgesValue.IsNil() ? 0 : edgesValue.Table.Length;
            int nodeCount = Math.Min(nodeTotal, MaxFlowNodes);
            int edgeCount = Math.Min(edgeTotal, MaxFlowEdges);
            bool cut = nodeTotal > nodeCount || edgeTotal > edgeCount;
            m.Budget.Charge((nodeCount + edgeCount) * 12L);

            bool modern = m.Manifest.Api >= UiApi; // checked before: a colour is kept as its name, and a number is a step too
            var graph = new FlowGraph();
            for (int i = 0; i < nodeCount; i++)
            {
                var nv = nodesValue.Table.Get(i + 1);
                if (nv.Type != DataType.Table)
                    throw new ScriptRuntimeException($"{where.Format()}: flow node {i + 1} must be a table");
                var nt = nv.Table;
                string id = Text(nt, "id", "");
                if (id.Length == 0 || id.Length > 32)
                    throw new ScriptRuntimeException($"{where.Format()}: flow node {i + 1} needs an id of 1 to 32 characters");
                if (graph.Node(id) != null)
                    throw new ScriptRuntimeException($"{where.Format()}: flow node id '{id}' is used twice");
                string label = Clip(OneLine(Text(nt, "label", id)), ItemTextLength);
                int w = (int)Clamp(Number(nt, "w", 120), 40, 400);
                graph.AddNode(new FlowNode
                {
                    Id = id,
                    Label = label,
                    Shape = (FlowShape)Choice(nt, "shape", FlowShapeNames, (int)FlowShape.Box, where),
                    Color = modern ? Paint66(nt.Get("color")) : Color(nt, "color", where),
                    Muted = nt.Get("muted").CastToBool(),
                    W = w,
                    // API 66's words are larger: without a height of its own a box is as tall as they need
                    H = modern && nt.Get("h").IsNil() ? FlowView.HeightFor(label, w) : (int)Clamp(Number(nt, "h", 26), 18, 80),
                });
            }
            // Both ends of an edge must name a node. In a cut graph an edge to a node that was cut goes with it, and is
            // counted; a whole graph with an edge to nowhere is still a mod's typo, and an error.
            int dropped = 0;
            for (int i = 0; i < edgeCount; i++)
            {
                var ev = edgesValue.Table.Get(i + 1);
                if (ev.Type != DataType.Table)
                    throw new ScriptRuntimeException($"{where.Format()}: flow edge {i + 1} must be a table");
                var et = ev.Table;
                var edge = new FlowEdge
                {
                    FromId = Text(et, "from", ""),
                    ToId = Text(et, "to", ""),
                    Label = Clip(OneLine(Text(et, "label", "")), 24),
                    Tone = (FlowTone)Choice(et, "tone", FlowToneNames, (int)FlowTone.Plain, where),
                };
                if (cut && (graph.Node(edge.FromId) == null || graph.Node(edge.ToId) == null)) { dropped++; continue; }
                graph.AddEdge(edge);
            }
            if (!graph.Resolve(out string unknown))
                throw new ScriptRuntimeException($"{where.Format()}: flow edge names unknown node '{unknown}'");
            graph.CutNodes = nodeTotal - nodeCount;
            graph.CutEdges = (edgeTotal - edgeCount) + dropped;
            var path = ReadFlowPath(spec.Get("path"), where, modern);

            // B464 review: the same nodes and edges, in the same width, as the item holds are the graph the item
            // holds, laid out already. A mod shows its chart again for every turn's route, so this is the common
            // case: the view keeps its boxes and lights the new route (it rebuilt every box on each turn: 13.6 ms
            // for a 119-rule chart).
            // (Lane B610: not when an asked height goes: the height the layout needs is worked out again.)
            bool sameGraph = item.Flow != null && item.FlowWidth == width && (asked > 0 || item.FlowAskedHeight == 0) && item.Flow.SameAs(graph);
            if (sameGraph)
            {
                graph = item.Flow;
                if (height <= 0) height = item.FlowHeight;
                graph.Height = height;
            }
            else
            {
                FlowLayout.Compute(graph, width, out int laidHeight);
                if (height <= 0) height = laidHeight;
                else graph.Height = height; // an explicit canvas height wins over the height the layout needs
            }
            bool changed = !sameGraph || item.FlowHeight != height || !SamePath(item.FlowPath, path);
            item.Flow = graph;
            item.FlowWidth = width;
            item.FlowHeight = height;
            item.FlowAskedHeight = asked;
            item.FlowPath = path;
            item.Handler = handler;
            return changed;
        }

        private static string[] ReadFlowPath(DynValue value, Where where, bool numbers)
        {
            if (value.IsNil()) return Array.Empty<string>();
            if (value.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a flow's path must be a table of node ids");
            int n = Math.Min(value.Table.Length, MaxFlowNodes);
            var path = new string[n];
            for (int i = 0; i < n; i++)
            {
                var v = value.Table.Get(i + 1);
                if (v.Type != DataType.String && !(numbers && v.Type == DataType.Number))
                    throw new ScriptRuntimeException($"{where.Format()}: a flow's path must be a table of node ids");
                path[i] = v.Type == DataType.String ? v.String : v.ToPrintString();
            }
            return path;
        }

        private static bool SamePath(string[] a, string[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>The player clicked node <paramref name="nodeId"/> of a flow item; runs its on_click under the event budget.</summary>
        public void ClickNode(ModWindow w, int index, string nodeId)
        {
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || index < 0 || index >= w.Count) return;
            var item = w.Items[index];
            if (item.Kind != ModItemKind.Flow || item.Handler == null || item.Flow == null) return;
            if (item.Flow.Node(nodeId) == null) return;
            if (w.Modern)
            {
                if (!item.Dim) Tell66(m, item, item.Handler, DynValue.NewString(nodeId), "flow on_click");
                return;
            }
            PlayerActs(m);
            PushState(m);
            m.Args1[0] = DynValue.NewString(nodeId);
            InvokeByPlayer(m, item.Handler, m.Args1, "flow on_click");
        }

        /// <summary>EditMode tests: calls one of a mod's plain Lua globals (its own test hook) under the event budget.</summary>
        public void CallModForTest(Mod m, string globalName, DynValue arg)
        {
            if (m == null || !m.Running || m.Script == null) return;
            var fn = m.Script.Globals.Get(globalName);
            if (fn.Type != DataType.Function && fn.Type != DataType.ClrFunction) return;
            PushState(m);
            m.Args1[0] = arg ?? DynValue.Nil;
            Invoke(m, fn, m.Args1, EventBudgetMs, globalName);
        }
    }
}
