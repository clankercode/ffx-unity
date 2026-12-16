// FFXU (lane B399, primer-guide): mod API 27 tests: the game's place names by index (ffxu.places.name) and a window's
// on_fold callback, both behind the mod's API level; and the bundled primer-helper's guide: the 26 primers complete
// and unique, grouped by region for a known mask, and its NavMap (map 382) window, folded by default, remembered.
// 25 is blitz-scorers-cheat's, 26 is lane B416 save-editor-1's.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>Primers and place names: "Area{n} - Room{n}" for every index (the guide's region is "Area{n}").</summary>
        private sealed class PlacesPrimerServices : PrimerCheatServices, IModPlaces
        {
            public string Language = "us";
            public bool NoGame;
            public int Asked;
            public readonly HashSet<int> Unnamed = new HashSet<int>();

            public string PlaceName(int index)
            {
                Asked++;
                if (NoGame) return null;
                if (Unnamed.Contains(index)) return "";
                return Language == "us" ? $"Area{index} - Room{index}" : $"Gebiet{index} - Raum{index}";
            }

            public string PlaceLanguage => Language;
        }

        private static readonly string[] Numerals =
        {
            "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV", "XVI", "XVII",
            "XVIII", "XIX", "XX", "XXI", "XXII", "XXIII", "XXIV", "XXV", "XXVI",
        };

        /// <summary>The mod's own log lines (the host's "loaded ..." line left out).</summary>
        private static List<string> OwnLogs(Services svc, string id)
        {
            var list = svc.Logs(id);
            list.RemoveAll(l => l.StartsWith("loaded ", StringComparison.Ordinal));
            return list;
        }

        private static string BundledModsDir => Path.Combine(Application.streamingAssetsPath, "mods");

        private ModHost LoadPrimerHelper(PlacesPrimerServices svc)
        {
            _services = svc;
            var host = new ModHost(_services, _state, id => id == "primer-helper" ? true : (bool?)false, () => 0);
            host.LoadAll(_dir, BundledModsDir);
            var mod = host.Find("primer-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        // ---- ffxu.places.name ----------------------------------------------------------------------------------------

        [Test]
        public void Api27PlaceNamesAreBehindTheApiAndCachedPerLanguage()
        {
            var svc = new PlacesPrimerServices();
            _services = svc;
            const string script =
                "ffxu.on('update', function()\n" +
                "  if not ffxu.places then ffxu.log('no places') return end\n" +
                "  local a = ffxu.places.name(112)\n" +
                "  local b = ffxu.places.name(112)\n" +
                "  local c, why = ffxu.places.name(5)\n" +
                "  ffxu.log('name ' .. tostring(a) .. '|' .. tostring(b) .. '|[' .. tostring(c) .. ']|' .. tostring(why))\n" +
                "  for _, bad in ipairs({ 0, -1, 1024, 1.5 }) do\n" +
                "    local ok, err = pcall(ffxu.places.name, bad)\n" +
                "    ffxu.log('bad ' .. tostring(bad) .. ' ' .. tostring(ok) .. ' ' .. tostring(err))\n" +
                "  end\n" +
                "  local ok = pcall(function() ffxu.places.extra = 1 end)\n" +
                "  ffxu.log('write ' .. tostring(ok))\n" +
                "end)\n";
            Write("places-old", script, Toml("places-old", 26));
            Write("places-new", script, Toml("places-new", 27));
            svc.Unnamed.Add(5);
            var host = Load();
            host.Fire(ModEvent.Update);

            Assert.That(host.Find("places-old").Running, Is.True, host.Find("places-old").Error);
            Assert.That(OwnLogs(svc, "places-old"), Is.EqualTo(new[] { "no places" }), "an API 26 mod has no ffxu.places");

            var m = host.Find("places-new");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = OwnLogs(svc, "places-new");
            Assert.That(logs[0], Is.EqualTo("name Area112 - Room112|Area112 - Room112|[]|nil"),
                "the game's name, the same twice; a place the game has no name for is \"\"");
            Assert.That(svc.Asked, Is.EqualTo(2), "112 asked once (the second is the mod's cache), 5 once");
            for (int i = 1; i <= 4; i++)
                Assert.That(logs[i], Does.Contain(" false ").And.Contain("the place index must be a whole number 1..1023"), logs[i]);
            Assert.That(logs[5], Is.EqualTo("write false"), "ffxu.places is read-only");

            // the language changed: the names are asked again, in the new language
            svc.Language = "de";
            host.Fire(ModEvent.Update);
            logs = OwnLogs(svc, "places-new");
            Assert.That(logs[6], Is.EqualTo("name Gebiet112 - Raum112|Gebiet112 - Raum112|[]|nil"));
            Assert.That(svc.Asked, Is.EqualTo(4));

            // no game loaded: nil and why, nothing kept
            svc.NoGame = true;
            svc.Language = "fr";
            host.Fire(ModEvent.Update);
            Assert.That(OwnLogs(svc, "places-new")[12], Is.EqualTo("name nil|nil|[nil]|no game is loaded"));
        }

        [Test]
        public void Api27PlaceNamesWithoutThePlacesServiceSayWhy()
        {
            Write("places-none", "local n, why = ffxu.places.name(19)\nffxu.log(tostring(n) .. ' ' .. why)\n", Toml("places-none", 27));
            var host = Load();
            Assert.That(host.Find("places-none").Running, Is.True, host.Find("places-none").Error);
            Assert.That(OwnLogs(_services, "places-none"), Is.EqualTo(new[] { "nil place names are not available in this FFXU" }));
        }

        [Test]
        public void Api27AModMayNameAtMostItsShareOfPlaces()
        {
            var svc = new PlacesPrimerServices();
            _services = svc;
            Write("places-many",
                "local got, last = 0, nil\n" +
                "for i = 1, " + (ModHost.MaxPlacesPerMod + 1) + " do\n" +
                "  local n, why = ffxu.places.name(i)\n" +
                "  if n then got = got + 1 else last = why end\n" +
                "end\n" +
                "ffxu.log(got .. ' ' .. tostring(last) .. ' ' .. tostring(ffxu.places.name(1)))\n",
                Toml("places-many", 27));
            var host = Load();
            Assert.That(host.Find("places-many").Running, Is.True, host.Find("places-many").Error);
            Assert.That(OwnLogs(svc, "places-many"), Is.EqualTo(new[]
            {
                ModHost.MaxPlacesPerMod + " a mod may name " + ModHost.MaxPlacesPerMod + " places at most Area1 - Room1",
            }), "the first 256 are named; the next says why; a kept one still answers");
        }

        // ---- on_fold -------------------------------------------------------------------------------------------------

        private const string OnFoldScript =
            "ffxu.on('update', function()\n" +
            "  ffxu.ui.window('w', { title = 'Fold me', collapsible = true, collapsed = true,\n" +
            "    on_fold = function(folded) ffxu.log('folded ' .. tostring(folded)) end,\n" +
            "    items = { {'text', 'row'} } })\n" +
            "end)\n";

        [Test]
        public void Api27OnFoldTellsTheModAndOlderModsKeepTheirWindow()
        {
            Write("fold-26", OnFoldScript, Toml("fold-26", 26));
            Write("fold-27", OnFoldScript, Toml("fold-27", 27));
            Write("fold-bad", "ffxu.ui.window('w', { title = 'x', collapsible = true, on_fold = 3, items = {} })\n", Toml("fold-bad", 27));
            var host = Load();
            host.Fire(ModEvent.Update);

            var older = host.Find("fold-26");
            Assert.That(older.Running, Is.True, older.Error);
            host.ToggleFold(older.OpenWindows[0]);
            Assert.That(older.OpenWindows[0].Collapsed, Is.False, "the click still unfolds an API 26 window");
            Assert.That(OwnLogs(_services, "fold-26"), Is.Empty, "an API 26 mod is not called back");

            var m = host.Find("fold-27");
            Assert.That(m.Running, Is.True, m.Error);
            var w = m.OpenWindows[0];
            Assert.That(w.Collapsed, Is.True);
            w.LayoutDirty = false;
            host.ToggleFold(w);
            Assert.That(w.Collapsed, Is.False);
            Assert.That(w.LayoutDirty, Is.True, "a fold from anywhere is drawn, not only the view's own click");
            host.ToggleFold(w);
            Assert.That(w.Collapsed, Is.True);
            Assert.That(OwnLogs(_services, "fold-27"), Is.EqualTo(new[] { "folded false", "folded true" }), "the new state, each click");

            var bad = host.Find("fold-bad");
            Assert.That(bad.Running, Is.False);
            Assert.That(bad.Error, Does.Contain("on_fold must be a function"));
        }

        // ---- the bundled primer-helper's guide -----------------------------------------------------------------------

        // The guide's table read through Lua: 26 entries, primer 1..26 once each with its own numeral, each in a known
        // region, each region holding at least one; the four missable ones are Home's three and Bevelle's one.
        [Test]
        public void B399GuideHasAll26PrimersOnceEachInAKnownRegion()
        {
            string guide = Path.Combine(BundledModsDir, "primer-helper", "guide.lua");
            Assert.That(File.Exists(guide), Is.True);
            Write("guidecheck",
                "local g = require('guide')\n" +
                "local parts = {}\n" +
                "for _, e in ipairs(g.entries) do\n" +
                "  parts[#parts + 1] = string.format('%d %s %s %d %d %s', e.n, e.numeral, e.region, e.place, e.also or 0,\n" +
                "    e.missable and 'm' or '-')\n" +
                "end\n" +
                "ffxu.log('entries ' .. #g.entries .. ';' .. table.concat(parts, ';'))\n" +
                "local rs = {}\n" +
                "for _, r in ipairs(g.regions) do rs[#rs + 1] = r.key .. ' ' .. r.place end\n" +
                "ffxu.log('regions ' .. #g.regions .. ';' .. table.concat(rs, ';'))\n",
                Toml("guidecheck", 27));
            File.Copy(guide, Path.Combine(_dir, "guidecheck", "guide.lua"));
            var host = Load();
            var m = host.Find("guidecheck");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = OwnLogs(_services, "guidecheck");
            Assert.That(logs, Has.Count.EqualTo(2));

            var regions = new Dictionary<string, int>();
            string[] rparts = logs[1].Split(';');
            Assert.That(rparts[0], Is.EqualTo("regions " + (rparts.Length - 1)));
            for (int i = 1; i < rparts.Length; i++)
            {
                string[] f = rparts[i].Split(' ');
                Assert.That(regions.ContainsKey(f[0]), Is.False, "region " + f[0] + " once");
                int place = int.Parse(f[1]);
                Assert.That(place, Is.InRange(1, ModHost.MaxPlaceIndex), f[0]);
                regions[f[0]] = 0;
            }

            string[] eparts = logs[0].Split(';');
            Assert.That(eparts[0], Is.EqualTo("entries 26"));
            Assert.That(eparts.Length, Is.EqualTo(27));
            var missable = new List<int>();
            for (int i = 1; i <= 26; i++)
            {
                string[] f = eparts[i].Split(' ');
                Assert.That(int.Parse(f[0]), Is.EqualTo(i), "the entries in order, primer " + i + " once");
                Assert.That(f[1], Is.EqualTo(Numerals[i - 1]), "primer " + i + "'s numeral");
                Assert.That(regions.ContainsKey(f[2]), Is.True, "primer " + i + "'s region " + f[2] + " is listed");
                regions[f[2]]++;
                Assert.That(int.Parse(f[3]), Is.InRange(1, ModHost.MaxPlaceIndex), "primer " + i + "'s place");
                Assert.That(int.Parse(f[4]), Is.InRange(0, ModHost.MaxPlaceIndex));
                if (f[5] == "m") missable.Add(i);
            }
            foreach (var r in regions) Assert.That(r.Value, Is.GreaterThan(0), "region " + r.Key + " holds a primer");
            Assert.That(missable, Is.EqualTo(new[] { 19, 20, 21, 22 }), "Home's three and Bevelle's one can be missed");
            Assert.That(ModHost.MaxPlacesPerMod, Is.GreaterThanOrEqualTo(26 + regions.Count + 3), "the guide's names fit a mod's share");
        }

        // Primers I and II known: Known 2/26, the first 8 regions with missing primers in story order with their
        // counts, the rest as one line; a click opens a region's primers with their spots, another closes it.
        [Test]
        public void B399GuideGroupsTheMissingPrimersByRegion()
        {
            var svc = new PlacesPrimerServices { Known = 0x3 };
            _state.Map = 265;
            _state.CompilationSphere = true;
            var host = LoadPrimerHelper(svc);
            var mod = host.Find("primer-helper");
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            var win = mod.OpenWindows[0];
            Assert.That(Texts(win), Does.Contain("[Known: 2/26]"));
            Assert.That(Texts(win), Does.Contain("[Missing: III, IV, V, VI, VII, VIII, IX, X]"), "the readout stays");

            int regionsIdx = FindItemById(win, "guide-regions");
            Assert.That(regionsIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(win.Items[regionsIdx].Rows, Is.EqualTo(new[]
            {
                "▸ Area55 (1 missing)", "▸ Area63 (1 missing)", "▸ Area86 (1 missing)", "▸ Area112 (2 missing)",
                "▸ Area120 (2 missing)", "▸ Area133 (1 missing)", "▸ Area132 (1 missing)", "▸ Area159 (1 missing)",
            }), "the region part of the game's name, in story order; the known regions (I, II) are gone");
            Assert.That(win.Items[regionsIdx].Selected, Is.EqualTo(0), "none open");
            Assert.That(Texts(win), Does.Contain("[10 more regions: Esc › Mods › Primer Guide]"));
            Assert.That(FindItemById(win, "guide-6"), Is.LessThan(0), "a closed region shows no spots");

            // open the fourth (two primers there)
            host.Click(win, regionsIdx, 4);
            regionsIdx = FindItemById(win, "guide-regions");
            Assert.That(win.Items[regionsIdx].Rows[3], Is.EqualTo("▾ Area112 (2 missing)"));
            Assert.That(win.Items[regionsIdx].Selected, Is.EqualTo(4));
            Assert.That(win.Items[FindItemById(win, "guide-6")].Text, Is.EqualTo("VI · Area108 - Room108"));
            Assert.That(win.Items[FindItemById(win, "guide-7")].Text, Is.EqualTo("VII · Area104 - Room104"));
            // its primers sit right under its row, the regions after it below them, then the "more" line
            Assert.That(win.Items[regionsIdx].Rows, Has.Count.EqualTo(4), "the rows up to the open one");
            int restIdx = FindItemById(win, "guide-rest");
            Assert.That(FindItemById(win, "guide-6"), Is.EqualTo(regionsIdx + 1));
            Assert.That(restIdx, Is.GreaterThan(FindItemById(win, "guide-7")));
            Assert.That(win.Items[restIdx].Rows, Is.EqualTo(new[]
            {
                "▸ Area120 (2 missing)", "▸ Area133 (1 missing)", "▸ Area132 (1 missing)", "▸ Area159 (1 missing)",
            }));
            Assert.That(FindItemById(win, "guide-more"), Is.GreaterThan(restIdx));
            // a click on the second list opens that region (row 1 there is the fifth region)
            host.Click(win, restIdx, 1);
            regionsIdx = FindItemById(win, "guide-regions");
            Assert.That(win.Items[regionsIdx].Rows[4], Is.EqualTo("▾ Area120 (2 missing)"));
            Assert.That(FindItemById(win, "guide-6"), Is.LessThan(0));
            Assert.That(win.Items[FindItemById(win, "guide-rest")].Rows, Has.Count.EqualTo(3));
            host.Click(win, regionsIdx, 4);
            regionsIdx = FindItemById(win, "guide-regions");

            // another: one open at a time, with its second pickup
            host.Click(win, regionsIdx, 1);
            regionsIdx = FindItemById(win, "guide-regions");
            Assert.That(FindItemById(win, "guide-6"), Is.LessThan(0));
            Assert.That(win.Items[FindItemById(win, "guide-3")].Text, Is.EqualTo("III · Area55 - Room55"));
            Assert.That(win.Items[FindItemById(win, "guide-a3")].Text, Is.EqualTo("also at Area214 - Room214 while you lack it"));

            // the same again closes it
            host.Click(win, regionsIdx, 1);
            Assert.That(FindItemById(win, "guide-3"), Is.LessThan(0));
            Assert.That(win.Items[FindItemById(win, "guide-regions")].Selected, Is.EqualTo(0));

            // Esc › Mods › Primer Guide: a row a region with missing primers; one opens beyond the window's 8 rows
            var ids = new List<string>();
            foreach (var a in mod.Actions) if (a.SectionId == "primer-guide") ids.Add(a.Id);
            Assert.That(ids, Does.Contain("guide-home").And.Contain("toggle-nav").And.Not.Contain("guide-salvage").And.Not.Contain("guide-besaid"));
            Assert.That(ids, Has.Count.EqualTo(18 + 1));
            Assert.That(host.RunAction("primer-helper", "guide-home"), Is.Null);
            win = mod.OpenWindows[0];
            regionsIdx = FindItemById(win, "guide-regions");
            Assert.That(win.Items[regionsIdx].Rows, Has.Count.EqualTo(8));
            Assert.That(win.Items[regionsIdx].Rows[7], Is.EqualTo("▾ Area218 (3 missing) · missable"), "it takes the last row");
            Assert.That(win.Items[regionsIdx].Selected, Is.EqualTo(8));
            Assert.That(win.Items[FindItemById(win, "guide-19")].Text, Is.EqualTo("XIX · Area218 - Room218"));
            Assert.That(win.Items[FindItemById(win, "guide-m19")].Text, Is.EqualTo("missable: gone once the story leaves Area218"));
            Assert.That(win.Items[FindItemById(win, "guide-m21")].Text, Is.EqualTo("missable: gone once the story leaves Area218"));

            // learning Home's three: the region goes from the window and from Esc › Mods
            svc.Known = 0x3 | (0x7 << 18);
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(Texts(win), Does.Contain("[Known: 5/26]"));
            Assert.That(Texts(win), Does.Not.Contain("Area218"));
            ids.Clear();
            foreach (var a in mod.Actions) if (a.SectionId == "primer-guide") ids.Add(a.Id);
            Assert.That(ids, Does.Not.Contain("guide-home"));

            // all 26: the guide is one line
            svc.Known = 0x03ff_ffff;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(Texts(win), Does.Contain("[Known: 26/26]"));
            Assert.That(FindItemById(win, "guide-regions"), Is.LessThan(0));
            Assert.That(FindItemById(win, "guide-more"), Is.LessThan(0));
            int guideItems = 0;
            for (int i = 0; i < win.Count; i++) if (win.Items[i].Id.StartsWith("guide-", StringComparison.Ordinal)) guideItems++;
            Assert.That(guideItems, Is.EqualTo(1));
            ids.Clear();
            foreach (var a in mod.Actions) if (a.SectionId == "primer-guide") ids.Add(a.Id);
            Assert.That(ids, Is.EqualTo(new[] { "toggle-nav" }));
        }

        // Review B399: a missable primer's note names where it is lost with the game's own place name, in the player's
        // language (the brief: no typed-in game names where the game's text has them), and follows a language switch.
        [Test]
        public void B399MissableNotesUseTheGamesPlaceNames()
        {
            var svc = new PlacesPrimerServices { Known = 0x3 };
            _state.Map = 265;
            _state.CompilationSphere = true;
            var host = LoadPrimerHelper(svc);
            var mod = host.Find("primer-helper");
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(host.RunAction("primer-helper", "guide-home"), Is.Null);
            var win = mod.OpenWindows[0];
            Assert.That(win.Items[FindItemById(win, "guide-m19")].Text, Is.EqualTo("missable: gone once the story leaves Area218"));
            Assert.That(host.RunAction("primer-helper", "guide-bevelle"), Is.Null);
            Assert.That(win.Items[FindItemById(win, "guide-m22")].Text, Is.EqualTo("missable: gone once the story leaves Area252"));
            svc.Language = "de";
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(win.Items[FindItemById(win, "guide-m22")].Text, Is.EqualTo("missable: gone once the story leaves Gebiet252"));
            Assert.That(Texts(win), Does.Not.Contain("Area"), "every game name follows the language switch");
        }

        // Review B399: the worst redraws a player can cause (no primer known, 5,000 saves scanned, a language switch that
        // reads every name again and re-sends every Esc › Mods row, the last region opened from Esc › Mods, the NavMap
        // window) each stay under ModBudget.FreeSteps. A call under FreeSteps is never stopped, whatever the clock says, and
        // the host's own time (a cold place name) is credited back, so no player can trip the 4 ms budget stop.
        [Test]
        public void B399PrimerHelperWorstRedrawsStayUnderFreeSteps()
        {
            var svc = new PlacesPrimerServices { Allowed = false, Known = 0 };
            _state.Map = 265;
            _state.CompilationSphere = true;
            var host = LoadPrimerHelper(svc);
            var mod = host.Find("primer-helper");
            for (int i = 0; i < ModHost.WarmUpCalls; i++) host.Fire(ModEvent.PrimersChanged);
            svc.Result = ManySavesScan(ManySaves);
            svc.Fresh = 1;
            Assert.That(host.FinishPrimerScan(), Is.True);

            long most = 0;
            string worst = "";
            var each = new List<string>();
            void Step(string what, Action act)
            {
                WithTinyEventBudget(act);
                Assert.That(mod.Running, Is.True, what + ": " + mod.Error);
                each.Add(what + " " + mod.BudgetSteps);
                if (mod.BudgetSteps > most) { most = mod.BudgetSteps; worst = what; }
            }

            Step("scan of 5000 drawn", () => host.Fire(ModEvent.PrimersScanned));
            svc.Language = "de";
            Step("language switch", () => host.Fire(ModEvent.PrimersChanged));
            Step("last region opened from Esc", () => host.RunAction("primer-helper", "guide-omega"));
            var win = mod.OpenWindows[0];
            Step("first region clicked", () => host.Click(win, FindItemById(win, "guide-regions"), 1));
            svc.Language = "us";
            Step("language switch, region open", () => host.Fire(ModEvent.PrimersChanged));
            svc.Known = 0x1;
            Step("a primer learnt", () => host.Fire(ModEvent.PrimersChanged));
            _state.Map = 382;
            _state.CompilationSphere = false;
            Step("NavMap opened", () => host.Fire(ModEvent.MapLoaded, 382, "Airship"));
            Step("NavMap unfolded", () => host.ToggleFold(mod.OpenWindows[0]));
            svc.Language = "fr";
            Step("NavMap language switch", () => host.Fire(ModEvent.PrimersChanged));
            Step("NavMap region from Esc", () => host.RunAction("primer-helper", "guide-omega"));

            TestContext.WriteLine("primer-helper steps: " + string.Join("; ", each));
            // the count is the same on every machine; a call under FreeSteps is never stopped, and 15% of it is kept
            // for growth (review B399: 18,823 before the region names and the count were kept once a language)
            Assert.That(most, Is.LessThan(ModBudget.FreeSteps * 17 / 20),
                $"worst redraw ({worst}) took {most} steps; under {ModBudget.FreeSteps} a call is never stopped: "
                + string.Join("; ", each));
        }

        // A place the game has no name for still reads as something.
        [Test]
        public void B399GuideNamesAPlaceTheGameCannot()
        {
            var svc = new PlacesPrimerServices { Known = 0x3 };
            svc.Unnamed.Add(55);
            _state.Map = 265;
            _state.CompilationSphere = true;
            var host = LoadPrimerHelper(svc);
            host.Fire(ModEvent.PrimersChanged);
            var win = host.Find("primer-helper").OpenWindows[0];
            Assert.That(win.Items[FindItemById(win, "guide-regions")].Rows[0], Is.EqualTo("▸ Place 55 (1 missing)"));
        }

        // The airship's destination screen (map 382): the window comes by itself, for the field only, folded to its
        // title, beside the Airship Helper's window (top right, 368 wide); the player's unfold lasts the session.
        [Test]
        public void B399NavMapWindowIsFoldedByDefaultAndRemembersTheUnfold()
        {
            var svc = new PlacesPrimerServices { Known = 0x3 };
            _state.Map = 7;
            _state.CompilationSphere = false;
            var host = LoadPrimerHelper(svc);
            var mod = host.Find("primer-helper");
            host.Fire(ModEvent.MapLoaded, 7, "Besaid");
            Assert.That(mod.OpenWindows, Is.Empty, "a field room: closed");

            _state.Map = 382;
            host.Fire(ModEvent.MapLoaded, 382, "Airship");
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "the NavMap opens it");
            var win = mod.OpenWindows[0];
            Assert.That(win.Show, Is.EqualTo(ModShow.Field), "the NavMap is a field screen; never over the sphere's own screen");
            Assert.That(win.Collapsible, Is.True);
            Assert.That(win.Collapsed, Is.True, "folded to its title by default");
            Assert.That(win.Title, Is.EqualTo("Al Bhed Primers 2/26"));
            Assert.That(win.Anchor, Is.EqualTo(ModAnchor.TopRight));
            Assert.That(win.Full, Is.False, "in the safe area, as the Airship Helper");
            Assert.That(win.AvoidHud, Is.False, "placed beside the Airship Helper, not stacked under it into the banner");
            Assert.That(-win.X, Is.GreaterThanOrEqualTo(368 + 8), "left of the Airship Helper's 368-wide window with a gap");
            Assert.That(-win.X + win.Width, Is.LessThanOrEqualTo(700), "clear of the game's list on the left at 16:9 (1280 safe width)");
            Assert.That(Texts(win), Does.Contain("[Known: 2/26]"));
            Assert.That(FindItemById(win, "guide-regions"), Is.GreaterThanOrEqualTo(0), "the body holds the guide");
            Assert.That(FindButtonIndex(win, "Learn"), Is.LessThan(0), "the NavMap window is the guide only");

            // the player opens it, leaves the screen, comes back: open
            host.ToggleFold(win);
            Assert.That(win.Collapsed, Is.False);
            _state.Map = 7;
            host.Fire(ModEvent.MapLoaded, 7, "Besaid");
            Assert.That(mod.OpenWindows, Is.Empty, "gone with the NavMap");
            _state.Map = 382;
            host.Fire(ModEvent.MapLoaded, 382, "Airship");
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            Assert.That(mod.OpenWindows[0].Collapsed, Is.False, "the unfold is remembered for the session");

            // folded again by the player: folded next time too
            host.ToggleFold(mod.OpenWindows[0]);
            _state.Map = 7;
            host.Fire(ModEvent.MapLoaded, 7, "Besaid");
            _state.Map = 382;
            host.Fire(ModEvent.MapLoaded, 382, "Airship");
            Assert.That(mod.OpenWindows[0].Collapsed, Is.True);

            // Esc › Mods opens or folds it too (pad and keyboard)
            Assert.That(host.RunAction("primer-helper", "toggle-nav"), Is.Null);
            Assert.That(mod.OpenWindows[0].Collapsed, Is.False);
            Assert.That(host.RunAction("primer-helper", "toggle-nav"), Is.Null);
            Assert.That(mod.OpenWindows[0].Collapsed, Is.True);

            // all 26 known: no window on the airship screen any more (B440)
            svc.Known = 0x03ff_ffff;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Is.Empty, "26/26 on the NavMap: the window closes");
        }

        // B440: with all 26 primers known the airship's destination screen shows no Primer Helper window; the
        // 26th learnt while the screen is up closes it, and a save below 26 brings it back, folded, as before.
        [Test]
        public void B440NavMapShowsNoWindowOnceAll26PrimersAreKnown()
        {
            var svc = new PlacesPrimerServices { Known = 0x03ff_ffff };
            _state.Map = 382;
            _state.CompilationSphere = false;
            var host = LoadPrimerHelper(svc);
            var mod = host.Find("primer-helper");
            host.Fire(ModEvent.MapLoaded, 382, "Airship");
            Assert.That(mod.OpenWindows, Is.Empty, "26/26 on the NavMap: no window");

            // another save, 25/26: the window is back, folded to its title, as before
            svc.Known = 0x03ff_fffe;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1), "25/26: the window comes back");
            Assert.That(mod.OpenWindows[0].Collapsed, Is.True, "folded, as before");
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Al Bhed Primers 25/26"));

            // the 26th primer is found while the screen is up: the window closes
            svc.Known = 0x03ff_ffff;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Is.Empty, "25 to 26 while on the NavMap: closed");

            // below 26 again: it comes back
            svc.Known = 0x03ff_fffc;
            host.Fire(ModEvent.PrimersChanged);
            Assert.That(mod.OpenWindows, Has.Count.EqualTo(1));
            Assert.That(mod.OpenWindows[0].Title, Is.EqualTo("Al Bhed Primers 24/26"));
        }

        // The NavMap window and the Airship Helper's, laid out together at 16:9 and 21:9: side by side, apart, and
        // both clear of the game's destination list (the left ~42% of the safe area).
        [Test]
        public void B399NavMapWindowSitsBesideTheAirshipHelper()
        {
            _services = new PlacesPrimerServices { Known = 0x3 };
            _state.Map = 382;
            _state.CompilationSphere = false;
            Write("airship-stand-in",
                "ffxu.ui.window('a', { title = 'Airship Destinations', anchor = 'top_right', area = 'safe', x = 0, y = 76,\n" +
                "  width = 368, show = { 'field', 'password' }, items = { {'list', { 'a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i' }} } })\n",
                Toml("airship-stand-in", 24));
            var host = new ModHost(_services, _state, id => id == "primer-helper" || id == "airship-stand-in" ? true : (bool?)false, () => 0);
            host.LoadAll(_dir, BundledModsDir);
            var prim = host.Find("primer-helper");
            var air = host.Find("airship-stand-in");
            Assert.That(prim.Running, Is.True, prim.Error);
            Assert.That(air.Running, Is.True, air.Error);
            host.Fire(ModEvent.MapLoaded, 382, "Airship");
            Assert.That(air.OpenWindows, Has.Count.EqualTo(1));
            Assert.That(prim.OpenWindows, Has.Count.EqualTo(1));
            host.ToggleFold(prim.OpenWindows[0]);       // open: the widest and tallest it gets
            var a = air.OpenWindows[0];
            var p = prim.OpenWindows[0];
            foreach (float safeWidth in new[] { 1280f, 1680f })
            {
                // top_right: right edge at safeWidth - margin + X
                float aLeft = safeWidth + a.X - a.Width, aRight = safeWidth + a.X;
                float pLeft = safeWidth + p.X - p.Width, pRight = safeWidth + p.X;
                Assert.That(pRight, Is.LessThanOrEqualTo(aLeft - 8), "a gap between them at " + safeWidth);
                Assert.That(pLeft, Is.GreaterThan(safeWidth * 0.42f), "clear of the game's list at " + safeWidth);
                Assert.That(aRight, Is.GreaterThan(pRight));
            }
        }
    }
}
