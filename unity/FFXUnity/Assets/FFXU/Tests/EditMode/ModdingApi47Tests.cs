// FFXU (lane B464, autobattle-editor): mod API 48 tests: the rule-flow graph item ("flow") of ffxu.ui.window
// (its layout, live path and click callback; nothing of it below API 48), the pure layout behind it, and the
// bundled Smarter Autobattle mod's profile manager, rule editor and live flow chart driven through its own
// windows and menu rows. 47 is save-editor-5 (B518); 43-46 belong to other lanes on ffxu-dev.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const string FlowLua = @"
local spec = {
  width = 300, height = 140,
  nodes = {
    { id = 'a', label = 'When: flying?', shape = 'diamond', w = 152, h = 34 },
    { id = 'b', label = 'Mug [stealable]', shape = 'box', w = 120, h = 26 },
    { id = 'c', label = 'Attack', shape = 'box', w = 80, h = 26 },
    { id = 'z', label = 'Fallback', shape = 'end', w = 90, h = 26 },
  },
  edges = {
    { from = 'a', to = 'b', label = 'yes', tone = 'good' },
    { from = 'a', to = 'c', label = 'no' },
    { from = 'c', to = 'z' },
  },
  path = { 'a', 'c' },
  on_click = function(id) ffxu.log('clicked ' .. tostring(id)) end,
}
ffxu.ui.window('flowtest', { title = 'Flow', show = 'always', items = { { 'flow', spec } } })
ffxu.log('nodes=' .. #spec.nodes .. ' edges=' .. #spec.edges)
";

        [Test]
        public void Api47FlowItemParsesAndLaysOutItsNodes()
        {
            Write("flow48", FlowLua, Toml("flow48", 48));
            var host = Load();
            var mod = host.Find("flow48");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var win = mod.OpenWindows[0];
            Assert.That(win.Count, Is.EqualTo(1));
            var item = win.Items[0];
            Assert.That(item.Kind, Is.EqualTo(ModItemKind.Flow));
            var g = item.Flow;
            Assert.That(g, Is.Not.Null);
            Assert.That(g.Width, Is.EqualTo(300));
            Assert.That(g.Height, Is.EqualTo(140));
            Assert.That(g.Nodes.Count, Is.EqualTo(4));
            Assert.That(g.Nodes[0].Id, Is.EqualTo("a"));
            Assert.That(g.Nodes[0].Shape, Is.EqualTo(FlowShape.Diamond));
            Assert.That(g.Nodes[3].Shape, Is.EqualTo(FlowShape.End));
            Assert.That(g.Edges.Count, Is.EqualTo(3));
            Assert.That(g.Edges[0].From, Is.EqualTo(0));
            Assert.That(g.Edges[0].To, Is.EqualTo(1));
            Assert.That(g.Edges[0].Tone, Is.EqualTo(FlowTone.Good));
            Assert.That(item.FlowPath, Is.EqualTo(new[] { "a", "c" }));
            // the layout: a on top, its children under it, the fallback centred at the bottom
            Assert.That(g.Nodes[0].Cx, Is.EqualTo(150f).Within(1f));
            Assert.That(g.Nodes[0].Cy, Is.LessThan(g.Nodes[1].Cy));
            Assert.That(g.Nodes[1].Cx, Is.LessThan(g.Nodes[2].Cx), "yes branch left, no branch right");
            Assert.That(g.Nodes[3].Cy, Is.GreaterThan(g.Nodes[2].Cy));
            Assert.That(g.Nodes[3].Cx, Is.EqualTo(150f).Within(1f));
            Assert.That(ItemHandler(item), Is.Not.Null, "on_click is kept");
            host.ClickNode(win, 0, "c");
            Assert.That(_services.Logs("flow48"), Does.Contain("clicked c"));
        }

        [Test]
        public void Api48FlowItemIsRefusedBelowApi48()
        {
            Write("flow47", FlowLua, Toml("flow47", 47));
            var host = Load();
            var mod = host.Find("flow47");
            Assert.That(mod.Running, Is.False);
            Assert.That(mod.Error, Does.Contain("mod API 48"));
        }

        [Test]
        public void Api47FlowRejectsAnUnknownNodeInAnEdge()
        {
            Write("flowbad", @"
ffxu.ui.window('w', { show = 'always', items = { { 'flow', {
  width = 200, height = 80,
  nodes = { { id = 'a', label = 'A' } },
  edges = { { from = 'a', to = 'ghost' } },
} } } })
", Toml("flowbad", 48));
            var host = Load();
            var mod = host.Find("flowbad");
            Assert.That(mod.Running, Is.False);
            Assert.That(mod.Error, Does.Contain("ghost"));
        }

        [Test]
        public void FlowLayoutStacksRulesAndCentresTheFallback()
        {
            var g = new FlowGraph();
            g.AddNode(new FlowNode { Id = "start", Label = "Tidus acts", Shape = FlowShape.Start, W = 90, H = 26 });
            g.AddNode(new FlowNode { Id = "r1?", Label = "When: flying?", Shape = FlowShape.Diamond, W = 152, H = 34 });
            g.AddNode(new FlowNode { Id = "r1", Label = "Attack → flyer", Shape = FlowShape.Box, W = 130, H = 26 });
            g.AddNode(new FlowNode { Id = "r2?", Label = "When: always", Shape = FlowShape.Diamond, W = 152, H = 34 });
            g.AddNode(new FlowNode { Id = "r2", Label = "Defend", Shape = FlowShape.Box, W = 130, H = 26 });
            g.AddNode(new FlowNode { Id = "end", Label = "Fallback", Shape = FlowShape.End, W = 90, H = 26 });
            g.AddEdge(new FlowEdge { FromId = "start", ToId = "r1?" });
            g.AddEdge(new FlowEdge { FromId = "r1?", ToId = "r1", Label = "yes", Tone = FlowTone.Good });
            g.AddEdge(new FlowEdge { FromId = "r1?", ToId = "r2?", Label = "no" });
            g.AddEdge(new FlowEdge { FromId = "r2?", ToId = "r2", Label = "yes", Tone = FlowTone.Good });
            g.AddEdge(new FlowEdge { FromId = "r2?", ToId = "end", Label = "no" });
            Assert.That(FlowLayout.Compute(g, 300, out int height), Is.True);
            Assert.That(height, Is.GreaterThan(0));
            var start = g.Node("start");
            var end = g.Node("end");
            Assert.That(start.Cy, Is.LessThan(g.Node("r1?").Cy));
            Assert.That(g.Node("r1?").Cy, Is.LessThan(g.Node("r2?").Cy), "rules stack in order");
            Assert.That(g.Node("r1").Cx, Is.LessThan(g.Node("r2?").Cx), "an action sits right of its next rule");
            Assert.That(end.Cy, Is.GreaterThan(g.Node("r2").Cy));
            Assert.That(end.Cx, Is.EqualTo(150f).Within(1f), "the fallback is centred");
            // an unchanged graph lays out to the same places (the view redraws nothing then)
            float x = end.Cx, y = end.Cy;
            FlowLayout.Compute(g, 300, out _);
            Assert.That(end.Cx, Is.EqualTo(x));
            Assert.That(end.Cy, Is.EqualTo(y));
        }

        [Test]
        public void FlowLayoutStaysInsideACanvasNarrowerThanTheRows()
        {
            // the chart the mod builds at width 400: two nodes a row, the diamonds 190 px wide
            var g = new FlowGraph();
            g.AddNode(new FlowNode { Id = "start", Label = "Turn starts", Shape = FlowShape.Start, W = 104, H = 26 });
            string[] ids = { "r1", "r2", "r3" };
            for (int i = 0; i < ids.Length; i++)
            {
                g.AddNode(new FlowNode { Id = ids[i] + "?", Label = "When: something (" + ids[i] + ")", Shape = FlowShape.Diamond, W = 190, H = 44 });
                g.AddNode(new FlowNode { Id = ids[i] + "a", Label = "cmd:X -> target", Shape = FlowShape.Box, W = 150, H = 30 });
            }
            g.AddNode(new FlowNode { Id = "end", Label = "Fallback (vanilla)", Shape = FlowShape.End, W = 130, H = 26 });
            g.AddEdge(new FlowEdge { FromId = "start", ToId = "r1?" });
            for (int i = 0; i < ids.Length; i++)
            {
                g.AddEdge(new FlowEdge { FromId = ids[i] + "?", ToId = ids[i] + "a", Label = "yes", Tone = FlowTone.Good });
                if (i + 1 < ids.Length) g.AddEdge(new FlowEdge { FromId = ids[i] + "?", ToId = ids[i + 1] + "?", Label = "no" });
            }
            g.AddEdge(new FlowEdge { FromId = "r3?", ToId = "end", Label = "no" });
            Assert.That(FlowLayout.Compute(g, 400, out _), Is.True);
            foreach (var n in g.Nodes)
                Assert.That(n.Cx - n.W * 0.5f, Is.GreaterThanOrEqualTo(0f),
                    $"{n.Id} hangs off the left edge (Cx={n.Cx}, W={n.W})");
            foreach (var n in g.Nodes)
                Assert.That(n.Cx + n.W * 0.5f, Is.LessThanOrEqualTo(400f),
                    $"{n.Id} hangs off the right edge (Cx={n.Cx}, W={n.W})");
            Assert.That(g.Node("start").Cx, Is.EqualTo(200f).Within(1f), "the root stays centred");
            Assert.That(g.Node("end").Cx, Is.EqualTo(200f).Within(1f), "the fallback stays centred");
        }

        [Test]
        public void Api47FlowViewBuildsBoxesAndClicksNodes()
        {
            Write("flow48", FlowLua, Toml("flow48", 48));
            var host = Load();
            var win = host.Find("flow48").OpenWindows[0];
            var item = win.Items[0];

            var layer = new VisualElement();
            layer.style.width = 900; layer.style.height = 600;
            var windows = new ModWindows(host);
            windows.AttachForTest(layer);
            windows.TickAnchored(new FFXU.Api.Snapshot(), hidden: false, battle: true, gameMenu: false, now: 1.0, paused: false);
            var root = windows.RootOfForTest(win);
            Assert.That(root, Is.Not.Null);
            var canvas = FindNamed(root, "mod-flow");
            Assert.That(canvas, Is.Not.Null, "the flow item draws its canvas");
            Assert.That(canvas.childCount, Is.EqualTo(4), "one box a node");
            Assert.That(FindNamed(canvas, "flow-node-a"), Is.Not.Null);
            Assert.That(FindNamed(canvas, "flow-node-c"), Is.Not.Null);

            windows.ClickFlowNodeForTest(win, 0, "b");
            Assert.That(_services.Logs("flow48"), Does.Contain("clicked b"));

            // an unchanged live path redraws nothing; a changed one does
            Assert.That(windows.FlowRedrawsForTest(win), Is.EqualTo(0));
            item.FlowPath = new[] { "a", "b" };
            item.Dirty = true; win.Dirty = true;
            windows.TickAnchored(new FFXU.Api.Snapshot(), hidden: false, battle: true, gameMenu: false, now: 1.1, paused: false);
            Assert.That(windows.FlowRedrawsForTest(win), Is.EqualTo(1));
        }

        private static MoonSharp.Interpreter.DynValue DynValue2(string s) => MoonSharp.Interpreter.DynValue.NewString(s);

        private static MoonSharp.Interpreter.DynValue ItemHandler(ModItem item) =>
            (MoonSharp.Interpreter.DynValue)typeof(ModItem)
                .GetField("Handler", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .GetValue(item);

        private static VisualElement FindNamed(VisualElement root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            foreach (var child in root.Children())
            {
                var found = FindNamed(child, name);
                if (found != null) return found;
            }
            return null;
        }

        // ---- the bundled mod: profile manager, rule editor and live flow (API 48) -------------------------------

        private string _sabData;
        private ModHost _sabHost;

        private ModHost LoadAutobattle()
        {
            _sabData = Path.Combine(_dir, "mod-data");
            Directory.CreateDirectory(_sabData);
            var host = new ModHost(_services, _state, id => id == "smart-autobattle" ? true : (bool?)false, () => 0);
            host.DataFolder = _sabData;
            host.LoadAll(_dir, Path.Combine(Application.streamingAssetsPath, "mods"));
            // the battle panel only opens in battle with F4 auto-battle on (its own guard)
            _state.Battle = true;
            _state.AutoBattle = true;
            host.FireAutoBattleChanged(true);
            _sabHost = host;
            var mod = host.Find("smart-autobattle");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        private ModWindow SabWindow(string id)
        {
            foreach (var w in _sabHost.Find("smart-autobattle").OpenWindows)
                if (w.Id == id) return w;
            return null;
        }

        private static int ItemIndex(ModWindow w, string id)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id == id) return i;
            return -1;
        }

        private string ProfileFile(string name) => Path.Combine(_sabData, "smart-autobattle", "profiles", name + ".txt");

        [Test]
        public void AutobattleManagerListsCreatesCopiesRenamesAndDeletesProfiles()
        {
            var host = LoadAutobattle();
            // seeded on first run
            foreach (var name in new[] { "default", "steal-first", "boss-safe", "plain" })
                Assert.That(File.Exists(ProfileFile(name)), Is.True, name + " seeded");

            Assert.That(SabWindow("manager"), Is.Null, "the manager stays shut until opened");

            // open it from the battle window's [Editor] button
            var panel = SabWindow("panel");
            Assert.That(panel, Is.Not.Null, "the battle window is open");
            host.Click(panel, ItemIndex(panel, "editor"));
            var manager = SabWindow("manager");
            Assert.That(manager, Is.Not.Null,
                "the manager opened; errors: " + string.Join("; ", _services.Errors));
            var listIdx = ItemIndex(manager, "profiles");
            Assert.That(listIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(manager.Items[listIdx].Rows, Does.Contain("default"));
            Assert.That(manager.Items[listIdx].Rows, Does.Contain("plain"));

            // create: a fresh profile with one fallback rule; the manager's selection moves to it (the battle
            // profile stays what it was until a name is clicked)
            host.Click(manager, ItemIndex(manager, "new"));
            Assert.That(File.Exists(ProfileFile("profile-1")), Is.True, "create wrote profile-1.txt");
            Assert.That(File.ReadAllText(ProfileFile("profile-1")), Does.Contain("fallback_rule"));

            // copy the active profile
            host.Click(manager, ItemIndex(manager, "copy"));
            Assert.That(File.Exists(ProfileFile("profile-1-copy")), Is.True, "copy wrote profile-1-copy.txt");

            // rename it (the sandbox has no rename: copy + delete)
            manager = SabWindow("manager");
            host.Click(manager, ItemIndex(manager, "rename"));
            Assert.That(File.Exists(ProfileFile("profile-1-renamed")), Is.True);
            Assert.That(File.Exists(ProfileFile("profile-1-copy")), Is.False, "the old name is gone");

            // delete asks first, then deletes on the second press
            manager = SabWindow("manager");
            host.Click(manager, ItemIndex(manager, "delete"));
            Assert.That(File.Exists(ProfileFile("profile-1-renamed")), Is.True, "the first Delete only arms");
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "delete"));
            Assert.That(File.Exists(ProfileFile("profile-1-renamed")), Is.False, "the second Delete deletes");

            // export + import through the sandbox's own files. Import opens a window that lists the export
            // folder's profile files; a click imports that file (under the next free name: profile-1 is taken)
            manager = SabWindow("manager");
            host.Click(manager, ItemIndex(manager, "export"));
            string exported = Path.Combine(_sabData, "smart-autobattle", "export", "profile-1.txt");
            Assert.That(File.Exists(exported), Is.True, "export copied the profile out");
            File.WriteAllText(exported, "# imported profile\nalways_rule\non imported_rule | any | always | fallback | default\n");
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "import"));
            var picker = SabWindow("import");
            Assert.That(picker, Is.Not.Null, "Import lists what is in the export folder; errors: " + string.Join("; ", _services.Errors));
            var filesIdx = ItemIndex(picker, "import-files");
            Assert.That(filesIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(picker.Items[filesIdx].Rows, Is.EqualTo(new[] { "profile-1" }), "the export folder's one profile file");
            host.Click(picker, filesIdx, 1);
            string imported = ProfileFile("profile-1-2");
            Assert.That(File.Exists(imported), Is.True, "import brought the file in");
            Assert.That(File.ReadAllText(imported), Does.Contain("imported_rule"));
            Assert.That(SabWindow("import"), Is.Null, "the list closes on the import");
        }

        [Test]
        public void AutobattleEditorCyclesFieldsAndMovesRules()
        {
            var host = LoadAutobattle();
            var panel = SabWindow("panel");
            host.Click(panel, ItemIndex(panel, "editor"));
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "edit"));
            var editor = SabWindow("editor");
            Assert.That(editor, Is.Not.Null, "Edit opened the rule editor");
            var rulesIdx = ItemIndex(editor, "rules");
            Assert.That(rulesIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(editor.Items[rulesIdx].Rows.Count, Is.GreaterThanOrEqualTo(2), "the default profile's rules are listed");

            string before = File.ReadAllText(ProfileFile("default"));
            int rowsBefore = editor.Items[rulesIdx].Rows.Count;

            // cycle the selected rule's character: any -> tidus, and the file follows
            host.Click(editor, ItemIndex(editor, "f-character"));
            string afterChar = File.ReadAllText(ProfileFile("default"));
            Assert.That(afterChar, Does.Contain("tidus"), "the character cycle reached the file");

            // cycle its action too
            host.Click(SabWindow("editor"), ItemIndex(SabWindow("editor"), "f-action"));
            Assert.That(File.ReadAllText(ProfileFile("default")), Does.Not.EqualTo(afterChar));

            // move the rule down: the order in the file swaps
            string[] linesBefore = File.ReadAllText(ProfileFile("default")).Split('\n');
            host.Click(SabWindow("editor"), ItemIndex(SabWindow("editor"), "r-down"));
            string[] linesAfter = File.ReadAllText(ProfileFile("default")).Split('\n');
            Assert.That(linesAfter, Is.Not.EqualTo(linesBefore), "the move rewrote the profile");

            // add a preset rule, then delete it again (the rule lists are drawn a slice a frame after a change:
            // review of B464; the file is written in the click)
            host.Click(SabWindow("editor"), ItemIndex(SabWindow("editor"), "add"));
            Assert.That(File.ReadAllText(ProfileFile("default")), Does.Contain("new_rule"), "added to the file at once");
            SabSettle(host);
            editor = SabWindow("editor");
            Assert.That(editor.Items[ItemIndex(editor, "rules")].Rows.Count, Is.EqualTo(rowsBefore + 1));
            host.Click(editor, ItemIndex(editor, "rules"), editor.Items[ItemIndex(editor, "rules")].Rows.Count);
            host.Click(SabWindow("editor"), ItemIndex(SabWindow("editor"), "r-del"));
            SabSettle(host);
            editor = SabWindow("editor");
            Assert.That(editor.Items[ItemIndex(editor, "rules")].Rows.Count, Is.EqualTo(rowsBefore), "the added rule is deleted again");
            Assert.That(File.ReadAllText(ProfileFile("default")), Does.Contain("on "), "the profile still parses as rules");
            Assert.That(before, Does.Contain("rikku_mug").Or.Contains("chest_steal"), "sanity: the seeded default was read");
        }

        [Test]
        public void AutobattleFlowWindowTracksTheLiveDecision()
        {
            var host = LoadAutobattle();
            var panel = SabWindow("panel");
            host.Click(panel, ItemIndex(panel, "editor"));
            var manager = SabWindow("manager");
            host.Click(manager, ItemIndex(manager, "flow"));
            SabSettle(host); // the chart's graph is built a slice a frame (review of B464)
            var flow = SabWindow("flow");
            Assert.That(flow, Is.Not.Null, "the flow window opened");
            var flowIdx = ItemIndex(flow, "chart");
            Assert.That(flowIdx, Is.GreaterThanOrEqualTo(0));
            var item = flow.Items[flowIdx];
            Assert.That(item.Kind, Is.EqualTo(ModItemKind.Flow));
            Assert.That(item.Flow.Nodes.Count, Is.GreaterThanOrEqualTo(5), "start, a diamond and an action a rule, the fallback");
            Assert.That(item.FlowPath, Is.Empty, "no turn decided yet");

            // a decision lights its rule's path: start -> its diamond -> its action
            var rules = new List<string>();
            foreach (var n in item.Flow.Nodes) if (n.Id.StartsWith("r", StringComparison.Ordinal) && n.Id.EndsWith("a", StringComparison.Ordinal)) rules.Add(n.Id);
            Assert.That(rules, Is.Not.Empty);
            var mod = host.Find("smart-autobattle");
            host.CallModForTest(mod, "sab_test_decide", DynValue2(rules[0].Substring(0, rules[0].Length - 1)));
            flow = SabWindow("flow");
            item = flow.Items[ItemIndex(flow, "chart")];
            Assert.That(item.FlowPath, Is.EqualTo(new[] { "start", rules[0].Substring(0, rules[0].Length - 1) + "?", rules[0] }),
                "the taken path is start, the rule's question, its action");
            // clicking a rule's box in the chart selects it in the editor
            host.ClickNode(flow, ItemIndex(flow, "chart"), rules[0]);
            Assert.That(SabWindow("editor"), Is.Not.Null, "the click opened the editor on that rule");
        }

        // B464 sent back: a row's value ran past the window's right edge (the Smarter Autobattle panel's Next
        // line). A row value wraps inside its window instead of overflowing it.
        [Test]
        public void ModWindowRowValueWrapsInsideTheWindow()
        {
            Write("wraprow",
                "ffxu.ui.window('panel', { title = 'Panel', anchor = 'top_right', width = 310, show = 'always', items = {\n" +
                "  { 'row', 'Next', 'Paused — press Step [O]   [skipped: chest_swap: no reserve thief in the party]', id = 'next' },\n" +
                "} })\n",
                Toml("wraprow", 2));
            var host = Load();
            var mod = host.Find("wraprow");
            Assert.That(mod.Running, Is.True, mod.Error);
            var win = mod.OpenWindows[0];

            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                for (int i = 0; i < 4; i++)
                {
                    views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: 1.0 + i * 0.05, paused: false);
                    panel.Layout();
                }

                var root = views.RootOfForTest(win);
                var value = root.Query<Label>().Where(l => l.text != null && l.text.StartsWith("Paused", StringComparison.Ordinal)).First();
                Assert.That(value, Is.Not.Null, "the Next value label");
                Assert.That(value.style.whiteSpace.value, Is.EqualTo(WhiteSpace.Normal), "the value wraps");
                Assert.That(value.style.flexShrink.value, Is.GreaterThanOrEqualTo(1f), "the value can shrink into the row");
                Assert.That(value.worldBound.xMax, Is.LessThanOrEqualTo(root.worldBound.xMax - 13f),
                    $"the wrapped value stays inside the window ({value.worldBound} in {root.worldBound})");
                Assert.That(value.worldBound.height, Is.GreaterThan(20f), "the long value takes a second line instead of clipping");
            }
        }

        // A second window on an anchor that is already taken must not land on the first one. This is every mod
        // window, not a special case for the autobattle editor: none of these set avoid_hud. The first window
        // keeps the anchor; later ones step aside, and a step that would leave the layer is clamped back in.
        [Test]
        public void ModWindowsSameAnchorCascadesInsteadOfStacking()
        {
            Write("cascade",
                "ffxu.ui.window('a', { title = 'A', anchor = 'center', width = 220, show = 'always', closable = true, items = { {'text', 'one'} } })\n" +
                "ffxu.ui.window('b', { title = 'B', anchor = 'center', width = 220, show = 'always', closable = true, items = { {'text', 'two'} } })\n" +
                "ffxu.ui.window('c', { title = 'C', anchor = 'center', width = 220, show = 'always', closable = true, items = { {'text', 'three'} } })\n" +
                "ffxu.ui.window('side', { title = 'Side', anchor = 'top_left', width = 160, show = 'always', items = { {'text', 'side'} } })\n" +
                "ffxu.ui.window('br1', { title = 'BR', anchor = 'bottom_right', width = 400, show = 'always', items = { {'text', 'edge'} } })\n" +
                "ffxu.ui.window('br2', { title = 'BR2', anchor = 'bottom_right', width = 400, show = 'always', items = { {'text', 'edge 2'} } })\n",
                Toml("cascade", 48));
            var host = Load();
            var mod = host.Find("cascade");
            Assert.That(mod.Running, Is.True, mod.Error);
            ModWindow a = null, b = null, c = null, side = null, br1 = null, br2 = null;
            foreach (var w in mod.OpenWindows)
            {
                if (w.Id == "a") a = w;
                if (w.Id == "b") b = w;
                if (w.Id == "c") c = w;
                if (w.Id == "side") side = w;
                if (w.Id == "br1") br1 = w;
                if (w.Id == "br2") br2 = w;
            }
            Assert.That(a, Is.Not.Null);
            Assert.That(b, Is.Not.Null);
            Assert.That(c, Is.Not.Null);
            Assert.That(a.AvoidHud, Is.False, "the cascade is not the avoid_hud opt-in");
            Assert.That(b.AvoidHud, Is.False);
            Assert.That(br2.AvoidHud, Is.False);

            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                for (int i = 0; i < 4; i++)
                {
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0 + i * 0.05, paused: false);
                    panel.Layout();
                }

                var ra = views.RootOfForTest(a).worldBound;
                var rb = views.RootOfForTest(b).worldBound;
                var rc = views.RootOfForTest(c).worldBound;
                var rs = views.RootOfForTest(side).worldBound;
                var r1 = views.RootOfForTest(br1).worldBound;
                var r2 = views.RootOfForTest(br2).worldBound;
                Assert.That(ra.width, Is.GreaterThan(1f), "laid out");
                float apart(Rect p, Rect q) =>
                    Mathf.Abs((p.x + p.width * 0.5f) - (q.x + q.width * 0.5f))
                    + Mathf.Abs((p.y + p.height * 0.5f) - (q.y + q.height * 0.5f));
                Assert.That(apart(ra, rb), Is.GreaterThan(16f),
                    $"a second center window must not land on the first (a={ra} b={rb})");
                // B464 sent back: the step was ~22 px on screen, so a window behind showed neither its title
                // nor its [×]. Each later window steps at least a title-bar height on both axes.
                void TitleAndCloseStayClear(Rect behindRect, VisualElement behindRoot, Rect frontRect, string name)
                {
                    var title = behindRoot.Query<Label>().Where(l => l.text == "A" || l.text == "B" || l.text == "C").First();
                    Assert.That(title, Is.Not.Null, $"{name}: title element");
                    var titleRect = title.worldBound;
                    Assert.That(titleRect.yMax, Is.LessThanOrEqualTo(frontRect.y + 0.5f),
                        $"{name}: the title bar of the window behind stays above the front window ({titleRect} vs {frontRect})");
                    var close = behindRoot.Q<Button>("mod-window-close");
                    Assert.That(close, Is.Not.Null, $"{name}: close button");
                    var closeRect = close.worldBound;
                    Assert.That(closeRect.yMax, Is.LessThanOrEqualTo(frontRect.y + 0.5f),
                        $"{name}: the [×] of the window behind stays above the front window ({closeRect} vs {frontRect})");
                    // The [×] sits at the top-right corner, so the part of the window behind that peeks out on the
                    // left holds its title, not the [×]; what must hold is that the two 40 px axes (title clear, and
                    // a real [×] at all) plus the opaque frame keep every behind-window control reachable.
                }
                TitleAndCloseStayClear(ra, views.RootOfForTest(a), rb, "b over a");
                TitleAndCloseStayClear(rb, views.RootOfForTest(b), rc, "c over b");
                Assert.That(apart(rb, rc), Is.GreaterThan(16f),
                    $"a third center window steps past the second (b={rb} c={rc})");
                Assert.That(apart(ra, rc), Is.GreaterThan(16f), $"the third is not back on the first (a={ra} c={rc})");
                Assert.That(rs.x, Is.EqualTo(16f).Within(1f), "a different anchor stays where it was asked");
                Assert.That(rs.y, Is.EqualTo(16f).Within(1f));
                foreach (var r in new[] { ra, rb, rc, rs, r1, r2 })
                {
                    Assert.That(r.x, Is.GreaterThanOrEqualTo(-0.5f), $"inside the layer, left ({r})");
                    Assert.That(r.y, Is.GreaterThanOrEqualTo(-0.5f), $"inside the layer, top ({r})");
                    Assert.That(r.xMax, Is.LessThanOrEqualTo(1280.5f), $"inside the layer, right ({r})");
                    Assert.That(r.yMax, Is.LessThanOrEqualTo(720.5f), $"inside the layer, bottom ({r})");
                }
                Assert.That(apart(r1, r2), Is.GreaterThan(16f),
                    $"a taken bottom_right anchor cascades too, still on screen (br1={r1} br2={r2})");
            }
        }
    }
}
