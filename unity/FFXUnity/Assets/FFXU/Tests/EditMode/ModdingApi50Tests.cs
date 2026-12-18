// FFXU (lane B506, arena-helper): mod API 50 tests: resizable mod windows (the grip's math, the spec's refusals, a
// resize saved with the place and restored, a grip drag through the pointer, a shrunk screen re-clamping the styles,
// a non-resizable window staying its spec's size) and the arena list's fiend names per row (the tracker's fill, the
// region's name refresh, ffxu.state.arena.names from Lua at API 50 only), with the keeper screens' area labels
// joined into ffxu.state.arena.area_names through the arena list's own areas.
using System;
using System.Collections.Generic;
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
        // ---- 1. The resize math -----------------------------------------------------------------------------------------

        [Test]
        public void Api50ResizeMathClampsTheSizeIntoMinMaxAndTheScreen()
        {
            var min = new Vector2(100, 80);
            var max = new Vector2(500, 400);
            var avail = new Vector2(1200, 700);

            // inside the bounds: as asked
            Assert.That(WindowResize.ClampSize(new Vector2(300, 250), min, max, avail), Is.EqualTo(new Vector2(300, 250)));
            // under the minimum and over the maximum: both clamped
            Assert.That(WindowResize.ClampSize(new Vector2(20, 20), min, max, avail), Is.EqualTo(min));
            Assert.That(WindowResize.ClampSize(new Vector2(900, 700), min, max, avail), Is.EqualTo(max));
            // the maximum binds first (900 → 500); the screen trims only what is left over it
            Assert.That(WindowResize.ClampSize(new Vector2(900, 700), min, max, new Vector2(600, 300)), Is.EqualTo(new Vector2(500, 300)));
            // the screen's room is smaller than the maximum: the screen wins
            Assert.That(WindowResize.ClampSize(new Vector2(900, 700), min, max, new Vector2(400, 300)), Is.EqualTo(new Vector2(400, 300)));
            // the screen is too small for even the minimum: the screen wins over the minimum
            Assert.That(WindowResize.ClampSize(new Vector2(300, 250), min, max, new Vector2(50, 30)), Is.EqualTo(new Vector2(50, 30)));
            // a NaN/∞ size falls back to the minimum
            Assert.That(WindowResize.ClampSize(new Vector2(float.NaN, float.PositiveInfinity), min, max, avail), Is.EqualTo(min));
            // a negative room gives a zero size (never off the screen)
            Assert.That(WindowResize.ClampSize(new Vector2(300, 250), min, max, new Vector2(-5, 0)), Is.EqualTo(Vector2.zero));

            // a step is the start size plus the pointer's move, clamped the same way
            Assert.That(WindowResize.Step(new Vector2(200, 100), Vector2.zero, new Vector2(100, 150), min, max, avail),
                Is.EqualTo(new Vector2(300, 250)));
            Assert.That(WindowResize.Step(new Vector2(200, 100), new Vector2(50, 50), new Vector2(0, 0), min, max, avail),
                Is.EqualTo(new Vector2(150, 80)), "shrunk under the minimum: the height takes it, the width stays over it");

            // the room a window has left in its layer: the layer minus its top-left corner and the margin
            Assert.That(WindowResize.Available(new Vector2(1280, 720), new Vector2(300, 100), 8f), Is.EqualTo(new Vector2(972, 612)));
            Assert.That(WindowResize.Available(new Vector2(1280, 720), new Vector2(-50, 0), 8f), Is.EqualTo(new Vector2(1272, 712)),
                "a corner off the screen leaves it the whole room from the edge");
            Assert.That(WindowResize.Available(new Vector2(1280, 720), new Vector2(float.NaN, float.NaN), 8f), Is.EqualTo(new Vector2(1264, 704)));
            Assert.That(WindowResize.Available(new Vector2(1280, 720), new Vector2(2000, 2000), 0f), Is.EqualTo(Vector2.zero));
        }

        // ---- 2. The spec's refusals --------------------------------------------------------------------------------------

        // resizable needs a title, a window that is not bare and one that does not follow a battler; its bounds need
        // numbers and min ≤ max; a mod at API 44 gets the window it always had.
        [Test]
        public void Api50AResizableWindowNeedsATitleNeitherBareNorAFollowerAndFitsItsBounds()
        {
            Write("res50", @"
                local function refused(id, spec)
                  local ok, err = pcall(ffxu.ui.window, id, spec)
                  ffxu.log(id .. ' ' .. tostring(ok) .. ' ' .. tostring(err))
                end
                ffxu.ui.window('good', { title = 'W', resizable = true, items = { {'text', 'row'} } })
                ffxu.log('good true')
                refused('b', { title = 'B', bare = true, resizable = true, items = { {'text', 'row'} } })
                refused('f', { title = 'F', follow = 0, resizable = true, items = { {'text', 'row'} } })
                refused('t', { resizable = true, items = { {'text', 'row'} } })
                refused('w1', { title = 'W', resizable = true, min_width = 200, max_width = 100, items = { {'text', 'row'} } })
                refused('w2', { title = 'W', resizable = true, min_height = 300, max_height = 200, items = { {'text', 'row'} } })
                refused('w3', { title = 'W', resizable = true, min_width = 'x', items = { {'text', 'row'} } })
            ", Toml("res50", 50));
            var host = Load();
            var m = host.Find("res50");
            Assert.That(m.Running, Is.True, m.Error);
            var good = Window41(m, "good");
            Assert.That(good.Resizable, Is.True);
            Assert.That((good.MinWidth, good.MinHeight, good.MaxWidth), Is.EqualTo((96f, 64f, 1600f)),
                "the defaults: 96×64 at least, 1600 wide at most");

            var own = OwnLogs(_services, "res50");
            Assert.That(own.Count, Is.GreaterThanOrEqualTo(7), string.Join(" | ", own));
            Assert.That(own[0], Does.StartWith("good true"), "the good window is made");
            Assert.That(own[1], Does.Contain("resizable needs a title"), "a bare window is refused");
            Assert.That(own[2], Does.Contain("resizable needs a title"), "a battler follower is refused");
            Assert.That(own[3], Does.Contain("resizable needs a title"), "a window without a title is refused");
            Assert.That(own[4], Does.Contain("min_width must not be over max_width"));
            Assert.That(own[5], Does.Contain("min_height must not be over max_height"));
            Assert.That(own[6], Does.Contain("'min_width' must be a number"));
            host.UnloadAll();

            // API 44: resizable is not there, the window is made as it always was
            Write("old44", "ffxu.ui.window('w', { title = 'W', resizable = true, items = { {'text', 'row'} } })", Toml("old44", 44));
            var again = Load();
            var old = again.Find("old44");
            Assert.That(old.Running, Is.True, old.Error);
            var w = Window41(old, "w");
            Assert.That(w, Is.Not.Null);
            Assert.That(w.Resizable, Is.False, "API 44's window is made without the field");
            Assert.That(OwnLogs(_services, "old44"), Is.Empty, "no refusal below API 50");
            again.UnloadAll();
        }

        // ---- 3. A resize is saved with the place and restored -------------------------------------------------------------

        [Test]
        public void Api50AResizableWindowResizesClampsSavesAndRestoresItsSize()
        {
            Write("size50", @"
                local function open(size)
                  local spec = { title = 'W', anchor = 'top_left', width = 200, height = 100, draggable = true, remember = true,
                    resizable = true, min_width = 100, min_height = 80, max_width = 500, max_height = 400,
                    items = { {'text', 'row'} } }
                  if size then spec.size_w = size[1]; spec.size_h = size[2] end
                  ffxu.ui.window('w', spec)
                end
                open()
                ffxu.menu.action('open', 'Open', function() open() end)
                ffxu.menu.action('shut', 'Shut', function() ffxu.ui.close('w') end)
                ffxu.menu.action('ask', 'Ask', function() open({ 220, 140 }) end)
            ", Toml("size50", 50));
            var host = Load();
            var m = host.Find("size50");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
            Assert.That(win.Resizable, Is.True);
            Assert.That(win.HasSize, Is.False, "at its spec's size until the player resizes");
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
                Assert.That((root.layout.width, root.layout.height), Is.EqualTo((200f, 100f)).Within(0.5f), "the spec's size");
                Assert.That(root.Q<ScrollView>("mod-body-scroll"), Is.Not.Null, "a resizable window's body is a scroll view");
                Assert.That(root.Q("mod-window-resize"), Is.Not.Null, "the grip is there");
                Assert.That(root.Q<Button>("mod-window-close"), Is.Null, "not closable: no [×]");
                Assert.That(win.Items.Count, Is.EqualTo(1));
                Assert.That(win.Items[0].Kind, Is.EqualTo(ModItemKind.Text));

                // the player's grip (the test is it): 300×250
                Assert.That(views.ResizeWindowForTest(win, 300, 250), Is.True);
                Assert.That(win.HasSize, Is.True);
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((300f, 250f)).Within(0.01f));
                Assert.That((win.CurrentWidth, win.CurrentHeight), Is.EqualTo((300f, 250f)).Within(0.01f),
                    "B506 fix: the drawn size reads the player's size, not the spec's (the live run failed here)");
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                panel.Layout();
                Assert.That((root.layout.width, root.layout.height), Is.EqualTo((300f, 250f)).Within(0.5f), "laid out to it");
                Assert.That((win.CurrentWidth, win.CurrentHeight), Is.EqualTo((300f, 250f)).Within(0.01f),
                    "still the player's size after a layout tick");

                // past the maximum and under the minimum: both stop at their bound
                Assert.That(views.ResizeWindowForTest(win, 900, 700), Is.True);
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((500f, 400f)).Within(0.01f), "clamped to the max");
                Assert.That(views.ResizeWindowForTest(win, 20, 20), Is.True);
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((100f, 80f)).Within(0.01f), "clamped to the min");
                Assert.That(views.ResizeWindowForTest(win, 400, 300), Is.True, "back to a middle size for the save");
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((400f, 300f)).Within(0.01f));

                // closed and opened again: the size the player left, without the mod asking
                Assert.That(host.RunAction("size50", "shut"), Is.Null);
                Assert.That(m.OpenWindows.Count, Is.EqualTo(0));
                Assert.That(host.RunAction("size50", "open"), Is.Null);
                var again = m.OpenWindows[0];
                Assert.That(again, Is.Not.SameAs(win));
                Assert.That(again.HasSize, Is.True, "reopens the size the player left");
                Assert.That((again.SizeW, again.SizeH), Is.EqualTo((400f, 300f)).Within(0.01f));
                Assert.That((again.CurrentWidth, again.CurrentHeight), Is.EqualTo((400f, 300f)).Within(0.01f),
                    "the reopened window's drawn size is the remembered one");
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.2, paused: false);
                panel.Layout();
                var root2 = views.RootOfForTest(again);
                Assert.That((root2.layout.width, root2.layout.height), Is.EqualTo((400f, 300f)).Within(0.5f));

                // the mod asks for a size (its own saved one, say): that ask wins
                Assert.That(host.RunAction("size50", "ask"), Is.Null);
                Assert.That(m.OpenWindows[0], Is.SameAs(again), "the same id is the same window");
                Assert.That((again.SizeW, again.SizeH), Is.EqualTo((220f, 140f)).Within(0.01f), "the mod's changed ask wins");
            }
            host.UnloadAll();
        }

        [Test]
        public void Api50ARightAnchoredWindowGrowsLeftwardAndClampsByItsLayer()
        {
            Write("anchor50", @"
                ffxu.ui.window('w', { title = 'W', anchor = 'top_right', width = 200, height = 100,
                  resizable = true, min_width = 100, min_height = 80,
                  items = { {'text', 'row'} } })
            ", Toml("anchor50", 50));
            var host = Load();
            var m = host.Find("anchor50");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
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
                Assert.That((root.layout.width, root.layout.height), Is.EqualTo((200f, 100f)).Within(0.5f), "the spec's size");
                float rightBefore = root.worldBound.xMax;

                // B506: a right-anchored window grows leftward, so the room it may take lives on its free
                // (left) side — the old rule counted only the room right of its own top-left corner and
                // capped the width at the window's current width (the live Arena window stopped at winW+8)
                Assert.That(views.ResizeWindowForTest(win, 460, 420), Is.True);
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((460f, 420f)).Within(0.01f), "both axes reach the ask");
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                panel.Layout();
                Assert.That((root.layout.width, root.layout.height), Is.EqualTo((460f, 420f)).Within(0.5f), "laid out leftward");
                Assert.That(root.worldBound.xMax, Is.EqualTo(rightBefore).Within(1.5f), "the right edge stays pinned while the window grows leftward");
                Assert.That(root.worldBound.x, Is.GreaterThanOrEqualTo(8f), "still inside the layer's margin");

                // beyond even the layer's room: the clamp is the layer itself (16 margin + 8 gap = width
                // 1280-24=1256, height 720-16-8=696), not the old window-width cap
                Assert.That(views.ResizeWindowForTest(win, 2000, 700), Is.True);
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((1256f, 696f)).Within(2f), "clamped by the layer on both axes");
            }
            host.UnloadAll();
        }

        // ---- 4. A grip drag through the pointer ---------------------------------------------------------------------------

        [Test]
        public void Api50AGripDragResizesTheWindowAndSavesIt()
        {
            Write("grip50", @"
                local function open()
                  ffxu.ui.window('w', { title = 'W', anchor = 'top_left', width = 200, height = 100, draggable = true,
                    remember = true, resizable = true, min_width = 100, min_height = 80, max_width = 500, max_height = 400,
                    items = { {'text', 'row'} } })
                end
                open()
                ffxu.menu.action('shut', 'Shut', function() ffxu.ui.close('w') end)
                ffxu.menu.action('open', 'Open', open)
            ", Toml("grip50", 50));
            var host = Load();
            var m = host.Find("grip50");
            Assert.That(m.Running, Is.True, m.Error);
            var win = m.OpenWindows[0];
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
                var grip = root.Q("mod-window-resize");
                Assert.That(grip, Is.Not.Null);
                Vector2 at = grip.worldBound.center;

                // down on the grip, drag 600 × 400 (past the maximum), release
                using (var down = PointerDownEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDown, button = 0, mousePosition = at }))
                { down.target = grip; grip.SendEvent(down); }
                using (var move = PointerMoveEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDrag, button = 0, mousePosition = at + new Vector2(600, 400) }))
                { move.target = grip; grip.SendEvent(move); }
                Assert.That(win.HasSize, Is.True, "the drag moves the size while it goes");
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((500f, 400f)).Within(0.5f), "the grip stops at the maximum");
                using (var up = PointerUpEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseUp, button = 0, mousePosition = at + new Vector2(600, 400) }))
                { up.target = grip; grip.SendEvent(up); }
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((500f, 400f)).Within(0.5f), "the drop keeps it");

                // a click on the grip (under the threshold) resizes nothing
                float w0 = win.SizeW, h0 = win.SizeH;
                using (var down2 = PointerDownEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDown, button = 0, mousePosition = at }))
                { down2.target = grip; grip.SendEvent(down2); }
                using (var move2 = PointerMoveEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDrag, button = 0, mousePosition = at + new Vector2(2, 2) }))
                { move2.target = grip; grip.SendEvent(move2); }
                using (var up2 = PointerUpEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseUp, button = 0, mousePosition = at + new Vector2(2, 2) }))
                { up2.target = grip; grip.SendEvent(up2); }
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((w0, h0)).Within(0.01f), "a click is not a resize");
                Assert.That(win.HasDragPos, Is.False, "the grip is not the title bar");

                // remembered: closed and opened again, the size the grip left, without the mod asking
                Assert.That(host.RunAction("grip50", "shut"), Is.Null);
                Assert.That(host.RunAction("grip50", "open"), Is.Null);
                var again = m.OpenWindows[0];
                Assert.That(again.HasSize, Is.True, "the size was saved with the place");
                Assert.That((again.SizeW, again.SizeH), Is.EqualTo((500f, 400f)).Within(0.5f));
            }
            host.UnloadAll();
        }

        // ---- 5. A shrunk screen keeps the window whole, its remembered size keeping ---------------------------------------

        [Test]
        public void Api50AShrunkScreenKeepsTheWindowWholeWithItsRememberedSizeKeeping()
        {
            Write("shrink50",
                "ffxu.ui.window('w', { title = 'W', anchor = 'top_left', width = 200, height = 100, draggable = true, remember = true,\n" +
                "  resizable = true, min_width = 100, min_height = 80, items = { {'text', 'row'} } })\n",
                Toml("shrink50", 50));
            var host = Load();
            var win = host.Find("shrink50").OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();
                Assert.That(views.ResizeWindowForTest(win, 800, 600), Is.True);
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                panel.Layout();

                // the screen shrinks under the window: its styles re-clamp, the remembered size keeps
                panel.Root.style.width = 400;
                panel.Root.style.height = 300;
                panel.Layout();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.2, paused: false);
                panel.Layout();
                var root = views.RootOfForTest(win);
                Assert.That(root.layout.width, Is.LessThanOrEqualTo(400f - 24f + 1f), "whole inside the shrunk screen");
                Assert.That(root.layout.height, Is.LessThanOrEqualTo(300f - 24f + 1f));
                Assert.That((win.SizeW, win.SizeH), Is.EqualTo((800f, 600f)).Within(0.01f),
                    "the remembered size keeps: a bigger screen brings it back whole");

                // and the screen grows again: back to the size the player left
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                panel.Layout();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.3, paused: false);
                panel.Layout();
                Assert.That((root.layout.width, root.layout.height), Is.EqualTo((800f, 600f)).Within(0.5f), "restored whole");
            }
            host.UnloadAll();
        }

        // ---- 6. A non-resizable window stays its spec's size ---------------------------------------------------------------

        [Test]
        public void Api50ANonResizableWindowStaysItsSpecsSizeAndLosesItWhenTheGripGoes()
        {
            Write("plain50", @"
                ffxu.ui.window('p', { title = 'P', width = 180, height = 90, draggable = true, items = { {'text', 'row'} } })
                local function open()
                  ffxu.ui.window('r', { title = 'R', width = 180, height = 90, draggable = true, remember = true, resizable = true,
                    items = { {'text', 'row'} } })
                end
                open()
                ffxu.menu.action('plain', 'Plain', function()
                  ffxu.ui.window('r', { title = 'R', width = 180, height = 90, draggable = true, remember = true,
                    items = { {'text', 'row'} } })
                end)
            ", Toml("plain50", 50));
            var host = Load();
            var m = host.Find("plain50");
            Assert.That(m.Running, Is.True, m.Error);
            var plain = Window41(m, "p");
            var res = Window41(m, "r");
            Assert.That(plain.Resizable, Is.False);
            using (var panel = new ToastPanel())
            {
                panel.Root.style.width = 1280;
                panel.Root.style.height = 720;
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();
                var proot = views.RootOfForTest(plain);
                Assert.That((proot.layout.width, proot.layout.height), Is.EqualTo((180f, 90f)).Within(0.5f));
                Assert.That(proot.Q("mod-window-resize"), Is.Null, "no grip");
                Assert.That(proot.Q<ScrollView>("mod-body-scroll"), Is.Null, "no scroll view");
                Assert.That(views.ResizeWindowForTest(plain, 400, 300), Is.False, "nothing to resize with");
                Assert.That(views.DragWindowForTest(plain, 100, 50), Is.True, "a drag still moves it");
                Assert.That(plain.HasSize, Is.False, "a drag is not a resize");

                // the resizable one resized, then its spec drops the grip: the size goes with it
                Assert.That(views.ResizeWindowForTest(res, 300, 200), Is.True);
                Assert.That(res.HasSize, Is.True);
                Assert.That(host.RunAction("plain50", "plain"), Is.Null);
                Assert.That(res.Resizable, Is.False);
                Assert.That(res.HasSize, Is.False, "the player's size is not kept without the grip");
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                panel.Layout();
                var rroot = views.RootOfForTest(res);
                Assert.That((rroot.layout.width, rroot.layout.height), Is.EqualTo((180f, 90f)).Within(0.5f), "back to the spec");
                Assert.That(rroot.Q("mod-window-resize"), Is.Null, "the grip went");
            }
            host.UnloadAll();
        }

        // ---- 7. The tracker fills every row's name ------------------------------------------------------------------------

        [Test]
        public void Api50TheTrackerFillsEveryRowsNameAndRefreshesTheRegion()
        {
            var state = Api41ArenaState(); // the list's monsters known, no names yet
            var reader = new Api41Reader(); // the whole-language table: 123 Ragora, 124 Killer Bee
            var thread = new Api41Thread();
            var tracker = new ArenaRegionTracker(thread.Run);
            const string Game = "game", Mods = "mods", En = "en";
            state.Map = 62;

            // one read: the region is filled, and every row's name with it
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionKnown, Is.True);
            Assert.That(state.ArenaNames[31], Is.EqualTo("Ragora"));
            Assert.That(state.ArenaNames[40], Is.EqualTo("Killer Bee"));
            Assert.That(state.ArenaNames[0], Is.EqualTo(""), "a row the table does not name");
            Assert.That(state.ArenaNamesVersion, Is.EqualTo(1));
            Assert.That(state.ArenaRegionNames, Is.EqualTo(new[] { "Ragora", "Killer Bee" }));
            Assert.That(tracker.TakePending(), Is.True, "one event for the fill");

            // again and again: nothing changes, no version, no event
            int names = state.ArenaNamesVersion, region = state.ArenaRegionVersion;
            tracker.Read(state, reader, Game, Mods, En);
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaNamesVersion, Is.EqualTo(names));
            Assert.That(state.ArenaRegionVersion, Is.EqualTo(region));
            Assert.That(tracker.TakePending(), Is.False);

            // the region is left (a room whose encounters hold no arena fiend): one event, the names keep (they are
            // the list's, not the room's)
            state.Map = 63;
            reader.Answer = (map, level) => new ArenaRegionRead { Map = map, Ok = true, Monsters = new int[0], Names = null };
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionKnown, Is.True, "an empty answer is an answer, not a failure");
            Assert.That(state.ArenaRegionRows, Is.Empty);
            Assert.That(state.ArenaNamesVersion, Is.EqualTo(1), "no table, nothing to fill");
            Assert.That(state.ArenaNames[31], Is.EqualTo("Ragora"));
            Assert.That(tracker.TakePending(), Is.True);
            region = state.ArenaRegionVersion;

            // re-enter a fiend room while the name table is missing: the rows are there, named by their fallback
            state.Map = 64;
            reader.Answer = (map, level) => new ArenaRegionRead { Map = map, Ok = true, Monsters = new[] { 123, 240 } };
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionRows, Is.EqualTo(new[] { 31, 40 }));
            Assert.That(state.ArenaRegionNames, Is.EqualTo(new[] { "m123", "m124" }), "the fallback until the table comes");
            Assert.That(state.ArenaNamesVersion, Is.EqualTo(1), "the list's names hold from the earlier fill");
            Assert.That(tracker.TakePending(), Is.True);
            region = state.ArenaRegionVersion;

            // the table arrives (the reader finished, say): the rows' fallbacks become the names, even though the
            // list's rows had them already — the region's own columns were the stale ones
            reader.Answer = (map, level) => new ArenaRegionRead
            {
                Map = map, Ok = true, Monsters = new[] { 123, 240 },
                Names = new Dictionary<int, string> { [123] = "Ragora", [124] = "Killer Bee" },
            };
            state.Map = 65;
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionNames, Is.EqualTo(new[] { "Ragora", "Killer Bee" }), "the region's rows follow");
            Assert.That(state.ArenaNamesVersion, Is.EqualTo(1), "the list's rows had these names already");
            Assert.That(state.ArenaRegionVersion, Is.GreaterThan(region));
            Assert.That(tracker.TakePending(), Is.True, "the window rebuilds on it");

            // off and on again: the region comes back with one event; the same names move nothing
            tracker.Reset(state);
            Assert.That(state.ArenaNames[31], Is.EqualTo("Ragora"), "the names are the list's, not the room's");
            Assert.That(tracker.TakePending(), Is.False, "the reset itself fires no event");
            region = state.ArenaRegionVersion;
            names = state.ArenaNamesVersion;
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionKnown, Is.True);
            Assert.That(state.ArenaRegionNames, Is.EqualTo(new[] { "Ragora", "Killer Bee" }));
            Assert.That(state.ArenaNamesVersion, Is.EqualTo(names));
            Assert.That(state.ArenaRegionVersion, Is.GreaterThan(region));
            Assert.That(tracker.TakePending(), Is.True, "the region's return is the event");
        }

        // ---- 8. ffxu.state.arena.names from Lua, API 50 only --------------------------------------------------------------

        [Test]
        public void Api50LuaSeesTheArenaNamesFromApi50Only()
        {
            _state = Api41ArenaState();
            _state.ArenaNames[31] = "Ragora";
            _state.ArenaNames[40] = "Killer Bee";
            _state.ArenaNamesVersion = 1;
            Write("old44", "ffxu.on('update', function() ffxu.log(tostring(ffxu.state.arena.names)) end)", Toml("old44", 44));
            Write("new50", @"
                ffxu.on('update', function()
                    local a = ffxu.state.arena
                    local ok = pcall(function() a.names[1] = 'x' end)
                    ffxu.log(tostring(a.names ~= nil) .. ' | ' .. tostring(#a.names) .. ' | ' .. a.names[32] .. ' | '
                        .. tostring(a.names[1] == '') .. ' | ' .. tostring(ok))
                end)
            ", Toml("new50", 50));
            var host = Load();
            Assert.That(host.Find("new50").Running, Is.True, host.Find("new50").Error);
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("old44"), Does.Contain("nil"), "a mod at API 44 has no names table");
            Assert.That(OwnLogs(_services, "new50"),
                Does.Contain("true | 139 | Ragora | true | false"), "139 rows, read-only, '' where the list has none");
            host.UnloadAll();
        }

        // ---- 9. The keeper screens' labels join into area names -----------------------------------------------------------

        /// <summary>The keeper screens' labels as the native read gives them: two areas with rows, one of each kind of
        /// screenless area (no rows, no name) and a row the list has not read (area 0).</summary>
        private static ArenaRegion.ArenaAreaHelp Api50Help() => new ArenaRegion.ArenaAreaHelp
        {
            Title = "Monster Arena",
            Labels =
            {
                new ArenaRegion.ArenaAreaHelp.AreaLabel { Name = "Kilika", Rosters = new[] { 31, 40 } },
                new ArenaRegion.ArenaAreaHelp.AreaLabel { Name = "Besaid", Rosters = new[] { 0 } },
                new ArenaRegion.ArenaAreaHelp.AreaLabel { Name = "Mid", Rosters = new[] { 5, 0, 7 } },
                new ArenaRegion.ArenaAreaHelp.AreaLabel { Name = "NoRows", Rosters = new int[0] },
                new ArenaRegion.ArenaAreaHelp.AreaLabel { Name = "", Rosters = new[] { 1 } },
            },
        };

        [Test]
        public void Api50TheKeeperLabelsJoinIntoAreaNamesOnlyWhereTheyChange()
        {
            var state = Api41ArenaState(); // row 31 and 40 area 3, every other row 4 + row % 10
            var names = state.ArenaAreaNames;

            Assert.That(ArenaRegion.JoinAreaNames(null, Api50Help(), names), Is.False, "no areas, no join");
            Assert.That(ArenaRegion.JoinAreaNames(state.ArenaAreas, null, names), Is.False, "no help, no join");

            Assert.That(ArenaRegion.JoinAreaNames(state.ArenaAreas, Api50Help(), names), Is.True);
            Assert.That(names[3], Is.EqualTo("Kilika"), "both roster rows agree on area 3");
            Assert.That(names[4], Is.EqualTo("Besaid"));
            Assert.That(names[9], Is.EqualTo("Mid"), "row 9 is the first row of the label with a read area");
            Assert.That(names[12], Is.Null, "an area no keeper label names keeps its unfilled entry");
            for (int area = 0; area < names.Length; area++)
                if (area != 3 && area != 4 && area != 9) Assert.That(names[area], Is.Null, "area " + area + " untouched");

            // again: nothing changed, nothing moved
            Assert.That(ArenaRegion.JoinAreaNames(state.ArenaAreas, Api50Help(), names), Is.False);

            // rows the list has not read (area 0) are skipped: a label whose every row is unread names nothing
            var unread = new int[139]; // all 0
            unread[50] = 6;
            var late = new ArenaRegion.ArenaAreaHelp { Labels = { new ArenaRegion.ArenaAreaHelp.AreaLabel { Name = "Late", Rosters = new[] { 50, 51 } } } };
            Assert.That(ArenaRegion.JoinAreaNames(unread, late, names), Is.True);
            Assert.That(names[6], Is.EqualTo("Late"));
            Assert.That(ArenaRegion.JoinAreaNames(unread, new ArenaRegion.ArenaAreaHelp { Labels = { new ArenaRegion.ArenaAreaHelp.AreaLabel { Name = "Lost", Rosters = new[] { 51 } } } }, names),
                Is.False, "a label with only unread rows changes nothing");
        }

        [Test]
        public void Api50TheTrackerJoinsTheKeeperAreaNamesOnceAndKeepsThem()
        {
            var state = Api41ArenaState();
            var reader = new Api41Reader();
            var thread = new Api41Thread();
            var tracker = new ArenaRegionTracker(thread.Run);
            const string Game = "game", Mods = "mods", En = "en";
            state.Map = 62;
            var help = Api50Help();

            // one read with the keeper labels: the areas are named, one event for the fill
            reader.Answer = (map, level) => new ArenaRegionRead { Map = map, Ok = true, Monsters = new[] { 123, 240 },
                Names = new Dictionary<int, string> { [123] = "Ragora", [124] = "Killer Bee" }, Help = help };
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaAreaNames[3], Is.EqualTo("Kilika"));
            Assert.That(state.ArenaAreaNames[4], Is.EqualTo("Besaid"));
            Assert.That(state.ArenaAreaNamesVersion, Is.EqualTo(1));
            Assert.That(tracker.TakePending(), Is.True, "one event for the area fill");

            // the same labels again: nothing moves
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaAreaNamesVersion, Is.EqualTo(1));
            Assert.That(tracker.TakePending(), Is.False);

            // a read whose help failed: the names keep (they are the list's, not the room's)
            state.Map = 63;
            reader.Answer = (map, level) => new ArenaRegionRead { Map = map, Ok = true, Monsters = new int[0] };
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaAreaNamesVersion, Is.EqualTo(1), "no help, nothing to join");
            Assert.That(state.ArenaAreaNames[3], Is.EqualTo("Kilika"));
            Assert.That(tracker.TakePending(), Is.True, "the room change is still an event");

            // the help comes back (a fresh table, same names): the join runs, no name moved, no version
            state.Map = 64;
            reader.Answer = (map, level) => new ArenaRegionRead { Map = map, Ok = true, Monsters = new[] { 123 }, Help = Api50Help() };
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaAreaNamesVersion, Is.EqualTo(1), "the same names move nothing");
            Assert.That(tracker.TakePending(), Is.True, "the room change is the event");

            // the list unread (areas all 0): the join waits, the names keep
            state.ArenaKnown = false;
            Array.Clear(state.ArenaAreas, 0, state.ArenaAreas.Length);
            state.Map = 65;
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaAreaNamesVersion, Is.EqualTo(1), "unread areas: the join waits");
            Assert.That(state.ArenaAreaNames[3], Is.EqualTo("Kilika"));
            Assert.That(tracker.TakePending(), Is.True, "the room change is the event");

            // the list back: the areas are named once more (the same labels, the same names); the region being
            // known again is itself one event, and the room settles quiet after it
            state.ArenaKnown = true;
            for (int i = 0; i < state.ArenaAreas.Length; i++) state.ArenaAreas[i] = 4 + i % 10;
            state.ArenaAreas[31] = 3; state.ArenaAreas[40] = 3;
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaAreaNamesVersion, Is.EqualTo(1), "the same names again: no version");
            Assert.That(tracker.TakePending(), Is.True, "the region is known again: the rebuild event");
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(tracker.TakePending(), Is.False, "a settled room is quiet");
        }

        // Lane B537: the room census's names (the areas no keeper screen lists) join into the empty entries, a keeper
        // label always wins its own area, another language's table replaces both kinds, and bad entries change nothing.
        [Test]
        public void Api52TheCensusNamesFillTheAreasNoKeeperScreenLists()
        {
            var state = Api41ArenaState();
            var names = state.ArenaAreaNames;
            var help = Api50Help();
            help.Areas.Add(new ArenaRegion.ArenaAreaHelp.AreaName { Area = 11, Name = "High Peak" });
            help.Areas.Add(new ArenaRegion.ArenaAreaHelp.AreaName { Area = 13, Name = "Inside It" });
            help.Areas.Add(new ArenaRegion.ArenaAreaHelp.AreaName { Area = 14, Name = "Far Halls" });
            help.Areas.Add(new ArenaRegion.ArenaAreaHelp.AreaName { Area = 0, Name = "Nowhere" }); // no area
            help.Areas.Add(new ArenaRegion.ArenaAreaHelp.AreaName { Area = 99, Name = "Out of range" });
            help.Areas.Add(new ArenaRegion.ArenaAreaHelp.AreaName { Area = 12, Name = "" }); // no name
            help.Areas.Add(new ArenaRegion.ArenaAreaHelp.AreaName { Area = 4, Name = "Census says" }); // a keeper label's area
            Assert.That(ArenaRegion.JoinAreaNames(state.ArenaAreas, help, names), Is.True);
            Assert.That(names[11], Is.EqualTo("High Peak"), "an area no keeper screen lists takes the census name");
            Assert.That(names[13], Is.EqualTo("Inside It"));
            Assert.That(names[14], Is.EqualTo("Far Halls"));
            Assert.That(names[4], Is.EqualTo("Besaid"), "a keeper label wins its own area over a census name");
            Assert.That(names[12], Is.Null, "no name, no change");
            Assert.That(names[0], Is.Null, "area 0 is no area");
            Assert.That(names[9], Is.EqualTo("Mid"));
            Assert.That(ArenaRegion.JoinAreaNames(state.ArenaAreas, help, names), Is.False, "again: nothing changed");

            // a census name alone (a table with no labels) fills only its own areas
            var only = new ArenaRegion.ArenaAreaHelp { Areas = { new ArenaRegion.ArenaAreaHelp.AreaName { Area = 12, Name = "Gorge" } } };
            Assert.That(ArenaRegion.JoinAreaNames(null, only, names), Is.False, "no areas read, no join");
            Assert.That(ArenaRegion.JoinAreaNames(state.ArenaAreas, only, names), Is.True);
            Assert.That(names[12], Is.EqualTo("Gorge"));
            Assert.That(names[3], Is.EqualTo("Kilika"), "untouched elsewhere");

            // another language's table replaces both kinds (the names follow the player's language)
            var other = Api50Help();
            other.Labels[0].Name = "Kilika-K";
            other.Areas.Add(new ArenaRegion.ArenaAreaHelp.AreaName { Area = 11, Name = "Nordgipfel" });
            Assert.That(ArenaRegion.JoinAreaNames(state.ArenaAreas, other, names), Is.True);
            Assert.That(names[3], Is.EqualTo("Kilika-K"));
            Assert.That(names[11], Is.EqualTo("Nordgipfel"), "the census name follows the language like the labels do");
            Assert.That(names[13], Is.EqualTo("Inside It"), "not in the new table: kept");
        }

        // ---- 10. ffxu.state.arena.area_names from Lua, API 50 only ---------------------------------------------------------

        [Test]
        public void Api50LuaSeesTheKeeperAreaNamesFromApi50Only()
        {
            _state = Api41ArenaState();
            _state.ArenaAreaNames[3] = "Kilika";
            _state.ArenaAreaNames[6] = "Calm Lands";
            _state.ArenaAreaNamesVersion = 1;
            Write("old44", "ffxu.on('update', function() ffxu.log(tostring(ffxu.state.arena.area_names)) end)", Toml("old44", 44));
            Write("new50", @"
                ffxu.on('update', function()
                    local a = ffxu.state.arena
                    local ok = pcall(function() a.area_names[3] = 'x' end)
                    ffxu.log(tostring(a.area_names ~= nil) .. ' | ' .. tostring(a.area_names[12]) .. ' | '
                        .. tostring(a.area_names[13]) .. ' | ' .. a.area_names[3] .. ' | ' .. tostring(ok))
                end)
            ", Toml("new50", 50));
            var host = Load();
            Assert.That(host.Find("new50").Running, Is.True, host.Find("new50").Error);
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("old44"), Does.Contain("nil"), "a mod at API 44 has no area names");
            Assert.That(OwnLogs(_services, "new50"),
                Does.Contain("true | nil | nil | Kilika | false"), "keyed by area id, nil where the keeper has no screen, read-only");

            // a name that goes away (a language whose keeper screens do not name that area) clears its key: the
            // probe then reads nil at 3 (and its concatenation errors on the nil, which is itself the proof)
            _state.ArenaAreaNames[3] = "";
            _state.ArenaAreaNamesVersion++;
            host.Fire(ModEvent.Update);
            Assert.That(OwnLogs(_services, "new50"),
                Does.Contain("update: new50/main.lua:(5,28-6,107): attempt to concatenate a nil value"),
                "area 3 reads nil again after the clear, never the old label");
            host.UnloadAll();
        }
    }
}
