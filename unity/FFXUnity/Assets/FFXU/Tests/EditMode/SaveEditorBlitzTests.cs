// FFXU (lane B518, save-editor-5): EditMode tests for mod API 47: ffxu.save.blitzball (read-only: the six teams with
// the Aurochs first, each player's level, tech slots, equipped and learned techs, then the free agents), the game's
// blitzball names in ffxu.data (blitz_player_name, blitz_team_name, blitz_tech_name), the three cheat-gated edits in
// ffxu.cheats (save_set_blitz_level, save_set_blitz_tech_learned, save_set_blitz_equipped: the typed queue, answers,
// toasts, bad arguments, cheats off), and the bundled save-editor mod's Blitzball section and window. The fixture is
// SaveEditorTests' fake save services.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class SaveEditorBlitzTests
    {
        private string _root;
        private SaveEditorTests.FakeSaveServices _services;
        private ModHost _host;

        /// <summary>A late save's shape: the Aurochs first (Tidus level 5 with one slot, Wakka level 12 with three),</summary>
        /// Luca one new player, then one free agent.</summary>
        private static string SampleBlitz(int level = 5, int slots = 1, string equipped = "3,0,0,0,0", string learned = "1,3") =>
            "{\"players\":60,\"teams\":[" +
            "{\"team\":5,\"size\":8,\"players\":[" +
            "{\"player\":0,\"team\":5,\"level\":" + level + ",\"slots\":" + slots + ",\"slots_by_level\":" + slots +
            ",\"max_slots\":5,\"equipped\":[" + equipped + "],\"learned\":[" + learned + "]}," +
            "{\"player\":2,\"team\":5,\"level\":12,\"slots\":3,\"slots_by_level\":3,\"max_slots\":5,\"equipped\":[1,17,0,0,0],\"learned\":[1,17,31]}]}," +
            "{\"team\":0,\"size\":8,\"players\":[{\"player\":3,\"team\":0,\"level\":7,\"slots\":2,\"slots_by_level\":2,\"max_slots\":5,\"equipped\":[0,0,0,0,0],\"learned\":[]}]}," +
            "{\"team\":1,\"size\":0,\"players\":[]},{\"team\":2,\"size\":0,\"players\":[]},{\"team\":3,\"size\":0,\"players\":[]},{\"team\":4,\"size\":0,\"players\":[]}]," +
            "\"free_agents\":[{\"player\":50,\"team\":255,\"level\":30,\"slots\":5,\"slots_by_level\":5,\"max_slots\":5,\"equipped\":[31,0,0,0,0],\"learned\":[31]}]}";

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-save-editor-blitz-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _services = new SaveEditorTests.FakeSaveServices();
        }

        [TearDown]
        public void TearDown()
        {
            ModActions.ResetForTest();
            ModLogBook.ResetForTest();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void Api47IsGatedAndOlderModsDoNotSeeBlitzball()
        {
            WriteMod("old46",
                "ffxu.log('old=' .. tostring(ffxu.save.blitzball) .. ',' .. tostring(ffxu.cheats.save_set_blitz_level) .. ','"
                + " .. tostring(ffxu.data.blitz_player_name) .. ',' .. tostring(ffxu.data.blitz_team_name) .. ',' .. tostring(ffxu.data.blitz_tech_name))\n",
                46, cheats: true);
            WriteMod("new47",
                "ffxu.log('new=' .. type(ffxu.save.blitzball) .. ',' .. type(ffxu.cheats.save_set_blitz_level) .. ','"
                + " .. type(ffxu.cheats.save_set_blitz_tech_learned) .. ',' .. type(ffxu.cheats.save_set_blitz_equipped) .. ','"
                + " .. type(ffxu.data.blitz_player_name) .. ',' .. type(ffxu.data.blitz_team_name) .. ',' .. type(ffxu.data.blitz_tech_name))\n",
                47, cheats: true);
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(47), "47 is save-editor-5 (B518); later APIs keep its gate");

            var host = Load();
            foreach (string id in new[] { "old46", "new47" })
                Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
            Assert.That(Logged("old46", "old=nil,nil,nil,nil,nil"), Is.True, "an API 46 mod sees none of API 47");
            Assert.That(Logged("new47", "new=function,function,function,function,function,function,function"), Is.True, "an API 47 mod sees all seven");
        }

        [Test]
        public void SaveBlitzballTableIsNilWithoutGameAndReadOnlyWhenLoaded()
        {
            _services.BlitzJson = SampleBlitz();
            _services.GameLoaded = false;
            WriteMod("blitz",
                "ffxu.log('nogame=' .. tostring(ffxu.save.blitzball()))\n" +
                "ffxu.on('map_loaded', function()\n" +
                "  local ba = ffxu.save.blitzball()\n" +
                "  if ba == nil then ffxu.log('empty=nil'); return end\n" +
                "  ffxu.log('top=' .. ba.players .. ',' .. #ba.teams .. ',' .. #ba.free_agents)\n" +
                "  local t1 = ba.teams[1]\n" +
                "  local p0 = t1.players[1]\n" +
                "  ffxu.log('aurochs=' .. t1.team .. ',' .. t1.size .. ',' .. #t1.players .. ',' .. p0.player .. ',' .. p0.team .. ',' .. p0.level"
                + " .. ',' .. p0.slots .. ',' .. p0.slots_by_level .. ',' .. p0.max_slots)\n" +
                "  ffxu.log('eq=' .. p0.equipped[1] .. ',' .. p0.equipped[2] .. ',' .. #p0.equipped .. ',' .. #p0.learned .. ',' .. p0.learned[1] .. ',' .. p0.learned[2])\n" +
                "  local p2 = t1.players[2]\n" +
                "  ffxu.log('wakka=' .. p2.level .. ',' .. p2.slots .. ',' .. p2.slots_by_level .. ',' .. p2.equipped[1] .. ',' .. p2.equipped[2]"
                + " .. ',' .. p2.equipped[3] .. ',' .. p2.learned[3])\n" +
                "  ffxu.log('luca=' .. ba.teams[2].team .. ',' .. ba.teams[2].players[1].player .. ',' .. ba.free_agents[1].player .. ','"
                + " .. ba.free_agents[1].team .. ',' .. ba.free_agents[1].slots .. ',' .. ba.free_agents[1].learned[1])\n" +
                "  local n0 = ffxu.data.blitz_player_name(0)\n" +
                "  local n9, r9 = ffxu.data.blitz_player_name(9)\n" +
                "  local n60, r60 = ffxu.data.blitz_player_name(60)\n" +
                "  ffxu.log('pnames=' .. tostring(n0) .. '|' .. tostring(n9) .. '|' .. tostring(r9) .. '|' .. tostring(n60) .. '|' .. tostring(r60))\n" +
                "  local tn5 = ffxu.data.blitz_team_name(5)\n" +
                "  local tn255 = ffxu.data.blitz_team_name(255)\n" +
                "  local tn6, rt6 = ffxu.data.blitz_team_name(6)\n" +
                "  ffxu.log('tnames=' .. tostring(tn5) .. '|' .. tostring(tn255) .. '|' .. tostring(tn6) .. '|' .. tostring(rt6))\n" +
                "  local kn17 = ffxu.data.blitz_tech_name(17)\n" +
                "  local kn0, rk0 = ffxu.data.blitz_tech_name(0)\n" +
                "  local kn2, rk2 = ffxu.data.blitz_tech_name(2)\n" +
                "  ffxu.log('knames=' .. tostring(kn17) .. '|' .. tostring(kn0) .. '|' .. tostring(rk0) .. '|' .. tostring(kn2) .. '|' .. tostring(rk2))\n" +
                "  local ok1 = pcall(function() p0.level = 9 end)\n" +
                "  local ok2 = pcall(function() p0.equipped[1] = 9 end)\n" +
                "  local ok3 = pcall(function() p0.learned[1] = 9 end)\n" +
                "  local ok4 = pcall(function() t1.team = 0 end)\n" +
                "  local ok5 = pcall(function() ba.players = 1 end)\n" +
                "  ffxu.log('ro=' .. tostring(ok1) .. ',' .. tostring(ok2) .. ',' .. tostring(ok3) .. ',' .. tostring(ok4) .. ',' .. tostring(ok5))\n" +
                "end)\n", 47);

            var host = Load();
            var mod = host.Find("blitz");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Logged("blitz", "nogame=nil"), Is.True, "no game: ffxu.save.blitzball() is nil");

            _services.GameLoaded = true;
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Logged("blitz", "top=60,6,1"), Is.True);
            Assert.That(Logged("blitz", "aurochs=5,8,2,0,5,5,1,1,5"), Is.True, "the Aurochs first, Tidus level 5 with one slot");
            Assert.That(Logged("blitz", "eq=3,0,5,2,1,3"), Is.True);
            Assert.That(Logged("blitz", "wakka=12,3,3,1,17,0,31"), Is.True);
            Assert.That(Logged("blitz", "luca=0,3,50,255,5,31"), Is.True, "team 0, then the free agent with team 255");
            Assert.That(Logged("blitz", "pnames=Tidus|nil|no name for blitzball player 9: no game is loaded, or it has no such player|nil|blitzball player must be 0..59"), Is.True);
            Assert.That(Logged("blitz", "tnames=Besaid Aurochs|Free agents|nil|blitzball team must be 0..5 or 255 (free agents)"), Is.True);
            Assert.That(Logged("blitz", "knames=Jecht Shot|nil|blitzball tech must be 1..60|nil|no name for blitzball tech 2: no game is loaded, or it has no such tech"), Is.True);
            Assert.That(Logged("blitz", "ro=false,false,false,false,false"), Is.True, "every blitzball table is read-only");
        }

        [Test]
        public void Slice5CheatCallsQueueTypedEditsAnswerCallbacksAndToast()
        {
            _services.Allowed = true;
            WriteMod("nocheat",
                "local ok, err = ffxu.cheats.save_set_blitz_level(0, 7)\n" +
                "ffxu.log('nc=' .. tostring(ok) .. ':' .. tostring(err))\n", 47, cheats: false);
            WriteMod("editor47",
                "ffxu.menu.action('a1', 'A1', function()\n" +
                "  ffxu.cheats.save_set_blitz_level(0, 7, function(r)\n" +
                "    ffxu.log('cb1=' .. tostring(r.ok) .. ':' .. tostring(r.name) .. ':' .. r.level_before .. ':' .. r.level_after .. ':' .. r.slots_before .. ':' .. r.slots_after .. ':' .. tostring(r.changed))\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('a2', 'A2', function()\n" +
                "  ffxu.cheats.save_set_blitz_tech_learned(0, 3, true, function(r)\n" +
                "    ffxu.log('cb2=' .. tostring(r.ok) .. ':' .. tostring(r.name) .. ':' .. r.tech .. ':' .. tostring(r.learned_before) .. ':' .. tostring(r.learned_after) .. ':' .. tostring(r.changed) .. ':' .. #r.cleared_slots)\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('a3', 'A3', function()\n" +
                "  ffxu.cheats.save_set_blitz_equipped(0, 1, 3, function(r)\n" +
                "    ffxu.log('cb3=' .. tostring(r.ok) .. ':' .. tostring(r.name) .. ':' .. r.slot .. ':' .. r.tech_before .. ':' .. r.tech_after .. ':' .. tostring(r.changed))\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('a4', 'A4', function()\n" +
                "  ffxu.cheats.save_set_blitz_tech_learned(0, 3, false, function(r)\n" +
                "    ffxu.log('cb4=' .. tostring(r.ok) .. ':' .. tostring(r.name) .. ':' .. r.tech .. ':' .. tostring(r.learned_before) .. ':' .. tostring(r.learned_after) .. ':' .. tostring(r.cleared_slots[1]))\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('a5', 'A5', function()\n" +
                "  ffxu.cheats.save_set_blitz_equipped(0, 1, 0, function(r)\n" +
                "    ffxu.log('cb5=' .. tostring(r.ok) .. ':' .. tostring(r.name) .. ':' .. r.slot .. ':' .. r.tech_before .. ':' .. r.tech_after)\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('bad', 'Bad', function()\n" +
                "  local ok1 = pcall(ffxu.cheats.save_set_blitz_level, 60, 5)\n" +
                "  local ok2 = pcall(ffxu.cheats.save_set_blitz_level, 0, 100)\n" +
                "  local ok3 = pcall(ffxu.cheats.save_set_blitz_level, 0, 5.5)\n" +
                "  local ok4 = pcall(ffxu.cheats.save_set_blitz_tech_learned, 0, 0, true)\n" +
                "  local ok5 = pcall(ffxu.cheats.save_set_blitz_tech_learned, 0, 5, 'yes')\n" +
                "  local ok6 = pcall(ffxu.cheats.save_set_blitz_equipped, 0, 5, 1)\n" +
                "  local ok7 = pcall(ffxu.cheats.save_set_blitz_equipped, 0, 0, 61)\n" +
                "  ffxu.log('bad=' .. tostring(ok1) .. ',' .. tostring(ok2) .. ',' .. tostring(ok3) .. ',' .. tostring(ok4) .. ',' .. tostring(ok5) .. ',' .. tostring(ok6) .. ',' .. tostring(ok7))\n" +
                "end)\n", 47, cheats: true);

            var host = Load();
            var mod = host.Find("editor47");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "nocheat" && l.Text.Contains(ModHost.CheatsNotAsked)));

            var steps = new (string Action, string Request, string Answer, string Callback, string Log, string Toast)[]
            {
                ("a1", "{\"op\":\"set_blitz_level\",\"player\":0,\"level\":7}",
                    "{\"ok\":true,\"op\":\"set_blitz_level\",\"player\":0,\"level_before\":5,\"level_after\":7,\"slots_before\":1,\"slots_after\":2,\"changed\":true}",
                    "cb1=true:Tidus:5:7:1:2:true", "Tidus: level 5 → 7, 2 tech slots", "Tidus Lv 5 → 7"),
                ("a2", "{\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":3,\"learned\":true}",
                    "{\"ok\":true,\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":3,\"learned_before\":false,\"learned_after\":true,\"changed\":true,\"cleared_slots\":[]}",
                    "cb2=true:Tidus:3:false:true:true:0", "Tidus learned Venom Shot", "Tidus learned Venom Shot"),
                ("a3", "{\"op\":\"set_blitz_equipped\",\"player\":0,\"slot\":1,\"tech\":3}",
                    "{\"ok\":true,\"op\":\"set_blitz_equipped\",\"player\":0,\"slot\":1,\"tech_before\":0,\"tech_after\":3,\"changed\":true}",
                    "cb3=true:Tidus:1:0:3:true", "Tidus: equipped slot 2 ← Venom Shot", "Tidus slot 2: Venom Shot"),
                ("a4", "{\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":3,\"learned\":false}",
                    "{\"ok\":true,\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":3,\"learned_before\":true,\"learned_after\":false,\"changed\":true,\"cleared_slots\":[2]}",
                    "cb4=true:Tidus:3:true:false:2", "Tidus forgot Venom Shot", "Tidus forgot Venom Shot"),
                ("a5", "{\"op\":\"set_blitz_equipped\",\"player\":0,\"slot\":1,\"tech\":0}",
                    "{\"ok\":true,\"op\":\"set_blitz_equipped\",\"player\":0,\"slot\":1,\"tech_before\":3,\"tech_after\":0,\"changed\":true}",
                    "cb5=true:Tidus:1:3:0", "Tidus: equipped slot 2 cleared", "Tidus slot 2 cleared"),
            };
            for (int i = 0; i < steps.Length; i++)
            {
                var (action, request, answer, callback, log, toast) = steps[i];
                Assert.That(host.RunAction("editor47", action), Is.Null);
                Assert.That(_services.Applied.Count, Is.EqualTo(i + 1), action);
                Assert.That(_services.Applied[i], Is.EqualTo(request));
                Assert.That(host.PendingGrants, Is.EqualTo(1), action);
                _services.Answers[i + 1] = answer;
                host.PollCheats();
                Assert.That(host.PendingGrants, Is.EqualTo(0), action);
                Assert.That(Logged("editor47", callback), Is.True, action + " answers its callback");
                Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                    l => l.Mod == "editor47" && l.Text == "cheat save edit: " + log && !l.Error), action + " is logged");
                Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                    t => t.Mod == "editor47" && !t.Error && t.Text.Contains(toast)), action + " toasts");
            }

            // Bad arguments throw inside the pcall: nothing reaches the queue.
            Assert.That(host.RunAction("editor47", "bad"), Is.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Applied, Has.Count.EqualTo(steps.Length));
            Assert.That(Logged("editor47", "bad=false,false,false,false,false,false,false"), Is.True);

            // A native refusal (no ticket) toasts its short form and queues nothing.
            int applied = _services.Applied.Count;
            _services.ApplyRefusal = "tech 5 is not learned";
            Assert.That(host.RunAction("editor47", "a2"), Is.Null);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied));
            Assert.That(host.RefusedCheat("editor47"), Is.EqualTo("tech 5 is not learned"));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                t => t.Mod == "editor47" && t.Error && t.Text.Contains("editor47: tech 5 not learned")));

            _services.ApplyRefusal = "slot 2 is past the slot count in use (1)";
            Assert.That(host.RunAction("editor47", "a3"), Is.Null);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                t => t.Mod == "editor47" && t.Error && t.Text.Contains("editor47: slot 2 past the slot count")));

            _services.ApplyRefusal = "tech 3 is already equipped in slot 1";
            Assert.That(host.RunAction("editor47", "a3"), Is.Null);
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                t => t.Mod == "editor47" && t.Error && t.Text.Contains("editor47: tech 3 already equipped")));

            _services.ApplyRefusal = "not during a blitzball game";
            Assert.That(host.RunAction("editor47", "a1"), Is.Null);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                t => t.Mod == "editor47" && t.Error && t.Text.Contains("editor47: blitzball running")));

            // Allow cheat mods OFF: every API 47 edit is refused before any native call.
            _services.ApplyRefusal = null;
            _services.Allowed = false;
            Assert.That(host.RunAction("editor47", "a1"), Is.Null);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied));
            Assert.That(host.RefusedCheat("editor47"), Is.EqualTo(ModHost.CheatsOff));
        }

        [Test]
        public void BlitzRefusalToastsUseShortForms()
        {
            var cases = new[]
            {
                ("not during a blitzball game", "Save Editor: blitzball running"),
                ("tech 5 is not learned", "Save Editor: tech 5 not learned"),
                ("slot 2 is past the slot count in use (1)", "Save Editor: slot 2 past the slot count"),
                ("tech 3 is already equipped in slot 1", "Save Editor: tech 3 already equipped"),
            };
            foreach (var (reason, expected) in cases)
            {
                string toast = ModHost.CheatRefusalToast("Save Editor", reason);
                Assert.That(toast, Is.EqualTo(expected), reason);
                Assert.That(ModHost.ToastWidth(toast, bold: true), Is.LessThanOrEqualTo(376f), toast);
            }
        }

        [Test]
        public void BundledSaveEditorBlitzballWindowListsTeamsPlayersAndTechsAndQueuesClicks()
        {
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.BlitzJson = SampleBlitz();
            var mod = LoadBundled();
            ModMenuAction row = null;
            foreach (var a in mod.Actions) if (a.Id == "blitzball") row = a;
            Assert.That(row, Is.Not.Null, "the blitzball row");
            Assert.That(row.SectionId, Is.EqualTo("blitzball"));
            Assert.That(row.Buttons, Has.Count.EqualTo(1));
            Assert.That(row.Buttons[0].Label, Is.EqualTo("Open"));

            // Open: the Aurochs first, their players, Tidus picked, the learn view.
            Assert.That(_host.RunActionButton("save-editor", "blitzball", "blitzball"), Is.Null);
            Settle();
            Assert.That(_host.Windows, Has.Count.EqualTo(1), "the window did not open; the mod logged: " + SaveEditorLogs());
            var win = _host.Windows[0];
            Assert.That(win.Id, Is.EqualTo("save-editor-blitzball"));
            Assert.That(win.Title, Is.EqualTo("Save Editor"));
            int teamTabs = FindStrip(win, "5");
            Assert.That(teamTabs, Is.GreaterThanOrEqualTo(0), "no team tabs");
            Assert.That(win.Items[teamTabs].Tabs, Has.Count.EqualTo(7), "the six teams and the free agents");
            Assert.That(win.Items[teamTabs].Tabs[0].Label, Is.EqualTo("Besaid Aurochs"));
            Assert.That(win.Items[teamTabs].Tabs[0].Id, Is.EqualTo("5"));
            Assert.That(win.Items[teamTabs].Tabs[0].Active, Is.True);
            Assert.That(win.Items[teamTabs].Tabs[1].Label, Is.EqualTo("Luca Goers"));
            Assert.That(win.Items[teamTabs].Tabs[6].Label, Is.EqualTo("Free agents"));
            Assert.That(win.Items[teamTabs].Tabs[6].Id, Is.EqualTo("255"));

            int players = CardsById(win, "players");
            Assert.That(players, Is.GreaterThanOrEqualTo(0), "no player cards");
            Assert.That(win.Items[players].Cards, Has.Count.EqualTo(2));
            Assert.That(win.Items[players].Cards[0].Title, Is.EqualTo("Tidus"));
            Assert.That(win.Items[players].Cards[0].Badge, Is.EqualTo("Lv 5"));
            Assert.That(win.Items[players].Cards[0].Sub, Is.EqualTo("slots 1/5 · 2 learned · 1 equipped"));
            Assert.That(win.Items[players].Cards[0].Highlight, Is.True, "the first player is picked");
            Assert.That(win.Items[players].Cards[1].Title, Is.EqualTo("Wakka"));
            Assert.That(win.Items[players].Cards[1].Badge, Is.EqualTo("Lv 12"));
            Assert.That(win.Items[players].Cards[1].Sub, Is.EqualTo("slots 3/5 · 3 learned · 2 equipped"));
            Assert.That(RowValue(win, "level"), Is.EqualTo("5 (slots 1/5)"));
            Assert.That(RowValue(win, "equipped"), Is.EqualTo("Venom Shot · - · - · - · -"));

            // Learn / Forget: 60 techs by the game's names; the learned ones marked, the equipped one shows its slot.
            int cards = CardsById(win, "techs");
            Assert.That(cards, Is.GreaterThanOrEqualTo(0), "no tech cards in the Learn view");
            Assert.That(win.Items[cards].Cards, Has.Count.EqualTo(60));
            Assert.That(win.Items[cards].Cards[0].Title, Is.EqualTo("Sphere Shot"));
            Assert.That(win.Items[cards].Cards[0].Badge, Is.EqualTo("Learned"));
            Assert.That(win.Items[cards].Cards[0].Sub, Is.EqualTo("click to forget"));
            Assert.That(win.Items[cards].Cards[2].Title, Is.EqualTo("Venom Shot"));
            Assert.That(win.Items[cards].Cards[2].Badge, Is.EqualTo("Slot 1"));
            Assert.That(win.Items[cards].Cards[2].Sub, Is.EqualTo("click to forget (clears equipped slot 1)"));
            Assert.That(win.Items[cards].Cards[16].Title, Is.EqualTo("Jecht Shot"));
            Assert.That(win.Items[cards].Cards[16].Badge, Is.EqualTo("-"));
            Assert.That(win.Items[cards].Cards[16].Sub, Is.EqualTo("click to learn"));
            Assert.That(win.Items[cards].Cards[16].Muted, Is.True);
            Assert.That(win.Items[cards].Cards[59].Title, Is.EqualTo("Tech 60"));

            // Level +10 is one typed edit: 5 → 15 (3 slots from level 15).
            int applied = _services.Applied.Count;
            Click(win, "+10");
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1));
            Assert.That(_services.Applied[applied], Is.EqualTo("{\"op\":\"set_blitz_level\",\"player\":0,\"level\":15}"));
            _services.BlitzJson = SampleBlitz(level: 15, slots: 3);
            _services.Answers[applied + 1] = "{\"ok\":true,\"op\":\"set_blitz_level\",\"player\":0,\"level_before\":5,\"level_after\":15,\"slots_before\":1,\"slots_after\":3,\"changed\":true}";
            _host.PollCheats();
            Settle();
            Assert.That(RowValue(win, "level"), Is.EqualTo("15 (slots 3/5)"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                l => l.Mod == "save-editor" && l.Text == "cheat save edit: Tidus: level 5 → 15, 3 tech slots" && !l.Error));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                t => t.Mod == "save-editor" && !t.Error && t.Text == "Save Editor: Tidus Lv 5 → 15"));

            // Clicking an unlearned tech learns it.
            applied = _services.Applied.Count;
            _host.ClickCard(win, cards, 17);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1));
            Assert.That(_services.Applied[applied], Is.EqualTo("{\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":17,\"learned\":true}"));
            _services.BlitzJson = SampleBlitz(level: 15, slots: 3, learned: "1,3,17");
            _services.Answers[applied + 1] = "{\"ok\":true,\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":17,\"learned_before\":false,\"learned_after\":true,\"changed\":true,\"cleared_slots\":[]}";
            _host.PollCheats();
            Settle();
            Assert.That(win.Items[cards].Cards[16].Badge, Is.EqualTo("Learned"));
            Assert.That(win.Items[cards].Cards[16].Sub, Is.EqualTo("click to forget"));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                t => t.Mod == "save-editor" && !t.Error && t.Text == "Save Editor: Tidus learned Jecht Shot"));

            // Equipped: five slot tabs, the learned techs only; a click puts Jecht Shot in slot 1 (was Venom Shot).
            Click(win, "equipped");
            Assert.That(FindStrip(win, "s0"), Is.GreaterThanOrEqualTo(0), "no slot tabs");
            for (int s = 0; s < 5; s++) Assert.That(FindStrip(win, "s" + s), Is.GreaterThanOrEqualTo(0), "slot tab " + s);
            int equip = CardsById(win, "equip");
            Assert.That(equip, Is.GreaterThanOrEqualTo(0), "no equip cards");
            Assert.That(win.Items[equip].Cards, Has.Count.EqualTo(3), "only learned techs can be equipped");
            Assert.That(win.Items[equip].Cards[0].Title, Is.EqualTo("Sphere Shot"));
            Assert.That(win.Items[equip].Cards[0].Sub, Is.EqualTo("click to equip in slot 1"));
            Assert.That(win.Items[equip].Cards[1].Title, Is.EqualTo("Venom Shot"));
            Assert.That(win.Items[equip].Cards[1].Badge, Is.EqualTo("Here"));
            Assert.That(win.Items[equip].Cards[1].Sub, Is.EqualTo("equipped here"));
            Assert.That(win.Items[equip].Cards[2].Title, Is.EqualTo("Jecht Shot"));

            applied = _services.Applied.Count;
            _host.ClickCard(win, equip, 3);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1));
            Assert.That(_services.Applied[applied], Is.EqualTo("{\"op\":\"set_blitz_equipped\",\"player\":0,\"slot\":0,\"tech\":17}"));
            _services.BlitzJson = SampleBlitz(level: 15, slots: 3, equipped: "17,0,0,0,0", learned: "1,3,17");
            _services.Answers[applied + 1] = "{\"ok\":true,\"op\":\"set_blitz_equipped\",\"player\":0,\"slot\":0,\"tech_before\":3,\"tech_after\":17,\"changed\":true}";
            _host.PollCheats();
            Settle();
            Assert.That(RowValue(win, "equipped"), Is.EqualTo("Jecht Shot · - · - · - · -"));
            Assert.That(win.Items[FindStrip(win, "s0")].Tabs[0].Label, Is.EqualTo("1: Jecht Shot"));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                t => t.Mod == "save-editor" && !t.Error && t.Text == "Save Editor: Tidus slot 1: Jecht Shot"));

            // Clear Slot 1: one click on its button empties the slot.
            int clear = ButtonIndex(win, "Clear Slot 1");
            Assert.That(clear, Is.GreaterThanOrEqualTo(0), "no Clear Slot 1 button");
            applied = _services.Applied.Count;
            _host.Click(win, clear);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1));
            Assert.That(_services.Applied[applied], Is.EqualTo("{\"op\":\"set_blitz_equipped\",\"player\":0,\"slot\":0,\"tech\":0}"));
            _services.BlitzJson = SampleBlitz(level: 15, slots: 3, equipped: "0,0,0,0,0", learned: "1,3,17");
            _services.Answers[applied + 1] = "{\"ok\":true,\"op\":\"set_blitz_equipped\",\"player\":0,\"slot\":0,\"tech_before\":17,\"tech_after\":0,\"changed\":true}";
            _host.PollCheats();
            Settle();
            Assert.That(RowValue(win, "equipped"), Is.EqualTo("- · - · - · - · -"));
            Assert.That(ButtonIndex(win, "Clear Slot 1"), Is.EqualTo(-1), "an empty slot has no Clear button");

            // Forgetting an equipped tech is one click in Learn / Forget; the native side clears its equipped slots.
            Click(win, "learn");
            cards = CardsById(win, "techs");
            applied = _services.Applied.Count;
            _host.ClickCard(win, cards, 3);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1));
            Assert.That(_services.Applied[applied], Is.EqualTo("{\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":3,\"learned\":false}"));
            _services.BlitzJson = SampleBlitz(level: 15, slots: 3, equipped: "0,0,0,0,0", learned: "1,17");
            _services.Answers[applied + 1] = "{\"ok\":true,\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":3,\"learned_before\":true,\"learned_after\":false,\"changed\":true,\"cleared_slots\":[1]}";
            _host.PollCheats();
            Settle();
            Assert.That(win.Items[cards].Cards[2].Badge, Is.EqualTo("-"));
            Assert.That(win.Items[cards].Cards[2].Sub, Is.EqualTo("click to learn"));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                t => t.Mod == "save-editor" && !t.Error && t.Text == "Save Editor: Tidus forgot Venom Shot"));

            // Other teams: Luca's player, then the free agents (team 255).
            Click(win, "0");
            int teamStrip = FindStrip(win, "0");
            bool lucaActive = false;
            foreach (var t in win.Items[teamStrip].Tabs) if (t.Id == "0") lucaActive = t.Active;
            Assert.That(lucaActive, Is.True, "team tab 0 is active after the click");
            players = CardsById(win, "players");
            Assert.That(win.Items[players].Cards, Has.Count.EqualTo(1));
            Assert.That(win.Items[players].Cards[0].Title, Is.EqualTo("Player 3"));
            Assert.That(win.Items[players].Cards[0].Badge, Is.EqualTo("Lv 7"));
            Assert.That(RowValue(win, "equipped"), Is.EqualTo("- · - · - · - · -"));
            Click(win, "255");
            players = CardsById(win, "players");
            Assert.That(win.Items[players].Cards, Has.Count.EqualTo(1));
            Assert.That(win.Items[players].Cards[0].Title, Is.EqualTo("Player 50"));
            Assert.That(win.Items[players].Cards[0].Badge, Is.EqualTo("Lv 30"));
            Assert.That(RowValue(win, "equipped"), Is.EqualTo("Wither Shot · - · - · - · -"));

            // A slot past the count in use (Luca's player: 2 slots, slot 5): no equip cards, no Clear button.
            Click(win, "0");
            Click(win, "equipped");
            Click(win, "s4");
            Assert.That(CardsById(win, "equip"), Is.EqualTo(-1), "no equip cards past the slot count");
            Assert.That(_services.Logged, Has.None.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "save-editor" && l.Error), "the window logged an error: " + SaveEditorLogs());

            // Close hides the window.
            int close = ButtonIndex(win, "Close");
            Assert.That(close, Is.GreaterThanOrEqualTo(0));
            _host.Click(win, close);
            Assert.That(_host.Windows, Is.Empty);
            Assert.That(mod.Running, Is.True, mod.Error);
        }

        /// <summary>
        /// Review B518: a redraw is a task that starts next frame, so the cards on screen are the old ones until it runs.
        /// A click on them must act on the player and slot they were drawn for, not on what was picked since: Tidus's
        /// "Jecht Shot: click to learn" card, clicked just after picking Wakka (who knows and wears it), must not make
        /// Wakka forget it.
        /// </summary>
        [Test]
        public void BlitzballClicksBeforeARedrawActOnTheDrawnPlayerAndSlot()
        {
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.BlitzJson = SampleBlitz(level: 15, slots: 3);
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "blitzball", "blitzball"), Is.Null);
            Settle();
            var win = _host.Windows[0];
            int players = CardsById(win, "players");
            int techs = CardsById(win, "techs");
            Assert.That(win.Items[techs].Cards[16].Sub, Is.EqualTo("click to learn"), "Tidus's Jecht Shot card");

            // Learn view: pick Wakka, then click Tidus's still-shown card.
            _host.ClickCard(win, players, 2);
            int applied = _services.Applied.Count;
            _host.ClickCard(win, techs, 17);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1));
            Assert.That(_services.Applied[applied], Is.EqualTo("{\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":17,\"learned\":true}"),
                "the card was drawn for Tidus and said 'click to learn'");
            _services.Answers[applied + 1] = "{\"ok\":true,\"op\":\"set_blitz_tech_learned\",\"player\":0,\"tech\":17,\"learned_before\":false,\"learned_after\":true,\"changed\":true,\"cleared_slots\":[]}";
            _host.PollCheats();
            Settle();
            Assert.That(win.Items[CardsById(win, "players")].Cards[1].Highlight, Is.True, "Wakka is shown now");

            // Equipped view (Wakka, slot 1): pick slot 2, then click the still-shown "click to equip in slot 1" card.
            Click(win, "equipped");
            int equip = CardsById(win, "equip");
            Assert.That(win.Items[equip].Cards[2].Sub, Is.EqualTo("click to equip in slot 1"), "Wakka's tech 31 card");
            _host.ClickTab(win, FindStrip(win, "s1"), "s1");
            applied = _services.Applied.Count;
            _host.ClickCard(win, equip, 3);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1));
            Assert.That(_services.Applied[applied], Is.EqualTo("{\"op\":\"set_blitz_equipped\",\"player\":2,\"slot\":0,\"tech\":31}"),
                "the card was drawn for slot 1");
            _services.Answers[applied + 1] = "{\"ok\":true,\"op\":\"set_blitz_equipped\",\"player\":2,\"slot\":0,\"tech_before\":1,\"tech_after\":31,\"changed\":true}";
            _host.PollCheats();
            Settle();

            // Level steps: pick Tidus, then click +1 under Wakka's still-shown level row (12).
            _host.ClickCard(win, CardsById(win, "players"), 1);
            applied = _services.Applied.Count;
            _host.ClickTab(win, FindStrip(win, "+1"), "+1");
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1));
            Assert.That(_services.Applied[applied], Is.EqualTo("{\"op\":\"set_blitz_level\",\"player\":2,\"level\":13}"),
                "the level row was drawn for Wakka");
            Assert.That(_services.Logged, Has.None.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "save-editor" && l.Error), SaveEditorLogs());
        }

        // ---- helpers ------------------------------------------------------------------------------------------------

        private string SaveEditorLogs()
        {
            var lines = new List<string>();
            foreach (var l in _services.Logged) if (l.Mod == "save-editor") lines.Add((l.Error ? "ERROR " : "") + l.Text);
            return string.Join(" | ", lines);
        }

        private bool Logged(string mod, string text) => _services.Logged.Exists(l => l.Mod == mod && l.Text == text);

        private void Settle()
        {
            for (int i = 0; i < 12; i++)
            {
                _host.ResumeTasks();
                _host.Fire(ModEvent.Update);
            }
        }

        private void Click(ModWindow win, string tabId)
        {
            int strip = FindStrip(win, tabId);
            Assert.That(strip, Is.GreaterThanOrEqualTo(0), "no tab '" + tabId + "' in the window");
            _host.ClickTab(win, strip, tabId);
            Settle();
        }

        private static int FindStrip(ModWindow win, string tabId)
        {
            for (int i = 0; i < win.Count; i++)
            {
                if (win.Items[i].Kind != ModItemKind.Tabs) continue;
                foreach (var t in win.Items[i].Tabs) if (t.Id == tabId) return i;
            }
            return -1;
        }

        private static int CardsById(ModWindow win, string id)
        {
            for (int i = 0; i < win.Count; i++)
                if (win.Items[i].Kind == ModItemKind.Cards && win.Items[i].Id == id) return i;
            return -1;
        }

        private static int ButtonIndex(ModWindow win, string label)
        {
            for (int i = 0; i < win.Count; i++)
                if (win.Items[i].Kind == ModItemKind.Button && win.Items[i].Text == label) return i;
            return -1;
        }

        private static string RowValue(ModWindow win, string id)
        {
            for (int i = 0; i < win.Count; i++)
                if (win.Items[i].Kind == ModItemKind.Row && win.Items[i].Id == id) return win.Items[i].Value;
            return null;
        }

        private void WriteMod(string id, string lua, int api, bool cheats = false)
        {
            string dir = Path.Combine(_root, id);
            Directory.CreateDirectory(dir);
            string toml = $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = {api}\n" + (cheats ? "cheats = true\n" : "");
            File.WriteAllText(Path.Combine(dir, "mod.toml"), toml);
            File.WriteAllText(Path.Combine(dir, "main.lua"), lua);
        }

        private ModHost Load()
        {
            _host = new ModHost(_services, new ModState());
            _host.LoadAll(_root);
            return _host;
        }

        /// <summary>The bundled Save Editor, switched on, as a file mod.</summary>
        private ModHost.Mod LoadBundled()
        {
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods", "save-editor");
            string tomlText = File.ReadAllText(Path.Combine(bundledDir, "mod.toml"));
            var manifest = ModManifest.Parse(tomlText, "save-editor", out string err);
            Assert.That(manifest, Is.Not.Null, err);
            Assert.That(manifest.Api, Is.EqualTo(47), "the bundled Save Editor asks for API 47");
            Assert.That(manifest.Cheats, Is.True);
            string tempDir = Path.Combine(_root, "save-editor");
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "mod.toml"), tomlText.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(bundledDir, "main.lua"), Path.Combine(tempDir, "main.lua"));
            var host = Load();
            var mod = host.Find("save-editor");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return mod;
        }
    }
}
