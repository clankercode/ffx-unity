// FFXU (lane B611, mp-battle-api): ffxu.battle_sync as a mod sees it (mod API 61): every call, its refusals, and the ways
// out that do not need the mod: it stops, its link goes, the player leaves from the Esc menu.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime.EquipmentMarks;
using NUnit.Framework;
using Owner = FFXU.Interop.FfxGame.BattleSyncOwner;

namespace FFXU.Tests
{
    public sealed class ModBattleSyncApiTests
    {
        private sealed class Services : ModBattleSyncServices, IModAutoBattle, IModCheats, IModAutoLife, IModEquipMarks, IModEquipGear
        {
            public int Grants, Clears;
            public bool ClearPartyEternalAutolife(out string error) { error = ""; Clears++; return true; }
            public bool CheatsAllowed => true;
            public long GrantAp(uint mask, uint amount, out string error) { error = ""; return ++Grants; }
            public int GrantApResult(long ticket, out string json) { json = ""; return 0; }
            public IReadOnlyList<ModMember> Members() => new[] { new ModMember { Index = 0, Name = "Tidus", Joined = true } };
            public EquipmentMarksStore EquipMarks { get; set; }
            public bool TryGetGear(int slot, out GearIdentity gear)
            {
                gear = new GearIdentity((ushort)slot, new GearFingerprint(101, 0, false, 2, 0x8001, 0xffff, 0xffff, 0xffff));
                return true;
            }
            public FFXU.Runtime.UI.Battle.AutoBattleState ReadAutoBattleState() => null;
            public string ResolveCommandName(int id) => "";
            public bool SetAutoBattleOverride(bool on) => true;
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
        private BattleSyncFakeGame Game => _services.Game;

        [SetUp]
        public void Make()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b611-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new Services();
            _dialer = new ModNetFakeDialer();
            _clock = 100;
            _host = new ModHost(_services, new ModState { Map = 7, Update = 1 }, null, () => _clock)
            {
                NetOpen = (address, hello) => _link = new NetLink(_dialer, hello, () => 1000, () => 0.5, false),
            };
        }

        [TearDown]
        public void Clean()
        {
            _host.UnloadAll();
            _host.WaitNetEnd(100);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private void Write(string id, string lua, string keys = "net = true\nshared_battle = true\n", int api = 61)
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), $"id = \"{id}\"\nname = \"Mod {id}\"\nversion = \"1.0\"\napi = {api}\n{keys}");
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        /// <summary>A mod that holds the battle and runs <c>step(text)</c>, a piece of Lua, on each update.</summary>
        private const string Lib = "bs = ffxu.battle_sync\n"
            + "function say(...) local t = {...} for i = 1, select('#', ...) do t[i] = tostring(t[i]) end ffxu.log(table.concat(t, ' ')) end\n"
            + "link = assert(ffxu.net.connect{ name = 'Tidus' })\nsay('acquire', bs.acquire())\n";

        /// <summary>Loads mod "a" with <paramref name="update"/> as its update handler, its link up.</summary>
        private void Load(string update, string more = "")
        {
            Write("a", Lib + more + "\nffxu.on('update', function()\n" + update + "\nend)");
            _host.LoadAll(_dir);
            Runs();
            _dialer.Welcome(_link);
            _host.PollNet();
        }

        private void Runs() => Assert.That(_host.Find("a").Running, Is.True, _host.Find("a").Error);
        private void Update() { _host.Fire(ModEvent.Update); Runs(); }
        private void Tick() { Game.Step(); _clock += 1 / 30d; _host.PollNet(); _host.PollBattle(); }
        private string[] Said(string first) => _services.Said.Where(l => l.StartsWith(first + " ", StringComparison.Ordinal)).ToArray();

        private const string GuestSeats = "say('seats', bs.set_seats{ [0] = 'remote', [1] = 'local', [0x14] = 'host', [30] = 'ai' })\n";

        /// <summary>A guest whose battle runs. <c>mode</c> picks what an update does.</summary>
        private void GuestRuns(string update = "")
        {
            byte[] body = StartCodec.Write(Start(), out _);
            File.WriteAllText(Path.Combine(_dir, "start.txt"), "");
            Load("n = n + 1\nif n == 1 then say('arm', bs.arm('guest'))\n" + GuestSeats
                + "elseif n == 2 then for _, b in ipairs(link:poll()) do say('apply', bs.apply_start(b:sub(2))) end\n"
                + "elseif n == 3 then say('go', bs.go(0x00070001))\nelse " + update + "\nend", "n = 0");
            Update();
            var message = new byte[body.Length + 1];
            message[0] = 0x9E;
            body.CopyTo(message, 1);
            _dialer.Say(_link, message);
            Update();
            for (int i = 0; i < 4; i++) Tick();
            Game.Loaded();
            Tick();
            Update();
            Tick();
            Assert.That(_host.Battle.Phase, Is.EqualTo(SharedBattle.Phases.Running), string.Join("\n", _services.Logs));
        }

        private static BattleStart Start()
        {
            var s = StartCodecTests.Sample();
            s.Flags = BattleStart.Random | BattleStart.Ambush;
            s.Save = BattleSyncFakeGame.Block(9);
            return s;
        }

        [Test]
        public void WhatIsSupportedNeedsNoOwner()
        {
            Write("a", "local s = ffxu.battle_sync.supported()\n"
                + "ffxu.log(string.format('%s %s %s %s %s %s %s', tostring(s.duel_auto_life), tostring(s.parity1), tostring(s.parity2), tostring(s.fiend_seats), tostring(s.overdrives), tostring(s.hash_no_cues), tostring(s.data_hash)))\n"
                + "ffxu.log('write ' .. tostring(pcall(function() s.parity2 = true end)))\n"
                + "ffxu.log('phase ' .. ffxu.battle_sync.status().phase .. ' ' .. #ffxu.battle_sync.poll())");
            _host.LoadAll(_dir);
            Runs();
            Assert.That(_services.Said.Take(1), Is.EqualTo(new[] { "true true true true true true 4660" }));
            Assert.That(_services.Said[1], Does.StartWith("write false"));
            Assert.That(_services.Said[2], Is.EqualTo("phase off 0"));
        }

