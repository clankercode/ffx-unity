// FFXU (lane mp-duel-engine): duels as a mod sees them (ffxu.battle_sync, the calls of ModHost.Duel.cs): the challenger's way from
// its party to the Start, the accepter's from the Start to the battle, and what a mod is told.
using System;
using System.IO;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Modding.Net;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class ModBattleSyncDuelTests
    {
        private const uint Sam = PvpSamples.Sam, Mira = PvpSamples.Mira;
        /// <summary>A game whose auto-battle a mod can take over.</summary>
        private sealed class Services : ModBattleSyncServices, IModAutoBattle
        {
            public bool OverrideOn;
            public FFXU.Runtime.UI.Battle.AutoBattleState ReadAutoBattleState() => null;
            public string ResolveCommandName(int id) => "";
            public bool SetAutoBattleOverride(bool on) { OverrideOn = on; return true; }
            public bool SubmitAutoBattle(uint turnSeq, int actor, int mode, int parentId, int cmdId, int targetActor) => true;
            public void AutoBattleOwnerChanged() { }
            public bool SetAutoBattleHold(bool on) => true;
        }

        private string _dir;
        private Services _services;
        private ModHost _host;
        private ModNetFakeDialer _dialer;
        private NetLink _link;
        private double _clock;
        private byte[] _own;
        private DuelAgreement _agreed;
        private BattleSyncFakeGame Game => _services.Game;
        private Script Lua => _host.Find("a").Script;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-duel-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void Clean()
        {
            _host?.UnloadAll();
            _host?.WaitNetEnd(100);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        /// <summary>The game of <paramref name="me"/> with a mod that holds the shared battle, in a room.</summary>
        private void Load(uint me, int api = ModHost.DuelApi)
        {
            _services = new Services();
            _services.Game.Save = PvpApplyTests.Save(me == Mira ? 2 : 1);
            _own = (byte[])Game.Save.Clone();
            _agreed = DuelSamples.Agreed(PvpApplyTests.Save(1));
            _dialer = new ModNetFakeDialer();
            _clock = 100;
            _host = new ModHost(_services, new ModState { Map = 7, Update = 1, SceneBits = 0 }, null, () => _clock)
            {
                NetOpen = (address, hello) => _link = new NetLink(_dialer, hello, () => 1000, () => 0.5, false),
            };
            string folder = Path.Combine(_dir, "a");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), $"id = \"a\"\nname = \"A\"\nversion = \"1.0\"\napi = {api}\nnet = true\nshared_battle = true\n");
            File.WriteAllText(Path.Combine(folder, "main.lua"), "bs = ffxu.battle_sync\nlink = assert(ffxu.net.connect{ name = 'Tidus' })\nassert(bs.acquire())\n"
                + "function told() local all = {} for _, e in ipairs(bs.poll()) do if e.kind == 'duel' then all[#all + 1] = tostring(e.result) .. ' ' .. tostring(e.winner) .. ' ' .. tostring(e.tell)"
                + " else all[#all + 1] = e.kind end end return table.concat(all, ',') end\n"
                + "function sides() local s = bs.duel_state() if not s then return 'nil' end return table.concat({ tostring(s.id), tostring(s.active), tostring(s.team),"
                + " table.concat(s.a, ''), table.concat(s.b, ''), tostring(s.result), tostring(s.winner) }, ' ') end");
            _host.LoadAll(_dir);
            Runs();
            _dialer.Welcome(_link, me);
            _host.PollNet();
            Lua.Globals["BLOCK"] = NetBytes.Text(PvpSamples.Written(PvpStart.Block(_agreed)));
            Lua.Globals["TEAM_A"] = NetBytes.Text(PvpSamples.Written(_agreed.RecordsA));
        }

        private void Runs() => Assert.That(_host.Find("a").Running, Is.True, _host.Find("a").Error);
        private void Tick(int n = 1) { for (; n > 0; n--) { Game.Step(); _clock += 1 / 30d; _host.PollNet(); _host.PollBattle(); } }
        private string Ask(string call) => Lua.DoString("local a, w = " + call + " return tostring(a) .. ' ' .. tostring(w)").String;
        private const string Agreed = "{ challenger = 7, accepter = 9, block = BLOCK, team_a = TEAM_A }",
            Plan = "{ battle = 0x70003, rules = 0xA3, challenger = 7, accepter = 9, block = BLOCK, team_a = TEAM_A }";

        private void Fights()
        {
            Tick(4);
            Game.DuelLoads();
            Tick();
            Assert.That(Ask("bs.go(0x70003)"), Is.EqualTo("true nil"));
            Tick();
        }

        private void Home()
        {
            Tick(3);
            Assert.That(Game.Save, Is.EqualTo(_own));
            Assert.That(Game.Calls.Where(c => c.StartsWith("commanded", StringComparison.Ordinal)), Is.Empty);
        }

        [Test]
        public void TheChallengersWayFromItsPartyToTheVerdict()
        {
            Load(Sam);
            Assert.That(Ask("bs.duel_supported()"), Is.EqualTo("true nil"));
            Assert.That(Lua.DoString("local p = bs.duel_party() local n = 0 for c in pairs(p.pool) do n = n + 1 end return n .. ' ' .. table.concat(p.front, ',')").String, Is.EqualTo("7 0,1,2"));
            Assert.That(Lua.DoString("team = assert(bs.duel_extract_team({ 4, 0, 2 }, 50)) return team == TEAM_A").Boolean, Is.True, "the sums and all, as Records carry it");
            Assert.That(Ask("bs.duel_playable(team)"), Is.EqualTo("true nil"));
            Assert.That(Ask("sides()"), Is.EqualTo("nil nil"));

            Lua.DoString("BODY = assert(bs.duel_prepare_start(" + Plan + "))");
            Assert.That(Game.Calls, Is.Empty, "only made");
            var start = StartCodec.Read(NetBytes.From(Lua.Globals.Get("BODY").String), out string why);
            Assert.That(start, Is.Not.Null, why);
            Assert.That(PvpStart.Problem(start, start.Opponent, _agreed), Is.Null);
            Assert.That(start.Brnd.Distinct().Count(), Is.GreaterThan(60), "a random seed");
            Assert.That(Lua.DoString("BODY2 = assert(bs.duel_prepare_start(" + Plan + ")) return BODY2 == BODY").Boolean, Is.False, "another each time");

            Assert.That(Ask("bs.start_duel(BODY, " + Agreed + ")"), Is.EqualTo("true nil"));
            Fights();
            Assert.That(Lua.DoString("return sides()").String, Is.EqualTo("458753 true a 024 135 nil nil"));
            Assert.That(Lua.DoString("return told()").String, Is.EqualTo("starting,loaded,began"));
            Game.DuelEnds(PvpResult.BWins);
            Home();
            Assert.That(Lua.DoString("return told()").String.Split(','), Is.EquivalentTo(new[] { "b_wins b false", "ended", "restored" }));
            Assert.That(Lua.DoString("return sides()").String, Is.EqualTo("458753 false a 024 135 b_wins b"));
            Runs();
        }

        [Test]
        public void TheAcceptersWayFromTheStart()
        {
            Load(Mira);
            Lua.Globals["BODY"] = NetBytes.Text(StartCodec.Write(DuelSamples.Start(), out _));
            Assert.That(Lua.DoString("local s = bs.read_start(BODY) return s.opponent == BLOCK and bit32.band(s.rules, 0x20) == 0x20 and s.playable == false").Boolean, Is.True,
                "a duel, and no battle to apply without an agreement");
            Assert.That(Ask("bs.duel_prepare_start(" + Plan + ")"), Is.EqualTo("nil only the challenger makes a duel's start"));
            Assert.That(Ask("bs.start_duel(BODY, " + Agreed + ")"), Is.EqualTo("true nil"));
            Fights();
            Assert.That(Ask("bs.duel_dropped(5, 1)"), Is.EqualTo("false nil"));
            Assert.That(Ask("bs.duel_left(7)"), Is.EqualTo("true nil"));
            Game.DuelEnds();
            Home();
            Assert.That(Lua.DoString("return told()").String, Does.Contain("a_forfeits b false"));
        }

        [Test]
        public void GivingUpIsToldToTheOtherGame()
        {
            Load(Mira);
            Lua.Globals["BODY"] = NetBytes.Text(StartCodec.Write(DuelSamples.Start(), out _));
            Assert.That(Ask("bs.duel_forfeit()"), Is.EqualTo("false " + SharedBattle.NoDuel));
            Assert.That(Ask("bs.start_duel(BODY, " + Agreed + ")"), Is.EqualTo("true nil"));
            Assert.That(Ask("bs.duel_forfeit()"), Is.EqualTo("true nil"));
            Home();
            Assert.That(Lua.DoString("return told()").String, Does.Contain("called_off nil true"));
            Assert.That(Lua.DoString("return sides()").String, Is.EqualTo("458753 false b 024 135 called_off nil"));
        }

        /// <summary>The link is gone in the middle of it: this player has left the duel.</summary>
        [Test]
        public void ALostLinkEndsTheDuel()
        {
            Load(Sam);
            Lua.DoString("assert(bs.start_duel(assert(bs.duel_prepare_start(" + Plan + ")), " + Agreed + "))");
            Fights();
            Lua.DoString("link:close()");
            Tick(2);
            Assert.That(Game.Calls, Has.Some.EqualTo("forfeit 0"));
            Game.DuelEnds();
            Home();
        }

        [Test]
        public void WhatIsInTheWayIsSaid()
        {
            Load(Sam);
            _host.State.SceneBits = ModScene.Menu;
            Assert.That(Ask("bs.duel_prepare_start(" + Plan + ")"), Is.EqualTo("nil a menu is open"));
            _host.State.SceneBits = 0;
            _services.Changer = "Supercharge is on";
            Assert.That(Ask("bs.duel_prepare_start(" + Plan + ")"), Is.EqualTo("nil Supercharge is on"));
            _services.Changer = null;
            Assert.That(Ask("bs.duel_prepare_start{ battle = 1, rules = 0x20, challenger = 7, accepter = 9, block = BLOCK, team_a = TEAM_A }"), Does.Contain("ParityV1"));
            Assert.That(Ask("bs.duel_prepare_start{ battle = 1, rules = 0x21, challenger = 7, accepter = 9, block = 'x', team_a = TEAM_A }"), Does.StartWith("nil "));
            Assert.That(Ask("bs.start_duel('x', " + Agreed + ")"), Does.StartWith("false "));
            Assert.That(Ask("bs.duel_playable('x')"), Does.StartWith("false "));
            Assert.That(Ask("bs.duel_extract_team({}, 50)"), Does.StartWith("nil "));
            Game.Save[PvpSave.ItemCounts]++;
            Assert.That(Ask("bs.duel_prepare_start(" + Plan + ")"), Does.Contain("bag"), "it is not the save that was shown any more");
            foreach (string wrong in new[] { "bs.duel_extract_team({ 7 }, 50)", "bs.duel_extract_team({ 'x' }, 50)", "bs.start_duel('x', { battle = 1 })", "bs.duel_prepare_start{ seed = 1 }", "bs.duel_dropped(-1, 0)" })
                Assert.That(Lua.DoString("return (pcall(function() return " + wrong + " end))").Boolean, Is.False, wrong);
            Assert.That(Game.Calls, Is.Empty);
        }

        /// <summary>A mod's auto-battle would take the other team, who are party members, for friends (mod API 70 has it step aside).</summary>
        [Test]
        public void AModsAutoBattleStepsAsideForADuelAndComesBack()
        {
            string folder = Path.Combine(_dir, "auto");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), "id = \"auto\"\nname = \"Auto\"\nversion = \"1.0\"\napi = 31\n");
            File.WriteAllText(Path.Combine(folder, "main.lua"), "assert(ffxu.autobattle.take_over(true))");
            Load(Sam);
            Assert.That((_host.AutoBattleOwner, _services.OverrideOn), Is.EqualTo(("auto", true)));
            Lua.DoString("assert(bs.start_duel(assert(bs.duel_prepare_start(" + Plan + ")), " + Agreed + "))");
            Assert.That((_host.AutoBattleOwner, _host.SuspendedAutoBattleOwner, _services.OverrideOn), Is.EqualTo(((string)null, "auto", false)), "at once");
            Fights();
            Assert.That(_services.OverrideOn, Is.False);
            Game.DuelEnds(PvpResult.AWins);
            Home();
            Assert.That((_host.AutoBattleOwner, _host.SuspendedAutoBattleOwner, _services.OverrideOn), Is.EqualTo(("auto", (string)null, true)));
        }

        /// <summary>The borrowed save is a stranger's, or has both teams in it: no team is made of it.</summary>
        [Test]
        public void NoTeamIsMadeOfABorrowedSave()
        {
            Load(Sam);
            Lua.DoString("assert(bs.start_duel(assert(bs.duel_prepare_start(" + Plan + ")), " + Agreed + "))");
            Fights();
            foreach (string call in new[] { "bs.duel_party()", "bs.duel_extract_team({ 4 }, 50)" })
                Assert.That(Ask(call), Is.EqualTo("nil the live save is another player's"), call);
        }

        [Test]
        public void AnOlderGameOrModHasNoDuels()
        {
            Load(Sam);
            Game.NoDuels = true;
            Assert.That(Ask("bs.duel_supported()"), Is.EqualTo("false " + SharedBattle.NoDuels));
            Assert.That(Ask("bs.duel_party()"), Is.EqualTo("nil " + SharedBattle.NoDuels));
            _services.NoGame = true;
            Assert.That(Ask("bs.duel_supported()"), Is.EqualTo("false " + SharedBattle.NoGame));
        }

        /// <summary>The duels are API 73's: 71 and 72 are other lanes', so a mod that asks for those is told of no duels.</summary>
        [TestCase(72, false)]
        [TestCase(73, true)]
        public void TheDuelsAreApi73s(int api, bool there)
        {
            Assert.That(ModHost.DuelApi, Is.EqualTo(73));
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(73));
            Load(Sam, api);
            foreach (string call in new[] { "duel_supported", "duel_party", "duel_extract_team", "duel_playable", "duel_prepare_start", "start_duel", "duel_dropped",
                "duel_left", "duel_forfeit", "duel_state" })
                Assert.That(Lua.DoString("return type(bs." + call + ")").String, Is.EqualTo(there ? "function" : "nil"), call);
            Lua.Globals["BODY"] = NetBytes.Text(StartCodec.Write(DuelSamples.Start(), out _));
            Assert.That(Lua.DoString("return bs.read_start(BODY).opponent == " + (there ? "BLOCK" : "nil")).Boolean, Is.True, "read_start");
            Runs();
        }

        /// <summary>A mod that gives up a duel its player has won already is told that it is decided.</summary>
        [Test]
        public void AWonDuelCannotBeGivenUp()
        {
            Load(Sam);
            Lua.DoString("assert(bs.start_duel(assert(bs.duel_prepare_start(" + Plan + ")), " + Agreed + "))");
            Fights();
            Lua.DoString("told()");
            Game.DuelDecides(PvpResult.AWins);
            Assert.That(Ask("bs.duel_forfeit()"), Is.EqualTo("false the duel is decided"));
            Assert.That(Lua.DoString("return told()").String, Is.EqualTo("a_wins a false"));
            Assert.That(Ask("bs.duel_left(9)"), Is.EqualTo("false nil"));
            Game.DuelEnds();
            Home();
            Assert.That(Lua.DoString("return told()").String.Split(','), Is.EquivalentTo(new[] { "ended", "restored" }));
        }
    }
}
