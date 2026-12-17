// FFXU (lane B506, arena-helper): EditMode tests for the bundled arena-helper mod. The Arena window opens off
// by default and only when its setting is on, shows the thirteen Area Conquest areas with the game's own
// captured/total counts (the room's region first and marked), lists a picked area's fiends with their
// captures, groups the Species Conquest rows over 1001, and its [x] turns the setting off. The Region
// counter shows the current region's name and count under the minimap and hides outside regions. Names are
// the keeper screens' own (synthetic stand-ins here); areas they do not name keep structural labels. Slice 3:
// capture-helper's Region window moved here — the one-time migration (the player's own choice wins, nothing
// moves without the old setting), and the window's [×] as a real click on the view.
using System;
using System.Collections.Generic;
using System.IO;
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
        /// 10 and row 40 Killer Bee (species 1010) at 10, so area 3 is 2/2 caught; every other row belongs to
        /// areas 4..13 with no captures and species 1001..1005. Keeper names for areas 2, 3 and 5.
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

        // The Regions tab: thirteen area cards, the room's region first and marked, keeper names where the
        // keeper screens have them and structural names where they do not, the game's own counts, the zero
        // flag on an area with nothing caught, and neither flag on an area the list has no fiends for.
        [Test]
        public void ArenaHelperTheRegionsTabShowsTheThirteenAreasWithTheGamesCounts()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");
            Assert.That(win.Items.Count, Is.EqualTo(2), "tabs and cards, nothing picked yet");
            var tabs = win.Items[0];
            Assert.That(tabs.Kind, Is.EqualTo(ModItemKind.Tabs));
            Assert.That(tabs.Tabs.Count, Is.EqualTo(3));
            Assert.That(tabs.Tabs[0].Id, Is.EqualTo("regions"));
            Assert.That(tabs.Tabs[0].Active, Is.True, "the Regions tab is open first");
            var cards = win.Items[1];
            Assert.That(cards.Kind, Is.EqualTo(ModItemKind.Cards));
            Assert.That(cards.Cards.Count, Is.EqualTo(13), "the thirteen Area Conquest areas");
            Assert.That(cards.Selected, Is.EqualTo(0), "nothing picked yet");

            // the room's region (Kilika, area 3) is first, marked, fully caught: 2/2 and dimmed
            Assert.That(cards.Cards[0].Title, Is.EqualTo("Kilika"), "the room's region sorts first");
            Assert.That(cards.Cards[0].Badge, Is.EqualTo("2/2"));
            Assert.That(cards.Cards[0].Highlight, Is.True, "the room's region is marked");
            Assert.That(cards.Cards[0].Muted, Is.True, "both of its fiends are caught");
            // area 2 follows (the swap pushed it one place back), keeper name, but no fiends here: no flag
            Assert.That(cards.Cards[1].Title, Is.EqualTo("Besaid"));
            Assert.That(cards.Cards[1].Badge, Is.EqualTo("0/0"), "no list rows land in area 2 in this state");
            Assert.That(cards.Cards[1].Mark, Is.Empty);
            // an area with fiends and nothing caught: the game's total and the zero flag
            Assert.That(cards.Cards[3].Title, Is.EqualTo("Mid"), "display order 3,2,4,5..: card 4 is area 5");
            Assert.That(cards.Cards[4].Badge, Is.EqualTo("0/14"), "area 6 holds every tenth filler row");
            Assert.That(cards.Cards[4].Mark, Is.EqualTo("0"), "nothing caught there yet");
            Assert.That(cards.Cards[4].Muted, Is.False);
            // areas the keeper screens do not name keep structural names
            Assert.That(cards.Cards[9].Title, Is.EqualTo("Area 11"), "display order 3,2,4..14: card 10 is area 11");
            // an area the list has no fiends for: 0/0, no flag, not dimmed
            Assert.That(cards.Cards[12].Title, Is.EqualTo("Area 14"));
            Assert.That(cards.Cards[12].Badge, Is.EqualTo("0/0"));
            Assert.That(cards.Cards[12].Mark, Is.Empty, "no fiends, so nothing to flag");
            Assert.That(cards.Cards[12].Muted, Is.False);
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
            host.ClickCard(win, 1, 1);
            Assert.That(win.Items[3].Text, Is.EqualTo("row 32"), "the list row is 31, 1-based in Lua");
            host.UnloadAll();
        }

        // The Species tab: one card per species group (ids 1001+) with caught/total over its fiends; picking
        // one lists the group's fiends.
        [Test]
        public void ArenaHelperTheSpeciesTabGroupsTheRowsOver1001()
        {
            _state = ArenaHelperState();
            var host = LoadArenaHelper(true);
            var mod = host.Find(ArenaHelper);
            host.Fire(ModEvent.ArenaRegionChanged);
            ModWindow win = ArenaWindow(mod, "arena");

            host.ClickTab(win, 0, "species");
            var cards = win.Items[1];
            Assert.That(win.Items[0].Tabs[1].Active, Is.True, "the Species tab is now active");
            Assert.That(cards.Cards.Count, Is.EqualTo(7), "species 1001..1005 from the filler rows, 1009 and 1010");

            // every card's badge is its group's caught/total, computed here by the same rule
            var caught = new Dictionary<int, (int Caught, int Total)>();
            for (int i = 0; i < _state.ArenaSpecies.Length; i++)
            {
                int sp = _state.ArenaSpecies[i];
                if (sp < 1001) continue;
                var g = caught.TryGetValue(sp, out var v) ? v : (0, 0);
                caught[sp] = (_state.ArenaCaptures[i] >= 1 ? g.Item1 + 1 : g.Item1, g.Item2 + 1);
            }
            foreach (var card in cards.Cards)
            {
                int sp = int.Parse(card.Title.Substring("Species ".Length));
                Assert.That(caught.ContainsKey(sp), Is.True, "the card is a real group: " + card.Title);
                Assert.That(card.Badge, Is.EqualTo(caught[sp].Caught + "/" + caught[sp].Total), card.Title);
                Assert.That(card.Muted, Is.EqualTo(caught[sp].Caught >= caught[sp].Total), card.Title);
            }
            Assert.That(cards.Cards[0].Badge, Is.EqualTo("0/27"), "species 1001 lost row 40 to 1010");
            Assert.That(cards.Cards[0].Mark, Is.EqualTo("0"));

            // picking the group with Ragora (1009) lists it
            int ragora = -1;
            for (int i = 0; i < cards.Cards.Count; i++) if (cards.Cards[i].Title == "Species 1009") ragora = i + 1;
            Assert.That(ragora, Is.GreaterThan(0));
            host.ClickCard(win, 1, ragora);
            Assert.That(win.Items.Count, Is.EqualTo(4), "tabs, cards, a heading and one fiend");
            Assert.That(win.Items[3].Text, Is.EqualTo("Ragora"));
            Assert.That(win.Items[3].Value, Is.EqualTo("3/10"));
            host.UnloadAll();
        }

        // The Creations tab: the arena's own three groups, counted like Regions.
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
            Assert.That(cards.Cards[0].Title, Is.EqualTo("Creations 1"), "structural labels: the keeper screens do not name these");
            Assert.That(cards.Cards[0].Badge, Is.EqualTo("0/0"), "no list rows in areas 100..102 here");
            Assert.That(cards.Cards[0].Highlight, Is.False, "the room's region never marks these");
            host.UnloadAll();
        }

        // The counter chip: the region's name and count under the minimap while the room lies in a
        // region (area 2+); it hides outside them, including a town whose room read still resolved
        // (known with area 0).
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
            Assert.That(chip.Items[0].Text, Is.EqualTo("2/2"));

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
            Assert.That(reloaded.OpenWindows[0].Count, Is.EqualTo(2), "tabs and cards");
            Assert.That(again.FormatModSetting(ArenaHelper, "window"), Is.EqualTo("On"));
            again.UnloadAll();
        }
    }
}
