// FFXU (lane mp-plugin-fiendmaster): Fiend Master battles of the multiplayer mod: some players command the party, others the
// fiends. The rules as plain Lua; and whole mods joined by a scripted relay, each over the made-up ffxu.battle_sync of
// MultiplayerCoopTests, whose fiends come to a menu point as API 61's do.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using MoonSharp.Interpreter;
using NUnit.Framework;
using static FFXU.Tests.MultiplayerCoopTests;

namespace FFXU.Tests
{
    public sealed class MultiplayerFiendMasterTests
    {
        private const string Id = "multiplayer";
        private const byte FiendMode = 2;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-fiends-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        /// <summary>The mod's libraries in a mod's sandbox, for a test to call into.</summary>
        private Script Libraries(string main)
        {
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(CopyMod(_dir, main));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host.Find(Id).Script;
        }

        private static string Lua(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;

        /// <summary>A Fiend Master room: Tidus (9) hosts; Yuna is 7, Wakka 12, Lulu 15.</summary>
        private Table_ Room(int count, string settings = "{}", bool join = true, Action<Player> before = null) =>
            new Table_(_dir, count, settings, join, before: before, mode: FiendMode);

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
            Assert.That(Lua(lua, "table.concat(Announce.FEATURES, ' ')"), Is.EqualTo("coop parity1 parity2 hash_no_cues fiend_seats"));
            Assert.That(Plays(), Is.EqualTo("true true false true"), "Hunt needs visible fiends, which nobody has yet");
            lua.DoString("Proto.advertise(Announce, { parity1 = true, parity2 = true, fiend_seats = false })");
            Assert.That((Lua(lua, "table.concat(Announce.FEATURES, ' ')"), Plays()), Is.EqualTo(("coop parity1 parity2", "true false false true")));
            // what FFXU has today: fiend seats, and no second parity rule
            lua.DoString("can = Proto.able{ supported = function() return { parity1 = true, parity2 = false, fiend_seats = true } end } Proto.advertise(Announce, can)");
            Assert.That((Lua(lua, "#Announce.FEATURES"), Plays()), Is.EqualTo(("0", "false false false true")));
        }

