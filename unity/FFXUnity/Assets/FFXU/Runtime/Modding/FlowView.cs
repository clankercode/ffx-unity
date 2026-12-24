// FFXU (lane B464, autobattle-editor): draws a "flow" window item (API 48): the edge lines first, then one
// box a node at its laid-out place, in the window's own palette. The reusable part: any mod hands plain
// graph data (nodes, edges) plus the live route (path) and gets a chart that lights that route; a click on
// a box is the mod's on_click. Cost: the canvas builds once a graph; after that a frame in which nothing
// changed does nothing at all (the view is rebuilt only when the item is dirty), and a path change
// restyles the kept boxes — no allocation, no layout pass. Lines are drawn once into a painter2D mesh.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    /// <summary>Draws one flow graph item; kept per window item by <see cref="ModWindows"/>.</summary>
    public sealed class FlowView
    {
        private static readonly Color EdgeColor = new Color32(84, 146, 148, 200);
        private static readonly Color EdgeGood = new Color32(163, 255, 176, 255);
        private static readonly Color EdgeBad = new Color32(255, 157, 138, 255);
        private static readonly Color EdgeGold = new Color32(255, 225, 170, 255);
        private static readonly Color PathColor = new Color32(255, 225, 170, 255);
        private static readonly Color BoxBack = new Color32(19, 48, 58, 235);
        private static readonly Color BoxPathBack = new Color32(52, 74, 60, 245);
        private static readonly Color BoxBorder = new Color32(58, 96, 104, 255);
        private static readonly Color LabelColor = new Color32(163, 173, 174, 255);
        private static readonly Color TextColor = new Color32(244, 245, 236, 255);

        /// <summary>API 66: the look to draw in; null for an older mod's chart, in the colours above.</summary>
        internal ModUiLook Look;
        private ModUiLook _drawnLook;
        private Color Of(ModUiColor token, Color older) => Look != null ? Look[token] : older;
        private Color Own(uint c) => Look != null ? Look.Paint(c) : Rgba(c);
        private int TextUnits => Look != null ? ModUiTheme.MinText : 11;

        // ---- how tall a box must be for its words (API 66) ----------------------------------------------------------

        /// <summary>Lato's widths from the space to '~', in hundredths of the text's size (its hmtx table).</summary>
        private static readonly byte[] Widths =
        {
            26, 27, 37, 58, 58, 80, 71, 20, 27, 27, 42, 58, 23, 37, 24, 45, 58, 58, 58, 58, 58, 58, 58, 58, 58, 58, 25, 26, 58, 58, 58, 45,
            84, 68, 65, 67, 76, 58, 57, 73, 76, 28, 42, 66, 51, 93, 76, 80, 60, 80, 63, 54, 59, 74, 68, 104, 65, 62, 60, 31, 45, 31, 58, 46,
            40, 50, 56, 48, 56, 53, 35, 52, 56, 24, 24, 51, 24, 82, 56, 57, 56, 56, 36, 43, 36, 56, 52, 79, 50, 52, 45, 30, 25, 30, 58,
        };

        /// <summary>A line's height, the padding and the frame of a box, and what bold adds to each letter, in hundredths of the
        /// text's size: a box on the lit route has bold words, and the wider frame.</summary>
        private const float LineUnits = 17f, BoxSides = 10f, BoxEnds = 6f;
        private const int BoxHeight = 26, BoldAdds = 8;

        /// <summary>
        /// The height of a box <paramref name="width"/> units wide that shows all of <paramref name="label"/>, lit or not, so a
        /// new route moves nothing. Worked out from the letters, since the chart is laid out before any of it is on a panel; a
        /// letter that is not in the table counts as a whole square, which none is wider than by much.
        /// </summary>
        internal static int HeightFor(string label, int width)
        {
            float room = Math.Max(1f, width - BoxSides), at = 0f, word = 0f, blank = 0f;
            int lines = 1;
            for (int i = 0; i <= label.Length; i++)
            {
                char c = i < label.Length ? label[i] : ' ';
                float wide = (c >= ' ' && c <= '~' ? Widths[c - ' '] + BoldAdds : 100 + BoldAdds) * 0.01f * ModUiTheme.MinText;
                if (c != ' ')
                {
                    word += wide;
                    continue;
                }
                if (word > 0f && at > 0f && at + blank + word > room) { lines++; at = 0f; blank = 0f; }
                at += blank + word;
                // a word longer than the line goes on under itself; what is lost at each line's end is less than a letter
                while (at > room) { lines++; at -= Math.Max(1f, room - ModUiTheme.MinText); }
                blank = wide;
                word = 0f;
            }
            return Math.Max(BoxHeight, (int)Math.Ceiling(lines * LineUnits + BoxEnds));
        }

        private readonly Action<string> _clicked;
        private VisualElement _canvas;
        private readonly List<Button> _boxes = new List<Button>(8);
        private readonly HashSet<string> _pathSet = new HashSet<string>(StringComparer.Ordinal);
        private string[] _drawnPath = Array.Empty<string>();
        private FlowGraph _drawnGraph;

        /// <summary>How many times the kept boxes were restyled for a new path (EditMode tests).</summary>
        public int Redraws { get; private set; }

        public FlowView(Action<string> clicked) => _clicked = clicked;

        /// <summary>The canvas element for <paramref name="item"/>, built or restyled as its data asks.</summary>
        public VisualElement Element(ModItem item)
        {
            if (_canvas == null || _drawnGraph == null || item.Flow == null || !ReferenceEquals(_drawnGraph, item.Flow)
                || _drawnGraph.Nodes.Count != _boxes.Count)
                Build(item);
            else if (!SamePath(_drawnPath, item.FlowPath) || !ReferenceEquals(_drawnLook, Look))
            {
                if (!ReferenceEquals(_drawnLook, Look)) _canvas.MarkDirtyRepaint(); // its lines are in the look too
                Restyle(item);
            }
            return _canvas;
        }

        /// <summary>A click on a node, as the player's pointer would make it (EditMode tests and the self-test).</summary>
        public void ClickNode(string id)
        {
            foreach (var b in _boxes)
                if (b.name == "flow-node-" + id) { _clicked?.Invoke(id); return; }
        }

        private void Build(ModItem item)
        {
            if (_canvas == null)
            {
                _canvas = new VisualElement { name = "mod-flow", pickingMode = PickingMode.Ignore };
                _canvas.generateVisualContent += DrawEdges;
            }
            _canvas.Clear();
            _canvas.style.position = Position.Relative;
            bool cut = item.Flow != null && (item.Flow.CutNodes > 0 || item.Flow.CutEdges > 0);
            _canvas.style.width = item.FlowWidth;
            // a cut chart is a line taller: the notice sits under its last row, inside the scroll
            _canvas.style.height = item.FlowHeight + (cut ? CutNoteHeight : 0);
            _canvas.MarkDirtyRepaint();
            _boxes.Clear();
            _note = null;
            _drawnGraph = item.Flow;
            if (item.Flow == null) { _drawnPath = Array.Empty<string>(); return; }
            foreach (var node in item.Flow.Nodes)
            {
                var box = new Button { focusable = false, text = node.Label };
                box.name = "flow-node-" + node.Id;
                box.style.position = Position.Absolute;
                box.style.left = node.Cx - node.W * 0.5f;
                box.style.top = node.Cy - node.H * 0.5f;
                box.style.width = node.W;
                box.style.height = node.H;
                box.style.fontSize = TextUnits;
                box.style.unityTextAlign = TextAnchor.MiddleCenter;
                box.style.whiteSpace = WhiteSpace.Normal;
                box.style.marginLeft = 0; box.style.marginRight = 0; box.style.marginTop = 0; box.style.marginBottom = 0;
                box.style.paddingLeft = 3; box.style.paddingRight = 3; box.style.paddingTop = 1; box.style.paddingBottom = 1;
                if (node.Shape == FlowShape.Diamond)
                {
                    box.style.rotate = new Rotate(new Angle(0));
                    box.style.borderTopLeftRadius = 10; box.style.borderTopRightRadius = 10;
                    box.style.borderBottomLeftRadius = 10; box.style.borderBottomRightRadius = 10;
                }
                else
                {
                    float r = node.Shape == FlowShape.Box ? 3f : node.H * 0.5f;
                    box.style.borderTopLeftRadius = r; box.style.borderTopRightRadius = r;
                    box.style.borderBottomLeftRadius = r; box.style.borderBottomRightRadius = r;
                }
                string id = node.Id;
                box.clicked += () => _clicked?.Invoke(id);
                _canvas.Add(box);
                _boxes.Add(box);
            }
            if (cut) _canvas.Add(_note = CutNote(item.Flow));
            _drawnPath = Array.Empty<string>();
            Restyle(item);
            Redraws = 0;
        }

        private Label _note;

        /// <summary>Room under the last row for <see cref="CutNote"/>, whose text may wrap in a narrow chart.</summary>
        private const int CutNoteHeight = 96;

        /// <summary>
        /// What a chart past the host's caps says at its end: how much of the mod's graph is not on it. Without it
        /// a cut chart reads as the whole rule set.
        /// </summary>
        private static Label CutNote(FlowGraph graph)
        {
            string what = graph.CutNodes > 0 && graph.CutEdges > 0
                ? graph.CutNodes + " more nodes and " + graph.CutEdges + " more edges"
                : graph.CutNodes > 0 ? graph.CutNodes + " more nodes" : graph.CutEdges + " more edges";
            var note = new Label { name = "mod-flow-cut", pickingMode = PickingMode.Ignore, text = "… " + what + " are not shown: a chart keeps its first " + ModHost.MaxFlowNodes + " of each." };
            note.style.position = Position.Absolute;
            note.style.left = 6;
            note.style.right = 6;
            note.style.top = graph.Height + 6;
            note.style.fontSize = 11;
            note.style.color = LabelColor;
            note.style.unityFontStyleAndWeight = FontStyle.Italic;
            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.unityTextAlign = TextAnchor.UpperCenter;
            return note;
        }

        private void Restyle(ModItem item)
        {
            _drawnLook = Look;
            if (_note != null) { _note.style.color = Of(ModUiColor.Muted, LabelColor); _note.style.fontSize = TextUnits; }
            Color path = Of(ModUiColor.Gold, PathColor), border = Of(ModUiColor.CardOutline, BoxBorder);
            _pathSet.Clear();
            foreach (var id in item.FlowPath) _pathSet.Add(id);
            var graph = item.Flow;
            for (int i = 0; i < graph.Nodes.Count && i < _boxes.Count; i++)
            {
                var node = graph.Nodes[i];
                var box = _boxes[i];
                bool onPath = _pathSet.Contains(node.Id);
                box.style.backgroundColor = node.Color != 0 ? Own(node.Color) : onPath ? Of(ModUiColor.CardSelected, BoxPathBack) : Of(ModUiColor.Card, BoxBack);
                box.style.borderLeftColor = onPath ? path : border;
                box.style.borderRightColor = onPath ? path : border;
                box.style.borderTopColor = onPath ? path : border;
                box.style.borderBottomColor = onPath ? path : border;
                box.style.borderLeftWidth = onPath ? 2 : 1;
                box.style.borderRightWidth = onPath ? 2 : 1;
                box.style.borderTopWidth = onPath ? 2 : 1;
                box.style.borderBottomWidth = onPath ? 2 : 1;
                box.style.color = node.Muted ? Of(ModUiColor.Muted, LabelColor) : Of(ModUiColor.Text, TextColor);
                box.style.opacity = node.Muted && !onPath ? 0.62f : 1f;
                box.style.unityFontStyleAndWeight = onPath ? FontStyle.Bold : FontStyle.Normal;
            }
            _drawnPath = item.FlowPath;
            Redraws++;
        }

        private static bool SamePath(string[] a, string[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static Color Rgba(uint c) => new Color32((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);

        /// <summary>The edge lines, drawn once over the canvas' own painter: elbows from a parent's bottom to a
        /// child's top (a straight drop when they share a column), with an arrowhead.</summary>
        internal void DrawEdges(MeshGenerationContext ctx)
        {
            var Graph = _drawnGraph;
                if (Graph == null) return;
                var painter = ctx.painter2D;
                painter.lineWidth = 1.5f;
                painter.lineJoin = LineJoin.Round;
                painter.lineCap = LineCap.Round;
                foreach (var e in Graph.Edges)
                {
                    if (e.From < 0 || e.To < 0) continue;
                    var a = Graph.Nodes[e.From];
                    var b = Graph.Nodes[e.To];
                    painter.strokeColor = e.Tone switch
                    {
                        FlowTone.Good => Of(ModUiColor.Good, EdgeGood),
                        FlowTone.Bad => Of(ModUiColor.Bad, EdgeBad),
                        FlowTone.Gold => Of(ModUiColor.Gold, EdgeGold),
                        _ => Of(ModUiColor.ChipOutline, EdgeColor),
                    };
                    float x0 = a.Cx, y0 = a.Cy + a.H * 0.5f;
                    float x1 = b.Cx, y1 = b.Cy - b.H * 0.5f;
                    float midY = (y0 + y1) * 0.5f;
                    painter.BeginPath();
                    painter.MoveTo(new Vector2(x0, y0));
                    if (Mathf.Abs(x0 - x1) < 1f) painter.LineTo(new Vector2(x1, y1));
                    else
                    {
                        painter.LineTo(new Vector2(x0, midY));
                        painter.LineTo(new Vector2(x1, midY));
                        painter.LineTo(new Vector2(x1, y1));
                    }
                    painter.Stroke();
                    // the arrowhead
                    painter.BeginPath();
                    painter.MoveTo(new Vector2(x1 - 4f, y1 - 6f));
                    painter.LineTo(new Vector2(x1, y1));
                    painter.LineTo(new Vector2(x1 + 4f, y1 - 6f));
                    painter.Stroke();
                }
        }
    }
}
