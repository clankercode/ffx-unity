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
        public const int MaxFlowNodes = 48, MaxFlowEdges = 64;

        private static readonly string[] FlowShapeNames = { "start", "box", "diamond", "end" };
        private static readonly string[] FlowToneNames = { "plain", "good", "bad", "gold" };

        /// <summary>
        /// Reads a flow item's second value (<c>{ width, height, nodes, edges, path, on_click }</c>) into the item.
        /// Re-reading the same graph costs no layout and marks nothing dirty; a changed one does both.
        /// </summary>
        private bool ReadFlowItem(Mod m, ModItem item, Table t, Where where)
        {
            var specValue = t.Get(2);
            if (specValue.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a flow's second value must be its graph, a table");
            var spec = specValue.Table;
            int width = (int)Clamp(Number(spec, "width", 300), 120, 900);
            int height = (int)Clamp(Number(spec, "height", 0), 0, 1200);
            var handler = Function(spec, "on_click", where);

            var nodesValue = spec.Get("nodes");
            if (nodesValue.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a flow needs its nodes, a table");
            var edgesValue = spec.Get("edges");
            if (!edgesValue.IsNil() && edgesValue.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a flow's edges must be a table");

            int nodeCount = Math.Min(nodesValue.Table.Length, MaxFlowNodes);
            int edgeCount = edgesValue.IsNil() ? 0 : Math.Min(edgesValue.Table.Length, MaxFlowEdges);
            m.Budget.Charge((nodeCount + edgeCount) * 12L);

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
                graph.AddNode(new FlowNode
                {
                    Id = id,
                    Label = Clip(OneLine(Text(nt, "label", id)), ItemTextLength),
                    Shape = (FlowShape)Choice(nt, "shape", FlowShapeNames, (int)FlowShape.Box, where),
                    Color = Color(nt, "color", where),
                    Muted = nt.Get("muted").CastToBool(),
                    W = (int)Clamp(Number(nt, "w", 120), 40, 400),
                    H = (int)Clamp(Number(nt, "h", 26), 18, 80),
                });
            }
            for (int i = 0; i < edgeCount; i++)
            {
                var ev = edgesValue.Table.Get(i + 1);
                if (ev.Type != DataType.Table)
                    throw new ScriptRuntimeException($"{where.Format()}: flow edge {i + 1} must be a table");
                var et = ev.Table;
                graph.AddEdge(new FlowEdge
                {
                    FromId = Text(et, "from", ""),
                    ToId = Text(et, "to", ""),
                    Label = Clip(OneLine(Text(et, "label", "")), 24),
                    Tone = (FlowTone)Choice(et, "tone", FlowToneNames, (int)FlowTone.Plain, where),
                });
            }
            if (!graph.Resolve(out string unknown))
                throw new ScriptRuntimeException($"{where.Format()}: flow edge names unknown node '{unknown}'");
            FlowLayout.Compute(graph, width, out int laidHeight);
            if (height <= 0) height = laidHeight;
            else graph.Height = height; // an explicit canvas height wins over the height the layout needs

            var path = ReadFlowPath(spec.Get("path"), where);

            bool changed = item.Flow == null || !item.Flow.SameAs(graph)
                || item.FlowWidth != width || item.FlowHeight != height || !SamePath(item.FlowPath, path);
            item.Flow = graph;
            item.FlowWidth = width;
            item.FlowHeight = height;
            item.FlowPath = path;
            item.Handler = handler;
            return changed;
        }

        private static string[] ReadFlowPath(DynValue value, Where where)
        {
            if (value.IsNil()) return Array.Empty<string>();
            if (value.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: a flow's path must be a table of node ids");
            int n = Math.Min(value.Table.Length, MaxFlowNodes);
            var path = new string[n];
            for (int i = 0; i < n; i++)
            {
                var v = value.Table.Get(i + 1);
                if (v.Type != DataType.String)
                    throw new ScriptRuntimeException($"{where.Format()}: a flow's path must be a table of node ids");
                path[i] = v.String;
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
            PushState(m);
            m.Args1[0] = DynValue.NewString(nodeId);
            Invoke(m, item.Handler, m.Args1, EventBudgetMs, "flow on_click");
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
