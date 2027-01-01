// FFXU (lane mp-plugin-fiendmaster): Fiend Master battles of the multiplayer mod: some players command the party, others the
// fiends. The rules as plain Lua; and whole mods joined by a scripted relay, each over the made-up ffxu.battle_sync of
// MultiplayerCoopTests, whose fiends come to a menu point as API 61's do.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime.Field;
using MoonSharp.Interpreter;
using NUnit.Framework;
using static FFXU.Tests.MultiplayerCoopTests;

namespace FFXU.Tests
{
    using Game = MultiplayerCoopTests.Game; // (in here: outside, the namespace FFXU.Game comes first)

    public sealed class MultiplayerFiendMasterTests
    {
        private const string Id = "multiplayer";
        private const byte CoopMode = 1, FiendMode = 2;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-fiends-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            RemoteFigures.ResetForTest();
        }

        [TearDown]
        public void RemoveFolder()
        {
            try { MultiplayerModLoads.Unload(); }
            finally
            {
                RemoteFigures.ResetForTest();
                if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            }
        }

        /// <summary>The mod's libraries in a mod's sandbox, for a test to call into.</summary>
        private Script Libraries(string main)
        {
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            MultiplayerModLoads.Load(host, _dir, main);
            return host.Find(Id).Script;
        }

        private static string Lua(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;

        /// <summary>A Fiend Master room: Tidus (9) hosts; Yuna is 7, Wakka 12, Lulu 15. A master who is not idle bites the second target.</summary>
        private Table_ Room(int count, string settings = "{}", bool join = true, Action<Player> before = null, byte mode = FiendMode) =>
            new Table_(_dir, count, settings, join, mode: mode, before: p =>
            {
                Fiends(p);
                before?.Invoke(p);
            });

        /// <summary>Who fights is known by name, and the player, when they command a fiend, has it bite, besides what they do already.</summary>
        internal static void Fiends(Player p)
        {
            foreach (var (slot, name) in new[] { (0, "Tidus"), (1, "Yuna"), (2, "Auron"), (0x14, "Sahagin A"), (0x15, "Sahagin B") })
                p.State.Battlers.Add(new ModBattler { Index = slot, Name = name, Letter = "", Enemy = slot >= 0x14 });
            p.Acts += Bite;
        }

        private static void Bite(Player p) { if (Picker(p) != null) { Move(p, "Bite"); p.Click("2. Yuna", Picker(p)); } }

        /// <summary>The window a master chooses in, or null.</summary>
        private static ModWindow Picker(Player p) => p.Mod.OpenWindows.FirstOrDefault(w => w.Id == "fiend");

        private static ModItem Item(ModWindow w, string id) => w.Items.Take(w.Count).First(x => x.Id == id);

        /// <summary>The player clicks a move in the picker.</summary>
        private static void Move(Player p, string name)
        {
            var w = Picker(p);
            int at = w.Items.FindIndex(x => x.Id == "moves");
            p.Host.ClickCard(w, at, w.Items[at].Cards.FindIndex(c => c.Title == name) + 1);
            Assert.That(p.Mod.Running, Is.True, p.Mod.Error);
        }

        private static string[] Buttons(ModWindow w) => w.Items.Take(w.Count).Where(x => x.Kind == ModItemKind.Button).Select(x => x.Text).ToArray();

        /// <summary>These players press the button that gives them the fiends.</summary>
        private static void Want(Table_ t, params string[] names)
        {
            foreach (string name in names) t[name].Click("Play the fiends");
            t.Until(() => names.All(name => t[name].Text.Contains("Play the party instead")), "the relay has told everybody", 200);
        }

        // ---- who may play a Fiend Master battle ----------------------------------------------------------------------

        private const string Able = "{ parity1 = true, parity2 = true, hash_no_cues = true, fiend_seats = true, data_hash = 0xFF0201 }";

        [Test]
        public void AGameWithFiendSeatsSaysSoAndPlaysThatModeToo()
        {
            var lua = Libraries("Proto = require('lib.battle_proto') Announce = require('lib.ffxu_announce')");
            string Plays() => Lua(lua, "table.concat({ tostring(Announce.plays(1, 4)), tostring(Announce.plays(2, 4)), tostring(Announce.plays(3, 4)), tostring(Announce.plays(4, 4)) }, ' ')");
            Assert.That(Plays(), Is.EqualTo("false false false true"));
            lua.DoString("Proto.advertise(Announce, " + Able + ")");
            Assert.That(Lua(lua, "table.concat(Announce.FEATURES, ' ')"), Is.EqualTo("coop2 parity1 parity2 hash_no_cues fiend_seats"));
            Assert.That(Plays(), Is.EqualTo("true true false true"), "Hunt needs visible fiends, which nobody has yet");
            lua.DoString("Proto.advertise(Announce, { parity1 = true, parity2 = true, fiend_seats = false })");
            Assert.That((Lua(lua, "table.concat(Announce.FEATURES, ' ')"), Plays()), Is.EqualTo(("coop2 parity1 parity2", "true false false true")));
            // what FFXU has today: fiend seats, and no second parity rule
            lua.DoString("can = Proto.able{ supported = function() return { parity1 = true, parity2 = false, fiend_seats = true } end } Proto.advertise(Announce, can)");
            Assert.That((Lua(lua, "#Announce.FEATURES"), Plays()), Is.EqualTo(("0", "false false false true")));
        }

        [TestCase("{ features = { coop2 = true, parity1 = true, parity2 = true }, data_hash = '\\1\\2\\255\\0' }", "Yuna's FFXU has no fiend seats")]
        [TestCase("{ features = { coop2 = true, parity1 = true, parity2 = true, fiend_seats = true }, data_hash = '\\9' }", "Yuna's game data is not the same as yours")]
        [TestCase("{ features = { coop2 = true, parity1 = true, parity2 = true, fiend_seats = true }, data_hash = '\\1\\2\\255\\0' }", "")]
        public void AMemberWithFfxuPlaysFiendMasterOnlyWithFiendSeatsAndTheSameData(string said, string why)
        {
            var lua = Libraries("Proto = require('lib.battle_proto')");
            Assert.That(lua.DoString("return Proto.bars(" + Able + ", { name = 'Yuna', ffxu = " + said + " }, true) or ''").String, Is.EqualTo(why));
        }

        // ---- the lobby ----------------------------------------------------------------------------------------------

        [Test]
        public void AFiendMasterRoomIsMadeWithItsTagAndSettings()
        {
            using var t = Room(1, join: false);
            var p = t["Tidus"];
            t.Frames(20);
            p.Tab("mode", "fiends");
            t.Frames(20);
            Assert.That(p.Text, Does.Contain("Some of you play the party, the others the fiends."));
            Assert.That(p.Text, Does.Not.Contain("only"));
            p.Click("Create");
            t.Frames(2);
            Assert.That(p.Sent(0x03).Single(), Is.EqualTo(FakeRelay.Hex(FakeRelay.CreateRoom("Player's room [FFXU]", "", FiendMode, 8, "{\"take_turns\":false}"))));
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void WithoutFiendSeatsOrParityTheModeIsNotOfferedAndItsRoomsAreLeft(bool seats, bool parity)
        {
            using var t = Room(2, join: false, before: p => (p.Game.FiendSeats, p.Game.Parity2) = (seats, parity));
            var p = t["Tidus"];
            t.Frames(20);
            Assert.That(p.Window.Items.Take(p.Window.Count).Where(x => x.Id == "mode").SelectMany(x => x.Tabs).Select(x => x.Id), Has.No.Member("fiends"));
            t.Join();
            t.Until(() => t.Players.All(x => x.Sent(0x05).Count == 1), "both leave", 60);
            t.Frames(20);
            Assert.That(p.Text, Does.Contain("Fiend Master needs a later version: only " + (parity ? "Wander and Co-op" : "Wander") + " rooms for now."));
        }

        [Test]
        public void FiendMasterRoomsOfEveryGameCanBeJoinedFromTheListAndHuntsCannot()
        {
            using var t = Room(1, join: false);
            var p = t["Tidus"];
            p.Coming.Enqueue(FakeRelay.RoomList(("BCDF", "Besaid", 4, 2, 8, false), ("GHJK", "Kilika", 2, 1, 4, false), ("LMNP", "Luca [FFXU]", 2, 1, 4, false),
                ("QRST", "Zanarkand [FFXU]", 3, 1, 4, false)));
            t.Frames(30);
            var cards = p.Window.Items.First(x => x.Id == "rooms").Cards;
            Assert.That(cards.Select(c => c.Badge + (c.Muted ? " grey" : "")), Is.EqualTo(new[] { "BCDF", "GHJK", "LMNP", "QRST grey" }));
        }

        private static string Row(Player p, string label) => p.Window.Items.Take(p.Window.Count).First(x => x.Kind == ModItemKind.Row && x.Text == label).Value;

        private static string[] Chips(Player p, string member) =>
            p.Window.Items.First(x => x.Id == "members").Cards.First(c => c.Title == member).Chips.Select(c => c.Text).ToArray();

        [Test]
        public void WhoWantsTheFiendsSaysSoAndEverybodySeesIt()
        {
            using var t = Room(3);
            var yuna = t["Yuna"];
            Assert.That((Row(yuna, "Mode"), Row(yuna, "Fiends")), Is.EqualTo(("Fiend Master", "nobody: they act on their own")));
            Assert.That(yuna.Sent(0x08), Is.Empty, "nobody is asked to say anything");
            Want(t, "Yuna");
            Assert.That(yuna.Sent(0x08), Is.EqualTo(new[] { "080001" }), "SetState: not ready, role 1");
            t.Frames(20);
            foreach (var p in t.Players)
            {
                Assert.That(Row(p, "Fiends"), Is.EqualTo("Yuna"), p.Name);
                Assert.That((Chips(p, "Yuna").Contains("fiends"), Chips(p, "Tidus").Contains("fiends")), Is.EqualTo((true, false)), p.Name);
            }
            Want(t, "Wakka");
            t.Frames(20);
            Assert.That(Row(t["Tidus"], "Fiends"), Is.EqualTo("Yuna, Wakka"));
            // somebody has to play the party: when all want the fiends, that is the host
            Want(t, "Tidus");
            t.Frames(20);
            Assert.That(Row(yuna, "Fiends"), Is.EqualTo("Yuna, Wakka"));
            yuna.Click("Play the party instead");
            t.Frames(20);
            Assert.That(yuna.Sent(0x08).Last(), Is.EqualTo("080000"));
            Assert.That(Row(yuna, "Fiends"), Is.EqualTo("Tidus, Wakka"), "with a party player, the host's wish counts too");
            Assert.That(Chips(t["Tidus"], "Yuna"), Has.No.Member("fiends"));
        }

        [Test]
        public void ACoopRoomAsksNobodyAboutFiends()
        {
            using var t = new Table_(_dir, 2);
            foreach (var p in t.Players) Assert.That(p.Text, Does.Not.Contain("iends"), p.Name);
        }

        /// <summary>caps and caps2 (above it: 0x100 is caps2's first bit) of each Pose this player has sent. Each is whole.</summary>
        internal static List<int> Claims(Player p)
        {
            // Relay: type, channel, target, flags, length, then the 40 bytes: caps at 35, caps2 at 39
            var poses = p.Sent(0x06).Where(x => x.Substring(2, 2) == "01").Select(FakeRelay.FromHex).ToList();
            foreach (byte[] b in poses) Assert.That(b.Length, Is.EqualTo(51));
            return poses.Select(b => b[11 + 35] | b[11 + 39] << 8).ToList();
        }

        /// <summary>
        /// caps 0x02 and 0x04: both parity rules; caps2 0x40: the hash without the cues. They are said wherever this game can share
        /// battles, as the desktop mod does: a host there chooses its battles' rules by them. caps2's 0x10 says that this game can seat
        /// players on fiends. A desktop host may turn a room into a Fiend Master one when everybody in it says so: no Wander
        /// room hears it from us. caps 0x40: this game can fight duels, in every room. Of blitzball duels (caps2 0x01 and 0x02) nothing is said.
        /// </summary>
        [TestCase(2, true, true, true, 0x5046)]
        [TestCase(1, true, true, true, 0x5046)]
        [TestCase(1, false, true, true, 0x4046)]
        [TestCase(1, true, true, false, 0x1046)]
        [TestCase(4, true, true, true, 0x4046)]
        [TestCase(4, false, true, true, 0x4046)]
        [TestCase(4, true, true, false, 0x0046)]
        [TestCase(4, true, false, true, 0)]
        public void ThePoseClaimsTheRulesOfSharedBattlesAndFiendMasterOnlyInTheirRooms(int mode, bool seats, bool parity, bool cues, int claim)
        {
            using var t = new Table_(_dir, 1, join: false, mode: (byte)mode, before: p =>
            {
                (p.Game.FiendSeats, p.Game.Parity2, p.Game.NoCues) = (seats, parity, cues);
                p.State.HasLeader = true;
            });
            t.Join();
            t.Frames(100);
            var claims = Claims(t["Tidus"]);
            Assert.That(claims, Is.Not.Empty.And.All.EqualTo(claim));
        }

        /// <summary>A desktop host hears the same claim as everybody, and we stay in its room; when it turns it into a Hunt, which nobody
        /// can play here yet, we go.</summary>
        [Test]
        public void ADesktopHostHearsTheClaimAndAHuntIsLeft([Values(1, 2, 4)] int mode)
        {
            using var t = new Table_(_dir, 1, join: false, before: p => p.State.HasLeader = true);
            var p = t["Tidus"];
            p.Coming.Enqueue(FakeRelay.RoomJoined("BCDF", "Desktop", (byte)mode, 8, 50, p.Id, "{}", new FakeRelay.Member(50, "Cid"), new FakeRelay.Member(p.Id, p.Name)));
            p.Coming.Enqueue(FakeRelay.ReplayDone(0));
            t.Frames(800);
            Assert.That(p.Sent(0x05), Is.Empty);
            Assert.That(Claims(p), Is.Not.Empty.And.All.EqualTo(mode == 4 ? 0x4046 : 0x5046));
            t.ToAll(FakeRelay.RoomUpdated(3, "{}"));
            t.Until(() => p.Sent(0x05).Count > 0, "we leave", 60);
        }

        /// <summary>The claim of fiend seats goes at once, standing still too, when our room turns into a Wander one, also in the middle
        /// of a battle, and it is back when that is over. It stays when somebody comes who does not play FFXU.</summary>
        [Test]
        public void TheClaimGoesWithWhatItHangsOn([Values("the mode", "the mode in a battle", "a desktop player")] string what)
        {
            int then = what == "a desktop player" ? 0x5046 : 0x4046;
            using var t = Room(2, before: p => p.Idle = true);
            RemoteFigures.ClockForTest = () => t.Now;
            foreach (var x in t.Players) x.State.HasLeader = true;
            var p = t["Yuna"];
            int Now(int frames) { int sent = Claims(p).Count; t.Frames(frames); return Claims(p).Skip(sent).DefaultIfEmpty(-1).Last(); }
            if (what == "the mode in a battle") t.Fight();
            Assert.That(Now(100), Is.EqualTo(0x5046));
            t.ToAll(what == "a desktop player" ? FakeRelay.MemberJoined(new FakeRelay.Member(20, "Cid")) : FakeRelay.RoomUpdated(4, "{}"));
            Assert.That(Now(what == "a desktop player" ? 100 : 25), Is.EqualTo(then), "within 0.4 s");
            int gone = Claims(p).Count;
            t.Frames(200);
            Assert.That(Claims(p).Skip(gone), Is.Not.Empty.And.All.EqualTo(then));
            t.ToAll(what == "a desktop player" ? FakeRelay.MemberLeft(20, 0) : FakeRelay.RoomUpdated(FiendMode, "{}"));
            Assert.That(Now(what == "a desktop player" ? 100 : 25), Is.EqualTo(0x5046));
        }

        [TestCase("other data", "Battles are not shared: Yuna's game data is not the same as yours.")]
        [TestCase("no data yet", "Battles are not shared: Yuna's game has not read its battle data yet.")]
        [TestCase("no fiend seats", "Battles are not shared: Cid's FFXU has no fiend seats.")]
        public void AMemberWhoCannotPlayItIsNamedAndNothingIsShared(string what, string why)
        {
            using var t = Room(2, before: p => { if (p.Name == "Yuna" && what.Contains("data")) p.Game.DataHash = what == "other data" ? 9u : 0; });
            if (!what.Contains("data"))
            {
                t.ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(20, "Cid")));
                t.Relay(20, 0, 0xF0, Bytes(w =>
                {
                    w.Write(new byte[] { 0x46, 0x46, 0x58, 0x55, 1, 3 });
                    foreach (string name in new[] { "coop2", "parity1", "parity2" }) FakeRelay.Str(w, name);
                    w.Write(new byte[] { 4, 1, 2, 255, 0 });
                }));
            }
            t.Frames(400);
            Assert.That(t["Tidus"].Text, Does.Contain(why));
            Assert.That(t["Tidus"].Services.Toasts.Count(x => why.Contains(x.TrimEnd('…'))), Is.EqualTo(1), "said once: " + t["Tidus"].Said);
            Assert.That(t.Players.Select(p => p.Game.Role), Is.All.Null);
            t["Tidus"].Game.Encounter();
            t.Frames(60);
            Assert.That(t.Battle, Is.Empty, "the host's battle is its own");
        }