        /// <summary>The digest reads five whole tables: once for each game, and again when what it is of may be another.</summary>
        [Test]
        public void TheTablesAreDigestedOnceForEachGame()
        {
            Write("b", "");
            Write("files", "ffxu.on('update', function() if go then go = false assert(ffxu.data.override_file('ffx_ps2/x.bin', 'x.bin')) end end) go = false\n"
                + "ffxu.on('battle_end', function() go = true end)", "", 3);
            File.WriteAllText(Path.Combine(_dir, "files", "x.bin"), "x");
            Load("say('hash', bs.supported().data_hash)");
            void Says(string hash, int digests, string when, int times = 3)
            {
                (Game.Hashed, _host.State.Update) = (0, _host.State.Update + 1);
                _services.Logs.Clear();
                for (int i = 0; i < times; i++) Update();
                Assert.That(Said("hash"), Is.EqualTo(Enumerable.Repeat("hash " + hash, times)), when);
                Assert.That(Game.Hashed, Is.EqualTo(digests), when);
            }
            Game.Hash = 0;
            Says("nil", 3, "not read yet: asked again");
            Game.Hash = 5;
            Says("5", 1, "read");
            Says("5", 0, "kept");
            _services.Game = new BattleSyncFakeGame { Hash = 6 };
            Says("6", 1, "another game");
            _services.NoGame = true;
            Says("nil", 0, "no game");
            (_services.NoGame, Game.Hash) = (false, 7);
            Says("7", 1, "it is back");
            Game.Running = false;
            Says("nil", 0, "it stopped");
            (Game.Running, Game.Hash) = (true, 8);
            Says("8", 1, "it runs again");
            Game.Hash = 9;
            _host.Reload("b");
            Says("9", 1, "a mod was loaded anew");
            Game.Hash = 10;
            _host.Fire(ModEvent.BattleEnd); // "files" replaces a file at the next update, after "a" has asked
            Says("9", 0, "before the file", 1);
            Says("10", 1, "a mod replaced a file");
            Game.Hash = 11;
            _host.LoadAll(_dir);
            Runs();
            Says("11", 1, "every mod was loaded anew");
        }

        [Test]
        public void OnlyTheOwnerGetsAnywhere()
        {
            Write("b", "local bs = ffxu.battle_sync\nlocal function say(n, a, w) ffxu.log(n .. ' ' .. tostring(a) .. ' ' .. tostring(w)) end\n"
                + "say('b', bs.arm('host')) say('b', bs.set_seats{}) say('b', bs.start_message{}) say('b', bs.apply_start('x')) say('b', bs.go(0))\n"
                + "say('b', bs.command(1, 1, 'x')) say('b', bs.plain(1, 1)) say('b', bs.abort())");
            Load("");
            Assert.That(_host.Find("b").Running, Is.True, _host.Find("b").Error);
            Assert.That(Said("b"), Is.EqualTo(Enumerable.Range(0, 8).Select(i => (i == 2 ? "b nil " : "b false ") + ModHost.BattleNotHeld)), "start_message answers with a value, or nil");
            Assert.That(Game.Calls, Is.Empty);
        }

        [Test]
        public void ArmNeedsASessionAndNothingElseThatChangesBattles()
        {
            Write("a", Lib + "say('early', bs.arm('host'))\nffxu.on('update', function() say('arm', bs.arm('host', 1)) end)");
            _host.LoadAll(_dir);
            Runs();
            Assert.That(Said("early"), Is.EqualTo(new[] { "early false " + ModHost.BattleNoLink }), "a link that is still connecting has no room");
            _dialer.Welcome(_link);
            _host.PollNet();
            _services.Changer = "Supercharge is on";
            Update();
            _services.Changer = null;
            Update();
            Assert.That(Said("arm"), Is.EqualTo(new[] { "arm false Supercharge is on", "arm true" }));
            Assert.That(Game.Calls, Is.EqualTo(new[] { "arm 1", "enforce", "hold" }));
        }

        [Test]
        public void AWrongArgumentIsAnErrorInTheMod()
        {
            foreach (string call in new[] { "bs.arm('boss')", "bs.set_seats{ [0] = 'mine' }", "bs.set_seats{ [31] = 'ai' }", "bs.set_seats{ x = 'ai' }", "bs.go(-1)", "bs.go(1.5)",
                "bs.start_message{ save = 'x' }", "bs.start_message{ battle = -1 }", "bs.plain(1, 1, { mine = true })", "bs.command(1, 1, ('x'):rep(72), 0, { point = 0 })", "bs.poll(0)", "bs.command(1, 1)",
                "bs.begin()", "bs.begin('0x460004')", "bs.begin(1, 'ambush')", "bs.begin(1, 1)", "bs.begin(1, true)" })
            {
                Clean();
                Make();
                Load("say('ok', pcall(function() " + call + " end))");
                Update();
                Assert.That(Said("ok").Single(), Does.StartWith("ok false"), call);
            }
        }

        /// <summary>The monsters' own stream (2) is built on the first rule (1), which comes with it: no start has the one alone.</summary>
        [TestCase(1, 1u)]
        [TestCase(2, 3u)]
        [TestCase(3, 3u)]
        [TestCase(130, 131u)]
        [TestCase(131, 131u)]
        public void AHostMayGiveTheMonstersTheirOwnStream(int rules, uint armed)
        {
            Load("say('arm', bs.arm('host', " + rules + "))");
            Update();
            Assert.That(Said("arm"), Is.EqualTo(new[] { "arm true" }));
            Assert.That((Game.Armed, Game.Rules, (uint)_host.Battle.Rules), Is.EqualTo((true, armed, armed)));
        }

