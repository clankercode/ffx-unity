// FFXU (lane B431, ability-unlearn): EditMode tests for mod API 30 (ffxu.abilities, ffxu.cheats.unlearn_ability /
// learn_ability / keep_unlearned, ffxu.abilities.page_action), the bundled Ability Curator mod, the Abilities page's
// action button and confirm, and the rebindable ability-action key.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class AbilitiesUnlearnTests
    {
        private const int ExtractSpeed = 0x3006, Steal = 0x3036, Cure = 0x3021, Pray = 0x3040;

        private sealed class FakeCurator : IModServices, IModCheats, IModItemCheats, IModAbilityCurator
        {
            public bool Allowed;
            public bool GameLoaded = true;
            public string? ApplyRefusal;
            public string? KeepRefusal;
            public readonly List<string> Applied = new List<string>();
            public readonly List<string> Kept = new List<string>();
            public readonly List<string> Asked = new List<string>();
            public readonly Dictionary<long, string?> Answers = new Dictionary<long, string?>();
            public readonly Dictionary<string, string> Sections = new Dictionary<string, string>();
            public readonly List<(string Mod, string Text, bool Error)> Logged = new List<(string, string, bool)>();
            public readonly List<(string Mod, string Text, bool Error)> Toasts = new List<(string, string, bool)>();
            private long _nextTicket = 1;

            public bool CheatsAllowed => Allowed;
            public void Log(string modId, string message, bool error) => Logged.Add((modId, message, error));
            public void Toast(string modId, string message, bool error) => Toasts.Add((modId, message, error));
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string? RequestSpeed(double speed) => null;
            public string? RequestPause(object owner, bool on) => null;
            public string? RequestQuickSave() => null;
            public string? BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string? ReadMonsterJson(int id) => null;
            public string? RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public string? ReadKernelJson(string table, int id, out string error) { error = "unused"; return null; }
            public string? ReadMessage(string document, string key, out string error) { error = "unused"; return null; }
            public ModFireState ReadFireState() => default;
            public FFXU.Runtime.UI.Blitz.BlitzState? ReadBlitzState() => null;
            public ExtraMenusState? ReadExtraMenusState() => null;
            public string? SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string? bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "unused"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error) { bones = Array.Empty<string>(); sockets = Array.Empty<string>(); kind = ""; error = "unused"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error) { frame = default; error = "unused"; return false; }

            public long GrantAp(uint mask, uint amount, out string error) { error = "unused"; return 0; }
            public int GrantApResult(long ticket, out string json) { json = ""; return -1; }
            public long GrantItems(uint[] itemIds, uint[] amounts, out string error) { error = "unused"; return 0; }
            public int GrantItemsResult(long ticket, out string json) { json = ""; return -1; }
            public string ItemName(uint itemId) => string.Format(System.Globalization.CultureInfo.InvariantCulture, "Cmd-{0:x4}", itemId);
            public IReadOnlyList<ModMember> Members() => Array.Empty<ModMember>();

            public bool AbilityCuratorState(string section, out string json)
            {
                Asked.Add(section);
                json = "";
                if (!GameLoaded) return false;
                if (Sections.TryGetValue(section, out var s)) { json = s; return true; }
                if (section.StartsWith("command:", StringComparison.Ordinal))
                {
                    var parts = section.Split(':');
                    int chr = int.Parse(parts[1]), cmd = int.Parse(parts[2]);
                    bool starting = cmd == Pray;
                    json = "{\"chr\":" + chr + ",\"cmd\":" + cmd + ",\"learned\":true,\"kept\":false,\"held\":false,"
                        + "\"can_unlearn\":" + (starting ? "false" : "true") + ",\"can_learn\":false,"
                        + "\"refuse\":" + (starting ? "\"abilities a character starts with stay\"" : "null")
                        + ",\"starting\":" + (starting ? "true" : "false") + ",\"grid_taught\":true,\"grid_has\":true}";
                    return true;
                }
                return false;
            }

            public long AbilityCuratorApply(string requestJson, out string error)
            {
                error = ApplyRefusal ?? "";
                if (ApplyRefusal != null) return 0;
                Applied.Add(requestJson);
                return _nextTicket++;
            }

            public int AbilityCuratorResult(long ticket, out string json)
            {
                if (Answers.TryGetValue(ticket, out var answer))
                {
                    Answers.Remove(ticket);
                    json = answer ?? "";
                    return answer == null ? -1 : 1;
                }
                json = "";
                return 0;
            }

            public int AbilityCuratorKeep(string keepJson, out string error)
            {
                error = KeepRefusal ?? "";
                if (KeepRefusal != null) return -1;
                Kept.Add(keepJson);
                int n = 0;
                foreach (var part in keepJson.Split(new[] { ',', '[', ']' }, StringSplitOptions.RemoveEmptyEntries))
                    if (int.TryParse(part, out _)) n++;
                return n;
            }
        }

        private string _root = "";
        private FakeCurator _services = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-ability-unlearn-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _services = new FakeCurator();
            AbilityPageActions.ResetForTest();
        }

        [TearDown]
        public void TearDown()
        {
            AbilityPageActions.ResetForTest();
            ModActions.ResetForTest();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private void WriteMod(string id, string lua, int api, bool cheats = false, string extra = "")
        {
            string dir = Path.Combine(_root, id);
            Directory.CreateDirectory(dir);
            string toml = $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = {api}\n" + (cheats ? "cheats = true\n" : "") + extra;
            File.WriteAllText(Path.Combine(dir, "mod.toml"), toml);
            File.WriteAllText(Path.Combine(dir, "main.lua"), lua);
        }

        private ModHost Load()
        {
            var host = new ModHost(_services, new ModState());
            host.LoadAll(_root);
            return host;
        }

        private bool LoggedText(string mod, string text) =>
            _services.Logged.Exists(l => l.Mod == mod && l.Text == text);

        // ---- the API's gate ----------------------------------------------------------------------------------------

        [Test]
        public void Api30IsGatedAndOlderModsSeeNoAbilitiesTableOrCuratorCheats()
        {
            WriteMod("old29", "ffxu.log('ab=' .. tostring(ffxu.abilities) .. ' un=' .. tostring(ffxu.cheats.unlearn_ability)"
                + " .. ' auto=' .. tostring(ffxu.autobattle) .. ' files=' .. tostring(ffxu.files))\n", 29, cheats: true);
            WriteMod("new30",
                "ffxu.log('ab=' .. type(ffxu.abilities) .. ' ch=' .. type(ffxu.abilities.character) .. ' sel=' .. type(ffxu.abilities.selection)"
                + " .. ' cmd=' .. type(ffxu.abilities.command) .. ' kept=' .. type(ffxu.abilities.kept) .. ' pa=' .. type(ffxu.abilities.page_action)"
                + " .. ' un=' .. type(ffxu.cheats.unlearn_ability) .. ' le=' .. type(ffxu.cheats.learn_ability) .. ' ku=' .. type(ffxu.cheats.keep_unlearned)"
                + " .. ' auto=' .. tostring(ffxu.autobattle) .. ' files=' .. tostring(ffxu.files))\n",
                30, cheats: true);
            var host = Load();
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(55)); // 55 B575 (audit-small-fixes); 54 B580 (endgame-battle-ui); 53 B564 (autorun-item-stop); 52 B537 (arena-region-counts); 51 B524 (auto-run-until); 50 is arena-helper (B506)
            Assert.That(host.Find("old29").Running, Is.True, host.Find("old29").Error);
            Assert.That(host.Find("new30").Running, Is.True, host.Find("new30").Error);
            Assert.That(LoggedText("old29", "ab=nil un=nil auto=nil files=nil"), Is.True, "an API 29 mod sees neither API 30 nor API 31");
            Assert.That(LoggedText("new30", "ab=table ch=function sel=function cmd=function kept=function pa=function un=function le=function ku=function auto=nil files=nil"), Is.True, "an API 30 mod sees API 30 but not API 31");
        }

        // ---- reads -------------------------------------------------------------------------------------------------

        [Test]
        public void ReadsAreNilWithoutAGameAndReadOnlyWithTheGamesNamesWhenLoaded()
        {
            _services.GameLoaded = false;
            _services.Sections["character:0"] =
                "{\"chr\":0,\"tabs\":[{\"kind\":64,\"label\":\"skill\",\"learned\":2,\"total\":3,\"commands\":["
                + "{\"cmd\":12294,\"learned\":true,\"kept\":false,\"held\":false,\"can_unlearn\":true,\"can_learn\":false,\"refuse\":null,\"starting\":false,\"grid_taught\":true,\"grid_has\":true}]}],"
                + "\"unlearned\":[{\"cmd\":12310,\"learned\":false,\"kept\":true,\"held\":false,\"can_unlearn\":false,\"can_learn\":true,\"refuse\":\"not learned\",\"starting\":false,\"grid_taught\":true,\"grid_has\":true}]}";
            _services.Sections["selection"] = "{\"page_open\":true,\"list_ready\":true,\"chr\":0,\"rows\":4,\"cursor\":1,\"cmd\":12294,"
                + "\"learned\":true,\"can_unlearn\":false,\"refuse\":\"the last learned ability in its tab\",\"kept\":false,\"grid_has\":true}";
            _services.Sections["keep"] = "{\"keep\":[[12310],[],[],[],[],[],[]]}";
            WriteMod("reader",
                "ffxu.log('nogame=' .. tostring(ffxu.abilities.character(0)) .. ',' .. tostring(ffxu.abilities.selection()) .. ',' .. tostring(ffxu.abilities.kept()))\n" +
                "ffxu.on('map_loaded', function()\n" +
                "  local c = ffxu.abilities.character('tidus')\n" +
                "  local t = c.tabs[1]\n" +
                "  ffxu.log('char=' .. c.name .. ',' .. t.label .. ',' .. t.learned .. '/' .. t.total .. ',' .. t.commands[1].name .. ',' .. tostring(t.commands[1].can_unlearn))\n" +
                "  ffxu.log('un=' .. #c.unlearned .. ',' .. c.unlearned[1].name .. ',' .. tostring(c.unlearned[1].can_learn))\n" +
                "  local s = ffxu.abilities.selection()\n" +
                "  ffxu.log('sel=' .. s.character .. ',' .. s.name .. ',' .. tostring(s.can_unlearn) .. ',' .. s.refuse)\n" +
                "  local k = ffxu.abilities.kept()\n" +
                "  ffxu.log('kept=' .. #k .. ',' .. k[1][1])\n" +
                "  local r = ffxu.abilities.command(1, 0x3040)\n" +
                "  ffxu.log('cmd=' .. r.name .. ',' .. tostring(r.can_unlearn) .. ',' .. r.refuse)\n" +
                "  local ok = pcall(function() t.learned = 9 end)\n" +
                "  ffxu.log('ro=' .. tostring(ok))\n" +
                "  local bad = pcall(function() ffxu.abilities.command(0, 5) end)\n" +
                "  ffxu.log('bad=' .. tostring(bad))\n" +
                "end)\n", 30);
            var host = Load();
            var mod = host.Find("reader");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(LoggedText("reader", "nogame=nil,nil,nil"), Is.True);

            _services.GameLoaded = true;
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(LoggedText("reader", "char=Tidus,skill,2/3,Cmd-3006,true"), Is.True, string.Join("\n", _services.Logged));
            Assert.That(LoggedText("reader", "un=1,Cmd-3016,true"), Is.True);
            Assert.That(LoggedText("reader", "sel=Tidus,Cmd-3006,false,the last learned ability in its tab"), Is.True);
            Assert.That(LoggedText("reader", "kept=7,12310"), Is.True);
            Assert.That(LoggedText("reader", "cmd=Cmd-3040,false,abilities a character starts with stay"), Is.True);
            Assert.That(LoggedText("reader", "ro=false"), Is.True);
            Assert.That(LoggedText("reader", "bad=false"), Is.True, "a command id outside 0x3000..0x3fff is an error");
        }

        // ---- cheats: gate, queue, answer ---------------------------------------------------------------------------

        [Test]
        public void UnlearnIsRefusedWithCheatsOffAndQueuedAnsweredAndToastedWithThemOn()
        {
            WriteMod("nocheat", "local ok, err = ffxu.cheats.unlearn_ability(0, 0x3006)\nffxu.log('nc=' .. tostring(ok) .. ':' .. tostring(err))\n", 30);
            WriteMod("curator",
                "ffxu.menu.action('go', 'Go', function()\n" +
                "  local ok, err = ffxu.cheats.unlearn_ability('Tidus', 0x3006, function(r)\n" +
                "    ffxu.log('cb=' .. tostring(r.ok) .. ':' .. tostring(r.name) .. ':' .. tostring(r.learned_after) .. ':' .. tostring(r.tab) .. ':' .. tostring(r.keep and r.keep[1][1]))\n" +
                "  end)\n" +
                "  ffxu.log('q=' .. tostring(ok) .. ':' .. tostring(err))\n" +
                "end)\n", 30, cheats: true);
            var host = Load();
            Assert.That(LoggedText("nocheat", "nc=false:" + ModHost.CheatsNotAsked), Is.True);

            _services.Allowed = false;
            Assert.That(host.RunAction("curator", "go"), Is.Null);
            Assert.That(_services.Applied, Is.Empty, "cheats off: no request reaches the game");
            Assert.That(host.RefusedCheat("curator"), Is.EqualTo(ModHost.CheatsOff));

            _services.Allowed = true;
            Assert.That(host.RunAction("curator", "go"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(1));
            Assert.That(_services.Applied[0], Is.EqualTo("{\"op\":\"set_ability\",\"chr\":0,\"cmd\":12294,\"learned\":false}"));
            Assert.That(host.PendingGrants, Is.EqualTo(1));
            int version = AbilityPageActions.Version;

            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_ability\",\"chr\":0,\"cmd\":12294,\"learned_before\":true,\"learned_after\":false,"
                + "\"changed\":true,\"grid_taught\":true,\"grid_has\":true,\"tab\":{\"kind\":64,\"label\":\"skill\"},\"tab_learned_before\":3,"
                + "\"tab_learned_after\":2,\"page_refreshed\":true,\"rows_before\":5,\"rows_after\":4,\"keep\":[[12294],[],[],[],[],[],[]]}";
            host.PollCheats();
            Assert.That(host.PendingGrants, Is.EqualTo(0));
            Assert.That(LoggedText("curator", "cb=true:Cmd-3006:false:skill:12294"), Is.True, string.Join("\n", _services.Logged));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Mod == "curator" && !t.Error && t.Text.Contains("Cmd-3006 unlearned")));
            Assert.That(AbilityPageActions.Version, Is.GreaterThan(version), "an answer makes the open page ask its row again");
        }

        [Test]
        public void TheGamesRefusalIsToldShortInTheToastAndWholeOnTheMod()
        {
            WriteMod("curator",
                "ffxu.menu.action('go', 'Go', function()\n" +
                "  ffxu.cheats.unlearn_ability(3, 0x3040, function(r) ffxu.log('cb=' .. tostring(r.ok) .. ':' .. tostring(r.error)) end)\n" +
                "end)\n", 30, cheats: true);
            _services.Allowed = true;
            var host = Load();
            Assert.That(host.RunAction("curator", "go"), Is.Null);
            _services.Answers[1] = "{\"ok\":false,\"error\":\"the last learned ability in its tab\"}";
            host.PollCheats();
            Assert.That(LoggedText("curator", "cb=false:the last learned ability in its tab"), Is.True);
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Error && t.Text.Contains("last in its tab")));
            Assert.That(host.RefusedCheat("curator"), Is.EqualTo("the last learned ability in its tab"));

            // refused at once (a full queue on the game thread): no ticket waits
            _services.ApplyRefusal = "not in battle";
            Assert.That(host.RunAction("curator", "go"), Is.Null);
            Assert.That(host.PendingGrants, Is.EqualTo(0));
            Assert.That(host.RefusedCheat("curator"), Is.EqualTo("not in battle"));
        }

        [Test]
        public void LearnAgainAsksForLearnedTrueAndAnUnknownTicketAnswersDropped()
        {
            WriteMod("curator",
                "ffxu.menu.action('go', 'Go', function()\n" +
                "  ffxu.cheats.learn_ability(0, 0x3006, function(r) ffxu.log('cb=' .. tostring(r.ok) .. ':' .. tostring(r.error)) end)\n" +
                "end)\n", 30, cheats: true);
            _services.Allowed = true;
            var host = Load();
            Assert.That(host.RunAction("curator", "go"), Is.Null);
            Assert.That(_services.Applied[0], Does.Contain("\"learned\":true"));
            _services.Answers[1] = null; // the game no longer knows the ticket
            host.PollCheats();
            Assert.That(LoggedText("curator", "cb=false:" + ModHost.DroppedRequest), Is.True);
        }

        [Test]
        public void KeepUnlearnedPushesTheListAndRefusesBadInputOrCheatsOff()
        {
            WriteMod("curator",
                "function push(l) local ok, n = ffxu.cheats.keep_unlearned(l); ffxu.log('k=' .. tostring(ok) .. ':' .. tostring(n)) end\n" +
                "ffxu.menu.action('go', 'Go', function() push({ { 0x3006, 0x3016 }, {}, { 0x3036 } }) end)\n" +
                "ffxu.menu.action('bad', 'Bad', function() local ok = pcall(function() ffxu.cheats.keep_unlearned({ { 5 } }) end); ffxu.log('bad=' .. tostring(ok)) end)\n" +
                "ffxu.menu.action('many', 'Many', function() local ok = pcall(function() ffxu.cheats.keep_unlearned({ {}, {}, {}, {}, {}, {}, {}, {} }) end); ffxu.log('many=' .. tostring(ok)) end)\n",
                30, cheats: true);
            var host = Load();
            _services.Allowed = false;
            host.RunAction("curator", "go");
            Assert.That(_services.Kept, Is.Empty);
            Assert.That(LoggedText("curator", "k=false:" + ModHost.CheatsOff), Is.True);

            _services.Allowed = true;
            host.RunAction("curator", "go");
            Assert.That(_services.Kept, Has.Count.EqualTo(1));
            Assert.That(_services.Kept[0], Is.EqualTo("{\"keep\":[[12294,12310],[],[12342]]}"));
            Assert.That(LoggedText("curator", "k=true:3"), Is.True);
            host.RunAction("curator", "bad");
            Assert.That(LoggedText("curator", "bad=false"), Is.True);
            host.RunAction("curator", "many");
            Assert.That(LoggedText("curator", "many=false"), Is.True);
            Assert.That(_services.Toasts, Has.None.Matches<(string Mod, string Text, bool Error)>(t => t.Text.Contains("keep")), "the list push is logged, not toasted");
        }

        [Test]
        public void TheGameKeepsNothingWhileCheatsAreOffOrTheCuratorModStops()
        {
            // review of B431: the native kept set is the game's, not the mod's. While cheats are off, or once the mod that
            // pushed it stops (switched off, reloaded, all mods off), the game must clear no learned bit again.
            const string Empty = "{\"keep\":[]}", List = "{\"keep\":[[12294,12310],[],[12342]]}";
            WriteMod("curator",
                "ffxu.menu.action('go', 'Go', function() ffxu.cheats.keep_unlearned({ { 0x3006, 0x3016 }, {}, { 0x3036 } }) end)\n",
                30, cheats: true);
            WriteMod("other", "ffxu.log('x')\n", 30, cheats: true);
            _services.Allowed = true;
            var host = Load();
            host.RunAction("curator", "go");
            Assert.That(_services.Kept, Is.EqualTo(new[] { List }));

            host.PollCheats();
            Assert.That(_services.Kept, Has.Count.EqualTo(1), "nothing pushed again while nothing changed");

            _services.Allowed = false;
            host.PollCheats();
            Assert.That(_services.Kept[^1], Is.EqualTo(Empty), "cheats off: the game keeps nothing unlearned");
            host.PollCheats();
            Assert.That(_services.Kept, Has.Count.EqualTo(2), "pushed once per change");

            _services.Allowed = true;
            host.PollCheats();
            Assert.That(_services.Kept[^1], Is.EqualTo(List), "cheats back on: the running mod's list is back at once");

            host.Reload("other");
            Assert.That(_services.Kept[^1], Is.EqualTo(List), "another mod stopping leaves the curator's list");

            _services.KeepRefusal = "the game is not running";
            host.UnloadAll();
            host.PollCheats();
            Assert.That(_services.Kept[^1], Is.EqualTo(List), "the clear failed: nothing recorded yet");
            _services.KeepRefusal = null;
            host.PollCheats();
            Assert.That(_services.Kept[^1], Is.EqualTo(Empty), "mods off: the clear is retried until the game takes it");
            int pushes = _services.Kept.Count;
            host.PollCheats();
            Assert.That(_services.Kept, Has.Count.EqualTo(pushes), "then nothing more");
        }

        // ---- the page action ---------------------------------------------------------------------------------------

        [Test]
        public void PageActionRegistersChecksWithTheRulesAndRunsTheModOnARow()
        {
            WriteMod("curator",
                "ffxu.abilities.page_action('Unlearn', function(sel)\n" +
                "  ffxu.log('ran=' .. sel.chr .. ':' .. sel.cmd .. ':' .. sel.name .. ':' .. sel.character)\n" +
                "  ffxu.cheats.unlearn_ability(sel.chr, sel.cmd)\n" +
                "end, { cheats = true, description = 'Unlearn it' })\n", 30, cheats: true);
            WriteMod("plain", "local ok = pcall(function() ffxu.abilities.page_action('X', function() end, { cheats = true }) end)\nffxu.log('pa=' .. tostring(ok))\n", 30);
            var host = Load();
            Assert.That(LoggedText("plain", "pa=false"), Is.True, "cheats = true actions need cheats = true in mod.toml");
            var mods = new List<ModHost.Mod>();
            host.PageActionMods(mods);
            Assert.That(mods, Has.Count.EqualTo(1));
            Assert.That(mods[0].AbilityPageAction.Label, Is.EqualTo("Unlearn"));
            Assert.That(mods[0].AbilityPageAction.Cheats, Is.True);

            var ok = host.CheckAbility(1, ExtractSpeed);
            Assert.That(ok.Allowed, Is.True);
            Assert.That(ok.Name, Is.EqualTo("Cmd-3006"));
            Assert.That(_services.Asked, Has.Member("command:1:12294"));
            var refused = host.CheckAbility(1, Pray);
            Assert.That(refused.Allowed, Is.False);
            Assert.That(refused.Refused, Is.EqualTo("abilities a character starts with stay"));
            Assert.That(host.CheckAbility(7, ExtractSpeed).Allowed, Is.False, "an aeon (7+) is not a party ability");
            _services.GameLoaded = false;
            Assert.That(host.CheckAbility(0, ExtractSpeed).Allowed, Is.False);
            _services.GameLoaded = true;

            _services.Allowed = false;
            Assert.That(host.RunPageAction("curator", ok), Is.EqualTo(ModHost.CheatsOff), "a cheat action does not even run while cheats are off");
            Assert.That(_services.Applied, Is.Empty);

            _services.Allowed = true;
            Assert.That(host.RunPageAction("curator", ok), Is.Null);
            Assert.That(LoggedText("curator", "ran=1:12294:Cmd-3006:Yuna"), Is.True);
            Assert.That(_services.Applied, Has.Count.EqualTo(1));

            _services.ApplyRefusal = "not while a game menu is open";
            Assert.That(host.RunPageAction("curator", ok), Is.EqualTo("not while a game menu is open"), "a refusal at once is said to the page");

            host.UnloadAll();
            host.PageActionMods(mods);
            Assert.That(mods, Is.Empty, "a stopped mod's page action goes");
        }

        // ---- the bundled mod ---------------------------------------------------------------------------------------

        [Test]
        public void BundledCuratorIsOffByDefaultCheatGatedAndListsKeptAbilitiesPerCharacter()
        {
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods", "ability-curator");
            string tomlText = File.ReadAllText(Path.Combine(bundledDir, "mod.toml"));
            var manifest = ModManifest.Parse(tomlText, "ability-curator", out string err);
            Assert.That(manifest, Is.Not.Null, err);
            Assert.That(manifest.Api, Is.EqualTo(30));
            Assert.That(manifest.Enabled, Is.False, "the bundled curator is opt-in");
            Assert.That(manifest.Cheats, Is.True);
            Assert.That(manifest.KeepStore, Is.True, "the unlearned list lasts across starts");

            string tempDir = Path.Combine(_root, "ability-curator");
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "mod.toml"), tomlText.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(bundledDir, "main.lua"), Path.Combine(tempDir, "main.lua"));
            _services.Allowed = true;
            _services.Sections["selection"] = "{\"page_open\":false,\"list_ready\":false,\"chr\":255,\"rows\":0,\"cursor\":null,\"cmd\":null,"
                + "\"learned\":false,\"can_unlearn\":false,\"refuse\":null,\"kept\":false,\"grid_has\":false}";

            var host = Load();
            var mod = host.Find("ability-curator");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.AbilityPageAction, Is.Not.Null);
            Assert.That(mod.AbilityPageAction.Label, Is.EqualTo("Unlearn"));
            Assert.That(mod.AbilityPageAction.Cheats, Is.True);
            Assert.That(_services.Kept, Has.Count.EqualTo(1), "the kept list is pushed on load");

            var byId = new Dictionary<string, ModMenuSection>();
            foreach (var s in mod.Sections) byId[s.Id] = s;
            Assert.That(byId["status"].RequiresCheats, Is.False);
            for (int chr = 0; chr < 7; chr++)
            {
                Assert.That(byId["chr-" + chr].RequiresCheats, Is.True, "chr " + chr);
                Assert.That(byId["chr-" + chr].Collapsed, Is.True, "an empty list starts folded");
            }

            // unlearn from the page, then the answer puts a "Learn again" row under Tidus
            Assert.That(host.RunPageAction("ability-curator", host.CheckAbility(0, ExtractSpeed)), Is.Null);
            Assert.That(_services.Applied[0], Is.EqualTo("{\"op\":\"set_ability\",\"chr\":0,\"cmd\":12294,\"learned\":false}"));
            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_ability\",\"chr\":0,\"cmd\":12294,\"learned_before\":true,\"learned_after\":false,"
                + "\"changed\":true,\"grid_taught\":true,\"grid_has\":true,\"tab\":{\"kind\":64,\"label\":\"skill\"},\"tab_learned_before\":3,"
                + "\"tab_learned_after\":2,\"page_refreshed\":false,\"rows_before\":0,\"rows_after\":0,\"keep\":[[12294],[],[],[],[],[],[]]}";
            host.PollCheats();
            Assert.That(mod.Running, Is.True, mod.Error);
            ModMenuAction? row = null;
            foreach (var a in mod.Actions) if (a.SectionId == "chr-0") row = a;
            Assert.That(row, Is.Not.Null, "Tidus's section lists the unlearned ability");
            Assert.That(row!.Label, Does.StartWith("Cmd-3006"));
            Assert.That(row.Buttons, Has.Count.EqualTo(1));
            Assert.That(row.Buttons[0].Label, Is.EqualTo("Learn again"));
            foreach (var s in mod.Sections) if (s.Id == "chr-0") Assert.That(s.Collapsed, Is.False);

            // Learn again
            Assert.That(host.RunActionButton("ability-curator", row.Id, "learn"), Is.Null);
            Assert.That(_services.Applied[1], Is.EqualTo("{\"op\":\"set_ability\",\"chr\":0,\"cmd\":12294,\"learned\":true}"));
            _services.Answers[2] = "{\"ok\":true,\"op\":\"set_ability\",\"chr\":0,\"cmd\":12294,\"learned_before\":false,\"learned_after\":true,"
                + "\"changed\":true,\"grid_taught\":true,\"grid_has\":true,\"tab\":{\"kind\":64,\"label\":\"skill\"},\"tab_learned_before\":2,"
                + "\"tab_learned_after\":3,\"page_refreshed\":false,\"rows_before\":0,\"rows_after\":0,\"keep\":[[],[],[],[],[],[],[]]}";
            host.PollCheats();
            bool still = false;
            foreach (var a in mod.Actions) if (a.SectionId == "chr-0") still = true;
            Assert.That(still, Is.False, "learned again: the row goes");
        }

        // ---- the page's action button and key ----------------------------------------------------------------------

        private static AbilitiesState TidusPage(int cursorRow)
        {
            var s = new AbilitiesState
            {
                Update = 10, Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagListReady, Chr = 0, Members = 3,
                Mp = 10, MaxMp = 20, CtrlState = AbilitiesState.CtrlList, CursorRow = cursorRow, Column = 0, VisibleLines = 6,
                TopLine = 0, Lines = 2, PlayerPos = 0,
            };
            s.Players[0] = 0; s.Players[1] = 1; s.Players[2] = 2;
            s.Rows[0] = new AbilitiesRow { Id = Steal, Category = AbilitiesState.CategorySkill };
            s.Rows[1] = new AbilitiesRow { Id = Cure, Category = AbilitiesState.CategoryWhite, Mp = 4 };
            s.Rows[2] = new AbilitiesRow { Id = ExtractSpeed, Category = AbilitiesState.CategorySkill };
            s.RowCount = 3;
            return s;
        }

        private sealed class PageText : IAbilitiesText
        {
            public string Kernel(int id, string fallback) => $"k{id:x4}";
            public string KernelHelp(int id) => "";
            public string Raw(byte[] bytes, int length) => "";
            public string Member(int chr) => chr == 0 ? "Tidus" : "#" + chr;
        }

        [Test]
        public void ThePageShowsTheActionGreysARefusalAndNeedsASecondPressToRun()
        {
            var runs = new List<AbilityPageSelection>();
            var action = new AbilityPageAction
            {
                ModId = "m", ModName = "M", Label = "Unlearn", Cheats = true,
                Check = (chr, cmd) => new AbilityPageSelection(chr, cmd, "Name" + cmd.ToString("x4"), cmd != Steal, cmd == Steal ? "the last learned ability in its tab" : ""),
                Run = sel => { runs.Add(sel); return null; },
            };
            AbilityPageActions.Set(new[] { action }, cheatsAllowed: true);
            var page = new AbilitiesPage(new VisualElement(), null);

            page.RenderStagedForTest(TidusPage(cursorRow: 0), null, new PageText(), classic: false); // cursor on Steal
            page.SyncActionForTest(0);
            Assert.That(page.ActionButtonForTest.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(page.ActionButtonForTest.text, Is.EqualTo("Unlearn Name3036"));
            Assert.That(page.ActionButtonForTest.enabledSelf, Is.False, "a refused row greys the action");
            Assert.That(page.HintTextForTest, Does.Contain("the last learned ability in its tab"));
            page.PressActionForTest();
            Assert.That(page.ActionArmedForTest, Is.False);
            Assert.That(runs, Is.Empty);

            var s = TidusPage(cursorRow: 1); // row 2 (column 0, row 1) = Extract Speed
            page.RenderStagedForTest(s, null, new PageText(), classic: true);
            page.SyncActionForTest(0);
            Assert.That(page.ActionButtonForTest.text, Is.EqualTo("Unlearn Name3006"));
            Assert.That(page.ActionButtonForTest.enabledSelf, Is.True);
            page.PressActionForTest();
            Assert.That(page.ActionArmedForTest, Is.True, "the first press arms");
            Assert.That(page.ActionButtonForTest.text, Does.StartWith("Confirm:"));
            Assert.That(runs, Is.Empty, "nothing runs on the first press");
            page.PressActionForTest();
            Assert.That(runs, Has.Count.EqualTo(1), "the second press runs");
            Assert.That(runs[0].Chr, Is.EqualTo(0));
            Assert.That(runs[0].Cmd, Is.EqualTo(ExtractSpeed));
            Assert.That(page.ActionArmedForTest, Is.False);
            Assert.That(page.HintTextForTest, Does.Contain("asked the game"));

            // an armed confirm lapses after its window, or when the cursor moves
            page.PressActionForTest();
            Assert.That(page.ActionArmedForTest, Is.True);
            page.SyncActionForTest(1e6);
            Assert.That(page.ActionArmedForTest, Is.False, "the confirm lapses");
            page.PressActionForTest();
            page.RenderStagedForTest(TidusPage(cursorRow: 0), null, new PageText(), classic: false);
            page.SyncActionForTest(0);
            Assert.That(page.ActionArmedForTest, Is.False, "another row lapses the confirm");
            Assert.That(runs, Has.Count.EqualTo(1));
        }

        [Test]
        public void TheActionAllocatesNothingPerFrameWhileThePageSitsStill()
        {
            // review of B431: SyncAction runs every frame the page is open; a still page (allowed row, refused row, armed
            // confirm, cheats off) must build no strings.
            var action = new AbilityPageAction
            {
                ModId = "m", ModName = "M", Label = "Unlearn", Cheats = true,
                Check = (chr, cmd) => new AbilityPageSelection(chr, cmd, "Name" + cmd.ToString("x4"), cmd != Steal, cmd == Steal ? "the last learned ability in its tab" : ""),
                Run = _ => null,
            };
            AbilityPageActions.Set(new[] { action }, cheatsAllowed: true);
            var page = new AbilitiesPage(new VisualElement(), null);
            void Still(string what)
            {
                page.SyncActionForTest(0); page.SyncActionForTest(0); // warm: the first sync after a change may build text
                // GC.GetAllocatedBytesForCurrentThread reads 0 in the editor's Mono; the profiler's GC.Alloc count does not
                int allocs = Allocations.Least(() => { for (int i = 0; i < 100; i++) page.SyncActionForTest(0); });
                Assert.That(allocs, Is.EqualTo(0), what + ": 100 still frames allocate nothing");
            }
            page.RenderStagedForTest(TidusPage(cursorRow: 1), null, new PageText(), classic: false);
            Still("an allowed row");
            page.PressActionForTest();
            Assert.That(page.ActionArmedForTest, Is.True);
            Still("an armed confirm");
            page.RenderStagedForTest(TidusPage(cursorRow: 0), null, new PageText(), classic: false);
            Still("a refused row");
            AbilityPageActions.Set(new[] { action }, cheatsAllowed: false);
            Still("cheats off");
        }

        [Test]
        public void TheActionIsGreyedWithCheatsOffAndHiddenWithoutAModOrInTheTargetWindow()
        {
            var runs = 0;
            var action = new AbilityPageAction
            {
                ModId = "m", ModName = "M", Label = "Unlearn", Cheats = true,
                Check = (chr, cmd) => new AbilityPageSelection(chr, cmd, "N", true, ""),
                Run = _ => { runs++; return null; },
            };
            AbilityPageActions.Set(new[] { action }, cheatsAllowed: false);
            var page = new AbilitiesPage(new VisualElement(), null);
            page.RenderStagedForTest(TidusPage(cursorRow: 1), null, new PageText(), classic: false);
            page.SyncActionForTest(0);
            Assert.That(page.ActionButtonForTest.enabledSelf, Is.False, "cheats off greys a cheat action");
            Assert.That(page.HintTextForTest, Does.Contain("cheat mods are off"));
            page.PressActionForTest();
            page.PressActionForTest();
            Assert.That(runs, Is.EqualTo(0));

            var target = TidusPage(cursorRow: 1);
            target.Flags |= AbilitiesState.FlagTargetOpen;
            page.RenderStagedForTest(target, null, new PageText(), classic: false);
            page.SyncActionForTest(0);
            Assert.That(page.ActionButtonForTest.style.display.value, Is.EqualTo(DisplayStyle.None), "no action while a target is picked");

            AbilityPageActions.Set(null, cheatsAllowed: true);
            page.RenderStagedForTest(TidusPage(cursorRow: 1), null, new PageText(), classic: false);
            page.SyncActionForTest(0);
            Assert.That(page.ActionButtonForTest.style.display.value, Is.EqualTo(DisplayStyle.None), "no mod, no action");
        }

        [Test]
        public void AbilityActionKeyIsZAndPadSquareAndRebindableWithoutMenuKeys()
        {
            var prefs = new UserSettings();
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.AbilityAction), Is.EqualTo(Key.Z));
            Assert.That(FfxuKeys.Info(FfxuAction.AbilityAction).Pad, Is.EqualTo("West"));
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.AbilityAction, Key.Z), Is.Null, "Z is shared with the Equip page's mark: another menu");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.AbilityAction, Key.C), Is.Not.Null, "Confirm stays the game's");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.AbilityAction, Key.X), Is.Not.Null, "Cancel stays the game's");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.AbilityAction, Key.UpArrow), Is.Not.Null);
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.AbilityAction, Key.S), Is.Not.Null, "L1 switches member");
            Assert.That(FfxuKeys.Bind(prefs, FfxuAction.AbilityAction, Key.K, out string? conflict), Is.True, conflict);
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.AbilityAction), Is.EqualTo(Key.K));
        }
    }
}