        [TestCase("nil", "Yuna does not play FFXU")]
        [TestCase("{ features = { coop = true, parity1 = true, parity2 = true }, data_hash = '\\1\\2\\255\\0' }", "Yuna's FFXU has no fiend seats")]
        [TestCase("{ features = { coop = true, parity1 = true, parity2 = true, fiend_seats = true }, data_hash = '\\9' }", "Yuna's game data is not the same as yours")]
        [TestCase("{ features = { coop = true, parity1 = true, parity2 = true, fiend_seats = true }, data_hash = '\\1\\2\\255\\0' }", "")]
        public void AMemberPlaysFiendMasterOnlyWithFiendSeatsAndTheSameData(string said, string why)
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
            Assert.That(p.Text, Does.Contain("Some of you play the party, the others the fiends. FFXU players only."));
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
        public void OnlyFfxusOwnFiendMasterRoomsCanBeJoinedFromTheList()
        {
            using var t = Room(1, join: false);
            var p = t["Tidus"];
            p.Coming.Enqueue(FakeRelay.RoomList(("BCDF", "Besaid", 4, 2, 8, false), ("GHJK", "Kilika", 2, 1, 4, false), ("LMNP", "Luca [FFXU]", 2, 1, 4, false),
                ("QRST", "Zanarkand [FFXU]", 3, 1, 4, false)));
            t.Frames(30);
            var cards = p.Window.Items.First(x => x.Id == "rooms").Cards;
            Assert.That(cards.Select(c => c.Badge + (c.Muted ? " grey" : "")), Is.EqualTo(new[] { "BCDF", "LMNP", "GHJK grey", "QRST grey" }));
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

        /// <summary>The last byte of every Pose, caps2: bit 0x10 says that this game can seat players on fiends.</summary>
        [TestCase(true, true, 0x10)]
        [TestCase(false, true, 0)]
        [TestCase(true, false, 0)]
        public void ThePoseClaimsFiendMasterOnlyWhereItCanBePlayed(bool seats, bool parity, int caps2)
        {
            using var t = new Table_(_dir, 1, join: false, mode: 4, before: p =>
            {
                (p.Game.FiendSeats, p.Game.Parity2) = (seats, parity);
                p.State.HasLeader = true;
            });
            t.Join();
            t.Frames(100);
            // Relay: type, channel, target, flags, length, then the 40 bytes: caps at 35, caps2 at 39
            var poses = t["Tidus"].Sent(0x06).Where(x => x.Substring(2, 2) == "01").Select(FakeRelay.FromHex).ToList();
            Assert.That(poses, Is.Not.Empty);
            foreach (byte[] b in poses) Assert.That((b.Length, b[11 + 35], (int)b[11 + 39]), Is.EqualTo((51, (byte)0, caps2)));
        }

        [TestCase("other data", "Battles are not shared: Yuna's game data is not the same as yours.")]
        [TestCase("no data yet", "Battles are not shared: Yuna's game has not read its battle data yet.")]
        [TestCase("a desktop player", "Battles are not shared: Cid does not play FFXU.")]
        [TestCase("no fiend seats", "Battles are not shared: Cid's FFXU has no fiend seats.")]
        public void AMemberWhoCannotPlayItIsNamedAndNothingIsShared(string what, string why)
        {
            using var t = Room(2, before: p => { if (p.Name == "Yuna" && what.Contains("data")) p.Game.DataHash = what == "other data" ? 9u : 0; });
            if (!what.Contains("data"))
            {
                t.ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(20, "Cid")));
                if (what == "no fiend seats")
                    t.Relay(20, 0, 0xF0, Bytes(w =>
                    {
                        w.Write(new byte[] { 0x46, 0x46, 0x58, 0x55, 1, 3 });
                        foreach (string name in new[] { "coop", "parity1", "parity2" }) FakeRelay.Str(w, name);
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
            Assert.That(Lua(lua, "table.concat(Fiends.masters({ host = 9, members = { " + members + " } }, " + players + "), ' ')"), Is.EqualTo(masters));
        }

        [Test]
        public void AStartMayGivePlayersMonstersAndNoOtherEmptySeat()
        {
            var lua = Libraries(WithSeats + "function try(slot, fiends) local p = Seats.plan({ 9, 7 }, 9) p[slot] = 7 return (Seats.new(p, false, fiends)) ~= nil end");
            foreach (int slot in Enumerable.Range(0x12, 13))
                Assert.That((Lua(lua, $"try({slot}, true)"), Lua(lua, $"try({slot})")), Is.EqualTo((slot >= 0x14 && slot <= 0x1B ? "true" : "false", "false")), "slot " + slot);
        }

        [Test]
        public void AFiendsTurnIsItsMastersAndNobodyElseMayCommandIt([Values(false, true)] bool takeTurns)
        {
            var lua = Libraries(WithSeats + $"s = game({{ 9, 7, 12 }}, 9, {{ 7 }}, {(takeTurns ? "true" : "false")}) function may(who, actor) return s:may(who, actor, 9) and 1 or 0 end");
            Assert.That(Lua(lua, "table.concat({ s:point(1, 0), s:point(2, 0x14), s:whose(0x14), s:point(3, 1), s:point(4, 0x1B), s:whose(0x1B) }, ' ')"), Is.EqualTo("9 7 7 12 7 7"));
            Assert.That(Lua(lua, "may(9, 0x14) .. may(7, 0x14) .. may(12, 0x14) .. may(44, 0x14)"), Is.EqualTo("0100"), "not even the host");
            Assert.That(Lua(lua, "may(9, 0) .. may(7, 0) .. may(7, 1) .. may(7, 8)"), Is.EqualTo("1000"), "and the master no character");
            Assert.That((Lua(lua, "s:holds(7)"), Lua(lua, "s:holds(44)")), Is.EqualTo(("true", "false")));
            string Told(int me, string up = "false") => Lua(lua, $"text(s:here({me}, {up}))").Replace("local", "L").Replace("remote", "r").Replace("ai", ".").Substring(36);
            Assert.That((Told(7), Told(9), Told(12), Told(44)), Is.EqualTo((". . L L L L L L L L . . .", ". . r r r r r r r r . . .", ". . r r r r r r r r . . .", ". . r r r r r r r r . . .")));
            Assert.That(Told(9, "true"), Is.EqualTo(". . r r r r r r r r . . ."), "a round's turn is about the party");
        }

        [Test]
        public void TheFiendsOfWhoIsGoneGoToAnotherMasterOrAreTheirOwn()
        {
            var lua = Libraries(WithSeats + "s = game({ 9, 7, 12, 15 }, 9, { 7, 12, 15 }, true) before = s:heir(7, 9, {}) other = s:heir(7, 9, { [12] = true }) nobody = s:heir(7, 9, { [12] = true, [15] = true }) party = s:heir(9, 9, {})");
            Assert.That(Lua(lua, "table.concat({ before, other, nobody, party }, ' ')"), Is.EqualTo("12 15 9 9"));
            Assert.That(Lua(lua, "table.concat({ s:move(7, 12) }, ' ') .. ' | ' .. text(s.owners)"), Is.EqualTo("3 0 | " + Seated("9 9 9 9 9 9 9", 9, 9, "12 12 15 12 12 15 12 12")));
            Assert.That(Lua(lua, "table.concat({ s:move(7, 12) }, ' ')"), Is.EqualTo("0 0"), "said twice it moves nothing");
            // to the host, who does not play fiends: they are nobody's, and act on their own
            Assert.That(Lua(lua, "table.concat({ s:move(12, 9) }, ' ') .. ' | ' .. text(s.owners)"), Is.EqualTo("6 6 | " + Seated("9 9 9 9 9 9 9", 9, 9, "0 0 15 0 0 15 0 0")));
            Assert.That(Lua(lua, "table.concat({ s:point(5, 0x14), s:heir(15, 9, {}) }, ' ')"), Is.EqualTo("0 9"));
            // a host who is a master gets them, and who commands the party still gets the party's
            lua.DoString("h = game({ 9, 7, 12, 15 }, 9, { 9, 7 }, false) a = h:heir(7, 9, {}) h:move(7, a) b = h:heir(12, 9, {}) h:move(12, b)");
            Assert.That(Lua(lua, "a .. ' ' .. b .. ' | ' .. text(h.owners)"), Is.EqualTo("9 9 | " + Seated("9 15 9 15 9 15 9", 9, 15, All(9))));
        }

        /// <summary>A fiend that is nobody's any more, and whose last player chose for it before they went: its turn has to come to a
        /// menu point here too, or the choice, which other games may have played already, is not used.</summary>
        [Test]
        public void AFiendWithAChoiceStillToPlayIsNotTheGamesOwnYet()
        {
            var lua = Libraries(WithSeats + "s = game({ 9, 7 }, 9, { 7 }, false) s:move(7, 9)");
            string Told(string chosen) => Lua(lua, $"text(s:here(9, false, {chosen}))").Substring(18 * 6 - 6);
            Assert.That(Lua(lua, "s:here(9, false)[0x14] .. ' ' .. s:here(9, false, { [0x15] = true })[0x14] .. ' ' .. s:here(9, false, { [0x15] = true })[0x15]"), Is.EqualTo("ai ai host"));
            Assert.That(Told("{ [0x15] = true }"), Does.Not.Contain("remote"));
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
            t.Until(() => left.All(name => t[name].Game.Over), "the others play on to the end", 6000);
            t.Same(left);
            var seat = t.Of(10).Single();
            Assert.That((seat.From, seat.Target, U32(seat.Payload, 5), U32(seat.Payload, 9)), Is.EqualTo((9u, 0xFFFFFFFFu, 7u, masters == 1 ? 9u : 12u)));
            foreach (string name in left)
                Assert.That(t[name].Said, Does.Contain(masters == 1 ? "The fiends act on their own now." : "Wakka plays Yuna's fiends now."), name);
            Assert.That(t.Of(4).Where(m => m.Payload[9] >= 0x14).Select(m => m.From).Distinct(), Is.EqualTo(masters == 1 ? new uint[0] : new[] { 12u }));
        }

        [Test]
        public void WithoutAMasterTheFiendsAreTheGamesOwnInEveryGame()
        {
            using var t = Room(3, "{\"turn_timeout_s\":0}");
            Want(t, "Yuna");
            t["Tidus"].Idle = true;
            t.Fight();
            t["Yuna"].Click("Leave the room");
            t.Until(() => t.Of(10).Count == 1, "the host gives them away", 60);
            t.Frames(10);
            foreach (string name in new[] { "Tidus", "Wakka" }) Assert.That(FiendSeats(t[name]), Is.EqualTo("ai"), name);
        }

        /// <summary>
        /// The master chose and went. One game has played the choice; the other is a turn behind and knows by then that the fiends
        /// are nobody's: it has to play the same choice, and only then are they its own.
        /// </summary>
        [Test]
        public void WhatAMasterChoseBeforeGoingIsPlayedInTheGamesBehindToo([Values(false, true)] bool takeTurns, [Values(-1, 3)] int twiceAt)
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
            Assert.That((t["Wakka"].Game.Turn, t["Wakka"].Game.Seats[0x14], t["Wakka"].Game.Seats[0x15]), Is.EqualTo((2, "host", "ai")));
            t["Wakka"].Game.TurnFrames = 0;
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the two play on to the end");
            t.Same("Tidus", "Wakka");
            Assert.That(t["Wakka"].Game.Played.Where(x => x.StartsWith("3:")), Is.EqualTo(twiceAt == 3 ? new[] { "3:20:1", "3:20:instinct" } : new[] { "3:20:1" }));
            Assert.That(FiendSeats(t["Wakka"]), Is.EqualTo("ai"));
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
    }
}
