// FFXU (lane B580, endgame-battle-ui): mod API 54 tests — ffxu.cheats.clear_eternal_autolife (the final
// battle's Auto-Life option): the cheat gate, the queued clear, the API 53 isolation, and the bundled
// no-auto-life mod (off by default: the base game; on with Yu Yevon in battle: the clear each update;
// never outside that battle or with the option off). The native rule (actor byte +0x3b and statuses-2
// bit 0x200, allies only) is covered by the actor_hsv tests in ffx-unity-core.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class NoAutoLifeApi54Tests
    {
        /// <summary>Yu Yevon's monster id (0x1000 + 176), as ffxu.state.enemies[i].monster_id shows it.</summary>
        private const int YuYevon = 0x1000 + 176;

        private sealed class AutoLifeServices : IModServices, IModCheats, IModAutoLife
        {
            public readonly List<string> Calls = new List<string>();
            public bool Allowed;
            public string Refusal;
            public readonly List<string> LogsList = new List<string>();
            public int Clears;
            private long _nextTicket = 1;

            public void Log(string modId, string text, bool error) { Calls.Add("log " + modId + ": " + text); LogsList.Add(text); }
            public void Toast(string modId, string text, bool error) => Calls.Add("toast " + modId + ": " + text);
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => "no saving here";
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public string ReadKernelJson(string table, int id, out string error) { error = "no kernel"; return null; }
            public string ReadMessage(string document, string key, out string error) { error = "no message"; return null; }
            public ModFireState ReadFireState() => _fire;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => default;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "none"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            { bones = null; sockets = null; kind = null; error = "none"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            { frame = default; error = "none"; return false; }

            private readonly ModFireState _fire = new ModFireState(true, true, 4, 1, 1.0f, 1.0f);

            public bool CheatsAllowed => Allowed;

            public long GrantAp(uint mask, uint amount, out string error) { error = "unused"; return 0; }
            public int GrantApResult(long ticket, out string json) { json = ""; return -1; }
            public IReadOnlyList<ModMember> Members() => Array.Empty<ModMember>();

            public bool ClearPartyEternalAutolife(out string error)
            {
                error = Refusal ?? "";
                if (Refusal != null) return false;
                Clears++;
                return true;
            }
        }

        private string _dir;
        private ModState _state;
        private AutoLifeServices _services;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b580-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new AutoLifeServices();
            _state = new ModState { Map = 7, MapName = "Inner", Update = 1 };
        }

        [TearDown]
        public void RemoveFolder()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private static string TomlOf(string id, int api = 54, string extra = "") =>
            $"id = \"{id}\"\nname = \"Mod {id}\"\nversion = \"1.0\"\napi = {api}\n{extra}";

        private void Write(string id, string lua, string toml)
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), toml);
            if (lua != null) File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        private ModHost Load()
        {
            var host = new ModHost(_services, _state, null, () => 0);
            host.LoadAll(_dir);
            return host;
        }

        private ModHost LoadBundled(Func<string, bool?> choice = null)
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "no-auto-life")))
                Assert.Ignore("StreamingAssets/mods/no-auto-life not present");
            var host = new ModHost(_services, _state, choice, () => 0);
            host.LoadAll(_dir, bundledRoot);
            return host;
        }

        private void YuYevonBattle(bool up = true)
        {
            _state.Battle = true;
            _state.Battlers.Clear();
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Yu Yevon", Enemy = true, MonsterId = YuYevon, Dead = !up, Hp = up ? 1000 : 0, MaxHp = 1000 });
        }

        [Test]
        public void Api53ModsDoNotSeeClearEternalAutolife()
        {
            Write("old53",
                "ffxu.log('clear:' .. tostring(ffxu.cheats.clear_eternal_autolife) .. ':api:' .. tostring(ffxu.api))",
                TomlOf("old53", 53, "cheats = true\n"));
            var host = Load();
            Assert.That(host.Find("old53").Running, Is.True, host.Find("old53").Error);
            Assert.That(_services.LogsList, Does.Contain("clear:nil:api:54"), "API 53 mods see no API 54 cheat");
            Assert.That(ModManifest.CurrentApi, Is.EqualTo(54), "54 B580 (endgame-battle-ui); 53 B564 (autorun-item-stop)");
        }

        [Test]
        public void ClearEternalAutolifeIsRefusedWithoutCheatsInTheToml()
        {
            _services.Allowed = true;
            Write("plain",
                "local ok, why = ffxu.cheats.clear_eternal_autolife()\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))",
                TomlOf("plain", 54));
            Load();
            Assert.That(_services.Clears, Is.EqualTo(0), "nothing reaches the game");
            Assert.That(_services.LogsList, Has.Some.Contains("refused: " + ModHost.CheatsNotAsked));
            Assert.That(_services.LogsList, Does.Contain("r:false:" + ModHost.CheatsNotAsked));
        }

        [Test]
        public void ClearEternalAutolifeIsRefusedWhileCheatModsAreOff()
        {
            _services.Allowed = false;
            Write("gated",
                "local ok, why = ffxu.cheats.clear_eternal_autolife()\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))",
                TomlOf("gated", 54, "cheats = true\n"));
            Load();
            Assert.That(_services.Clears, Is.EqualTo(0));
            Assert.That(_services.LogsList, Has.Some.Contains("refused: " + ModHost.CheatsOff));
            Assert.That(_services.LogsList, Does.Contain("r:false:" + ModHost.CheatsOff));
        }

        [Test]
        public void ClearEternalAutolifeQueuesWhenAllowedAndCallsDone()
        {
            _services.Allowed = true;
            Write("clearer",
                "local ok = ffxu.cheats.clear_eternal_autolife(function(r) ffxu.log('done:' .. tostring(r.ok) .. ':' .. tostring(r.error)) end)\n" +
                "ffxu.log('queued:' .. tostring(ok))",
                TomlOf("clearer", 54, "cheats = true\n"));
            Load();
            Assert.That(_services.Clears, Is.EqualTo(1), "the clear was queued once");
            Assert.That(_services.LogsList, Does.Contain("queued:true"));
            Assert.That(_services.LogsList, Does.Contain("done:true:nil"));
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)), Is.Empty,
                "a queued clear is silent: the bundled mod asks every update");
        }

        [Test]
        public void ClearEternalAutolifeSaysTheGamesRefusalOnce()
        {
            _services.Allowed = true;
            _services.Refusal = "not in battle";
            Write("outside",
                "local ok, why = ffxu.cheats.clear_eternal_autolife()\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))",
                TomlOf("outside", 54, "cheats = true\n"));
            Load();
            Assert.That(_services.Clears, Is.EqualTo(0));
            Assert.That(_services.LogsList, Does.Contain("r:false:not in battle"));
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)).Count, Is.EqualTo(1),
                "one toast for the refused clear");
        }

        [Test]
        public void BundledNoAutoLifeIsOffByDefaultAndCallsNothing()
        {
            _services.Allowed = true;
            var host = LoadBundled();
            var m = host.Find("no-auto-life");
            Assert.That(m, Is.Not.Null);
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(m.Manifest.Cheats, Is.True, "the mod asks for cheats in its mod.toml");
            Assert.That(m.Manifest.Api, Is.EqualTo(54));

            YuYevonBattle();
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            _state.Update = 3;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(0), "the base game: the option is off, nothing is cleared");

            // the row exists and turning the option on is what arms the calls
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);
            _state.Update = 4;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(1), "with the option on and Yu Yevon up, each update asks");
            _state.Update = 5;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(2));
        }

        [Test]
        public void BundledNoAutoLifeNeverCallsOutsideTheYuYevonBattle()
        {
            _services.Allowed = true;
            var host = LoadBundled(id => id == "no-auto-life" ? true : (bool?)null);
            var m = host.Find("no-auto-life");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);

            // in the field
            _state.Battle = false;
            _state.Battlers.Clear();
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(0), "never outside a battle");

            // another battle, Yu Yevon not in it
            _state.Battle = true;
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Other", Enemy = true, MonsterId = 0x1000 + 42, Hp = 10, MaxHp = 10 });
            _state.Update = 3;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(0), "never in another battle");

            // Yu Yevon down
            YuYevonBattle(up: false);
            _state.Update = 4;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(0), "never once Yu Yevon is down");

            // Yu Yevon up: the clear goes out
            YuYevonBattle();
            _state.Update = 5;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(1));
        }

        [Test]
        public void BundledNoAutoLifeWithCheatModsOffIsRefusedNotSilent()
        {
            _services.Allowed = false;
            var host = LoadBundled();
            var m = host.Find("no-auto-life");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);
            YuYevonBattle();
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(0), "the gate refuses before anything reaches the game");
            Assert.That(_services.LogsList, Has.Some.Contains("refused: " + ModHost.CheatsOff));
        }
    }
}
