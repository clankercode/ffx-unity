// FFXU (review of lane B464, autobattle-editor): what the review found, each with the test that failed before its fix.
// The chart must hold a long profile (the host capped a flow at 48 nodes, and its own mod needed 2 a rule); the
// editor's windows open from Esc › Mods must show over the Esc menu; a deleted or renamed bundled profile stays gone;
// Import takes what the player put in the export folder; names the sandbox refuses are not offered; the editor refuses
// a profile it could not read whole instead of dropping lines; the frame's work is told when a file is refused; the
// shared cascade state goes when a window is hidden; FFXU's own panels and blitz cards keep their glass; an idle
// frame with the editor open allocates nothing; a long profile is picked, edited and shown a slice a frame (one click
// used to redraw everything in the click and stop the mod for its budget); a max-height window fits its layer
// with its frame; and a window that changes size is put again on its anchor.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const string Sab = "smart-autobattle";

        private List<string> SabToasts() =>
            _services.Calls.Where(c => c.StartsWith("toast " + Sab + ": ", StringComparison.Ordinal))
                .Select(c => c.Substring(("toast " + Sab + ": ").Length)).ToList();

        private string SabErrors() => string.Join("; ", _services.Errors.Where(e => e.StartsWith(Sab + ":", StringComparison.Ordinal)));

        /// <summary>Lets the mod's tasks run to their end, one resume a turn of the loop, as the game's next frames
        /// would: Smarter Autobattle reads a picked profile and draws what a click changed a slice a frame.</summary>
        private void SabSettle(ModHost host)
        {
            for (int i = 0; i < 400 && host.TasksRunning > 0; i++) host.ResumeTasks();
            Assert.That(host.TasksRunning, Is.EqualTo(0), "the mod's tasks end: a few frames of slices, never a loop");
        }

        /// <summary>The row of <paramref name="name"/> in the list <paramref name="listId"/> of the manager (or of the
        /// import picker): 1, as a click takes it; 0 when it is not listed.</summary>
        private int SabRow(string listId, string name)
        {
            var w = SabWindow(listId == "import-files" ? "import" : "manager");
            if (w == null) return 0;
            int idx = ItemIndex(w, listId);
            if (idx < 0) return 0;
            var rows = w.Items[idx].Rows;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] == name) return i + 1;
            return 0;
        }

        /// <summary>The battle panel's one list: its quick rules, a row a rule (-1 when the panel has none).</summary>
        private int SabQuickList()
        {
            var panel = SabWindow("panel");
            if (panel == null) return -1;
            for (int i = 0; i < panel.Count; i++)
                if (panel.Items[i].Kind == ModItemKind.List) return i;
            return -1;
        }

        /// <summary>Clicks and returns how long the click's own work took (EditMode milliseconds on this machine:
        /// logged by the tests, never asserted).</summary>
        private static double SabClick(ModHost host, ModWindow w, int index, int row = 0)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (row > 0) host.Click(w, index, row); else host.Click(w, index);
            clock.Stop();
            return clock.Elapsed.TotalMilliseconds;
        }

        /// <summary>The native side of an auto-battle turn, as the game gives it to the mod (the B432 tests have
        /// their own): the turn that is ready, and what the mod submits for it.</summary>
        private class SabTurnServices : Services, IModAutoBattle
        {
            public readonly FFXU.Runtime.UI.Battle.AutoBattleState AbState =
                new FFXU.Runtime.UI.Battle.AutoBattleState { InBattle = true, AutoBattle = true };
            public int Submits;
            /// <summary>Whether the mod is holding the game's turn (<c>ffxu.autobattle.hold</c>), and how often it asked.</summary>
            public bool Held;
            public int HoldCalls;

            public void Turn(uint seq, int actor)
            {
                AbState.Update++;
                AbState.TurnSeq = seq;
                AbState.Actor = actor;
                AbState.InBattle = true;
                AbState.AutoBattle = true;
                AbState.OverrideActive = true;
                AbState.TurnReady = true;
                AbState.InFlight = false;
            }

            public FFXU.Runtime.UI.Battle.AutoBattleState ReadAutoBattleState() => AbState;
            public string ResolveCommandName(int id) => "";
            public bool SetAutoBattleOverride(bool on) => true;
            public bool SubmitAutoBattle(uint turnSeq, int actor, int mode, int parentId, int cmdId, int targetActor)
            {
                if (!AbState.TurnReady || AbState.TurnSeq != turnSeq) return false;
                AbState.TurnReady = false;
                Submits++;
                return true;
            }
            public void AutoBattleOwnerChanged() { }
            public bool SetAutoBattleHold(bool on)
            {
                Held = on;
                HoldCalls++;
                return true;
            }
        }

        /// <summary>The same services with the mod's keys through FFXU's own table (<see cref="FFXU.Runtime.ModKeys"/>),
        /// as the player's game binds them: a key that FFXU, the game or another mod holds is refused.</summary>
        private sealed class SabKeyServices : SabTurnServices, IModServices
        {
            public readonly FFXU.Runtime.UserSettings Prefs = new FFXU.Runtime.UserSettings();

            string IModServices.BindKey(string modId, string modName, string name, string key, string label) =>
                FFXU.Runtime.ModKeys.Bind(Prefs, modId, modName, name, key, label);

            void IModServices.ReleaseKeys(string modId) => FFXU.Runtime.ModKeys.Release(modId);
        }

        /// <summary>A host of the mod on <paramref name="services"/> (its own auto-battle side: a turn can be given, and
        /// what the mod submits for it seen), on the given data folder, with the load budget's first calls spent.</summary>
        private ModHost SabHostOn(Services services, string data)
        {
            _sabData = data;
            Directory.CreateDirectory(data);
            var host = new ModHost(services, _state, id => id == Sab ? true : (bool?)false, () => 0) { DataFolder = data };
            host.LoadAll(_dir, Path.Combine(Application.streamingAssetsPath, "mods"));
            _state.Battle = true;
            _state.AutoBattle = true;
            host.FireAutoBattleChanged(true);
            _sabHost = host;
            var mod = host.Find(Sab);
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            for (int i = 0; i < ModHost.WarmUpCalls; i++) host.Fire(ModEvent.LookChanged);
            return host;
        }

        /// <summary>Smart Autobattle on the given data and store folders (a new host each time, as a game restart is).</summary>
        private ModHost AutobattleHost(string data, string store)
        {
            _sabData = data;
            Directory.CreateDirectory(data);
            var host = new ModHost(_services, _state, id => id == Sab ? true : (bool?)false, () => 0);
            host.DataFolder = data;
            host.StoreFolder = store;
            host.LoadAll(_dir, Path.Combine(Application.streamingAssetsPath, "mods"));
            _state.Battle = true;
            _state.AutoBattle = true;
            host.FireAutoBattleChanged(true);
            _sabHost = host;
            var mod = host.Find(Sab);
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        private void SabOpenManager(ModHost host)
        {
            var panel = SabWindow("panel");
            Assert.That(panel, Is.Not.Null, "the battle panel is open (in battle, F4 auto-battle on)");
            host.Click(panel, ItemIndex(panel, "editor"));
            Assert.That(SabWindow("manager"), Is.Not.Null, "the manager opened; errors: " + SabErrors());
        }

        private void SabOpenStack(ModHost host)
        {
            SabOpenManager(host);
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "edit"));
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "flow"));
            SabSettle(host); // the chart's graph is built a slice a frame, like everything else drawn from the rules
            Assert.That(SabWindow("editor"), Is.Not.Null, "the editor opened; errors: " + SabErrors());
            Assert.That(SabWindow("flow"), Is.Not.Null, "the chart opened; errors: " + SabErrors());
        }

        /// <summary>Clicks the row called <paramref name="name"/> of the list <paramref name="listId"/> of the manager
        /// (or of the import picker), then lets what the click asked for be drawn (<see cref="SabSettle"/>).</summary>
        private void SabSelect(ModHost host, string listId, string name)
        {
            var w = SabWindow(listId == "import-files" ? "import" : "manager");
            Assert.That(w, Is.Not.Null, "the window that lists " + name);
            int idx = ItemIndex(w, listId);
            Assert.That(idx, Is.GreaterThanOrEqualTo(0), "the list " + listId);
            var rows = w.Items[idx].Rows;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] == name) { host.Click(w, idx, i + 1); SabSettle(host); return; }
            Assert.Fail(name + " is not listed (the list holds: " + string.Join(", ", rows) + ")");
        }

        private static string RulesText(int count)
        {
            var text = new StringBuilder();
            for (int i = 1; i <= count; i++) text.Append("on rule").Append(i).Append(" | any | always | fallback | default\n");
            return text.ToString();
        }

        private void SabWriteProfile(string name, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ProfileFile(name)));
            File.WriteAllText(ProfileFile(name), text);
        }

        // ---- the chart ------------------------------------------------------------------------------------------

        // The host kept 48 nodes and 64 edges of a flow, and an edge to a node it had cut stopped the mod. The mod's
        // chart is start, a diamond and an action a rule, and the fallback: 24 rules were one too many.
        [Test]
        public void ReviewB464TheChartHoldsAFiftyRuleProfile()
        {
            var host = LoadAutobattle();
            host.Click(SabWindow("panel"), ItemIndex(SabWindow("panel"), "editor"));
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "flow"));
            SabSettle(host); // the chart's graph is built a slice a frame, like everything else drawn from the rules
            Assert.That(SabWindow("flow"), Is.Not.Null, "the chart opened on the default profile; errors: " + SabErrors());

            SabWriteProfile("fifty", RulesText(50));
            SabOpenManager(host); // built again, it lists the file that was just written
            SabSelect(host, "profiles", "fifty");
            var mod = host.Find(Sab);
            Assert.That(mod.Running, Is.True, "a 50-rule profile must not stop the mod: " + SabErrors());
            var flow = SabWindow("flow");
            Assert.That(flow, Is.Not.Null);
            var chart = flow.Items[ItemIndex(flow, "chart")];
            Assert.That(chart.Kind, Is.EqualTo(ModItemKind.Flow));
            Assert.That(chart.Flow.Nodes.Count, Is.EqualTo(102), "start, a diamond and an action a rule, the fallback");
            Assert.That(chart.Flow.Edges.Count, Is.EqualTo(101));
            Assert.That(chart.Flow.Nodes[101].Id, Is.EqualTo("end"), "the fallback is still the end of the chart");

            // laid out, and longer than its window: it scrolls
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
                var root = views.RootOfForTest(flow);
                Assert.That(root.worldBound.height, Is.GreaterThan(200f), "the chart window is laid out");
                Assert.That(root.worldBound.height, Is.LessThanOrEqualTo(696.5f), "no taller than the 720 px layer allows");
                var scroll = root.Q<ScrollView>("mod-flow-scroll");
                Assert.That(scroll, Is.Not.Null, "the chart's scroll view");
                Assert.That(scroll.contentContainer.worldBound.height,
                    Is.GreaterThan(scroll.contentViewport.worldBound.height + 200f),
                    $"the chart scrolls inside its window (content {scroll.contentContainer.worldBound.height:0} px, viewport {scroll.contentViewport.worldBound.height:0} px)");
                Assert.That(FindNamed(scroll, "flow-node-end"), Is.Not.Null, "the last box is built");
            }
        }

        // A graph past the host's caps is cut to what fits and says so; it never stops the mod.
        [Test]
        public void ReviewB464AFlowPastTheHostCapsIsCutAndSaysSo()
        {
            Write("bigflow", @"
local nodes, edges = {}, {}
for i = 1, 300 do nodes[i] = { id = 'n' .. i, label = 'N' .. i, w = 80, h = 22 } end
nodes[301] = { id = 'z', label = 'end', shape = 'end' }
for i = 1, 300 do edges[i] = { from = 'n' .. i, to = 'n' .. (i + 1) } end
ffxu.ui.window('bigflow', { title = 'Big', show = 'always', items = {
  { 'flow', { width = 300, nodes = nodes, edges = edges, path = { 'n1', 'n2' } } },
} })
", Toml("bigflow", 48));
            Write("manyedges", @"
local nodes, edges = {}, {}
for i = 1, 3 do nodes[i] = { id = 'n' .. i, label = 'N' .. i } end
for i = 1, 400 do edges[i] = { from = 'n1', to = 'n2' } end
ffxu.ui.window('many', { title = 'Many', show = 'always', items = { { 'flow', { width = 300, nodes = nodes, edges = edges } } } })
", Toml("manyedges", 48));
            var host = Load();
            var big = host.Find("bigflow");
            Assert.That(big.Running, Is.True, "a graph past the caps must not stop the mod: " + big.Error);
            var item = big.OpenWindows[0].Items[0];
            Assert.That(item.Flow.Nodes.Count, Is.EqualTo(ModHost.MaxFlowNodes), "the first nodes are kept");
            Assert.That(item.Flow.Nodes[item.Flow.Nodes.Count - 1].Id, Is.EqualTo("n" + ModHost.MaxFlowNodes));
            Assert.That(item.Flow.Edges.Count, Is.EqualTo(ModHost.MaxFlowNodes - 1), "an edge to a node that was cut goes with it");
            foreach (var e in item.Flow.Edges)
                Assert.That(e.From >= 0 && e.To >= 0 && e.From < item.Flow.Nodes.Count && e.To < item.Flow.Nodes.Count, Is.True,
                    "every kept edge is resolved");
            var many = host.Find("manyedges");
            Assert.That(many.Running, Is.True, many.Error);
            Assert.That(many.OpenWindows[0].Items[0].Flow.Edges.Count, Is.EqualTo(ModHost.MaxFlowEdges), "edges are cut to their cap");

            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.05, paused: false);
                var cut = FindNamed(views.RootOfForTest(big.OpenWindows[0]), "mod-flow-cut") as Label;
                Assert.That(cut, Is.Not.Null, "the chart says that it was cut");
                Assert.That(cut.text, Does.Contain((301 - ModHost.MaxFlowNodes).ToString()), "and how many nodes are not shown: " + cut.text);
                var cutEdges = FindNamed(views.RootOfForTest(many.OpenWindows[0]), "mod-flow-cut") as Label;
                Assert.That(cutEdges, Is.Not.Null, "a chart with its edges cut says so too");
                Assert.That(cutEdges.text, Does.Contain("edge"), cutEdges.text);
            }
        }

        // ---- over the Esc menu ----------------------------------------------------------------------------------

        // Esc › Mods › Profiles › Editor opens the manager, the editor and the chart. With show = "always" they were
        // windows hidden while the Esc menu is up: the buttons looked to do nothing.
        [Test]
        public void ReviewB464TheEditorsWindowsOpenOverTheEscMenu()
        {
            var host = LoadAutobattle();
            Assert.That(host.RunActionButton(Sab, "sab-prof-editor", "manager"), Is.Null, "the Mods page's Profile Manager button");
            Assert.That(host.RunActionButton(Sab, "sab-prof-editor", "rules"), Is.Null, "the Rule Editor button");
            Assert.That(host.RunActionButton(Sab, "sab-prof-editor", "chart"), Is.Null, "the Rule Flow Chart button");
            SabSettle(host);
            var mod = host.Find(Sab);
            Assert.That(mod.Running, Is.True, mod.Error + "; " + SabErrors());
            using (var panel = new ToastPanel())
            {
                var pcLayer = new VisualElement { name = UiOrder.PcOverlayLayerName };
                panel.Root.Add(pcLayer);
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root, pcLayer);
                var snap = new Snapshot();
                // the Esc menu is open (overlays hidden)
                views.SetPcMenu(true, false);
                views.TickAnchored(snap, hidden: true, battle: true, gameMenu: false, now: 1.0, paused: false);
                views.TickAnchored(snap, hidden: true, battle: true, gameMenu: false, now: 1.05, paused: false);
                panel.Layout();
                foreach (var id in new[] { "manager", "editor", "flow" })
                {
                    var root = views.RootOfForTest(SabWindow(id));
                    Assert.That(root, Is.Not.Null, id + " has its window");
                    Assert.That(root.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), id + " shows over the Esc menu");
                    Assert.That(root.parent, Is.SameAs(pcLayer), id + " is on the Esc menu's own layer");
                    Assert.That(root.resolvedStyle.backgroundColor.a, Is.EqualTo(1f).Within(0.01f), id + " is opaque over the menu's page");
                }
                // the menu closes: the windows stay, on the game's layer
                views.SetPcMenu(false, false);
                views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: 1.1, paused: false);
                panel.Layout();
                var manager = views.RootOfForTest(SabWindow("manager"));
                Assert.That(manager.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "the manager stays after the menu closes");
                Assert.That(manager.parent, Is.SameAs(panel.Root), "back on the game's own layer");
            }
        }

        // ---- profiles ------------------------------------------------------------------------------------------

        // The bundled profiles were seeded at every load, so deleting or renaming one in the manager did not stick: it
        // came back at the next mod load or game start.
        [Test]
        public void ReviewB464ADeletedOrRenamedBundledProfileStaysGone()
        {
            string data = Path.Combine(_dir, "mod-data"), store = Path.Combine(_dir, "store");
            var host = AutobattleHost(data, store);
            SabOpenManager(host);
            SabSelect(host, "profiles", "plain");
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "delete"));
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "delete"));
            Assert.That(File.Exists(ProfileFile("plain")), Is.False, "two presses delete");
            SabSelect(host, "profiles", "boss-safe");
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "rename"));
            Assert.That(File.Exists(ProfileFile("boss-safe-renamed")), Is.True, "rename is copy + delete");
            Assert.That(File.Exists(ProfileFile("boss-safe")), Is.False);

            // the game restarts: a new host on the same folders
            host.UnloadAll();
            var again = AutobattleHost(data, store);
            Assert.That(again.Find(Sab).Running, Is.True, again.Find(Sab).Error + "; " + SabErrors());
            Assert.That(File.Exists(ProfileFile("plain")), Is.False, "a deleted bundled profile is not seeded again");
            Assert.That(File.Exists(ProfileFile("boss-safe")), Is.False, "a renamed one is not either");
            Assert.That(File.Exists(ProfileFile("default")), Is.True, "the others are still there");
            Assert.That(File.Exists(ProfileFile("steal-first")), Is.True);
            Assert.That(File.Exists(ProfileFile("boss-safe-renamed")), Is.True);
            Assert.That(SabErrors(), Is.Empty);

            // a fresh player still gets them all
            var fresh = AutobattleHost(Path.Combine(_dir, "fresh-data"), Path.Combine(_dir, "fresh-store"));
            foreach (var name in new[] { "default", "steal-first", "boss-safe", "plain" })
                Assert.That(File.Exists(Path.Combine(_dir, "fresh-data", "smart-autobattle", "profiles", name + ".txt")), Is.True, name + " seeded on first run");
        }

        // Import read export/<the selected profile>.txt: a profile from anywhere else could not be brought in. The
        // button now lists what is in the export folder, and a click imports that file.
        [Test]
        public void ReviewB464ImportTakesWhatIsInTheExportFolder()
        {
            var host = LoadAutobattle();
            SabOpenManager(host);
            string export = Path.Combine(_sabData, "smart-autobattle", "export");
            Directory.CreateDirectory(export);
            File.WriteAllText(Path.Combine(export, "friend.txt"), "# a friend's profile\non friend_rule | any | always | defend | default\n");
            File.WriteAllText(Path.Combine(export, "second.txt"), "# another\non second_rule | any | always | defend | default\n");
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "import"));
            var picker = SabWindow("import");
            Assert.That(picker, Is.Not.Null, "Import opens a window listing the files to import; errors: " + SabErrors());
            var rows = picker.Items[ItemIndex(picker, "import-files")].Rows;
            Assert.That(rows, Is.EqualTo(new[] { "friend", "second" }), "every profile file of the export folder, by name");

            SabSelect(host, "import-files", "friend");
            Assert.That(File.Exists(ProfileFile("friend")), Is.True, "the file was imported under its own name");
            Assert.That(File.ReadAllText(ProfileFile("friend")), Does.Contain("friend_rule"));
            Assert.That(SabToasts(), Has.Some.Contains("imported friend"), "the import is told");
            Assert.That(SabWindow("import"), Is.Null, "the picker closed on the import");

            // importing it again never writes over the first: the copy gets the next free name
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "import"));
            SabSelect(host, "import-files", "friend");
            Assert.That(File.Exists(ProfileFile("friend-2")), Is.True, "the second import takes a fresh name");
            Assert.That(host.Find(Sab).Running, Is.True, SabErrors());
        }

        // The manager listed every *.txt in the profiles folder, whatever its name; one the sandbox will not read
        // (a space in the name) was shown and could not be opened, edited or exported.
        [Test]
        public void ReviewB464ProfileNamesTheSandboxRefusesAreNotOffered()
        {
            var host = LoadAutobattle();
            string profiles = Path.Combine(_sabData, "smart-autobattle", "profiles");
            Directory.CreateDirectory(profiles);
            File.WriteAllText(Path.Combine(profiles, "my profile.txt"), "on x | any | always | fallback | default\n");
            File.WriteAllText(Path.Combine(profiles, "notes.md"), "not a profile");
            File.WriteAllText(Path.Combine(profiles, "good-one_2.txt"), "on y | any | always | fallback | default\n");
            SabOpenManager(host);
            var manager = SabWindow("manager");
            var rows = manager.Items[ItemIndex(manager, "profiles")].Rows;
            Assert.That(rows, Does.Contain("good-one_2"), "a name the sandbox takes is listed");
            Assert.That(rows, Does.Not.Contain("my profile"), "one it refuses is not");
            Assert.That(rows, Does.Not.Contain("notes"), "nor a file that is not a profile");
        }

        // A profile with a line the mod could not read was said in a toast, and then the first change in the editor
        // rewrote the file without that line. The editor now refuses the profile until the file is fixed.
        [Test]
        public void ReviewB464TheEditorRefusesAProfileItCouldNotReadWhole()
        {
            var host = LoadAutobattle();
            const string broken = "# hand-edited\non good_rule | any | always | fallback | default\non bad_rule | any | always | no_such_action | default\n";
            SabWriteProfile("broken", broken);
            SabOpenManager(host);
            SabSelect(host, "profiles", "broken");
            Assert.That(SabToasts(), Has.Some.Contains("profile has 1 bad line"), "one bad line, said in the singular: "
                + string.Join(" | ", SabToasts()));
            Assert.That(host.Find(Sab).Running, Is.True, "a bad file is refused, never an exception: " + SabErrors());

            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "edit"));
            var editor = SabWindow("editor");
            Assert.That(editor, Is.Not.Null, "the editor opens to say it");
            Assert.That(ItemIndex(editor, "f-enabled"), Is.EqualTo(-1), "no edit buttons while the file has a line the mod could not read");
            Assert.That(ItemIndex(editor, "add"), Is.EqualTo(-1), "no Add Rule either");
            Assert.That(ItemIndex(editor, "r-del"), Is.EqualTo(-1));
            Assert.That(editor.Items.Any(i => i.Kind == ModItemKind.Text && i.Text.Contains("could not read")), Is.True,
                "the editor says why it edits nothing: " + string.Join(" | ", editor.Items.Where(i => i.Kind == ModItemKind.Text).Select(i => i.Text)));
            Assert.That(File.ReadAllText(ProfileFile("broken")), Is.EqualTo(broken), "the file is left as it was");

            // the battle panel's quick list still reaches toggle_rule: refused the same way
            var panel = SabWindow("panel");
            int quick = -1;
            for (int i = 0; i < panel.Count; i++)
                if (panel.Items[i].Kind == ModItemKind.List && panel.Items[i].Rows.Count == 1) { quick = i; break; }
            Assert.That(quick, Is.GreaterThanOrEqualTo(0), "the panel's quick rule list holds the one rule that was read");
            int before = SabToasts().Count;
            host.Click(panel, quick, 1);
            Assert.That(File.ReadAllText(ProfileFile("broken")), Is.EqualTo(broken),
                "a change from the battle panel is refused too: the line the player wrote stays in the file");
            var refused = SabToasts().Skip(before).ToList();
            Assert.That(refused, Has.Some.Contains("not saved"), "and it is said: " + string.Join(" | ", refused));
            Assert.That(host.Find(Sab).Running, Is.True, SabErrors());

            // fixed by hand and picked again, it edits again
            int toastsBefore = SabToasts().Count;
            File.WriteAllText(ProfileFile("broken"), broken.Replace("no_such_action", "defend"));
            SabSelect(host, "profiles", "broken");
            var since = SabToasts().Skip(toastsBefore).ToList();
            Assert.That(since, Has.None.Contains("bad line"), "the fixed file reads clean: " + string.Join(" | ", since));
            Assert.That(ItemIndex(SabWindow("editor"), "f-enabled"), Is.GreaterThanOrEqualTo(0), "the edit buttons are back");
        }

        // New / Copy / Rename / Import / Delete ignored what the sandbox answered. A refused write (the mod's folder
        // is at its file cap) was toasted as a new profile that did not exist.
        [Test]
        public void ReviewB464ARefusedProfileWriteIsToldAsOne()
        {
            var host = LoadAutobattle();
            string root = Path.Combine(_sabData, "smart-autobattle");
            for (int i = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length; i < ModHost.MaxFilesPerMod; i++)
                File.WriteAllText(Path.Combine(root, "junk" + i + ".txt"), "x");
            SabOpenManager(host);
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "new"));
            Assert.That(File.Exists(ProfileFile("profile-1")), Is.False, "the sandbox is full, so the file is refused");
            Assert.That(host.Find(Sab).Running, Is.True, SabErrors());
            Assert.That(SabToasts(), Has.Some.Contains("not saved"), "the refusal is told: " + string.Join(" | ", SabToasts()));
            Assert.That(SabToasts(), Has.None.Contains("new profile"), "nothing says a profile was made");
            var manager = SabWindow("manager");
            Assert.That(manager.Items[ItemIndex(manager, "profiles")].Rows, Does.Not.Contain("profile-1"));
            Assert.That(manager.Items[ItemIndex(manager, "copy")].Id, Is.EqualTo("copy"), "the manager still works");
        }

        // Deleting the active profile silently made its neighbour the battle profile, and an open editor kept showing
        // the deleted profile's rules.
        [Test]
        public void ReviewB464DeletingTheActiveProfileSaysWhichOneTookOver()
        {
            var host = LoadAutobattle();
            SabOpenStack(host);
            Assert.That(SabWindow("editor").Title, Is.EqualTo("Edit Profile: default"));
            SabSelect(host, "profiles", "default");
            int toastsBefore = SabToasts().Count;
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "delete"));
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "delete"));
            Assert.That(File.Exists(ProfileFile("default")), Is.False);
            SabSettle(host); // the profile that takes over is read a slice a frame, as a pick is
            var since = SabToasts().Skip(toastsBefore).ToList();
            Assert.That(since, Has.Some.Contains("profile boss-safe"), "the profile that took over is told: " + string.Join(" | ", since));
            Assert.That(SabWindow("editor").Title, Is.EqualTo("Edit Profile: boss-safe"), "an open editor shows the profile that took over");
            Assert.That(SabWindow("flow").Title, Is.EqualTo("Rule Flow: boss-safe"));
            Assert.That(host.Find(Sab).Running, Is.True, SabErrors());
        }

        // ---- the shared cascade ---------------------------------------------------------------------------------

        // A window hidden with its cascade step (a movie, a room change) kept the step for good when the window it had
        // stepped from was gone: it was the first on its anchor and still sat 40 px aside.
        [Test]
        public void ReviewB464AWindowThatIsFirstAgainIsBackOnItsAnchor()
        {
            Write("resets",
                "ffxu.ui.window('a', { title = 'A', anchor = 'center', width = 220, show = 'always', closable = true, items = { {'text','one'} } })\n" +
                "ffxu.ui.window('b', { title = 'B', anchor = 'center', width = 220, show = 'always', closable = true, items = { {'text','two'} } })\n",
                Toml("resets", 48));
            var host = Load();
            var mod = host.Find("resets");
            Assert.That(mod.Running, Is.True, mod.Error);
            var a = mod.OpenWindows[0];
            var b = mod.OpenWindows[1];
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick(bool hidden, int times)
                {
                    for (int i = 0; i < times; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden, battle: false, gameMenu: false, now, paused: false);
                        panel.Layout();
                    }
                }
                void Centred(ModWindow w, string what)
                {
                    var r = views.RootOfForTest(w).worldBound;
                    Assert.That(r.xMin + r.width * 0.5f, Is.EqualTo(640f).Within(1f), what + ": centred across");
                    Assert.That(r.yMin + r.height * 0.5f, Is.EqualTo(360f).Within(1f), what + ": centred down");
                }
                Tick(false, 4);
                Centred(a, "the first window keeps the anchor");
                var ra = views.RootOfForTest(a).worldBound;
                var rb = views.RootOfForTest(b).worldBound;
                Assert.That(rb.xMin - ra.xMin, Is.GreaterThan(16f), "the second window steps aside");
                Assert.That(rb.yMin - ra.yMin, Is.GreaterThan(16f), "the second window steps aside");

                // both hidden together (a movie, the Esc menu's other screens), the first closes meanwhile, the other shows again
                Tick(true, 2);
                Assert.That(views.RootOfForTest(b).resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "hidden");
                host.CloseByPlayer(a);
                Tick(false, 4);
                Assert.That(views.RootOfForTest(a), Is.Null, "the closed window is gone");
                Assert.That(views.RootOfForTest(b).resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "the other is shown again");
                Centred(b, "the window that is first on its anchor again is back on it");
            }
        }

        // The editor's three windows on three screens: inside the layer, the first on its anchor, the same places
        // every time the stack is opened, and nothing of them left after the mod reloads.
        [Test]
        public void ReviewB464TheEditorStackStaysInsideThreeScreensAndDoesNotDrift()
        {
            var host = LoadAutobattle();
            SabOpenStack(host);
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick(int times)
                {
                    for (int i = 0; i < times; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now, paused: false);
                        panel.Layout();
                    }
                }
                var ids = new[] { "manager", "editor", "flow" };
                Dictionary<string, Rect> Measure()
                {
                    Tick(4);
                    var rects = new Dictionary<string, Rect>();
                    foreach (var id in ids)
                    {
                        var root = views.RootOfForTest(SabWindow(id));
                        Assert.That(root, Is.Not.Null, id + "'s window");
                        Assert.That(root.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), id + " is shown");
                        rects[id] = root.worldBound;
                    }
                    return rects;
                }
                string Describe(Dictionary<string, Rect> rects) =>
                    string.Join("; ", ids.Select(id => id + " " + rects[id].x.ToString("0") + "," + rects[id].y.ToString("0") + " "
                        + rects[id].width.ToString("0") + "x" + rects[id].height.ToString("0")));
                string Boxes() =>
                    string.Join("; ", ids.Select(id =>
                    {
                        var root = views.RootOfForTest(SabWindow(id));
                        return id + " box " + root.layout.height.ToString("0") + " max " + root.resolvedStyle.maxHeight.value.ToString("0")
                            + " pad " + (root.resolvedStyle.paddingTop + root.resolvedStyle.paddingBottom).ToString("0")
                            + " border " + (root.resolvedStyle.borderTopWidth + root.resolvedStyle.borderBottomWidth).ToString("0");
                    }));
                void Inside(Dictionary<string, Rect> rects, float w, float h, string where)
                {
                    foreach (var id in ids)
                    {
                        var r = rects[id];
                        Assert.That(r.x, Is.GreaterThanOrEqualTo(7.5f), where + ": " + id + " inside the left edge (" + Describe(rects) + ")");
                        Assert.That(r.y, Is.GreaterThanOrEqualTo(7.5f), where + ": " + id + " inside the top edge (" + Describe(rects) + ")");
                        Assert.That(r.xMax, Is.LessThanOrEqualTo(w - 7.5f), where + ": " + id + " inside the right edge (" + Describe(rects) + ")");
                        Assert.That(r.yMax, Is.LessThanOrEqualTo(h - 7.5f), where + ": " + id + " inside the bottom edge (" + Describe(rects) + ")");
                    }
                    var first = rects["manager"];
                    Assert.That(first.xMin + first.width * 0.5f, Is.EqualTo(w * 0.5f).Within(1f), where + ": the manager keeps the centre");
                    Assert.That(first.yMin + first.height * 0.5f, Is.EqualTo(h * 0.5f).Within(1f), where + ": the manager keeps the centre");
                }
                // which windows' title bars a later window of the stack covers (the log of this test keeps the numbers;
                // asserted at the end, so that every size is measured first)
                var report = new StringBuilder();
                float worst = 0f;
                void Covered(Dictionary<string, Rect> rects, string where)
                {
                    for (int i = 0; i < ids.Length - 1; i++)
                    {
                        var band = new Rect(rects[ids[i]].x, rects[ids[i]].y, rects[ids[i]].width, 28f);
                        for (int j = i + 1; j < ids.Length; j++)
                        {
                            var over = rects[ids[j]];
                            float overlap = Mathf.Max(0f, Mathf.Min(band.xMax, over.xMax) - Mathf.Max(band.xMin, over.xMin))
                                * Mathf.Max(0f, Mathf.Min(band.yMax, over.yMax) - Mathf.Max(band.yMin, over.yMin));
                            float pct = 100f * overlap / (band.width * band.height);
                            if (pct > worst) worst = pct;
                            string line = where + ": " + ids[j] + " covers " + pct.ToString("0") + "% of " + ids[i] + "'s title bar";
                            TestContext.Out.WriteLine(line);
                            report.Append(line).Append("; ");
                        }
                    }
                }

                var at720 = Measure();
                TestContext.Out.WriteLine("stack 1280x720: " + Describe(at720) + " | " + Boxes());
                // The chart is the tall one: its content is capped at what the layer leaves (720 less the 24 px
                // margin), and UI Toolkit's max-height is the content box, so its frame came on top (the window stood
                // 717 px in a 720 px layer, 3 px from its bottom edge).
                var flowRoot = views.RootOfForTest(SabWindow("flow"));
                Assert.That(flowRoot.layout.height, Is.GreaterThan(600f), "the chart is capped (its content is taller than the layer): " + Boxes());
                Assert.That(flowRoot.layout.height, Is.LessThanOrEqualTo(696.5f), "the chart window is at most the layer less its margin, frame included: " + Boxes());
                Inside(at720, 1280f, 720f, "1280x720");
                Covered(at720, "1280x720");

                // closed and opened again a dozen times: each window lands where it did the first time
                for (int round = 0; round < 12; round++)
                {
                    host.CloseByPlayer(SabWindow("flow"));
                    host.CloseByPlayer(SabWindow("editor"));
                    host.CloseByPlayer(SabWindow("manager"));
                    Tick(2);
                    Assert.That(views.RootOfForTest(SabWindow("panel")), Is.Not.Null);
                    SabOpenStack(host);
                    var again = Measure();
                    Assert.That(Describe(again), Is.EqualTo(Describe(at720)), "round " + round + ": the stack drifted");
                }

                panel.Root.style.width = 1920;
                panel.Root.style.height = 1080;
                var at1080 = Measure();
                Inside(at1080, 1920f, 1080f, "1920x1080");
                TestContext.Out.WriteLine("stack 1920x1080: " + Describe(at1080));
                Covered(at1080, "1920x1080");

                panel.Root.style.width = 2738;
                panel.Root.style.height = 1338;
                var atBig = Measure();
                Inside(atBig, 2738f, 1338f, "2738x1338");
                TestContext.Out.WriteLine("stack 2738x1338: " + Describe(atBig));
                Covered(atBig, "2738x1338");
                // The cascade's own promise: the window behind keeps its title and its [×] on show. A 40 px step the
                // screen edge took back is no step: at 720 px the editor landed on the manager whole.
                Assert.That(worst, Is.LessThanOrEqualTo(10f), "a window of the stack may hide at most a tenth of the title bar of the one behind it: " + report);

                // the mod reloads: its windows go with it
                var oldManager = SabWindow("manager");
                host.Reload(Sab);
                Tick(2);
                Assert.That(views.RootOfForTest(oldManager), Is.Null, "nothing of the old stack is left to place");
                Assert.That(SabWindow("manager"), Is.Null, "the reloaded mod starts with its windows shut");
                Assert.That(_services.Errors.Where(e => e.StartsWith(Sab + ":", StringComparison.Ordinal)), Is.Empty);
            }
        }

        // ---- FFXU's own glass -----------------------------------------------------------------------------------

        // The lane made ffxu.uss's .ui-panel, .blitz-card and .blitz-card-classic opaque "to match" its mod-window rule.
        // Mod windows take their colour from an inline style, so the classes did not need to change; what changed was
        // FFXU's own panels and B180's blitz cards.
        [Test]
        public void ReviewB464PanelsAndBlitzCardsKeepTheGlassTheyHad()
        {
            using (var panel = new ToastPanel())
            {
                var plain = new VisualElement { name = "probe-panel" };
                plain.AddToClassList("ui-panel");
                var card = new VisualElement { name = "probe-card" };
                card.AddToClassList("blitz-card");
                var classic = new VisualElement { name = "probe-card-classic" };
                classic.AddToClassList("blitz-card");
                classic.AddToClassList("blitz-card-classic");
                foreach (var e in new VisualElement[] { plain, card, classic })
                {
                    e.style.width = 200;
                    e.style.height = 100;
                    panel.Root.Add(e);
                }
                panel.Layout();
                Assert.That(plain.resolvedStyle.backgroundColor.a, Is.EqualTo(0.96f).Within(0.01f),
                    ".ui-panel (FFXU's menus, the mods' windows' class) was alpha 0.96 before this lane");
                Assert.That(card.resolvedStyle.backgroundColor.a, Is.EqualTo(0.80f).Within(0.01f),
                    ".blitz-card (B180's blitz tech and setup cards) was alpha 0.80 before this lane");
                Assert.That(classic.resolvedStyle.backgroundColor.a, Is.EqualTo(0.72f).Within(0.01f),
                    ".blitz-card-classic was alpha 0.72 before this lane");
            }
        }

        // ---- cost -----------------------------------------------------------------------------------------------

        // With the manager, the editor and the chart open and nothing changing, a frame of the windows' own work
        // allocates nothing and restyles no box.
        [Test]
        public void ReviewB464AnIdleFrameWithTheEditorOpenAllocatesNothing()
        {
            var host = LoadAutobattle();
            SabOpenStack(host);
            Assert.That(host.TasksRunning, Is.EqualTo(0), "nothing of the stack is left to draw once it is shown");
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                for (int i = 0; i < 6; i++)
                {
                    now += 0.05;
                    views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now, paused: false);
                    panel.Layout();
                }
                int redraws = views.FlowRedrawsForTest(SabWindow("flow"));
                Allocations.None("an idle frame of the mod windows with the manager, the editor and the chart open", () =>
                {
                    for (int i = 0; i < 4; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now, paused: false);
                    }
                });
                Assert.That(views.FlowRedrawsForTest(SabWindow("flow")), Is.EqualTo(redraws), "idle frames restyle no box of the chart");

                // What an idle tick of the mod windows costs with the manager, the editor and the chart open and with them
                // shut. Logged, not asserted: an EditMode tick is not a player frame, and its time is the machine's load's.
                var clock = new System.Diagnostics.Stopwatch();
                double Ticks(int count)
                {
                    clock.Restart();
                    for (int i = 0; i < count; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now, paused: false);
                    }
                    clock.Stop();
                    return clock.Elapsed.TotalMilliseconds * 1000.0 / count;
                }
                Ticks(400);
                double open = Ticks(4000);
                host.CloseByPlayer(SabWindow("flow"));
                host.CloseByPlayer(SabWindow("editor"));
                host.CloseByPlayer(SabWindow("manager"));
                for (int i = 0; i < 2; i++) { now += 0.05; views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now, paused: false); }
                Ticks(400);
                double shut = Ticks(4000);
                TestContext.Out.WriteLine($"idle tick of the mod windows: {open:0.0} us with the manager, editor and chart open (the battle panel only: {shut:0.0} us)");
            }
        }

        // ---- a long profile: a slice a frame -----------------------------------------------------------------

        // One click on a 50-rule profile read the file and redrew the Esc menu, the battle panel, the rule editor and
        // the chart in the click itself: 15 ms on this machine, and the mod was stopped for going over an event's
        // budget (4 ms). The click now only asks: a task reads the profile a slice a frame, and everything drawn from
        // the rules is built the same way (app:redraw), then shown.
        [Test]
        public void ReviewB464PickingALongProfileKeepsTheModRunning()
        {
            var host = LoadAutobattle();
            SabOpenStack(host);
            var mod = host.Find(Sab);
            SabWriteProfile("fifty", RulesText(50));
            SabOpenManager(host);
            var manager = SabWindow("manager");
            double click = SabClick(host, manager, ItemIndex(manager, "profiles"), SabRow("profiles", "fifty"));
            SabSettle(host);
            TestContext.Out.WriteLine($"the click that picks a 50-rule profile: {click:0.00} ms of its own (EditMode)");
            Assert.That(mod.Running, Is.True, "a 50-rule profile must not stop the mod: " + SabErrors());
            Assert.That(mod.StoppedForBudget, Is.False, "nor be stopped for its budget");
            var editor = SabWindow("editor");
            Assert.That(editor.Title, Is.EqualTo("Edit Profile: fifty"), "the open editor shows the profile picked");
            Assert.That(editor.Items[ItemIndex(editor, "rules")].Rows.Count, Is.EqualTo(50));
            var flow = SabWindow("flow");
            Assert.That(flow.Title, Is.EqualTo("Rule Flow: fifty"));
            Assert.That(flow.Items[ItemIndex(flow, "chart")].Flow.Nodes.Count, Is.EqualTo(102), "the chart was built again for it");
            var panel = SabWindow("panel");
            Assert.That(panel.Title, Is.EqualTo("Smarter Autobattle · fifty"), "and the battle panel");
            Assert.That(panel.Items[SabQuickList()].Rows.Count, Is.EqualTo(50), "and the battle panel's quick rules");
            Assert.That(SabToasts(), Has.Some.Contains("profile fifty"), "the pick is said, as before: " + string.Join(" | ", SabToasts()));
            Assert.That(SabErrors(), Is.Empty);
        }

        // The same for an edit: each of the editor's buttons saved and redrew every window in the click. The click is
        // now a save and a request; the windows follow a few frames later, all from the same rules.
        [Test]
        public void ReviewB464EditingALongProfileKeepsTheModRunning()
        {
            var host = LoadAutobattle();
            SabOpenStack(host);
            var mod = host.Find(Sab);
            SabWriteProfile("fifty", RulesText(50));
            SabOpenManager(host);
            SabSelect(host, "profiles", "fifty");
            string[] Lines() => File.ReadAllLines(ProfileFile("fifty")).Where(l => l.StartsWith("on ", StringComparison.Ordinal) || l.StartsWith("off ", StringComparison.Ordinal)).ToArray();
            var clock = new StringBuilder();
            double Click(string what, ModWindow w, int index, int row = 0)
            {
                double ms = SabClick(host, w, index, row);
                SabSettle(host);
                Assert.That(mod.Running, Is.True, what + ": " + SabErrors());
                Assert.That(mod.StoppedForBudget, Is.False, what);
                clock.Append(what).Append(' ').Append(ms.ToString("0.00")).Append(" ms; ");
                return ms;
            }
            ModItem Chart() => SabWindow("flow").Items[ItemIndex(SabWindow("flow"), "chart")];
            var editor = SabWindow("editor");
            int rules = ItemIndex(editor, "rules");
            Assert.That(editor.Items[rules].Rows.Count, Is.EqualTo(50));

            // the field buttons of rule 30: its character, cycled
            host.Click(editor, rules, 30);
            Click("character cycle", editor, ItemIndex(editor, "f-character"));
            Assert.That(Lines()[29], Does.Contain("| tidus "), "the click saved at once (the file is written in the click)");
            editor = SabWindow("editor");
            Assert.That(editor.Items[ItemIndex(editor, "rules")].Rows[29], Does.Contain("tidus"), "the editor's row 30");
            Assert.That(editor.Items[ItemIndex(editor, "f-character")].Text, Is.EqualTo("Character: tidus"));
            Assert.That(Chart().Flow.Node("r30?").Label, Does.EndWith("(Tidus)"), "the chart's rule 30: " + Chart().Flow.Node("r30?").Label);

            // a toggle from the battle panel's quick list
            Click("quick toggle", SabWindow("panel"), SabQuickList(), 5);
            Assert.That(Lines()[4], Does.StartWith("off "), "saved at once");
            Assert.That(SabWindow("panel").Items[SabQuickList()].Rows[4], Does.StartWith("[OFF]"), "the battle panel's row 5");
            editor = SabWindow("editor");
            Assert.That(editor.Items[ItemIndex(editor, "rules")].Rows[4], Does.Contain("[off]"), "the editor's row 5");
            Assert.That(Chart().Flow.Node("r5?").Muted, Is.True, "the chart's rule 5 is muted");
            Assert.That(Chart().Flow.Nodes.Count, Is.EqualTo(102), "the chart is not laid on its old self");

            // a toggle from the Esc menu's own rule row
            Assert.That(host.RunActionButton(Sab, "sab-rule-12", "tog"), Is.Null, "the Mods page's toggle of rule 12");
            SabSettle(host);
            Assert.That(Lines()[11], Does.StartWith("off "), "the menu's button edits the same profile");

            // move rule 30 up, then delete the rule that is then 29 (the one that moved)
            editor = SabWindow("editor");
            host.Click(editor, rules, 30);
            Click("move up", editor, ItemIndex(editor, "r-up"));
            Assert.That(Lines()[28], Does.Contain("rule30"), "rule 30 is the 29th line now");
            Assert.That(Lines()[29], Does.Contain("rule29"));
            editor = SabWindow("editor");
            Assert.That(editor.Items[ItemIndex(editor, "rules")].Rows[28], Does.StartWith("29 [on] tidus: always"), "the editor's row 29 is the rule that moved");
            Click("delete rule", editor, ItemIndex(editor, "r-del"));
            Assert.That(Lines().Length, Is.EqualTo(49), "saved at once");
            Assert.That(Lines()[28], Does.Contain("rule29"), "the rule that moved is gone");
            Assert.That(SabWindow("editor").Items[ItemIndex(SabWindow("editor"), "rules")].Rows.Count, Is.EqualTo(49));
            Assert.That(SabWindow("panel").Items[SabQuickList()].Rows.Count, Is.EqualTo(49));
            Assert.That(Chart().Flow.Nodes.Count, Is.EqualTo(100));
            TestContext.Out.WriteLine("edits of a 50-rule profile, the click's own work each (EditMode): " + clock);
            Assert.That(SabErrors(), Is.Empty);
        }

        // A pick does not change what is in use until the new profile has been read whole, a slice a frame. Meanwhile
        // the windows keep the profile in use (never half of each), a second pick supersedes the first, an edit made
        // meanwhile keeps the profile in use (it is what the windows showed, and what the click was made on), and
        // nothing is saved under the name of a profile that was just deleted.
        [Test]
        public void ReviewB464TheProfileInUseStaysWholeUntilAnotherIsRead()
        {
            var host = LoadAutobattle();
            SabOpenStack(host);
            var mod = host.Find(Sab);
            SabWriteProfile("fifty", RulesText(50));
            SabWriteProfile("seven", RulesText(7));
            SabOpenManager(host);
            SabSelect(host, "profiles", "default");

            // the click returns before the profile is in use
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "profiles"), SabRow("profiles", "fifty"));
            Assert.That(host.TasksRunning, Is.EqualTo(1), "the pick started a read");
            Assert.That(mod.Running, Is.True, SabErrors());
            Assert.That(SabWindow("editor").Title, Is.EqualTo("Edit Profile: default"), "the profile in use is the one the windows showed");
            int frames = 0;
            double longest = 0;
            var clock = new System.Diagnostics.Stopwatch();
            while (host.TasksRunning > 0 && frames < 400)
            {
                clock.Restart();
                host.ResumeTasks();
                clock.Stop();
                if (clock.Elapsed.TotalMilliseconds > longest) longest = clock.Elapsed.TotalMilliseconds;
                frames++;
                Assert.That(mod.Running, Is.True, "frame " + frames + ": " + SabErrors());
            }
            Assert.That(frames, Is.GreaterThanOrEqualTo(3), "a 50-rule profile is read and drawn in slices, not in one go");
            Assert.That(frames, Is.LessThanOrEqualTo(60), "and in a few frames, not a hundred");
            TestContext.Out.WriteLine($"a 50-rule pick: {frames} frames of slices, the longest {longest:0.00} ms (EditMode)");
            Assert.That(SabWindow("editor").Title, Is.EqualTo("Edit Profile: fifty"));

            // a second pick while the first is being read: the first is not adopted
            int toastsBefore = SabToasts().Count;
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "profiles"), SabRow("profiles", "default"));
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "profiles"), SabRow("profiles", "seven"));
            SabSettle(host);
            var since = SabToasts().Skip(toastsBefore).ToList();
            Assert.That(SabWindow("editor").Title, Is.EqualTo("Edit Profile: seven"), "the last pick is the one in use");
            Assert.That(since, Has.Some.Contains("profile seven"), string.Join(" | ", since));
            Assert.That(since, Has.None.Contains("profile default"), "the pick it superseded is not adopted, nor said");

            // an edit while a profile is being read keeps the profile in use
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "profiles"), SabRow("profiles", "fifty"));
            Assert.That(host.TasksRunning, Is.EqualTo(1), "fifty is being read");
            var editor = SabWindow("editor");
            host.Click(editor, ItemIndex(editor, "f-character"));
            Assert.That(File.ReadAllText(ProfileFile("seven")), Does.Contain("| tidus "), "the edit saved to the profile the windows showed");
            SabSettle(host);
            Assert.That(SabWindow("editor").Title, Is.EqualTo("Edit Profile: seven"), "the edit kept it as the profile in use: fifty was not adopted");
            Assert.That(SabWindow("editor").Items[ItemIndex(SabWindow("editor"), "rules")].Rows[0], Does.Contain("tidus"));

            // the profile in use is deleted: another is read for it, and an edit meanwhile saves nothing under its name
            SabSelect(host, "profiles", "seven");
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "delete"));
            host.Click(SabWindow("manager"), ItemIndex(SabWindow("manager"), "delete"));
            Assert.That(File.Exists(ProfileFile("seven")), Is.False);
            Assert.That(host.TasksRunning, Is.EqualTo(1), "another profile is being read for the one deleted");
            editor = SabWindow("editor");
            host.Click(editor, ItemIndex(editor, "f-action"));
            Assert.That(File.Exists(ProfileFile("seven")), Is.False, "an edit made meanwhile saves nothing under the deleted name");
            SabSettle(host);
            Assert.That(File.Exists(ProfileFile("seven")), Is.False, "nor after");
            Assert.That(SabWindow("editor").Title, Is.Not.EqualTo("Edit Profile: seven"), "the editor shows the profile that took over");
            Assert.That(mod.Running, Is.True, SabErrors());
            Assert.That(SabErrors(), Is.Empty);
        }

        // <v> followed by spaces up to <n> characters, as Rules.serialize_profile's pad does (and string.format's
        // "%-<n>s" did); never shorter than <v>.
        private static string SabPad(string v, int n) => v.Length < n ? v + new string(' ', n - v.Length) : v;

        // One profile row as the serializer writes it (and as string.format wrote it before the lane joined the
        // columns): status, the id in 15, the character in 5, the when in 35, the action in 11, the target.
        private static string SabRowText(string status, string id, string character, string when, string action, string target) =>
            status + " " + SabPad(id, 15) + " | " + SabPad(character, 5) + " | " + SabPad(when, 35) + " | " + SabPad(action, 11) + " | " + target;

        // The profile as the serializer writes it from the rule lines of <text>: its own two-line header (B432: the
        // other comment lines of a seeded file are not kept) and one row a rule, rule <off> (1-based) written "off".
        // The columns are cut on "|", as the parser reads them: the bundled files are spaced by hand (one row has two
        // spaces where the format writes three), so the text pinned here is the serializer's, not a copy of a file.
        private static string SabSerialized(string text, int off)
        {
            var rows = new List<string[]>();
            foreach (string line in text.Split('\n'))
            {
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var f = line.Split('|');
                rows.Add(new[] { f[0].Substring(0, 2).Trim(), f[0].Substring(2).Trim(), f[1].Trim(), f[2].Trim(), f[3].Trim(), f[4].Trim() });
            }
            var outp = new StringBuilder();
            outp.Append("# Smarter Autobattle profile: default\n# Format: [on|off] <id> | <character> | <when> | <action> | <target>\n");
            for (int i = 0; i < rows.Count; i++)
                outp.Append(SabRowText(i == off - 1 ? "off" : rows[i][0], rows[i][1], rows[i][2], rows[i][3], rows[i][4], rows[i][5])).Append('\n');
            return outp.ToString();
        }

        // A save writes the text it always did, column for column: the rows are joined now where string.format wrote
        // them (a 35 us row against 5 us here, and every edit saves the whole profile), and the text is pinned against
        // the columns written out here, not against a copy of the file.
        [Test]
        public void ReviewB464ASaveWritesTheProfileTextItAlwaysDid()
        {
            var host = LoadAutobattle();
            string before = File.ReadAllText(ProfileFile("default"));
            Assert.That(before, Does.Contain("on chest_protect  | any"), "the seeded file's own spacing, which a save evens out");
            int quick = SabQuickList();
            Assert.That(quick, Is.GreaterThanOrEqualTo(0), "the battle panel's quick rules");
            Assert.That(host.RunActionButton(Sab, "sab-rule-1", "tog"), Is.Null, "rule 1 off, from the Esc menu");
            SabSettle(host);
            string saved = File.ReadAllText(ProfileFile("default"));
            Assert.That(saved, Is.EqualTo(SabSerialized(before, 1)), "the saved file, rule 1 off: every column where the format puts it");
            Assert.That(saved, Is.Not.EqualTo(before), "and not the seeded text again: rule 1 is off");
            host.Click(SabWindow("panel"), quick, 1);
            SabSettle(host);
            Assert.That(File.ReadAllText(ProfileFile("default")), Is.EqualTo(SabSerialized(before, 0)), "and back, rule 1 on: the same text again, to the space");
        }

        // ---- the height cap -------------------------------------------------------------------------------------

        // A window whose max_height is taller than its layer's room is cut to the room ("the layer - 24") on its first
        // layout. max_height is the whole window: UI Toolkit sizes a window with its frame in it (a 180x90 window with
        // a 22 px frame lays out 180x90; its content rect is 150x68). The lane put the cap on only when the layer
        // changed, so a 760 px window stood 760 px tall in a 720 px layer.
        [Test]
        public void ReviewB464AMaxHeightWindowFitsItsLayerFrameIncluded()
        {
            Write("tall",
                "local rows = {}\nfor i = 1, 96 do rows[i] = 'rule ' .. i .. ' of a long profile' end\n" +
                "ffxu.ui.window('tall', { title = 'Tall', anchor = 'center', width = 260, show = 'always', max_height = 760, items = { { 'list', rows } } })\n",
                Toml("tall", 48));
            var host = Load();
            var mod = host.Find("tall");
            Assert.That(mod.Running, Is.True, mod.Error);
            var w = mod.OpenWindows[0];
            try
            {
                foreach (bool classic in new[] { false, true })
                {
                    FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: classic, pinned: false);
                    using (var panel = new ToastPanel())
                    {
                        panel.Root.style.width = 1280;
                        panel.Root.style.height = 720;
                        var views = new ModWindows(host);
                        views.AttachForTest(panel.Root);
                        var snap = new Snapshot();
                        double now = 1.0;
                        void Tick(int times)
                        {
                            for (int i = 0; i < times; i++)
                            {
                                now += 0.05;
                                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now, paused: false);
                                panel.Layout();
                            }
                        }
                        Tick(6);
                        var root = views.RootOfForTest(w);
                        string look = classic ? "Classic" : "Remastered";
                        string box = $"{look}: the window {root.layout.height:0} px, max {root.resolvedStyle.maxHeight.value.ToString("0")},"
                            + " pad " + (root.resolvedStyle.paddingTop + root.resolvedStyle.paddingBottom).ToString("0")
                            + " border " + (root.resolvedStyle.borderTopWidth + root.resolvedStyle.borderBottomWidth).ToString("0");
                        TestContext.Out.WriteLine("max_height 760 in a 720 px layer: " + box);
                        // UI Toolkit's box has the frame in it: layout is the window whole, the content rect that less the frame
                        Assert.That(root.layout.height - root.contentRect.height, Is.GreaterThan(0f), look + ": the frame is inside the window's size, not on top of it (" + box + ")");
                        float whole = root.layout.height;
                        Assert.That(whole, Is.GreaterThan(600f), look + ": a long list, capped");
                        Assert.That(whole, Is.InRange(695.5f, 696.5f), look + ": the window is its layer less the 24 px margin, frame included, " + whole.ToString("0") + " px (" + box + ")");
                        // Read as layout plus translate, as the lead asked, after a live still settled it: a centred window cut by
                        // its room stands whole, its title bar 12 px from the top (.scratch/autobattle-editor/still/grow/
                        // grow-at-12.png, "Cut by the room": rows 12..713 of 720 at 1280x720, the layer 1600x900 at the 0.8 UI
                        // scale). The translate is in pixels once the size is known: a percent one kept the half of the size the
                        // window had at its first layout (ReviewB464IAWindowThatChangesSizeStaysOnItsAnchor).
                        float top = root.layout.y + root.resolvedStyle.translate.y;
                        Assert.That(root.style.translate.keyword != StyleKeyword.Undefined || root.style.translate.value.y.unit != LengthUnit.Percent, look + ": the translate is in pixels");
                        Assert.That(top, Is.InRange(11.5f, 12.5f), look + ": its top edge is inside the margin, 12 px down: " + top.ToString("0.0"));
                        Assert.That(top + whole, Is.InRange(707.5f, 708.5f), look + ": its bottom edge is inside the margin: " + (top + whole).ToString("0.0"));
                        Assert.That(root.worldBound.yMin, Is.EqualTo(top).Within(0.6f), look + ": and that is where it is drawn (top " + root.worldBound.yMin.ToString("0.0") + ")");
                        Assert.That(root.worldBound.yMax, Is.EqualTo(top + whole).Within(0.6f), look + ": drawn whole to its bottom edge (bottom " + root.worldBound.yMax.ToString("0.0") + ")");

                        // a taller layer lets it grow, to max_height itself: the whole window, not that less its frame
                        panel.Root.style.width = 1920;
                        panel.Root.style.height = 1080;
                        Tick(6);
                        whole = root.layout.height;
                        Assert.That(whole, Is.InRange(759.5f, 760.5f), look + ": max_height is the window's most, frame included, " + whole.ToString("0") + " px (" + box + ")");
                        Assert.That(root.layout.y + root.resolvedStyle.translate.y, Is.InRange(159.5f, 160.5f), look + ": still centred: its top edge 160 px down an 1080 px layer");
                    }
                }
            }
            finally { FFXU.Runtime.Looks.LiveLook.ForgetForTest(); }
        }

        // ---- a turn's decision ----------------------------------------------------------------------------------

        /// <summary>A profile of <paramref name="count"/> rules that no turn matches: each one's <c>when</c> is walked to
        /// its end, the most a decision can be asked to do.</summary>
        private static string NeverText(int count)
        {
            var text = new StringBuilder();
            for (int i = 1; i <= count; i++) text.Append("on never").Append(i).Append(" | any | turn == 999 | fallback | default\n");
            return text.ToString();
        }

        /// <summary>Lets the mod's tasks run as the game's frames would, one resume a call, and tells how many calls it
        /// took and the most of its step budget any one call used.</summary>
        private static (int calls, long mostSteps) SabRunTasks(ModHost host)
        {
            var mod = host.Find(Sab);
            long most = 0;
            int calls;
            for (calls = 0; calls < 400 && host.TasksRunning > 0; calls++)
            {
                host.ResumeTasks();
                most = Math.Max(most, mod.BudgetSteps);
            }
            Assert.That(host.TasksRunning, Is.EqualTo(0), "the mod's tasks end: a few frames of slices, never a loop");
            return (calls, most);
        }

        // The owner's report (build 235): a turn was held (paused), Resume was pressed, and "the UI disappeared".
        // Resume's click decided the held turn itself: the walk through the rules, the chart and the pick, all in the
        // click. On a profile with enough rules that is over an event's budget, and the host stops the mod, which
        // takes its UI with it (ReviewB464ALongProfilesResumeDoesNotStopTheMod). No handler decides a turn now: the
        // click flips the pause and leaves the turn to a task (app:release_turn), which decides it a slice a resume.
        // Measured on this machine before the fix, on the default profile: Resume 7,170 steps, 4.10 ms with the
        // chart open; Step 7,104.
        [Test]
        public void ReviewB464ResumeAndStepDecideTheTurnOutsideTheClick()
        {
            var services = new SabTurnServices();
            var host = SabHostOn(services, Path.Combine(_dir, "turn-outside-data"));
            var mod = host.Find(Sab);
            SabOpenStack(host); // the manager, the editor and the chart, as the owner had them
            int PauseButton() => PanelButton("pause", "Pause", "Resume");
            int StepButton() => PanelButton("step", "Step");
            Assert.That(PauseButton(), Is.GreaterThanOrEqualTo(0), "the panel has its Pause button");
            Assert.That(StepButton(), Is.GreaterThanOrEqualTo(0), "and its Step button");
            var clock = new System.Diagnostics.Stopwatch();
            var log = new StringBuilder();

            // paused, a turn held, Resume: the default profile
            host.Click(SabWindow("panel"), PauseButton());
            Assert.That(SabWindow("panel").Items[PauseButton()].Text, Does.StartWith("Resume"), "paused: the button reads Resume");
            Assert.That(services.Held, Is.True, "the game's turn is held while paused");
            services.Turn(1, 2);
            clock.Restart(); host.FireAutoBattleTurn(1, 2); clock.Stop();
            Assert.That(mod.Running, Is.True, "a turn while paused is only held: " + mod.Error);
            log.Append("held turn's event ").Append(mod.BudgetSteps).Append(" steps ").Append(clock.Elapsed.TotalMilliseconds.ToString("0.00")).Append(" ms; ");
            SabRunTasks(host);
            Assert.That(services.Submits, Is.EqualTo(0), "the held turn is not taken while paused");

            clock.Restart(); host.Click(SabWindow("panel"), PauseButton()); clock.Stop();
            long resumeSteps = mod.BudgetSteps;
            double resumeMs = clock.Elapsed.TotalMilliseconds;
            Assert.That(mod.Running, Is.True, "Resume must not stop the mod: " + mod.Error);
            Assert.That(mod.StoppedForBudget, Is.False, "Resume's click is within an event's budget");
            Assert.That(services.Submits, Is.EqualTo(0), "the click itself decides nothing: it walked the rules, lit the chart and took the turn");
            Assert.That(host.TasksRunning, Is.GreaterThanOrEqualTo(1), "the held turn is left to a task");
            log.Append("Resume click ").Append(resumeSteps).Append(" steps ").Append(resumeMs.ToString("0.00")).Append(" ms; ");
            var resumed = SabRunTasks(host);
            Assert.That(services.Submits, Is.EqualTo(1), "the task decides the held turn");
            Assert.That(services.Held, Is.False, "and the turn is not held any more");
            Assert.That(SabWindow("panel").Items[PauseButton()].Text, Does.StartWith("Pause"), "running again");
            log.Append("its task ").Append(resumed.calls).Append(" resumes, the longest ").Append(resumed.mostSteps).Append(" steps; ");

            // paused again, the next turn held: Step takes that one turn and stays paused
            host.Click(SabWindow("panel"), PauseButton());
            services.Turn(2, 2);
            host.FireAutoBattleTurn(2, 2);
            SabRunTasks(host);
            Assert.That(services.Submits, Is.EqualTo(1), "the second turn is held");
            clock.Restart(); host.Click(SabWindow("panel"), StepButton()); clock.Stop();
            Assert.That(mod.Running, Is.True, "Step must not stop the mod: " + mod.Error);
            Assert.That(mod.StoppedForBudget, Is.False, "Step's click is within an event's budget");
            Assert.That(services.Submits, Is.EqualTo(1), "Step's click decides nothing either");
            log.Append("Step click ").Append(mod.BudgetSteps).Append(" steps ").Append(clock.Elapsed.TotalMilliseconds.ToString("0.00")).Append(" ms; ");
            SabRunTasks(host);
            Assert.That(services.Submits, Is.EqualTo(2), "the task takes the one turn");
            Assert.That(SabWindow("panel").Items[PauseButton()].Text, Does.StartWith("Resume"), "and the mod stays paused");

            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.StoppedForBudget, Is.False);
            Assert.That(SabErrors(), Is.Empty);
            TestContext.Out.WriteLine("Resume and Step, the default profile (EditMode, this machine): " + log);
        }

        // A turn's decision is the one thing in the mod that grows with a profile and ran in an event: 119 rules that
        // matched nothing were 79,000 steps in the autobattle_turn handler, 24 ms here, and the host stopped the mod.
        // The handler now only notes the turn; a task walks the rules a slice a resume, the game's turn held meanwhile.
        [Test]
        public void ReviewB464ALongProfilesTurnIsDecidedASliceAResume()
        {
            var services = new SabTurnServices();
            var host = SabHostOn(services, Path.Combine(_dir, "turn-slice-data"));
            var mod = host.Find(Sab);
            SabOpenStack(host);
            SabWriteProfile("never", NeverText(119));
            SabOpenManager(host);
            SabSelect(host, "profiles", "never");
            var flow = SabWindow("flow");
            var nodes = flow.Items[ItemIndex(flow, "chart")].Flow.Nodes;
            Assert.That(nodes.Count, Is.EqualTo(240), "the chart holds the whole profile: start, two nodes a rule, the fallback (the host's cap, exactly)");
            Assert.That(nodes[239].Id, Is.EqualTo("end"), "the fallback is the last of it: nothing was cut");

            var clock = new System.Diagnostics.Stopwatch();
            clock.Restart();
            services.Turn(1, 2);
            host.FireAutoBattleTurn(1, 2);
            clock.Stop();
            long steps = mod.BudgetSteps;
            double ms = clock.Elapsed.TotalMilliseconds;
            Assert.That(mod.Running, Is.True, "a long profile's turn must not stop the mod: " + mod.Error);
            Assert.That(mod.StoppedForBudget, Is.False, "nor be stopped for its budget: the event walked every rule");
            Assert.That(steps, Is.LessThan(ModBudget.FreeSteps / 4), $"the event's own work must not grow with the profile ({steps} steps)");
            Assert.That(services.Submits, Is.EqualTo(0), "nothing is decided in the event");
            Assert.That(services.Held, Is.True, "the turn is held while its decision is in flight");
            clock.Restart();
            var run = SabRunTasks(host);
            clock.Stop();
            double taskMs = clock.Elapsed.TotalMilliseconds;
            Assert.That(services.Submits, Is.EqualTo(1), "the task decides it");
            Assert.That(services.Held, Is.False, "and lets the turn go");
            Assert.That(run.mostSteps, Is.LessThan(ModBudget.FreeSteps), "no one resume runs near the free step count");
            var chart = flow.Items[ItemIndex(flow, "chart")];
            Assert.That(chart.FlowPath.Length, Is.EqualTo(121), "the whole chart is the route of a turn nothing decides: "
                + string.Join(",", chart.FlowPath));
            Assert.That(chart.FlowPath[0], Is.EqualTo("start"));
            Assert.That(chart.FlowPath[120], Is.EqualTo("end"));
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(SabErrors(), Is.Empty);
            TestContext.Out.WriteLine($"a 119-rule turn that matches nothing (EditMode, this machine): the event {steps} steps {ms:0.00} ms;"
                + $" the task {run.calls} resumes, {taskMs:0.00} ms in all, the longest {run.mostSteps} steps");
        }

        // The owner's click (build 235): "i pressed resume but the UI disappeared", and the log "[mod smart-autobattle]
        // took too long and was stopped (on_click: over its 4 ms budget)". Resume's click decided the held turn itself,
        // and a decision grows with the profile: about 600 steps a rule that matches nothing here (the profile the
        // owner had is not in the report). This is that click with 119 rules, the chart's most: a turn is held on the
        // default profile, the profile is picked while the turn is held, and Resume is pressed. Before the fix the
        // click walked every rule (79,000 steps, 20 ms here) and the host stopped the mod in it. Now the click flips the
        // pause and a task decides the turn, a slice a resume; then the same under the smallest event budget there is.
        [Test]
        public void ReviewB464ALongProfilesResumeDoesNotStopTheMod()
        {
            var services = new SabTurnServices();
            var host = SabHostOn(services, Path.Combine(_dir, "turn-resume-data"));
            var mod = host.Find(Sab);
            SabOpenStack(host);
            var clock = new System.Diagnostics.Stopwatch();
            var log = new StringBuilder();

            // the owner's: paused, a turn held, a long profile picked, Resume
            host.Click(SabWindow("panel"), PanelButton("pause", "Pause", "Resume"));
            Assert.That(services.Held, Is.True, "paused");
            services.Turn(1, 2);
            host.FireAutoBattleTurn(1, 2);
            SabRunTasks(host);
            Assert.That(services.Submits, Is.EqualTo(0), "the turn is held");
            SabWriteProfile("never", NeverText(119));
            SabOpenManager(host);
            SabSelect(host, "profiles", "never");
            Assert.That(services.Submits, Is.EqualTo(0), "a profile picked while a turn is held leaves it held");
            clock.Restart(); host.Click(SabWindow("panel"), PanelButton("pause", "Pause", "Resume")); clock.Stop();
            long clickSteps = mod.BudgetSteps;
            double clickMs = clock.Elapsed.TotalMilliseconds;
            Assert.That(mod.Running, Is.True, "Resume must not stop the mod (the owner's report): " + mod.Error
                + " [" + clickSteps + " steps]");
            Assert.That(mod.StoppedForBudget, Is.False, "nor be stopped for its budget: the click walked every rule");
            Assert.That(services.Submits, Is.EqualTo(0), "the click itself decides nothing");
            log.Append("Resume on a held turn with 119 rules: the click ").Append(clickSteps).Append(" steps ")
                .Append(clickMs.ToString("0.00")).Append(" ms; ");
            var owner = SabRunTasks(host);
            Assert.That(services.Submits, Is.EqualTo(1), "the task takes the held turn");
            Assert.That(services.Held, Is.False, "and the game's turn goes");
            log.Append("its task ").Append(owner.calls).Append(" resumes, the longest ").Append(owner.mostSteps).Append(" steps; ");

            // the same profile, paused again, under the smallest event budget: a call is stopped as soon as it has run
            // the free step count of its own work, whatever the machine's speed
            WithTinyEventBudget(() =>
            {
                host.Click(SabWindow("panel"), PanelButton("pause", "Pause", "Resume"));
                services.Turn(2, 2);
                host.FireAutoBattleTurn(2, 2);
                SabRunTasks(host);
                Assert.That(mod.Running, Is.True, "the held turn's preview must not stop the mod: " + mod.Error);
                Assert.That(services.Submits, Is.EqualTo(1), "held");
                host.Click(SabWindow("panel"), PanelButton("pause", "Pause", "Resume"));
                Assert.That(mod.Running, Is.True, "Resume must not stop the mod: " + mod.Error);
                Assert.That(services.Submits, Is.EqualTo(1), "under the tiny budget too, the click decides nothing");
                var tiny = SabRunTasks(host);
                Assert.That(mod.Running, Is.True, "nor its task: " + mod.Error);
                Assert.That(tiny.mostSteps, Is.LessThan(ModBudget.FreeSteps), "no resume of it runs near the free step count");
                log.Append("paused again under the tiny budget: the longest call ").Append(tiny.mostSteps).Append(" steps of ")
                    .Append(ModBudget.FreeSteps).Append('.');
            });
            Assert.That(mod.StoppedForBudget, Is.False);
            Assert.That(services.Submits, Is.EqualTo(2), "every turn was taken once");
            Assert.That(services.Held, Is.False);
            Assert.That(SabErrors(), Is.Empty);
            TestContext.Out.WriteLine("Resume on a long profile (EditMode, this machine): " + log);
        }

        /// <summary>The battle panel's button with the id <paramref name="id"/>; where it has none, the button whose
        /// text is, or starts with, one of <paramref name="reads"/> followed by a space (the Pause button reads "Pause"
        /// or "Resume", then the key). By what the player reads, so that a test can also click the buttons as they were
        /// before the review gave them ids. -1 when the panel has no such button.</summary>
        private int PanelButton(string id, params string[] reads)
        {
            var panel = SabWindow("panel");
            int byId = ItemIndex(panel, id);
            if (byId >= 0) return byId;
            for (int i = 0; i < panel.Count; i++)
            {
                var text = panel.Items[i].Text;
                if (text == null) continue;
                for (int r = 0; r < reads.Length; r++)
                    if (text == reads[r] || text.StartsWith(reads[r] + " ", StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        // The chart was rebuilt on every turn: the host read a new graph from the mod's table each time the window was
        // shown again, so "an identical graph keeps its boxes" was true of the view and never of a turn. A turn that
        // lights another route now keeps the boxes (13.6 ms a turn for 119 rules); other rules are another chart.
        [Test]
        public void ReviewB464TheChartKeepsItsBoxesWhenOnlyTheRouteChanges()
        {
            var services = new SabTurnServices();
            var host = SabHostOn(services, Path.Combine(_dir, "turn-boxes-data"));
            SabOpenStack(host);
            SabWriteProfile("routes", "on turn1 | any | turn == 1 | fallback | default\non turn2 | any | turn == 2 | fallback | default\n");
            SabOpenManager(host);
            SabSelect(host, "profiles", "routes");
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick(int times)
                {
                    for (int i = 0; i < times; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now, paused: false);
                    }
                    panel.Layout();
                }
                Tick(4);
                var flow = SabWindow("flow");
                var root = views.RootOfForTest(flow);
                Button Box(string id) => root.Q<Button>("flow-node-" + id);
                ModItem Chart() => SabWindow("flow").Items[ItemIndex(SabWindow("flow"), "chart")];
                var start = Box("start");
                Assert.That(start, Is.Not.Null, "the chart is built");
                int redraws = views.FlowRedrawsForTest(flow);

                // turn 1 lights rule 1's route, turn 2 rule 2's: the same boxes, another route
                services.Turn(1, 2);
                host.FireAutoBattleTurn(1, 2);
                SabRunTasks(host);
                Tick(4);
                Assert.That(Chart().FlowPath, Is.EqualTo(new[] { "start", "r1?", "r1a" }), "rule 1's route: " + string.Join(",", Chart().FlowPath));
                Assert.That(Box("start"), Is.SameAs(start), "a turn that lights another route keeps the chart's boxes");
                var graph = Chart().Flow;
                services.Turn(2, 2);
                host.FireAutoBattleTurn(2, 2);
                SabRunTasks(host);
                Tick(4);
                Assert.That(Chart().FlowPath, Is.EqualTo(new[] { "start", "r2?", "r2a" }), "rule 2's route: " + string.Join(",", Chart().FlowPath));
                Assert.That(Chart().Flow, Is.SameAs(graph), "and the graph it holds");
                Assert.That(Box("start"), Is.SameAs(start), "still the same boxes");
                Assert.That(Box("r2a"), Is.Not.Null, "rule 2's action box is there to be lit");
                TestContext.Out.WriteLine("chart restyles for two routes (a rebuild sets this back to 0): " + (views.FlowRedrawsForTest(flow) - redraws));

                // the rules change: the chart is laid on another graph, with other boxes
                Assert.That(host.RunActionButton(Sab, "sab-rule-1", "tog"), Is.Null, "rule 1 off, from the Esc menu");
                SabRunTasks(host);
                Tick(4);
                Assert.That(Box("start"), Is.Not.SameAs(start), "other rules are another chart");
                Assert.That(Box("r1?"), Is.Not.Null, "built whole");
                Assert.That(host.Find(Sab).Running, Is.True, SabErrors());
            }
        }

        // The owner: "[P] didn't work to unpause it". The mod asked for P and showed "Pause [P]", but P had been FFXU's
        // since lane B497 (the free camera's "Pause game", refused to mods in any mode), and a refused bind is silent.
        // The panel named a key the mod did not have. Each bind takes its first choice that is free now, and what is
        // bound is what the panel says and what pauses, resumes and steps.
        [Test]
        public void ReviewB464ThePauseAndStepKeysAreBoundAndNamedOnThePanel()
        {
            FFXU.Runtime.ModKeys.ClearForTest();
            try
            {
                var services = new SabKeyServices();
                var host = SabHostOn(services, Path.Combine(_dir, "turn-keys-data"));
                var mod = host.Find(Sab);
                Assert.That(mod.Running, Is.True, mod.Error);
                var pause = FFXU.Runtime.ModKeys.Entries.FirstOrDefault(e => e.ModId == Sab && e.Name == "pause");
                var step = FFXU.Runtime.ModKeys.Entries.FirstOrDefault(e => e.ModId == Sab && e.Name == "step");
                Assert.That(pause, Is.Not.Null, "the mod's pause key is bound (P is FFXU's: it takes its next choice)");
                Assert.That(step, Is.Not.Null, "the mod's step key is bound");
                Assert.That(pause.Key, Is.Not.EqualTo(UnityEngine.InputSystem.Key.P), "P is held by FFXU (Pause game, free camera, lane B497)");
                string pauseKey = FFXU.Runtime.FfxuKeys.KeyName(pause.Key);
                string stepKey = FFXU.Runtime.FfxuKeys.KeyName(step.Key);
                int PauseButton() => ItemIndex(SabWindow("panel"), "pause");
                Assert.That(PauseButton(), Is.GreaterThanOrEqualTo(0), "the panel's pause button has an id");
                Assert.That(SabWindow("panel").Items[PauseButton()].Text, Is.EqualTo("Pause [" + pauseKey + "]"),
                    "the panel names the key that is bound, not the one the mod asked for");
                Assert.That(SabWindow("panel").Items[PauseButton() + 1].Text, Is.EqualTo("Step 1 Turn [" + stepKey + "]"), "and Step's");

                // the keys pause, resume and step, with the window open (the pointer is over the game)
                host.BoundKey(Sab, "pause");
                Assert.That(SabWindow("panel").Items[PauseButton()].Text, Does.StartWith("Resume"), "the pause key pauses");
                Assert.That(services.Held, Is.True, "and holds the game's turn");
                services.Turn(1, 2);
                host.FireAutoBattleTurn(1, 2);
                SabRunTasks(host);
                Assert.That(services.Submits, Is.EqualTo(0), "the turn is held");
                host.BoundKey(Sab, "pause");
                Assert.That(mod.Running, Is.True, "the resume key must not stop the mod: " + mod.Error);
                Assert.That(services.Submits, Is.EqualTo(0), "the key decides nothing in its own call");
                Assert.That(SabWindow("panel").Items[PauseButton()].Text, Does.StartWith("Pause"), "resumed");
                SabRunTasks(host);
                Assert.That(services.Submits, Is.EqualTo(1), "the held turn is taken for the key, by the task");

                host.BoundKey(Sab, "pause");
                services.Turn(2, 2);
                host.FireAutoBattleTurn(2, 2);
                SabRunTasks(host);
                Assert.That(services.Submits, Is.EqualTo(1), "paused again: the next turn is held");
                host.BoundKey(Sab, "step");
                SabRunTasks(host);
                Assert.That(services.Submits, Is.EqualTo(2), "the step key takes the one turn");
                Assert.That(SabWindow("panel").Items[PauseButton()].Text, Does.StartWith("Resume"), "and the mod stays paused");
                Assert.That(mod.Running, Is.True, mod.Error);
                Assert.That(mod.StoppedForBudget, Is.False, "a key is not an event to stop the mod for");
                TestContext.Out.WriteLine($"bound: pause [{pauseKey}], step [{stepKey}] (P and O asked for)");
                Assert.That(SabErrors(), Is.Empty);
            }
            finally { FFXU.Runtime.ModKeys.Release(Sab); }
        }

        // ffxu.keys.bind answers true and the key it bound: the player's own key (settings.toml, or the mod's own
        // default in mod.toml) replaces the one asked for, so a mod with more than one choice cannot know what it
        // has without being told. A refused bind still answers false and who holds the key.
        [Test]
        public void ReviewB464FfxuKeysBindAnswersTheKeyBound()
        {
            Write("keyed", @"
local ok, key = ffxu.keys.bind('toggle', 'H', 'Show the counter')
ffxu.log(tostring(ok) .. ' ' .. tostring(key))
local took, why = ffxu.keys.bind('moved', 'F7')
ffxu.log(tostring(took) .. ' ' .. tostring(why))
local own, mine = ffxu.keys.bind('third', 'B')
ffxu.log(tostring(own) .. ' ' .. tostring(mine))
", Toml2("keyed", "[settings.keys]\nthird = \"K\"\n"));
            File.WriteAllText(Path.Combine(_dir, "keyed", ModHost.SettingsFile), "[keys]\ntoggle = \"J\"\n");
            var host = Load();
            Assert.That(host.Find("keyed").Running, Is.True, host.Find("keyed").Error);
            var logs = _services.Logs("keyed");
            Assert.That(logs[0], Is.EqualTo("true J"), "the bind answers with the key it bound: the player's own, when settings.toml names one");
            Assert.That(logs[1], Is.EqualTo("false FFXU (reserved)"), "a refused bind answers false and who holds the key, as before");
            Assert.That(logs[2], Is.EqualTo("true K"), "and with the mod's own default (mod.toml) when that replaces the key asked for");
        }
        // [[T3
        // The live still that settled the cap question showed a second fault (.scratch/autobattle-editor/still/grow-before/
        // grow-at-12.png and grow-at-22.png): a centred window given more rows eight seconds after it opened kept the top edge
        // the small window had and grew 165 px off the bottom of the screen. UI Toolkit works a percent translate out against
        // the size the window had when it last placed it, and a change of size alone (rows added, a rule deleted, the height cap
        // put on a layout late) does not make it do that again. A window on a centre anchor is put again, in pixels, whenever
        // its laid-out size changes.
        [Test]
        public void ReviewB464IAWindowThatChangesSizeStaysOnItsAnchor()
        {
            Write("growwin",
                "local n = 6\nlocal function show() local rows = {}\nfor i = 1, n do rows[i] = 'row ' .. i .. ' of the list' end\n" +
                "  ffxu.ui.window('grow', { title = 'Grows', anchor = 'center', width = 260, show = 'always', max_height = 760, items = {\n" +
                "    { 'button', 'More', on_click = function() n = 40 show() end },\n" +
                "    { 'button', 'Fewer', on_click = function() n = 6 show() end },\n" +
                "    { 'list', rows } } }) end\nshow()\n",
                Toml("growwin", 48));
            var host = Load();
            var mod = host.Find("growwin");
            Assert.That(mod.Running, Is.True, mod.Error);
            var w = mod.OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Tick(int times)
                {
                    for (int i = 0; i < times; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now, paused: false);
                        panel.Layout();
                    }
                }
                void Centred(string when)
                {
                    var r = views.RootOfForTest(w);
                    float h = r.layout.height;
                    float top = r.layout.y + r.resolvedStyle.translate.y;
                    Assert.That(top, Is.EqualTo((720f - h) * 0.5f).Within(0.6f), when + ": centred: top " + top.ToString("0.0") + " of " + h.ToString("0") + " px");
                    Assert.That(top + h, Is.LessThanOrEqualTo(708.5f), when + ": and its bottom edge is on screen");
                    Assert.That(r.worldBound.yMin, Is.EqualTo(top).Within(0.6f), when + ": which is where it is drawn");
                    Assert.That(r.worldBound.yMax, Is.LessThanOrEqualTo(708.5f), when + ": drawn whole");
                    var tr = r.style.translate;
                    Assert.That(tr.keyword != StyleKeyword.Undefined || tr.value.y.unit != LengthUnit.Percent, when + ": the translate is in pixels (a percent one keeps the size the window had)");
                }
                Tick(6);
                Centred("six rows");
                Assert.That(views.RootOfForTest(w).layout.height, Is.LessThan(400f), "a small window at first");

                host.Click(w, 0);
                Tick(4);
                Assert.That(views.RootOfForTest(w).layout.height, Is.GreaterThan(600f), "it grew to the layer's room");
                Centred("after it grew");

                host.Click(w, 1);
                Tick(4);
                Assert.That(views.RootOfForTest(w).layout.height, Is.LessThan(400f), "and back");
                Centred("after it shrank");
            }
        }
        // T3]]

    }
}