        // ---- begin ------------------------------------------------------------------------------------------------------

        /// <summary>A mod that arms as <paramref name="role"/>, then runs <paramref name="call"/> once, with the player free to
        /// act unless <paramref name="scene"/> says else. Every update says what happened.</summary>
        private void Begins(string call, string role = "host", int scene = 0, Action before = null)
        {
            Load("n = n + 1\nif n == 1 then say('arm', bs.arm(" + (role == null ? "nil" : "'" + role + "', 3") + ")) elseif n == 2 then say('begin', " + call + ") end\n"
                + "for _, e in ipairs(bs.poll()) do say('event', e.kind, e.label, e.first_strike, e.rules, e.why) end", "n = 0");
            Update();
            _host.State.SceneBits = scene;
            before?.Invoke();
            Update();
        }

        [TestCase("", -1, "nil")]
        [TestCase(", nil", -1, "nil")]
        [TestCase(", 'party'", 1, "party")]
        [TestCase(", 'fiends'", 2, "fiends")]
        public void AHostBeginsABattleThatIsShared(string strike, int asked, string told)
        {
            Begins("bs.begin(0x460004" + strike + ")");
            Assert.That(Said("begin"), Is.EqualTo(new[] { "begin true" }));
            Assert.That(Game.Begun, Is.EqualTo(new[] { (0x00460004u, asked) }));
            Tick();
            Update();
            Assert.That(Said("event"), Is.EqualTo(new[] { "event starting 4587524 " + told + " 3 nil" }));
            Assert.That((_host.Battle.Phase, Game.AtBarrier), Is.EqualTo((SharedBattle.Phases.Loading, true)), "it waits for the others");
        }

        /// <summary>In a room where everybody fights alone, whoever touches a fiend begins its battle, not only the host.</summary>
        [Test]
        public void AGuestBeginsABattleOfItsOwn()
        {
            Begins("bs.begin(0x460004, 'party')", "guest");
            Assert.That(Said("begin"), Is.EqualTo(new[] { "begin true" }));
            Tick();
            Game.Loaded();
            Tick();
            Update();
            Assert.That((Game.InBattle, Game.AtBarrier, Game.Shared), Is.EqualTo((true, false, false)), "nobody is waited for");
            Assert.That((_host.Battle.Phase, _host.Battle.Role), Is.EqualTo((SharedBattle.Phases.Armed, SharedBattle.Roles.Guest)));
            Assert.That(Said("event"), Is.Empty);
        }

        [TestCase(ModScene.Battle, "in a battle")]
        [TestCase(ModScene.Menu, "a menu is open")]
        [TestCase(ModScene.Dialog, "somebody is talking")]
        [TestCase(ModScene.Cutscene, "in a cutscene")]
        [TestCase(ModScene.Loading, "a room is loading")]
        [TestCase(ModScene.NoPlayer, "there is no player character")]
        [TestCase(-1, "there is no player character")]
        public void NoBattleBeginsWhileThePlayerIsInTheMiddleOfSomething(int scene, string why)
        {
            foreach (string role in new[] { "host", "guest" })
            {
                Begins("bs.begin(0x460004)", role, scene);
                Assert.That(Said("begin"), Is.EqualTo(new[] { "begin false " + why }), role);
                Assert.That(Game.Calls, Has.None.EqualTo("begin"), "the game is not even asked");
                Clean();
                Make();
            }
        }

        [Test]
        public void NoBattleBeginsInAPausedGame()
        {
            Begins("bs.begin(0x460004)", before: () => _host.State.Paused = true);
            Assert.That(Said("begin"), Is.EqualTo(new[] { "begin false the game is paused" }));
            Assert.That(Game.Calls, Has.None.EqualTo("begin"));
        }

        [Test]
        public void NoBattleBeginsWithoutBeingArmed()
        {
            Begins("bs.begin(0x460004)", null);
            Assert.That(Said("begin"), Is.EqualTo(new[] { "begin false " + SharedBattle.NotArmed }));
            Assert.That(Game.Calls, Has.None.EqualTo("begin"));
        }

        /// <summary>A label is another player's word: none of these is an error in the mod.</summary>
        [TestCase("0x460005", true)]
        [TestCase("0", true)]
        [TestCase("4294967295", true)]
        [TestCase("-1", false)]
        [TestCase("4587524.5", false)]
        [TestCase("4294967296", false)]
        [TestCase("4299554820", false)] // the known one and 2^32
        [TestCase("1/0", false)]
        [TestCase("0/0", false)]
        public void ABattleNobodyKnowsIsRefused(string label, bool asked)
        {
            Begins("bs.begin(" + label + ")");
            Assert.That(Said("begin"), Is.EqualTo(new[] { "begin false this game does not know that battle" }));
            Assert.That(Game.Calls.Contains("begin"), Is.EqualTo(asked), "only the game knows its tables");
            Assert.That((Game.Begun.Count, _host.Battle.Phase), Is.EqualTo((0, SharedBattle.Phases.Armed)));
        }

        /// <summary>What the game itself says is what the mod hears.</summary>
        [TestCase(FfxGame.BattleSyncRefusal.InBattle, "a battle runs")]
        [TestCase(FfxGame.BattleSyncRefusal.Locked, "the game takes no battle now")]
        [TestCase(FfxGame.BattleSyncRefusal.Busy, "a room change, a menu or a movie is in the way")]
        [TestCase(FfxGame.BattleSyncRefusal.Pending, "another battle is on its way")]
        [TestCase(FfxGame.BattleSyncRefusal.NoControl, "the player is in a talk or a cutscene")]
        public void TheGamesOwnRefusalIsSaid(FfxGame.BattleSyncRefusal refusal, string why)
        {
            Begins("bs.begin(0x460004)", before: () => Game.BeginRefusals.Enqueue(refusal));
            Assert.That(Said("begin"), Is.EqualTo(new[] { "begin false " + why }));
        }

