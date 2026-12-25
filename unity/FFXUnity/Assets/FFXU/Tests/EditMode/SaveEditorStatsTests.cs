// FFXU (lane B484, save-editor-2): EditMode tests for mod API 39: ffxu.save.stats / abilities (read-only), the seven
// attribute edits ffxu.cheats.save_set_* (the typed queue, answers, toasts, bad arguments, cheats off), and the bundled
// save-editor mod's Party & Aeons: Attributes section and window. The fixture is SaveEditorTests' fake save services.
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
    public sealed class SaveEditorStatsTests
    {
        private string _root;
        private SaveEditorTests.FakeSaveServices _services;
        private GameObject _uiHost;
        private PauseView _pauseView;
        private ModHost _host;

        private const string ModeFields =
            "{\"mode\":0,\"learned\":true,\"learnable\":false,\"required\":null,\"left\":0,\"text\":[]}," +
            "{\"mode\":1,\"learned\":false,\"learnable\":true,\"required\":10,\"left\":4,\"text\":[]}," +
            "{\"mode\":2,\"learned\":false,\"learnable\":false,\"required\":null,\"left\":null,\"text\":[]}";

        // Tidus on a late save's shape: Break HP Limit worn, three of the seventeen Overdrive modes.
        private const string SampleStatsJson =
            "{\"ok\":true,\"op\":\"stats\",\"chr\":0,\"name\":\"Tidus\",\"aeon\":false,\"joined\":true," +
            "\"hp\":7120,\"mp\":41,\"max_hp\":12040,\"max_mp\":120,\"kills\":321," +
            "\"strength\":54,\"defense\":38,\"magic\":21,\"magic_defense\":30,\"agility\":47,\"luck\":19,\"evasion\":12,\"accuracy\":33," +
            "\"base_strength\":50,\"base_defense\":35,\"base_magic\":20,\"base_magic_defense\":28,\"base_agility\":45,\"base_luck\":18," +
            "\"base_evasion\":10,\"base_accuracy\":30," +
            "\"min_strength\":15,\"min_defense\":12,\"min_magic\":10,\"min_magic_defense\":11,\"min_agility\":13,\"min_luck\":5," +
            "\"min_evasion\":5,\"min_accuracy\":10," +
            "\"base_max_hp\":11470,\"min_max_hp\":300,\"base_max_mp\":100,\"min_max_mp\":20," +
            "\"limit_max_hp\":99999,\"limit_max_mp\":999," +
            "\"ap\":2340,\"total_ap\":9100,\"slv\":12,\"slv_spent\":8760,\"next_ap\":3200,\"overdrive_mode\":0," +
            "\"overdrive_modes\":[" + ModeFields + "]}";

        // Valefor: Yuna's stats, and none of the party's own fields.
        private const string SampleAeonJson =
            "{\"ok\":true,\"op\":\"stats\",\"chr\":8,\"name\":\"Valefor\",\"aeon\":true,\"joined\":true," +
            "\"hp\":1012,\"mp\":40,\"max_hp\":2024,\"max_mp\":80,\"kills\":0," +
            "\"strength\":23,\"defense\":23,\"magic\":23,\"magic_defense\":23,\"agility\":23,\"luck\":17,\"evasion\":23,\"accuracy\":23," +
            "\"base_strength\":23,\"base_defense\":23,\"base_magic\":23,\"base_magic_defense\":23,\"base_agility\":23,\"base_luck\":17," +
            "\"base_evasion\":23,\"base_accuracy\":23," +
            "\"min_strength\":23,\"min_defense\":23,\"min_magic\":23,\"min_magic_defense\":23,\"min_agility\":23,\"min_luck\":17," +
            "\"min_evasion\":23,\"min_accuracy\":23," +
            "\"base_max_hp\":2024,\"min_max_hp\":100,\"base_max_mp\":80,\"min_max_mp\":10," +
            "\"limit_max_hp\":9999,\"limit_max_mp\":999," +
            "\"ap\":null,\"total_ap\":null,\"slv\":null,\"slv_spent\":null,\"next_ap\":null,\"overdrive_mode\":null,\"overdrive_modes\":null}";

        /// <summary>Tidus's pages: a starting skill that stays, one that can be forgotten, one the sphere grid teaches.</summary>
        private static string Abilities(bool secondLearned) =>
            "{\"ok\":true,\"op\":\"abilities\",\"chr\":0,\"name\":\"Tidus\",\"aeon\":false,\"joined\":true,\"tabs\":[" +
            "{\"tab\":\"skill\",\"learned\":2,\"abilities\":[" +
            "{\"cmd\":12296,\"learned\":true,\"starting\":true,\"grid\":false,\"can_forget\":false,\"refuse\":\"abilities a character starts with stay\"}," +
            "{\"cmd\":12298,\"learned\":" + (secondLearned ? "true" : "false") + ",\"starting\":false,\"grid\":false,\"can_forget\":true,\"refuse\":null}," +
            "{\"cmd\":12300,\"learned\":false,\"starting\":false,\"grid\":true,\"can_forget\":false,\"refuse\":\"the sphere grid teaches it: it would come back after a load\"}]}," +
            "{\"tab\":\"special\",\"learned\":0,\"abilities\":[]}]}";

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-save-editor-stats-tests-" + Guid.NewGuid().ToString("N"));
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
        public void Api39IsGatedAndOlderModsDoNotSeeTheAttributes()
        {
            WriteMod("old38",
                "ffxu.log('old=' .. tostring(ffxu.save.stats) .. ',' .. tostring(ffxu.save.abilities) .. ','"
                + " .. tostring(ffxu.cheats.save_set_stat) .. ',' .. tostring(ffxu.cheats.save_set_learned))\n", 38, cheats: true);
            WriteMod("new39",
                "ffxu.log('new=' .. type(ffxu.save.stats) .. ',' .. type(ffxu.save.abilities) .. ','"
                + " .. type(ffxu.cheats.save_set_stat) .. ',' .. type(ffxu.cheats.save_set_ap) .. ',' .. type(ffxu.cheats.save_set_slv) .. ','"
                + " .. type(ffxu.cheats.save_set_kills) .. ',' .. type(ffxu.cheats.save_set_overdrive_mode) .. ','"
                + " .. type(ffxu.cheats.save_set_overdrive_current) .. ',' .. type(ffxu.cheats.save_set_learned))\n", 39, cheats: true);
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(39));

            var host = Load();
            foreach (string id in new[] { "old38", "new39" })
                Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
            Assert.That(Logged("old38", "old=nil,nil,nil,nil"), Is.True);
            Assert.That(Logged("new39", "new=function,function,function,function,function,function,function,function,function"), Is.True);
        }

        [Test]
        public void AttributeTablesAreNilWithoutGameAndReadOnlyWhenLoaded()
        {
            _services.GameLoaded = false;
            WriteMod("reader",
                "ffxu.log('nogame=' .. tostring(ffxu.save.stats(0)) .. ',' .. tostring(ffxu.save.abilities(8)))\n" +
                "ffxu.on('map_loaded', function()\n" +
                "  local s, a = ffxu.save.stats(0), ffxu.save.abilities(0)\n" +
                "  if s == nil then\n" +
                "    ffxu.log('empty=' .. tostring(s) .. ',' .. tostring(a))\n" +
                "    return\n" +
                "  end\n" +
                "  if s.ap == nil then\n" +
                "    ffxu.log('aeon=' .. s.name .. ',' .. tostring(s.aeon) .. ',' .. tostring(s.ap) .. ',' .. tostring(s.slv) .. ','\n" +
                "      .. tostring(s.overdrive_modes) .. ',' .. s.strength .. ',' .. s.base_strength .. ',' .. s.min_strength)\n" +
                "    return\n" +
                "  end\n" +
                "  ffxu.log('stats=' .. s.hp .. ',' .. s.max_hp .. ',' .. s.strength .. ',' .. s.base_strength .. ',' .. s.min_strength .. ','\n" +
                "    .. s.base_max_hp .. ',' .. s.limit_max_hp .. ',' .. s.ap .. ',' .. s.slv .. ',' .. s.next_ap .. ',' .. s.overdrive_mode .. ','\n" +
                "    .. #s.overdrive_modes .. ',' .. tostring(s.joined))\n" +
                "  ffxu.log('modes=' .. s.overdrive_modes[1].name .. ',' .. tostring(s.overdrive_modes[1].learned) .. ','\n" +
                "    .. tostring(s.overdrive_modes[2].left) .. ',' .. tostring(s.overdrive_modes[3].left) .. ',' .. s.overdrive_modes[3].name)\n" +
                "  ffxu.log('ab=' .. a.name .. ',' .. #a.tabs .. ',' .. a.tabs[1].tab .. ',' .. a.tabs[1].learned .. ',' .. #a.tabs[1].abilities .. ','\n" +
                "    .. a.tabs[1].abilities[1].name .. ',' .. tostring(a.tabs[1].abilities[1].starting) .. ',' .. tostring(a.tabs[1].abilities[2].can_forget) .. ','\n" +
                "    .. tostring(a.tabs[1].abilities[2].refuse) .. ',' .. a.tabs[1].abilities[3].refuse .. ',' .. a.tabs[1].abilities[3].cmd)\n" +
                "  local ok1 = pcall(function() s.hp = 1 end)\n" +
                "  local ok2 = pcall(function() s.overdrive_modes[1].learned = false end)\n" +
                "  local ok3 = pcall(function() a.tabs[1].abilities[1].learned = false end)\n" +
                "  ffxu.log('ro=' .. tostring(ok1) .. ',' .. tostring(ok2) .. ',' .. tostring(ok3))\n" +
                "  ffxu.log('badread=' .. tostring(pcall(ffxu.save.stats, 18)) .. ',' .. tostring(pcall(ffxu.save.stats, 'x')) .. ','\n" +
                "    .. tostring(pcall(ffxu.save.abilities, -1)) .. ',' .. tostring(pcall(ffxu.save.stats)))\n" +
                "end)\n", 39);

            var host = Load();
            var mod = host.Find("reader");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Logged("reader", "nogame=nil,nil"), Is.True);

            // A game loaded and nothing read yet: nil, never an empty table.
            _services.GameLoaded = true;
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Logged("reader", "empty=nil,nil"), Is.True);

            _services.StatsJson = SampleStatsJson;
            _services.AbilitiesJson = Abilities(secondLearned: true);
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Logged("reader", "stats=7120,12040,54,50,15,11470,99999,2340,12,3200,0,3,true"), Is.True);
            Assert.That(Logged("reader", "modes=" + ModHost.SaveOverdriveModeName(0) + ",true,4,nil," + ModHost.SaveOverdriveModeName(2)), Is.True);
            Assert.That(Logged("reader", "ab=Tidus,2,skill,2,3,Cmd-3008,true,true,nil,the sphere grid teaches it: it would come back after a load,12300"), Is.True);
            Assert.That(Logged("reader", "ro=false,false,false"), Is.True);
            Assert.That(Logged("reader", "badread=false,false,false,false"), Is.True);

            // An aeon: the party's own fields are nil.
            _services.StatsJson = SampleAeonJson;
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Logged("reader", "aeon=Valefor,true,nil,nil,nil,23,23,23"), Is.True);
        }

        [Test]
        public void AttributeEditsQueueTypedRequestsAndAnswerTheirCallbacks()
        {
            _services.Allowed = true;
            WriteMod("editor39",
                "ffxu.menu.action('a1', 'A1', function()\n" +
                "  ffxu.cheats.save_set_stat(0, 'max_hp', 9999, function(r)\n" +
                "    ffxu.log('cb1=' .. tostring(r.ok) .. ':' .. r.stat .. ':' .. r.value .. ':' .. r.base_before .. ':' .. r.base_after .. ':' .. r.max_hp_after .. ':' .. tostring(r.changed))\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('a2', 'A2', function()\n" +
                "  ffxu.cheats.save_set_stat(8, 'hp', 500, function(r) ffxu.log('cb2=' .. tostring(r.ok) .. ':' .. r.name .. ':' .. r.hp_before .. ':' .. r.hp_after) end)\n" +
                "end)\n" +
                "ffxu.menu.action('a3', 'A3', function()\n" +
                "  ffxu.cheats.save_set_ap(1, 5000, function(r) ffxu.log('cb3=' .. r.ap_before .. ':' .. r.ap_after .. ':' .. r.total_ap_after .. ':' .. r.next_ap) end)\n" +
                "end)\n" +
                "ffxu.menu.action('a4', 'A4', function()\n" +
                "  ffxu.cheats.save_set_slv(1, 3, function(r) ffxu.log('cb4=' .. r.slv_before .. ':' .. r.slv_after .. ':' .. r.slv_spent) end)\n" +
                "end)\n" +
                "ffxu.menu.action('a5', 'A5', function()\n" +
                "  ffxu.cheats.save_set_kills(2, 10, function(r) ffxu.log('cb5=' .. r.kills_before .. ':' .. r.kills_after) end)\n" +
                "end)\n" +
                "ffxu.menu.action('a6', 'A6', function()\n" +
                "  ffxu.cheats.save_set_overdrive_mode(0, 1, true, function(r) ffxu.log('cb6=' .. tostring(r.learned) .. ':' .. tostring(r.learned_before) .. ':' .. r.left_after) end)\n" +
                "end)\n" +
                "ffxu.menu.action('a7', 'A7', function()\n" +
                "  ffxu.cheats.save_set_overdrive_current(0, 1, function(r) ffxu.log('cb7=' .. r.mode_before .. ':' .. r.mode_after) end)\n" +
                "end)\n" +
                "ffxu.menu.action('a8', 'A8', function()\n" +
                "  ffxu.cheats.save_set_learned(0, 0x300a, false, function(r)\n" +
                "    ffxu.log('cb8=' .. tostring(r.ok) .. ':' .. r.name .. ':' .. r.tab .. ':' .. tostring(r.learned) .. ':' .. r.learned_in_tab)\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('a9', 'A9', function()\n" +
                "  ffxu.cheats.save_set_learned(3, 0x3008, false, function(r) ffxu.log('cb9=' .. tostring(r.ok) .. ':' .. r.error) end)\n" +
                "end)\n" +
                "ffxu.menu.action('bad', 'Bad', function()\n" +
                "  local b1 = pcall(ffxu.cheats.save_set_stat, 0, 'speed', 5)\n" +
                "  local b2 = pcall(ffxu.cheats.save_set_stat, 18, 'hp', 5)\n" +
                "  local b3 = pcall(ffxu.cheats.save_set_stat, 0, 'hp', -1)\n" +
                "  local b4 = pcall(ffxu.cheats.save_set_stat, 0, 'hp', 100000)\n" +
                "  local b5 = pcall(ffxu.cheats.save_set_ap, 0, 1000000000)\n" +
                "  local b6 = pcall(ffxu.cheats.save_set_slv, 0, 100)\n" +
                "  local b7 = pcall(ffxu.cheats.save_set_overdrive_mode, 0, 17, true)\n" +
                "  local b8 = pcall(ffxu.cheats.save_set_overdrive_mode, 0, 1, 'yes')\n" +
                "  local b9 = pcall(ffxu.cheats.save_set_learned, 0, 0x2000, true)\n" +
                "  local b10 = pcall(ffxu.cheats.save_set_learned, 0, 0x300a, 1)\n" +
                "  ffxu.log('bad=' .. tostring(b1) .. ',' .. tostring(b2) .. ',' .. tostring(b3) .. ',' .. tostring(b4) .. ',' .. tostring(b5) .. ','\n" +
                "    .. tostring(b6) .. ',' .. tostring(b7) .. ',' .. tostring(b8) .. ',' .. tostring(b9) .. ',' .. tostring(b10)\n" +
                "    .. ':' .. tostring(select(2, pcall(ffxu.cheats.save_set_stat, 0, 'speed', 5))):gsub('.*argument 2 must be.*', 'stat')\n" +
                "    .. ',' .. tostring(select(2, pcall(ffxu.cheats.save_set_overdrive_mode, 0, 1, 'yes'))):gsub('.*argument 3 must be.*', 'learned'))\n" +
                "end)\n", 39, cheats: true);
            WriteMod("nocheat", "local ok, err = ffxu.cheats.save_set_stat(0, 'hp', 5)\nffxu.log('nc=' .. tostring(ok) .. ':' .. tostring(err))\n", 39, cheats: false);

            var host = Load();
            var mod = host.Find("editor39");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "nocheat" && l.Text.Contains(ModHost.CheatsNotAsked)));
            string mode = ModHost.SaveOverdriveModeName(1);
            const string starting = "abilities a character starts with stay";
            var steps = new (string Action, string Request, string Answer, string Callback, string Log, string Toast)[]
            {
                ("a1", "{\"op\":\"set_stat\",\"chr\":0,\"stat\":\"max_hp\",\"value\":9999}",
                    "{\"ok\":true,\"op\":\"set_stat\",\"chr\":0,\"name\":\"Tidus\",\"stat\":\"max_hp\",\"value\":9999,\"value_before\":9700,\"value_after\":9999,"
                        + "\"base_before\":9700,\"base_after\":9999,\"hp_before\":7120,\"hp_after\":7120,\"mp_before\":41,\"mp_after\":41,"
                        + "\"max_hp_before\":9700,\"max_hp_after\":9999,\"max_mp_before\":120,\"max_mp_after\":120,\"changed\":true}",
                    "cb1=true:max_hp:9999:9700:9999:9999:true", "Tidus: max HP 9,700 → 9,999", "Tidus max HP 9,999"),
                ("a2", "{\"op\":\"set_stat\",\"chr\":8,\"stat\":\"hp\",\"value\":500}",
                    "{\"ok\":true,\"op\":\"set_stat\",\"chr\":8,\"name\":\"Valefor\",\"aeon\":true,\"joined\":true,\"stat\":\"hp\",\"value\":500,\"value_before\":300,\"value_after\":500,"
                        + "\"hp_before\":300,\"hp_after\":500,\"mp_before\":40,\"mp_after\":40,\"max_hp_before\":2024,\"max_hp_after\":2024,\"max_mp_before\":80,\"max_mp_after\":80,\"changed\":true}",
                    "cb2=true:Valefor:300:500", "Valefor: HP 300 → 500", "Valefor HP 500"),
                ("a3", "{\"op\":\"set_ap\",\"chr\":1,\"value\":5000}",
                    "{\"ok\":true,\"op\":\"set_ap\",\"chr\":1,\"name\":\"Yuna\",\"ap_before\":100,\"ap_after\":5000,\"total_ap_before\":900,\"total_ap_after\":5800,"
                        + "\"slv_before\":2,\"slv_after\":2,\"next_ap\":6000,\"changed\":true}",
                    "cb3=100:5000:5800:6000", "Yuna: AP 100 → 5,000", "Yuna AP 5,000"),
                ("a4", "{\"op\":\"set_slv\",\"chr\":1,\"value\":3}",
                    "{\"ok\":true,\"op\":\"set_slv\",\"chr\":1,\"name\":\"Yuna\",\"slv_before\":2,\"slv_after\":3,\"slv_spent\":1500,\"ap\":5000,\"next_ap\":8000,\"changed\":true}",
                    "cb4=2:3:1500", "Yuna: S.Lv 2 → 3", "Yuna S.Lv 3"),
                ("a5", "{\"op\":\"set_kills\",\"chr\":2,\"value\":10}",
                    "{\"ok\":true,\"op\":\"set_kills\",\"chr\":2,\"name\":\"Auron\",\"kills_before\":4,\"kills_after\":10,\"changed\":true}",
                    "cb5=4:10", "Auron: 10 kills", "Auron 10 kills"),
                ("a6", "{\"op\":\"set_overdrive_mode\",\"chr\":0,\"mode\":1,\"learned\":true}",
                    "{\"ok\":true,\"op\":\"set_overdrive_mode\",\"chr\":0,\"name\":\"Tidus\",\"mode\":1,\"learned\":true,\"learned_before\":false,"
                        + "\"modes_before\":1,\"modes_after\":3,\"left_after\":0,\"changed\":true}",
                    "cb6=true:false:0", "Tidus: Overdrive mode " + mode + " learned", "Tidus learned " + mode),
                ("a7", "{\"op\":\"set_overdrive_current\",\"chr\":0,\"mode\":1}",
                    "{\"ok\":true,\"op\":\"set_overdrive_current\",\"chr\":0,\"name\":\"Tidus\",\"mode\":1,\"mode_before\":0,\"mode_after\":1,\"changed\":true}",
                    "cb7=0:1", "Tidus: Overdrive " + mode, "Tidus: Overdrive " + mode),
                ("a8", "{\"op\":\"set_learned\",\"chr\":0,\"cmd\":12298,\"learned\":false}",
                    "{\"ok\":true,\"op\":\"set_learned\",\"chr\":0,\"name\":\"Tidus\",\"cmd\":12298,\"tab\":\"skill\",\"learned\":false,\"learned_before\":true,\"learned_in_tab\":1,\"changed\":true}",
                    "cb8=true:Cmd-300a:skill:false:1", "Tidus forgot Cmd-300a", "Tidus forgot Cmd-300a"),
                ("a9", "{\"op\":\"set_learned\",\"chr\":3,\"cmd\":12296,\"learned\":false}",
                    "{\"ok\":false,\"op\":\"set_learned\",\"chr\":3,\"name\":\"Kimahri\",\"cmd\":12296,\"tab\":\"skill\",\"learned\":false,\"learned_before\":true,\"learned_in_tab\":3,"
                        + "\"changed\":false,\"error\":\"Kimahri cannot forget 0x3008: " + starting + "\"}",
                    "cb9=false:Kimahri cannot forget 0x3008: " + starting, "refused: Kimahri cannot forget 0x3008: " + starting, "starting ability stays"),
            };
            for (int i = 0; i < steps.Length; i++)
            {
                var (action, request, answer, callback, log, toast) = steps[i];
                Assert.That(host.RunAction("editor39", action), Is.Null);
                Assert.That(_services.Applied.Count, Is.EqualTo(i + 1), action);
                Assert.That(_services.Applied[i], Is.EqualTo(request));
                Assert.That(host.PendingGrants, Is.EqualTo(1), action);
                _services.Answers[i + 1] = answer;
                host.PollCheats();
                Assert.That(host.PendingGrants, Is.EqualTo(0), action);
                Assert.That(Logged("editor39", callback), Is.True, action + " answers its callback");
                bool ok = answer.Contains("\"ok\":true");
                Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                    l => l.Mod == "editor39" && l.Text == "cheat save edit: " + log && l.Error == !ok), action + " is logged");
                Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Mod == "editor39" && t.Error == !ok && t.Text.Contains(toast)), action + " toasts");
            }

            // Bad arguments throw inside the pcall: nothing reaches the queue.
            Assert.That(host.RunAction("editor39", "bad"), Is.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Applied, Has.Count.EqualTo(steps.Length));
            Assert.That(Logged("editor39", "bad=false,false,false,false,false,false,false,false,false,false:stat,learned"), Is.True);

            // Allow cheat mods off: refused before any native call.
            _services.Allowed = false;
            Assert.That(host.RunAction("editor39", "a1"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(steps.Length));
            Assert.That(host.RefusedCheat("editor39"), Is.EqualTo(ModHost.CheatsOff));
        }

        [Test]
        public void AttributeRefusalToastsUseShortForms()
        {
            var cases = new[]
            {
                ("Rikku has not joined the party yet", "Rikku not joined"),
                ("Valefor has not been obtained yet", "Valefor not obtained"),
                ("Valefor is an aeon: aeons have no AP", "Valefor is an aeon"),
                ("Tidus is using Overdrive mode 0: switch first", "Tidus: Overdrive in use"),
                ("Tidus cannot forget 0x3008: abilities a character starts with stay", "starting ability stays"),
                ("Tidus cannot forget 0x3006: the sphere grid teaches it: it would come back after a load", "the grid teaches it"),
                ("Tidus cannot forget 0x300a: the last learned ability in its tab", "last in its tab"),
                ("the last Overdrive mode stays", "last Overdrive mode"),
                (ModHost.SaveNoOverdriveData, "no Overdrive data"),
                ("slot 7 is Seymour's guest record", "Seymour's guest record"),
                ("max HP cannot go above 9,999 (99,999 with Break HP Limit equipped)", "max HP at its limit"),
                ("max MP cannot go above 999 (9,999 with Break MP Limit equipped)", "max MP at its limit"),
                ("HP cannot go above the maximum (9,999)", "HP at its maximum"),
                ("MP cannot go above the maximum (999)", "MP at its maximum"),
                ("Strength cannot go above 255", "Strength at 255"),
                ("Magic Defense cannot go above 255", "Magic Defense at 255"),
                ("Luck cannot go below 1", "Luck cannot go below 1"),
                ("Valefor's Magic Defense cannot go below 23: Yuna's stats give it", "Yuna's stats give more"),
                ("Tidus's Strength cannot go below 15: the sphere grid gives it", "the grid gives more"),
                ("HP 0 would knock Tidus out", "HP 0 is a knockout"),
                ("AP cannot go above 999,999,999", "AP at its limit"),
                ("AP 5,000 would reach the next S.Lv (at 6,000): set the S.Lv instead", "set the S.Lv instead"),
                ("AP 5,000 already pays for S.Lv 3 (needs 4,000): lower the AP first", "lower the AP first"),
                ("S.Lv cannot go above 99", "S.Lv at its limit"),
                ("kills cannot go above 99,999,999", "kills at their limit"),
                ("Tidus never learns Overdrive mode 5", "Tidus never learns it"),
                ("Tidus starts with Overdrive mode 0", "Tidus starts with it"),
                ("the game did not take AP 5,000 for Tidus; the old value is back", "old value is back"),
                ("the game worked out another Strength for Tidus; the old value is back", "old value is back"),
                ("the game did not teach 0x300a for Tidus; the old state is back", "old value is back"),
                ("the game did not switch Tidus to Overdrive mode 2; the old mode is back", "old value is back"),
            };
            foreach (var (reason, shortForm) in cases)
            {
                string toast = ModHost.CheatRefusalToast("Save Editor", reason);
                Assert.That(toast, Does.StartWith("Save Editor: "), reason);
                Assert.That(toast, Does.Contain(shortForm), reason);
            }
        }

        [Test]
        public void BundledAttributesSectionStaysLockedWhileCheatModsAreOff()
        {
            var mod = LoadBundled();
            Assert.That(mod.Sections, Has.Count.EqualTo(10)); // review B499: slice 3's "gear" joins slice 5's "blitzball" (SaveEditorTests agrees)
            _uiHost = new GameObject("SaveEditorStatsViewTest");
            var ui = _uiHost.AddComponent<Ui>();
            _pauseView = new PauseView(new VisualElement(), ui);
            PublishFromMod(mod, cheatsAllowed: false);
            _pauseView.OpenForTest();
            _pauseView.TickOpen(null, false);
            _pauseView.SelectHome(PauseView.HomeRow.Mods);
            var page = _pauseView.ModsViewForTest;
            Assert.That(page.IsSectionLocked("attributes"), Is.True);
            Assert.That(page.IsSectionCollapsed("attributes"), Is.True);
            PublishFromMod(mod, cheatsAllowed: true);
            page.Tick();
            Assert.That(page.IsSectionLocked("attributes"), Is.False);
            Assert.That(page.IsSectionCollapsed("attributes"), Is.False);
            int row = -1;
            for (int i = 0; i < page.RowCount; i++)
                if (page.RowText(i).Contains("Attributes · Abilities · Overdrive")) row = i;
            Assert.That(row, Is.GreaterThanOrEqualTo(0), "the attributes row is on the Mods page once cheat mods are on");
        }

        [Test]
        public void BundledAttributesWindowDrawsEveryViewAndQueuesWhatIsClicked()
        {
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.StatsJson = SampleStatsJson;
            _services.AbilitiesJson = Abilities(secondLearned: true);
            var mod = LoadBundled();
            Assert.That(mod.Actions.Count, Is.EqualTo(34), "31 entries before slice 2, its one row, slice 3's gear row and slice 5's blitzball row; the cap is " + ModHost.MaxActions);
            ModMenuAction row = null;
            foreach (var a in mod.Actions) if (a.Id == "attributes") row = a;
            Assert.That(row, Is.Not.Null, "the attributes row");
            Assert.That(row.SectionId, Is.EqualTo("attributes"));
            Assert.That(row.Buttons, Has.Count.EqualTo(3));
            Assert.That(row.Buttons[0].Label, Is.EqualTo("Attributes"));
            Assert.That(row.Buttons[1].Label, Is.EqualTo("Abilities"));
            Assert.That(row.Buttons[2].Label, Is.EqualTo("Overdrive"));

            // Attributes: Tidus's HP first; a strip picks the value, shown before the gear and as worn.
            Assert.That(_host.RunActionButton("save-editor", "attributes", "attributes"), Is.Null);
            Settle();
            Assert.That(_host.Windows, Has.Count.EqualTo(1), "the window did not open; the mod logged: " + SaveEditorLogs());
            var win = _host.Windows[0];
            Assert.That(win.Title, Is.EqualTo("Save Editor"));
            Assert.That(RowValue(win, "value"), Is.EqualTo("7,120 of 12,040"));
            Click(win, "strength");
            Assert.That(RowValue(win, "value"), Is.EqualTo("50"));
            Assert.That(RowValue(win, "geared"), Is.EqualTo("54"));
            Click(win, "max_hp");
            Assert.That(RowValue(win, "value"), Is.EqualTo("11,470"));
            Assert.That(RowValue(win, "geared"), Is.EqualTo("12,040"));
            Click(win, "kills");
            Assert.That(RowValue(win, "value"), Is.EqualTo("321"));

            // A step is one typed edit.
            Click(win, "max_hp");
            Click(win, "max_hp:+100");
            Assert.That(_services.Applied, Is.EqualTo(new List<string> { "{\"op\":\"set_stat\",\"chr\":0,\"stat\":\"max_hp\",\"value\":11570}" }));
            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_stat\",\"chr\":0,\"name\":\"Tidus\",\"stat\":\"max_hp\",\"value\":11570,\"value_before\":11470,\"value_after\":11570,"
                + "\"base_before\":11470,\"base_after\":11570,\"hp_before\":7120,\"hp_after\":7120,\"mp_before\":41,\"mp_after\":41,\"max_hp_before\":12040,"
                + "\"max_hp_after\":12140,\"max_mp_before\":120,\"max_mp_after\":120,\"changed\":true}";
            _host.PollCheats();
            Settle();

            // A press before the window has redrawn steps from what the last press asked for (the answer is in, the
            // redraw is still a task): 7,120 → 7,119, then 7,118, not 7,119 twice. The live check met this window
            // on its second press.
            Click(win, "hp");
            Click(win, "hp:-1");
            Assert.That(_services.Applied.Count, Is.EqualTo(2), "the first HP press");
            Assert.That(_services.Applied[1], Is.EqualTo("{\"op\":\"set_stat\",\"chr\":0,\"stat\":\"hp\",\"value\":7119}"));
            _services.Answers[2] = "{\"ok\":true,\"op\":\"set_stat\",\"chr\":0,\"name\":\"Tidus\",\"stat\":\"hp\",\"value\":7119,\"value_before\":7120,\"value_after\":7119,"
                + "\"hp_before\":7120,\"hp_after\":7119,\"mp_before\":41,\"mp_after\":41,\"max_hp_before\":12140,\"max_hp_after\":12140,\"max_mp_before\":120,\"max_mp_after\":120,\"changed\":true}";
            _host.PollCheats();
            _host.ClickTab(win, FindStrip(win, "hp:-1"), "hp:-1"); // no Settle: the press comes before the redraw
            Assert.That(_services.Applied.Count, Is.EqualTo(3), "a press before the redraw is a step of its own");
            Assert.That(_services.Applied[2], Is.EqualTo("{\"op\":\"set_stat\",\"chr\":0,\"stat\":\"hp\",\"value\":7118}"));
            _services.Answers[3] = "{\"ok\":true,\"op\":\"set_stat\",\"chr\":0,\"name\":\"Tidus\",\"stat\":\"hp\",\"value\":7118,\"value_before\":7119,\"value_after\":7118,"
                + "\"hp_before\":7119,\"hp_after\":7118,\"mp_before\":41,\"mp_after\":41,\"max_hp_before\":12140,\"max_hp_after\":12140,\"max_mp_before\":120,\"max_mp_after\":120,\"changed\":true}";
            _host.PollCheats();
            Settle();

            // An aeon has kills but no AP, S.Lv or Overdrive of its own.
            Click(win, "c8");
            Assert.That(FindStrip(win, "ap"), Is.EqualTo(-1));
            Assert.That(FindStrip(win, "slv"), Is.EqualTo(-1));
            Assert.That(FindStrip(win, "kills"), Is.GreaterThanOrEqualTo(0));
            Assert.That(TabDisabled(win, "overdrive"), Is.True);
            Click(win, "c0");
            Assert.That(FindStrip(win, "ap"), Is.GreaterThanOrEqualTo(0));
            Assert.That(TabDisabled(win, "overdrive"), Is.False);

            // Abilities: the game's pages; a starting skill stays, a click on another is one typed edit.
            Assert.That(_host.RunActionButton("save-editor", "attributes", "abilities"), Is.Null);
            Settle();
            int cards = CardsIndex(win);
            Assert.That(cards, Is.GreaterThanOrEqualTo(0), "no cards in the Abilities view");
            Assert.That(win.Items[cards].Cards, Has.Count.EqualTo(3));
            Assert.That(win.Items[cards].Cards[0].Title, Is.EqualTo("Cmd-3008"));
            Assert.That(win.Items[cards].Cards[0].Badge, Is.EqualTo("Learned"));
            Assert.That(win.Items[cards].Cards[0].Sub, Is.EqualTo("stays: abilities a character starts with stay"));
            Assert.That(win.Items[cards].Cards[1].Sub, Is.EqualTo("click to forget"));
            Assert.That(win.Items[cards].Cards[2].Badge, Is.EqualTo("-"));
            Assert.That(win.Items[cards].Cards[2].Sub, Is.EqualTo("the sphere grid teaches it: it would come back after a load"));
            int before = _services.Applied.Count;
            _host.ClickCard(win, cards, 1);
            Assert.That(_services.Applied.Count, Is.EqualTo(before), "a starting ability stays: nothing is asked");
            _host.ClickCard(win, cards, 2);
            Assert.That(_services.Applied.Count, Is.EqualTo(before + 1));
            Assert.That(_services.Applied[before], Is.EqualTo("{\"op\":\"set_learned\",\"chr\":0,\"cmd\":12298,\"learned\":false}"));

            // The answer redraws the window from the save block; an empty page has no cards.
            _services.AbilitiesJson = Abilities(secondLearned: false);
            _services.Answers[before + 1] = "{\"ok\":true,\"op\":\"set_learned\",\"chr\":0,\"name\":\"Tidus\",\"cmd\":12298,\"tab\":\"skill\",\"learned\":false,\"learned_before\":true,"
                + "\"learned_in_tab\":1,\"changed\":true}";
            _host.PollCheats();
            Settle();
            Assert.That(win.Items[cards].Cards[1].Badge, Is.EqualTo("-"));
            Assert.That(win.Items[cards].Cards[1].Sub, Is.EqualTo("click to learn"));
            Click(win, "2");
            Assert.That(CardsIndex(win), Is.EqualTo(-1), "the empty Special page has no cards");

            // Overdrive: the mode in use is marked; the game is asked for one the character never learns.
            Assert.That(_host.RunActionButton("save-editor", "attributes", "overdrive"), Is.Null);
            Settle();
            cards = CardsIndex(win);
            Assert.That(cards, Is.GreaterThanOrEqualTo(0), "no cards in the Overdrive view");
            Assert.That(win.Items[cards].Cards, Has.Count.EqualTo(3));
            Assert.That(win.Items[cards].Cards[0].Badge, Is.EqualTo("In use"));
            Assert.That(win.Items[cards].Cards[0].Title, Is.EqualTo(ModHost.SaveOverdriveModeName(0)));
            Assert.That(win.Items[cards].Cards[1].Sub, Is.EqualTo("4 to go"));
            Assert.That(win.Items[cards].Cards[2].Sub, Is.EqualTo("never learns this one"));
            Click(win, "use");
            Assert.That(win.Items[cards].Cards[1].Sub, Is.EqualTo("not learned"));
            Assert.That(win.Items[cards].Cards[0].Sub, Is.EqualTo("in use"));
            Click(win, "learn");
            _host.ClickCard(win, cards, 3);
            Assert.That(_services.Applied.Count, Is.EqualTo(before + 2));
            Assert.That(_services.Applied[before + 1], Is.EqualTo("{\"op\":\"set_overdrive_mode\",\"chr\":0,\"mode\":2,\"learned\":true}"));

            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Logged, Has.None.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "save-editor" && l.Error), "the window logged an error");
        }

        /// <summary>Lane B610: a pick redraws a frame or more later. A press on what is still shown for the old character is
        /// that character's, never the new one's, at every step of the redraw.</summary>
        [Test]
        public void PressesBeforeARedrawActOnTheDrawnCharacter([Values("abilities", "stats", "overdrive")] string view, [Values(0, 1, 2)] int slices)
        {
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.StatsJson = SampleStatsJson;
            _services.AbilitiesJson = Abilities(secondLearned: true);
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "attributes", view == "stats" ? "attributes" : view), Is.Null);
            Settle();
            var win = _host.Windows[0];
            _host.ClickTab(win, FindStrip(win, "c1"), "c1");
            for (int i = 0; i < slices; i++) _host.ResumeTasks();
            Assert.That(TabActive(win, "c0"), Is.True, "Tidus is still the one shown");
            int applied = _services.Applied.Count;
            if (view == "stats") _host.ClickTab(win, FindStrip(win, "hp:-1"), "hp:-1");
            else _host.ClickCard(win, CardsIndex(win), view == "abilities" ? 2 : 3);
            Assert.That(_services.Applied.Count, Is.EqualTo(applied + 1), "the press does what its card said");
            Assert.That(_services.Applied[applied], Does.Contain("\"chr\":0,"), "to Tidus, for whom it was drawn");
        }

        /// <summary>Review 1 of B610: two quick presses are two steps, wherever in the first one's redraw the second falls: the
        /// window shows the old value until the redraw's last slice.</summary>
        [Test]
        public void ASecondStepDuringTheRedrawIsAStepOfItsOwn([Values(0, 1, 2, 3)] int slices)
        {
            _services.Allowed = true;
            _services.GameLoaded = true;
            _services.StatsJson = SampleStatsJson;
            _services.AbilitiesJson = Abilities(secondLearned: true);
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "attributes", "attributes"), Is.Null);
            Settle();
            var win = _host.Windows[0];
            _host.ClickTab(win, FindStrip(win, "hp:-1"), "hp:-1");
            Assert.That(_services.Applied, Is.EqualTo(new List<string> { "{\"op\":\"set_stat\",\"chr\":0,\"stat\":\"hp\",\"value\":7119}" }));
            _services.StatsJson = SampleStatsJson.Replace("\"hp\":7120", "\"hp\":7119");
            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_stat\",\"chr\":0,\"name\":\"Tidus\",\"stat\":\"hp\",\"value\":7119,\"value_before\":7120,\"value_after\":7119,"
                + "\"hp_before\":7120,\"hp_after\":7119,\"mp_before\":41,\"mp_after\":41,\"max_hp_before\":12040,\"max_hp_after\":12040,\"max_mp_before\":120,\"max_mp_after\":120,\"changed\":true}";
            _host.PollCheats();
            for (int i = 0; i < slices; i++) _host.ResumeTasks();
            Assert.That(RowValue(win, "value"), Is.EqualTo(slices < 3 ? "7,120 of 12,040" : "7,119 of 12,040"), "what the window shows by then");
            _host.ClickTab(win, FindStrip(win, "hp:-1"), "hp:-1");
            Assert.That(_services.Applied.Count, Is.EqualTo(2));
            Assert.That(_services.Applied[1], Is.EqualTo("{\"op\":\"set_stat\",\"chr\":0,\"stat\":\"hp\",\"value\":7118}"));
        }

        /// <summary>Lane B610: the same in the item list: a step pressed before the pick's redraw is the shown item's.</summary>
        [Test]
        public void AnItemStepBeforeARedrawIsTheDrawnItems()
        {
            _services.Allowed = true;
            _services.GameLoaded = true;
            LoadBundled();
            Assert.That(_host.RunActionButton("save-editor", "lists", "items"), Is.Null);
            Settle();
            var win = _host.Windows[0];
            var list = win.Items[CardsIndex(win)];
            Assert.That((list.Selected, list.Cards[0].Badge), Is.EqualTo((1, "x5")), "the first item, five of it");
            _host.ClickCard(win, CardsIndex(win), 3);
            _host.ClickTab(win, FindStrip(win, "+1"), "+1");
            Assert.That(_services.Applied, Is.EqualTo(new List<string> { "{\"op\":\"set_item_count\",\"item\":8192,\"count\":6}" }));
        }

        private static bool TabActive(ModWindow win, string id)
        {
            foreach (var t in win.Items[FindStrip(win, id)].Tabs) if (t.Id == id) return t.Active;
            return false;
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

        /// <summary>The strip holding tab <paramref name="tabId"/>, or -1.</summary>
        private static int FindStrip(ModWindow win, string tabId)
        {
            for (int i = 0; i < win.Items.Count; i++)
            {
                if (win.Items[i].Kind != ModItemKind.Tabs) continue;
                foreach (var t in win.Items[i].Tabs) if (t.Id == tabId) return i;
            }
            return -1;
        }

        private static bool TabDisabled(ModWindow win, string tabId)
        {
            int strip = FindStrip(win, tabId);
            Assert.That(strip, Is.GreaterThanOrEqualTo(0), "no tab '" + tabId + "' in the window");
            foreach (var t in win.Items[strip].Tabs) if (t.Id == tabId) return t.Disabled;
            return false;
        }

        private static int CardsIndex(ModWindow win)
        {
            for (int i = 0; i < win.Items.Count; i++) if (win.Items[i].Kind == ModItemKind.Cards) return i;
            return -1;
        }

        private static string RowValue(ModWindow win, string id)
        {
            foreach (var item in win.Items) if (item.Kind == ModItemKind.Row && item.Id == id) return item.Value;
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
            Assert.That(manifest.Api, Is.EqualTo(47), "the bundled Save Editor asks for API 47 (lane B518)");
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
