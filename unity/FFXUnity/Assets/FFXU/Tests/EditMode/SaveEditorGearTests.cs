// FFXU (lane B499, save-editor-3): EditMode tests for mod API 43: ffxu.save.gear (read-only), the three gear edits
// ffxu.cheats.save_set_gear_ability / save_clear_gear_ability / save_set_gear_slots (the typed queue, answers,
// toasts, bad arguments, cheats off), and the bundled save-editor mod's Equipment & Auto-Abilities section and
// window. The fixture is SaveEditorTests' fake save services.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class SaveEditorGearTests
    {
        private string _root;
        private SaveEditorTests.FakeSaveServices _services;
        private GameObject _uiHost;
        private PauseView _pauseView;
        private ModHost _host;

        // Two pieces: Tidus's equipped weapon (slot 0, 2 slots, one ability) and a spare armour piece (slot 1).
        private const string SampleGearJson =
            "{\"ok\":true,\"op\":\"gear\",\"capacity\":200,\"used\":2,\"gear\":[" +
            "{\"slot\":0,\"name\":17,\"name_record\":17,\"owner\":0,\"armor\":false,\"flags\":0,\"equipped_by\":0," +
            "\"slots\":2,\"used\":1,\"abilities\":[32768,0,255,255]}," +
            "{\"slot\":1,\"name\":5,\"name_record\":262149,\"owner\":1,\"armor\":true,\"flags\":0,\"equipped_by\":null," +
            "\"slots\":4,\"used\":0,\"abilities\":[32769,0,255,255]}]," +
            "\"valid_ability_ids\":{\"weapon\":[32768,32769],\"armor\":[32769,32770]}}";

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-save-editor-gear-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _services = new SaveEditorTests.FakeSaveServices();
        }

        [TearDown]
        public void TearDown()
        {
            _pauseView?.Dispose();
            _pauseView = null;
            if (_uiHost != null) UnityEngine.Object.DestroyImmediate(_uiHost);
            ModActions.ResetForTest();
            ModLogBook.ResetForTest();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void Api43IsGatedAndOlderModsDoNotSeeTheGear()
        {
            WriteMod("old42",
                "ffxu.log('old=' .. type(ffxu.save.gear) .. ',' .. type(ffxu.cheats.save_set_gear_ability) .. ','\n" +
                "  .. type(ffxu.cheats.save_clear_gear_ability) .. ',' .. type(ffxu.cheats.save_set_gear_slots))\n", 42, cheats: true);
            WriteMod("new43",
                "ffxu.log('new=' .. type(ffxu.save.gear) .. ',' .. type(ffxu.cheats.save_set_gear_ability) .. ','\n" +
                "  .. type(ffxu.cheats.save_clear_gear_ability) .. ',' .. type(ffxu.cheats.save_set_gear_slots))\n", 43, cheats: true);
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(43));

            var host = Load();
            foreach (string id in new[] { "old42", "new43" })
            {
                var mod = host.Find(id);
                Assert.That(mod, Is.Not.Null);
                Assert.That(mod.Running, Is.True, mod.Error);
            }
            Assert.That(Logged("old42", "old=nil,nil,nil,nil"), Is.True);
            Assert.That(Logged("new43", "new=function,function,function,function"), Is.True);
        }

        [Test]
        public void GearTableIsNilWithoutGameAndReadOnlyWhenLoaded()
        {
            _services.GameLoaded = false;
            WriteMod("reader",
                "ffxu.log('nogame=' .. tostring(ffxu.save.gear()))\n" +
                "ffxu.on('map_loaded', function()\n" +
                "  local g = ffxu.save.gear()\n" +
                "  if g == nil then\n" +
                "    ffxu.log('empty=' .. tostring(g))\n" +
                "    return\n" +
                "  end\n" +
                "  ffxu.log('gear=' .. g.capacity .. ',' .. g.used .. ',' .. #g.gear .. ','\n" +
                "    .. g.gear[1].slot .. ',' .. g.gear[1].name_record .. ',' .. tostring(g.gear[1].equipped_by) .. ','\n" +
                "    .. tostring(g.gear[2].equipped_by) .. ',' .. g.gear[1].slots .. ',' .. g.gear[1].used .. ','\n" +
                "    .. g.gear[1].abilities[1] .. ',' .. g.gear[1].abilities[2] .. ',' .. g.gear[2].abilities[1] .. ','\n" +
                "    .. #g.valid_ability_ids.weapon .. ',' .. #g.valid_ability_ids.armor .. ',' .. g.valid_ability_ids.weapon[2])\n" +
                "  ffxu.log('names=' .. g.ability_names[32768] .. ',' .. g.ability_names[32769] .. ',' .. g.ability_names[32770])\n" +
                "  local ok1 = pcall(function() g.gear[1].slots = 4 end)\n" +
                "  local ok2 = pcall(function() g.gear[1].abilities[1] = 2 end)\n" +
                "  local ok3 = pcall(function() g.valid_ability_ids.weapon[1] = 2 end)\n" +
                "  ffxu.log('ro=' .. tostring(ok1) .. ',' .. tostring(ok2) .. ',' .. tostring(ok3))\n" +
                "  local b1 = pcall(function() return g.gear[9].slot end)\n" +
                "  local b2 = pcall(function() return g.gear[1].abilities[9].word end)\n" +
                "  local b3 = pcall(function() return g.ability_names[9].x end)\n" +
                "  local b4 = pcall(function() return g.gear[0].slot end)\n" +
                "  ffxu.log('badread=' .. tostring(b1) .. ',' .. tostring(b2) .. ',' .. tostring(b3) .. ',' .. tostring(b4))\n" +
                "end)\n", 43);

            var host = Load();
            var mod = host.Find("reader");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Logged("reader", "nogame=nil"), Is.True);

            _services.GameLoaded = true;
            _services.GearJson = SampleGearJson;
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Logged("reader",
                "gear=200,2,2,0,17,0,nil,2,1,32768,0,32769,2,2,32769"), Is.True);
            Assert.That(Logged("reader", "ro=false,false,false"), Is.True);
            Assert.That(Logged("reader", "names=Cmd-8000,Cmd-8001,Cmd-8002"), Is.True);
            Assert.That(Logged("reader",
                "badread=false,false,false,false"), Is.True,
                "reading a field off an out-of-range row, ability word or name errors instead of crashing");
        }

        [Test]
        public void GearEditsQueueTypedRequestsAndTheirAnswersToast()
        {
            _services.Allowed = true;
            WriteMod("editor43",
                "local r1, r2, r3 = nil, nil, nil\n" +
                "ffxu.menu.action('a1', 'set', function()\n" +
                "  local ok = ffxu.cheats.save_set_gear_ability(0, 2, 32769, function(r) r1 = tostring(r.ok) .. ':' .. r.ability_before .. ':' .. r.ability_after .. ':' .. tostring(r.rebuilt[1]) ffxu.log('cb1=' .. r1) end)\n" +
                "  ffxu.log('q1=' .. tostring(ok))\n" +
                "end)\n" +
                "ffxu.menu.action('a2', 'clear', function()\n" +
                "  local ok = ffxu.cheats.save_clear_gear_ability(1, 1, function(r) r2 = tostring(r.ok) .. ':' .. r.ability_before .. ':' .. tostring(r.changed) ffxu.log('cb2=' .. r2) end)\n" +
                "  ffxu.log('q2=' .. tostring(ok))\n" +
                "end)\n" +
                "ffxu.menu.action('a3', 'slots', function()\n" +
                "  local ok = ffxu.cheats.save_set_gear_slots(1, 2, function(r) r3 = tostring(r.ok) .. ':' .. r.slots_before .. ':' .. r.slots_after ffxu.log('cb3=' .. r3) end)\n" +
                "  ffxu.log('q3=' .. tostring(ok))\n" +
                "end)\n" +
                "ffxu.menu.action('bad', 'bad', function()\n" +
                "  local ok1, e1 = pcall(ffxu.cheats.save_set_gear_ability, 200, 1, 32769)\n" +
                "  local ok2, e2 = pcall(ffxu.cheats.save_set_gear_ability, 0, 5, 32769)\n" +
                "  local ok3, e3 = pcall(ffxu.cheats.save_set_gear_ability, 0, 1, 32767)\n" +
                "  local ok4, e4 = pcall(ffxu.cheats.save_set_gear_slots, 1, 0)\n" +
                "  ffxu.log('bad=' .. tostring(ok1) .. ',' .. tostring(ok2) .. ',' .. tostring(ok3) .. ',' .. tostring(ok4)\n" +
                "    .. ':' .. tostring(e1):gsub('.*argument 1 must be.*', 'slot') .. ',' .. tostring(e2):gsub('.*argument 2 must be.*', 'index')\n" +
                "    .. ',' .. tostring(e3):gsub('.*argument 3 must be.*', 'ability') .. ',' .. tostring(e4):gsub('.*argument 2 must be.*', 'slots'))\n" +
                "end)\n", 43, cheats: true);

            var host = Load();
            var mod = host.Find("editor43");
            Assert.That(mod.Running, Is.True, mod.Error);

            Assert.That(host.RunAction("editor43", "a1"), Is.Null);
            Assert.That(_services.Applied, Is.EqualTo(new List<string> { "{\"op\":\"set_gear_ability\",\"slot\":0,\"index\":2,\"ability\":32769}" }));
            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_gear_ability\",\"slot\":0,\"name\":17,\"name_record\":17,\"armor\":false,\"index\":2," +
                "\"ability_before\":0,\"ability_after\":32769,\"changed\":true,\"slots\":2,\"used\":2,\"abilities\":[32768,32769,255,255]," +
                "\"equipped_by\":0,\"wearers\":[0],\"rebuilt\":[0]}";
            host.PollCheats();
            Assert.That(host.PendingGrants, Is.EqualTo(0));
            Assert.That(Logged("editor43", "q1=true"), Is.True);
            Assert.That(Logged("editor43", "cb1=true:0:32769:0"), Is.True, "the callback sees before, after and the rebuilt wearers");
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t =>
                t.Mod == "editor43" && !t.Error && t.Text.Contains("equipment 0: Cmd-8001 set")), "the toast names the piece and the ability");

            Assert.That(host.RunAction("editor43", "a2"), Is.Null);
            Assert.That(_services.Applied[1], Is.EqualTo("{\"op\":\"clear_gear_ability\",\"slot\":1,\"index\":1}"));
            _services.Answers[2] = "{\"ok\":true,\"op\":\"clear_gear_ability\",\"slot\":1,\"name\":5,\"name_record\":262149,\"armor\":true,\"index\":1," +
                "\"ability_before\":32769,\"ability_after\":255,\"changed\":true,\"slots\":4,\"used\":0,\"abilities\":[255,0,255,255]," +
                "\"equipped_by\":null,\"wearers\":[],\"rebuilt\":[]}";
            host.PollCheats();
            Assert.That(Logged("editor43", "cb2=true:32769:true"), Is.True);
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t =>
                t.Mod == "editor43" && !t.Error && t.Text.Contains("equipment 1: ability slot 1 cleared")));

            Assert.That(host.RunAction("editor43", "a3"), Is.Null);
            Assert.That(_services.Applied[2], Is.EqualTo("{\"op\":\"set_gear_slots\",\"slot\":1,\"slots\":2}"));
            _services.Answers[3] = "{\"ok\":true,\"op\":\"set_gear_slots\",\"slot\":1,\"name\":5,\"name_record\":262149,\"armor\":true," +
                "\"slots_before\":4,\"slots_after\":2,\"used\":0,\"changed\":true,\"abilities\":[255,0,255,255]," +
                "\"equipped_by\":null,\"wearers\":[],\"rebuilt\":[]}";
            host.PollCheats();
            Assert.That(Logged("editor43", "cb3=true:4:2"), Is.True);
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t =>
                t.Mod == "editor43" && !t.Error && t.Text.Contains("equipment 1: 2 ability slots")));

            // Bad arguments throw inside the pcall: nothing reaches the queue.
            Assert.That(host.RunAction("editor43", "bad"), Is.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Applied, Has.Count.EqualTo(3));
            Assert.That(Logged("editor43", "bad=false,false,false,false:slot,index,ability,slots"), Is.True);
        }

        [Test]
        public void GearEditsStayBehindTheCheatGate()
        {
            WriteMod("nocheat", "local ok, err = ffxu.cheats.save_set_gear_ability(0, 1, 32768)\nffxu.log('nc=' .. tostring(ok) .. ':' .. tostring(err))\n", 43, cheats: false);
            WriteMod("off", "local ok, err = ffxu.cheats.save_set_gear_ability(0, 1, 32768)\nffxu.log('off=' .. tostring(ok) .. ':' .. tostring(err))\n", 43, cheats: true);
            _services.Allowed = false;

            var host = Load();
            var noCheat = host.Find("nocheat");
            Assert.That(noCheat.Running, Is.True, noCheat.Error);
            Assert.That(Logged("nocheat", "nc=false:" + ModHost.CheatsNotAsked), Is.True);

            var off = host.Find("off");
            Assert.That(off.Running, Is.True, off.Error);
            Assert.That(Logged("off", "off=false:" + ModHost.CheatsOff), Is.True);
            Assert.That(_services.Applied, Is.Empty, "nothing reached the queue");
        }

        [Test]
        public void NativeGearRefusalsToastTheirShortForms()
        {
            _services.Allowed = true;
            WriteMod("refused", "ffxu.menu.action('set', 'set', function()\n" +
                "  local ok = ffxu.cheats.save_set_gear_ability(3, 1, 32769, function(r) ffxu.log('cb=' .. tostring(r.ok)) end)\n" +
                "  ffxu.log('q=' .. tostring(ok))\n" +
                "end)\n", 43, cheats: true);
            var host = Load();
            var mod = host.Find("refused");
            Assert.That(mod.Running, Is.True, mod.Error);

            Assert.That(host.RunAction("refused", "set"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(1));
            _services.Answers[1] = "{\"ok\":false,\"op\":\"set_gear_ability\",\"error\":\"ability 0x8001 is not an armor auto-ability\"}";
            host.PollCheats();
            Assert.That(Logged("refused", "q=true"), Is.True);
            Assert.That(Logged("refused", "cb=false"), Is.True, "the callback sees the refusal");
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t =>
                t.Mod == "refused" && t.Error && t.Text.Contains("not an armor ability")), "the toast says the rule short");

            Assert.That(host.RunAction("refused", "set"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(2));
            _services.Answers[2] = "{\"ok\":false,\"op\":\"set_gear_slots\",\"error\":\"the gear has 2 auto-abilities; its slot count cannot be fewer\"}";
            host.PollCheats();
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t =>
                t.Mod == "refused" && t.Error && t.Text.Contains("too many abilities")));

            Assert.That(host.RunAction("refused", "set"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(3));
            _services.Answers[3] = "{\"ok\":false,\"op\":\"set_gear_ability\",\"error\":\"ability index 5 is beyond the gear's 2 ability slot(s)\"}";
            host.PollCheats();
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t =>
                t.Mod == "refused" && t.Error && t.Text.Contains("no such ability slot")));

            // Review (B499): the two rules the review added say themselves short too.
            Assert.That(host.RunAction("refused", "set"), Is.Null);
            _services.Answers[4] = "{\"ok\":false,\"op\":\"set_gear_ability\",\"error\":\"ability 0x8001 is already in ability slot 1\"}";
            host.PollCheats();
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t =>
                t.Mod == "refused" && t.Error && t.Text.Contains("already on the piece")));
            Assert.That(host.RunAction("refused", "set"), Is.Null);
            _services.Answers[5] = "{\"ok\":false,\"op\":\"set_gear_slots\",\"error\":\"ability slot 3 holds an auto-ability; its slot count cannot be fewer\"}";
            host.PollCheats();
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t =>
                t.Mod == "refused" && t.Error && t.Text.Contains("ability past that count")));
        }

        [Test]
        public void BundledGearSectionStaysLockedWhileCheatModsAreOff()
        {
            var mod = LoadBundled();
            _uiHost = new GameObject("SaveEditorGearViewTest");
            var ui = _uiHost.AddComponent<Ui>();
            _pauseView = new PauseView(new VisualElement(), ui);
            PublishFromMod(mod, cheatsAllowed: false);
            _pauseView.OpenForTest();
            _pauseView.TickOpen(null, false);
            _pauseView.SelectHome(PauseView.HomeRow.Mods);
            var page = _pauseView.ModsViewForTest;
            Assert.That(page.IsSectionLocked("gear"), Is.True);
            Assert.That(page.IsSectionCollapsed("gear"), Is.True);
            PublishFromMod(mod, cheatsAllowed: true);
            page.Tick();
            Assert.That(page.IsSectionLocked("gear"), Is.False);
            Assert.That(page.IsSectionCollapsed("gear"), Is.False);
            int row = -1;
            for (int i = 0; i < page.RowCount; i++)
                if (page.RowText(i).Contains("Equipment")) row = i;
            Assert.That(row, Is.GreaterThanOrEqualTo(0), "the gear row is on the Mods page once cheat mods are on");
        }

        [Test]
        public void BundledGearWindowDrawsBothViewsAndQueuesWhatIsClicked()
        {
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.GearJson = SampleGearJson;
            var mod = LoadBundled();
            ModMenuAction row = null;
            foreach (var a in mod.Actions) if (a.Id == "gear") row = a;
            Assert.That(row, Is.Not.Null, "the gear row");
            Assert.That(row.SectionId, Is.EqualTo("gear"));

            // The list: one card per piece, the ability by its game name (the fake's Cmd- form), worn marked.
            Assert.That(_host.RunActionButton("save-editor", "gear", "gear"), Is.Null);
            Settle();
            Assert.That(_host.Windows, Has.Count.EqualTo(1), "the window did not open; the mod logged: " + SaveEditorLogs());
            var win = _host.Windows[0];
            Assert.That(win.Title, Is.EqualTo("Save Editor"));
            int cards = CardsIndex(win);
            Assert.That(cards, Is.GreaterThanOrEqualTo(0), "no cards in the list view");
            Assert.That(win.Items[cards].Cards, Has.Count.EqualTo(2));
            Assert.That(win.Items[cards].Cards[0].Badge, Is.EqualTo("Weapon"));
            Assert.That(win.Items[cards].Cards[0].Title, Is.EqualTo("equipment 0"), "the fake has no game text, so the fallback name stands");
            Assert.That(win.Items[cards].Cards[0].Sub, Does.Contain("Cmd-8000").And.Contain("1/2").And.Contain("worn by Tidus"));
            Assert.That(win.Items[cards].Cards[1].Badge, Is.EqualTo("Armour"));

            // The edit view: slot strips, the current word, the valid abilities as cards.
            // ClickCard's row is the 1-based Lua row the mod's on_select receives (ModHost.Api28).
            _host.ClickCard(win, cards, 1);
            Settle();
            Assert.That(FindStrip(win, "1"), Is.GreaterThanOrEqualTo(0), "the ability-slot strips");
            Assert.That(FindStrip(win, "2"), Is.GreaterThanOrEqualTo(0));
            cards = CardsIndex(win);
            Assert.That(cards, Is.GreaterThanOrEqualTo(0), "no cards in the edit view");
            Assert.That(win.Items[cards].Cards, Has.Count.EqualTo(2), "the weapon's valid abilities");
            Assert.That(win.Items[cards].Cards[0].Badge, Is.EqualTo("In slot"), "the word already in slot 1 is marked");
            Assert.That(win.Items[cards].Cards[1].Title, Is.EqualTo("Cmd-8001"));

            // Clicking a card asks for one typed set; the answer redraws from the save block.
            _host.ClickCard(win, cards, 2);
            Assert.That(_services.Applied, Is.EqualTo(new List<string> { "{\"op\":\"set_gear_ability\",\"slot\":0,\"index\":1,\"ability\":32769}" }));
            _services.GearJson = SampleGearJson.Replace("\"abilities\":[32768,0,255,255]", "\"abilities\":[32769,0,255,255]");
            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_gear_ability\",\"slot\":0,\"name\":17,\"name_record\":17,\"armor\":false,\"index\":1," +
                "\"ability_before\":32768,\"ability_after\":32769,\"changed\":true,\"slots\":2,\"used\":1,\"abilities\":[32769,0,255,255]," +
                "\"equipped_by\":0,\"wearers\":[0],\"rebuilt\":[0]}";
            _host.PollCheats();
            Settle();
            Assert.That(win.Items[cards].Cards[1].Badge, Is.EqualTo("In slot"), "the answer's redraw marks the new word");

            // Slot 2 strip: its current word is empty; the clear button asks one typed clear.
            Click(win, "2");
            int clear = -1;
            for (int i = 0; i < win.Items.Count; i++)
                if (win.Items[i].Kind == ModItemKind.Button && win.Items[i].Text != null && win.Items[i].Text.Contains("Clear")) clear = i;
            Assert.That(clear, Is.GreaterThanOrEqualTo(0), "the clear button");
            int before = _services.Applied.Count;
            _host.Click(win, clear);
            Assert.That(_services.Applied.Count, Is.EqualTo(before + 1));
            Assert.That(_services.Applied[before], Is.EqualTo("{\"op\":\"clear_gear_ability\",\"slot\":0,\"index\":2}"));
            // The window takes one edit at a time (gear_edit's guard): answer the clear before the next click.
            _services.Answers[2] = "{\"ok\":true,\"op\":\"clear_gear_ability\",\"slot\":0,\"name_record\":17,\"armor\":false,\"index\":2," +
                "\"ability_before\":0,\"ability_after\":255,\"changed\":true,\"slots\":2,\"used\":1,\"abilities\":[32769,0,255,255]," +
                "\"equipped_by\":0,\"wearers\":[],\"rebuilt\":[]}";
            _host.PollCheats();
            Settle();

            // The slot-count strip asks one typed set; a count below the abilities present is the native side's refusal.
            before = _services.Applied.Count;
            Click(win, "4");
            Assert.That(_services.Applied.Count, Is.EqualTo(before + 1));
            Assert.That(_services.Applied[before], Is.EqualTo("{\"op\":\"set_gear_slots\",\"slot\":0,\"slots\":4}"));

            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Logged, Has.None.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "save-editor" && l.Error), "the window logged an error");
        }

        [Test]
        public void GearClicksBeforeARedrawActOnTheDrawnSlot()
        {
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.GearJson = SampleGearJson;
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "gear", "gear"), Is.Null);
            Settle();
            var win = _host.Windows[0];
            _host.ClickCard(win, CardsIndex(win), 1); // the weapon (slot 0): edit view, ability slot 1 drawn
            Settle();

            // The clear button: pick ability slot 2 — its on_click sets the live index and queues the redraw as a
            // next-frame task, so the window still shows slot 1's button when the stale press lands — then click it.
            _host.ClickTab(win, FindStrip(win, "2"), "2");
            int clear = -1;
            for (int i = 0; i < win.Items.Count; i++)
                if (win.Items[i].Kind == ModItemKind.Button && win.Items[i].Text != null && win.Items[i].Text.Contains("Clear")) clear = i;
            Assert.That(clear, Is.GreaterThanOrEqualTo(0), "the clear button");
            _host.Click(win, clear);
            Assert.That(_services.Applied.Count, Is.EqualTo(1));
            Assert.That(_services.Applied[0], Is.EqualTo("{\"op\":\"clear_gear_ability\",\"slot\":0,\"index\":1}"),
                "the clear button was drawn for ability slot 1");
            _services.Answers[1] = "{\"ok\":true,\"op\":\"clear_gear_ability\",\"slot\":0,\"name_record\":17,\"armor\":false,\"index\":1," +
                "\"ability_before\":32768,\"ability_after\":255,\"changed\":true,\"slots\":2,\"used\":1,\"abilities\":[0,0,255,255]," +
                "\"equipped_by\":0,\"wearers\":[],\"rebuilt\":[]}";
            _host.PollCheats();
            Settle();

            // The ability cards: the redraw above showed slot 2 (the live index); pick slot 1, then click the
            // still-shown slot-2 card — it must edit slot 2, the slot its cards were drawn for.
            int cards = CardsIndex(win);
            Assert.That(win.Items[cards].Cards[0].Badge, Does.Not.EqualTo("In slot"), "slot 2 is empty, so no card is marked");
            _host.ClickTab(win, FindStrip(win, "1"), "1");
            int applied = _services.Applied.Count;
            _host.ClickCard(win, cards, 1);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1));
            Assert.That(_services.Applied[applied], Is.EqualTo("{\"op\":\"set_gear_ability\",\"slot\":0,\"index\":2,\"ability\":32768}"),
                "the card was drawn for ability slot 2");
            Assert.That(_services.Logged, Has.None.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "save-editor" && l.Error), SaveEditorLogs());
        }

        [Test]
        public void GearListNamesEveryAbilityPresentEvenAfterAHole()
        {
            // Review (B499): a Clear writes 0x00ff in place, so a piece can hold [empty, X]; the list must name X,
            // not read the first `used` words (which would show the empty word and drop X).
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.GearJson = SampleGearJson.Replace("\"abilities\":[32768,0,255,255]", "\"abilities\":[255,32769,255,255]");
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "gear", "gear"), Is.Null);
            Settle();
            var win = _host.Windows[0];
            int cards = CardsIndex(win);
            Assert.That(win.Items[cards].Cards[0].Sub, Does.Contain("Cmd-8001").And.Not.Contain("no auto-abilities"),
                "ability slot 2's word is named although slot 1 is empty");
        }

        [Test]
        public void OpeningAnotherPieceStartsAtItsFirstAbilitySlot()
        {
            // Review (B499): the drawn ability slot is the window's; a slot picked on one piece must not carry to
            // a piece with fewer slots (the edit view would show and act on a slot the piece does not have).
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.GearJson = SampleGearJson;
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "gear", "gear"), Is.Null);
            Settle();
            var win = _host.Windows[0];
            _host.ClickCard(win, CardsIndex(win), 2); // the armour (slot 1): 4 ability slots
            Settle();
            Click(win, "4");                            // ability slot 4 of the armour
            Assert.That(DrawnAbilityRow(win), Is.EqualTo("Ability slot 4"));
            int back = ButtonIndex(win, "Back to the list");
            _host.Click(win, back);
            Settle();
            _host.ClickCard(win, CardsIndex(win), 1); // the weapon (slot 0): 2 ability slots
            Settle();
            Assert.That(DrawnAbilityRow(win), Is.EqualTo("Ability slot 1"), "a new piece starts at its first slot");
            _host.Click(win, ButtonIndex(win, "Clear"));
            Assert.That(_services.Applied[_services.Applied.Count - 1],
                Is.EqualTo("{\"op\":\"clear_gear_ability\",\"slot\":0,\"index\":1}"));
        }

        [Test]
        public void AFewerSlotCountBringsTheDrawnAbilitySlotInRange()
        {
            // Review (B499): after the count drops below the drawn ability slot, the redraw must show a slot the
            // piece has (its last), not keep drawing "Ability slot 4" with no tab for it.
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.GearJson = SampleGearJson;
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "gear", "gear"), Is.Null);
            Settle();
            var win = _host.Windows[0];
            _host.ClickCard(win, CardsIndex(win), 2); // the armour: 4 slots, ability in slot 1 only
            Settle();
            Click(win, "4");
            // the count strip's "2" (its tab ids are "1".."4" too: the last strip with that id is the count strip)
            int countStrip = -1;
            for (int i = 0; i < win.Items.Count; i++)
                if (win.Items[i].Kind == ModItemKind.Tabs && win.Items[i].Tabs.Count == 4) countStrip = i;
            Assert.That(countStrip, Is.GreaterThanOrEqualTo(0), "the slot-count strip");
            _host.ClickTab(win, countStrip, "2");
            Assert.That(_services.Applied[_services.Applied.Count - 1], Is.EqualTo("{\"op\":\"set_gear_slots\",\"slot\":1,\"slots\":2}"));
            _services.GearJson = SampleGearJson.Replace("\"slots\":4,\"used\":0", "\"slots\":2,\"used\":1");
            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_gear_slots\",\"slot\":1,\"name_record\":262149,\"armor\":true," +
                "\"slots_before\":4,\"slots_after\":2,\"used\":1,\"changed\":true,\"abilities\":[32769,0,255,255]," +
                "\"equipped_by\":null,\"wearers\":[],\"rebuilt\":[]}";
            _host.PollCheats();
            Settle();
            Assert.That(DrawnAbilityRow(win), Is.EqualTo("Ability slot 2"), "the drawn slot follows the new count");
        }

        [Test]
        public void CloseWinsOverADrawAlreadyUnderWay()
        {
            // Review (B499): a draw is a task that yields before it shows the window; a Close pressed while one is
            // under way (a tab pick, an answered edit) must not be undone by that draw reopening the window.
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.GearJson = SampleGearJson;
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "gear", "gear"), Is.Null);
            Settle();
            var win = _host.Windows[0];
            _host.ClickCard(win, CardsIndex(win), 1);
            Settle();
            _host.ClickTab(win, FindStrip(win, "2"), "2"); // starts a draw
            _host.Click(win, ButtonIndex(win, "Close"));   // the still-shown Close, before the draw lands
            Settle();
            Assert.That(_host.Windows, Has.Count.EqualTo(0), "Close stays closed");
        }

        [Test]
        public void AnOpenIdleGearWindowAllocatesNothingPerFrame()
        {
            // Review (B499) item 5: the gear window draws only on events (open, a click, an answered edit, a load);
            // open and idle, a frame of the mod (Update, Frame, the cheat poll, task resumes) allocates nothing.
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.GearJson = SampleGearJson;
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "gear", "gear"), Is.Null);
            Settle();
            var win = _host.Windows[0];
            _host.ClickCard(win, CardsIndex(win), 1);
            Settle();
            Assert.That(DrawnAbilityRow(win), Is.EqualTo("Ability slot 1"));
            Allocations.None("save-editor gear window open and idle", () =>
            {
                for (int i = 0; i < 60; i++)
                {
                    _host.ResumeTasks();
                    _host.Fire(ModEvent.Update);
                    _host.Fire(ModEvent.Frame);
                    _host.PollCheats();
                }
            });
        }

        // ---- helpers ------------------------------------------------------------------------------------------------

        private static string DrawnAbilityRow(ModWindow win)
        {
            foreach (var it in win.Items)
                if (it.Kind == ModItemKind.Row && it.Text != null && it.Text.StartsWith("Ability slot ", StringComparison.Ordinal))
                    return it.Text;
            return null;
        }

        private static int ButtonIndex(ModWindow win, string contains)
        {
            for (int i = 0; i < win.Items.Count; i++)
                if (win.Items[i].Kind == ModItemKind.Button && win.Items[i].Text != null && win.Items[i].Text.Contains(contains)) return i;
            Assert.Fail("no button with '" + contains + "'");
            return -1;
        }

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
            for (int i = 0; i < win.Items.Count; i++)
            {
                if (win.Items[i].Kind != ModItemKind.Tabs) continue;
                foreach (var t in win.Items[i].Tabs) if (t.Id == tabId) return i;
            }
            return -1;
        }

        private static int CardsIndex(ModWindow win)
        {
            for (int i = 0; i < win.Items.Count; i++) if (win.Items[i].Kind == ModItemKind.Cards) return i;
            return -1;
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
            Assert.That(manifest.Api, Is.EqualTo(47), "the bundled Save Editor asks for API 47 (B518 came in with the merge; the gear slice stays API 43 semantics)");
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

        private void PublishFromMod(ModHost.Mod mod, bool cheatsAllowed)
        {
            var g = new ModActionGroup { ModId = mod.Id, Name = mod.Name };
            foreach (var s in mod.Sections)
                g.Sections.Add(new ModActionSection { Id = s.Id, Label = s.Label, Description = s.Description, Collapsed = s.Collapsed, Locked = s.RequiresCheats && !cheatsAllowed });
            foreach (var a in mod.Actions)
            {
                var item = new ModAction { Id = a.Id, Label = a.Label, Description = a.Description, SectionId = a.SectionId };
                foreach (var b in a.Buttons)
                    item.Buttons.Add(new ModActionButton { Id = b.Id, Label = b.Label, Description = b.Description });
                g.Actions.Add(item);
            }
            ModActions.Set(new[] { g });
        }
    }
}