        /// <summary>The game looks again when it is about to begin: a menu may have opened in between.</summary>
        [Test]
        public void ABattleThatDoesNotBeginAfterAllIsTold([Values("host", "guest")] string role)
        {
            Begins("bs.begin(0x460004)", role, before: () => Game.LateRefusals.Enqueue(FfxGame.BattleSyncRefusal.Busy));
            Assert.That(Said("begin"), Is.EqualTo(new[] { "begin true" }));
            Tick();
            Update();
            Assert.That(Said("event"), Is.EqualTo(new[] { "event refused nil nil nil a room change, a menu or a movie is in the way" }));
            Assert.That((_host.Battle.Phase, Game.Armed, Game.InBattle), Is.EqualTo((SharedBattle.Phases.Armed, true, false)));
            Assert.That(_services.Toasts, Has.None.StartsWith("You play this battle alone now"));
        }

        [Test]
        public void NoSecondBattleBeginsWhileOneIsShared()
        {
            Begins("bs.begin(0x460004)");
            Tick();
            Assert.That(_host.Battle.Begin(Game, 0x00460004, -1), Is.EqualTo("a shared battle runs"));
            Assert.That(Game.Begun, Has.Count.EqualTo(1));
        }

        /// <summary>A host's battle would wait for a start that <c>start_message</c> then refuses. A guest's is its own affair.</summary>
        [TestCase("host", "begin false the file mod Hard mode replaces game files")]
        [TestCase("guest", "begin true")]
        public void AConflictStopsAHostsBattleBeforeItWaits(string role, string said)
        {
            Begins("bs.begin(0x460004)", role, before: () => _services.Changer = "the file mod Hard mode replaces game files");
            Assert.That(Said("begin"), Is.EqualTo(new[] { said }));
        }

        [Test]
        public void AHostSendsAStartAndTakesCommands()
        {
            Load("n = n + 1\n"
                + "if n == 1 then say('arm', bs.arm('host', 1)) say('seats', bs.set_seats{ [0] = 'local', [1] = 'remote' })\n"
                + "elseif n == 2 then local body, why = bs.start_message{ battle = 0x00070001, flags = 1, seats = { [0] = 7, [1] = 9 } } say('body', type(body), why)\n"
                + "  local s = assert(bs.read_start(body)) say('start', s.battle, s.map, s.formation, s.flags, s.rules, s.first_strike, s.playable, s.seats[0], s.seats[1], s.seats[30], s.save, s.rnd)\n"
                + "elseif n == 3 then say('go', bs.go(0x00070001))\n"
                + "elseif n == 4 then say('command', bs.command(1, 1, link_block, 5)) say('again', bs.plain(1, 1, { point = 1 })) say('mine', bs.plain(1, 0)) say('own', bs.plain(1, 0, { own = true }))\n"
                + "  say('short', bs.command(1, 1, 'abc')) say('gil', bs.command(1, 1, link_block, -1))\n"
                + "end\nfor _, e in ipairs(bs.poll()) do say('event', e.kind, e.battle, e.turn, e.actor, e.point, e.seat, e.hash, e.block and #e.block, e.gil) end",
                "n = 0 link_block = string.char(1, 0, 0, 1, 0, 0, 0, 0, 0, 0x30, 0) .. string.char(0):rep(61)");
            Update();
            Assert.That(Game.Seats[1], Is.EqualTo(Owner.Remote));
            Game.OwnBattle();
            Tick();
            Update();
            Assert.That(Said("body"), Is.EqualTo(new[] { "body string nil" }));
            Assert.That(Said("start"), Is.EqualTo(new[] { "start 458753 70 5 1 1 nil true 7 9 0 nil nil" }), "never the save nor the random numbers");
            Game.Loaded();
            Tick();
            Update();
            Tick();
            Game.Turn(1, 77);
            Game.Point(1);
            Tick();
            Update();
            // the picked id of that block is 0, which is Tidus for a party member: a switch to him, say
            Assert.That(Said("command"), Is.EqualTo(new[] { "command true" }));
            Assert.That(Said("again"), Is.EqualTo(new[] { "again false that menu point has its command" }));
            Assert.That(Said("mine"), Is.EqualTo(new[] { "mine false the actor is this player's" }));
            Assert.That(Said("own"), Is.EqualTo(new[] { "own true" }));
            Assert.That(Said("short"), Is.EqualTo(new[] { "short false a command has 72 bytes, not 3" }));
            Assert.That(Said("gil"), Is.EqualTo(new[] { "gil false the gil is out of range" }));
            Assert.That(Game.Submitted[0].Gil, Is.EqualTo(5));
            Assert.That(Said("event"), Does.Contain("event starting 0 nil nil nil nil nil nil nil").And.Contain("event turn 458753 1 1 nil nil 77 nil nil")
                .And.Contain("event menu 458753 1 1 1 remote nil nil nil"));
        }

        [Test]
        public void AGuestPlaysTheHostsStart()
        {
            GuestRuns("for _, e in ipairs(bs.poll()) do if e.kind == 'ended' then say('saved', e.save_hash) end say('event', e.kind, e.result, e.exit, e.spoils and e.spoils.gil, e.spoils and e.spoils.items[0x2000], e.spoils and e.spoils.ap[0], e.spoils and e.spoils.ap[1]) end\n"
                + "local s = bs.status() say('status', s.owner, s.role, s.phase, s.battle, s.borrowed)");
            Assert.That(Said("apply").Concat(Said("go")), Is.EqualTo(new[] { "apply true", "go true" }));
            Assert.That((Game.Seats[1], Game.Seats[0x14]), Is.EqualTo((Owner.Local, Owner.Host)));
            Update();
            Assert.That(Said("status").Last(), Is.EqualTo("status a guest running 458753 true"));
            Game.Over();
            Tick();
            Update();
            Assert.That(Said("saved"), Is.EqualTo(new[] { "saved 2612166815" }));
            Assert.That(Said("event"), Does.Contain("event ended victory nil nil nil nil nil").And.Contain("event restored nil win 120 2 12 34"));
            Assert.That(Said("status").Last(), Is.EqualTo("status a guest armed 0 false"));
            Assert.That(Game.Save, Is.EqualTo(Game.Own));
        }

