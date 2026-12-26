// FFXU (lane B611, mp-battle-api): who may share a battle at all (mod API 61): the mod.toml key, the player's switch, the
// one owner and every way it stops being the owner, and what else changes battles here.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>A mod host's services with a shared battle behind them.</summary>
    internal class ModBattleSyncServices : ModNetServices, IModBattleSync, IModServices
    {
        public readonly List<string> Toasts = new List<string>();
        void IModServices.Toast(string modId, string text, bool error) => Toasts.Add(text);
        public string Changer;
        /// <summary>What the mods logged, without the host's own lines about loading them.</summary>
        public string[] Said => Logs.Where(l => !l.StartsWith("loaded ", StringComparison.Ordinal)).ToArray();
        public BattleSyncFakeGame Game = new BattleSyncFakeGame();
        /// <summary>How often the sharing was ended.</summary>
        public int Ended => Game.Calls.Count(c => c == "arm off");
        public string BattleChanger() => Changer;
        public bool NoGame;
        public IBattleSyncGame BattleGame => NoGame ? null : Game;
    }

    public sealed class ModBattleSyncGateTests
    {
        private string _dir;
        private ModBattleSyncServices _services;
        private readonly Dictionary<string, bool> _choice = new Dictionary<string, bool>();

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b611-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new ModBattleSyncServices();
            _choice.Clear();
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static string Toml(string id, string extra, int api = 61) =>
            $"id = \"{id}\"\nname = \"Mod {id}\"\nversion = \"1.0\"\napi = {api}\n{extra}";

        private const string Keys = "net = true\nshared_battle = true\n";

        private void Write(string id, string lua, string extra = Keys, int api = 61)
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), Toml(id, extra, api));
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        private ModHost Load(IModServices services = null)
        {
            var host = new ModHost(services ?? _services, new ModState { Map = 7, Update = 1 },
                id => _choice.TryGetValue(id, out bool on) ? on : (bool?)null, () => 0);
            host.LoadAll(_dir);
            return host;
        }

        private const string Say = "local function say(what, a, w) ffxu.log(what .. ' ' .. tostring(a) .. ' ' .. tostring(w)) end\n";
        private const string Acquire = Say + "say('acquire', ffxu.battle_sync.acquire())\n";

        [Test]
        public void TheKeyNeedsTheNetworkKey()
        {
            Assert.That(ModManifest.Parse(Toml("a", ""), "a", out _).SharedBattle, Is.False);
            Assert.That(ModManifest.Parse(Toml("a", Keys), "a", out _).SharedBattle, Is.True);
            Assert.That(ModManifest.Parse(Toml("a", "shared_battle = false\n"), "a", out _).SharedBattle, Is.False);
            foreach (string without in new[] { "shared_battle = true\n", "shared_battle = true\nnet = false\n" })
            {
                Assert.That(ModManifest.Parse(Toml("a", without), "a", out string why), Is.Null);
                Assert.That(why, Is.EqualTo("mod.toml: 'shared_battle' needs net = true"));
            }
            Assert.That(ModManifest.Parse(Toml("a", "net = true\nshared_battle = 1\n"), "a", out string error), Is.Null);
            Assert.That(error, Is.EqualTo("mod.toml: 'shared_battle' must be true or false"));
        }

        [Test]
        public void OlderModsSeeNoSharedBattles()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(65));
            Write("a", "ffxu.log('sync ' .. tostring(ffxu.battle_sync))", Keys, 60);
            Load();
            Assert.That(_services.Logs, Does.Contain("sync nil"));
        }

        [Test]
        public void EveryGateRefusesWithItsReason()
        {
            void Refused(IModServices services, List<string> logs, string extra, string why)
            {
                Write("a", Acquire, extra);
                var host = Load(services);
                Assert.That(host.Find("a").Running, Is.True, host.Find("a").Error);
                Assert.That(logs, Does.Contain("acquire false " + why));
                Assert.That(host.BattleOwner, Is.Null);
            }
            Refused(_services, _services.Logs, "net = true\n", ModHost.SharedNotAsked);
            var off = new ModBattleSyncServices { Allowed = false };
            Refused(off, off.Logs, Keys, ModHost.NetOff);
            var none = new ModNetServices();
            Refused(none, none.Logs, Keys, ModHost.BattleMissing);
        }

        /// <summary>Which calls ask the gate, and how each says no, as docs/modding.md has it.</summary>
        [Test]
        public void EveryCallAnswersARefusalAsItIsDocumented([Values("no key", "switch off", "another holds it")] string gate)
        {
            string calls = "local bs = ffxu.battle_sync\nlocal function say(n, a, w) ffxu.log(n .. ' ' .. (type(a) == 'table' and 'table' or tostring(a)) .. ' ' .. tostring(w)) end\n"
                + "say('acquire', bs.acquire()) say('release', bs.release()) say('arm', bs.arm('host')) say('set_seats', bs.set_seats{}) say('apply_start', bs.apply_start('x'))\n"
                + "say('go', bs.go(0)) say('command', bs.command(1, 1, 'x')) say('plain', bs.plain(1, 1)) say('abort', bs.abort()) say('begin', bs.begin(1))\n"
                + "say('start_message', bs.start_message{}) say('fiend', bs.fiend(20)) say('fiend_command', bs.fiend_command(20, 1))\n"
                + "say('supported', bs.supported()) say('status', bs.status()) say('poll', bs.poll()) say('read_start', bs.read_start('x'))";
            if (gate == "another holds it") Write("a", Acquire);
            Write("b", calls, gate == "no key" ? "net = true\n" : Keys);
            _services.Allowed = gate != "switch off";
            var host = Load();
            Assert.That(host.Find("b").Running, Is.True, host.Find("b").Error);
            string why = gate == "no key" ? ModHost.SharedNotAsked : gate == "switch off" ? ModHost.NetOff : ModHost.BattleNotHeld;
            var said = _services.Said.Where(l => l != "acquire true nil").ToArray();
            Assert.That(said.Take(13), Is.EqualTo(new[]
            {
                "acquire false " + (gate == "another holds it" ? "the shared battle is held by a" : why), "release false " + ModHost.BattleNotHeld,
                "arm false " + why, "set_seats false " + why, "apply_start false " + why, "go false " + why, "command false " + why, "plain false " + why, "abort false " + why, "begin false " + why,
                "start_message nil " + why, "fiend nil " + why, "fiend_command nil " + why,
            }));
            Assert.That(said.Skip(13).Take(3), Is.EqualTo(new[] { "supported table nil", "status table nil", "poll table nil" }), "these only read");
            Assert.That(said[16], Does.StartWith("read_start nil ").And.Not.Contain(why), "it looked at the bytes");
            Assert.That(_services.Game.Calls, Is.Empty);
        }

        [Test]
        public void OneModAtATimeHoldsTheBattle()
        {
            Write("a", Acquire + "say('again', ffxu.battle_sync.acquire())");
            Write("b", Acquire + "say('release', ffxu.battle_sync.release())");
            var host = Load();
            Assert.That(_services.Said, Is.EqualTo(new[] {
                "acquire true nil", "again true nil", "acquire false the shared battle is held by a",
                "release false this mod does not hold the shared battle" }));
            Assert.That((host.BattleOwner, _services.Ended), Is.EqualTo(("a", 0)));
        }

        [Test]
        public void ReleaseEndsTheSharingAndFreesIt()
        {
            Write("a", Acquire + "say('release', ffxu.battle_sync.release())");
            Write("b", Acquire);
            var host = Load();
            Assert.That(_services.Said, Is.EqualTo(new[] { "acquire true nil", "release true nil", "acquire true nil" }));
            Assert.That((host.BattleOwner, _services.Ended), Is.EqualTo(("b", 1)));
        }

        /// <summary>However the owner goes, the battle is let go of and shared no more.</summary>
        [Test]
        public void EveryStopOfTheOwnerEndsTheSharing()
        {
            var ways = new (string What, Action<ModHost> Do)[]
            {
                ("off", h => h.SetEnabled("a", false)),
                ("reload", h => { Write("a", ""); h.Reload("a"); }),
                ("gone", h => { Directory.Delete(Path.Combine(_dir, "a"), true); h.Reload("a"); }),
                ("error", h => h.Fire(ModEvent.Update)),
                ("all", h => h.UnloadAll()),
                ("switch", h => { _services.Allowed = false; h.PollBattle(); }),
            };
            foreach (var way in ways)
            {
                _services = new ModBattleSyncServices();
                Write("a", Acquire + "ffxu.on('update', function() local x = nil; x.y = 1 end)");
                var host = Load();
                Assert.That((host.BattleOwner, _services.Ended), Is.EqualTo(("a", 0)), way.What);
                for (int i = 0; i < 20 && host.BattleOwner != null; i++) way.Do(host);
                Assert.That((host.BattleOwner, _services.Ended), Is.EqualTo(((string)null, 1)), way.What);
            }
        }

        [Test]
        public void AnotherModsStopChangesNothing()
        {
            Write("a", Acquire);
            Write("b", "");
            var host = Load();
            host.SetEnabled("b", false);
            host.PollBattle();
            Assert.That((host.BattleOwner, _services.Ended), Is.EqualTo(("a", 0)));
        }

        // ---- what else changes battles ----

        private sealed class AutoBattle : ModBattleSyncServices, IModAutoBattle
        {
            public FFXU.Runtime.UI.Battle.AutoBattleState ReadAutoBattleState() => null;
            public string ResolveCommandName(int id) => "";
            public bool SetAutoBattleOverride(bool on) => true;
            public bool SubmitAutoBattle(uint turnSeq, int actor, int mode, int parentId, int cmdId, int targetActor) => true;
            public void AutoBattleOwnerChanged() { }
            public bool SetAutoBattleHold(bool on) => true;
        }

        [Test]
        public void ConflictsAreNamed()
        {
            Write("a", Acquire);
            var plain = Load();
            Assert.That(plain.BattleConflict(), Is.Null);
            _services.Changer = "Supercharge is on";
            Assert.That(plain.BattleConflict(), Is.EqualTo("Supercharge is on"));

            Write("sab", "ffxu.autobattle.take_over(true)", "", 31);
            var auto = new AutoBattle();
            var host = Load(auto);
            Assert.That(host.AutoBattleOwner, Is.EqualTo("sab"));
            Assert.That(host.BattleOwner, Is.EqualTo("a"), "a mod may hold the battle before anything is armed");
            Assert.That(host.BattleConflict(), Is.Null, "a mod that plays the auto-battle steps aside (AutoBattleStepAsideTests)");
            auto.Changer = "Supercharge is on";
            Assert.That(host.BattleConflict(), Is.EqualTo("Supercharge is on"), "beside it the others are still named");
        }

        [Test]
        public void AModThatReplacesGameFilesIsAConflict()
        {
            Write("a", "");
            Write("files", "assert(ffxu.data.override_file('ffx_ps2/x.bin', 'x.bin'))", "", 3);
            File.WriteAllText(Path.Combine(_dir, "files", "x.bin"), "x");
            var host = Load();
            Assert.That(host.Find("files").Running, Is.True, host.Find("files").Error);
            Assert.That(host.BattleConflict(), Is.EqualTo("the mod Mod files replaces game files"));
        }

        [TestCase("", null)]
        [TestCase("not json", null)]
        [TestCase("{\"enabled\":true,\"mods\":[],\"total_files\":0,\"live_overrides\":0}", null)]
        [TestCase("{\"enabled\":true,\"mods\":[{\"id\":\"m\",\"name\":\"Hard mode\",\"files\":3}],\"total_files\":3,\"live_overrides\":0}",
            "the file mod Hard mode replaces game files")]
        [TestCase("{\"enabled\":false,\"mods\":[{\"id\":\"m\",\"name\":\"Hard mode\",\"files\":3}],\"total_files\":3,\"live_overrides\":0}", null)]
        [TestCase("{\"enabled\":true,\"mods\":[],\"total_files\":0,\"live_overrides\":2}", "the enemy editor's changes are in use (2 files)")]
        public void FileModsAndTheEnemyEditorAreConflicts(string summary, string why) =>
            Assert.That(ModHost.FileModConflict(summary), Is.EqualTo(why));
    }
}