        [Test]
        public void ARoomThatTurnsFromCoopToFiendMasterAndBackGoesOnSharing()
        {
            using var t = new Table_(_dir, 2);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            foreach (byte mode in new[] { FiendMode, (byte)1 })
            {
                t.ToAll(FakeRelay.RoomUpdated(mode, "{}"));
                t.Frames(40);
                foreach (var p in t.Players)
                    Assert.That((p.Game.Role != null, p.Text.Contains("Battles are shared."), p.Text.Contains("Play the fiends")), Is.EqualTo((true, true, mode == FiendMode)), p.Name);
            }
        }

        // ---- lib/seats.lua: who commands whom ------------------------------------------------------------------------

        private const string WithSeats = @"
Seats = require('lib.seats')
function text(owners) local t = {} for slot = 0, 30 do t[slot + 1] = tostring(owners[slot]) end return table.concat(t, ' ') end
function plan(players, host, masters) local p, why = Seats.plan(players, host, masters) return p and text(p) or 'none: ' .. why end
function game(players, host, masters, take_turns) return assert(Seats.new(Seats.plan(players, host, masters), take_turns, true)) end
";

        /// <summary>The 31 seats as text: characters, Seymour, ten aeons, two empty, the eight monsters, three empty.</summary>
        private static string Seated(string characters, int seymour, int yunas, string monsters) =>
            characters + " " + seymour + " " + string.Join(" ", Enumerable.Repeat(yunas, 10)) + " 0 0 " + monsters + " 0 0 0";

        private static string All(int id) => string.Join(" ", Enumerable.Repeat(id, 8));

        [Test]
        public void TheFiendsGoToWhoWantsThemAndThePartyToTheOthers()
        {
            var lua = Libraries(WithSeats);
            Assert.That(Lua(lua, "plan({ 9, 7 }, 9, { 7 })"), Is.EqualTo(Seated("9 9 9 9 9 9 9", 9, 9, All(7))));
            Assert.That(Lua(lua, "plan({ 9, 7, 12 }, 9, { 7 })"), Is.EqualTo(Seated("9 12 9 12 9 12 9", 9, 12, All(7))));
            Assert.That(Lua(lua, "plan({ 9, 7, 12 }, 9, { 7, 12 })"), Is.EqualTo(Seated("9 9 9 9 9 9 9", 9, 9, "7 12 7 12 7 12 7 12")), "two share them, slot by slot");
            Assert.That(Lua(lua, "plan({ 9, 7, 12, 4 }, 9, { 9 })"), Is.EqualTo(Seated("7 12 4 7 12 4 7", 7, 12, All(9))), "a host with the fiends has no character");
            Assert.That(Lua(lua, "plan({ 9, 7 }, 9, {})"), Is.EqualTo(Seated("9 7 9 7 9 7 9", 9, 7, All(0))), "nobody wants them: as in Co-op");
            Assert.That(Lua(lua, "plan({ 9, 7 }, 9, { 9, 7 })"), Does.StartWith("none: "), "somebody has to play the party");
            Assert.That(Lua(lua, "plan({ 7, 12 }, 9, { 7 })"), Does.StartWith("none: "), "a host who only watches has no battle to share");
        }

        [TestCase("{ 9, 7, 12 }", "9:0, 7:0, 12:0", "")]
        [TestCase("{ 9, 7, 12 }", "9:0, 7:1, 12:0", "7")]
        [TestCase("{ 9, 7, 12 }", "9:0, 7:1, 12:1", "7 12")]
        [TestCase("{ 12, 9, 7 }", "9:1, 7:0, 12:1", "12 9")]
        [TestCase("{ 9, 7, 12 }", "9:1, 7:1, 12:1", "7 12")]
        [TestCase("{ 9, 7 }", "9:0, 7:0, 12:1", "")]
        [TestCase("{ 9, 7, 12 }", "9:0, 7:2, 12:0", "")]
        public void WhoGetsTheFiendsIsTheSameInEveryClient(string players, string roles, string masters)
        {
            var lua = Libraries("Fiends = require('lib.fiend_master')");
            string members = string.Join(", ", roles.Split(new[] { ", " }, StringSplitOptions.None).Select(x => "[" + x.Split(':')[0] + "] = { role = " + x.Split(':')[1] + " }"));
            Assert.That(Lua(lua, "table.concat(Fiends.masters({ host = 9, members = { " + members.Replace("{ role", "{ ffxu = {}, role") + " }, known = function() end }, " + players + "), ' ')"), Is.EqualTo(masters));
        }

        [Test]
        public void AStartMayGivePlayersMonstersAndNoOtherEmptySeat()
        {
            var lua = Libraries(WithSeats + "function try(slot, fiends) local p = Seats.plan({ 9, 7 }, 9) p[slot] = 7 return (Seats.new(p, false, fiends)) ~= nil end");
            foreach (int slot in Enumerable.Range(0x12, 13))
                Assert.That((Lua(lua, $"try({slot}, true)"), Lua(lua, $"try({slot})")), Is.EqualTo((slot >= 0x14 && slot <= 0x1B ? "true" : "false", "false")), "slot " + slot);
        }

        [Test]
        public void AFiendsTurnIsItsMastersAndOnlyTheHostMayStandIn([Values(false, true)] bool takeTurns)
        {
            var lua = Libraries(WithSeats + $"s = game({{ 9, 7, 12 }}, 9, {{ 7 }}, {(takeTurns ? "true" : "false")}) function may(who, actor) return s:may(who, actor, 9) and 1 or 0 end");
            Assert.That(Lua(lua, "table.concat({ s:point(1, 0), s:point(2, 0x14), s:whose(0x14), s:point(3, 1), s:point(4, 0x1B), s:whose(0x1B) }, ' ')"), Is.EqualTo("9 7 7 12 7 7"));
            Assert.That(Lua(lua, "may(9, 0x14) .. may(7, 0x14) .. may(12, 0x14) .. may(44, 0x14)"), Is.EqualTo("1100"), "the host only for a master who does not answer: nobody else ever");
            Assert.That(Lua(lua, "may(9, 0) .. may(7, 0) .. may(7, 1) .. may(7, 8)"), Is.EqualTo("1000"), "and the master no character");
            Assert.That((Lua(lua, "s:holds(7)"), Lua(lua, "s:holds(44)")), Is.EqualTo(("true", "false")));
            string Told(int me, string up = "false") => Lua(lua, $"text(s:here({me}, {up}))").Replace("local", "L").Replace("remote", "r").Replace("ai", ".").Substring(36);
            Assert.That((Told(7), Told(9), Told(12), Told(44)), Is.EqualTo((". . L L L L L L L L . . .", ". . r r r r r r r r . . .", ". . r r r r r r r r . . .", ". . r r r r r r r r . . .")));
            Assert.That(Told(9, "true"), Is.EqualTo(". . r r r r r r r r . . ."), "a round's turn is about the party");
        }

        /// <summary>As the desktop mod has it: never to another master, and not to a host who is one.</summary>
        [Test]
        public void TheFiendsOfWhoIsGoneAreNobodysWhoeverElsePlaysSome()
        {
            var lua = Libraries(WithSeats + "s = game({ 9, 7, 12, 15 }, 9, { 7, 12, 15 }, true)");
            Assert.That(Lua(lua, "table.concat({ s:move(7, 12) }, ' ') .. ' | ' .. text(s.owners)"), Is.EqualTo("3 3 | " + Seated("9 9 9 9 9 9 9", 9, 9, "0 12 15 0 12 15 0 12")));
            Assert.That(Lua(lua, "table.concat({ s:move(7, 12) }, ' ')"), Is.EqualTo("0 0"), "said twice it moves nothing");
            Assert.That(Lua(lua, "table.concat({ s:move(12, 9) }, ' ') .. ' | ' .. text(s.owners)"), Is.EqualTo("3 3 | " + Seated("9 9 9 9 9 9 9", 9, 9, "0 0 15 0 0 15 0 0")));
            Assert.That(Lua(lua, "table.concat({ s:point(5, 0x14), s:whose(0x14) }, ' ')"), Is.EqualTo("0 0"));
            // a host who is a master gets none, and who commands the party still gets the party's
            lua.DoString("h = game({ 9, 7, 12, 15 }, 9, { 9, 7 }, false) h:move(7, 9) h:move(12, 9)");
            Assert.That(Lua(lua, "text(h.owners)"), Is.EqualTo(Seated("9 15 9 15 9 15 9", 9, 15, "9 0 9 0 9 0 9 0")));
        }

        /// <summary>A fiend somebody ever played goes on coming to its menu point in every game, or one that hears of the leave later
        /// than the others would let it act by itself while they wait for the host's word. One nobody ever played never does.</summary>
        [Test]
        public void AFiendWhosePlayerIsGoneWaitsForTheHostToTheEnd()
        {
            var lua = Libraries(WithSeats + "s = game({ 9, 7 }, 9, { 7 }, false) wild = game({ 9, 7 }, 9, {}, false) s:move(7, 9)");
            string Seat(string of, int me) => Lua(lua, $"(function() local t = {{}} for slot = 0x14, 0x1B do t[slot - 0x13] = {of}:here({me}, false)[slot] end return table.concat(t, ' ') end)()");
            string all = string.Join(" ", Enumerable.Repeat("host", 8));
            Assert.That((Seat("s", 9), Seat("s", 7)), Is.EqualTo((all, all)), "in every game alike");
            Assert.That(Seat("wild", 9), Is.EqualTo(all.Replace("host", "ai")));
            Assert.That((Lua(lua, "s:wild(0x14)"), Lua(lua, "wild:wild(0x14)"), Lua(lua, "wild:wild(3)")), Is.EqualTo(("false", "true", "false")));
            Assert.That((Lua(lua, "s:may(9, 0x14, 9)"), Lua(lua, "s:may(7, 0x14, 9)")), Is.EqualTo(("true", "false")), "the host's word, and nobody else's");
        }