        [Test]
        public void BytesThatAreNoStartAreRefused()
        {
            Load("say('read', bs.read_start('')) say('read', bs.read_start('hello')) say('read', bs.read_start(('x'):rep(400)))\n"
                + "say('read', bs.read_start('Ā')) say('arm', bs.arm('guest')) say('seats', bs.set_seats{}) say('apply', bs.apply_start(('x'):rep(400)))");
            Update();
            Assert.That(Said("read"), Has.Length.EqualTo(4).And.All.Match("^read nil .+"));
            Assert.That(Said("apply").Single(), Does.Match("^apply false .+"));
            Assert.That(Game.Calls, Has.None.EqualTo("borrow"));
        }

        [Test]
        public void AMonstersMovesAndItsCommand()
        {
            Game.Fiends[0x14] = new[]
            {
                new FfxGame.BattleFiendMove { Id = 0x4001, Mp = 4, Usable = true, Scope = FfxGame.BattleFiendScope.Group, Targets = new[] { 3u, 4u } },
                new FfxGame.BattleFiendMove { Id = 0x6002, Mp = 0, Usable = false, Scope = FfxGame.BattleFiendScope.One, Targets = new[] { 8u } },
            };
            Load("local f = bs.fiend(20) say('fiend', f.actor, #f.moves, table.concat(f.targets, ','))\n"
                + "for _, v in ipairs(f.moves) do say('move', v.id, v.name, v.mp, v.usable, v.scope, #v.targets, table.concat(v.targets[1], ',')) end\n"
                + "local block = bs.fiend_command(20, 0x4001, f.moves[1].targets[1]) say('block', #block, block:unicode(1, 1), block:unicode(9, 10)) say('hit', block:unicode(17, 20))\n"
                + "say('single', #bs.fiend_command(20, 0x4001, 2)) say('no', bs.fiend_command(20, 0x4001)) say('no', bs.fiend_command(20, 0x6002, 3)) say('no', bs.fiend_command(20, 7, 3))\n"
                + "say('none', bs.fiend(21)) say('none', bs.fiend(0)) say('none', bs.fiend_command(3, 0x4001, 1)) say('bad', pcall(bs.fiend_command, 20, 0x4001, 18)) say('bad', pcall(bs.fiend, 300))");
            Update();
            Assert.That(Said("fiend"), Is.EqualTo(new[] { "fiend 20 2 0,1,2" }), "what a usable move reaches");
            Assert.That(Said("move"), Is.EqualTo(new[] { "move 16385 0x4001 4 true group 2 0,1", "move 24578 0x6002 0 false one 1 3" }));
            Assert.That(Said("block").Concat(Said("hit")).Concat(Said("single")), Is.EqualTo(new[] { "block 72 20 1 64", "hit 3 0 0 0", "single 72" }));
            Assert.That(Said("no"), Is.EqualTo(new[] { "no nil the move needs a target", "no nil the move cannot be used now", "no nil the monster has no move 0x0007" }));
            Assert.That(Said("none"), Is.EqualTo(Enumerable.Repeat("none nil " + SharedBattle.NoFiend, 3)));
            Assert.That(Said("bad"), Has.Length.EqualTo(2).And.All.StartsWith("bad false"));
        }

        [Test]
        public void AnUnfitCommandIsTold()
        {
            GuestRuns("for _, e in ipairs(bs.poll()) do if e.kind == 'unfit' then say('unfit', e.turn, e.actor, e.point, e.why) end end");
            Game.Turn(0x14, 1);
            Game.Point(0x14);
            Game.Unfit(0x14, FfxGame.BattleSyncUnfit.Command);
            Tick();
            Update();
            Assert.That(Said("unfit"), Is.EqualTo(new[] { "unfit 1 20 1 the actor does not have it now" }));
        }

        // ---- the ways out that need no mod --------------------------------------------------------------------------

        private static readonly string[] Ways = { "off", "reload", "error", "all", "switch", "link closed", "link lost", "new session", "esc menu", "release", "disarm", "abort" };

        [Test]
        public void EveryWayOutGivesTheSeatsAndTheSaveBack([ValueSource(nameof(Ways))] string way)
        {
            GuestRuns("if way == 'release' then bs.release() elseif way == 'disarm' then bs.arm(nil) elseif way == 'abort' then bs.abort('enough') elseif way == 'error' then local x = nil x.y = 1 "
                + "elseif way == 'link closed' then link:close() end way = '" + way + "'");
            Assert.That(Game.Save, Is.Not.EqualTo(Game.Own));
            _host.Fire(ModEvent.Update); // names the way
            _services.Toasts.Clear();
            switch (way)
            {
                case "off": _host.SetEnabled("a", false); break;
                case "reload": Write("a", ""); _host.Reload("a"); break;
                case "all": _host.UnloadAll(); break;
                case "switch": _services.Allowed = false; break;
                case "link lost": _link.Close("gone", false); break;
                case "new session": _link.Info.Session++; break;
                case "esc menu": Assert.That(_host.LeaveBattle(), Is.True); break;
                default: for (int i = 0; i < 20 && _host.Battle.Shared && _host.Find("a").Running; i++) _host.Fire(ModEvent.Update); break;
            }
            for (int i = 0; i < 3; i++) Tick();
            Assert.That(_host.Battle.Shared, Is.False);
            bool armedAgain = way == "esc menu" || way == "abort"; // for the next battle, with the seats kept
            Assert.That(Game.Armed, Is.EqualTo(armedAgain));
            if (!armedAgain) Assert.That(Game.Seats, Is.All.EqualTo(Owner.Game));
            Assert.That(_services.Toasts, Has.Some.StartsWith("You play this battle alone now"), "the player is told");
            Assert.That(Game.InBattle, Is.True, "it is played on alone");
            Game.Over(FfxGame.BattleSyncEvent.Escape, "flee");
            for (int i = 0; i < 3; i++) Tick();
            Assert.That(Game.Save, Is.EqualTo(Game.Own));
            if (!armedAgain) Assert.That((Game.Enforced, _host.Battle.Idle), Is.EqualTo((false, true)));
        }

