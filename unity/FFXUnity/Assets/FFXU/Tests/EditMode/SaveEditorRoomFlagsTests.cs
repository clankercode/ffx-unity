// FFXU (lane B445, room-flags): EditMode tests for mod API 34 (ffxu.save.room_flags, ffxu.cheats.save_set_room_flag)
// and the bundled room-flags mod. Named SaveEditor* so the save-editor filter runs them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class SaveEditorRoomFlagsTests
    {
        private string _root;
        private FakeRoomServices _services;

        /// <summary>Via Purifico (map 198) as the native scan lists it: the slammed gate and the puzzle gate.</summary>
        private const string PurificoJson =
            "{\"ready\":true,\"map\":198,\"event\":\"bvyt0900\",\"entrance\":0,\"flags\":[" +
            "{\"save_offset\":503,\"var_offset\":11,\"label\":\"Map group 9\",\"value\":0,\"values\":[0,1],\"one_way\":true," +
            "\"readers\":[{\"worker\":22,\"kind\":\"Actor\",\"object\":9,\"when\":\"== 1\",\"effects\":[\"SetPos\",\"IdSetMapTable 49=0\"]}]," +
            "\"writers\":[{\"worker\":43,\"kind\":\"Logic\",\"value\":1}]}," +
            "{\"save_offset\":504,\"var_offset\":12,\"label\":\"Map group 8\",\"value\":1,\"values\":[0,1],\"one_way\":true," +
            "\"readers\":[{\"worker\":21,\"kind\":\"Actor\",\"object\":8,\"when\":\"== 1\",\"effects\":[\"SetPos\",\"IdSetMapTable 48=1\"]}," +
            "{\"worker\":65,\"kind\":\"LineSensor\",\"object\":null,\"when\":\"!= 1\",\"effects\":[\"IdSetMapTable 48=1\"]}]," +
            "\"writers\":[{\"worker\":65,\"kind\":\"LineSensor\",\"value\":1}]}" +
            "]}";

        private sealed class FakeRoomServices : IModServices, IModCheats, IModSaveEditor
        {
            public bool Allowed = true;
            public bool GameLoaded = true;
            public string RoomJson = PurificoJson;
            public readonly List<string> Sections = new List<string>();
            public readonly List<string> Applied = new List<string>();
            public readonly Dictionary<long, string> Answers = new Dictionary<long, string>();
            public readonly List<(string Mod, string Text, bool Error)> Logged = new List<(string, string, bool)>();
            public readonly List<(string Mod, string Text, bool Error)> Toasts = new List<(string, string, bool)>();
            private long _nextTicket = 1;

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
            public IReadOnlyList<ModMember> Members() => Array.Empty<ModMember>();

            public bool SaveEditorState(string section, out string json)
            {
                Sections.Add(section);
                if (!GameLoaded || section != "room_flags") { json = ""; return false; }
                json = RoomJson;
                return true;
            }

            public long SaveEditorApply(string requestJson, out string error)
            {
                error = "";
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
            _root = Path.Combine(Path.GetTempPath(), "ffxu-room-flags-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _services = new FakeRoomServices();
        }

        [TearDown]
        public void TearDown()
        {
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

        private bool Logged(string mod, string text) =>
            _services.Logged.Exists(l => l.Mod == mod && l.Text == text);

        [Test]
        public void Api34IsGatedAndApi33ModsDoNotSeeRoomFlags()
        {
            const string lua = "ffxu.log('rf=' .. type(ffxu.save.room_flags) .. ' set=' .. type(ffxu.cheats.save_set_room_flag))\n";
            WriteMod("old33", lua, 33, cheats: true);
            WriteMod("new34", lua, 34, cheats: true);

            var host = Load();
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(34));
            Assert.That(host.Find("old33").Running, Is.True, host.Find("old33").Error);
            Assert.That(host.Find("new34").Running, Is.True, host.Find("new34").Error);
            Assert.That(Logged("old33", "rf=nil set=nil"), Is.True, string.Join("\n", _services.Logged));
            Assert.That(Logged("new34", "rf=function set=function"), Is.True, string.Join("\n", _services.Logged));
        }

        [Test]
        public void RoomFlagsTableIsNilWithoutGameAndReadOnlyWhenLoaded()
        {
            _services.GameLoaded = false;
            WriteMod("reader",
                "ffxu.log('nogame=' .. tostring(ffxu.save.room_flags()))\n" +
                "ffxu.on('map_loaded', function()\n" +
                "  local rf = ffxu.save.room_flags()\n" +
                "  local f = rf.flags[2]\n" +
                "  ffxu.log(string.format('room=%d %s e%d ready=%s n=%d', rf.map, rf.event, rf.entrance, tostring(rf.ready), #rf.flags))\n" +
                "  ffxu.log(string.format('flag=0x%x %s v=%d oneway=%s vals=%d,%d', f.save_offset, f.label, f.value, tostring(f.one_way), f.values[1], f.values[2]))\n" +
                "  ffxu.log('reader=' .. f.readers[1].worker .. ' ' .. f.readers[1].kind .. ' obj=' .. f.readers[1].object .. ' ' .. f.readers[1].when .. ' ' .. f.readers[1].effects[2])\n" +
                "  ffxu.log('sensor-obj=' .. tostring(f.readers[2].object) .. ' writer=' .. f.writers[1].worker .. ' ' .. f.writers[1].kind .. ' ' .. f.writers[1].value)\n" +
                "  local ok1 = pcall(function() f.value = 0 end)\n" +
                "  local ok2 = pcall(function() rf.flags[3] = {} end)\n" +
                "  local ok3 = pcall(function() f.readers[1].effects[1] = 'x' end)\n" +
                "  ffxu.log('ro=' .. tostring(ok1) .. ',' .. tostring(ok2) .. ',' .. tostring(ok3))\n" +
                "end)\n", 34);

            var host = Load();
            var mod = host.Find("reader");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(Logged("reader", "nogame=nil"), Is.True);

            _services.GameLoaded = true;
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            string all = string.Join("\n", _services.Logged);
            Assert.That(Logged("reader", "room=198 bvyt0900 e0 ready=true n=2"), Is.True, all);
            Assert.That(Logged("reader", "flag=0x1f8 Map group 8 v=1 oneway=true vals=0,1"), Is.True, all);
            Assert.That(Logged("reader", "reader=21 Actor obj=8 == 1 IdSetMapTable 48=1"), Is.True, all);
            Assert.That(Logged("reader", "sensor-obj=nil writer=65 LineSensor 1"), Is.True, all);
            Assert.That(Logged("reader", "ro=false,false,false"), Is.True, all);
        }

        [Test]
        public void RoomFlagsNotReadyCarriesTheReason()
        {
            _services.RoomJson = "{\"ready\":false,\"map\":198,\"event\":\"\",\"entrance\":0,\"reason\":\"no event script is running\",\"flags\":[]}";
            WriteMod("reader",
                "local rf = ffxu.save.room_flags()\n" +
                "ffxu.log('ready=' .. tostring(rf.ready) .. ' reason=' .. rf.reason .. ' n=' .. #rf.flags)\n", 34);
            var host = Load();
            Assert.That(host.Find("reader").Running, Is.True, host.Find("reader").Error);
            Assert.That(Logged("reader", "ready=false reason=no event script is running n=0"), Is.True, string.Join("\n", _services.Logged));
        }

        [Test]
        public void SetRoomFlagQueuesTheEditAndAnswersTheCallbackAndToast()
        {
            WriteMod("editor",
                "ffxu.menu.action('go', 'Go', function()\n" +
                "  local ok, err = ffxu.cheats.save_set_room_flag(198, 0x1f8, 0, true, function(r)\n" +
                "    ffxu.log('cb=' .. tostring(r.ok) .. ' ' .. tostring(r.label) .. ' ' .. tostring(r.value_before) .. '>' .. tostring(r.value_after) .. ' reloaded=' .. tostring(r.reloaded))\n" +
                "  end)\n" +
                "  ffxu.log('q=' .. tostring(ok) .. ':' .. tostring(err))\n" +
                "end)\n", 34, cheats: true);

            var host = Load();
            Assert.That(host.RunAction("editor", "go"), Is.Null);
            Assert.That(_services.Applied, Has.Count.EqualTo(1));
            Assert.That(_services.Applied[0], Is.EqualTo("{\"op\":\"set_room_flag\",\"map\":198,\"save_offset\":504,\"value\":0,\"reload\":true}"));
            Assert.That(Logged("editor", "q=true:nil"), Is.True, string.Join("\n", _services.Logged));

            _services.Answers[1] = "{\"ok\":true,\"op\":\"set_room_flag\",\"map\":198,\"save_offset\":504,\"label\":\"Map group 8\"," +
                "\"value_before\":1,\"value_after\":0,\"changed\":true,\"reloaded\":true,\"reload_needed\":false}";
            host.PollCheats();
            Assert.That(host.PendingGrants, Is.EqualTo(0));
            Assert.That(Logged("editor", "cb=true Map group 8 1>0 reloaded=true"), Is.True, string.Join("\n", _services.Logged));
            Assert.That(_services.Toasts, Has.Some.Matches<(string Mod, string Text, bool Error)>(t => t.Mod == "editor" && !t.Error && t.Text.Contains("Map group 8 = 0")));
            Assert.That(_services.Logged, Has.Some.Matches<(string Mod, string Text, bool Error)>(l => l.Mod == "editor" && l.Text.Contains("save+0x1f8") && l.Text.Contains("room reloading")));
        }

        [Test]
        public void SetRoomFlagRefusesWithCheatsOffAndValidatesArguments()
        {
            WriteMod("bad",
                "ffxu.menu.action('run', 'Run', function()\n" +
                "  local a = ffxu.cheats.save_set_room_flag(198, 0x1f8, 1)\n" +
                "  ffxu.log('off=' .. tostring(a))\n" +
                "  local b1 = pcall(ffxu.cheats.save_set_room_flag, -1, 0x1f8, 1)\n" +
                "  local b2 = pcall(ffxu.cheats.save_set_room_flag, 198, 1.5, 1)\n" +
                "  local b3 = pcall(ffxu.cheats.save_set_room_flag, 198, 0x1f8, 256)\n" +
                "  local b4 = pcall(ffxu.cheats.save_set_room_flag, 198, 0x1f8, 0, 'yes')\n" +
                "  local b5 = pcall(ffxu.cheats.save_set_room_flag, 198, 0x1f8, 0, true, 7)\n" +
                "  ffxu.log('bad=' .. tostring(b1) .. ',' .. tostring(b2) .. ',' .. tostring(b3) .. ',' .. tostring(b4) .. ',' .. tostring(b5))\n" +
                "end)\n", 34, cheats: true);

            _services.Allowed = false;
            var host = Load();
            Assert.That(host.RunAction("bad", "run"), Is.Null);
            Assert.That(_services.Applied, Is.Empty, "no edit may queue while Allow cheat mods is off");
            string all = string.Join("\n", _services.Logged);
            Assert.That(Logged("bad", "off=false"), Is.True, all);
            Assert.That(Logged("bad", "bad=false,false,false,false,false"), Is.True, all);
        }

        [Test]
        public void BundledRoomFlagsModListsEveryFlagWithSetAndReloadButtons()
        {
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods", "room-flags");
            string tomlText = File.ReadAllText(Path.Combine(bundledDir, "mod.toml"));
            var manifest = ModManifest.Parse(tomlText, "room-flags", out string err);
            Assert.That(manifest, Is.Not.Null, err);
            Assert.That(manifest.Api, Is.EqualTo(34));
            Assert.That(manifest.Enabled, Is.False, "bundled room-flags must be opt-in (enabled = false)");
            Assert.That(manifest.Cheats, Is.True, "bundled room-flags must declare cheats = true");

            string tempDir = Path.Combine(_root, "room-flags");
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "mod.toml"), tomlText.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(bundledDir, "main.lua"), Path.Combine(tempDir, "main.lua"));

            var host = Load();
            var mod = host.Find("room-flags");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            var sections = new Dictionary<string, ModMenuSection>();
            foreach (var s in mod.Sections) sections[s.Id] = s;
            Assert.That(sections["room"].RequiresCheats, Is.False);
            Assert.That(sections["flags"].RequiresCheats, Is.True);

            var gate = mod.Actions.FirstOrDefault(a => a.Id == "flag-1f8");
            Assert.That(gate, Is.Not.Null, string.Join(", ", mod.Actions.Select(a => a.Id)));
            Assert.That(gate.Label, Is.EqualTo("Map group 8 · save+0x1f8 = 1 · one-way"));
            Assert.That(gate.SectionId, Is.EqualTo("flags"));
            Assert.That(gate.Buttons.ConvertAll(b => b.Id), Is.EqualTo(new[] { "set-0", "reload-0", "set-1", "reload-1" }));
            Assert.That(mod.Actions.Any(a => a.Id == "flag-1f7"), Is.True);
            Assert.That(mod.Actions.FirstOrDefault(a => a.Id == "refresh").Label, Does.Contain("Room 198 bvyt0900").And.Contain("2 flags"));
            Assert.That(mod.Actions.Count, Is.LessThanOrEqualTo(ModHost.MaxActions));

            // The gate's "Set 0 & reload" queues exactly that edit.
            Assert.That(host.RunActionButton("room-flags", "flag-1f8", "reload-0"), Is.Null);
            Assert.That(_services.Applied, Is.EqualTo(new[] { "{\"op\":\"set_room_flag\",\"map\":198,\"save_offset\":504,\"value\":0,\"reload\":true}" }));

            // A new room with one flag: the old rows go, the new one comes, all on map_loaded.
            _services.RoomJson = "{\"ready\":true,\"map\":70,\"event\":\"bsil0100\",\"entrance\":1,\"flags\":[" +
                "{\"save_offset\":600,\"var_offset\":108,\"label\":\"Switch (w3)\",\"value\":2,\"values\":[0,2],\"one_way\":false," +
                "\"readers\":[{\"worker\":3,\"kind\":\"Logic\",\"object\":null,\"when\":\"== 2\",\"effects\":[\"EnableTrigger\"]}],\"writers\":[]}]}";
            host.Fire(ModEvent.MapLoaded);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Actions.Any(a => a.Id == "flag-1f8"), Is.False, "rows of the last room are removed");
            var sw = mod.Actions.FirstOrDefault(a => a.Id == "flag-258");
            Assert.That(sw, Is.Not.Null);
            Assert.That(sw.Label, Is.EqualTo("Switch (w3) · save+0x258 = 2"));
            Assert.That(sw.Description, Does.Contain("nothing in this room sets it"));
        }

        [Test]
        public void BundledRoomFlagsModCapsRowsAtTheActionLimit()
        {
            var sb = new System.Text.StringBuilder("{\"ready\":true,\"map\":1,\"event\":\"test\",\"entrance\":0,\"flags\":[");
            for (int i = 0; i < 40; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"save_offset\":").Append(0x200 + i).Append(",\"var_offset\":").Append(0x14 + i)
                  .Append(",\"label\":\"Map group ").Append(i).Append("\",\"value\":0,\"values\":[0,1,2,3,4],\"one_way\":false,")
                  .Append("\"readers\":[{\"worker\":1,\"kind\":\"Actor\",\"object\":").Append(i)
                  .Append(",\"when\":\"== 1\",\"effects\":[\"SetPos\"]}],\"writers\":[]}");
            }
            sb.Append("]}");
            _services.RoomJson = sb.ToString();

            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods", "room-flags");
            string tempDir = Path.Combine(_root, "room-flags");
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "mod.toml"),
                File.ReadAllText(Path.Combine(bundledDir, "mod.toml")).Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(bundledDir, "main.lua"), Path.Combine(tempDir, "main.lua"));

            var host = Load();
            var mod = host.Find("room-flags");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Actions.Count, Is.LessThanOrEqualTo(ModHost.MaxActions));
            Assert.That(mod.Actions.Any(a => a.Id == "more"), Is.True);
            foreach (var a in mod.Actions)
                Assert.That(a.Buttons.Count, Is.LessThanOrEqualTo(8), a.Id);
        }
    }
}