        // ---- battles: the seats in every game, and what becomes of a master who goes -----------------------------------

        private const uint First = (9u << 16) + 1;
        private static readonly int[] Monsters = Enumerable.Range(0x14, 8).ToArray();

        private static string FiendSeats(Player p) => string.Join(" ", Monsters.Select(slot => p.Game.Seats[slot]).Distinct());

        /// <summary>The player of each monster's seat, as the made-up Start has them.</summary>
        private static uint[] StartSeats(Table_ t) => Monsters.Select(slot => U32(t.Of(1).Single().Payload, 11 + 4 * slot)).ToArray();

        [Test]
        public void EveryGameSeatsTheFiendsAndThePartyAsTheStartSays([Values(false, true)] bool takeTurns)
        {
            using var t = Room(3, takeTurns ? "{\"take_turns\":true}" : "{}");
            Want(t, "Yuna");
            t.Fight();
            Assert.That(StartSeats(t), Is.All.EqualTo(7u));
            Assert.That(t.Players.Select(FiendSeats), Is.EqualTo(new[] { "remote", "local", "remote" }));
            Assert.That(t["Yuna"].Game.Seats.Take(18), Is.All.EqualTo("remote"), "she has no character");
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
            // a fiend's turn is announced by its master and nobody else, and the party's by the other two
            Assert.That(t.Of(4).Where(m => m.Payload[9] >= 0x14).Select(m => m.From), Is.EqualTo(new[] { 7u, 7u, 7u }), "turns 3, 8 and 12");
            Assert.That(t.Of(4).Where(m => m.Payload[9] < 0x14).Select(m => m.From).Distinct(), Is.EquivalentTo(new[] { 9u, 12u }));
        }

        [Test]
        public void WhenNobodyWantsTheFiendsTheyActOnTheirOwn()
        {
            using var t = Room(2);
            t.Fight();
            Assert.That(StartSeats(t), Is.All.EqualTo(0u));
            Assert.That(t.Players.Select(FiendSeats), Is.All.EqualTo("ai"));
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
            Assert.That(t.Of(4).Any(m => m.Payload[9] >= 0x14), Is.False);
        }

        [TestCase("leaves", 1)]
        [TestCase("is kicked", 1)]
        [TestCase("loses the link for good", 1)]
        [TestCase("goes silent", 1)]
        [TestCase("leaves", 2)]
        [TestCase("goes silent", 2)]
        public void WhenAMasterIsGoneTheFiendsPlayOn(string how, int masters)
        {
            using var t = Room(4, "{\"turn_timeout_s\":10}");
            Want(t, masters == 1 ? new[] { "Yuna" } : new[] { "Yuna", "Wakka" });
            t.Fight();
            var yuna = t["Yuna"];
            yuna.Frozen = true;
            t.Until(() => t["Tidus"].Game.Waits == 0x14, "all wait for her fiend");
            if (how == "leaves") { yuna.Frozen = false; yuna.Click("Leave the room"); }
            else if (how != "goes silent") t.ToAll(FakeRelay.MemberLeft(7, (byte)(how == "is kicked" ? 2 : 5)), 7);
            string[] left = { "Tidus", "Wakka", "Lulu" };
            t.Until(() => left.All(name => t[name].Game.Over), "the others play on to the end", 2000, 48);
            t.Same(left);
            var seat = t.Of(10).Single();
            Assert.That((seat.From, seat.Target, U32(seat.Payload, 5), U32(seat.Payload, 9)), Is.EqualTo((9u, 0xFFFFFFFFu, 7u, 9u)));
            foreach (string name in left) Assert.That(t[name].Said, Does.Contain("Yuna's fiends act on their own now."), name);
            // turns 3 (0x14), 8 (0x15) and 12 (0x14): the host's word for each fiend that was hers, once, and Wakka's for his own
            Assert.That(t.Of(4).Where(m => m.Payload[9] >= 0x14).Select(m => (m.From, U32(m.Payload, 5))), Is.EqualTo(new[] { (9u, 3u), (masters == 1 ? 9u : 12u, 8u), (9u, 12u) }));
            foreach (var m in t.Of(4).Where(m => m.From == 9 && m.Payload[9] >= 0x14))
                Assert.That((m.Target, FakeRelay.Hex(m.Payload)), Is.EqualTo((0u, FakeRelay.Hex(Cmd(First, U32(m.Payload, 5), m.Payload[9])))), "the plain command, byte for byte");
        }

        [Test]
        public void WithoutAMasterTheFiendsWaitForTheHostInEveryGame()
        {
            using var t = Room(3, "{\"turn_timeout_s\":0}");
            Want(t, "Yuna");
            t["Tidus"].Idle = true;
            t.Fight();
            t["Yuna"].Click("Leave the room");
            t.Until(() => t.Of(10).Count == 1, "the host gives them away", 60);
            t.Frames(10);
            foreach (string name in new[] { "Tidus", "Wakka" }) Assert.That(FiendSeats(t[name]), Is.EqualTo("host"), name);
        }

        /// <summary>
        /// The master chose and went. One game has played the choice; the other is a turn behind and knows by then that the fiends
        /// are nobody's: it has to play the same choice, and only for what comes after it the host's word.
        /// </summary>
        [Test]
        public void WhatAMasterChoseBeforeGoingIsPlayedInTheGamesBehindToo([Values(false, true)] bool takeTurns, [Values(-1, 3)] int twiceAt, [Values(false, true)] bool refused)
        {
            using var t = Room(3, "{\"turn_timeout_s\":0,\"take_turns\":" + (takeTurns ? "true}" : "false}"), before: p => p.Game.TwiceAt = twiceAt);
            Want(t, "Yuna");
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Wakka"].Game.TurnFrames = 100;
            t["Yuna"].Game.LoadFrames = 1;
            t.Fight();
            t["Yuna"].Frozen = true;
            t.Until(() => t["Tidus"].Game.Waits == 0x14 && t["Wakka"].Game.Turn == 2, "Tidus's game is ahead");
            t.Relay(7, 0, 3, Cmd(First, 3, 0x14, FiendBlock(0x14, 0x4001, 2)));
            t.ToAll(FakeRelay.MemberLeft(7, 0), 7);
            t.Frames(20);
            Assert.That(t["Tidus"].Game.Played, Does.Contain("3:20:1"));
            Assert.That((t["Wakka"].Game.Turn, t["Wakka"].Game.Seats[0x14], t["Wakka"].Game.Seats[0x15]), Is.EqualTo((2, "host", "host")));
            t["Wakka"].Game.TurnFrames = 0;
            t["Tidus"].Game.NoPlain = refused ? 1 : 0; // (the host's own game does not take the plain command at once: it is asked again)
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the two play on to the end");
            t.Same("Tidus", "Wakka");
            Assert.That(t["Wakka"].Game.Played.Where(x => x.StartsWith("3:")), Is.EqualTo(twiceAt == 3 ? new[] { "3:20:1", "3:20:instinct" } : new[] { "3:20:1" }));
            Assert.That(FiendSeats(t["Wakka"]), Is.EqualTo("host"));
            Assert.That(t.Of(4).Count(m => m.From == 9 && U32(m.Payload, 5) == 3), Is.EqualTo(twiceAt == 3 ? 1 : 0), "the host speaks only where Yuna had not");
        }