        /// <summary>The battle is won and its results are open: whatever ends the sharing now, the win is the player's.</summary>
        [Test]
        public void NoWayOutCostsAWin([Values("off", "reload", "switch", "link closed", "link lost", "new session", "release", "disarm")] string way)
        {
            GuestRuns("if way == 'release' then bs.release() elseif way == 'disarm' then bs.arm(nil) elseif way == 'link closed' then link:close() end way = '" + way + "'");
            Game.LateReturnCosts = true;
            Game.Over(results: true);
            Tick();
            Assert.That((_host.Battle.Phase, Game.Borrowed), Is.EqualTo((SharedBattle.Phases.Armed, true)));
            _host.Fire(ModEvent.Update); // names the way
            switch (way)
            {
                case "off": _host.SetEnabled("a", false); break;
                case "reload": Write("a", ""); _host.Reload("a"); break;
                case "switch": _services.Allowed = false; break;
                case "link lost": _link.Close("gone", false); break;
                case "new session": _link.Info.Session++; break;
                default: Update(); break;
            }
            for (int i = 0; i < 3; i++) Tick();
            Assert.That((Game.Armed, Game.Borrowed), Is.EqualTo((false, true)), "the sharing is over, the results are not");
            Game.CloseResults();
            Tick();
            Assert.That(Game.LastExit, Is.EqualTo("win"));
            Assert.That(Game.Save, Is.EqualTo(Game.Own));
            Assert.That((Game.Enforced, _host.Battle.Idle), Is.EqualTo((false, true)));
        }

        /// <summary>What a mod does whose role changes: it arms again, without <c>arm(nil)</c>.</summary>
        [Test]
        public void ARoleThatChangesLeavesNoBattleWaiting()
        {
            Load("n = n + 1 if n == 1 then say('arm', bs.arm('host', 1)) elseif n == 2 then say('arm', bs.arm('guest')) end", "n = 0");
            Update();
            Update();
            Assert.That(Said("arm"), Is.EqualTo(new[] { "arm true", "arm true" }));
            Game.OwnBattle();
            Tick();
            Game.Loaded();
            for (int i = 0; i < 3; i++) Tick();
            Assert.That((Game.Armed, Game.AtBarrier, _host.Battle.Shared), Is.EqualTo((true, false, false)));
        }

        [Test]
        public void ABrokenConnectionThatResumesEndsNothing()
        {
            GuestRuns();
            _dialer.Last.Events.Lost(_dialer.Last, "cut");
            _link.Pump();
            Tick();
            Assert.That(_link.State, Is.EqualTo(NetState.Resuming));
            Assert.That(_host.Battle.Phase, Is.EqualTo(SharedBattle.Phases.Running));
        }

        [Test]
        public void TheEscMenuHasNothingToLeaveWithoutABattle() => Assert.That(_host.LeaveBattle(), Is.False);

        [Test]
        public void AGameThatIsGoneIsNoneToLeave()
        {
            GuestRuns();
            _services.NoGame = true; // it stopped, and no frame has passed since
            Assert.That(_host.LeaveBattle(), Is.False);
            _host.PollBattle();
            Assert.That((_host.Battle.Shared, _host.Battle.Idle), Is.EqualTo((false, true)));
        }

        // ---- what else would change the battle ----------------------------------------------------------------------

        [Test]
        public void NothingElseChangesBattlesWhileOneIsShared()
        {
            Write("sab", "function try() local a, w = ffxu.autobattle.take_over(true) ffxu.log('take ' .. tostring(a) .. ' ' .. tostring(w))\n"
                + "local b, y = ffxu.data.override_file('ffx_ps2/x.bin', 'x.bin') ffxu.log('file ' .. tostring(b) .. ' ' .. tostring(y)) end\nffxu.on('update', try)", "", 31);
            File.WriteAllText(Path.Combine(_dir, "sab", "x.bin"), "x");
            Load("n = n + 1 if n == 1 then say('arm', bs.arm('host')) elseif n == 2 then say('arm', bs.arm(nil)) end", "n = 0");
            Update(); // "a" runs first: armed before the other one asks
            Assert.That(Said("arm"), Is.EqualTo(new[] { "arm true" }));
            Assert.That(Said("take").Concat(Said("file")), Is.EqualTo(new[] { "take false " + ModHost.BattleSharing, "file false " + ModHost.BattleSharing }));
            Update();
            Assert.That(Said("take").Last(), Is.EqualTo("take true nil"), "over: it may again");
        }

        /// <summary>The player can switch a file mod on between two battles, long after the mod armed.</summary>
        [Test]
        public void WhatCameAfterArmingIsSeenWhenABattleStarts()
        {
            Load("n = n + 1 if n == 1 then say('arm', bs.arm('host')) bs.set_seats{} elseif n == 2 then say('body', bs.start_message{ battle = 1 }) say('arm', bs.arm(nil)) end", "n = 0");
            Update();
            Game.OwnBattle();
            Tick();
            _services.Changer = "the file mod Hard mode replaces game files";
            Update();
            Assert.That(Said("body"), Is.EqualTo(new[] { "body nil the file mod Hard mode replaces game files" }));

            byte[] body = StartCodec.Write(Start(), out _);
            Clean();
            Make();
            Load("n = n + 1 if n == 1 then say('arm', bs.arm('guest')) bs.set_seats{ [1] = 'local' } else for _, b in ipairs(link:poll()) do say('apply', bs.apply_start(b:sub(2))) end end", "n = 0");
            Update();
            var message = new byte[body.Length + 1];
            message[0] = 0x9E;
            body.CopyTo(message, 1);
            _dialer.Say(_link, message);
            _services.Changer = "the enemy editor's changes are in use (2 files)";
            Update();
            Assert.That(Said("apply"), Is.EqualTo(new[] { "apply false the enemy editor's changes are in use (2 files)" }));
            Assert.That(Game.Calls, Has.None.EqualTo("borrow"));
        }

