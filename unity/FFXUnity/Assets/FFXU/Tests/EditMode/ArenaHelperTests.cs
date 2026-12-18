// FFXU (lane B506, arena-helper): EditMode tests for the bundled arena-helper mod. The Arena window opens off
// by default and only when its setting is on, shows the thirteen Area Conquest areas (the room's region first
// and marked) with their counts by the completion rule (lane B537: a region is done only when every fiend is
// at the arena's max; fiends never met are "N unknown" and never done), lists a picked area's fiends with
// their captures, shows the Species Conquest fights (the arena list's area-101 rows, named by their fiends —
// the species categories themselves are pictures in the game with no text name anywhere in its data), the
// creations groups won/total under structural English titles, and its [x] turns the setting off. The Region
// counter shows the current region's name and completion-rule count under the minimap (sized to its text)
// and hides outside regions. Names are the game's own (synthetic stand-ins here): the keeper screens' and,
// for the three areas no keeper screen lists, the room census's; an area with neither keeps its structural
// label. Slice 3: capture-helper's Region window moved here — the one-time migration (the player's own
// choice wins, nothing moves without the old setting), and the window's [×] as a real click.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Api;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const string ArenaHelper = "arena-helper";

        /// <summary>
        /// The arena as the game counts it, with a known Kilika region: row 31 Ragora (species 1009) at 3 of
        /// 10 and row 40 Killer Bee (species 1010) at 10, so area 3 is 2/2 caught and 1/2 done (lane B537's
        /// completion rule); every other row belongs to areas 4..13 with no captures and species 1001..1005.
        /// Keeper names for areas 2, 3 and 5.
        /// </summary>
        private static ModState ArenaHelperState()
        {
            var s = new ModState { Map = 62 };
            s.ArenaKnown = true;
            s.ArenaMonstersKnown = true;
            for (int i = 0; i < s.ArenaMonsters.Length; i++)
            {
                s.ArenaMonsters[i] = 1000 + i;
                s.ArenaAreas[i] = 4 + i % 10;
                s.ArenaSpecies[i] = 1001 + i % 5;
                s.ArenaNames[i] = "";
            }
            s.ArenaMonsters[31] = 123; s.ArenaAreas[31] = 3; s.ArenaSpecies[31] = 1009;
            s.ArenaCaptures[31] = 3; s.ArenaNames[31] = "Ragora";
            s.ArenaMonsters[40] = 124; s.ArenaAreas[40] = 3; s.ArenaSpecies[40] = 1010;
            s.ArenaCaptures[40] = 10; s.ArenaNames[40] = "Killer Bee";
            // the created fights (areas 100..102): the Species Conquest fights carry names and a win
            // flag (a created fiend's capture byte is a 0/1 unlock). The stand-in names are this test's
            // own strings; the game's text stays out of the repository.
            int[] fights = { 112, 113, 114 };
            string[] fightNames = { "Ragora", "Killer Bee", "Ragora" };
            for (int i = 0; i < fights.Length; i++)
            {
                s.ArenaMonsters[fights[i]] = 123 + i;
                s.ArenaAreas[fights[i]] = 101;
                s.ArenaSpecies[fights[i]] = 1000;
                s.ArenaCaptures[fights[i]] = i == 1 ? 1 : 0; // the middle fight won
                s.ArenaNames[fights[i]] = fightNames[i];
            }
            s.ArenaMonsters[104] = 126; s.ArenaAreas[104] = 100; s.ArenaSpecies[104] = 1000; s.ArenaCaptures[104] = 0; s.ArenaNames[104] = "Killer Bee";
            s.ArenaMonsters[120] = 127; s.ArenaAreas[120] = 102; s.ArenaSpecies[120] = 1000; s.ArenaCaptures[120] = 0; s.ArenaNames[120] = "Ragora";
            s.ArenaAreaNames[2] = "Besaid";
            s.ArenaAreaNames[3] = "Kilika";
            s.ArenaAreaNames[5] = "Mid";
            s.ArenaVersion++;
            s.ArenaMonstersVersion++;
            s.ArenaNamesVersion++;
            s.ArenaAreaNamesVersion++;
            s.ArenaRegionKnown = true;
            s.ArenaRegionArea = 3;
            s.ArenaRegionRows.Clear();
            s.ArenaRegionNames.Clear();
            s.ArenaRegionRows.Add(31);
            s.ArenaRegionNames.Add("Ragora");
            s.ArenaRegionRows.Add(40);
            s.ArenaRegionNames.Add("Killer Bee");
            s.ArenaRegionVersion++;
            return s;
        }

        /// <summary>The bundled Arena helper as a user copy that runs, with its settings on or off.</summary>
        private ModHost LoadArenaHelper(bool window, bool counter = false)
        {
            string bundled = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods", ArenaHelper);
            if (!File.Exists(Path.Combine(bundled, "window.lua"))) Assert.Ignore("arena-helper mod missing");
            string dir = Path.Combine(_dir, ArenaHelper);
            Directory.CreateDirectory(dir);
            foreach (string file in Directory.GetFiles(bundled))
                if (file.EndsWith(".lua", StringComparison.Ordinal)) File.Copy(file, Path.Combine(dir, Path.GetFileName(file)), true);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                File.ReadAllText(Path.Combine(bundled, "mod.toml")).Replace("enabled = false", "enabled = true"));
            var settings = new System.Text.StringBuilder();
            if (window) settings.Append("window = true\n");
            if (counter) settings.Append("counter = true\n");
            if (settings.Length > 0) File.WriteAllText(Path.Combine(dir, ModHost.SettingsFile), settings.ToString());
            var host = new ModHost(_services, _state, id => true, () => 0);
            host.LoadAll(_dir);
            var mod = host.Find(ArenaHelper);
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        private static ModWindow ArenaWindow(ModHost.Mod m, string id)
        {
            foreach (var w in m.OpenWindows) if (w.Id == id) return w;
            return null;
        }

        // Off by default: no windows until a setting is on; on, the window is field-only, dragged, remembered,
        // closable and collapsible, and the mod has no update or frame handler (purely event-driven).
        [Test]
        public void ArenaHelperTheBundledWindowOpensOnlyWhenItsSettingIsOn()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(false);
            host.Fire(ModEvent.ArenaRegionChanged);
            host.Fire(ModEvent.CapturesChanged);
            host.Fire(ModEvent.Update);
            Assert.That(host.Find(ArenaHelper).OpenWindows, Is.Empty, "nothing is on until a setting is on");
            Assert.That(host.Handles(ModEvent.Update) || host.Handles(ModEvent.Frame), Is.False,
                "no per-frame work: the mod is event-driven");
            host.UnloadAll();

            host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win, Is.Not.Null, "the setting is on: the window is up");
            Assert.That(win.Title, Is.EqualTo("Monster Arena"));
            Assert.That(win.Draggable && win.Remember && win.Closable && win.Collapsible, Is.True, "like the other mod windows");
            Assert.That(win.Show, Is.EqualTo(ModShow.Field), "in the field only");
            host.UnloadAll();
        }

        // The Regions tab: thirteen area cards, the room's region first and marked, game names where the state
        // has them and structural names where it does not, the completion rule's counts (a region is done only
        // when every fiend is at the arena's max; fiends never met are counted apart), the zero flag on an area
        // whose every fiend is unknown, and neither flag on an area the list has no fiends for.
        [Test]
        public void ArenaHelperTheRegionsTabShowsTheThirteenAreasByTheCompletionRule()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win.Items.Count, Is.EqualTo(5), "tabs, cards, a heading and the room region's two fiends (lane B535: the room's region opens picked and unfolded)");
            var tabs = win.Items[0];
            Assert.That(tabs.Kind, Is.EqualTo(ModItemKind.Tabs));
            Assert.That(tabs.Tabs.Count, Is.EqualTo(3));
            Assert.That(tabs.Tabs[0].Id, Is.EqualTo("regions"));
            Assert.That(tabs.Tabs[0].Active, Is.True, "the Regions tab is open first");
            var cards = win.Items[1];
            Assert.That(cards.Kind, Is.EqualTo(ModItemKind.Cards));
            Assert.That(cards.Cards.Count, Is.EqualTo(13), "the thirteen Area Conquest areas");
            Assert.That(cards.Selected, Is.EqualTo(1), "the room's region is picked (lane B535)");

            // the room's region (Kilika, area 3) is first and marked: one fiend at 10 and one at 3 — 1/2,
            // not done (the owner's report: greyed 9/9 that was not done)
            Assert.That(cards.Cards[0].Title, Is.EqualTo("Kilika"), "the room's region sorts first");
            Assert.That(cards.Cards[0].Badge, Is.EqualTo("1/2"), "only the fiend at the arena's max is done");
            Assert.That(cards.Cards[0].Sub, Is.Empty, "no unknown fiends: nothing to say");
            Assert.That(cards.Cards[0].Highlight, Is.True, "the room's region is marked");
            Assert.That(cards.Cards[0].Muted, Is.False, "a fiend short of the max keeps the region undone");
            Assert.That(cards.Cards[0].Mark, Is.Empty, "something is done: no zero flag");
            // area 2 follows (the swap pushed it one place back), keeper name, but no fiends here: no flag
            Assert.That(cards.Cards[1].Title, Is.EqualTo("Besaid"));
            Assert.That(cards.Cards[1].Badge, Is.EqualTo("0/0"), "no list rows land in area 2 in this state");
            Assert.That(cards.Cards[1].Mark, Is.Empty);
            // an area with fiends and none at the max: 0 done, every fiend never met and counted apart, the
            // zero flag
            Assert.That(cards.Cards[3].Title, Is.EqualTo("Mid"), "display order 3,2,4,5..: card 4 is area 5");
            Assert.That(cards.Cards[4].Badge, Is.EqualTo("0/13"), "area 6 holds every tenth filler row (one moved to the creations)");
            // eleven capturable rows are never met; the two creation rows the filler files here are un-won
            // fights (a 0/1 flag), never unknown, so this area is not the all-unknown one the zero flag
            // stands for (the number-only tests below pin that flag)
            Assert.That(cards.Cards[4].Sub, Is.EqualTo("11 unknown"), "fiends never met are counted apart, never done");
            Assert.That(cards.Cards[4].Mark, Is.Empty, "not every fiend is unknown: no zero flag here");
            Assert.That(cards.Cards[4].Muted, Is.False, "unknown fiends do not make a region done");
            // areas with no name in the state keep structural names
            Assert.That(cards.Cards[9].Title, Is.EqualTo("Area 11"), "display order 3,2,4..14: card 10 is area 11");
            // an area the list has no fiends for: 0/0, no flag, not dimmed
            Assert.That(cards.Cards[12].Title, Is.EqualTo("Area 14"));
            Assert.That(cards.Cards[12].Badge, Is.EqualTo("0/0"));
            Assert.That(cards.Cards[12].Mark, Is.Empty, "no fiends, so nothing to flag");
            Assert.That(cards.Cards[12].Muted, Is.False);
            Assert.That(cards.Cards[12].Sub, Is.Empty, "no fiends, so nothing unknown");
            host.UnloadAll();
        }

        // Lane B537, on numbers only (the owner's reports: Macalania "should show 8/10", Calm Lands "4/9", Stolen
        // Fayth Cavern "6/9 — the 9/9 and grayed text implies that region is DONE, but it is not done"): a region
        // is done only when every fiend is at the arena's max; fiends short of it are known but not done; fiends
        // never met are "N unknown", never done; the zero flag means every fiend is still unknown.
        [Test]
        public void ArenaHelperARegionIsDoneOnlyWhenEveryFiendIsAtTheMax()
        {
            _state = new ModState { Map = 62 };
            _state.ArenaKnown = true;
            _state.ArenaMonstersKnown = true;
            // area 4: eight at 10, one at 9, one at 8. area 5: six at 10, three short. area 6: four at 10,
            // three short, two never met. area 7: all at 10. area 8: none ever met.
            int[][] areas = { new int[10], new int[9], new int[9], new int[7], new int[5] };
            int[] doneOf = { 8, 6, 4, 7, 0 }, unknownFrom = { -1, -1, 7, -1, 0 };
            int row = 0;
            for (int a = 0; a < areas.Length; a++)
                for (int k = 0; k < areas[a].Length; k++, row++)
                {
                    _state.ArenaAreas[row] = 4 + a;
                    _state.ArenaCaptures[row] = k < doneOf[a] ? 10 : unknownFrom[a] >= 0 && k >= unknownFrom[a] ? 0 : k % 9 + 1;
                    _state.ArenaSpecies[row] = 1001 + a;
                    _state.ArenaMonsters[row] = 500 + row;
                    _state.ArenaNames[row] = "F" + row;
                }
            _state.ArenaVersion++;
            _state.ArenaMonstersVersion++;
            _state.ArenaNamesVersion++;
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win.Count, Is.EqualTo(2), "no room region: nothing is picked or unfolded");
            var cards = win.Items[1];
            Assert.That(cards.Cards.Count, Is.EqualTo(13));
            // plain display order 2,3,4.. (no room region is known): area A is card A - 2
            var c4 = cards.Cards[2];
            Assert.That(c4.Badge, Is.EqualTo("8/10"), "eight at the max; the fiends at 9 and 8 are known but not done");
            Assert.That(c4.Sub, Is.Empty, "everything met: no unknown line");
            Assert.That(c4.Muted, Is.False, "not done: not dimmed");
            Assert.That(c4.Mark, Is.Empty);
            var c5 = cards.Cards[3];
            Assert.That(c5.Badge, Is.EqualTo("6/9"));
            Assert.That(c5.Sub, Is.Empty);
            Assert.That(c5.Muted, Is.False, "6/9 greyed was the owner's report: it is not done");
            var c6 = cards.Cards[4];
            Assert.That(c6.Badge, Is.EqualTo("4/9"), "the unknown fiends do not change the done count");
            Assert.That(c6.Sub, Is.EqualTo("2 unknown"), "the owner's wording: the unknown count beside the done count");
            Assert.That(c6.Muted, Is.False);
            Assert.That(c6.Mark, Is.Empty, "something is caught: no zero flag");
            var c7 = cards.Cards[5];
            Assert.That(c7.Badge, Is.EqualTo("7/7"));
            Assert.That(c7.Sub, Is.Empty);
            Assert.That(c7.Muted, Is.True, "every fiend at the max: done, dimmed");
            var c8 = cards.Cards[6];
            Assert.That(c8.Badge, Is.EqualTo("0/5"));
            Assert.That(c8.Sub, Is.EqualTo("5 unknown"));
            Assert.That(c8.Mark, Is.EqualTo("0"), "every fiend still unknown: the zero flag");
            Assert.That(c8.Muted, Is.False);

            // one unknown fiend of area 6 (its rows are 19..27) is met once: the unknown count drops, the done
            // count stays
            _state.ArenaCaptures[27] = 1;
            _state.ArenaVersion++;
            host.Fire(ModEvent.CapturesChanged);
            cards = ArenaWindow(mod, "arena").Items[1];
            Assert.That(cards.Cards[4].Badge, Is.EqualTo("4/9"));
            Assert.That(cards.Cards[4].Sub, Is.EqualTo("1 unknown"), "the unknown count follows the captures");
            Assert.That(cards.Cards[4].Muted, Is.False);
            host.UnloadAll();
        }

        // Lane B537: the three areas no keeper screen lists are named through the room census (ffxu.state.arena.area_names
        // carries them like the keeper names); an area with no name at all keeps its structural label.
        [Test]
        public void ArenaHelperRegionsUseTheNamesOfTheAreasNoKeeperScreenLists()
        {
            _state = ArenaHelperState();
            // synthetic stand-ins for the census names of the game's areas 11, 13 and 14 (the game's text stays
            // out of the repository)
            _state.ArenaAreaNames[11] = "High Peak";
            _state.ArenaAreaNames[13] = "Inside It";
            _state.ArenaAreaNames[14] = "Far Halls";
            _state.ArenaAreaNamesVersion++;
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            var cards = ArenaWindow(mod, "arena").Items[1];
            Assert.That(cards.Cards[9].Title, Is.EqualTo("High Peak"), "area 11's card is the census name, not 'Area 11'");
            Assert.That(cards.Cards[11].Title, Is.EqualTo("Inside It"), "area 13");
            Assert.That(cards.Cards[12].Title, Is.EqualTo("Far Halls"), "area 14");
            Assert.That(cards.Cards[8].Title, Is.EqualTo("Area 10"), "no name for area 10: the structural label stays");
            foreach (var card in cards.Cards)
                Assert.That(card.Title, Is.Not.EqualTo("Area 11").And.Not.EqualTo("Area 13").And.Not.EqualTo("Area 14"));

            // the counter chip names the room's region the same way
            host.SetModSettingValue(ArenaHelper, "counter", true);
            _state.ArenaRegionArea = 14;
            _state.ArenaRegionRows.Clear();
            _state.ArenaRegionNames.Clear();
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(ArenaWindow(mod, "arena-counter")?.Title, Is.EqualTo("Far Halls"));
            _state.ArenaRegionArea = 12;
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(ArenaWindow(mod, "arena-counter")?.Title, Is.EqualTo("Area 12"), "no name: the chip's structural label");
            host.UnloadAll();
        }

        // Picking an area lists its fiends with captures/arena-max, the full one dimmed; picking it again
        // folds the list away.
        [Test]
        public void ArenaHelperPickingAnAreaListsItsFiendsWithTheirCaptures()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");

            // lane B535: the room's region opens picked and unfolded, so the first click on it folds;
            // click again to reopen, keeping the original pick/fold expectations below
            host.ClickCard(win, 1, 1);
            Assert.That(win.Count, Is.EqualTo(2), "the opens-unfolded list folds on the first click (lane B535)");
            host.ClickCard(win, 1, 1); // the first card is the room's region (Kilika)
            Assert.That(win.Items.Count, Is.EqualTo(5), "tabs, cards, a heading and two fiends");
            Assert.That(win.Items[1].Selected, Is.EqualTo(1), "the picked card stays marked");
            Assert.That(win.Items[2].Kind, Is.EqualTo(ModItemKind.Text));
            Assert.That(win.Items[2].Text, Does.Contain("Kilika"), "the heading names the area");
            Assert.That(win.Items[3].Kind, Is.EqualTo(ModItemKind.Row));
            Assert.That(win.Items[3].Text, Is.EqualTo("Ragora"));
            Assert.That(win.Items[3].Value, Is.EqualTo("3/10"));
            Assert.That(win.Items[3].Color, Is.EqualTo(0), "not full: no dimming");
            Assert.That(win.Items[4].Text, Is.EqualTo("Killer Bee"));
            Assert.That(win.Items[4].Value, Is.EqualTo("10/10"));
            Assert.That(win.Items[4].Color, Is.Not.EqualTo(0), "full: dimmed");

            host.ClickCard(win, 1, 1); // picking it again folds the list away
            Assert.That(win.Count, Is.EqualTo(2), "back to tabs and cards (Count is the live length; Items keeps a stale tail)");
            Assert.That(win.Items[1].Selected, Is.EqualTo(1), "the pick stays marked");
            host.UnloadAll();
        }

        // Lane B535: the Regions tab opens with the room's region picked and unfolded — its fiends listed with no
        // click (lane B535: the room's fiend list was the old capture-helper Region window's job) — and
        // the pick follows the room while the player has not picked a card. A pick ends the following
        // for the visit; closing and reopening the window (its setting off and on) starts following anew.
        [Test]
        public void ArenaHelperTheRegionsTabOpensOnTheRoomsRegionAndFollowsItUntilAPick()
        {
            _state = ArenaHelperState(); // the room's region is area 3 (Kilika): rows 31 and 40
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win, Is.Not.Null);
            Assert.That(win.Items.Count, Is.EqualTo(5), "tabs, cards, a heading and the room region's two fiends, no click");
            Assert.That(win.Items[1].Selected, Is.EqualTo(1), "the room's region (first card) is picked");
            Assert.That(win.Items[2].Text, Does.Contain("Kilika"), "the heading names the room's region");
            Assert.That(win.Items[3].Text, Is.EqualTo("Ragora"));
            Assert.That(win.Items[3].Value, Is.EqualTo("3/10"), "the room's fiends, with their captures");
            Assert.That(win.Items[4].Text, Is.EqualTo("Killer Bee"));

            // the room changes (its region is now area 5): the unfolded pick follows it with no click
            _state.ArenaRegionRows.Clear();
            _state.ArenaRegionNames.Clear();
            for (int r = 0; r < _state.ArenaMonsters.Length; r++)
            if (_state.ArenaAreas[r] == 5) { _state.ArenaRegionRows.Add(r); _state.ArenaRegionNames.Add("F" + r); }
            _state.ArenaRegionArea = 5;
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(win.Items[1].Selected, Is.EqualTo(1), "area 5 sorted first and picked");
            Assert.That(win.Items[2].Text, Does.Contain("Mid"), "the heading followed the room to area 5");
            Assert.That(win.Items.Count, Is.GreaterThan(3), "area 5's fiends are listed");

            // the player picks another card (cards sort [5,2,3,4,...] here, so card 4 is Besaid):
            // the pick is theirs, and the room's region only sorting first does not count as the room's...
            host.ClickCard(win, 1, 4);
            Assert.That(win.Items[2].Text, Does.Contain("Besaid"), "the player's own pick unfolded");
            // ...and the room changing back (to Kilika, area 3) no longer moves it
            _state.ArenaRegionArea = 3;
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(win.Items[2].Text, Does.Contain("Besaid"), "still the player's pick, by ownership not by following");
            Assert.That(win.Items[1].Selected, Is.EqualTo(2), "Besaid keeps its place behind the room's region, which only sorts first (B506 region_cards)");

            // closing and reopening the window starts following anew: the room moves to area 5 and the
            // reopened window's pick follows it there (a stale Besaid pick would prove the reset missing)
            host.CloseByPlayer(win);
            Assert.That(ArenaWindow(mod, "arena"), Is.Null, "the [x] turned the setting off");
            host.SetModSettingValue(ArenaHelper, "window", true);
            win = ArenaWindow(mod, "arena");
            Assert.That(win, Is.Not.Null, "reopened with its setting on");
            _state.ArenaRegionArea = 5;
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(win.Items[1].Selected, Is.EqualTo(1), "the room's region picked again on reopen");
            Assert.That(win.Items[2].Text, Does.Contain("Mid"), "and it followed the room to area 5: reopening reset the follow");
            host.UnloadAll();
        }

        // The unfolded room's fiends must be on screen in the window as drawn, not below its fold: the cards list
        // takes the room the fiends leave (lane B537: it stood at a 90 px cap at every size for this) and keeps
        // three whole cards.
        [Test]
        public void ArenaHelperTheOpenedFiendsFitTheDrawnWindow()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win, Is.Not.Null);
            Assert.That(win.Items.Count, Is.GreaterThan(3), "the room's region opens unfolded");
            Assert.That(win.Items[1].MaxHeight, Is.Zero, "the cards list has no cap of its own (lane B537)");
            // ...and drawn: at the default size the heading and the fiend rows sit inside the window,
            // not below its fold (review B535: the item list said unfolded, the screen showed none). The room the
            // list is given is read from the layout of the frame before, so a tick and a layout pass, three times.
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                for (int pass = 0; pass < 3; pass++)
                {
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0 + 0.05 * pass, paused: false);
                    panel.Layout();
                }
                int heading = -1, rowTotal = 0;
                for (int i = 0; i < win.Count; i++)
                {
                    if (win.Items[i].Kind == ModItemKind.Text && heading < 0) heading = i;
                    else if (win.Items[i].Kind == ModItemKind.Row) rowTotal++;
                }
                Assert.That(heading, Is.GreaterThanOrEqualTo(0), "the unfolded region carries its heading");
                Assert.That(views.VisibleRowsForTest(win, heading), Is.GreaterThanOrEqualTo(1),
                    "the fiend heading is inside the drawn window, not below its fold");
                int shownRows = 0;
                for (int i = heading + 1; i < win.Count; i++)
                    if (win.Items[i].Kind == ModItemKind.Row && views.VisibleRowsForTest(win, i) > 0) shownRows++;
                Assert.That(shownRows, Is.EqualTo(rowTotal),
                    $"every opened fiend row is inside the drawn window ({shownRows}/{rowTotal})");
                Assert.That(views.VisibleCardRowsForTest(win, 1), Is.GreaterThanOrEqualTo(3),
                    "three whole cards stay above the fiends");
            }
            host.UnloadAll();
        }

        // Following the room: a room change whose region is not read yet must not keep showing the previous
        // room's region as picked, and a Species-tab card pick must not end the Regions following.
        [Test]
        public void ArenaHelperFollowDropsAStalePickWhileTheRegionReadsAndSurvivesSpeciesPicks()
        {
            _state = ArenaHelperState(); // the room's region is area 3 (Kilika)
            var host = LoadArenaHelper(true);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(host.Find(ArenaHelper), "arena");
            Assert.That(win.Items[2].Text, Does.Contain("Kilika"), "the room's region opens unfolded");

            // the room changes but its read has not landed: no region may stay claimed as "here" (review:
            // the follow block used to leave the stale pick in place for exactly this window)
            _state.ArenaRegionKnown = false;
            _state.ArenaRegionArea = 0;
            _state.ArenaRegionRows.Clear();
            _state.ArenaRegionNames.Clear();
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(win.Items[1].Selected, Is.EqualTo(0), "no picked region while the new room's region is unknown");
            Assert.That(win.Count, Is.EqualTo(2), "nothing unfolded while the new room's region is unknown");
            // the next draw must not resurrect it either: an identical event keeps the key, so force a redraw by
            // a capture change — the stale pick must stay gone with no pick of the player's own
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(win.Count, Is.EqualTo(2), "and after the next draw: still nothing claimed as here");

            // the read lands (area 5): following picks it up unfolded, with no click
            _state.ArenaRegionKnown = true;
            _state.ArenaRegionArea = 5;
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(win.Items[1].Selected, Is.EqualTo(1), "the room's region picked once read");
            Assert.That(win.Items[2].Text, Does.Contain("Mid"));

            // a Species-tab card pick is not a Regions pick: following continues there too
            host.ClickTab(win, 0, "species");
            host.ClickCard(win, 1, 1);
            Assert.That(win.Items[1].Selected, Is.EqualTo(1), "the Species fight card is marked");
            host.ClickTab(win, 0, "regions");
            Assert.That(win.Items[1].Selected, Is.EqualTo(1), "back on Regions, the room's region is picked again");
            Assert.That(win.Items[2].Text, Does.Contain("Mid"), "and unfolded: the Species pick did not end following");
            host.UnloadAll();
        }

        // A fiend whose name has not been read yet falls back to its list row number.
        [Test]
        public void ArenaHelperAnUnreadNameFallsBackToItsRowNumber()
        {
            _state = ArenaHelperState();
            _state.ArenaNames[31] = "";
            _state.ArenaNamesVersion++;
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            host.ClickCard(win, 1, 1); // fold the opens-unfolded list (lane B535)
            host.ClickCard(win, 1, 1); // reopen
            Assert.That(win.Items[3].Text, Is.EqualTo("row 32"), "the list row is 31, 1-based in Lua");
            host.UnloadAll();
        }

        // The Species tab: the Species Conquest fights themselves (the arena list's area-101 rows), each
        // titled by its fiend's monster name with its win flag as the badge — the species categories the
        // game's own menu shows as pictures have no text name anywhere in its data, so the fights, the
        // conquests the game itself names, are the rows shown. Fight cards are leaves: a pick marks,
        // nothing unfolds.
        [Test]
        public void ArenaHelperTheSpeciesTabShowsTheConquestFightsWithTheGamesNames()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");

            host.ClickTab(win, 0, "species");
            var cards = win.Items[1];
            Assert.That(win.Items[0].Tabs[1].Active, Is.True, "the Species tab is now active");
            Assert.That(cards.Cards.Count, Is.EqualTo(3), "the state's three area-101 fight rows");
            Assert.That(cards.Cards[0].Title, Is.EqualTo("Ragora"), "the fight's own fiend name, never 'Species N'");
            Assert.That(cards.Cards[0].Badge, Is.EqualTo("0/1"), "not won yet");
            Assert.That(cards.Cards[0].Mark, Is.EqualTo("0"), "the zero flag, gold like the regions");
            Assert.That(cards.Cards[0].Muted, Is.False);
            Assert.That(cards.Cards[1].Title, Is.EqualTo("Killer Bee"));
            Assert.That(cards.Cards[1].Badge, Is.EqualTo("1/1"), "won: the capture byte's unlock flag");
            Assert.That(cards.Cards[1].Muted, Is.True);
            Assert.That(cards.Cards[1].Mark, Is.Empty);
            Assert.That(cards.Cards[2].Title, Is.EqualTo("Ragora"));
            Assert.That(cards.Cards[2].Badge, Is.EqualTo("0/1"));

            host.ClickCard(win, 1, 1); // fight cards are leaves: the pick marks but opens nothing
            Assert.That(win.Count, Is.EqualTo(2), "no fiend list under a fight card");
            Assert.That(win.Items[1].Selected, Is.EqualTo(1), "the pick stays marked");
            host.UnloadAll();
        }

        // The Creations tab: the arena's own three groups under structural English titles mirroring the
        // game's picture labels (the keeper screens do not name these; the game renders them as pictures),
        // counted like Regions; picking one lists its fights with their win flags.
        [Test]
        public void ArenaHelperTheCreationsTabShowsTheArenasOwnGroups()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            host.ClickTab(win, 0, "creations");
            var cards = win.Items[1];
            Assert.That(win.Items[0].Tabs[2].Active, Is.True);
            Assert.That(cards.Cards.Count, Is.EqualTo(3));
            Assert.That(cards.Cards[0].Title, Is.EqualTo("Original Fiends"), "structural: the game's own label is a picture");
            Assert.That(cards.Cards[0].Badge, Is.EqualTo("0/1"), "the one area-100 fight, not won");
            Assert.That(cards.Cards[0].Highlight, Is.False, "the room's region never marks these");
            Assert.That(cards.Cards[1].Title, Is.EqualTo("Species Conquest"));
            Assert.That(cards.Cards[1].Badge, Is.EqualTo("1/3"), "the won fight among the three");
            Assert.That(cards.Cards[2].Title, Is.EqualTo("Area Conquest"));
            Assert.That(cards.Cards[2].Badge, Is.EqualTo("0/1"));

            host.ClickCard(win, 1, 2); // the Species Conquest group lists its fights
            Assert.That(win.Items.Count, Is.EqualTo(6), "tabs, cards, a heading and three fights");
            Assert.That(win.Items[2].Text, Does.StartWith("Species Conquest"), "the heading names the group");
            Assert.That(win.Items[3].Text, Is.EqualTo("Ragora"));
            Assert.That(win.Items[3].Value, Is.EqualTo("—"), "not won yet");
            Assert.That(win.Items[3].Color, Is.EqualTo(0));
            Assert.That(win.Items[4].Text, Is.EqualTo("Killer Bee"));
            Assert.That(win.Items[4].Value, Is.EqualTo("won"), "a won fight says so and dims");
            Assert.That(win.Items[4].Color, Is.Not.EqualTo(0));
            Assert.That(win.Items[5].Text, Is.EqualTo("Ragora"));
            Assert.That(win.Items[5].Value, Is.EqualTo("—"));
            host.UnloadAll();
        }

        // The census (the review's fix 1): across all three tabs no card title is a bare id or a
        // "<Group> N" placeholder, and with names read no fiend row falls back to its row number.
        [Test]
        public void ArenaHelperNoTabShowsABareIdOrAPlaceholder()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");

            foreach (string tab in new[] { "regions", "species", "creations" })
            {
                host.ClickTab(win, 0, tab);
                var cards = win.Items[1];
                Assert.That(cards.Cards.Count, Is.GreaterThan(0), tab + " shows cards");
                foreach (var card in cards.Cards)
                {
                    Assert.That(Regex.IsMatch(card.Title, "^\\d+$"), Is.False,
                        tab + " card title is a bare id: " + card.Title);
                    Assert.That(Regex.IsMatch(card.Title, "^Species \\d+$"), Is.False,
                        tab + " card title is a 'Species N' placeholder: " + card.Title);
                    Assert.That(Regex.IsMatch(card.Title, "^Creations \\d+$"), Is.False,
                        tab + " card title is a 'Creations N' placeholder: " + card.Title);
                    Assert.That(card.Title.Trim().Length, Is.GreaterThan(0), tab + " card title is empty");
                }
            }

            // the opened lists: every fiend row carries its name, not its row-number fallback
            host.ClickTab(win, 0, "regions");
            host.ClickCard(win, 1, 1); // fold the opens-unfolded list (lane B535)
            host.ClickCard(win, 1, 1); // the room's region (Kilika) is first; reopen
            for (int i = 3; i < win.Count; i++)
            {
                Assert.That(win.Items[i].Text, Does.Not.Match("^row \\d+$"),
                    "region fiend row fell back to its row number: " + win.Items[i].Text);
                Assert.That(win.Items[i].Text.Trim().Length, Is.GreaterThan(0));
            }
            host.ClickTab(win, 0, "creations");
            host.ClickCard(win, 1, 2); // the Species Conquest group
            for (int i = 3; i < win.Count; i++)
            {
                Assert.That(win.Items[i].Text, Does.Not.Match("^row \\d+$"),
                    "creation fight row fell back to its row number: " + win.Items[i].Text);
                Assert.That(win.Items[i].Text.Trim().Length, Is.GreaterThan(0));
            }
            host.UnloadAll();
        }

        // The census (the review's fix 2): the counter chip sizes to its title text for every region —
        // synthetic stand-in names here, the game's text stays out of the repository — and never wider
        // than the screen it sits on.
        [Test]
        public void ArenaHelperTheCounterChipSizesToEveryRegionName()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(false, counter: true);
            var mod = host.Find(ArenaHelper);
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                string[] names = { "A", "Short", "Midway Highroad", "The Longest Region Name In This Test" };
                for (int i = 0; i < names.Length; i++)
                {
                    int area = 2 + i;
                    _state.ArenaRegionArea = area;
                    _state.ArenaAreaNames[area] = names[i];
                    _state.ArenaRegionVersion++;
                    _state.ArenaAreaNamesVersion++;
                    host.Fire(ModEvent.ArenaRegionChanged);
                    var snap = new Snapshot();
                    views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0 + i, paused: false);
                    panel.Layout(); // the editor panel only lays out on demand; without it layout reads are zeros
                    ModWindow chip = ArenaWindow(mod, "arena-counter");
                    Assert.That(chip, Is.Not.Null, "in a region the chip is up");
                    Assert.That(chip.Title, Is.EqualTo(names[i]));
                    var root = views.RootOfForTest(chip);
                    var title = root?.Q<Label>(className: "ui-title");
                    Assert.That(title, Is.Not.Null, "the chip has its title label");
                    Assert.That(root.layout.width + 0.5f,
                        Is.GreaterThanOrEqualTo(title.layout.width),
                        $"the chip sizes to '{names[i]}', not a fixed width");
                    // lane B537: the count under the name ("done/total · N unknown") is inside the chip too
                    foreach (var label in root.Query<Label>().ToList())
                        Assert.That(root.layout.width + 0.5f, Is.GreaterThanOrEqualTo(label.layout.width),
                            $"the chip sizes to its widest text ('{names[i]}': '{label.text}')");
                    Assert.That(root.layout.width, Is.LessThanOrEqualTo(panel.Root.layout.width + 0.5f),
                        "the chip never gets wider than the screen");
                }
            }
            host.UnloadAll();
        }

        // The minimum window fits three card rows (the review's fix 3): a below-minimum grip drag clamps
        // to the grown minimum, and three full cards remain inside it.
        [Test]
        public void ArenaHelperTheMinimumStillFitsThreeCardRows()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout(); // real sizes before the grip: the resize steps from the laid-out window
                Assert.That(win.MinHeight, Is.GreaterThanOrEqualTo(190), "the minimum grew past the old 140");
                Assert.That(views.ResizeWindowForTest(win, 220, 120), Is.True, "the grip path resizes");
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                panel.Layout(); // without a panel pass every worldBound is zero and no card counts
                Assert.That(win.CurrentHeight, Is.EqualTo(win.MinHeight).Within(0.5f),
                    "the below-minimum request clamps to the minimum");
                Assert.That(views.VisibleCardRowsForTest(win, 1), Is.GreaterThanOrEqualTo(3),
                    "three full card rows fit at the minimum");
            }
            host.UnloadAll();
        }

        // Lane B537: a card's "N unknown" line makes its row taller, and the window's minimum grows with them (three
        // still fit at the smallest). The cards list itself has no cap in any state (the lead's review: a cap of
        // three rows left the panel empty under it at every size): the runtime gives it the room the window leaves.
        [Test]
        public void ArenaHelperTheMinimumGrowsWithTheUnknownLine()
        {
            _state = ArenaHelperState();
            _state.ArenaRegionArea = 0; // a room outside the regions: no card is picked, nothing is unfolded
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win.Items.Count, Is.EqualTo(2), "the tabs and the cards, nothing unfolded");
            var cards = win.Items[1];
            Assert.That(cards.Cards[4].Sub, Is.EqualTo("11 unknown"));
            Assert.That(cards.MaxHeight, Is.Zero, "the cards list has no cap");
            float tall = 0f, plain = 0f;
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout(); // real sizes: without a panel pass every row measures zero
                foreach (var card in panel.Root.Query(name: "mod-card").ToList())
                {
                    var sub = card.Q<Label>(name: "mod-card-sub");
                    float row = card.resolvedStyle.height + card.resolvedStyle.marginBottom;
                    if (sub == null || sub.resolvedStyle.display == DisplayStyle.None) plain = Math.Max(plain, row);
                    else tall = Math.Max(tall, row);
                }
            }
            TestContext.Out.WriteLine($"ArenaHelper cards: a row with its gap {plain:0.0}, with the unknown line {tall:0.0}");
            Assert.That(tall, Is.GreaterThan(0f), "a card carries the unknown line and is measured");
            Assert.That(win.MinHeight, Is.EqualTo(320), "the minimum grows with them: three fit at the smallest");

            // a picked region's fiends unfold under the list (card 2 is Kilika, two fiends): no cap there either
            host.ClickCard(win, 1, 2);
            win = ArenaWindow(mod, "arena");
            Assert.That(win.Items.Count, Is.EqualTo(5), "the picked region's heading and two fiends are under the list");
            Assert.That(win.Items[1].MaxHeight, Is.Zero, "no cap with the fiends under the list");

            // every fiend met: no card carries the line; the list folded away: the plain minimum
            for (int i = 0; i < _state.ArenaCaptures.Length; i++)
                if (_state.ArenaCaptures[i] < 1) _state.ArenaCaptures[i] = 1;
            _state.ArenaVersion++;
            host.Fire(ModEvent.CapturesChanged);
            host.ClickCard(win, 1, 2); // picking the same card again folds the list away
            win = ArenaWindow(mod, "arena");
            Assert.That(win.Count, Is.EqualTo(2), "folded: the tabs and the cards (Count is the live length)");
            cards = win.Items[1];
            foreach (var card in cards.Cards) Assert.That(card.Sub, Is.Empty, card.Title);
            Assert.That(cards.MaxHeight, Is.Zero, "no cap for plain cards either");
            Assert.That(ArenaWindow(mod, "arena").MinHeight, Is.EqualTo(260), "and the plain minimum");
            host.UnloadAll();
        }

        // Lane B537 (the lead's review of the stills): the cards list takes the room the window leaves under the tabs,
        // at every size the player drags it to — its box ends at the panel's content bottom and it scrolls inside that.
        // It was capped at three rows whatever the window's size, with the panel empty under it, and the count of cards
        // "inside the window" passed because it did not look at the list's own box. Regions, Species and Creations share
        // the layout; a list scrolled to its end shows its last card.
        [Test]
        public void ArenaHelperTheCardsListFillsThePanelBelowTheTabs()
        {
            _state = ArenaHelperState();
            _state.ArenaRegionArea = 0; // a room outside the regions: no card is picked, nothing is unfolded
            // Species: as long a list as the Regions one (the game has fourteen fights), so that it scrolls too
            int extra = 0;
            for (int row = 130; row < _state.ArenaMonsters.Length && extra < 12; row++, extra++)
            {
                _state.ArenaMonsters[row] = 200 + extra; _state.ArenaAreas[row] = 101; _state.ArenaSpecies[row] = 1000;
                _state.ArenaCaptures[row] = 0; _state.ArenaNames[row] = "Fight " + (extra + 4);
            }
            Assert.That(extra, Is.GreaterThanOrEqualTo(8), "the stand-in has its long Species list");
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win, Is.Not.Null);
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                // the room a list is given is read from the layout of the frame before (ModWindows.FitRoomItems), so a
                // change shows after a tick and a layout pass
                void Draw(int passes = 3)
                {
                    for (int i = 0; i < passes; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                        panel.Layout();
                    }
                }
                Draw();
                foreach (var (w, h) in new[] { (260f, 420f), (380f, 820f) })
                {
                    panel.Root.style.height = h + 180f; // the layer's room: the grip's path clamps a size to it
                    Draw(1);
                    Assert.That(views.ResizeWindowForTest(win, w, h), Is.True, $"the grip path resizes to {w}x{h}");
                    Draw();
                    Assert.That((win.CurrentWidth, win.CurrentHeight), Is.EqualTo((w, h)).Within(0.5f), $"the window is {w}x{h}");
                    foreach (string tab in new[] { "regions", "species", "creations" })
                    {
                        host.ClickTab(win, 0, tab);
                        Draw();
                        int index = -1, count = 0;
                        for (int i = 0; i < win.Count; i++)
                            if (win.Items[i].Kind == ModItemKind.Cards) { index = i; count = win.Items[i].Cards.Count; break; }
                        Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{tab}: the tab has its cards list");
                        float gap = views.CardsFillGapForTest(win, index);
                        int shown = views.VisibleCardRowsForTest(win, index);
                        TestContext.Out.WriteLine($"ArenaHelper {tab} at {w}x{h}: {count} cards, {shown} whole inside the list, "
                            + $"the list ending {gap:0.0} px short of the panel's content bottom");
                        Assert.That(gap, Is.InRange(-0.5f, 8f), $"{tab} at {w}x{h}: the list's box ends at the panel's content bottom (8 px short at most)");
                        Assert.That(shown, Is.GreaterThanOrEqualTo(Math.Min(3, count)), $"{tab} at {w}x{h}: whole cards show");
                        if (tab != "creations" && h > 600f)
                            Assert.That(shown, Is.GreaterThanOrEqualTo(8), $"{tab} at {w}x{h}: eight cards show without scrolling");
                    }
                }

                // Regions at 380x820 has nothing to scroll (every card shows); at the default size the list scrolls, and
                // scrolled to its end it stops there: the last area's card (area 14) is whole inside the list
                host.ClickTab(win, 0, "regions");
                Draw();
                ModItem cards = win.Items[1];
                Assert.That(cards.Kind, Is.EqualTo(ModItemKind.Cards));
                string last = cards.Cards[cards.Cards.Count - 1].Title;
                Assert.That(views.CardsScrollRemainForTest(win, 1), Is.LessThanOrEqualTo(1f), "at 380x820 the list has nothing to scroll");
                Assert.That(views.ResizeWindowForTest(win, 260f, 420f), Is.True, "the grip path resizes back to the default size");
                Draw();
                Assert.That(views.CardsScrollRemainForTest(win, 1), Is.GreaterThan(100f), "at the default size the list has cards below its box");
                Assert.That(views.ScrollCardsForTest(win, 1, 1e6f), Is.True, "the list scrolls");
                Draw(2);
                Assert.That(views.CardsScrollRemainForTest(win, 1), Is.LessThanOrEqualTo(1f), "the list is at its end");
                Assert.That(views.VisibleCardTitlesForTest(win, 1), Does.Contain(last), "the last card shows whole at the end");
                Assert.That(views.CardsFillGapForTest(win, 1), Is.InRange(-0.5f, 8f), "scrolled, the list's box still ends at the panel's content bottom");
            }
            host.UnloadAll();
        }

        // Lane B537 (the lead's review): with a picked region's fiends unfolded under the cards list the two share the
        // panel by the runtime's rule for a list another item follows: the fiends may take most of the first screen (a
        // long list is cut there and the window's body scrolls the rest), the cards list keeps the other part — never
        // less than three whole cards, at the window's minimum too. Before, the list was a fixed 90 px at every size:
        // under two of the taller cards.
        [Test]
        public void ArenaHelperAnUnfoldedRegionKeepsThreeWholeCardsAboveItsFiends()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win, Is.Not.Null);
            Assert.That(win.Items.Count, Is.EqualTo(5), "the room's region (Kilika, two fiends) opens unfolded");
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                double now = 1.0;
                void Draw(int passes = 3)
                {
                    for (int i = 0; i < passes; i++)
                    {
                        now += 0.05;
                        views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: now, paused: false);
                        panel.Layout();
                    }
                }
                void Check(string what)
                {
                    int index = -1, heading = -1, rows = 0;
                    for (int i = 0; i < win.Count; i++)
                    {
                        if (win.Items[i].Kind == ModItemKind.Cards) index = i;
                        else if (win.Items[i].Kind == ModItemKind.Text && heading < 0) heading = i;
                        else if (win.Items[i].Kind == ModItemKind.Row) rows++;
                    }
                    Assert.That(index, Is.GreaterThanOrEqualTo(0), "the cards list is drawn");
                    int cards = views.VisibleCardRowsForTest(win, index);
                    int shown = 0;
                    for (int i = heading + 1; i < win.Count; i++)
                        if (win.Items[i].Kind == ModItemKind.Row && views.VisibleRowsForTest(win, i) > 0) shown++;
                    TestContext.Out.WriteLine($"ArenaHelper {what}: {cards} cards whole above {shown}/{rows} fiend rows, "
                        + $"the heading {(views.VisibleRowsForTest(win, heading) > 0 ? "shown" : "cut")}");
                    Assert.That(cards, Is.GreaterThanOrEqualTo(3), $"{what}: three whole cards stay above the fiends");
                    Assert.That(views.VisibleRowsForTest(win, heading), Is.GreaterThanOrEqualTo(1), $"{what}: the fiends' heading is on screen");
                    Assert.That(shown, Is.GreaterThanOrEqualTo(1), $"{what}: the first fiend rows are on screen");
                }
                Draw();
                Check("at the default size, two fiends");
                host.ClickCard(win, 1, 3); // card 3 is area 4: its eleven fiends, none met
                Draw();
                win = ArenaWindow(mod, "arena");
                Assert.That(win.Items.Count, Is.GreaterThanOrEqualTo(14), "eleven fiend rows and their heading are unfolded under the list");
                Check("at the default size, eleven fiends");
                Assert.That(views.ResizeWindowForTest(win, 200, 100), Is.True, "the grip path resizes below the minimum");
                Draw();
                Assert.That(win.CurrentHeight, Is.EqualTo(win.MinHeight).Within(0.5f), "the below-minimum request clamps to the minimum");
                Check($"at the minimum {win.CurrentWidth:0}x{win.CurrentHeight:0}, eleven fiends");
            }
            host.UnloadAll();
        }

        // The counter chip: the region's name and completion-rule count under the minimap while the room lies
        // in a region (area 2+), " · N unknown" while fiends were never met; it hides outside them, including a
        // town whose room read still resolved (known with area 0).
        [Test]
        public void ArenaHelperTheCounterChipShowsTheRegionAndHidesOutside()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(false, counter: true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow chip = ArenaWindow(mod, "arena-counter");
            Assert.That(chip, Is.Not.Null, "in a known region the chip is up");
            Assert.That(chip.Title, Is.EqualTo("Kilika"), "the keeper screens' own name");
            Assert.That(chip.Anchor, Is.EqualTo(ModAnchor.UnderMinimap));
            Assert.That(chip.Draggable && chip.Remember, Is.True);
            Assert.That(chip.Closable, Is.False, "no [x]: the setting turns it off");
            Assert.That(chip.Items.Count, Is.EqualTo(1));
            Assert.That(chip.Items[0].Kind, Is.EqualTo(ModItemKind.Text));
            Assert.That(chip.Items[0].Text, Is.EqualTo("1/2"), "one fiend at 10, one at 3: 1/2 by the completion rule");

            // a fiend never met is counted apart (the owner's wording), and the chip follows a capture
            _state.ArenaCaptures[31] = 0;
            _state.ArenaVersion++;
            host.Fire(ModEvent.CapturesChanged);
            chip = ArenaWindow(mod, "arena-counter");
            Assert.That(chip, Is.Not.Null);
            Assert.That(chip.Items[0].Text, Is.EqualTo("1/2 · 1 unknown"));
            // ...and on screen: the drawn rows carry the chip's count. A bare label item is its own element, which
            // the rows' search used to miss (the live counter check read nothing).
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                panel.Layout();
                Assert.That(views.DrawnRowsForTest(chip), Is.EqualTo(new[] { "1/2 · 1 unknown" }), "the count the screen draws");
            }
            _state.ArenaCaptures[31] = 10;
            _state.ArenaVersion++;
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(ArenaWindow(mod, "arena-counter").Items[0].Text, Is.EqualTo("2/2"), "every fiend at the max, and no unknown line");

            // a town whose room read still resolved: known with area 0, the chip hides
            _state.ArenaRegionArea = 0;
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(ArenaWindow(mod, "arena-counter"), Is.Null, "area 0 is outside the regions: the chip is gone");

            // no region at all: the chip stays gone
            _state.ArenaRegionKnown = false;
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(ArenaWindow(mod, "arena-counter"), Is.Null, "outside regions the chip is gone");
            host.UnloadAll();
        }

        // The Arena window's [x] turns its setting off, as close_setting asks, so it stays away until
        // Settings > Mods turns it on again.
        [Test]
        public void ArenaHelperTheCrossTurnsItsSettingOff()
        {
            _state = ArenaHelperState();
            string settings = Path.Combine(_dir, "mod-settings"); // where Settings > Mods saves a change
            var host = LoadArenaHelper(true);
            host.SettingsFolder = settings;
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win.CloseSetting, Is.EqualTo("window"));
            Assert.That(host.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("On"));
            host.CloseByPlayer(win);
            Assert.That(ArenaWindow(mod, "arena"), Is.Null, "the window went with the [x]");
            Assert.That(host.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("Off"), "the setting the card shows");
            Assert.That(File.ReadAllText(Path.Combine(settings, ArenaHelper + ".toml")),
                Does.Contain("window = false"), "saved");
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(ArenaWindow(mod, "arena"), Is.Null, "and no event brings it back: the setting is off");
            host.UnloadAll();
        }

        // ---- Slice 3 (B506): capture-helper's field Region window moved here -------------------------

        // The Arena helper and the Capture helper as user copies that run, with the two mods' saved settings
        // preseeded the way Settings › Mods saved them: what the migration reads at the next start.
        private ModHost LoadArenaHelperWithCaptureHelper(string captureToml, string arenaToml)
        {
            string settings = Path.Combine(_dir, "mod-settings");
            Directory.CreateDirectory(settings);
            if (captureToml != null) File.WriteAllText(Path.Combine(settings, "capture-helper.toml"), captureToml);
            if (arenaToml != null) File.WriteAllText(Path.Combine(settings, "arena-helper.toml"), arenaToml);
            foreach (string id in new[] { ArenaHelper, "capture-helper" })
            {
                string bundled = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods", id);
                string dir = Path.Combine(_dir, id);
                Directory.CreateDirectory(dir);
                foreach (string file in Directory.GetFiles(bundled))
                    if (file.EndsWith(".lua", StringComparison.Ordinal)) File.Copy(file, Path.Combine(dir, Path.GetFileName(file)), true);
                File.WriteAllText(Path.Combine(dir, "mod.toml"),
                    File.ReadAllText(Path.Combine(bundled, "mod.toml")).Replace("enabled = false", "enabled = true"));
            }
            var host = new ModHost(_services, _state, id => true, () => 0) { SettingsFolder = settings };
            host.LoadAll(_dir);
            return host;
        }

        // The migration: a player who had capture-helper's Region window on gets the Arena window on once, at
        // the next start; capture-helper's dead key leaves its file, so the next start does not re-migrate.
        [Test]
        public void ArenaHelperARegionWindowPlayerGetsTheArenaWindowOnce()
        {
            _state = ArenaHelperState();
            string settings = Path.Combine(_dir, "mod-settings");
            var host = LoadArenaHelperWithCaptureHelper("window = true\neffect = \"ring\"\n", null);
            var arena = host.Find(ArenaHelper);
            var capture = host.Find("capture-helper");
            Assert.That(arena.Running, Is.True, arena.Error);
            Assert.That(capture.Running, Is.True, capture.Error);
            Assert.That(host.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("On"),
                "the Arena window is on where the Region window was");
            Assert.That(File.ReadAllText(Path.Combine(settings, "arena-helper.toml")), Does.Contain("window = true"));
            Assert.That(File.ReadAllText(Path.Combine(settings, "capture-helper.toml")),
                Does.Not.Contain("window"), "the dead key left capture-helper's file");
            Assert.That(File.ReadAllText(Path.Combine(settings, "capture-helper.toml")),
                Does.Contain("effect = \"ring\""), "its own choices stay");

            // the Arena window itself opens on the region event; capture-helper has no window at all any more
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(ArenaWindow(arena, "arena"), Is.Not.Null, "the Arena window is up");
            Assert.That(capture.OpenWindows, Is.Empty, "capture-helper keeps only the battle effects");
            host.UnloadAll();

            // the next start: the player's own off choice stands — the migration ran at most once
            File.WriteAllText(Path.Combine(settings, "arena-helper.toml"), "window = false\n");
            var again = new ModHost(_services, _state, id => true, () => 0) { SettingsFolder = settings };
            again.LoadAll(_dir);
            Assert.That(again.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("Off"));
            again.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(again.Find(ArenaHelper).OpenWindows, Is.Empty, "no re-migration at the next start");
            again.UnloadAll();
        }

        // The player's own arena-helper choice beats the migration; capture-helper's dead key still leaves.
        [Test]
        public void ArenaHelperThePlayersOwnChoiceBeatsTheMigration()
        {
            _state = ArenaHelperState();
            string settings = Path.Combine(_dir, "mod-settings");
            var host = LoadArenaHelperWithCaptureHelper("window = true\n", "window = false\n");
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(host.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("Off"), "the player's own choice wins");
            Assert.That(host.Find(ArenaHelper).OpenWindows, Is.Empty);
            Assert.That(File.ReadAllText(Path.Combine(settings, "capture-helper.toml")),
                Does.Not.Contain("window"), "the dead key left all the same");
            host.UnloadAll();
        }

        // Nothing moves without the old setting, and no arena-helper file appears.
        [Test]
        public void ArenaHelperNothingMigratesWithoutTheOldSetting()
        {
            _state = ArenaHelperState();
            string settings = Path.Combine(_dir, "mod-settings");
            var host = LoadArenaHelperWithCaptureHelper("effect = \"net\"\n", null);
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(host.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("Off"), "the Arena window stays off");
            Assert.That(File.Exists(Path.Combine(settings, "arena-helper.toml")), Is.False,
                "nothing was written to arena-helper's saved file");
            host.UnloadAll();

            // and with no capture-helper file at all either
            File.Delete(Path.Combine(settings, "capture-helper.toml"));
            var again = new ModHost(_services, _state, id => true, () => 0) { SettingsFolder = settings };
            again.LoadAll(_dir);
            again.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(again.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("Off"));
            again.UnloadAll();
        }

        // The Arena window's [×] in the real view: the click is a real one on the window's [×] (as B473 checked the
        // region window before it moved here); the setting goes off, is saved, and stays away until Settings › Mods
        // turns it on again.
        [Test]
        public void ArenaHelperTheCrossButtonTurnsItsSettingOff()
        {
            _state = ArenaHelperState();
            string settings = Path.Combine(_dir, "mod-settings"); // where Settings › Mods saves a change
            var host = LoadArenaHelper(true);
            host.SettingsFolder = settings;
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win.CloseSetting, Is.EqualTo("window"));
            Assert.That(host.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("On"));
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var cross = views.RootOfForTest(win)?.Q<Button>("mod-window-close");
                Assert.That(cross, Is.Not.Null, "the Arena window has its [×]");
                using (var click = ClickEvent.GetPooled()) { click.target = cross; cross.SendEvent(click); }
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
            }
            Assert.That(ArenaWindow(mod, "arena"), Is.Null, "closed by the player");
            Assert.That(host.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("Off"), "the setting the card shows");
            Assert.That(File.ReadAllText(Path.Combine(settings, ArenaHelper + ".toml")), Does.Contain("window = false"), "saved");

            // it stays away: a capture, the next region and an update bring nothing back
            host.Fire(ModEvent.CapturesChanged);
            _state.ArenaRegionKnown = false;
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            _state.ArenaRegionKnown = true;
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Is.Empty);
            host.UnloadAll();

            // the next start finds it off (no hand-written settings.toml over the saved value)
            File.Delete(Path.Combine(_dir, ArenaHelper, ModHost.SettingsFile));
            var again = new ModHost(_services, _state, id => true, () => 0) { SettingsFolder = settings };
            again.LoadAll(_dir);
            var reloaded = again.Find(ArenaHelper);
            Assert.That(reloaded.Running, Is.True, reloaded.Error);
            again.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(reloaded.OpenWindows, Is.Empty, "still off after a restart");

            // Settings › Mods turns it on: the window is back with its tabs and cards
            Assert.That(again.SetModSettingValue(ArenaHelper, "window", true), Is.True);
            Assert.That(reloaded.OpenWindows.Count, Is.EqualTo(1));
            Assert.That(reloaded.OpenWindows[0].Count, Is.EqualTo(5), "tabs and cards (lane B535: the room's region opens picked and unfolded)");
            Assert.That(again.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("On"));
            again.UnloadAll();
        }
    }
}
