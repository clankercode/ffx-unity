// FFXU (lane B416, save-editor-1): EditMode tests for mod API 26 (ffxu.save, ffxu.cheats.save_*, opts.cheats section
// locking), the bundled save-editor mod's sections and zero per-frame allocation, and ModActionsView cheats-off folding.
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
    public sealed class SaveEditorTests
    {
        private string _root;
        private FakeSaveServices _services;
        private GameObject _uiHost;
        private PauseView _pauseView;

        private const string SamplePartyJson =
            "{\"members\":[" +
            "{\"index\":0,\"name\":\"Tidus\",\"flags\":17,\"can_join\":true,\"left\":false,\"fixed\":false,\"ever_joined\":true,\"location\":\"front\",\"slot\":0}," +
            "{\"index\":1,\"name\":\"Yuna\",\"flags\":17,\"can_join\":true,\"left\":false,\"fixed\":false,\"ever_joined\":true,\"location\":\"front\",\"slot\":1}," +
            "{\"index\":2,\"name\":\"Auron\",\"flags\":17,\"can_join\":true,\"left\":false,\"fixed\":false,\"ever_joined\":true,\"location\":\"reserve\",\"slot\":3}," +
            "{\"index\":3,\"name\":\"Kimahri\",\"flags\":17,\"can_join\":true,\"left\":false,\"fixed\":false,\"ever_joined\":true,\"location\":\"reserve\",\"slot\":4}," +
            "{\"index\":4,\"name\":\"Wakka\",\"flags\":17,\"can_join\":true,\"left\":false,\"fixed\":false,\"ever_joined\":true,\"location\":\"front\",\"slot\":2}," +
            "{\"index\":5,\"name\":\"Lulu\",\"flags\":17,\"can_join\":true,\"left\":false,\"fixed\":false,\"ever_joined\":true,\"location\":\"reserve\",\"slot\":5}," +
            "{\"index\":6,\"name\":\"Rikku\",\"flags\":16,\"can_join\":false,\"left\":false,\"fixed\":false,\"ever_joined\":true,\"location\":\"none\",\"slot\":null}" +
            "],\"front\":[0,1,4],\"reserve\":[2,3,5],\"aeons\":[" +
            "{\"index\":8,\"name\":\"Valefor\",\"can_join\":true,\"ever_joined\":true}" +
            "]}";

        private const string SampleOmegaJson =
            "{\"current_map\":258,\"in_omeg00\":true,\"in_omeg01\":false,\"last_save_sphere_omega\":true," +
            "\"minigame_count\":2,\"minigame_next_reward\":\"#3: Wakka Weapon (Magic Counter, Counterattack)\"," +
            "\"minigame_rewards\":[\"#1: Lv. 4 Key Sphere x1\"]," +
            "\"chests\":[" +
            "{\"id\":\"omeg00_south\",\"area\":\"omega_ruins\",\"room\":\"omeg00\",\"map\":258,\"label\":\"South Alcove (2 chests)\",\"workers\":[9,10],\"opened\":true,\"gives\":\"12-chest minigame\",\"cluster_size\":2,\"minigame\":true,\"save_offset\":958,\"bit_mask\":8}," +
            "{\"id\":\"omeg00_west\",\"area\":\"omega_ruins\",\"room\":\"omeg00\",\"map\":258,\"label\":\"West Alcove (3 chests)\",\"workers\":[11,12,13],\"opened\":false,\"gives\":\"12-chest minigame\",\"cluster_size\":3,\"minigame\":true,\"save_offset\":958,\"bit_mask\":16}," +
            "{\"id\":\"omeg00_northwest\",\"area\":\"omega_ruins\",\"room\":\"omeg00\",\"map\":258,\"label\":\"Northwest Alcove (3 chests)\",\"workers\":[14,15,16],\"opened\":false,\"gives\":\"12-chest minigame\",\"cluster_size\":3,\"minigame\":true,\"save_offset\":958,\"bit_mask\":32}," +
            "{\"id\":\"omeg00_north\",\"area\":\"omega_ruins\",\"room\":\"omeg00\",\"map\":258,\"label\":\"North Alcove (4 chests)\",\"workers\":[17,18,19,20],\"opened\":false,\"gives\":\"12-chest minigame\",\"cluster_size\":4,\"minigame\":true,\"save_offset\":958,\"bit_mask\":64}," +
            "{\"id\":\"omeg00_center\",\"area\":\"omega_ruins\",\"room\":\"omeg00\",\"map\":258,\"label\":\"Center Platform\",\"workers\":[21],\"opened\":false,\"gives\":\"Teleport Sphere x1\",\"cluster_size\":1,\"minigame\":false,\"save_offset\":958,\"bit_mask\":128}," +
            "{\"id\":\"omeg01_lower\",\"area\":\"omega_ruins\",\"room\":\"omeg01\",\"map\":271,\"label\":\"Inner Ruins Lower Path\",\"workers\":[10],\"opened\":false,\"gives\":\"Friend Sphere x1\",\"cluster_size\":1,\"minigame\":false,\"save_offset\":959,\"bit_mask\":1}," +
            "{\"id\":\"omeg01_upper\",\"area\":\"omega_ruins\",\"room\":\"omeg01\",\"map\":271,\"label\":\"Inner Ruins Upper Platform\",\"workers\":[11],\"opened\":true,\"gives\":\"Magic Sphere x1\",\"cluster_size\":1,\"minigame\":false,\"save_offset\":959,\"bit_mask\":2}" +
            "],\"flags\":[" +
            "{\"id\":\"omeg00_intro\",\"room\":\"omeg00\",\"map\":258,\"label\":\"Intro cutscene watched\",\"set\":true,\"writable\":false,\"save_offset\":958,\"bit_mask\":1,\"note\":\"omeg0000 w30\"}," +
            "{\"id\":\"omeg00_ultima_weapon\",\"room\":\"omeg00\",\"map\":258,\"label\":\"Ultima Weapon defeated\",\"set\":false,\"writable\":false,\"save_offset\":958,\"bit_mask\":2,\"note\":\"omeg0000 w45\"}," +
            "{\"id\":\"omeg01_omega_weapon\",\"room\":\"omeg01\",\"map\":271,\"label\":\"Omega Weapon defeated\",\"set\":false,\"writable\":false,\"save_offset\":958,\"bit_mask\":4,\"note\":\"omeg0100\"}," +
            "{\"id\":\"omega_airship_unlocked\",\"room\":\"hiku21\",\"map\":382,\"label\":\"Airship destination unlocked\",\"set\":true,\"writable\":false,\"save_offset\":3201,\"bit_mask\":4,\"note\":\"hiku2100\"}," +
            "{\"id\":\"omeg00_primer_26\",\"room\":\"omeg00\",\"map\":258,\"label\":\"Al Bhed Primer Vol. XXVI\",\"set\":false,\"writable\":false,\"save_offset\":15635,\"bit_mask\":2,\"note\":\"omeg0000 w29\"}" +
            "]}";

        private const string SampleRonsoJson =
            "{\"kimahri_joined\":true,\"unlocked_count\":3,\"total\":12,\"rages\":[" +
            "{\"cmd\":12392,\"unlocked\":true,\"starting\":true,\"save_offset\":15725,\"bit_mask\":1}," +
            "{\"cmd\":12393,\"unlocked\":true,\"starting\":true,\"save_offset\":15725,\"bit_mask\":2}," +
            "{\"cmd\":12394,\"unlocked\":true,\"starting\":false,\"save_offset\":15725,\"bit_mask\":4}," +
            "{\"cmd\":12395,\"unlocked\":false,\"starting\":false,\"save_offset\":15725,\"bit_mask\":8}," +
            "{\"cmd\":12396,\"unlocked\":false,\"starting\":false,\"save_offset\":15725,\"bit_mask\":16}," +
            "{\"cmd\":12397,\"unlocked\":false,\"starting\":false,\"save_offset\":15725,\"bit_mask\":32}," +
            "{\"cmd\":12398,\"unlocked\":false,\"starting\":false,\"save_offset\":15725,\"bit_mask\":64}," +
            "{\"cmd\":12399,\"unlocked\":false,\"starting\":false,\"save_offset\":15725,\"bit_mask\":128}," +
            "{\"cmd\":12400,\"unlocked\":false,\"starting\":false,\"save_offset\":15726,\"bit_mask\":1}," +
            "{\"cmd\":12401,\"unlocked\":false,\"starting\":false,\"save_offset\":15726,\"bit_mask\":2}," +
            "{\"cmd\":12402,\"unlocked\":false,\"starting\":false,\"save_offset\":15726,\"bit_mask\":4}," +
            "{\"cmd\":12403,\"unlocked\":false,\"starting\":false,\"save_offset\":15726,\"bit_mask\":8}" +
            "]}";

        private const string SampleItemsJson =
            "{\"capacity\":112,\"used\":3,\"free\":109,\"first_free\":3,\"held\":[" +
            "{\"slot\":0,\"item\":8192,\"count\":5},{\"slot\":1,\"item\":8193,\"count\":0},{\"slot\":2,\"item\":8204,\"count\":99}" +
            "],\"ids\":[8192,8193,8194,8204]}";

        private const string SampleKeyItemsJson =
            "{\"total\":52,\"held\":2,\"items\":[" +
            "{\"id\":40960,\"held\":true,\"story\":false},{\"id\":40961,\"held\":false,\"story\":false}," +
            "{\"id\":40963,\"held\":true,\"story\":true},{\"id\":40966,\"held\":false,\"story\":true}" +
            "]}";

        private const string SamplePrimersJson =
            "{\"known_mask\":3,\"known_count\":2,\"counter\":2,\"primers\":[" +
            "{\"n\":1,\"item\":40964,\"known\":true,\"held\":true},{\"n\":2,\"item\":40965,\"known\":true,\"held\":true}," +
            "{\"n\":3,\"item\":40966,\"known\":false,\"held\":false}" +
            "]}";

        internal sealed class FakeSaveServices : IModServices, IModCheats, IModItemCheats, IModSaveEditor, IModBlitzScorers, IModBlitzTechNames
        {
            public bool Allowed;
            public bool GameLoaded = true;
            public string PartyJson = SamplePartyJson;
            public string OmegaJson = SampleOmegaJson;
            public string RonsoJson = SampleRonsoJson;
            public string ItemsJson = SampleItemsJson;
            public string KeyItemsJson = SampleKeyItemsJson;
            public string PrimersJson = SamplePrimersJson;
            public string ApplyRefusal;
            public readonly List<string> Applied = new List<string>();
            public readonly Dictionary<long, string> Answers = new Dictionary<long, string>();
            public readonly List<(string Mod, string Text, bool Error)> Logged = new List<(string, string, bool)>();
            public readonly List<(string Mod, string Text, bool Error)> Toasts = new List<(string, string, bool)>();
            private long _nextTicket = 1;

            public string StatsJson = "", AbilitiesJson = ""; // lane B484: "stats:N" and "abilities:N" answer these
            public string GearJson = ""; // lane B499: "gear" answers this
            // lane B518 (save-editor-5): the bundled save editor's names; "blitzball" answers BlitzJson
            public string BlitzJson = "";
            public readonly Dictionary<int, string> BlitzPlayerNames = new Dictionary<int, string> { { 0, "Tidus" }, { 2, "Wakka" } };
            public readonly Dictionary<int, string> BlitzTeamNames = new Dictionary<int, string> { { 0, "Luca Goers" }, { 5, "Besaid Aurochs" }, { 255, "Free agents" } };
            public readonly Dictionary<int, string> BlitzTechNames = new Dictionary<int, string> { { 1, "Sphere Shot" }, { 3, "Venom Shot" }, { 17, "Jecht Shot" }, { 31, "Wither Shot" } };
            public FFXU.Runtime.UI.Blitz.BlitzScorers ReadBlitzScorers() => new FFXU.Runtime.UI.Blitz.BlitzScorers();
            public string ResolveBlitzPlayerName(int playerId) => BlitzPlayerNames.TryGetValue(playerId, out string n) ? n : "#" + playerId;
            public string ResolveBlitzTeamName(int teamId) => BlitzTeamNames.TryGetValue(teamId, out string n) ? n : "";
            public string ResolveBlitzTechName(int techId) => BlitzTechNames.TryGetValue(techId, out string n) ? n : "";
            public void SetBlitzCardSection(string modId, string sectionId, string title, string emptyText, bool standalone,
                IReadOnlyList<FFXU.Runtime.UI.Blitz.BlitzCardRow> rows) { }
            public bool ClearBlitzCardSection(string modId, string sectionId) => false;
            public bool CheatsAllowed => Allowed;
            public void Log(string modId, string message, bool error) => Logged.Add((modId, message, error));
            public void Toast(string modId, string message, bool error) => Toasts.Add((modId, message, error));
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => null;
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public string ReadKernelJson(string table, int id, out string error) { error = "unused"; return null; }
            public string ReadMessage(string document, string key, out string error) { error = "unused"; return null; }
            public ModFireState ReadFireState() => default;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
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

            public bool SaveEditorState(string section, out string json)
            {
                if (!GameLoaded) { json = ""; return false; }
                if (section == "party") { json = PartyJson; return true; }
                if (section == "omega") { json = OmegaJson; return true; }
                if (section == "ronso") { json = RonsoJson; return true; }
                if (section == "items") { json = ItemsJson; return true; }
                if (section == "key_items") { json = KeyItemsJson; return true; }
                if (section == "primers") { json = PrimersJson; return true; }
                if (section == "blitzball") { json = BlitzJson; return json.Length > 0; } // lane B518
                // lane B484: one sample for every character; nothing read while the field is empty
                if (section == "gear") { json = GearJson; return json.Length > 0; } // lane B499
                if (section.StartsWith("stats:", StringComparison.Ordinal)) { json = StatsJson; return json.Length > 0; }
                if (section.StartsWith("abilities:", StringComparison.Ordinal)) { json = AbilitiesJson; return json.Length > 0; }
                json = "";
                return false;
            }

            public long SaveEditorApply(string requestJson, out string error)
            {
                error = ApplyRefusal ?? "";
                if (ApplyRefusal != null) return 0;
                Applied.Add(requestJson);
                return _nextTicket++;
            }

            public int SaveEditorResult(long ticket, out string json)
            {
                if (Answers.TryGetValue(ticket, out json))
                {
                    Answers.Remove(ticket);
                    return json == null ? -1 : 1;
                }
                json = "";
                return 0;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-save-editor-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _services = new FakeSaveServices();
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
            var host = new ModHost(_services, new ModState());
            host.LoadAll(_root);
            return host;
        }

        [Test]
        public void Api26IsGatedAndOlderModsDoNotSeeSaveApisOrSectionCheatsFlag()
        {
            WriteMod("old25",
                "ffxu.log('save=' .. tostring(ffxu.save) .. ' join=' .. tostring(ffxu.cheats.save_set_party_join))\n" +
                "ffxu.menu.section('s', 'Sec', { cheats = true })\n" +
                "ffxu.menu.action('a', 'Act', function() end, { section = 's' })\n", 25, cheats: true);
            WriteMod("new26",
                "ffxu.log('save=' .. type(ffxu.save) .. ' ronso=' .. type(ffxu.save.ronso) .. ' join=' .. type(ffxu.cheats.save_set_party_join) .. ' slot=' .. type(ffxu.cheats.save_set_party_slot) .. ' chest=' .. type(ffxu.cheats.save_set_chest) .. ' reset=' .. type(ffxu.cheats.save_reset_omega_minigame) .. ' rage=' .. type(ffxu.cheats.save_set_ronso_rage))\n" +
                "ffxu.menu.section('s', 'Sec', { cheats = true })\n" +
                "ffxu.menu.action('a', 'Act', function() end, { section = 's' })\n", 26, cheats: true);

            var host = Load();
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(26));
            var old25 = host.Find("old25");
            var new26 = host.Find("new26");
            Assert.That(old25.Running, Is.True, old25.Error);
            Assert.That(new26.Running, Is.True, new26.Error);
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "old25" && l.Text == "save=nil join=nil"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "new26" && l.Text == "save=table ronso=function join=function slot=function chest=function reset=function rage=function"));
            Assert.That(old25.Sections[0].RequiresCheats, Is.False, "API 25 ignores opts.cheats");
            Assert.That(new26.Sections[0].RequiresCheats, Is.True, "API 26 records opts.cheats");
        }

        [Test]
        public void SaveReadTablesAreNilWithoutGameAndReadOnlyWhenLoaded()
        {
            _services.GameLoaded = false;
            WriteMod("reader",
                "local p0, o0, r0 = ffxu.save.party(), ffxu.save.omega(), ffxu.save.ronso()\n" +
                "ffxu.log('nogame=' .. tostring(p0) .. ',' .. tostring(o0) .. ',' .. tostring(r0))\n" +
                "ffxu.on('map_loaded', function()\n" +
                "  local p, o, r = ffxu.save.party(), ffxu.save.omega(), ffxu.save.ronso()\n" +
                "  ffxu.log('party=' .. #p.members .. ',' .. p.members[1].name .. ',' .. tostring(p.members[7].can_join) .. ',aeons=' .. #p.aeons)\n" +
                "  ffxu.log('omega=' .. #o.chests .. ',' .. o.chests[1].id .. ',' .. tostring(o.chests[1].opened) .. ',v31=' .. tostring(o.minigame_count))\n" +
                "  ffxu.log('ronso=' .. #r.rages .. ',' .. r.rages[1].name .. ',' .. tostring(r.rages[1].starting) .. ',' .. tostring(r.rages[12].unlocked))\n" +
                "  local ok1 = pcall(function() p.members[1].can_join = false end)\n" +
                "  local ok2 = pcall(function() o.chests[1].opened = false end)\n" +
                "  local ok3 = pcall(function() r.rages[1].unlocked = false end)\n" +
                "  ffxu.log('ro=' .. tostring(ok1) .. ',' .. tostring(ok2) .. ',' .. tostring(ok3))\n" +
                "end)\n", 26);

            var host = Load();
            var mod = host.Find("reader");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "nogame=nil,nil,nil"));

            _services.GameLoaded = true;
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "party=7,Tidus,false,aeons=1"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "omega=7,omeg00_south,true,v31=2"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "ronso=12,Cmd-3068,true,false"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "ro=false,false,false"));
        }

        [Test]
        public void CheatWritesGateQueueAnswerAndToast()
        {
            WriteMod("nocheat",
                "local ok, err = ffxu.cheats.save_set_chest('omeg00_center', true)\n" +
                "ffxu.log('nc=' .. tostring(ok) .. ':' .. tostring(err))\n", 26, cheats: false);
            WriteMod("editor",
                "ffxu.menu.action('go', 'Go', function()\n" +
                "  local ok, err = ffxu.cheats.save_set_party_join('yuna', false, function(r)\n" +
                "    ffxu.log('cb=' .. tostring(r.ok) .. ':' .. tostring(r.name or r.error))\n" +
                "  end)\n" +
                "  ffxu.log('q=' .. tostring(ok) .. ':' .. tostring(err))\n" +
                "end)\n", 26, cheats: true);

            var host = Load();
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "nocheat" && l.Text.Contains(ModHost.CheatsNotAsked)));

            // Allow cheat mods OFF -> refused with toast and no native call
            _services.Allowed = false;
            Assert.That(host.RunAction("editor", "go"), Is.Null);
            Assert.That(_services.Applied, Is.Empty);
            Assert.That(host.RefusedCheat("editor"), Is.EqualTo(ModHost.CheatsOff));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Mod == "editor" && t.Error && t.Text.Contains(ModHost.CheatsOffToast)));

            // Allow cheat mods ON -> queued, answered via PollCheats with callback + toast
            _services.Allowed = true;
            Assert.That(host.RunAction("editor", "go"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(1));
            Assert.That(_services.Applied[0], Does.Contain("\"op\":\"set_party_join\"").And.Contain("\"chr\":1").And.Contain("\"can_join\":false"));
            Assert.That(host.PendingGrants, Is.EqualTo(1));

            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_party_join\",\"chr\":1,\"name\":\"Yuna\",\"can_join_before\":true,\"can_join_after\":false,\"changed\":true,\"front\":[0,4,null],\"reserve\":[2,3,5]}";
            host.PollCheats();
            Assert.That(host.PendingGrants, Is.EqualTo(0));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "editor" && l.Text == "cb=true:Yuna"));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Mod == "editor" && !t.Error && t.Text.Contains("Yuna removed")));
        }

        [Test]
        public void BundledSaveEditorModLoadsSectionsAndRespectsCheatsOffFoldAndGreyRule()
        {
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods", "save-editor");
            string tomlText = File.ReadAllText(Path.Combine(bundledDir, "mod.toml"));
            var manifest = ModManifest.Parse(tomlText, "save-editor", out string err);
            Assert.That(manifest, Is.Not.Null, err);
            Assert.That(manifest.Api, Is.EqualTo(47), "the bundled Save Editor asks for API 47 (lane B518)");
            Assert.That(manifest.Enabled, Is.False, "bundled save-editor must be opt-in (enabled = false)");
            Assert.That(manifest.Cheats, Is.True, "bundled save-editor must declare cheats = true");

            // Copy into temp folder with enabled = true so ModHost runs it
            string tempDir = Path.Combine(_root, "save-editor");
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "mod.toml"), tomlText.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(bundledDir, "main.lua"), Path.Combine(tempDir, "main.lua"));

            var host = Load();
            var mod = host.Find("save-editor");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Sections, Has.Count.EqualTo(10)); // 9 entries before slice 2; slice 3's "gear" and slice 5's "blitzball" bring it to 10
            Assert.That(mod.Actions.Count, Is.LessThanOrEqualTo(ModHost.MaxActions));

            // Verify edit sections require cheats while status + omega-progress do not
            var byId = new Dictionary<string, ModMenuSection>();
            foreach (var s in mod.Sections) byId[s.Id] = s;
            Assert.That(byId["status"].RequiresCheats, Is.False);
            Assert.That(byId["party"].RequiresCheats, Is.True);
            Assert.That(byId["ronso-rages"].RequiresCheats, Is.True);
            Assert.That(byId["omega-minigame"].RequiresCheats, Is.True);
            Assert.That(byId["omega-chests"].RequiresCheats, Is.True);
            Assert.That(byId["omega-progress"].RequiresCheats, Is.False);
            Assert.That(byId["items-key-primers"].RequiresCheats, Is.True);
            Assert.That(byId["attributes"].RequiresCheats, Is.True); // lane B484
            Assert.That(byId["blitzball"].RequiresCheats, Is.True); // lane B518

            // Publish into ModActionsView with cheats OFF: edit sections must be collapsed & greyed (locked)
            _uiHost = new GameObject("SaveEditorViewTest");
            var ui = _uiHost.AddComponent<Ui>();
            _pauseView = new PauseView(new VisualElement(), ui);
            _pauseView.OpenForTest();

            PublishFromMod(mod, cheatsAllowed: false);
            _pauseView.TickOpen(null, false);
            _pauseView.SelectHome(PauseView.HomeRow.Mods);
            var page = _pauseView.ModsViewForTest;
            Assert.That(page.IsRichActions, Is.True);
            Assert.That(page.IsSectionLocked("party"), Is.True);
            Assert.That(page.IsSectionCollapsed("party"), Is.True);
            Assert.That(page.IsSectionLocked("ronso-rages"), Is.True);
            Assert.That(page.IsSectionCollapsed("ronso-rages"), Is.True);
            Assert.That(page.IsSectionLocked("omega-minigame"), Is.True);
            Assert.That(page.IsSectionCollapsed("omega-minigame"), Is.True);
            Assert.That(page.IsSectionLocked("omega-chests"), Is.True);
            Assert.That(page.IsSectionCollapsed("omega-chests"), Is.True);
            Assert.That(page.IsSectionLocked("items-key-primers"), Is.True);
            Assert.That(page.IsSectionCollapsed("items-key-primers"), Is.True);
            Assert.That(page.IsSectionLocked("attributes"), Is.True); // lane B484
            Assert.That(page.IsSectionCollapsed("attributes"), Is.True);
            Assert.That(page.IsSectionLocked("blitzball"), Is.True); // lane B518
            Assert.That(page.IsSectionCollapsed("blitzball"), Is.True);
            Assert.That(page.IsSectionLocked("status"), Is.False);
            Assert.That(page.IsSectionCollapsed("status"), Is.False);

            // Find the locked Party Members header and try to expand it -> stays collapsed and writes refusal note
            int partyHeader = -1;
            for (int i = 0; i < page.RowCount; i++)
                if (page.RowText(i).Contains("Party Members")) { partyHeader = i; break; }
            Assert.That(partyHeader, Is.GreaterThanOrEqualTo(0));
            page.Select(partyHeader, true);
            Assert.That(page.IsSectionCollapsed("party"), Is.True, "locked section must not expand while cheats are off");
            Assert.That(ModActions.Note, Does.Contain("cheat mods are off"));

            // Check USS class on locked header element
            var headerEl = page.Root.Q("mod-section-party");
            Assert.That(headerEl, Is.Not.Null);
            Assert.That(headerEl.ClassListContains("pc-mod-section-locked"), Is.True);

            // Right arrow on a locked header must not expand it either (and writes refusal note)
            page.Navigate(false, false, false, true, false, false);
            Assert.That(page.IsSectionCollapsed("party"), Is.True, "Right arrow must not expand a locked section");

            // Filter bar while cheats are OFF must NOT expose locked edit actions as flat runnable rows
            page.TypeFilter("Yuna");
            Assert.That(page.Current, Is.EqualTo(ModActionsView.Level.Filter));
            Assert.That(page.RowCount, Is.EqualTo(0), "locked cheat actions must not appear in Filter while cheats are off");
            page.TypeFilter("Refresh from save block");
            Assert.That(page.RowCount, Is.EqualTo(1), "unlocked read-only actions still match Filter while cheats are off");
            page.TypeFilter("");
            page.Select(0, true); // re-enter Save Editor after clearing filter

            // Turn cheats ON -> republish -> edit sections unlock and expand immediately (and Ronso Rages show dynamic names)
            PublishFromMod(mod, cheatsAllowed: true);
            page.Tick();
            Assert.That(page.IsSectionLocked("party"), Is.False);
            Assert.That(page.IsSectionCollapsed("party"), Is.False);
            Assert.That(page.IsSectionLocked("ronso-rages"), Is.False);
            Assert.That(page.IsSectionCollapsed("ronso-rages"), Is.False);
            Assert.That(page.IsSectionLocked("omega-minigame"), Is.False);
            Assert.That(page.IsSectionCollapsed("omega-minigame"), Is.False);
            Assert.That(page.IsSectionLocked("omega-chests"), Is.False);
            Assert.That(page.IsSectionCollapsed("omega-chests"), Is.False);
            var unlockedEl = page.Root.Q("mod-section-party");
            Assert.That(unlockedEl.ClassListContains("pc-mod-section-locked"), Is.False);
            int ronsoCount = 0;
            for (int i = 0; i < page.RowCount; i++)
                if (page.RowText(i).Contains("Cmd-30")) ronsoCount++;
            Assert.That(ronsoCount, Is.EqualTo(12), "all 12 Ronso Rages must be listed with runtime-resolved command names");

            // Filter bar while cheats are ON exposes matching edit actions
            page.TypeFilter("Yuna");
            Assert.That(page.RowCount, Is.GreaterThan(0), "unlocked cheat actions match Filter when cheats are on");
        }

        [Test]
        public void BundledSaveEditorUsesFallbackNamesBeforeGameLoadsAndRefreshesOnPcMenuOpen()
        {
            _services.GameLoaded = false;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods", "save-editor");
            string tomlText = File.ReadAllText(Path.Combine(bundledDir, "mod.toml"));
            string tempDir = Path.Combine(_root, "save-editor");
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "mod.toml"), tomlText.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(bundledDir, "main.lua"), Path.Combine(tempDir, "main.lua"));

            var host = Load();
            var mod = host.Find("save-editor");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Actions, Has.Some.Matches<ModMenuAction>(a => a.Id == "party-0" && a.Label == "Tidus  [No game]"));
            Assert.That(mod.Actions, Has.Some.Matches<ModMenuAction>(a => a.Id == "ronso-3068" && a.Label == "0x3068  [No game]"));

            // Once a game loads and Esc opens (even without a map change), menu_open("pc") refreshes rows with live names
            _services.GameLoaded = true;
            host.Fire(ModEvent.MenuOpen, "pc");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Actions, Has.Some.Matches<ModMenuAction>(a => a.Id == "party-0" && a.Label == "Tidus  [Front 1]"));
            Assert.That(mod.Actions, Has.Some.Matches<ModMenuAction>(a => a.Id == "ronso-3068" && a.Label == "Cmd-3068  [Starting]"));
        }

        [Test]
        public void AllFiveSaveCheatCallsRefuseWhenCheatsAreOffAndValidateArguments()
        {
            WriteMod("all5",
                "ffxu.menu.action('run', 'Run', function()\n" +
                "  local a, e1 = ffxu.cheats.save_set_party_join(0, false)\n" +
                "  local b, e2 = ffxu.cheats.save_set_party_slot(2, 'front2')\n" +
                "  local c, e3 = ffxu.cheats.save_set_chest('omeg00_center', true)\n" +
                "  local d, e4 = ffxu.cheats.save_reset_omega_minigame()\n" +
                "  local e, e5 = ffxu.cheats.save_set_ronso_rage(0x3073, true)\n" +
                "  ffxu.log(tostring(a)..','..tostring(b)..','..tostring(c)..','..tostring(d)..','..tostring(e))\n" +
                "  local bad1 = pcall(ffxu.cheats.save_set_ronso_rage, 0x3067, true)\n" +
                "  local bad2 = pcall(ffxu.cheats.save_set_party_join, 7, true)\n" +
                "  local bad3 = pcall(ffxu.cheats.save_set_party_slot, 0, 4)\n" +
                "  ffxu.log('bad='..tostring(bad1)..','..tostring(bad2)..','..tostring(bad3))\n" +
                "end)\n", 26, cheats: true);

            _services.Allowed = false;
            var host = Load();
            Assert.That(host.RunAction("all5", "run"), Is.Null);
            Assert.That(_services.Applied, Is.Empty, "none of the 5 save_* cheats may queue while Allow cheat mods is off");
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "all5" && l.Text == "false,false,false,false,false"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "all5" && l.Text == "bad=false,false,false"));
        }

        [Test]
        public void BundledSaveEditorAllocatesNothingPerFrameWhileModsPageIsOpenOrClosed()
        {
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods", "save-editor");
            string tomlText = File.ReadAllText(Path.Combine(bundledDir, "mod.toml"));
            string tempDir = Path.Combine(_root, "save-editor");
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "mod.toml"), tomlText.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(bundledDir, "main.lua"), Path.Combine(tempDir, "main.lua"));

            var host = Load();
            var mod = host.Find("save-editor");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);

            _uiHost = new GameObject("SaveEditorAllocTest");
            var ui = _uiHost.AddComponent<Ui>();
            _pauseView = new PauseView(new VisualElement(), ui);
            PublishFromMod(mod, cheatsAllowed: true);
            var page = _pauseView.ModsViewForTest;

            // Closed Mods page: 0 allocations per frame
            Allocations.None("save-editor + ModsView closed", () =>
            {
                for (int i = 0; i < 60; i++)
                {
                    host.Fire(ModEvent.Update);
                    host.Fire(ModEvent.Frame);
                    host.PollCheats();
                    page.Tick();
                }
            });

            // Open Mods page: 0 allocations per frame
            _pauseView.OpenForTest();
            _pauseView.TickOpen(null, false);
            _pauseView.SelectHome(PauseView.HomeRow.Mods);
            page.Tick();
            Allocations.None("save-editor + ModsView open", () =>
            {
                for (int i = 0; i < 60; i++)
                {
                    host.Fire(ModEvent.Update);
                    host.Fire(ModEvent.Frame);
                    host.PollCheats();
                    page.Tick();
                }
            });
        }

        [Test]
        public void SaveEditorRefusalToastsUseShortForms()
        {
            var cases = new[]
            {
                ("not during a cutscene or while the menu is locked", "Save Editor: cutscene / menu locked"),
                ("the front line must keep at least one member", "Save Editor: front line needs 1+"),
                ("the game refused the party swap", "Save Editor: party swap refused"),
                ("the game refused moving to reserve", "Save Editor: reserve move refused"),
                ("no free reserve slot", "Save Editor: reserve full"),
                ("starting Ronso Rages cannot be locked", "Save Editor: starting Rage stays on"),
                ("too many grants are waiting for the game", "Save Editor: too many grants waiting"),
                ("Kimahri is fixed in the party", "Save Editor: Kimahri is fixed"),
                ("Kimahri is fixed in that slot", "Save Editor: Kimahri is fixed"),
                ("Kimahri cannot leave during this event", "Save Editor: Kimahri locked by event"),
                ("Kimahri is not available to join the party", "Save Editor: Kimahri not joined"),
                (ModHost.CheatsOff, "Save Editor: cheats are off"),
                (ModHost.SaveItemsFull, "Save Editor: inventory full"),
                (ModHost.SaveKeyItemConfirm, "Save Editor: press again to confirm"),
            };
            foreach (var (reason, expected) in cases)
            {
                string toast = ModHost.CheatRefusalToast("Save Editor", reason);
                Assert.That(toast, Is.EqualTo(expected), reason);
                Assert.That(ModHost.ToastWidth(toast, bold: true), Is.LessThanOrEqualTo(376f), toast);
            }
        }

        [Test]
        public void Api36IsGatedAndOlderModsDoNotSeeTheLists()
        {
            WriteMod("old35",
                "ffxu.log('old=' .. tostring(ffxu.save.items) .. ',' .. tostring(ffxu.cheats.save_set_primer) .. ','"
                + " .. tostring(ffxu.data.key_item_name))\n", 35);
            WriteMod("new36",
                "ffxu.log('new=' .. type(ffxu.save.items) .. ',' .. type(ffxu.save.key_items) .. ',' .. type(ffxu.save.primers) .. ','"
                + " .. type(ffxu.cheats.save_set_item_count) .. ',' .. type(ffxu.cheats.save_set_key_item) .. ','"
                + " .. type(ffxu.cheats.save_set_primer) .. ',' .. type(ffxu.data.key_item_name))\n", 36, cheats: true);

            var host = Load();
            foreach (string id in new[] { "old35", "new36" })
                Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "old35" && l.Text == "old=nil,nil,nil"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                l => l.Mod == "new36" && l.Text == "new=function,function,function,function,function,function,function"));
        }

        [Test]
        public void SaveListTablesAreNilWithoutGameAndReadOnlyWhenLoaded()
        {
            _services.GameLoaded = false;
            WriteMod("lists",
                "ffxu.log('nogame=' .. tostring(ffxu.save.items()) .. ',' .. tostring(ffxu.save.key_items()) .. ','"
                + " .. tostring(ffxu.save.primers()) .. ',' .. tostring(ffxu.data.key_item_name(0xa001)))\n" +
                "ffxu.on('map_loaded', function()\n" +
                "  local i, k, p = ffxu.save.items(), ffxu.save.key_items(), ffxu.save.primers()\n" +
                "  ffxu.log('items=' .. i.capacity .. ',' .. i.used .. ',' .. i.free .. ',' .. tostring(i.first_free) .. ',' .. #i.held .. ','"
                + " .. i.held[1].slot .. ',' .. i.held[1].item .. ',' .. i.held[3].count .. ',' .. #i.ids .. ',' .. i.ids[4])\n" +
                "  ffxu.log('keys=' .. k.total .. ',' .. k.held .. ',' .. #k.items .. ',' .. k.items[3].id .. ','"
                + " .. tostring(k.items[1].held) .. ',' .. tostring(k.items[4].story))\n" +
                "  ffxu.log('primers=' .. p.known_mask .. ',' .. p.known_count .. ',' .. p.counter .. ',' .. #p.primers .. ','"
                + " .. p.primers[3].n .. ',' .. p.primers[3].item .. ',' .. tostring(p.primers[1].known) .. ',' .. tostring(p.primers[3].held))\n" +
                "  local n1, r1 = ffxu.data.key_item_name(0xa001)\n" +
                "  local n2, r2 = ffxu.data.key_item_name(0x2000)\n" +
                "  ffxu.log('names=' .. tostring(n1) .. ',' .. tostring(r1) .. ',' .. tostring(n2) .. ',' .. tostring(r2))\n" +
                "  local ok1 = pcall(function() i.held[1].count = 1 end)\n" +
                "  local ok2 = pcall(function() k.items[1].held = true end)\n" +
                "  local ok3 = pcall(function() p.primers[1].known = true end)\n" +
                "  ffxu.log('ro=' .. tostring(ok1) .. ',' .. tostring(ok2) .. ',' .. tostring(ok3))\n" +
                "end)\n", 36);

            var host = Load();
            var mod = host.Find("lists");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                l => l.Text == "nogame=nil,nil,nil,Cmd-a001"));

            _services.GameLoaded = true;
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "items=112,3,109,3,3,0,8192,99,4,8204"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "keys=52,2,4,40963,true,true"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "primers=3,2,2,3,3,40966,true,false"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "names=Cmd-a001,nil,nil,key item must be 0xa000..0xa07f"));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "ro=false,false,false"));
        }

        [Test]
        public void Slice4CheatCallsQueueTypedEditsAndAnswerCallbacks()
        {
            _services.Allowed = true;
            WriteMod("editor36",
                "ffxu.menu.action('a1', 'A1', function()\n" +
                "  ffxu.cheats.save_set_item_count(0x2000, 7, function(r)\n" +
                "    ffxu.log('cb1=' .. tostring(r.ok) .. ':' .. tostring(r.name) .. ':' .. r.count_before .. ':' .. r.count_after .. ':' .. tostring(r.changed))\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('a2', 'A2', function()\n" +
                "  ffxu.cheats.save_set_key_item(0xa003, false, true, function(r)\n" +
                "    ffxu.log('cb2=' .. tostring(r.ok) .. ':' .. tostring(r.name) .. ':' .. tostring(r.held_before) .. ':' .. tostring(r.held_after) .. ':' .. tostring(r.story))\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('a3', 'A3', function()\n" +
                "  ffxu.cheats.save_set_primer(3, true, function(r)\n" +
                "    ffxu.log('cb3=' .. tostring(r.ok) .. ':' .. r.n .. ':' .. tostring(r.known_before) .. ':' .. tostring(r.known_after) .. ':' .. r.known_count)\n" +
                "  end)\n" +
                "end)\n" +
                "ffxu.menu.action('a4', 'A4', function()\n" +
                "  ffxu.cheats.save_set_key_item(0xa001, true, function(r) ffxu.log('cb4=' .. tostring(r.ok) .. ':' .. tostring(r.error)) end)\n" +
                "end)\n" +
                "ffxu.menu.action('bad', 'Bad', function()\n" +
                "  local ok1, e1 = pcall(ffxu.cheats.save_set_item_count, 0x2000, 100)\n" +
                "  local ok2, e2 = pcall(ffxu.cheats.save_set_item_count, 0x1fff, 1)\n" +
                "  local ok3, e3 = pcall(ffxu.cheats.save_set_key_item, 0xa003, 'yes')\n" +
                "  local ok4, e4 = pcall(ffxu.cheats.save_set_primer, 27, true)\n" +
                "  local ok5, e5 = pcall(ffxu.cheats.save_set_primer, 1.5, true)\n" +
                "  ffxu.log('bad=' .. tostring(ok1) .. ',' .. tostring(ok2) .. ',' .. tostring(ok3) .. ',' .. tostring(ok4) .. ',' .. tostring(ok5)"
                + " .. ':' .. tostring(e1):gsub('.*argument 2 must be.*', 'count') .. ',' .. tostring(e4):gsub('.*argument 1 must be.*', 'primer'))\n" +
                "end)\n", 36, cheats: true);

            var host = Load();
            var mod = host.Find("editor36");
            Assert.That(mod.Running, Is.True, mod.Error);

            Assert.That(host.RunAction("editor36", "a1"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(1));
            Assert.That(_services.Applied[0], Is.EqualTo("{\"op\":\"set_item_count\",\"item\":8192,\"count\":7}"));
            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_item_count\",\"item\":8192,\"count_before\":5,\"count_after\":7,\"changed\":true,\"slot\":0,\"slot_before\":0}";
            host.PollCheats();
            Assert.That(host.PendingGrants, Is.EqualTo(0));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "cb1=true:Cmd-2000:5:7:true"));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Mod == "editor36" && !t.Error && t.Text.Contains("Cmd-2000 ×5 → ×7")));

            Assert.That(host.RunAction("editor36", "a2"), Is.Null);
            Assert.That(_services.Applied[1], Is.EqualTo("{\"op\":\"set_key_item\",\"item\":40963,\"held\":false,\"confirm\":true}"));
            _services.Answers[2] = "{\"ok\":false,\"op\":\"set_key_item\",\"item\":40963,\"held_before\":true,\"held_after\":true,\"changed\":false,\"story\":true,\"error\":\"the game refused\"}";
            host.PollCheats();
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "cb2=false:Cmd-a003:true:true:true"));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Mod == "editor36" && t.Error && t.Text.Contains("the game refused")));

            Assert.That(host.RunAction("editor36", "a3"), Is.Null);
            Assert.That(_services.Applied[2], Is.EqualTo("{\"op\":\"set_primer\",\"n\":3,\"known\":true}"));
            _services.Answers[3] = "{\"ok\":true,\"op\":\"set_primer\",\"n\":3,\"item\":40966,\"known_before\":false,\"known_after\":true,\"held_before\":false,\"held_after\":true,\"changed\":true,\"known_count\":3}";
            host.PollCheats();
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "cb3=true:3:false:true:3"));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Mod == "editor36" && !t.Error && t.Text.Contains("Primer III learned")));

            Assert.That(host.RunAction("editor36", "a4"), Is.Null);
            Assert.That(_services.Applied[3], Is.EqualTo("{\"op\":\"set_key_item\",\"item\":40961,\"held\":true,\"confirm\":false}"));
            _services.Answers[4] = "{\"ok\":true,\"op\":\"set_key_item\",\"item\":40961,\"held_before\":false,\"held_after\":true,\"changed\":true,\"story\":false}";
            host.PollCheats();
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Mod == "editor36" && !t.Error && t.Text.Contains("Cmd-a001 held")));

            // Bad arguments throw inside the pcall: nothing reaches the queue.
            Assert.That(host.RunAction("editor36", "bad"), Is.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(_services.Applied, Has.Count.EqualTo(4));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Text == "bad=false,false,false,false,false:count,primer"));

            // A native refusal (no ticket) toasts its short form and queues nothing.
            _services.ApplyRefusal = ModHost.SaveKeyItemConfirm;
            Assert.That(host.RunAction("editor36", "a4"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(4));
            Assert.That(host.RefusedCheat("editor36"), Is.EqualTo(ModHost.SaveKeyItemConfirm));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(
                t => t.Mod == "editor36" && t.Error && t.Text.Contains("press again to confirm")));

            // Allow cheat mods OFF: every API 36 edit is refused before any native call.
            _services.ApplyRefusal = null;
            _services.Allowed = false;
            Assert.That(host.RunAction("editor36", "a3"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(4));
            Assert.That(host.RefusedCheat("editor36"), Is.EqualTo(ModHost.CheatsOff));
        }

        private static void PublishFromMod(ModHost.Mod mod, bool cheatsAllowed)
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