        [Test]
        public void NoCheatAndNoGearMarkWhileTheSaveIsAnotherPlayers()
        {
            _services.EquipMarks = new EquipmentMarksStore(_dir) { Borrowed = () => Game.Borrowed };
            _services.EquipMarks.SetSaveIdentity("dev-1");
            Write("c", "ffxu.on('update', function() local a, w = ffxu.cheats.grant_ap(0, 5) ffxu.log('grant ' .. tostring(a) .. ' ' .. tostring(w))\n"
                + "local b, y = ffxu.equip_marks.set(3, 'sale') ffxu.log('mark ' .. tostring(b) .. ' ' .. tostring(y)) end)", "cheats = true\n", 33);
            GuestRuns();
            _services.Logs.Clear();
            var before = (_services.Grants, _services.EquipMarks.Version);
            _host.Fire(ModEvent.Update);
            Assert.That(_host.Find("c").Running, Is.True, _host.Find("c").Error);
            Assert.That(Said("grant"), Is.EqualTo(new[] { "grant false " + ModHost.BattleSharing }));
            Assert.That(Said("mark"), Is.EqualTo(new[] { "mark false " + ModHost.BattleSharing }));
            Assert.That((_services.Grants, _services.EquipMarks.Version), Is.EqualTo(before));
        }

        [Test]
        public void CheatsAllowedSaysWhatTheGateDoes()
        {
            Write("c", "ffxu.on('update', function() local a, w = ffxu.cheats.allowed() ffxu.log('allowed ' .. tostring(a) .. ' ' .. tostring(w)) end)", "cheats = true\n", 12);
            GuestRuns();
            Assert.That(Said("allowed").First(), Is.EqualTo("allowed true nil"), "nothing is shared yet");
            _services.Logs.Clear();
            Update();
            Assert.That(Said("allowed"), Is.EqualTo(new[] { "allowed false " + ModHost.BattleSharing }));
            Assert.That(_host.CheatGate(_host.Find("c")), Is.EqualTo(ModHost.BattleSharing));
            Assert.That(_host.LeaveBattle(), Is.True);
            _services.Logs.Clear();
            Update();
            Assert.That(Said("allowed"), Is.EqualTo(new[] { "allowed true nil" }), "the player plays alone again");
        }

        /// <summary>The bundled mod asks <c>allowed()</c> first. In a shared battle the switch it would name is on.</summary>
        [Test]
        public void TheAutoLifeOptionNamesTheSharedBattleAndNotTheSwitch()
        {
            string bundled = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods", "no-auto-life"), copy = Path.Combine(_dir, "no-auto-life");
            Directory.CreateDirectory(copy);
            foreach (string name in new[] { "mod.toml", "main.lua" }) File.Copy(Path.Combine(bundled, name), Path.Combine(copy, name));
            GuestRuns();
            Assert.That(_host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);
            _host.State.Battle = true;
            _host.State.Battlers.Add(new ModBattler { Index = 20, Name = "Yu Yevon", Enemy = true, MonsterId = 0x1000 + 176, Hp = 1000, MaxHp = 1000 });
            _services.Toasts.Clear();
            void Updates(int n) { for (; n > 0; n--) { _host.State.Update++; Update(); } }
            Updates(5);
            Assert.That(_host.Find("no-auto-life").Running, Is.True, _host.Find("no-auto-life").Error);
            Assert.That(_services.Toasts, Is.EqualTo(new[] { "No eternal Auto-Life: battle is shared." }));
            Assert.That(_services.Clears, Is.Zero);
            Assert.That(_host.LeaveBattle(), Is.True);
            Updates(2);
            Assert.That(_services.Clears, Is.EqualTo(2), "alone again: the option applies");
        }

        // ---- the documentation --------------------------------------------------------------------------------------

        private static string Doc()
        {
            for (var dir = new DirectoryInfo(UnityEngine.Application.dataPath); dir != null; dir = dir.Parent)
            {
                string at = Path.Combine(dir.FullName, "docs", "modding.md");
                if (File.Exists(at)) return File.ReadAllText(at).Replace("\r\n", "\n");
            }
            throw new AssertionException("docs/modding.md not found above the project");
        }

        /// <summary>One player's game with the documentation's mod in it.</summary>
        private sealed class Side
        {
            public readonly ModBattleSyncServices Services = new ModBattleSyncServices();
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public ModHost Host;
            public NetLink Link;
            public int Carried;
            public BattleSyncFakeGame Game => Services.Game;
            public string[] Said => Services.Said.Where(l => !l.StartsWith("net: ", StringComparison.Ordinal)).ToArray();
        }