        /// <summary>A master whose word for a fiend comes long before its turn does not close the menu that is open here.</summary>
        [Test]
        public void AFiendsCommandThatComesEarlyLeavesOurMenuOpen()
        {
            using var t = Room(3, "{\"turn_timeout_s\":0,\"take_turns\":true}");
            Want(t, "Yuna");
            t["Tidus"].Idle = true;
            t.Fight();
            t.Until(() => t["Tidus"].Game.Menu == 0, "his menu");
            t.Relay(7, 0, 3, Cmd(First, 3, 0x14, FiendBlock(0x14, 0x4001, 2)));
            t.Frames(20);
            Assert.That((t["Tidus"].Game.Menu, t["Tidus"].Game.Seats[0]), Is.EqualTo((0, "local")));
            t["Tidus"].Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "it goes on");
            Assert.That(t["Tidus"].Game.Played, Does.Contain("3:20:1"), "and the word counts when its turn comes");
            // (her own game never made it, so it is hers alone that differs)
            Assert.That(t["Wakka"].Game.Played, Is.EqualTo(t["Tidus"].Game.Played));
        }

        /// <summary>The host's battle begins with seats this game does not play: it is declined whole, and nothing of the player's is touched.</summary>
        [Test]
        public void OneWithoutFiendSeatsDeclinesAStartThatHasThem()
        {
            using var t = new Table_(_dir, 2, before: p => { if (p.Name == "Yuna") p.Game.FiendSeats = false; });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed, in a Co-op room");
            t.Relay(9, 0, 3, Bytes(w =>
            {
                w.Write((byte)1); w.Write(First); w.Write(50u); w.Write((byte)0); w.Write((byte)131);
                for (int i = 0; i < 31; i++) w.Write(i < 18 ? 9u : i == 0x14 ? 7u : 0u);
                w.Write(new byte[426 - 11 - 124]);
            }));
            t.Frames(30);
            Assert.That((t.Of(9).Single().From, U32(t.Of(9).Single().Payload, 5)), Is.EqualTo((7u, 9u)));
            Assert.That((t["Yuna"].Game.Borrowed, t["Yuna"].Game.InBattle), Is.EqualTo((false, false)));
            Assert.That(t["Yuna"].Log, Does.Contain("No shared battle: a player commands monsters."));
        }

        // ---- the picker: what a fiend does ------------------------------------------------------------------------------

        /// <summary>A battle that stands at Yuna's fiend, in turn 3, with her window open.</summary>
        private Table_ AtTheFiend(int count = 2, string settings = "{\"turn_timeout_s\":45}", Action<Player> before = null)
        {
            var t = Room(count, settings, before: before);
            Want(t, "Yuna");
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => Picker(t["Yuna"]) != null && t.Players.All(p => p.Game.Waits == 0x14), "her window opens", 200);
            return t;
        }

        [Test]
        public void ThePickerShowsTheFiendItsTimeAndItsMoves()
        {
            using var t = AtTheFiend();
            t.Frames(20);
            var w = Picker(t["Yuna"]);
            Assert.That((Item(w, "fiend").Text, Item(w, "time").Value), Is.EqualTo(("Sahagin A", "45 s")));
            Assert.That(Item(w, "moves").Cards.Select(c => c.Badge + " " + c.Title + (c.Muted ? " grey" : "") + ": " + string.Join(", ", c.Chips.Select(x => x.Text))), Is.EqualTo(new[]
            {
                "1 Bite: one target", "2 Fira: 8 MP, a whole side", "3 Guard: itself", "4 Roar: no target", "5 Drain grey: 99 MP, one target", "6 Breath: 4 MP, a group",
            }));
            Assert.That(Buttons(w), Is.EqualTo(new[] { "Act on instinct" }), "no target before there is a move");
            Assert.That(Picker(t["Tidus"]), Is.Null, "nobody else has it");
            Assert.That(Shown(t["Yuna"].Hud), Does.StartWith("Your turn: Sahagin A\n"));
            Assert.That(Shown(t["Tidus"].Hud), Does.StartWith("Yuna's turn: Sahagin A\n").And.Contain("Yuna | the fiends\n"));
            Assert.That((t["Yuna"].Hud.Title, t["Tidus"].Hud.Title), Is.EqualTo(("Fiend Master battle", "Fiend Master battle")));
            t.Frames(37 * 1000 / 48, 48);
            Assert.That(int.Parse(Item(Picker(t["Yuna"]), "time").Value.Split(' ')[0]), Is.InRange(7, 8), "it counts down");
            Assert.That(Item(Picker(t["Yuna"]), "time").Color, Is.Not.EqualTo(Item(Picker(t["Yuna"]), "fiend").Color));
        }

        [TestCase("Bite", "1. Tidus|2. Yuna|3. Auron")]
        [TestCase("Fira", "1. The whole party")]
        [TestCase("Guard", "1. Itself")]
        [TestCase("Roar", "1. Use it")]
        [TestCase("Drain", "")]
        [TestCase("Breath", "1. Tidus, Yuna|2. Auron")]
        public void AMoveShowsItsTargetsAtOnce(string move, string targets)
        {
            using var t = AtTheFiend();
            Move(t["Yuna"], move); // no frame goes by
            var w = Picker(t["Yuna"]);
            Assert.That(string.Join("|", Buttons(w).Skip(1)), Is.EqualTo(targets));
            Assert.That(Item(w, "prompt").Text, Is.EqualTo(move == "Drain" ? "Drain cannot be used now." : move == "Bite" || move == "Breath" ? move + ": on whom?" : move + ":"));
            Assert.That(Item(w, "moves").Selected, Is.EqualTo(move == "Drain" ? 0 : Item(w, "moves").Cards.FindIndex(c => c.Title == move) + 1));
            Assert.That(t.Of(4).Count(m => m.From == 7), Is.EqualTo(0), "nothing is chosen yet");
        }

        [TestCase("Bite", "3. Auron", 0x4001, 4u)]
        [TestCase("Fira", "1. The whole party", 0x4002, 7u)]
        [TestCase("Guard", "1. Itself", 0x6003, 1u << 0x14)]
        [TestCase("Roar", "1. Use it", 0x4004, 0u)]
        [TestCase("Breath", "1. Tidus, Yuna", 0x4006, 3u)]
        public void AMoveAndItsTargetAreTheSameCommandInEveryGame(string move, string target, int id, uint hits)
        {
            using var t = AtTheFiend(3);
            var yuna = t["Yuna"];
            Move(yuna, move);
            yuna.Click(target, Picker(yuna));
            Assert.That(Picker(yuna), Is.Null, "the window goes with the click");
            t.Frames(5);
            byte[] block = FiendBlock(0x14, id, hits);
            Assert.That(FakeRelay.Hex(t.Of(4).Single(m => m.From == 7).Payload), Is.EqualTo(FakeRelay.Hex(Cmd(First, 3, 0x14, block))), "86 bytes: turn 3, the fiend, its block, no gil");
            foreach (var p in t.Players) Assert.That(p.Game.Played, Does.Contain("3:20:" + (id & 0xFF).ToString("x")), p.Name);
            Assert.That(t.Players.Select(p => p.Game.Hashes[3]).Distinct().Count(), Is.EqualTo(1), "the hash of turn 4, with the fiend's move in it");
            yuna.Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
        }

        [Test]
        public void KeysChooseTooWhileThePointerIsOverTheWindow()
        {
            using var t = AtTheFiend();
            var yuna = t["Yuna"];
            void Key(string key) { yuna.Host.WindowKey(Picker(yuna), key); Assert.That(yuna.Mod.Running, Is.True, yuna.Mod.Error); }
            Key("Digit9");
            Key("F3");
            Assert.That(Item(Picker(yuna), "prompt").Text, Is.EqualTo("Pick a move."));
            Key("Digit6");
            Assert.That(Item(Picker(yuna), "prompt").Text, Is.EqualTo("Breath: on whom?"));
            Key("Backspace");
            Assert.That(Item(Picker(yuna), "prompt").Text, Is.EqualTo("Pick a move."));
            Key("Numpad1");
            Key("Digit4");
            Assert.That(Picker(yuna), Is.Not.Null, "there is no fourth target");
            Key("Digit3");
            Assert.That(Picker(yuna), Is.Null);
            t.Frames(5);
            Assert.That(t["Tidus"].Game.Played, Does.Contain("3:20:1"));
            Assert.That(U32(t.Of(4).Single(m => m.From == 7).Payload, 10 + 16), Is.EqualTo(4u), "Auron");
        }

        [Test]
        public void TheMasterMayLeaveItToTheFiend()
        {
            using var t = AtTheFiend();
            t["Yuna"].Click("Act on instinct", Picker(t["Yuna"]));
            Assert.That(Picker(t["Yuna"]), Is.Null);
            t.Frames(5);
            Assert.That(FakeRelay.Hex(t.Of(4).Single(m => m.From == 7).Payload), Is.EqualTo(FakeRelay.Hex(Cmd(First, 3, 0x14))));
            Assert.That(t.Players.All(p => p.Game.Played.Contains("3:20:instinct")), Is.True);
            Assert.That(t["Yuna"].Said, Does.Not.Contain("time is up"));
        }

        /// <summary>The turn's five rules hold for a fiend: its time runs from the menu point, once, to one instinct that everybody hears.</summary>
        [TestCase(false, true)]
        [TestCase(true, false)]
        public void WhenTheTimeIsUpTheFiendActsOnInstinctOnce(bool takeTurns, bool aMoveIsPicked)
        {
            using var t = AtTheFiend(3, "{\"turn_timeout_s\":10" + (takeTurns ? ",\"take_turns\":true}" : "}"));
            var yuna = t["Yuna"];
            if (aMoveIsPicked) Move(yuna, "Bite");
            double opened = t.Now;
            t.Until(() => t.Of(4).Any(m => m.From == 7), "her time runs out", 230, 48);
            Assert.That(t.Now - opened, Is.InRange(9500, 10200));
            t.Frame();
            Assert.That(Picker(yuna), Is.Null, "and her window goes");
            Assert.That(yuna.Said, Does.Contain("Your time is up"));
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends", 1000, 48);
            t.Same();
            Assert.That(t.Of(4).Where(m => m.From == 7).Select(m => U32(m.Payload, 5)), Is.EqualTo(new[] { 3u, 8u, 12u }), "one word for each of her turns");
            Assert.That((t.Of(9).Count, t.Of(10).Count), Is.EqualTo((0, 0)), "she keeps the fiends");
        }

        [Test]
        public void EachMenuPointOfATurnHasATimeOfItsOwn()
        {
            var lua = Libraries("Turns = require('lib.turns') t = Turns.timer(10000) function due(ms) local turn, actor = t:due(ms) return turn and turn .. ' ' .. actor or 'no' end");
            lua.DoString("t:open(3, 20, 0, 1)");
            Assert.That(Lua(lua, "due(10000)"), Is.EqualTo("3 20"));
            lua.DoString("t:open(3, 20, 10000, 1)");
            Assert.That((Lua(lua, "t:left(10000)"), Lua(lua, "due(90000)")), Is.EqualTo(("nil", "no")), "never twice for one of them");
            lua.DoString("t:open(3, 20, 11000, 2)");
            Assert.That((Lua(lua, "t:left(11000)"), Lua(lua, "due(20999)")), Is.EqualTo(("10000", "no")));
            lua.DoString("t:open(3, 20, 15000, 2)");
            Assert.That((Lua(lua, "t:left(16000)"), Lua(lua, "due(21000)")), Is.EqualTo(("5000", "3 20")), "the same one again starts nothing anew");
            lua.DoString("t:open(3, 20, 21000, 1) t:open(3, 20, 21000, 2)");
            Assert.That(Lua(lua, "due(90000)"), Is.EqualTo("no"));
            // one that was answered in time leaves the next its whole time too
            lua.DoString("t:next(4) t:open(4, 20, 30000, 1) t:chosen(20) t:open(4, 20, 38000, 2)");
            Assert.That(Lua(lua, "t:left(39000)"), Is.EqualTo("9000"));
            lua.DoString("t:next(5)");
            Assert.That((Lua(lua, "t:left(39000)"), Lua(lua, "next(t.done)")), Is.EqualTo(("nil", "nil")), "nothing is kept of a turn that is over");
        }

        /// <summary>The time ran out at an actor's first menu point of a turn. At the second one it runs again, and is shown, and
        /// then the actor acts on instinct: nobody waits until its player is taken for silent and put out of the battle.</summary>
        [Test]
        public void ASecondMenuPointInATurnHasItsOwnTime([Values(false, true)] bool aFiend, [Values(false, true)] bool takeTurns, [Values(false, true)] bool chooses)
        {
            int turn = aFiend ? 3 : 2;
            string word = turn + ":" + (aFiend ? 0x14 : 1) + ":";
            using var t = Room(3, "{\"turn_timeout_s\":10,\"take_turns\":" + (takeTurns ? "true}" : "false}"), before: p => p.Game.TwiceAt = turn);
            if (aFiend) Want(t, "Yuna");
            // (taking turns, a character's second menu point is the next player's)
            Player yuna = t["Yuna"], next = takeTurns && !aFiend ? t["Wakka"] : yuna;
            yuna.Idle = next.Idle = true;
            t.Fight();
            int Said() => t["Tidus"].Game.Played.Count(x => x.StartsWith(word));
            t.Until(() => Said() == 1, "her time runs out", 500, 48);
            double second = t.Now;
            t.Frames(20);
            Assert.That(Item(next.Hud, "time").Value, Is.EqualTo("10 s"), "the battle's window has the second one's time");
            if (aFiend) Assert.That(Item(Picker(yuna), "time").Value, Is.EqualTo("10 s"), "and so has hers");
            if (chooses) { if (aFiend) Bite(yuna); else next.Game.Choose(0x3A); }
            t.Until(() => Said() == 2, "it is answered too", 500, 48);
            Assert.That(t.Now - second, chooses ? Is.LessThan(1000) : Is.InRange(9500, 10500));
            yuna.Idle = next.Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "it ends");
            t.Same();
            Assert.That(t["Tidus"].Game.Played.Where(x => x.StartsWith(word)), Is.EqualTo(new[] { word + "instinct", word + (!chooses ? "instinct" : aFiend ? "1" : "3a") }));
            Assert.That((t.Of(9).Count, t.Of(10).Count), Is.EqualTo((0, 0)), "nobody was put out of the battle");
        }

        private static int _due;

        /// <summary>The click comes in one of the last frames of the turn's time. Whichever was first, every game plays that one.</summary>
        [Test]
        public void AClickInTheLastMomentIsPlayedInEveryGameOrInNone([NUnit.Framework.Range(-3, 3)] int frame)
        {
            // (the battle's clock began with her menu point: the frame of the instinct is found by a first run of the same room)
            if (_due == 0)
            {
                using var t = AtTheFiend(2, "{\"turn_timeout_s\":10}");
                Move(t["Yuna"], "Bite");
                t.Frames(170, 48);
                int due = 0;
                while (t.Of(4).All(m => m.From != 7)) { t.Frame(); due++; }
                _due = due;
            }
            Directory.CreateDirectory(Path.Combine(_dir, "again"));
            using var again = new Table_(Path.Combine(_dir, "again"), 2, "{\"turn_timeout_s\":10}", mode: FiendMode);
            Want(again, "Yuna");
            again["Yuna"].Idle = true;
            again.Fight();
            again.Until(() => Picker(again["Yuna"]) != null && again.Players.All(p => p.Game.Waits == 0x14), "her window again", 200);
            var yuna = again["Yuna"];
            Move(yuna, "Bite");
            again.Frames(170, 48);
            again.Frames(_due + frame - 1);
            // (in the frame after the instinct the window is still there: that click is too late)
            Assert.That(Picker(yuna) != null, Is.EqualTo(frame < 2));
            if (Picker(yuna) != null) yuna.Click("2. Yuna", Picker(yuna));
            again.Frames(20);
            string played = frame < 1 ? "3:20:1" : "3:20:instinct";
            foreach (var p in again.Players) Assert.That(p.Game.Played.Where(x => x.StartsWith("3:")), Is.EqualTo(new[] { played }), p.Name);
            Assert.That(again.Of(4).Count(m => m.From == 7), Is.EqualTo(1));
            Assert.That(again.Players.All(p => p.Game.Shared && !p.Log.Contains("DESYNC")), Is.True);
        }

        /// <summary>The turn is over and its window still there, for a frame: whatever is pressed then does nothing, and stops nothing.</summary>
        [Test]
        public void WhatIsPressedAsTheWindowGoesDoesNothing([Values(false, true)] bool aMoveIsPicked)
        {
            using var t = AtTheFiend(2, "{\"turn_timeout_s\":10}");
            var yuna = t["Yuna"];
            if (aMoveIsPicked) Move(yuna, "Bite");
            t.Until(() => yuna.Said.Contains("Your time is up"), "her time runs out", 700);
            var w = Picker(yuna);
            Assert.That(w, Is.Not.Null, "it is still there");
            int moves = w.Items.FindIndex(x => x.Id == "moves");
            yuna.Host.ClickCard(w, moves, 2);
            foreach (string key in new[] { "Digit1", "Digit2", "Backspace", "Numpad3" }) yuna.Host.WindowKey(w, key);
            for (int i = 0; i < w.Count; i++) yuna.Host.Click(w, i);
            Assert.That(yuna.Mod.Running, Is.True, yuna.Mod.Error);
            t.Frames(5);
            Assert.That(Picker(yuna), Is.Null);
            foreach (var p in t.Players) Assert.That(p.Game.Played.Where(x => x.StartsWith("3:")), Is.EqualTo(new[] { "3:20:instinct" }), p.Name);
            Assert.That(t.Of(4).Count(m => m.From == 7), Is.EqualTo(1));
        }

        [TestCase("no moves")]
        [TestCase("none usable")]
        [TestCase("a usable one without a target")]
        [TestCase("no such fiend")]
        public void AFiendWithNothingToChooseFromActsOnInstinctAtOnce(string what)
        {
            using var t = Room(2, "{\"turn_timeout_s\":0}", before: p => p.Game.Moves = _ => what switch
            {
                "no moves" => new Game.Move[0],
                "none usable" => new[] { new Game.Move { Id = 0x4001, Name = "Bite", Usable = false, Targets = new[] { 1u } } },
                "no such fiend" => null,
                _ => new[] { new Game.Move { Id = 0x4001, Name = "Bite", Targets = new uint[0] } },
            });
            Want(t, "Yuna");
            t["Yuna"].Acts = p => Assert.That(Picker(p), Is.Null);
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends, with no limit to a turn", 400);
            t.Same();
            Assert.That(t["Tidus"].Game.Played.Count(x => x.EndsWith("instinct")), Is.EqualTo(3));
            Assert.That(t.Of(4).Count(m => m.From == 7), Is.EqualTo(3));
        }

        [TestCase("the move is gone")]
        [TestCase("the game takes no command")]
        [TestCase("it refuses the instinct too, for a while")]
        public void AMoveThatIsRefusedBecomesTheInstinct(string what)
        {
            using var t = AtTheFiend(2, "{\"turn_timeout_s\":0}");
            var yuna = t["Yuna"];
            Move(yuna, "Bite");
            var moves = yuna.Game.Moves;
            if (what == "the move is gone") yuna.Game.Moves = _ => new[] { new Game.Move { Id = 0x4009, Name = "Claw", Targets = new[] { 1u } } };
            else yuna.Game.NoCommand = "the game refused the command";
            if (what.StartsWith("it")) yuna.Game.NoPlain = 3;
            yuna.Click("2. Yuna", Picker(yuna));
            Assert.That(Picker(yuna), Is.Null);
            t.Until(() => t.Players.All(p => p.Game.Played.Contains("3:20:instinct")), "it acts all the same", 100);
            Assert.That(FakeRelay.Hex(t.Of(4).Single(m => m.From == 7).Payload), Is.EqualTo(FakeRelay.Hex(Cmd(First, 3, 0x14))));
            (yuna.Game.NoCommand, yuna.Game.Moves) = (null, moves);
            yuna.Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
        }

        /// <summary>A game that takes no word at all for our fiend: nobody is left waiting, there or elsewhere.</summary>
        [Test]
        public void AFiendTheGameNeverTakesAWordForEndsTheSharingAndNotTheBattle()
        {
            using var t = AtTheFiend(2, "{\"turn_timeout_s\":0}");
            var yuna = t["Yuna"];
            yuna.Game.NoPlain = 1000;
            yuna.Click("Act on instinct", Picker(yuna));
            t.Until(() => !yuna.Game.Shared, "she is out of it", 1000);
            Assert.That(yuna.Log, Does.Contain("You play on alone: your game does not take the fiend's turn."));
            t.Until(() => t["Tidus"].Game.Over, "the host plays on to the end");
        }

        /// <summary>What the menu point's own look at the command refuses, FFXU turns into an instinct in every game.</summary>
        [Test]
        public void AMoveThatDoesNotFitAnyMoreIsAnInstinctInEveryGame()
        {
            using var t = AtTheFiend(2, "{\"turn_timeout_s\":0}");
            Move(t["Yuna"], "Bite");
            t["Yuna"].Click("3. Auron", Picker(t["Yuna"]));
            foreach (var p in t.Players) p.Game.Moves = actor => new[] { new Game.Move { Id = 0x4001, Name = "Bite", Targets = new[] { 1u, 2u } } };
            t.Frames(5);
            foreach (var p in t.Players)
            {
                Assert.That(p.Game.Played, Does.Contain("3:20:instinct"), p.Name);
                Assert.That(p.Log, Does.Contain("the command for turn 3 could not be played: the actor does not have it now"), p.Name);
            }
            t["Yuna"].Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
            Assert.That(t.Of(4).Count(m => m.From == 7), Is.EqualTo(3), "nothing more is said of it");
        }

        [TestCase("the turn is played")]
        [TestCase("the host takes the fiends")]
        [TestCase("she leaves the battle")]
        [TestCase("the host ends the battle")]
        [TestCase("she leaves the room")]
        [TestCase("the room is closed")]
        [TestCase("the link is gone")]
        [TestCase("the mod stops")]
        public void ThePickerGoesWithItsTurn(string how)
        {
            using var t = AtTheFiend(3);
            var yuna = t["Yuna"];
            Move(yuna, "Bite");
            var stale = Picker(yuna);
            int button = stale.Items.FindIndex(x => x.Text == "2. Yuna");
            switch (how)
            {
                case "the turn is played": yuna.Click("2. Yuna", stale); break;
                case "the host takes the fiends": t.Relay(9, 0xFFFFFFFF, 3, Small(10, First, 7, 9)); break;
                case "she leaves the battle": yuna.Click("Leave the shared battle", yuna.Hud); break;
                case "the host ends the battle": t["Tidus"].Click("End the shared battle", t["Tidus"].Hud); break;
                case "she leaves the room": yuna.Click("Leave the room"); break;
                case "the room is closed": t.ToAll(FakeRelay.RoomLeft(4)); break;
                case "the link is gone": yuna.Click("Disconnect"); break;
                case "the mod stops": yuna.Host.UnloadAll(); break;
            }
            if (how != "the mod stops")
            {
                // (the others go on without her fiend, or without her)
                t["Tidus"].Idle = t["Wakka"].Idle = true;
                t.Until(() => Picker(yuna) == null, "it goes", 20);
                t.Frames(5);
                int told = t.Of(4).Count;
                yuna.Host.Click(stale, button); // a click that was on its way
                t.Frames(5);
                Assert.That(t.Of(4).Count, Is.EqualTo(told), "and says nothing any more");
            }
            else Assert.That(yuna.Host.Windows.Any(w => w.Id == "fiend"), Is.False);
        }

        /// <summary>A RoomJoined with no RoomLeft before it: the last room's battle is over for us, and both its windows go.</summary>
        [Test]
        public void ARoomJoinedOutOfTheLastOneTakesTheBattlesWindowsAway([Values(1, 2, 4)] int mode)
        {
            using var t = AtTheFiend(3);
            var yuna = t["Yuna"];
            Assert.That((Picker(yuna) != null, yuna.Hud != null), Is.EqualTo((true, true)));
            yuna.Coming.Enqueue(FakeRelay.RoomJoined("GHJK", "Another", (byte)mode, 8, 7, 7, "{}", new FakeRelay.Member(7, "Yuna")));
            yuna.Coming.Enqueue(FakeRelay.ReplayDone(0));
            t.Frames(2);
            Assert.That((Picker(yuna) == null, yuna.Hud == null), Is.EqualTo((true, true)), "the picker and the battle's window are gone");
            t.Frames(60);
            Assert.That((Picker(yuna) == null, yuna.Hud == null, yuna.Game.Shared), Is.EqualTo((true, true, false)));
            Assert.That(yuna.Text, Does.Contain("GHJK"), "she is in the other room");
        }

        /// <summary>The most a monster can be asked: sixteen moves, each with every slot of both sides for a target.</summary>
        private static Game.Move[] Most(int actor) => Enumerable.Range(0, 16).Select(i => new Game.Move
        {
            Id = 0x4001 + i, Name = "A move with a long name, number " + i, Mp = 10 + i,
            Targets = Enumerable.Range(0, 28).Where(slot => slot < 18 || slot >= 20).Select(slot => 1u << slot).ToArray(),
        }).ToArray();

        /// <summary>Counts the steps of the mod's functions from now on: the most one call of each took.</summary>
        private static Func<string, double> Count(Player p, string library, params string[] functions)
        {
            var lua = p.Mod.Script;
            lua.Globals["STEPS"] = DynValue.NewCallback((c, a) => DynValue.NewNumber(p.Mod.Budget.Steps));
            lua.DoString("COUNTED = COUNTED or {} local of = require('" + library + "') for _, name in ipairs{ '" + string.Join("', '", functions) + "' } do local run = of[name] COUNTED[name] = 0 " +
                "of[name] = function(...) local before = STEPS() local out = table.pack(run(...)) COUNTED[name] = math.max(COUNTED[name], STEPS() - before) return table.unpack(out, 1, out.n) end end");
            return name => lua.DoString("local most = COUNTED['" + name + "'] COUNTED['" + name + "'] = 0 return most").Number;
        }

        /// <summary>What a frame sets aside for the picker is what it takes, for the largest fiend there can be; and so is a click.</summary>
        [Test]
        public void ThePickerTakesNoMoreThanIsSetAsideForIt()
        {
            using var t = Room(3, "{\"turn_timeout_s\":20}", before: p => p.Game.Moves = Most);
            Want(t, "Yuna");
            var yuna = t["Yuna"];
            yuna.Idle = true;
            foreach (int slot in Enumerable.Range(3, 15).Concat(Enumerable.Range(0x16, 6)))
                yuna.State.Battlers.Add(new ModBattler { Index = slot, Name = "Somebody with a name " + slot, Letter = "", Enemy = slot >= 0x14 });
            var took = Count(yuna, "lib.fiend_ui", "update", "due", "pick");
            double Set(string name) => yuna.Mod.Script.DoString("return require('lib.fiend_ui').COSTS." + name).Number;
            void Fits(string name, string what)
            {
                double real = took("update");
                TestContext.Out.WriteLine($"{what}: {real} of {Set(name)}, looking {took("due")}");
                Assert.That(real, Is.InRange(1, Set(name)), what);
            }
            t.Fight();
            t.Until(() => Picker(yuna) != null, "her window", 200);
            Fits("open", "to open it");
            t.Frames(70);
            Fits("tick", "a second");
            Move(yuna, "A move with a long name, number 15");
            double click = took("pick");
            TestContext.Out.WriteLine($"a click: {click}");
            Assert.That((Buttons(Picker(yuna)).Length, click < MostInAFrame / 2), Is.EqualTo((1 + 26, true)));
            t.Until(() => Item(Picker(yuna), "time").Value == "10 s", "it hurries", 1000);
            Fits("draw", "to draw it again with a move picked");
            t.Until(() => Picker(yuna) == null, "it goes", 1000);
            Fits("close", "to take it away");
        }

        /// <summary>
        /// The master's last word and the host's Seat come in one frame. The host has not spoken for the fiend yet when the word is
        /// played: else its game would go by an instinct, and all others by the word.
        /// </summary>
        [Test]
        public void AWordFromBeforeTheSeatMovedComesBeforeTheHosts([Values(false, true)] bool takeTurns)
        {
            using var t = Room(4, "{\"turn_timeout_s\":0,\"take_turns\":" + (takeTurns ? "true}" : "false}"));
            Want(t, "Yuna", "Wakka");
            t.Fight();
            t["Yuna"].Frozen = true;
            string[] left = { "Tidus", "Wakka", "Lulu" };
            t.Until(() => left.All(name => t[name].Game.Waits == 0x14), "all wait for her fiend");
            foreach (string name in left) t[name].Deaf = true;
            t.Relay(7, 0, 3, Cmd(First, 3, 0x14, FiendBlock(0x14, 0x4001, 2)));
            t.ToAll(FakeRelay.MemberLeft(7, 0), 7);
            t.Relay(9, 0xFFFFFFFF, 3, Small(10, First, 7, 12));
            foreach (string name in left) t[name].Deaf = false;
            t.Frames(10);
            foreach (string name in left) Assert.That(t[name].Game.Played.Where(x => x.StartsWith("3:")), Is.EqualTo(new[] { "3:20:1" }), name);
            Assert.That(t.Of(4).Any(m => m.From != 7 && U32(m.Payload, 5) == 3), Is.False, "and nobody else says anything for it");
            t.Until(() => left.All(name => t[name].Game.Over), "the three play on to the end");
            t.Same(left);
        }

        [Test]
        public void TwoMastersEachChooseForTheirOwnFiends()
        {
            using var t = Room(3, "{\"turn_timeout_s\":0}");
            Want(t, "Yuna", "Wakka");
            t["Yuna"].Acts = p => { if (Picker(p) != null) { Move(p, "Roar"); p.Click("1. Use it", Picker(p)); } };
            t.Fight();
            Assert.That(Shown(t["Tidus"].Hud), Does.Contain("Yuna | Sahagin A\n").And.Contain("Wakka | Sahagin B\n"));
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
            Assert.That(t["Tidus"].Game.Played.Where(x => x.Contains(":20:") || x.Contains(":21:")), Is.EqualTo(new[] { "3:20:4", "8:21:1", "12:20:4" }));
        }

        // ---- the whole way, strangers' bytes, floods, and everything at once ---------------------------------------------

        /// <summary>However much the others say in a frame, what our own game tells is taken in that frame: taking turns, the seats
        /// have to change between our player's choice and the next turn.</summary>
        [Test]
        public void OurOwnChoiceIsTakenInTheFrameItComesHoweverMuchTheOthersSay()
        {
            using var t = Room(4, "{\"take_turns\":true}");
            Want(t, "Yuna");
            var tidus = t["Tidus"];
            tidus.Idle = true;
            t.Fight();
            t.Until(() => tidus.Game.Menu == 0, "his menu");
            t.Frames(20);
            // (a table of pings is the dearest thing to read: with it three hashes just fit, and to judge them takes more)
            int seen = 0;
            for (int k = 1; k <= 6 && seen == 0; k++)
            {
                t.ToAll(FakeRelay.Body(0x94, w => w.Write((byte)0)));
                for (int i = 0; i < k; i++) t.Relay(i % 2 == 0 ? 12u : 15u, 9, 3, Small(5, First, (uint)(100 * k + i), 1));
                if (k == 3) { tidus.Game.Choose(0x3A); seen = k; }
                t.Frame();
            }
            Assert.That(tidus.Game.Seats.Take(18), Is.All.EqualTo("remote"), "no second menu of his can open now");
            t.Frames(10);
            tidus.Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
        }

        [Test]
        public void TheModIsStillOffByDefault()
        {
            string manifest = File.ReadAllText(Path.Combine(Bundled, Id, ModManifest.FileName));
            Assert.That(manifest.Split('\n').Select(x => x.Split('#')[0].Trim()), Does.Contain("enabled = false"));
        }

        /// <summary>From the lobby's button to the battle's end, for two and for four.</summary>
        [Test]
        public void AFiendMasterBattleIsSharedFromTheLobbyToItsEnd([Values(2, 4)] int count, [Values(false, true)] bool takeTurns)
        {
            using var t = Room(count, takeTurns ? "{\"take_turns\":true}" : "{}");
            Want(t, "Yuna");
            byte pick = 0x30;
            foreach (var p in t.Players) p.Pick = pick++;
            t.Until(() => t.Players.All(p => p.Text.Contains("Battles are shared.")), "the lobby says so", 200);
            t.Players.Last().Game.LoadFrames = 200;
            t.Until(() => t.Players.All(p => p.Game.Role == (p.Id == 9 ? "host" : "guest")), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Of(2).Count == count - 2, "all but the slow one are ready", 100);
            t.Frames(50);
            Assert.That((t.Of(3).Count, t.Players.Max(p => p.Game.Turn)), Is.EqualTo((0, 0)), "nobody begins before the last has loaded");
            t.Until(() => t.Players.All(p => p.Game.Over), "the battle ends everywhere");
            t.Frames(20);
            t.Same();
            Assert.That((t.Of(1).Count, t.Of(2).Count, t.Of(3).Count, t.Of(7).Count, t.Of(9).Count, t.Of(10).Count), Is.EqualTo((1, count - 1, 1, 1, 0, 0)));
            // every turn has one command from one player, and all games played those
            var commands = t.Of(4);
            Assert.That(commands.Select(m => U32(m.Payload, 5)), Is.EqualTo(Enumerable.Range(1, 12).Select(x => (uint)x)));
            Assert.That(commands.All(m => m.Payload.Length == 86 && m.Payload[9] == m.Payload[10] && m.Target == 0), Is.True);
            foreach (var m in commands.Where(m => m.Payload[9] >= 0x14))
                Assert.That((m.From, FakeRelay.Hex(m.Payload.Skip(10).Take(72).ToArray())), Is.EqualTo((7u, FakeRelay.Hex(FiendBlock(m.Payload[9], 0x4001, 2)))));
            Assert.That(t["Tidus"].Game.Played, Is.EqualTo(commands.Select(m => U32(m.Payload, 5) + ":" + m.Payload[9] + ":" + m.Payload[18].ToString("x"))));
            foreach (var p in t.Players) Assert.That(p.Log, Does.Match("over \\(1\\) after 12 turns, [0-9]+ hashes compared"), p.Name);
            foreach (var p in t.Players.Skip(1)) Assert.That(p.Said, Does.Contain("Your own save is back, with 250 gil won."));
            Assert.That(t.Players.All(p => p.MostSteps < MostInAFrame), Is.True);
        }

        [Test]
        public void ASecondBattleHasTheFiendsOfWhoWantsThemThen()
        {
            using var t = Room(3);
            Want(t, "Yuna");
            t.Fight();
            t["Yuna"].Click("Play the party instead"); // while it runs: it changes nothing here
            Want(t, "Wakka");
            t.Until(() => t.Players.All(p => p.Game.Over), "the first ends");
            t.Same();
            Assert.That(t.Of(4).Where(m => m.Payload[9] >= 0x14).Select(m => m.From).Distinct(), Is.EqualTo(new[] { 7u }));
            int before = t.Of(4).Count;
            foreach (var p in t.Players) { p.Game.Played.Clear(); p.Game.Hashes.Clear(); p.Game.Turn = 0; }
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the second ends");
            t.Same();
            Assert.That(t.Of(4).Skip(before).Where(m => m.Payload[9] >= 0x14).Select(m => m.From).Distinct(), Is.EqualTo(new[] { 12u }));
        }

        private static byte[] With(byte[] block, int at, byte value) { block[at] = value; return block; }

        /// <summary>Whatever a stranger, the host or the master itself sends as a fiend's command: it is dropped or refused, the mod goes
        /// on, and all games play the same.</summary>
        [TestCase("a player who has no fiends")]
        [TestCase("one who watches")]
        [TestCase("an actor who is none")]
        [TestCase("another actor's block")]
        [TestCase("too many entries")]
        [TestCase("a command no table has")]
        [TestCase("a picked thing")]
        [TestCase("a target that is no actor")]
        [TestCase("gil")]
        [TestCase("a turn that is over")]
        [TestCase("a turn far ahead")]
        [TestCase("a byte too few")]
        [TestCase("a move the fiend does not have")]
        [TestCase("noise")]
        public void AHostileFiendCommandStopsNobodyAndSplitsNothing(string what)
        {
            using var t = Room(3, "{\"turn_timeout_s\":10}", before: p => p.Game.Turns = 20);
            t.Fill(4);
            Want(t, "Yuna");
            t["Tidus"].Idle = true;
            t.Fight();
            t.Until(() => t["Tidus"].Game.Menu == 0, "his menu");
            byte[] bite = FiendBlock(0x14, 0x4001, 4);
            var random = new System.Random(5);
            byte[] Noise() { var b = new byte[86]; random.NextBytes(b); b[0] = 4; BitConverter.GetBytes(First).CopyTo(b, 1); BitConverter.GetBytes(3u).CopyTo(b, 5); b[9] = b[10] = (byte)(0x14 + random.Next(8)); return b; }
            for (int i = 0; i < (what == "noise" ? 60 : 1); i++)
            {
                byte[] body = what switch
                {
                    "an actor who is none" => Cmd(First, 3, 0x1C, FiendBlock(0x1C, 0x4001, 4)),
                    "another actor's block" => Cmd(First, 3, 0x15, bite),
                    "too many entries" => Cmd(First, 3, 0x14, With(bite, 3, 4)),
                    "a command no table has" => Cmd(First, 3, 0x14, FiendBlock(0x14, 0x5001, 4)),
                    "a picked thing" => Cmd(First, 3, 0x14, With(bite, 10, 7)),
                    "a target that is no actor" => Cmd(First, 3, 0x14, FiendBlock(0x14, 0x4001, 1u << 19)),
                    "gil" => Cmd(First, 3, 0x14, bite, -5),
                    "a turn that is over" => Cmd(First, 0, 0x14, bite),
                    "a turn far ahead" => Cmd(First, 5000, 0x14, bite),
                    "a byte too few" => Cmd(First, 3, 0x14, bite).Take(85).ToArray(),
                    "a move the fiend does not have" => Cmd(First, 3, 0x14, FiendBlock(0x14, 0x4055, 4)),
                    "noise" => Noise(),
                    _ => Cmd(First, 3, 0x14, bite),
                };
                t.Relay(what == "a player who has no fiends" ? 12u : what == "one who watches" ? 30u : 7u, 0, 3, body);
                t.Frame();
            }
            t.Frames(20);
            // (Yuna's own game never hears her "own" word: what she is said to have sent and did not is hers alone)
            bool hers = what == "a move the fiend does not have";
            t["Tidus"].Idle = false;
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the battle goes on to its end", 8000);
            Assert.That(t["Wakka"].Game.Played, Is.EqualTo(t["Tidus"].Game.Played));
            if (what != "noise") Assert.That(t["Tidus"].Game.Played.Where(x => x.StartsWith("3:")), Is.EqualTo(new[] { hers ? "3:20:instinct" : "3:20:1" }));
            if (!hers && what != "noise") t.Same();
            Assert.That(t["Tidus"].Game.Hashes, Is.EqualTo(t["Wakka"].Game.Hashes));
            foreach (var p in t.Players) Assert.That((p.Mod.Running, p.MostSteps < MostInAFrame), Is.EqualTo((true, true)), p.Name);
        }

        // ---- eight players, in a full room that walks about ------------------------------------------------------------

        /// <summary>
        /// A room of sixteen: the three games; five more players for the fiends (60 to 64), whose games are not here, so that they do
        /// what a test sends for them; and eight who watch. `offset`: begun that much later, against the clocks of the mod.
        /// </summary>
        private Table_ Crowd(string settings, bool lobby, int offset, Action<Player> before = null, byte mode = FiendMode)
        {
            var t = Room(3, settings, before: p =>
            {
                foreach (int slot in Enumerable.Range(3, 15).Concat(Enumerable.Range(0x16, 6)))
                    p.State.Battlers.Add(new ModBattler { Index = slot, Name = "Somebody with a name " + slot, Letter = "", Enemy = slot >= 0x14 });
                before?.Invoke(p);
            }, mode: mode);
            byte[] announce = t["Yuna"].Sent(0x06).Select(FakeRelay.FromHex).First(b => b[1] == 0xF0).Skip(11).ToArray();
            foreach (uint id in Others)
            {
                t.ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(id, "Player with a long name no " + id) { Role = 1 }));
                t.Relay(id, 0, 0xF0, announce);
            }
            t.Fill(11); // (it counts the three games and those who watch)
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed in a full room");
            if (!lobby) foreach (var p in t.Players) Assert.That(p.Host.RunAction(Id, "window"), Is.Null);
            t.Frames(60 + 7 * offset);
            RemoteFigures.ClockForTest = () => t.Now;
            foreach (var p in t.Players) { p.State.HasLeader = true; p.MostSteps = 0; }
            return t;
        }

        private static readonly uint[] Others = { 60, 61, 62, 63, 64 };

        /// <summary>A frame in which everybody walks and says so at the protocol's pace, fifteen poses a second each. Nobody floods.</summary>
        private static void Walk(Table_ t, int fps, ref double poses, int frame)
        {
            for (poses += 15.0 * 13 / fps; poses >= 1; poses--)
            {
                uint who = (uint)(frame * 5 + (int)poses) % 13;
                t.Relay(who < 5 ? Others[who] : 25 + who, 0, 1, PoseOf(frame));
            }
            foreach (var p in t.Players) p.State.LeaderX = frame % 1000;
            t.Frame(1000.0 / fps);
        }

        /// <summary>Each of the five answers for whoever is up, once a turn: only its player's word counts.</summary>
        private static void Answer(Table_ t, ref int answered)
        {
            var game = t["Tidus"].Game;
            if (game.Turn <= answered || game.Waits < 0 || game.Menu >= 0) return;
            answered = game.Turn;
            foreach (uint id in Others) t.Relay(id, 0, 3, Cmd(First, (uint)answered, (byte)game.Waits));
        }

        /// <summary>
        /// Five of eight never load the battle, or are gone from the room all at once. The host gives their seats away one player a
        /// frame, says Go after the last, and nobody's mod does more in a frame than it may.
        /// </summary>
        [Test, Pairwise]
        public void ManyWhoAreOutAreReplacedOneAFrameAndStopNobody([Values("never load", "leave before Go", "leave in the battle")] string what,
            [Values(10, 15)] int fps, [Values(false, true)] bool lobby, [NUnit.Framework.Range(0, 2)] int offset)
        {
            using var t = Crowd("{\"turn_timeout_s\":10}", lobby, offset, p => p.Game.TurnFrames = 2);
            var host = t["Tidus"];
            var took = Count(host, "lib.battle", "host_deadlines");
            var lua = host.Mod.Script;
            lua.DoString("GIVEN = 0 local P = require('lib.battle_proto') local encode = P.encode P.encode = function(m) if m.kind == 'seat' then GIVEN = GIVEN + 1 end return encode(m) end");
            double poses = 0, most = 0, given = 0;
            int frame = 0;
            void Until(Func<bool> so, string why)
            {
                for (int i = 0; i < 40 * fps; i++)
                {
                    if (so()) return;
                    Walk(t, fps, ref poses, frame++);
                    double now = lua.Globals.Get("GIVEN").Number;
                    (most, given) = (Math.Max(most, now - given), now);
                }
                Assert.Fail("never: " + why);
            }
            host.Game.Encounter();
            uint[] first = { 62, 60, 64, 61, 63 };
            if (what != "never load")
            {
                Until(() => host.Game.Loaded, "the host's battle is there");
                if (what == "leave in the battle")
                {
                    foreach (uint id in Others) t.Relay(id, 0, 3, Small(2, First));
                    Until(() => t.Players.All(p => p.Game.Turn > 0), "it begins");
                }
                foreach (uint id in first) t.ToAll(FakeRelay.MemberLeft(id, 5));
            }
            double loaded = t.Now;
            Until(() => t.Of(10).Count == 5 && t.Of(3).Count == 1 && t.Players.All(p => p.Game.Turn > 0), "the battle goes on without them");
            TestContext.Out.WriteLine($"{what}, {fps} fps, lobby {(lobby ? "open" : "shut")}, {offset}: {t.Now - loaded} ms, host_deadlines {took("host_deadlines")}, most steps {string.Join(" ", t.Players.Select(p => p.MostSteps))}");
            Assert.That(most, Is.EqualTo(1), "one player's seats a frame");
            foreach (var p in t.Players) Assert.That((p.Mod.Running, p.MostSteps < MostInAFrame), Is.EqualTo((true, true)), p.Name + ": " + p.MostSteps);
            Assert.That(t.Of(10).Select(m => (m.From, U32(m.Payload, 5))), Is.EquivalentTo(Others.Select(id => (9u, id))));
            int go = t.Battle.FindIndex(m => m.Payload[0] == 3), last = t.Battle.FindLastIndex(m => m.Payload[0] == 10);
            Assert.That(go > last, Is.EqualTo(what != "leave in the battle"), "Go comes after the last of them");
            foreach (var p in t.Players) p.Game.Turns = t.Players.Max(x => x.Game.Turn) + 12;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all three");
            t.Same();
        }

        /// <summary>Who does not answer is replaced at the same price: what a frame sets aside for the deadlines is what they take.</summary>
        [Test]
        public void ToReplaceWhoDoesNotAnswerIsSetAsideForToo()
        {
            using var t = Crowd("{\"turn_timeout_s\":10}", true, 0, p => p.Game.TurnFrames = 2);
            var host = t["Tidus"];
            var lua = host.Mod.Script;
            var took = Count(host, "lib.battle", "host_deadlines");
            lua.DoString("local B = require('lib.battle') local price = B.deadlines_price PRICE = 0 B.deadlines_price = function(self, b) local n = price(self, b) PRICE = n return n end");
            host.Game.Encounter();
            t.Until(() => host.Game.Loaded, "the host's battle is there");
            foreach (uint id in Others) t.Relay(id, 0, 3, Small(2, First));
            t.Until(() => host.Game.Waits == 0x14, "a fiend's turn, whose player says nothing", 500);
            double usual = 0, set = 0, real = 0;
            for (int i = 0; i < 3000 && !host.Log.Contains("does not answer"); i++)
            {
                usual = Math.Max(usual, real);
                t.Frame();
                (set, real) = (lua.Globals.Get("PRICE").Number, took("host_deadlines"));
            }
            TestContext.Out.WriteLine($"the deadlines take {usual}, and {real} of {set} in the frame that replaces one");
            Assert.That(host.Log, Does.Contain("Player with a long name no 60 does not answer."));
            Assert.That((real > usual, real <= set, usual <= 600), Is.EqualTo((true, true, true)), $"{real} of {set}, else {usual}");
        }

        /// <summary>
        /// Eight players of whom six or seven play the fiends, each named in the battle's window with the fiends they have: the
        /// longest it can be. A frame that draws it has set enough aside for it, while everybody walks and nobody floods.
        /// </summary>
        [TestCase(6, false, 3)]
        [TestCase(6, true, 0)]
        [TestCase(6, false, 2)]
        [TestCase(7, true, 1)]
        [TestCase(7, false, 0)]
        public void SixMastersAndMoreFitIntoTheFrameThatDrawsTheBattlesWindow(int masters, bool lobby, int offset)
        {
            const int fps = 10;
            using var t = Crowd("{\"turn_timeout_s\":10}", lobby, offset, p => (p.Game.Turns, p.Game.TurnFrames, p.Acts) = (100000, fps, null));
            foreach (var p in t.Players.Skip(8 - masters)) t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(p.Id, p.Name) { Role = 1 }));
            t.Frames(20);
            var took = t.Players.Select(p => Count(p, "lib.battle_hud", "draw")).ToList();
            var host = t["Tidus"];
            var begins = Count(host, "lib.battle", "begins");
            foreach (var p in t.Players) p.MostSteps = 0;
            host.Game.Encounter();
            double poses = 0;
            int answered = 0;
            for (int frame = 0; frame < 20 * fps; frame++)
            {
                if (frame == 6) foreach (uint id in Others) t.Relay(id, 0, 3, Small(2, First));
                Answer(t, ref answered); // (and each tells its hash once a second)
                if (host.Game.Turn > 0 && frame % fps < Others.Length) t.Relay(Others[frame % fps], 0, 3, Small(5, First, (uint)host.Game.Turn, host.Game.Hash));
                Walk(t, fps, ref poses, frame);
            }
            double[] drawing = took.Select(x => x("draw")).ToArray();
            TestContext.Out.WriteLine($"{masters} masters, lobby {(lobby ? "open" : "shut")}, {offset}: turn {host.Game.Turn}, to draw it {string.Join(" ", drawing)}, most steps {string.Join(" ", t.Players.Select(p => p.MostSteps))}");
            Assert.That(Shown(host.Hud).Split('\n').Count(x => x.Contains(" | Sahagin") || x.Contains(" | Somebody")), Is.EqualTo(masters), Shown(host.Hud));
            foreach (var p in t.Players) Assert.That((p.Game.Shared, p.Mod.Running, p.MostSteps < MostInAFrame), Is.EqualTo((true, true, true)), p.Name + ": " + p.MostSteps);
            Assert.That(drawing, Is.All.InRange(2600, 4250), "main.lua's DRAWING_FIENDS");
            Assert.That(begins("begins"), Is.InRange(7500, 9600), "lib/battle.lua's TAKE.starting");
        }

        /// <summary>
        /// Of every frame from now on that draws the battle's window: the least that main.lua set aside for it, and by how much the
        /// drawing took more than that at worst. The lobby's window has to be shut, and a frame without either to come first.
        /// </summary>
        private static Func<(double Set, double Beyond)> Drawing(Player p)
        {
            var lua = p.Mod.Script;
            lua.Globals["STEPS"] = DynValue.NewCallback((c, a) => DynValue.NewNumber(p.Mod.Budget.Steps));
            lua.DoString(@"local B, H = require('lib.battle'), require('lib.battle_hud')
                local tick, draw, all, left = B.tick, H.draw, 0, 0
                SET, BEYOND = 1e9, -1e9
                B.tick = function(self, now, work, most) all, left = math.max(all, most), most return tick(self, now, work, most) end
                H.draw = function(self, now)
                  local set, before = all - left, STEPS()
                  draw(self, now)
                  BEYOND = math.max(BEYOND, STEPS() - before - set)
                  if self.battle.now and self.battle.now.seats then SET = math.min(SET, set) end
                end");
            return () => (lua.Globals.Get("SET").Number, lua.Globals.Get("BEYOND").Number);
        }

        /// <summary>
        /// What is set aside for the battle's window goes by who has fiends in the battle, not by the room's mode: a guest in a Co-op
        /// room takes a Start that gives players fiends too, though FFXU's own host sends none. Until the Start is read nobody knows, and
        /// the frame that reads it may draw it. Eight players, the most there are, and so fast that the first drawing has a turn in it.
        /// The battle's beginning, which finds out who has them, keeps to its own price: it is dearest when one player has them all.
        /// </summary>
        [TestCase("Co-op", false, 2900)]
        [TestCase("Co-op", true, 2900)]
        [TestCase("Co-op, but the Start has fiends", false, 4250)]
        [TestCase("Co-op, but the Start has fiends", true, 4250)]
        [TestCase("Fiend Master", false, 4250)]
        [TestCase("Fiend Master, one has them all", false, 4250)]
        [TestCase("Fiend Master, but nobody wants the fiends", true, 2900)]
        public void TheBattlesWindowIsPricedByWhoHasFiendsInTheBattle(string what, bool takeTurns, double price)
        {
            const int fps = 60;
            using var t = Crowd("{\"turn_timeout_s\":10,\"take_turns\":" + (takeTurns ? "true}" : "false}"), false, 0,
                p => (p.Game.Turns, p.Game.TurnFrames) = (100000, 6), what.StartsWith("Co-op") ? CoopMode : FiendMode);
            if (what.StartsWith("Fiend Master, "))
                foreach (uint id in Others.Skip(what.EndsWith("one has them all") ? 1 : 0)) t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(id, "Player with a long name no " + id)));
            if (what.EndsWith("the Start has fiends"))
                t["Tidus"].Mod.Script.DoString(@"local S = require('lib.seats') local plan = S.plan
                    S.plan = function(players, host)
                      local masters = {}
                      for _, id in ipairs(players) do if id ~= host then masters[#masters + 1] = id end end
                      return plan(players, host, masters)
                    end");
            var windows = t.Players.Select(Drawing).ToList();
            var begins = Count(t["Tidus"], "lib.battle", "begins");
            t.Frames(20);
            t["Tidus"].Game.Encounter();
            double poses = 0;
            int answered = 0;
            for (int frame = 0; frame < 5 * fps; frame++)
            {
                if (frame == 12) foreach (uint id in Others) t.Relay(id, 0, 3, Small(2, First));
                if (frame == 60) foreach (var p in t.Players) p.Game.TurnFrames = 40; // (a host who goes on that fast is not heard any more)
                Answer(t, ref answered);
                Walk(t, fps, ref poses, frame);
            }
            var drawn = windows.Select(x => x()).ToArray();
            double beginning = begins("begins");
            TestContext.Out.WriteLine($"{what}, take turns {takeTurns}: turn {t["Tidus"].Game.Turn}, to begin {beginning}, set aside {string.Join(" ", drawn.Select(x => x.Set))}, beyond it {string.Join(" ", drawn.Select(x => x.Beyond))}, most steps {string.Join(" ", t.Players.Select(p => p.MostSteps))}");
            Assert.That(t["Tidus"].Game.Turn, Is.GreaterThan(5), "it goes on");
            Assert.That(drawn.Select(x => x.Beyond), Is.All.LessThanOrEqualTo(0), "what is set aside is enough");
            Assert.That(drawn.Select(x => x.Set), Is.All.EqualTo(price), "main.lua's DRAWING_BATTLE and DRAWING_FIENDS");
            if (!what.EndsWith("the Start has fiends")) Assert.That(beginning, Is.InRange(7500, 9600), "lib/battle.lua's TAKE.starting");
            foreach (var p in t.Players) Assert.That((p.Game.Shared, p.MostSteps < MostInAFrame), Is.EqualTo((true, true)), p.Name + ": " + p.MostSteps);
        }

        /// <summary>
        /// A full room at the 10 frames a second of a minimized window, and one member who changes their role 30 times a second from
        /// before the battle on. Beside the look at the room a battle's beginning never fits into a frame, and such a flood leaves
        /// just too little of the frames between: unless the look waits for it, the host's Start does not go out for a minute.
        /// </summary>
        [TestCase(CoopMode, false, 2)]
        [TestCase(FiendMode, true, 3)]
        [TestCase(CoopMode, true, 4)]
        [TestCase(FiendMode, true, 5)]
        [TestCase(FiendMode, false, 6)]
        [TestCase(CoopMode, false, 7)]
        [TestCase(FiendMode, true, 8)]
        [TestCase(CoopMode, true, 5)]
        public void AFloodFromBeforeTheBattleDoesNotKeepTheHostsStartBack(byte mode, bool lobby, int moment)
        {
            const int fps = 10;
            using var t = Crowd("{\"turn_timeout_s\":10}", lobby, 2, mode: mode);
            double poses = 0;
            int frame = 0, changes = 0;
            void Frames(int count, Func<bool> so = null)
            {
                for (int last = frame + count; frame < last && so?.Invoke() != true; frame++)
                {
                    for (int i = 0; i < 30 / fps; i++) t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(60, "Player with a long name no 60") { Role = (byte)(changes++ % 2) }));
                    Walk(t, fps, ref poses, frame);
                    foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, p.Name + ": the link closed in frame " + frame);
                }
            }
            Frames(3 * fps + moment);
            t["Tidus"].Game.Encounter();
            int from = frame;
            Frames(2 * fps, () => t.Of(1).Count > 0);
            TestContext.Out.WriteLine($"mode {mode}, lobby {(lobby ? "open" : "shut")}, {moment}: {(t.Of(1).Count > 0 ? "the Start" : "NO Start")} after {(frame - from) * 1000 / fps} ms, most steps {string.Join(" ", t.Players.Select(p => p.MostSteps))}");
            Assert.That(t.Of(1).Count, Is.EqualTo(1), "the host's Start is out within 2 s");
            Frames(3 * fps); // (and the others read it)
            foreach (var p in t.Players) Assert.That((p.Game.Shared, p.Mod.Running, p.MostSteps < MostInAFrame), Is.EqualTo((true, true, true)), p.Name + ": " + p.MostSteps);
        }

        /// <summary>The relay's table of pings, with a row for each of the sixteen.</summary>
        private static byte[] Pings(Table_ t) => FakeRelay.Body(0x94, w =>
        {
            var ids = t.Players.Select(p => p.Id).Concat(Others).Concat(Enumerable.Range(30, 8).Select(i => (uint)i)).ToArray();
            w.Write((byte)ids.Length);
            foreach (uint id in ids) { w.Write(id); w.Write((ushort)40); w.Write((ushort)1); w.Write((byte)0); }
        });

        /// <summary>
        /// A slow game in a full room where everybody walks, and one member changes their role again and again. What finds no room in
        /// a frame has to get it in a later one: once the taking left 150 steps less than the reading needs, the next message was
        /// never read, and with it no Start, no Ready and no Go behind it. The battle begins for all three games.
        /// </summary>
        [Test, Pairwise]
        public void ASlowGameUnderAFloodOfRolesStillReadsWhatComes([Values(CoopMode, FiendMode)] byte mode, [Values(8, 10)] int fps,
            [Values(60, 90, 120, 150, 300)] int rate, [Values("before", "after")] string when)
        {
            var late = new List<string>();
            double longest = 0;
            long most = 0;
            for (int offset = when == "before" ? 0 : 1; offset < 4; offset += 2)
            {
                if (offset > 1) { RemoveFolder(); MakeFolder(); }
                using var t = Crowd("{\"turn_timeout_s\":10}", false, 0, p => (p.Game.Turns, p.Game.TurnFrames) = (100000, 6), mode);
                double poses = 0, roles = 0;
                int changes = 0, begin = 3 * fps + offset, start = -1, at = -1, frame = 0;
                for (; frame < begin + 20 * fps && at < 0; frame++)
                {
                    if (frame == begin) t["Tidus"].Game.Encounter();
                    if (start < 0 && t.Of(1).Count > 0) start = frame;
                    if (start >= 0 && frame == start + 1) foreach (uint id in Others) t.Relay(id, 0, 3, Small(2, First));
                    if (when == "before" || start >= 0)
                        for (roles += (double)rate / fps; roles >= 1; roles--)
                            t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(60, "Player with a long name no 60") { Role = (byte)(changes++ % 2) }));
                    if (frame % (2 * fps) == 0) t.ToAll(Pings(t)); // (the relay's table, the dearest of what is read again and again)
                    Walk(t, fps, ref poses, frame);
                    foreach (var p in t.Players) Assert.That((p.Mod.Running, p.Link.Over), Is.EqualTo((true, false)), p.Name + " in frame " + frame);
                    if (t.Players.All(p => p.Game.Shared && p.Game.Turn > 0)) at = frame;
                }
                most = Math.Max(most, t.Players.Max(p => p.MostSteps));
                if (at < 0) late.Add($"{offset}: Start {start - begin}, turns {string.Join("/", t.Players.Select(p => p.Game.Turn))}");
                else longest = Math.Max(longest, (at - begin) / (double)fps);
            }
            TestContext.Out.WriteLine($"mode {mode}, {fps} fps, {rate} roles a second {when}: all play after {longest:0.0} s at most, most {most} steps");
            Assert.That(late, Is.Empty, "a battle that does not begin");
            Assert.That(most, Is.LessThan(MostInAFrame));
        }

        private static readonly string[] Floods = { "fiend commands", "fiend commands for far turns", "settings of 4 KiB", "roles", "hashes and roles", "Starts of 33 KiB", "seats", "all of them" };

        /// <summary>
        /// A full room of sixteen: one sends all that the relay lets it, the others walk about, and three share a battle whose every
        /// turn is a fiend's with sixteen moves of 26 targets. No frame of anybody comes near the steps a mod is stopped at, and
        /// the master's window opens and closes in time all the same.
        /// </summary>
        // (settings, roles and seats are the same messages whoever floods, and a watcher's fiend commands for far turns cost what the near ones do, step for step)
        [TestCase("fiend commands", 10, "watcher", true)]
        [TestCase("fiend commands", 10, "host", false)]
        [TestCase("fiend commands for far turns", 10, "host", true)]
        [TestCase("settings of 4 KiB", 10, "host", true)]
        [TestCase("roles", 10, "watcher", true)]
        [TestCase("hashes and roles", 10, "watcher", true)]
        [TestCase("hashes and roles", 10, "host", false)]
        [TestCase("Starts of 33 KiB", 10, "watcher", false)]
        [TestCase("Starts of 33 KiB", 10, "host", true)]
        [TestCase("seats", 10, "watcher", false)]
        [TestCase("all of them", 10, "watcher", true)]
        [TestCase("all of them", 10, "host", true)]
        [TestCase("all of them", 10, "watcher", false)]
        [TestCase("roles", 30, "watcher", false)]
        [TestCase("settings of 4 KiB", 30, "host", false)]
        [TestCase("hashes and roles", 30, "host", true)]
        [TestCase("all of them", 30, "watcher", true)]
        public void AFloodDoesNotStopTheFiendsOrTheirWindow(string what, int fps, string who, bool windows)
        {
            using var t = Room(3, "{\"turn_timeout_s\":10}", before: p => { p.Game.Turns = 100000; p.Game.StartSize = 33000; p.Game.Moves = Most; });
            foreach (var p in t.Players)
                foreach (int slot in Enumerable.Range(3, 15).Concat(Enumerable.Range(0x16, 6)))
                    p.State.Battlers.Add(new ModBattler { Index = slot, Name = "Somebody with a name " + slot, Letter = "", Enemy = slot >= 0x14 });
            t.Fill(16);
            Want(t, "Yuna", "Wakka");
            if (!windows) foreach (var p in t.Players) Assert.That(p.Host.RunAction(Id, "window"), Is.Null);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed in a full room");
            int opened = 0, closed = 0, looks = 0;
            ModWindow last = null;
            // the master looks a while, picks a move, looks again and aims; now and then lets the time run out
            Action<Player> think = p =>
            {
                var w = Picker(p);
                if (w == null) { if (last != null && p.Name == "Yuna") closed++; if (p.Name == "Yuna") last = null; return; }
                if (p.Name != "Yuna") { Move(p, "A move with a long name, number 3"); p.Click("2. Yuna", w); return; }
                if (last == null) { opened++; looks = 0; last = w; }
                looks++;
                if (opened % 7 == 0) return;
                if (looks == fps / 5) Move(p, "A move with a long name, number " + opened % 16);
                if (looks == fps / 2) p.Click("9. Somebody with a name 8", w);
            };
            foreach (var p in t.Players) { p.Acts = think; p.Game.TurnFrames = fps / 5; }
            t.Fight();
            uint from = who == "watcher" ? 30u : 9u;
            var settings = System.Text.Encoding.ASCII.GetBytes("{\"turn_timeout_s\":10,\"note\":\"" + new string('x', 4000) + "\"}");
            byte[] Start(int i) => Bytes(w => { w.Write((byte)1); w.Write(First + 1 + (uint)i); w.Write(new byte[33000 - 5]); });
            void One(int i, string kind)
            {
                switch (kind)
                {
                    case "fiend commands": t.Relay(from, 0, 3, Cmd(First, (uint)(1 + i % 30), (byte)(0x14 + i % 8), FiendBlock((byte)(0x14 + i % 8), 0x4001, 4))); break;
                    case "fiend commands for far turns": t.Relay(from, 0, 3, Cmd(First, (uint)(500 + i % 500), (byte)(0x14 + i % 8), FiendBlock((byte)(0x14 + i % 8), 0x4001, 4))); break;
                    case "settings of 4 KiB": t.ToAll(FakeRelay.RoomUpdated(FiendMode, System.Text.Encoding.ASCII.GetString(settings))); break;
                    case "roles": t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(from, "Somebody", spectator: (byte)(from == 30 ? 1 : 0)) { Role = (byte)(i % 2) })); break;
                    case "hashes and roles": if (i % 2 == 0) t.Relay(from, 0, 3, Small(5, First, (uint)(1 + i % 5000), (uint)i)); else One(i / 2, "roles"); break;
                    case "Starts of 33 KiB": t.Relay(from, 0, 3, Start(i)); break;
                    case "seats": t.Relay(from == 9 ? 30u : from, 0, 3, Small(10, First, (uint)(7 + i % 9), 9)); break;
                }
            }
            int Size(string kind) => kind.StartsWith("settings") ? 4100 : kind.StartsWith("Starts") ? 33030 : 115;
            // all walk, and say so
            RemoteFigures.ClockForTest = () => t.Now;
            foreach (var p in t.Players) { p.State.HasLeader = true; p.MostSteps = 0; }
            double messages = 600, bytes = 2 << 20, poses = 0;
            int n = 0;
            for (int frame = 0; frame < (fps == 10 ? 12 : 10) * fps; frame++)
            {
                for (; messages >= 1 && bytes > 40000; messages--, n++)
                {
                    string kind = what == "all of them" ? Floods[n % 7] : what;
                    bytes -= Size(kind);
                    One(n, kind);
                }
                messages = Math.Min(600, messages + 300.0 / fps);
                bytes = Math.Min(2 << 20, bytes + (double)(1 << 20) / fps);
                for (poses += 210.0 / fps; poses >= 1; poses--) t.Relay(31 + (uint)poses % 12, 0, 1, PoseOf(frame));
                foreach (var p in t.Players) p.State.LeaderX = frame % 1000;
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, p.Name + ": the link closed in frame " + frame);
            }
            TestContext.Out.WriteLine($"{what} from the {who}, {fps} fps, lobby {(windows ? "open" : "shut")}: {n} messages, turn {t["Yuna"].Game.Turn}, opened {opened}, closed {closed}, most steps {string.Join(" ", t.Players.Select(p => p.MostSteps))}, waiting {string.Join(" ", t.Players.Select(p => p.Link.Stats().Waiting))}");
            foreach (var p in t.Players)
            {
                Assert.That(p.Mod.Running, Is.True, p.Name + ": " + p.Mod.Error);
                Assert.That(p.MostSteps, Is.LessThan(MostInAFrame), p.Name);
                Assert.That(p.Link.Stats().Waiting, Is.LessThan(200), p.Name + ": what waits does not grow");
            }
            // (A host who floods is not heard any more, and without a host nothing is shared. At 10 frames a second so much waits to be
            // read that a turn takes seconds, in Co-op rooms too: who is far behind may be taken for silent and be played for.)
            if (t["Yuna"].Game.Shared && fps == 30) Assert.That(closed, Is.GreaterThanOrEqualTo(3), "the picker came and went");
            else if (!t["Yuna"].Game.Shared && fps == 30) Assert.That(who, Is.EqualTo("host"));
            foreach (var p in t.Players) { p.Game.TurnFrames = 0; p.Acts = null; p.Idle = false; }
            int end = t.Players.Max(p => p.Game.Turn) + 3;
            foreach (var p in t.Players) p.Game.Turns = end;
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "everybody comes out of the battle", 2600, 50);
        }

        /// <summary>
        /// By the dice, as in the co-op tests, with masters who think too long, click odd things, change their mind about the fiends,
        /// drop out and leave. Nobody is caught, and games that ended the battle together played the same one.
        /// </summary>
        [Test]
        public void WhateverHappensTheFiendsPlayOnAndTheGamesStayEqual([Values(1, 3, 5, 6, 7, 8, 10, 12, 15)] int seed)
        {
            var random = new System.Random(seed);
            int count = 2 + seed % 3;
            string settings = "{\"take_turns\":" + (seed % 2 == 0 ? "true" : "false") + ",\"turn_timeout_s\":" + (seed % 5 == 0 ? 0 : 10) + "}";
            using var t = Room(count, settings, before: p => { p.Game.Turns = 40; p.Game.LoadFrames = 1 + random.Next(300); });
            Action<Player> click = p =>
            {
                var w = Picker(p);
                if (w == null || random.Next(4) > 0) return;
                if (random.Next(6) == 0) { p.Click("Act on instinct", w); return; }
                int moves = w.Items.FindIndex(x => x.Id == "moves");
                if (random.Next(3) > 0) p.Host.ClickCard(w, moves, 1 + random.Next(w.Items[moves].Cards.Count));
                var targets = Buttons(w).Skip(1).ToArray();
                if (targets.Length > 0 && random.Next(2) == 0) p.Click(targets[random.Next(targets.Length)], w);
            };
            byte pick = 0x30;
            foreach (var p in t.Players) { p.Pick = pick++; p.Acts = click; }
            t.Fill(count + 1);
            Want(t, seed % 4 == 0 && count > 2 ? new[] { "Yuna", "Wakka" } : new[] { "Yuna" });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            var left = new HashSet<string>();
            string did = "";
            for (int i = 0; i < 1000; i++)
            {
                var p = t.Players[random.Next(count)];
                if (random.Next(120) == 0) p.Frozen = p.Deaf = p.Idle = false;
                switch (random.Next(130))
                {
                    case 0: case 1: p.Frozen = !p.Frozen; did += $"{i} {p.Name} frozen {p.Frozen}\n"; break;
                    case 2: case 3: p.Deaf = !p.Deaf; did += $"{i} {p.Name} deaf {p.Deaf}\n"; break;
                    case 4: case 5: case 6: p.Idle = !p.Idle; break;
                    case 7 when random.Next(20) == 0 && !p.Frozen && p.Hud != null && left.Add(p.Name):
                        did += $"{i} {p.Name} leaves the battle\n";
                        p.Click(p.Id == t.Host ? "End the shared battle" : "Leave the shared battle", p.Hud);
                        break;
                    case 8 when random.Next(12) == 0 && p.Id != t.Host && !p.Frozen && left.Add(p.Name) | p.Text.Contains("Leave the room"):
                        did += $"{i} {p.Name} leaves the room\n";
                        p.Click("Leave the room");
                        break;
                    case 9: t.ToAll(FakeRelay.RoomUpdated(FiendMode, "{\"turn_timeout_s\":" + (5 + random.Next(20)) + "}")); break;
                    case 10: t.ToAll(FakeRelay.Body(0x93, w => { w.Write(p.Id); w.Write((byte)random.Next(4)); w.Write(1000u); }), p.Id); break;
                    case 11: t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(p.Id, p.Name) { Role = (byte)random.Next(2) })); break;
                    case 12: case 13:
                        var junk = new byte[random.Next(3) == 0 ? 13 : 86];
                        random.NextBytes(junk);
                        junk[0] = (byte)(junk.Length == 86 ? 4 : random.Next(12));
                        if (random.Next(3) > 0) BitConverter.GetBytes(First).CopyTo(junk, 1);
                        if (junk.Length == 86) { BitConverter.GetBytes((uint)random.Next(1, 40)).CopyTo(junk, 5); junk[9] = junk[10] = (byte)(0x14 + random.Next(8)); }
                        t.Relay(30, 0, 3, junk);
                        break;
                }
                t.Frame();
            }
            foreach (var p in t.Players) p.Frozen = p.Deaf = p.Idle = false;
            foreach (var p in t.Players) t.ToAll(FakeRelay.Body(0x93, w => { w.Write(p.Id); w.Write((byte)0); w.Write(0u); }), p.Id);
            t.Until(() => t.Players.All(p => !p.Game.Shared), "everybody is out of it\n" + did, 4000, 48);
            foreach (var a in t.Players)
                foreach (var b in t.Players)
                {
                    // (who dropped out had played the same battle until then: all but the last turn, which may be why they did)
                    int same = Math.Min(a.Game.Played.Count - (a.Game.Over ? 0 : 1), b.Game.Played.Count - (b.Game.Over ? 0 : 1));
                    if (a.Game.Over && b.Game.Over) Assert.That(a.Game.Played.Count, Is.EqualTo(b.Game.Played.Count), a.Name + " and " + b.Name);
                    if (same > 0) Assert.That(string.Join(" ", a.Game.Played.Take(same)), Is.EqualTo(string.Join(" ", b.Game.Played.Take(same))), $"{a.Name} and {b.Name}\n{did}{a.Log}\n{b.Log}");
                }
            foreach (var p in t.Players)
            {
                Assert.That(p.Log, Does.Not.Contain("DESYNC"), p.Name + "\n" + did);
                Assert.That(p.MostSteps, Is.LessThan(MostInAFrame), p.Name);
                Assert.That(Picker(p), Is.Null, p.Name);
                p.Game.Finish();
            }
            t.Frames(60);
            foreach (var p in t.Players) Assert.That(p.Game.Borrowed, Is.False, p.Name);
            TestContext.Out.WriteLine($"seed {seed}: {t.Players.Count(p => p.Game.Over)} of {count} to the end, most steps {t.Players.Max(p => p.MostSteps)}");
        }
    }
}
