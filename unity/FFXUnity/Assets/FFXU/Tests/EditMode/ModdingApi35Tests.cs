// FFXU (lane B422, grant-party-window): mod API 35: windows over FFXU's Esc menu (show = "pc_menu"), a window's [×] with
// on_close, a window that reopens where the player left it (remember) and its drag's clamp to the screen, the table item
// (columns, numbers right, a bar and a colour a row), the party's progress (ffxu.party.progress and the party_changed
// event), checkbox rows (ffxu.menu.toggle) and a toast's whole text for the Mods page's output box; each behind the mod's
// API level. API 34 is lane B445's (room-flags).
using System;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>The party's progress as a host reads it from the game (<see cref="IModPartyProgress"/>), for the tests.</summary>
        private sealed class PartyServices : Services, IModPartyProgress
        {
            public bool NoGame = true;
            public readonly ModPartyProgress[] Party = new ModPartyProgress[7];
            public int Reads;

            public bool ReadPartyProgress(ModPartyProgress[] into)
            {
                Reads++;
                if (NoGame) return false;
                Array.Copy(Party, into, Math.Min(into.Length, Party.Length));
                return true;
            }
        }

        private const string Api35Uses =
            "local function attempt(name, f)\n" +
            "  local ok, err = pcall(f)\n" +
            "  ffxu.log(name .. ' ' .. tostring(ok) .. ' ' .. tostring(err))\n" +
            "end\n" +
            "attempt('toggle', function() ffxu.menu.toggle('t', 'T', function() end) end)\n" +
            "attempt('on', function() ffxu.on('party_changed', function() end) end)\n" +
            "attempt('show', function() ffxu.ui.window('w', { title = 'W', show = 'pc_menu', items = { {'text', 'x'} } }) end)\n" +
            "attempt('table', function() ffxu.ui.window('t', { title = 'T', items = { {'table', {'A'}, {{'1'}} } } }) end)\n" +
            "attempt('party', function() local n = 0 for _ in ipairs(ffxu.party.progress()) do n = n + 1 end ffxu.log('rows ' .. n) end)\n" +
            "attempt('closable', function()\n" +
            "  ffxu.ui.window('c', { title = 'C', draggable = true, closable = true, remember = true, on_close = function() end,\n" +
            "    items = { {'text', 'x'} } })\n" +
            "end)\n";

        // ---- 1. The API level ------------------------------------------------------------------------------------------

        // An API 34 mod gets none of API 35 (ffxu.menu.toggle, ffxu.party, party_changed, show = "pc_menu", the table item)
        // and a window's closable / remember are ignored; an API 35 mod gets all of it.
        [Test]
        public void Api35StaysBehindTheModsApiLevel()
        {
            var svc = new PartyServices { NoGame = false };
            svc.Party[0] = new ModPartyProgress { Index = 0, Name = "Tidus", Joined = true, Slv = 3, SlvSpent = 0, Ap = 40, ApNext = 220 };
            _services = svc;
            Write("gate34", Api35Uses, Toml("gate34", 34));
            Write("gate35", Api35Uses, Toml("gate35", 35));
            var host = Load();
            var old = host.Find("gate34");
            var fresh = host.Find("gate35");
            Assert.That(old.Running, Is.True, old.Error);
            Assert.That(fresh.Running, Is.True, fresh.Error);

            var oldLogs = OwnLogs(svc, "gate34");
            Assert.That(oldLogs.Count, Is.EqualTo(6), string.Join("\n", oldLogs));
            Assert.That(oldLogs[0], Does.StartWith("toggle false"), "no ffxu.menu.toggle");
            Assert.That(oldLogs[1], Does.Contain("'party_changed' is mod API 35 (mod.toml says api = 34)"));
            Assert.That(oldLogs[2], Does.Contain("show must be"), "no show = \"pc_menu\"");
            Assert.That(oldLogs[3], Does.Contain("'table' is mod API 35 (mod.toml says api = 34)"));
            Assert.That(oldLogs[4], Does.StartWith("party false"), "no ffxu.party");
            Assert.That(oldLogs[5], Does.StartWith("closable true"), "closable is taken, then ignored");
            Assert.That(old.OpenWindows.Count, Is.EqualTo(1), "only the closable window opened");
            Assert.That(old.OpenWindows[0].Closable, Is.False, "an API 34 window has no [×]");
            Assert.That(old.OpenWindows[0].Remember, Is.False);

            var newLogs = OwnLogs(svc, "gate35");
            Assert.That(newLogs.Count, Is.EqualTo(7), string.Join("\n", newLogs));
            Assert.That(newLogs[0], Is.EqualTo("toggle true nil"));
            Assert.That(newLogs[1], Is.EqualTo("on true nil"));
            Assert.That(newLogs[2], Is.EqualTo("show true nil"));
            Assert.That(newLogs[3], Is.EqualTo("table true nil"));
            Assert.That(newLogs[4], Is.EqualTo("rows 7"), "a row a party member (7)");
            Assert.That(newLogs[5], Is.EqualTo("party true nil"));
            Assert.That(newLogs[6], Is.EqualTo("closable true nil"));
            Assert.That(fresh.OpenWindows.Count, Is.EqualTo(3), "the show, table and closable windows: reading the party opens none");
            Assert.That(fresh.OpenWindows[0].Show, Is.EqualTo(ModShow.PcMenu));
            Assert.That(fresh.OpenWindows[2].Closable, Is.True);
            Assert.That(fresh.OpenWindows[2].Remember, Is.True);
        }

        // ---- 2. The table item -----------------------------------------------------------------------------------------

        private const string Table35 =
            "local columns = { 'Member', { label = 'S.Lv', align = 'right' }, { label = 'S.Lv total', align = 'right', width = 90 },\n" +
            "  { label = 'AP to next S.Lv', align = 'right' } }\n" +
            "local rows = {\n" +
            "  { 'Tidus', 5, 5, { text = '0 / 220', bar = 0 } },\n" +
            "  { 'Yuna', { text = '3', color = 'gold' }, 7, { text = '250 / 1,000', bar = 0.25 }, color = '#ffcc88' },\n" +
            "  { 'Auron', 0, 0, 'MAX', muted = true },\n" +
            "}\n" +
            "local function table(r) return { 'table', columns, r or rows, id = 'party', size = 13, max_height = 200 } end\n" +
            "local function win(r) ffxu.ui.window('w', { title = 'Party', anchor = 'top_left', width = 330, items = { table(r) } }) end\n" +
            "win()\n" +
            "ffxu.menu.action('same', 'Same', function() win() end)\n" +
            "ffxu.menu.action('fewer', 'Fewer', function() ffxu.ui.set('w', 'party', { { 'Rikku', 1, 1, '10 / 900' } }) end)\n" +
            "ffxu.menu.action('wide', 'Wide', function() ffxu.ui.set('w', 'party', { { 'a', 'b', 'c', 'd', 'e' } }) end)\n" +
            "ffxu.menu.action('bad', 'Bad', function() ffxu.log('word ' .. tostring(ffxu.ui.set('w', 'party', 'nope'))) end)\n" +
            "ffxu.menu.action('row', 'Row', function() ffxu.ui.set('w', 'party', { 'nope' }) end)\n";

        // A table item reads its columns (a string is a left column; a table sets align and width) and its rows (a string or
        // number a cell; a table a cell with text, color and bar; color, muted and highlight a row). Registered again with
        // the same rows nothing is drawn again; ffxu.ui.set replaces the rows alone; a row's extra cells are dropped.
        [Test]
        public void Api35ATableReadsItsColumnsCellsBarsAndRowColours()
        {
            Write("tbl35", Table35, Toml("tbl35", 35));
            var host = Load();
            var m = host.Find("tbl35");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
            var item = win.Items[0];
            Assert.That(item.Kind, Is.EqualTo(ModItemKind.Table));
            Assert.That(item.Id, Is.EqualTo("party"));
            Assert.That(item.Size, Is.EqualTo(13));
            Assert.That(item.MaxHeight, Is.EqualTo(200));
            Assert.That(item.Columns.Count, Is.EqualTo(4));
            Assert.That(item.Columns[0].Label, Is.EqualTo("Member"));
            Assert.That(item.Columns[0].Align, Is.EqualTo(0), "a string column is left");
            Assert.That(item.Columns[1].Label, Is.EqualTo("S.Lv"));
            Assert.That(item.Columns[1].Align, Is.EqualTo(2), "right");
            Assert.That(item.Columns[2].Width, Is.EqualTo(90));
            Assert.That(item.Columns[3].Label, Is.EqualTo("AP to next S.Lv"));
            Assert.That(item.Table.Count, Is.EqualTo(3));
            Assert.That(item.Table[0].Cells.Count, Is.EqualTo(4));
            Assert.That(item.Table[0].Cells[1].Text, Is.EqualTo("5"), "a number cell");
            Assert.That(item.Table[1].Cells[1].Text, Is.EqualTo("3"));
            Assert.That(item.Table[1].Cells[1].Color, Is.EqualTo(0xffe1aaff), "a cell's own colour (gold)");
            Assert.That(item.Table[1].Color, Is.EqualTo(0xffcc88ff), "a row's colour");
            Assert.That(item.Table[1].Cells[3].Text, Is.EqualTo("250 / 1,000"));
            Assert.That(item.Table[1].Cells[3].HasBar, Is.True);
            Assert.That(item.Table[1].Cells[3].Fill, Is.EqualTo(0.25));
            Assert.That(item.Table[2].Muted, Is.True);
            Assert.That(item.Table[2].Cells[3].Text, Is.EqualTo("MAX"), "a plain cell");
            Assert.That(item.Table[2].Cells[3].HasBar, Is.False);

            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                panel.Layout();
                Assert.That(win.Dirty, Is.False, "drawn once");

                int windows = host.WindowsVersion;
                Assert.That(host.RunAction("tbl35", "same"), Is.Null);
                Assert.That(m.OpenWindows.Count, Is.EqualTo(1), "the same id is the same window");
                Assert.That(host.WindowsVersion, Is.EqualTo(windows));
                Assert.That(win.LayoutDirty || win.Dirty || item.Dirty, Is.False, "the same rows: nothing to draw again");

                Assert.That(host.RunAction("tbl35", "fewer"), Is.Null);
                Assert.That(item.Table.Count, Is.EqualTo(1));
                Assert.That(item.Table[0].Cells[0].Text, Is.EqualTo("Rikku"));
                Assert.That(item.Table[0].Cells[3].Text, Is.EqualTo("10 / 900"));
                Assert.That(item.Table[0].Cells[3].HasBar, Is.False);
                Assert.That(item.Dirty, Is.True, "new rows: drawn again");
                Assert.That(win.LayoutDirty, Is.False, "the window's frame stays");

                Assert.That(host.RunAction("tbl35", "wide"), Is.Null);
                Assert.That(item.Table[0].Cells.Count, Is.EqualTo(4), "a row with more cells than columns loses the rest");

                Assert.That(host.RunAction("tbl35", "bad"), Is.Null, "a word for the rows is answered, and stops nothing (lane B610)");
                Assert.That(_services.Calls, Does.Contain("log tbl35: word false"));
                Assert.That(item.Table.Count, Is.EqualTo(1), "and the rows stay");
                string why = host.RunAction("tbl35", "row");
                Assert.That(why, Does.Contain("ffxu.ui.set('w', 'party'): row 1 must be a table"), "a wrong row among them: the reason");
            }
        }

        // As drawn: one line of cells under each header and one width down each column, a column's own width, numbers right and
        // names left, a row's colour and a muted row, and a bar a quarter full under its cell.
        [Test]
        public void Api35ATableAlignsItsColumnsPutsNumbersRightAndDrawsBars()
        {
            Write("tblview35", Table35, Toml("tblview35", 35));
            var host = Load();
            var win = host.Find("tblview35").OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                panel.Layout();
                var root = views.RootOfForTest(win);
                var table = root.Q<ScrollView>("mod-table");
                Assert.That(table, Is.Not.Null, "the item draws a scroll view named mod-table");
                var content = table.contentContainer;
                Assert.That(content.childCount, Is.EqualTo(4), "a head and a row a member");
                var head = content[0];
                Assert.That(head.name, Is.EqualTo("mod-table-head"));
                Assert.That(head.childCount, Is.EqualTo(4));
                Assert.That(((Label)head[0][0]).text, Is.EqualTo("Member"));
                Assert.That(((Label)head[3][0]).text, Is.EqualTo("AP to next S.Lv"));
                for (int r = 1; r < content.childCount; r++)
                {
                    Assert.That(content[r].name, Is.EqualTo("mod-table-row"));
                    Assert.That(content[r].childCount, Is.EqualTo(4), $"row {r}");
                    for (int c = 0; c < 4; c++)
                    {
                        Assert.That(content[r][c].layout.x, Is.EqualTo(head[c].layout.x).Within(0.5f), $"row {r}, column {c}: under its header");
                        Assert.That(content[r][c].layout.width, Is.EqualTo(head[c].layout.width).Within(0.5f), $"row {r}, column {c}: one width");
                    }
                }
                Assert.That(head[2].layout.width, Is.EqualTo(90f).Within(0.5f), "a column's own width");
                Assert.That(head[0].layout.width, Is.GreaterThan(head[1].layout.width), "the first column takes the rest");
                Assert.That(((Label)head[1][0]).resolvedStyle.unityTextAlign, Is.EqualTo(TextAnchor.MiddleRight), "numbers go right");
                Assert.That(((Label)content[1][1][0]).resolvedStyle.unityTextAlign, Is.EqualTo(TextAnchor.MiddleRight));
                Assert.That(((Label)content[1][0][0]).resolvedStyle.unityTextAlign, Is.EqualTo(TextAnchor.UpperLeft), "names go left");
                Assert.That(((Label)content[1][1][0]).resolvedStyle.fontSize, Is.EqualTo(13f), "the item's size");
                var yuna = content[2];
                Assert.That(((Label)yuna[0][0]).text, Is.EqualTo("Yuna"));
                Assert.That(((Label)yuna[3][0]).text, Is.EqualTo("250 / 1,000"));
                Assert.That(((Label)yuna[1][0]).style.color.value, Is.EqualTo((Color)new Color32(255, 225, 170, 255)), "a cell's own colour");
                Assert.That(((Label)yuna[0][0]).style.color.value, Is.EqualTo((Color)new Color32(255, 204, 136, 255)), "a row's colour");
                Assert.That(((Label)yuna[2][0]).style.color.value, Is.EqualTo((Color)new Color32(255, 204, 136, 255)), "on each of its cells");
                Assert.That(yuna[3].childCount, Is.EqualTo(2), "the AP cell: its text and its bar");
                var bar = yuna[3][1];
                Assert.That(bar.name, Is.EqualTo("mod-table-bar"));
                Assert.That(bar[0].style.width.value.value, Is.EqualTo(25f).Within(0.01f), "a quarter full");
                Assert.That(bar[0].layout.width, Is.EqualTo(bar.layout.width * 0.25f).Within(0.6f), "a quarter of the track, as drawn");
                Assert.That(content[3].style.opacity.value, Is.EqualTo(0.56f).Within(0.01f), "a muted row");
                Assert.That(content[3][3][1].style.display.value, Is.EqualTo(DisplayStyle.None), "no bar under a cell without one (Auron's MAX)");
            Assert.That(content[1][3][1].style.display.value, Is.EqualTo(DisplayStyle.Flex), "an empty bar is a bar (Tidus: 0 / 220)");
            Assert.That(content[1][3][1][0].style.width.value.value, Is.EqualTo(0f).Within(0.01f), "nothing of it filled");
                Assert.That(yuna[3][1].style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.layout.xMax, Is.LessThanOrEqualTo(1280f), "inside the screen");

                // steady frames with the table open: no allocation
                for (int i = 0; i < 4; i++)
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 2.0 + i * 0.016, paused: false);
                panel.Layout();
                double t = 3.0;
                long bytes = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int f = 0; f < 30; f++)
                    {
                        t += 0.016;
                        host.BeginFrame();
                        views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: t, paused: false);
                    }
                    return AllocCounter.Since(before);
                });
                Assert.That(bytes, Is.EqualTo(0L), $"steady frames with a table open allocated {bytes} B over 30 frames");
            }
        }

        // ---- 3. The [×] and the remembered place -------------------------------------------------------------------------

        // A closable window's [×] closes it and tells the mod once (on_close).
        [Test]
        public void Api35TheCloseCrossClosesTheWindowAndTellsTheMod()
        {
            Write("close35",
                "local closed = 0\n" +
                "local function open()\n" +
                "  ffxu.ui.window('w', { title = 'Party', closable = true, on_close = function() closed = closed + 1 end,\n" +
                "    items = { {'text', 'row'} } })\n" +
                "end\n" +
                "open()\n" +
                "ffxu.menu.action('open', 'Open', function() open() end)\n" +
                "ffxu.menu.action('state', 'State', function() ffxu.ui.toast('closed ' .. closed) end)\n", Toml("close35", 35));
            var host = Load();
            var m = host.Find("close35");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
            Assert.That(win.Closable, Is.True);
            int windows = host.WindowsVersion;
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var root = views.RootOfForTest(win);
                var cross = root.Q<Button>("mod-window-close");
                Assert.That(cross, Is.Not.Null, "the window has its [×]");
                Assert.That(root[0], Is.InstanceOf<Label>(), "the title stays the root's first child");
                Assert.That(root[1], Is.InstanceOf<VisualElement>(), "the body the second");
                Assert.That(cross.focusable, Is.False, "it never takes the keyboard's focus");
                using (var click = ClickEvent.GetPooled()) { click.target = cross; cross.SendEvent(click); }
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                Assert.That(m.OpenWindows.Count, Is.EqualTo(0), "closed by the player");
                Assert.That(host.WindowsVersion, Is.EqualTo(windows + 1));
                Assert.That(root.parent, Is.Null, "gone from the layer");
                Assert.That(host.RunAction("close35", "state"), Is.Null);
                Assert.That(host.ToastWhole("close35"), Is.EqualTo("closed 1"), "on_close ran once");
            }
        }

        // A remembered window dragged past the screen's edge stops with all of it inside; closed and opened again it is where
        // the player left it, without the mod asking, until the mod asks for another place.
        [Test]
        public void Api35ARememberedWindowReopensWhereThePlayerLeftItInsideTheScreen()
        {
            Write("rem35",
                "local function open()\n" +
                "  ffxu.ui.window('w', { title = 'Party', anchor = 'top_left', draggable = true, remember = true,\n" +
                "    on_move = function(x, y) ffxu.log('moved ' .. x .. ',' .. y) end, items = { {'text', 'row'} } })\n" +
                "end\n" +
                "open()\n" +
                "ffxu.menu.action('open', 'Open', function() open() end)\n" +
                "ffxu.menu.action('shut', 'Shut', function() ffxu.ui.close('w') end)\n" +
                "ffxu.menu.action('ask', 'Ask', function()\n" +
                "  ffxu.ui.window('w', { title = 'Party', anchor = 'top_left', draggable = true, remember = true, drag_x = 60, drag_y = 70,\n" +
                "    items = { {'text', 'row'} } })\n" +
                "end)\n", Toml("rem35", 35));
            var host = Load();
            var m = host.Find("rem35");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(host.RunAction("rem35", "open"), Is.Null);
            var win = m.OpenWindows[0];
            Assert.That(win.Remember, Is.True);
            Assert.That(win.HasDragPos, Is.False, "no drag yet: at its anchor");
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();
                var root = views.RootOfForTest(win);
                float w = root.layout.width, h = root.layout.height;
                Assert.That(w, Is.GreaterThan(1f));
                Assert.That(root.Q<Button>("mod-window-close"), Is.Null, "not closable: no [×]");

                // dragged past the screen's bottom right corner: it stops with all of it inside, 8 px from the edge
                Assert.That(views.DragWindowForTest(win, 5000, 5000), Is.True, "the window drags");
                Assert.That(win.DragX, Is.EqualTo(1280f - w - 8f).Within(0.01f), "clamped to the screen's right edge");
                Assert.That(win.DragY, Is.EqualTo(720f - h - 8f).Within(0.01f), "clamped to the screen's bottom edge");
                Assert.That(OwnLogs(_services, "rem35"), Is.EqualTo(new[] { "moved " + Mathf.RoundToInt(1280f - w - 8f) + "," + Mathf.RoundToInt(720f - h - 8f) }));
                Assert.That(views.DragWindowForTest(win, -5000, -5000), Is.True);
                Assert.That(win.DragX, Is.EqualTo(8f).Within(0.01f), "and to its top left");
                Assert.That(win.DragY, Is.EqualTo(8f).Within(0.01f));
                Assert.That(views.DragWindowForTest(win, 300, 120), Is.True);
                float x = win.DragX, y = win.DragY;
                Assert.That(x, Is.EqualTo(308f).Within(0.01f));
                Assert.That(y, Is.EqualTo(128f).Within(0.01f));

                // closed and opened again: where it was left, without the mod asking
                Assert.That(host.RunAction("rem35", "shut"), Is.Null);
                Assert.That(m.OpenWindows.Count, Is.EqualTo(0));
                Assert.That(host.RunAction("rem35", "open"), Is.Null);
                var again = m.OpenWindows[0];
                Assert.That(again, Is.Not.SameAs(win));
                Assert.That(again.HasDragPos, Is.True, "reopens where the player left it");
                Assert.That(again.DragX, Is.EqualTo(x).Within(0.01f));
                Assert.That(again.DragY, Is.EqualTo(y).Within(0.01f));

                // the mod asks for another place (its own saved one, say): that ask moves it
                Assert.That(host.RunAction("rem35", "ask"), Is.Null);
                Assert.That(m.OpenWindows[0], Is.SameAs(again), "the same id is the same window");
                Assert.That(again.DragX, Is.EqualTo(60f).Within(0.01f));
                Assert.That(again.DragY, Is.EqualTo(70f).Within(0.01f));
            }
        }

        // A pointer drag far past the screen leaves the window's title inside it (the drag's clamp, through WindowDrag).
        [Test]
        public void Api35APointerDragPastTheScreenKeepsTheWindowInsideIt()
        {
            Write("drag35",
                "ffxu.ui.window('w', { title = 'Party', anchor = 'top_left', draggable = true, closable = true, items = { {'text', 'row'} } })\n",
                Toml("drag35", 35));
            var host = Load();
            var win = host.Find("drag35").OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();
                var root = views.RootOfForTest(win);
                var title = (Label)root[0];
                float w = root.layout.width, h = root.layout.height;
                Vector2 at = root.layout.position;
                using (var down = PointerDownEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDown, button = 0, mousePosition = at + new Vector2(30, 10) }))
                { down.target = title; title.SendEvent(down); }
                using (var move = PointerMoveEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDrag, button = 0, mousePosition = new Vector2(9000, 6000) }))
                { move.target = title; title.SendEvent(move); }
                using (var up = PointerUpEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseUp, button = 0, mousePosition = new Vector2(9000, 6000) }))
                { up.target = title; title.SendEvent(up); }
                Assert.That(win.HasDragPos, Is.True, "the drag moved the window");
                Assert.That(win.DragX, Is.EqualTo(1280f - w - 8f).Within(0.5f), "its right edge stops 8 px inside the screen");
                Assert.That(win.DragY, Is.EqualTo(720f - h - 8f).Within(0.5f), "its bottom edge stops 8 px inside the screen");
                Assert.That(win.Collapsed, Is.False, "a drag does not fold");
            }
        }

        // ---- 4. Over the Esc menu ---------------------------------------------------------------------------------------

        // A pc_menu window shows over FFXU's Esc menu alone: a movie, the map, a save screen, a name entry or the sphere screen
        // hides it with the other windows; other windows still hide under the menu.
        [Test]
        public void Api35PcMenuWindowsStayUpOverTheEscMenuAlone()
        {
            const ModShow pc = ModShow.PcMenu, field = ModShow.Field;
            Assert.That(ModWindowVisibility.ShouldShow(pc | field, baseHidden: false, nameEntryOpen: false, passwordOpen: false, battle: false, gameMenu: false), Is.True, "in play like any window");
            Assert.That(ModWindowVisibility.ShouldShow(pc, baseHidden: false, nameEntryOpen: false, passwordOpen: false, battle: false, gameMenu: false), Is.False,
                "pc_menu alone shows nowhere but over the menu");
            Assert.That(ModWindowVisibility.ShouldShow(pc, baseHidden: true, nameEntryOpen: false, passwordOpen: false, battle: false, gameMenu: false), Is.False, "without the menu: hidden as under it");
            Assert.That(ModWindowVisibility.ShouldShow(pc, baseHidden: true, nameEntryOpen: false, passwordOpen: false, battle: false, gameMenu: false, sphereOpen: false, pcMenuOpen: true, pcOtherHidden: false), Is.True, "over the Esc menu");
            Assert.That(ModWindowVisibility.ShouldShow(pc, baseHidden: true, nameEntryOpen: false, passwordOpen: false, battle: false, gameMenu: false, sphereOpen: false, pcMenuOpen: true, pcOtherHidden: true), Is.False, "a movie, the map or a save screen hides it");
            Assert.That(ModWindowVisibility.ShouldShow(pc, baseHidden: true, nameEntryOpen: false, passwordOpen: false, battle: false, gameMenu: false, sphereOpen: true, pcMenuOpen: true, pcOtherHidden: false), Is.False, "the sphere screen shows its own windows only");
            Assert.That(ModWindowVisibility.ShouldShow(pc, baseHidden: true, nameEntryOpen: true, passwordOpen: true, battle: false, gameMenu: false, sphereOpen: false, pcMenuOpen: true, pcOtherHidden: false), Is.False, "a name entry shows password windows only");
            Assert.That(ModWindowVisibility.ShouldShow(field, baseHidden: true, nameEntryOpen: false, passwordOpen: false, battle: false, gameMenu: false, sphereOpen: false, pcMenuOpen: true, pcOtherHidden: false), Is.False, "other windows still hide under the Esc menu");

            Write("pc35",
                "ffxu.ui.window('w', { title = 'Over', show = 'pc_menu', items = { {'text', 'row'} } })\n" +
                "ffxu.ui.window('f', { title = 'Field', items = { {'text', 'row'} } })\n", Toml("pc35", 35));
            var host = Load();
            var m = host.Find("pc35");
            Assert.That(m.Running, Is.True, m.Error);
            using (var panel = new ToastPanel())
            {
                var pcLayer = new VisualElement { name = UiOrder.PcOverlayLayerName };
                panel.Root.Add(pcLayer);
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root, pcLayer);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var pcRoot = views.RootOfForTest(m.OpenWindows[0]);
                var fieldRoot = views.RootOfForTest(m.OpenWindows[1]);
                Assert.That(pcRoot, Is.Not.Null);
                Assert.That(fieldRoot, Is.Not.Null);
                // in the field: the pc window is down, the other is up
                Assert.That(pcRoot.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(fieldRoot.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                // the Esc menu opens: the other windows hide under it, the pc window stays
                views.SetPcMenu(true, false);
                views.TickAnchored(snap, hidden: true, battle: false, gameMenu: false, now: 1.1, paused: false);
                Assert.That(pcRoot.style.display.value, Is.EqualTo(DisplayStyle.Flex), "over the menu");
                Assert.That(fieldRoot.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(pcRoot.parent, Is.SameAs(pcLayer), "on the Esc menu's own layer, over the menu");
                // lead review B422: over the menu's page the HUD glass (alpha 235, blended in linear space) let a quarter
                // of the page's text show through the window's rows: a window over the menu is opaque
                Assert.That(pcRoot.style.backgroundColor.value.a, Is.EqualTo(1f), "opaque over the Esc menu");
                Assert.That(fieldRoot.style.backgroundColor.value.a, Is.EqualTo(1f),
                    "B464: every framed window is opaque, or windows behind it read through (the old HUD glass went then)");
                // a movie plays: hidden too
                views.SetPcMenu(true, true);
                views.TickAnchored(snap, hidden: true, battle: false, gameMenu: false, now: 1.2, paused: false);
                Assert.That(pcRoot.style.display.value, Is.EqualTo(DisplayStyle.None), "a movie hides it");
                // the menu closes
                views.SetPcMenu(false, false);
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.3, paused: false);
                Assert.That(pcRoot.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(fieldRoot.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            }
        }

        // lead review B422 made windows over the Esc menu opaque; B464 extends that to every framed window:
        // a stacked window behind must never read through the one in front, on any layer.
        [TestCase(false)]
        [TestCase(true)]
        public void Api35FrameOverTheMenuIsOpaqueInBothLooks(bool classic)
        {
            var root = new VisualElement();
            ModWindowFrame.Apply(root, bare: false, 0f, ModWindowStyle.Default, classic, opaque: true);
            Assert.That(root.style.backgroundColor.value.a, Is.EqualTo(1f), "over the menu");
            ModWindowFrame.Apply(root, bare: false, 0f, ModWindowStyle.Default, classic, opaque: false);
            Assert.That(root.style.backgroundColor.value.a, Is.EqualTo(1f), "on the HUD too (B464)");
            ModWindowFrame.Apply(root, bare: false, 0f, ModWindowStyle.Blitz, classic, opaque: true);
            Assert.That(root.style.backgroundColor.value.a, Is.EqualTo(1f), "a blitz card over the menu too");
        }

        // ---- 5. The party's progress ------------------------------------------------------------------------------------

        // ffxu.party.progress() reads the game's own numbers (read-only, a row a party member), says why when no game is
        // loaded, and party_changed fires when they change and when a game loads, not on an unchanged frame.
        [Test]
        public void Api35PartyProgressReadsTheGameAndPartyChangedFiresOnAChangeOnly()
        {
            var svc = new PartyServices { NoGame = true };
            _services = svc;
            Write("party35",
                "local fired = 0\n" +
                "local function read()\n" +
                "  local p, why = ffxu.party.progress()\n" +
                "  if not p then ffxu.log('none ' .. tostring(why)) return end\n" +
                "  local n = 0 for _ in ipairs(p) do n = n + 1 end\n" +
                "  local m = p[2]\n" +
                "  ffxu.log(string.format('%d|%s|%s|%d|%d|%d|%d|%d', n, m.name, tostring(m.joined), m.slv, m.slv_spent, m.slv_total, m.ap, m.ap_next))\n" +
                "  local ok = pcall(function() p[2].slv = 99 end)\n" +
                "  ffxu.log('write ' .. tostring(ok))\n" +
                "end\n" +
                "ffxu.menu.action('read', 'Read', read)\n" +
                "ffxu.on('party_changed', function() fired = fired + 1 ffxu.log('changed ' .. fired) read() end)\n", Toml("party35", 35));
            var host = Load();
            var m = host.Find("party35");
            Assert.That(m.Running, Is.True, m.Error);

            // no game loaded: nil and why; nothing to poll
            Assert.That(host.RunAction("party35", "read"), Is.Null);
            Assert.That(OwnLogs(svc, "party35"), Is.EqualTo(new[] { "none no game is loaded" }));
            host.PollParty();
            host.PollParty();
            Assert.That(OwnLogs(svc, "party35").Count, Is.EqualTo(1), "no event without a game");

            // a game loads: one event, and the mod reads the game's own numbers
            svc.NoGame = false;
            svc.Party[1] = new ModPartyProgress { Index = 1, Name = "Yuna", Joined = true, Slv = 3, SlvSpent = 4, Ap = 250, ApNext = 1000 };
            host.PollParty();
            Assert.That(OwnLogs(svc, "party35"), Is.EqualTo(new[]
            {
                "none no game is loaded", "changed 1", "7|Yuna|true|3|4|7|250|1000", "write false",
            }));
            int count = OwnLogs(svc, "party35").Count;
            host.PollParty();
            host.PollParty();
            Assert.That(OwnLogs(svc, "party35").Count, Is.EqualTo(count), "the same numbers: no event");

            // AP was granted
            svc.Party[1].Ap = 1250;
            host.PollParty();
            var logs = OwnLogs(svc, "party35");
            Assert.That(logs.Count, Is.EqualTo(count + 3), "the event, and its read");
            Assert.That(logs[count], Is.EqualTo("changed 2"));
            Assert.That(logs[count + 1], Is.EqualTo("7|Yuna|true|3|4|7|1250|1000"));
        }

        // ---- 6. Checkbox rows -------------------------------------------------------------------------------------------

        // ffxu.menu.toggle is a checkbox row on the mod's page: running it flips it, the handler's answer is the new state,
        // the page is told the row changed, and the same id registers it again (checked = sets the state).
        [Test]
        public void Api35MenuToggleFlipsWhenRunAndTakesTheHandlersAnswer()
        {
            Write("tog35",
                "local on = false\n" +
                "ffxu.menu.toggle('win', 'Show window', function() on = not on return on end, { description = 'Opens it', checked = false })\n" +
                "ffxu.menu.toggle('plain', 'Plain flip', function() end, 'Flips by itself')\n" +
                "ffxu.menu.action('resay', 'Resay', function()\n" +
                "  ffxu.menu.toggle('win', 'Show window', function() on = not on return on end, { description = 'Opens it', checked = on })\n" +
                "end)\n", Toml("tog35", 35));
            var host = Load();
            var m = host.Find("tog35");
            Assert.That(m.Running, Is.True, m.Error);
            ModMenuAction win = m.Actions[0], plain = m.Actions[1];
            Assert.That(m.Actions.Count, Is.EqualTo(3));
            Assert.That(win.Toggle, Is.True);
            Assert.That(win.Checked, Is.False);
            Assert.That(win.Description, Is.EqualTo("Opens it"));
            Assert.That(plain.Toggle, Is.True);
            Assert.That(plain.Description, Is.EqualTo("Flips by itself"), "a fourth string is the description");
            int version = host.ActionsVersion;
            Assert.That(host.RunAction("tog35", "win"), Is.Null);
            Assert.That(win.Checked, Is.True, "the handler's answer is the new state");
            Assert.That(host.ActionsVersion, Is.EqualTo(version + 1), "the page lists the toggle again: it changed");
            Assert.That(host.RunAction("tog35", "plain"), Is.Null);
            Assert.That(plain.Checked, Is.True, "no answer: flipped");
            Assert.That(host.RunAction("tog35", "plain"), Is.Null);
            Assert.That(plain.Checked, Is.False);
            Assert.That(host.RunAction("tog35", "win"), Is.Null);
            Assert.That(win.Checked, Is.False);
            // registered again with checked = the mod's state: taken; a later run flips from there
            Assert.That(host.RunAction("tog35", "resay"), Is.Null);
            Assert.That(m.Actions.Count, Is.EqualTo(3), "the same id replaces");
            Assert.That(m.Actions[0], Is.SameAs(win));
            Assert.That(win.Checked, Is.False, "the mod's state: off");
            Assert.That(host.RunAction("tog35", "win"), Is.Null);
            Assert.That(win.Checked, Is.True);
            Assert.That(host.RunAction("tog35", "resay"), Is.Null);
            Assert.That(win.Checked, Is.True, "the mod's state: on");
            Assert.That(OwnLogs(_services, "tog35"), Is.Empty, "nothing logged");
        }

        // ---- 7. A toast's whole text ------------------------------------------------------------------------------------

        // A mod's toast keeps its whole text (2,000 characters at most) for the Mods page's output box; the one-line note
        // still gets its 120.
        [Test]
        public void AModsToastKeepsItsWholeTextForTheOutputBox()
        {
            string text = new string('x', 1500);
            Write("toast35", "ffxu.ui.toast('" + text + "')\n", Toml("toast35", 35));
            var host = Load();
            string whole = host.ToastOutput("toast35");
            Assert.That(whole, Is.EqualTo(text), "whole: 1,500 characters, not cut");
            Assert.That(host.ToastWhole("toast35"), Is.EqualTo(text.Substring(0, ModHost.ToastLength - 1) + "…"), "the note keeps its 120");
            Assert.That(host.ToastOutput("no-such-mod"), Is.EqualTo(""));
        }
    }
}