        private Side Player(string lua, bool host, Func<double> clock)
        {
            var side = new Side();
            string root = Path.Combine(_dir, host ? "host" : "guest"), folder = Path.Combine(root, "co-op");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), "id = \"co-op\"\nname = \"Co-op\"\nversion = \"1.0\"\napi = 61\nnet = true\nshared_battle = true\n"
                + "[settings]\nhost = " + (host ? "true" : "false") + "\n");
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
            side.Host = new ModHost(side.Services, new ModState { Map = 7, Update = 1 }, null, clock)
            {
                NetOpen = (address, hello) => side.Link = new NetLink(side.Dialer, hello, () => 1000, () => 0.5, false),
            };
            side.Host.LoadAll(root);
            Assert.That(side.Host.Find("co-op").Running, Is.True, side.Host.Find("co-op").Error);
            side.Dialer.Welcome(side.Link, host ? 1u : 2u);
            return side;
        }

        /// <summary>What the relay does: a Relay (0x06) of one is a Relayed (0x89) for the other.</summary>
        private static void Carry(Side from, Side to, uint id)
        {
            from.Link.Pump();
            var written = from.Dialer.Last.Written;
            for (; from.Carried < written.Count; from.Carried++)
            {
                byte[] b = written[from.Carried];
                if (b[0] != 0x06) continue;
                var relayed = new byte[23 + b.Length - 7];
                (relayed[0], relayed[1], relayed[5]) = (0x89, (byte)id, b[1]);
                Array.Copy(b, 7, relayed, 23, b.Length - 7);
                to.Dialer.Say(to.Link, relayed);
            }
        }

        /// <summary>The worked example of docs/modding.md, as it stands there, in two games with a relay between them.</summary>
        [Test]
        public void TheDocsExampleSharesABattle()
        {
            string doc = Doc();
            const string open = "<!-- ModBattleSyncApiTests runs this block with two games: keep it whole. -->\n```lua\n";
            int at = doc.IndexOf(open, StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThan(0), "the example's marker is gone");
            at += open.Length;
            string lua = doc.Substring(at, doc.IndexOf("```", at, StringComparison.Ordinal) - at);
            Side host = Player(lua, true, () => _clock), guest = Player(lua, false, () => _clock);
            var both = new[] { host, guest };
            try
            {
                void Frames(int n)
                {
                    for (; n > 0; n--)
                    {
                        _clock += 1 / 30d;
                        foreach (var p in both)
                        {
                            p.Game.Step();
                            p.Host.PollNet();
                            p.Host.PollBattle();
                            p.Host.Fire(ModEvent.Frame);
                            Assert.That(p.Host.Find("co-op").Running, Is.True, p.Host.Find("co-op").Error);
                        }
                        Carry(host, guest, 1);
                        Carry(guest, host, 2);
                    }
                }
                void Begin()
                {
                    host.Game.OwnBattle();
                    Frames(8);
                    Assert.That(both.Select(p => p.Host.Battle.Phase), Is.All.EqualTo(SharedBattle.Phases.Loading), string.Join("\n", guest.Said));
                    foreach (var p in both) p.Game.Loaded();
                    Frames(6);
                    Assert.That(both.Select(p => p.Host.Battle.Phase), Is.All.EqualTo(SharedBattle.Phases.Running));
                }
                Frames(2); // the links come up, and both arm
                Begin();
                Assert.That(guest.Game.Save, Is.EqualTo(host.Game.Save), "the guest plays on the host's save");
                Assert.That(both.Select(p => p.Game.Seats[1]), Is.EqualTo(new[] { Owner.Remote, Owner.Local }));

                byte[] attack = SharedBattleTests.Block(1, (0x3000, 0xFF, 1u << 0x14));
                foreach (var p in both) { p.Game.Turn(1, 0xAA); p.Game.Point(1); }
                Frames(2);
                guest.Game.Choose(1, attack, 25);
                Frames(3);
                Assert.That(host.Game.Submitted.Select(c => (c.Turn, c.Actor, c.Gil)), Is.EqualTo(new[] { (1u, 1u, 25) }));
                Assert.That(host.Game.Submitted[0].Block, Is.EqualTo(attack));
                Assert.That(guest.Game.Submitted, Is.Empty);

                foreach (var p in both) p.Game.Over();
                Frames(3);
                Assert.That(host.Said.Last(), Is.EqualTo("battle 1: victory"));
                Assert.That(guest.Said, Does.Contain("battle 1: victory").And.Contain("my own save is back, and 120 gil"));
                Assert.That(guest.Game.Save, Is.EqualTo(guest.Game.Own));

                Begin();
                host.Game.Turn(0, 1);
                guest.Game.Turn(0, 2);
                Frames(4);
                Assert.That(both.Select(p => p.Said.Last()), Is.All.EqualTo("shared no more: the games came apart in turn 1"));
                Assert.That(both.Select(p => p.Host.Battle.Shared), Is.All.False);
                foreach (var p in both) p.Game.Over();
                Frames(3);
                Assert.That(guest.Game.Save, Is.EqualTo(guest.Game.Own));
            }
            finally { foreach (var p in both) p.Host.UnloadAll(); }
        }

        /// <summary>Every call is in the documentation's section, and nothing it names is missing: at API 61 only the call that
        /// API 64 adds is.</summary>
        [Test]
        public void TheDocsNameEveryCall()
        {
            string doc = Doc();
            int from = doc.IndexOf("\n## API version 61\n", StringComparison.Ordinal), to = doc.IndexOf("\n## API version 62\n", StringComparison.Ordinal);
            Assert.That(from > doc.IndexOf("\n## API version 60\n", StringComparison.Ordinal) && to > from, Is.True, "between 60 and 62");
            var named = System.Text.RegularExpressions.Regex.Matches(doc.Substring(from, to - from), @"`bs\.(\w+)").Cast<System.Text.RegularExpressions.Match>()
                .Select(m => m.Groups[1].Value).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            string look = "local n = {} for _, k in ipairs{ '" + string.Join("', '", named) + "' } do if type(ffxu.battle_sync[k]) ~= 'function' then n[#n + 1] = k end end ffxu.log('missing ' .. table.concat(n, ' '))";
            Write("a", look);
            Write("b", look, api: 64);
            _host.LoadAll(_dir);
            Runs();
            Assert.That(Said("missing"), Is.EqualTo(new[] { "missing overdrive_result", "missing " }));
            Assert.That(named, Is.EqualTo(new[] { "abort", "acquire", "apply_start", "arm", "begin", "command", "fiend", "fiend_command", "go", "overdrive_result", "plain", "poll", "read_start",
                "release", "set_seats", "start_message", "status", "supported" }));
        }
    }
}
