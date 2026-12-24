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
    }
}
