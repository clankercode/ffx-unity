// FFXU (lane mp-plugin-coop): Co-op battles of the multiplayer mod. The battle channel's messages against bytes written
// here, apart from the mod's own Lua; the seat plan, the clocks and the lockstep rules as plain Lua; and whole mods joined
// by a scripted relay, each over a made-up ffxu.battle_sync (mod API 61, whose lane has not landed).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerCoopTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-coop-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { try { MultiplayerModLoads.Unload(); } finally { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } }

        internal static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>The mod's libraries in a mod's sandbox, for a test to call into.</summary>
        private Script Libraries(string main = "")
        {
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            MultiplayerModLoads.Load(host, _dir, main);
            return host.Find(Id).Script;
        }

        private static string Lua(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;

        // ---- the battle channel's messages, as another client writes them ---------------------------------------------

        private const uint Battle = 0x00070003;

        internal static byte[] Bytes(Action<BinaryWriter> write)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) write(w);
            return stream.ToArray();
        }

        /// <summary>The 13-byte message: kind, battle, A, B.</summary>
        internal static byte[] Small(byte kind, uint battle, uint a = 0, uint b = 0) =>
            Bytes(w => { w.Write(kind); w.Write(battle); w.Write(a); w.Write(b); });

        /// <summary>A command: 86 bytes, its block's first byte the actor.</summary>
        internal static byte[] Cmd(uint battle, uint turn, byte actor, byte[] block = null, int gil = 0) => Bytes(w =>
        {
            w.Write((byte)4); w.Write(battle); w.Write(turn); w.Write(actor);
            w.Write(block ?? PlainBlock(actor)); w.Write(gil);
        });

        internal static byte[] PlainBlock(byte actor) { var b = new byte[0x48]; b[0] = actor; return b; }

        /// <summary>An attack: one group, the command 0x3000 at the first monster.</summary>
        internal static byte[] AttackBlock(byte actor)
        {
            var b = PlainBlock(actor);
            b[3] = 1; b[9] = 0x30; b[0x12] = 0x10;
            return b;
        }

        /// <summary>A monster's move at the slots of <paramref name="targets"/>.</summary>
        internal static byte[] FiendBlock(byte actor, int id, uint targets)
        {
            var b = PlainBlock(actor);
            (b[3], b[8], b[9]) = (1, (byte)id, (byte)(id >> 8));
            BitConverter.GetBytes(targets).CopyTo(b, 16);
            return b;
        }

        private static DynValue Call(Script lua, string function, params DynValue[] args) =>
            lua.Call(lua.DoString("return require('lib.battle_proto')." + function), args);

        private static DynValue Decode(Script lua, byte[] payload) =>
            Call(lua, "decode", DynValue.NewString(FakeRelay.Text(payload)));

        private static void RoundTrip(Script lua, byte[] payload, string kind, params (string Field, double Value)[] fields)
        {
            var got = Decode(lua, payload).ToScalar();
            Assert.That(got.Type, Is.EqualTo(DataType.Table), kind + ": " + Decode(lua, payload));
            Assert.That(got.Table.Get("kind").String, Is.EqualTo(kind));
            Assert.That(got.Table.Get("battle").Number, Is.EqualTo((double)Battle));
            foreach (var (field, value) in fields) Assert.That(got.Table.Get(field).Number, Is.EqualTo(value), kind + "." + field);
            var again = Call(lua, "encode", got).ToScalar();
            Assert.That(again.Type, Is.EqualTo(DataType.String), kind + ": " + again);
            Assert.That(FakeRelay.Hex(again.String), Is.EqualTo(FakeRelay.Hex(payload)), kind);
        }

        [Test]
        public void BattleMessagesReadAndWriteByteForByte()
        {
            var lua = Libraries();
            RoundTrip(lua, Small(2, Battle), "ready");
            RoundTrip(lua, Small(3, Battle), "go");
            RoundTrip(lua, Small(5, Battle, 12, 0xFFFFFFFF), "hash", ("turn", 12), ("hash", 4294967295));
            RoundTrip(lua, Small(7, Battle, 1, 0x80000001), "end", ("result", 1), ("hash", 2147483649));
            RoundTrip(lua, Small(9, Battle, 8, 5), "dropped", ("reason", 8), ("detail", 5));
            RoundTrip(lua, Small(10, Battle, 9, 0xFFFFFFFE), "seat", ("from", 9), ("to", 4294967294));
            RoundTrip(lua, Cmd(Battle, 7, 4, AttackBlock(4), -250), "command", ("turn", 7), ("actor", 4), ("gil", -250));
            Assert.That(Decode(lua, Cmd(Battle, 7, 4, AttackBlock(4))).Table.Get("plain").CastToBool(), Is.False);
            // instinct: nothing in the block but the actor
            RoundTrip(lua, Cmd(Battle, 8, 0x11), "command", ("turn", 8), ("actor", 0x11));
            Assert.That(Decode(lua, Cmd(Battle, 8, 0x11)).Table.Get("plain").Boolean, Is.True);
            Assert.That(FakeRelay.Hex(lua.DoString("return require('lib.battle_proto').encode{ kind = 'command', battle = 458755, turn = 8, actor = 17, plain = true }").String),
                Is.EqualTo(FakeRelay.Hex(Cmd(Battle, 8, 0x11))), "an instinct is written from the actor alone");
            Assert.That(Decode(lua, Cmd(Battle, 8, 3, gil: 1)).Table.Get("plain").CastToBool(), Is.False, "gil is a choice");
        }

        [Test]
        public void CutLongOrImpossibleBattleMessagesAreRefusedAndNeverRaise()
        {
            var lua = Libraries();
            var good = new[] { Small(2, Battle), Small(3, Battle), Small(5, Battle, 1, 2), Small(7, Battle, 1, 2), Small(9, Battle, 1), Small(10, Battle, 9, 7), Cmd(Battle, 7, 4, AttackBlock(4)) };
            foreach (byte[] body in good)
            {
                for (int n = 0; n < body.Length; n++)
                    Assert.That(Decode(lua, body.Take(n).ToArray()).Tuple[0].IsNil(), Is.True, FakeRelay.Hex(body) + " cut at " + n);
                Assert.That(Decode(lua, body.Append((byte)0).ToArray()).Tuple[0].IsNil(), Is.True, FakeRelay.Hex(body) + " and a byte more");
            }
            byte[] With(int at, byte value) { var b = AttackBlock(4); b[at] = value; return b; }
            foreach (byte[] bad in new[]
                     {
                         Cmd(Battle, 7, 5, AttackBlock(4)), Cmd(Battle, 7, 4, With(3, 4)), Cmd(Battle, 0, 4), Cmd(Battle, 7, 0x1C), Cmd(Battle, 7, 0x12),
                         Small(7, Battle, 0), Small(7, Battle, 5), Small(5, Battle, 0, 1), Small(9, Battle, 0), Small(10, Battle, 0, 7),
                         Small(0, Battle), Small(6, Battle), Small(8, Battle), Small(200, Battle),
                     })
                Assert.That(Decode(lua, bad).Tuple[0].IsNil(), Is.True, FakeRelay.Hex(bad));
            // whatever the bytes are: an answer, never an error
            var random = new System.Random(61);
            for (int i = 0; i < 3000; i++)
            {
                var b = new byte[random.Next(3) == 0 ? 13 : random.Next(2) == 0 ? 86 : random.Next(0, 200)];
                random.NextBytes(b);
                if (b.Length > 0 && random.Next(4) > 0) b[0] = (byte)random.Next(0, 17);
                Assert.DoesNotThrow(() => Decode(lua, b), FakeRelay.Hex(b));
            }
        }

        [TestCase("{ kind = 'nonsense', battle = 1 }")]
        [TestCase("{ kind = 'ready' }")]
        [TestCase("{ kind = 'ready', battle = -1 }")]
        [TestCase("{ kind = 'hash', battle = 1, turn = 1, hash = 1.5 }")]
        [TestCase("{ kind = 'hash', battle = 1, turn = 1 }")]
        [TestCase("{ kind = 'command', battle = 1, turn = 1, actor = 4, block = 'short', gil = 0 }")]
        [TestCase("{ kind = 'command', battle = 1, turn = 1, actor = 4, block = ('\\5'):rep(72), gil = 0 }")]
        [TestCase("{ kind = 'command', battle = 1, turn = 1, actor = 4, block = '\\4' .. ('Ā'):rep(71), gil = 0 }")]
        [TestCase("{ kind = 'command', battle = 1, turn = 1, actor = 4, block = '\\4' .. ('\\0'):rep(71), gil = 1e12 }")]
        public void ABattleMessageThatDoesNotFitIsNotWritten(string message)
        {
            var got = Libraries().DoString("return require('lib.battle_proto').encode(" + message + ")");
            Assert.That(got.Tuple[0].IsNil(), Is.True);
            Assert.That(got.Tuple[1].Type, Is.EqualTo(DataType.String));
        }

        /// <summary>The desktop mod's published Starts, read where its checkout has them: this mod reads the head alone.</summary>
        [Test]
        public void TheHeadOfThePublishedStartsIsRead()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_START_VECTORS");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_START_VECTORS is unset (the desktop mod's docs/start-vectors.json)");
            var lua = Libraries();
            int cases = 0;
            foreach (var c in JObject.Parse(File.ReadAllText(path))["cases"])
            {
                var got = Decode(lua, FakeRelay.FromHex((string)c["hex"])).ToScalar();
                Assert.That(got.Type, Is.EqualTo(DataType.Table), (string)c["name"]);
                Assert.That((got.Table.Get("kind").String, got.Table.Get("battle").Number, got.Table.Get("label").Number, got.Table.Get("flags").Number),
                    Is.EqualTo(("start", (double)0x00070001, (double)0x00320001, 2.0)), (string)c["name"]);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(3));
        }

        // ---- who may share a battle: channel 0xF0's announce --------------------------------------------------------

        private const string Able = "{ parity1 = true, parity2 = true, hash_no_cues = true, fiend_seats = false, overdrives = false, data_hash = 0xFF0201 }";

        [Test]
        public void TheAnnounceSaysWhatThisGameCanAndItsData()
        {
            var lua = Libraries("Proto = require('lib.battle_proto') Announce = require('lib.ffxu_announce')");
            string Said() => FakeRelay.Hex(lua.DoString("return Announce.encode(Announce.FEATURES, Announce.DATA_HASH)").String);
            Assert.That(Said(), Is.EqualTo("46465855" + "02" + "00" + "00"), "no battle_sync: no feature, no hash");
            Assert.That(Lua(lua, "Announce.plays(1, 4)"), Is.EqualTo("false"));
            lua.DoString("Proto.advertise(Announce, " + Able + ")");
            var names = new[] { "coop2", "parity1", "parity2", "hash_no_cues" };
            Assert.That(Said(), Is.EqualTo(FakeRelay.Hex(Bytes(w =>
            {
                w.Write(new byte[] { 0x46, 0x46, 0x58, 0x55, 2, (byte)names.Length });
                foreach (string name in names) FakeRelay.Str(w, name);
                w.Write(new byte[] { 4, 1, 2, 255, 0 });
            }))));
            // Overdrives are named only when both FFXU and the mod share them, Rally never, whatever FFXU says
            lua.DoString("Proto.advertise(Announce, { parity1 = true, parity2 = true, overdrives = true, rally = true, rally_call = true })");
            Assert.That(Lua(lua, "table.concat(Announce.FEATURES, ' ')"), Is.EqualTo("coop2 parity1 parity2"));
            lua.DoString("Proto.advertise(Announce, { parity1 = true, parity2 = true, overdrives = true, rally = true, rally_call = true }, true)");
            Assert.That(Lua(lua, "table.concat(Announce.FEATURES, ' ')"), Is.EqualTo("coop2 parity1 parity2 overdrives"));
            lua.DoString("Proto.advertise(Announce, " + Able + ")");
            Assert.That(Lua(lua, "table.concat({ tostring(Announce.plays(1, 4)), tostring(Announce.plays(2, 4)), tostring(Announce.plays(3, 4)), tostring(Announce.plays(4, 4)) }, ' ')"),
                Is.EqualTo("true false false true"), "Co-op and Wander, no fiend modes");
            lua.DoString("Proto.advertise(Announce, { parity1 = true, parity2 = true })");
            Assert.That(Lua(lua, "#Announce.DATA_HASH"), Is.EqualTo("0"), "the game has not read its battle data yet");
            lua.DoString("Proto.advertise(Announce, nil)");
            Assert.That(Said(), Is.EqualTo("46465855" + "02" + "00" + "00"), "and nothing any more");
        }

        [TestCase("nil", "false")]
        [TestCase("{}", "false")]
        [TestCase("{ supported = function() return nil, 'no game' end }", "false no game")]
        [TestCase("{ supported = function() return { parity1 = true, parity2 = false } end }", "false this FFXU cannot keep two games' battles equal yet (parity2)")]
        [TestCase("{ supported = function() return " + Able + " end }", "true")]
        public void ThisGameSharesBattlesOnlyWithBothParityRules(string sync, string answer)
        {
            var lua = Libraries("Proto = require('lib.battle_proto')");
            Assert.That(lua.DoString("local can, why = Proto.able(" + sync + ") return tostring(can ~= nil) .. (why and ' ' .. why or '')").String, Is.EqualTo(answer));
        }

        [TestCase("{ features = {}, data_hash = '' }", "Yuna's FFXU cannot share battles")]
        [TestCase("{ features = { coop = true, parity1 = true, parity2 = true }, data_hash = '\\1\\2\\255\\0' }", "Yuna's FFXU is older and plays shared battles by other rules: both need the same version")]
        [TestCase("{ features = { coop2 = true, parity1 = true }, data_hash = '\\1\\2\\255\\0' }", "Yuna's FFXU cannot share battles")]
        [TestCase("{ features = { coop2 = true, parity1 = true, parity2 = true }, data_hash = '\\9' }", "Yuna's game data is not the same as yours")]
        [TestCase("{ features = { coop2 = true, parity1 = true, parity2 = true }, data_hash = '' }", "Yuna's game has not read its battle data yet")]
        [TestCase("{ features = { coop2 = true, parity1 = true, parity2 = true }, data_hash = '\\1\\2\\255\\0' }", "")]
        public void AMemberWithFfxuSharesBattlesOnlyWithTheSameVersionAndData(string said, string why)
        {
            var lua = Libraries("Proto = require('lib.battle_proto')");
            Assert.That(lua.DoString("return Proto.bars(" + Able + ", { name = 'Yuna', ffxu = " + said + " }) or ''").String, Is.EqualTo(why));
        }

        /// <summary>Two games that both know nothing of their data are not two games with the same data.</summary>
        [Test]
        public void AGameThatHasNotReadItsDataSharesNoBattles()
        {
            var lua = Libraries("Proto = require('lib.battle_proto')");
            Assert.That(lua.DoString("return Proto.bars({ parity1 = true, parity2 = true }, { name = 'Yuna', ffxu = { features = { coop2 = true, parity1 = true, parity2 = true }, data_hash = '' } })").String,
                Is.EqualTo("your game has not read its battle data yet"));
        }

        // ---- lib/seats.lua: who commands whom ------------------------------------------------------------------------

        private const string WithSeats = @"
Seats = require('lib.seats')
function text(owners) local t = {} for slot = 0, 30 do t[slot + 1] = tostring(owners[slot]) end return table.concat(t, ' ') end
function plan(players, host) local p, why = Seats.plan(players, host) return p and text(p) or 'none: ' .. why end
function game(players, host, take_turns) return assert(Seats.new(Seats.plan(players, host), take_turns)) end
";

        /// <summary>The 31 seats as text: characters, Seymour, ten aeons, two empty, eight monsters, three empty.</summary>
        private static string Row(string characters, int host, int yunas) =>
            characters + " " + host + " " + string.Join(" ", Enumerable.Repeat(yunas, 10)) + " " + string.Join(" ", Enumerable.Repeat(0, 13));

        [Test]
        public void CharactersAreDealtRoundFromTheHost()
        {
            var lua = Libraries(WithSeats);
            Assert.That(Lua(lua, "plan({ 9 }, 9)"), Is.EqualTo(Row("9 9 9 9 9 9 9", 9, 9)));
            Assert.That(Lua(lua, "plan({ 9, 7 }, 9)"), Is.EqualTo(Row("9 7 9 7 9 7 9", 9, 7)), "aeons are Yuna's player's");
            Assert.That(Lua(lua, "plan({ 9, 7, 12 }, 9)"), Is.EqualTo(Row("9 7 12 9 7 12 9", 9, 7)));
            Assert.That(Lua(lua, "plan({ 9, 7, 12, 4 }, 9)"), Is.EqualTo(Row("9 7 12 4 9 7 12", 9, 7)));
            Assert.That(Lua(lua, "plan({ 7, 12, 9, 4 }, 9)"), Is.EqualTo(Row("9 7 12 4 9 7 12", 9, 7)), "the host first wherever it stands, the others as they came");
            Assert.That(Lua(lua, "plan({ 1, 2, 3, 4, 5, 6, 7, 8 }, 1)"), Is.EqualTo(Row("1 2 3 4 5 6 7", 1, 2)), "an eighth player watches");
            Assert.That(Lua(lua, "plan({ 7, 12 }, 9)"), Does.StartWith("none: "), "a host who only watches has no battle to share");
            Assert.That(Lua(lua, "plan({}, 0)"), Does.StartWith("none: "));
        }

        [TestCase("nil")]
        [TestCase("{}")]
        [TestCase("{ [0] = 9, 9, 9, 9, 9, 9 }")]
        [TestCase("setmetatable({ [3] = -1 }, { __index = function(_, slot) return slot < 18 and 9 or 0 end })")]
        [TestCase("setmetatable({ [3] = 1.5 }, { __index = function(_, slot) return slot < 18 and 9 or 0 end })")]
        [TestCase("setmetatable({ [3] = '9' }, { __index = function(_, slot) return slot < 18 and 9 or 0 end })")]
        [TestCase("setmetatable({ [8] = 0 }, { __index = function(_, slot) return slot < 18 and 9 or 0 end })")]
        [TestCase("setmetatable({ [0x14] = 7 }, { __index = function(_, slot) return slot < 18 and 9 or 0 end })")]
        public void SeatsThisVersionCannotPlayAreRefused(string owners)
        {
            var got = Libraries(WithSeats).DoString("return Seats.new(" + owners + ", false)");
            Assert.That(got.Tuple[0].IsNil(), Is.True);
            Assert.That(got.Tuple[1].Type, Is.EqualTo(DataType.String));
            Assert.That(Lua(Libraries(WithSeats), "Seats.new(setmetatable({}, { __index = function(_, slot) return slot < 18 and 9 or 0 end }), false) ~= nil"), Is.EqualTo("true"));
        }

        [Test]
        public void WithoutTakeTurnsEveryTurnIsItsCharactersPlayers()
        {
            var lua = Libraries(WithSeats + "s = game({ 9, 7 }, 9, false)");
            Assert.That(Lua(lua, "table.concat({ s:point(1, 0), s:point(2, 1), s:point(3, 8), s:point(4, 0x14), s:point(5, 7), s:point(6, 0) }, ' ')"), Is.EqualTo("9 7 7 0 9 9"));
        }

        [Test]
        public void TakeTurnsGoesRoundThePlayersWhoeverIsUp()
        {
            var lua = Libraries(WithSeats + "s = game({ 9, 7, 12 }, 9, true)");
            // the same character over and over, a monster and an aeon between: only the party's turns count
            Assert.That(Lua(lua, "table.concat({ s:point(1, 0), s:point(2, 0), s:point(3, 0x14), s:point(4, 0), s:point(5, 8), s:point(6, 4) }, ' ')"), Is.EqualTo("9 7 0 12 9 7"));
            // a Switch comes to a second menu in the same turn: that is the next player's, as in the desktop mod
            Assert.That(Lua(lua, "table.concat({ s:point(7, 1), s:point(7, 5), s:point(8, 5) }, ' ')"), Is.EqualTo("12 9 7"));
        }

        [Test]
        public void WhoLeavesIsReplacedInPlaceAndTheRoundKeepsItsLength()
        {
            var lua = Libraries(WithSeats + "s = game({ 9, 7, 12 }, 9, true) a, b = s:point(1, 0), s:point(2, 0)");
            Assert.That(Lua(lua, "s:move(7, 9) .. ' ' .. text(s.owners)"), Is.EqualTo("12 " + Row("9 9 12 9 9 12 9", 9, 9)), "two characters and Yuna's ten aeons");
            Assert.That(Lua(lua, "table.concat({ s:point(3, 0), s:point(4, 0), s:point(5, 0), s:point(6, 0) }, ' ')"), Is.EqualTo("12 9 9 12"));
            Assert.That(Lua(lua, "s:move(7, 9) .. ' ' .. s:move(9, 9) .. ' ' .. s:move(0, 9) .. ' ' .. s:move(44, 9)"), Is.EqualTo("0 0 0 0"), "said twice, or of nobody, it moves nothing");
            // and the host's own go on to another, as after a second leave
            Assert.That(Lua(lua, "s:move(12, 9) .. ' ' .. text(s.owners)"), Is.EqualTo("2 " + Row("9 9 9 9 9 9 9", 9, 9)));
            Assert.That(Lua(lua, "#s.rotation"), Is.EqualTo("3"));
        }

        [Test]
        public void OnlyWhoMayCommandIsHeard()
        {
            var lua = Libraries(WithSeats + "a, b = game({ 9, 7, 12 }, 9, false), game({ 9, 7, 12 }, 9, true) function may(s, who, actor) return s:may(who, actor, 9) and 1 or 0 end");
            string Row_(string s, int actor) => Lua(lua, $"may({s}, 9, {actor}) .. may({s}, 7, {actor}) .. may({s}, 12, {actor}) .. may({s}, 44, {actor})");
            Assert.That((Row_("a", 0), Row_("a", 1), Row_("a", 2), Row_("a", 8), Row_("a", 7)), Is.EqualTo(("1000", "1100", "1010", "1100", "1000")), "its player, and the host for whoever does not answer");
            Assert.That((Row_("b", 0), Row_("b", 1), Row_("b", 8)), Is.EqualTo(("1110", "1110", "1110")), "any of the round, never a stranger");
            Assert.That((Row_("a", 0x14), Row_("b", 0x14), Row_("a", 0x12), Row_("a", 31)), Is.EqualTo(("1000", "1000", "0000", "0000")), "a monster is the host's to decide; an empty slot nobody's");
            lua.DoString("a:move(7, 9) b:move(7, 9)");
            Assert.That((Row_("a", 1), Row_("b", 1)), Is.EqualTo(("1000", "1010")), "who left commands nobody any more");
        }

        [Test]
        public void TheGameIsToldWhoseMenusOpenHere()
        {
            var lua = Libraries(WithSeats + "s = game({ 9, 7 }, 9, false) t = game({ 9, 7 }, 9, true)");
            string Told(string s, int me, string up = "false") => Lua(lua, $"text({s}:here({me}, {up}))").Replace("local", "L").Replace("remote", "r").Replace("ai", ".");
            string tail = " " + string.Join(" ", Enumerable.Repeat(".", 13));
            Assert.That(Told("s", 9), Is.EqualTo("L r L r L r L L r r r r r r r r r r" + tail));
            Assert.That(Told("s", 7), Is.EqualTo("r L r L r L r r L L L L L L L L L L" + tail));
            Assert.That(Told("s", 44), Is.EqualTo(string.Join(" ", Enumerable.Repeat("r", 18)) + tail), "who holds nobody only watches");
            // taking turns, no menu opens before it is known whose turn it is
            Assert.That(Told("t", 9), Is.EqualTo(string.Join(" ", Enumerable.Repeat("r", 18)) + tail));
            Assert.That(Told("t", 9, "true"), Is.EqualTo(string.Join(" ", Enumerable.Repeat("L", 18)) + tail));
        }

        /// <summary>
        /// Three games hear the same moves in the same order, each at a turn of its own, as games ahead and behind do. Once
        /// all have heard them they agree on every seat, and on whose every later turn is.
        /// </summary>
        [Test]
        public void GamesAheadAndBehindAgreeOnEverySeat([Values(1, 2, 3, 4, 5, 6, 7, 8)] int seed, [Values(false, true)] bool takeTurns)
        {
            var random = new System.Random(seed);
            int count = 2 + seed % 3;
            string players = string.Join(", ", Enumerable.Range(1, count));
            var lua = Libraries(WithSeats + $"games = {{}} for i = 1, 3 do games[i] = game({{ {players} }}, 1, {(takeTurns ? "true" : "false")}) end");
            int[] actors = Enumerable.Range(0, 60).Select(_ => random.Next(4) == 0 ? 0x14 + random.Next(3) : random.Next(18)).ToArray();
            var moves = Enumerable.Range(2, count - 1).OrderBy(_ => random.Next()).Take(random.Next(1, count)).ToList();
            var whose = new string[3][];
            for (int g = 0; g < 3; g++)
            {
                int heard = 0;
                whose[g] = new string[60];
                var at = moves.Select(_ => random.Next(1, 30)).OrderBy(x => x).ToArray();
                for (int turn = 1; turn <= 60; turn++)
                {
                    for (; heard < moves.Count && at[heard] <= turn; heard++) lua.DoString($"games[{g + 1}]:move({moves[heard]}, 1)");
                    whose[g][turn - 1] = Lua(lua, $"games[{g + 1}]:point({turn}, {actors[turn - 1]})");
                }
            }
            for (int g = 1; g < 3; g++)
            {
                Assert.That(Lua(lua, $"text(games[{g + 1}].owners)"), Is.EqualTo(Lua(lua, "text(games[1].owners)")));
                Assert.That(whose[g].Skip(30), Is.EqualTo(whose[0].Skip(30)));
            }
            foreach (int gone in moves) Assert.That(whose[0].Skip(30), Does.Not.Contain(gone.ToString()));
        }

        // ---- lib/turns.lua: the clocks, on the test's own time -------------------------------------------------------

        [Test]
        public void TheBattlesTimeStandsStillForALateLinkButNotForGood()
        {
            var lua = Libraries("Turns = require('lib.turns') c = Turns.clock() now = 0 " +
                "function run(ms, held, late) for _ = 1, ms / 100 do now = now + 100 c:tick(now, held, late or {}) end return c.ms end c:tick(0, false, {})");
            Assert.That(Lua(lua, "run(1000)"), Is.EqualTo("1000"));
            Assert.That(Lua(lua, "run(5000, true)"), Is.EqualTo("1000"), "held: the host is changing, or our own link is down");
            Assert.That(Lua(lua, "run(60000, false, { 7 })"), Is.EqualTo("1000"), "a late link stops it for a minute");
            Assert.That(Lua(lua, "run(1000, false, { 7 })"), Is.EqualTo("2000"), "and no longer");
            Assert.That(Lua(lua, "run(1000, false, { 7, 9 })"), Is.EqualTo("2000"), "another player has a minute of their own");
            Assert.That(Lua(lua, "run(240000)"), Is.EqualTo("242000"));
            Assert.That(Lua(lua, "run(1000, false, { 7 })"), Is.EqualTo("242000"), "five minutes later there is a new one");
            lua.DoString("now = now + 60000 c:tick(now, false, {})");
            Assert.That(Lua(lua, "c.ms"), Is.EqualTo("242500"), "our own stall is nobody's lateness");
        }

        [Test]
        public void ATurnsTimeRunsOutOnceForEachTurnAndActor()
        {
            var lua = Libraries("Turns = require('lib.turns') t = Turns.timer(45000) function due(ms) local turn, actor = t:due(ms) return turn and turn .. ' ' .. actor or 'no' end");
            Assert.That((Lua(lua, "t:left(0)"), Lua(lua, "due(0)")), Is.EqualTo(("nil", "no")), "no menu, no time");
            lua.DoString("t:open(3, 1, 1000)");
            Assert.That((Lua(lua, "t:left(11000)"), Lua(lua, "due(45999)")), Is.EqualTo(("35000", "no")));
            lua.DoString("t:open(3, 1, 20000)");
            Assert.That(Lua(lua, "t:left(21000)"), Is.EqualTo("25000"), "the same menu again starts nothing anew");
            Assert.That((Lua(lua, "due(46000)"), Lua(lua, "due(46000)")), Is.EqualTo(("3 1", "no")));
            lua.DoString("t:open(3, 1, 47000)");
            Assert.That(Lua(lua, "due(200000)"), Is.EqualTo("no"), "never twice for one turn and actor");
            lua.DoString("t:open(3, 5, 47000)");
            Assert.That(Lua(lua, "due(92000)"), Is.EqualTo("3 5"), "a Switch brings another actor, with a time of their own");
            lua.DoString("t:next(4) t:open(4, 1, 100000) t:chosen(2)");
            Assert.That(Lua(lua, "t:left(100000)"), Is.EqualTo("45000"), "another actor's command stops nothing");
            lua.DoString("t:chosen(1)");
            Assert.That(Lua(lua, "due(900000)"), Is.EqualTo("no"));
            lua.DoString("t:open(5, 1, 0) t:next(6)");
            Assert.That(Lua(lua, "due(900000)"), Is.EqualTo("no"), "a turn that is over has no menu");
            lua.DoString("t = Turns.timer(0) t:open(1, 1, 0)");
            Assert.That((Lua(lua, "t:left(1e9)"), Lua(lua, "due(1e9)")), Is.EqualTo(("nil", "no")), "0: no limit");
        }

        [Test]
        public void HashesAreComparedWhicheverGameIsAhead()
        {
            var lua = Libraries("Turns = require('lib.turns') l = Turns.ledger() function split() return l.split and l.split.turn .. ' ' .. l.split.id or 'none' end");
            lua.DoString("l:mine(1, 11) a = l:theirs(7, 1, 11) l:theirs(7, 2, 22) b = l:mine(2, 22)");
            Assert.That((Lua(lua, "a"), Lua(lua, "b"), Lua(lua, "l.compared .. ' ' .. l.equal"), Lua(lua, "split()")), Is.EqualTo(("false", "false", "2 2", "none")));
            lua.DoString("l:theirs(9, 5, 1) l:mine(3, 0) l:mine(4, 0) a = l:mine(5, 2)");
            Assert.That((Lua(lua, "a"), Lua(lua, "split()")), Is.EqualTo(("true", "5 9")));
            Assert.That((Lua(lua, "l:theirs(7, 4, 1)"), Lua(lua, "split()"), Lua(lua, "l:theirs(7, 5, 1)")), Is.EqualTo(("true", "4 7", "false")), "an earlier split is news, a later one is not");
            lua.DoString("for turn = 6, 3000 do l:mine(turn, 0) end for turn = 3001, 9000 do l:theirs(7, turn, 0) end");
            Assert.That(Lua(lua, "(function() local n = 0 for _ in pairs(l.own) do n = n + 1 end for _ in pairs(l.early[7]) do n = n + 1 end return n end)()"),
                Is.EqualTo("2048"), "what is kept is bounded, whatever is sent");
        }

        // ---- whole mods, joined by a relay, each over a made-up game ------------------------------------------------

        private const byte CoopMode = 1;
        /// <summary>An FFXU that has no shared battles.</summary>
        private const string Without = "ffxu = setmetatable({ battle_sync = false }, { __index = ffxu })\n";

        /// <summary>Puts a made-up ffxu.battle_sync under the mod: every call goes to the test's own SIM.</summary>
        private const string Prelude = @"
local calls = {}
for _, name in ipairs{ 'supported', 'acquire', 'release', 'arm', 'set_seats', 'start_message', 'read_start', 'apply_start', 'go', 'command', 'plain', 'fiend', 'fiend_command', 'poll', 'status', 'abort', 'bring_in', 'party', 'cheer', 'duel_supported' } do
  calls[name] = function(...) return SIM(name, ...) end
end
-- (ffxu.overdrive_sync is the test's OD, asked for only where the made-up FFXU says that it shares Overdrives)
local scores = setmetatable({}, { __index = function(_, name) return OD[name] end })
ffxu = setmetatable({ battle_sync = calls, overdrive_sync = scores }, { __index = ffxu })
local battle_lib = require('lib.battle')
local made = battle_lib.new
battle_lib.new = function(o)
  local b = made(o)
  function LONG() return b.long end
  function ASIDES() return b.asides end
  function ALIKE() return b.now and b.now.alike end
  function WIDE() return b.od and b.od.wide end
  function ROOM() return b.room end
  return b
end
";

        /// <summary>
        /// A game as ffxu.battle_sync shows one, by the rules of API 61 (lane B611): a battle is a row of turns whose hash
        /// hangs on every command, so two games stay equal exactly as long as they play the same.
        /// </summary>
        internal sealed class Game
        {
            public static readonly int[] Order = { 0, 1, 0x14, 2, 0, 1, 4, 0x15, 5 };
            /// <summary>What each call costs the mod's budget there.</summary>
            private static readonly Dictionary<string, int> Costs = new Dictionary<string, int>
            {
                ["supported"] = 16, ["acquire"] = 8, ["release"] = 8, ["arm"] = 32, ["set_seats"] = 32, ["start_message"] = 64, ["read_start"] = 64,
                ["apply_start"] = 64, ["go"] = 8, ["command"] = 16, ["plain"] = 16, ["fiend"] = 64, ["fiend_command"] = 64, ["poll"] = 8, ["status"] = 32, ["abort"] = 16, ["bring_in"] = 16, ["party"] = 32, ["cheer"] = 8, ["duel_supported"] = 8,
            };
            private const string NotHeld = "this mod does not hold the shared battle", None = "no shared battle runs";
            /// <summary>This FFXU shares Overdrives too (API 64), and they are here: a command <see cref="Overdrive"/> opens a
            /// mini-game, the battle waits for its result, and that counts for the hash.</summary>
            public MultiplayerOverdriveTests.Native Scores;
            /// <summary>An FFXU as there is none yet: members may come later, by this plan (slot, character, turn), and cry out.</summary>
            public int[][] Plan;
            /// <summary>(and with a plan: they may cry out)</summary>
            public bool Cry = true;
            public readonly List<string> Came = new List<string>();
            public const byte Overdrive = 0x77;
            private int _dealt;
            public Script Lua;
            public ModBudget Budget;
            /// <summary>FFXU's own word to the player: with every fault, whatever the mod says.</summary>
            public Action<string> Notice;
            public bool Parity2 = true, Allowed = true, NoCues = true, FiendSeats = true;
            /// <summary>0: the game has not read its battle data yet.</summary>
            public uint DataHash = 0xFF0201;
            /// <summary>It can fight duels, as FFXU's can: the Poses say so. (None is fought here: that is MultiplayerDuelFightTests.)</summary>
            public bool Duels = true;
            /// <summary>Why the game takes no battle now; why it cannot read a Start, or play one by its rules.</summary>
            public string Busy, Unreadable, Unplayable;
            /// <summary>The rules it reads out of a Start, whatever stands at the byte where the made-up one here has them: in a real
            /// Start they come behind the save block, and that byte is a random one.</summary>
            public byte? RulesRead;
            public int LoadFrames = 3, Turns = 12, StartSize = 426;
            /// <summary>How many frames a turn takes to play out before the next one is counted (0: none, for the tests that
            /// are about the order alone). In the real game it is seconds.</summary>
            public int TurnFrames;
            private int _playing;
            /// <summary>Nudges the hash at this turn: the games are not the same from there.</summary>
            public int SplitAt = -1;
            /// <summary>This turn's actor comes to a second menu point in it, as after a Switch out and in again.</summary>
            public int TwiceAt = -1;
            /// <summary>In this turn a Switch brings another actor, who comes to a menu point of their own in it.</summary>
            public int SwitchAt = -1, SwitchTo = 5;
            private bool _switched;
            /// <summary>How its battles end. A Game Over leaves no save to compare, and its end says so.</summary>
            public string Ends = "victory";
            public bool GameOver;
            /// <summary>Of the save the battle left: another number than the turns' hash, and the same in games that played the same.</summary>
            public uint SaveHash => GameOver ? 0 : Hash ^ 0x5AFE5AFE;

            /// <summary>One move of a fiend: its choices are bits, one for every slot it would hit.</summary>
            public sealed class Move
            {
                public int Id, Mp;
                public string Name, Scope = "one";
                public bool Usable = true;
                public uint[] Targets;
            }

            /// <summary>What a fiend can do, by its slot; null: no monster fights there.</summary>
            public Func<int, Move[]> Moves = actor => new[]
            {
                new Move { Id = 0x4001, Name = "Bite", Targets = new[] { 1u, 2u, 4u } },
                new Move { Id = 0x4002, Name = "Fira", Mp = 8, Scope = "side", Targets = new[] { 7u } },
                new Move { Id = 0x6003, Name = "Guard", Scope = "self", Targets = new[] { 1u << actor } },
                new Move { Id = 0x4004, Name = "Roar", Scope = "none", Targets = new[] { 0u } },
                new Move { Id = 0x4005, Name = "Drain", Mp = 99, Usable = false, Targets = new[] { 1u } },
                new Move { Id = 0x4006, Name = "Breath", Mp = 4, Scope = "group", Targets = new[] { 3u, 4u } },
            };

            /// <summary>bs.fiend knows of nothing that any fiend here could do.</summary>
            public bool Mum;

            public string Role, Aborted;
            public uint Rules;
            public bool Held, Going, Loaded, InBattle, Shared, Borrowed, Over;
            public uint Battle, Hash;
            public int Turn;
            public string[] Seats = Enumerable.Repeat("ai", 31).ToArray();
            /// <summary>The menu that is open for this player, or -1; and the actor the battle waits for, or -1.</summary>
            public int Menu = -1, Waits = -1;
            public readonly List<string> Calls = new List<string>(), Played = new List<string>();
            public readonly List<uint> Hashes = new List<uint>();
            private readonly Queue<Dictionary<string, object>> _events = new Queue<Dictionary<string, object>>();
            private readonly List<(uint Turn, int Actor, uint Point, string Block, int Gil)> _given = new List<(uint, int, uint, string, int)>();
            /// <summary>How many of an actor's menu points in a turn have their command, whoever gave it.</summary>
            private readonly Dictionary<(uint, int), uint> _count = new Dictionary<(uint, int), uint>();
            private uint _point, _lent;
            private string _asked;
            private int _loading, _tries;
            private bool _seated;

            private void Tell(string kind, params (string, object)[] more) => Tell(Battle, kind, more);
            private void Tell(uint battle, string kind, params (string, object)[] more)
            {
                var e = new Dictionary<string, object> { ["kind"] = kind, ["battle"] = (double)battle };
                foreach (var (key, value) in more) e[key] = value;
                _events.Enqueue(e);
            }

            /// <summary>A key of a table that begins at 0: Table.Get(int) looks from 1 on only.</summary>
            private static DynValue Slot(int i) => DynValue.NewNumber(i);
            private static DynValue Yes => DynValue.True;
            private static DynValue No(string why) => DynValue.NewTuple(DynValue.False, DynValue.NewString(why));
            private static DynValue Nil(string why) => DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));

            /// <summary>The table with these keys and no other: the real calls raise an error for one they do not know.</summary>
            private static Table Only(DynValue v, string call, params string[] keys)
            {
                foreach (var pair in v.Table.Pairs)
                    if (pair.Key.Type != DataType.String || !keys.Contains(pair.Key.String)) throw new ScriptRuntimeException("ffxu.battle_sync." + call + ": takes " + string.Join(", ", keys));
                return v.Table;
            }

            public DynValue Call(ScriptExecutionContext _, CallbackArguments a)
            {
                string name = a[0].String;
                Budget.Charge(Costs[name] + (a.Count > 1 && a[1].Type == DataType.String ? a[1].String.Length / 16 : 0));
                if (name != "poll" && name != "status" && name != "duel_supported") Calls.Add(name);
                switch (name)
                {
                    // these four ask nobody whose the battle is
                    case "supported":
                        var t = new Table(Lua);
                        t["parity1"] = true; t["parity2"] = Parity2; t["hash_no_cues"] = NoCues; t["fiend_seats"] = FiendSeats; t["overdrives"] = Scores != null;
                        if (Plan != null) (t["rally"], t["rally_call"]) = (true, Cry);
                        if (DataHash != 0) t["data_hash"] = (double)DataHash;
                        return DynValue.NewTable(t);
                    case "duel_supported": return Duels && Parity2 ? Yes : No("this game cannot play duels");
                    case "status":
                        var now = new Table(Lua);
                        if (Held) now["owner"] = Id;
                        if (Role != null) now["role"] = Role;
                        now["battle"] = (double)Battle; now["turn"] = (double)Turn; now["borrowed"] = Borrowed;
                        return DynValue.NewTable(now);
                    // these two answer with a value: a refusal is nil
                    case "fiend": case "fiend_command":
                        if (!Allowed || !Held) return Nil(Allowed ? NotHeld : "network mods are off");
                        int actor = (int)a[1].Number;
                        var moves = IsFiend(actor) && InBattle ? Moves(actor) : null;
                        return moves == null ? Nil("no monster fights in that slot") : name == "fiend" ? Fiend(actor, Mum ? new Move[0] : moves) : FiendCommand(actor, moves, (int)a[2].Number, a.Count > 3 ? a[3] : DynValue.Nil);
                    case "read_start": return Unreadable != null ? Nil(Unreadable) : Read(a[1].String);
                    case "poll":
                        var list = new Table(Lua);
                        for (int n = 1; Held && n <= (int)a[1].Number && _events.Count > 0; n++)
                        {
                            Budget.Charge(8);
                            var e = new Table(Lua);
                            foreach (var pair in _events.Dequeue())
                                e[pair.Key] = pair.Value is int gil && pair.Key == "spoils" ? new Table(Lua) { ["gil"] = gil } : pair.Value;
                            list[n] = e;
                        }
                        return DynValue.NewTable(list);
                }
                if (!Allowed) return No("network mods are off");
                if (name == "acquire") { Held = true; return Yes; }
                if (!Held) return No(NotHeld);
                switch (name)
                {
                    case "bring_in": Came.Add(Turn + ": " + a[1].Number + "/" + a[2].Number); return Yes;
                    case "cheer": Came.Add(Turn + ": cheer " + a[1].Number + " " + a[2].Number); return Yes;
                    case "party":
                        var there = new Table(Lua);
                        there.Append(DynValue.NewTable(new Table(Lua) { ["slot"] = 0, ["cheer"] = 1, ["exists"] = true, ["in_battle"] = true, ["ko"] = false, ["escaped"] = false }));
                        return DynValue.NewTable(there);
                    case "release": LetGo(); return Yes;
                    case "arm":
                        if (a.Count < 2 || a[1].IsNil()) { End("the mod let it go"); return Yes; }
                        uint rules = a.Count > 2 && !a[2].IsNil() ? (uint)a[2].Number : 0;
                        if (Shared || _asked != null) return No("a shared battle runs");
                        if ((rules & ~131u) != 0) return No("this game does not play by the rules");
                        (Role, Rules) = (a[1].String, rules);
                        return Yes;
                    case "set_seats":
                        if (Role == null) return No("nothing is armed");
                        for (int i = 0; i < 31; i++) 
                        {
                            var word = a[1].Table.Get(Slot(i));
                            if (!word.IsNil() && !Words.Contains(word.String)) throw new ScriptRuntimeException("ffxu.battle_sync.set_seats: a seat must be \"local\", \"remote\", \"ai\" or \"host\"");
                            Seats[i] = word.IsNil() ? "ai" : word.String;
                        }
                        return DynValue.NewBoolean(_seated = true);
                    case "start_message": return Start(Only(a[1], name, "battle", "flags", "seats"));
                    case "apply_start":
                        if (Role != "guest") return No("only a guest applies a start");
                        if (Shared || _asked != null) return No("a shared battle runs");
                        if (!_seated) return No("say who plays whom first (set_seats)");
                        if (Unplayable != null) return No(Unplayable);
                        (_asked, _tries, Going, Battle) = (a[1].String, 0, false, (uint)Read(a[1].String).Table.Get("battle").Number);
                        return Yes;
                    case "go":
                        if (!Shared && _asked == null) return No(None);
                        if ((uint)a[1].Number != Battle) return No("another battle is shared");
                        if (Going) return No("it was let go already");
                        return DynValue.NewBoolean(Going = true);
                    case "command": return Give((uint)a[1].Number, (int)a[2].Number, a[3].String, a.Count > 4 ? (int)a[4].Number : 0, a.Count > 5 ? a[5] : DynValue.Nil);
                    case "plain": return Give((uint)a[1].Number, (int)a[2].Number, null, 0, a.Count > 3 ? a[3] : DynValue.Nil);
                    case "abort":
                        if (!Shared && _asked == null) return No(None);
                        Alone(a[1].String);
                        return Yes;
                }
                throw new ScriptRuntimeException("no call " + name);
            }

            private static readonly string[] Words = { "local", "remote", "ai", "host" };
            private static bool IsFiend(int slot) => slot >= 0x14 && slot <= 0x1B;

            private DynValue Slots(uint bits)
            {
                var t = new Table(Lua);
                for (int i = 0, n = 0; i < 28; i++) if ((bits >> i & 1) != 0) { t.Set(++n, DynValue.NewNumber(i)); Budget.Charge(1); }
                return DynValue.NewTable(t);
            }

            private DynValue Fiend(int actor, Move[] moves)
            {
                var list = new Table(Lua);
                foreach (var move in moves)
                {
                    var choices = new Table(Lua);
                    foreach (uint bits in move.Targets) choices.Append(Slots(bits));
                    list.Append(DynValue.NewTable(new Table(Lua) { ["id"] = move.Id, ["name"] = move.Name, ["mp"] = move.Mp, ["usable"] = move.Usable, ["scope"] = move.Scope, ["targets"] = choices }));
                }
                var reach = Slots(moves.Where(x => x.Usable).SelectMany(x => x.Targets).Aggregate(0u, (all, bits) => all | bits));
                return DynValue.NewTable(new Table(Lua) { ["actor"] = actor, ["moves"] = list, ["targets"] = reach });
            }

            private static DynValue FiendCommand(int actor, Move[] moves, int id, DynValue at)
            {
                uint targets = at.IsNil() ? 0 : at.Type == DataType.Number ? 1u << (int)at.Number : at.Table.Values.Aggregate(0u, (all, slot) => all | 1u << (int)slot.Number);
                var move = moves.FirstOrDefault(x => x.Id == id);
                if (move == null) return Nil("the monster has no move 0x" + id.ToString("x4"));
                if (!move.Usable) return Nil("the move cannot be used now");
                bool one = targets != 0 && (targets & (targets - 1)) == 0;
                int found = Array.FindIndex(move.Targets, bits => bits == targets || one && (bits & targets) != 0 || targets == 0 && move.Targets.Length == 1);
                if (found < 0) return Nil(targets == 0 ? "the move needs a target" : "the move cannot be given those targets");
                return DynValue.NewString(FakeRelay.Text(FiendBlock((byte)actor, id, move.Targets[found])));
            }

            /// <summary>What a monster's command must look like, whoever sent it: refused at once.</summary>
            private static string BadFiendCommand(string block)
            {
                if (block[3] > 3) return "the command has too many entries";
                for (int k = 0, at = 8; k < block[3]; k++, at += 16)
                {
                    int id = block[at] | block[at + 1] << 8;
                    if (!(id >= 0x3000 && id < 0x3140 || id >= 0x4000 && id < 0x412C || id >= 0x6000 && id < 0x60F7)) return "the actor has no command";
                    if ((block[at + 2] | block[at + 3] << 8) is int picked && picked != 0 && picked != 0xFF) return "nobody can pick that";
                    if ((Bits(block, at + 8) & ~0x0FF3FFFFu) != 0) return "a target is no actor";
                }
                return null;
            }

            private static uint Bits(string block, int at) => (uint)(block[at] | block[at + 1] << 8 | block[at + 2] << 16 | block[at + 3] << 24);

            /// <summary>Is it one the monster could be given now? Looked at when its menu point comes, in every game alike.</summary>
            private bool Fits(int actor, string block) => block.Skip(1).All(c => c == '\0')
                || block[3] == 1 && Moves(actor)?.Any(x => x.Usable && x.Id == (block[8] | block[9] << 8) && x.Targets.Contains(Bits(block, 16))) == true;

            private void Fresh(bool shared, uint battle)
            {
                (InBattle, Over, Loaded, Shared, Turn, Hash, _loading, Battle) = (true, false, false, shared, 0, 0x811C9DC5, LoadFrames, battle);
                (Menu, Waits, Aborted) = (-1, -1, null);
                _given.Clear();
                _count.Clear();
                Scores?.Battle();
            }

            /// <summary>The host's player walks into a battle.</summary>
            public void Encounter()
            {
                Going = false;
                Fresh(Role == "host", 0);
                if (Shared) Tell("starting", ("label", 50.0), ("rules", (double)Rules)); else Aborted = "never shared";
            }

            private DynValue Start(Table plan)
            {
                if (Role != "host" || !Shared) return Nil("no battle waits to be shared");
                Battle = (uint)plan.Get("battle").Number;
                byte[] body = Bytes(w =>
                {
                    w.Write((byte)1); w.Write(Battle); w.Write(50u); w.Write((byte)((int)plan.Get("flags").Number | (Plan != null ? 64 : 0))); w.Write((byte)(Rules | (Plan != null && Cry ? 4u : 0)));
                    for (int i = 0; i < 31; i++) w.Write((uint)plan.Get("seats").Table.Get(Slot(i)).Number);
                    w.Write(new byte[StartSize - 11 - 124]);
                });
                return DynValue.NewString(FakeRelay.Text(body));
            }

            private DynValue Read(string body)
            {
                var r = new BinaryReader(new MemoryStream(body.Select(c => (byte)c).ToArray()));
                var t = new Table(Lua);
                r.ReadByte();
                t["battle"] = (double)r.ReadUInt32(); t["label"] = (double)r.ReadUInt32(); t["flags"] = (double)r.ReadByte(); t["rules"] = (double)r.ReadByte();
                if (RulesRead != null) t["rules"] = (double)RulesRead.Value;
                t["playable"] = Unplayable == null;
                if (Unplayable != null) t["why"] = Unplayable;
                var seats = new Table(Lua);
                for (int i = 0; i < 31; i++) seats.Set(Slot(i), DynValue.NewNumber(r.ReadUInt32()));
                t["seats"] = seats;
                if (Plan != null)
                {
                    var late = new Table(Lua);
                    foreach (int[] m in Plan) late.Append(DynValue.NewTable(new Table(Lua) { ["slot"] = m[0], ["chr"] = m[1], ["arrive"] = m[2] }));
                    var front = new Table(Lua);
                    foreach (int chr in new[] { 0, 1, 2 }) front.Append(DynValue.NewNumber(chr));
                    t["front"] = front; t["late"] = late;
                }
                return DynValue.NewTable(t);
            }

            /// <summary>The game refuses so many instincts; and why it refuses the player's own commands.</summary>
            public int NoPlain;
            public string NoCommand;

            /// <summary>Happens just before the next command reaches the game.</summary>
            public Action Late;

            private DynValue Give(uint turn, int actor, string block, int gil, DynValue options)
            {
                var late = Late;
                Late = null;
                late?.Invoke();
                bool own = !options.IsNil() && Only(options, "command", "own", "point").Get("own").CastToBool();
                uint point = !options.IsNil() && options.Table.Get("point") is { Type: DataType.Number } p ? (uint)p.Number : 0;
                if (!Shared) return No(None);
                if (block == null && NoPlain > 0) { NoPlain--; return No("the game refused the command"); }
                if (block != null && own && NoCommand != null) return No(NoCommand);
                if (gil < 0) return No("the gil is out of range");
                if (block != null && IsFiend(actor) && BadFiendCommand(block) is { } bad) return No(bad);
                if (Seats[actor] == "ai") return No("the actor has no other player");
                if (Seats[actor] == "local" != own) return No(own ? "the actor is not this player's" : "the actor is this player's");
                if (turn == 0 || turn > Turn + 64) return No("the turn is too far ahead");
                if (turn < Turn) return No("that turn is over");
                _count.TryGetValue((turn, actor), out uint given);
                if (point == 0) point = given + 1;
                if (point <= given) return No("that menu point has its command");
                if (point > given + 1) return No("the menu point before it has no command yet");
                _count[(turn, actor)] = point;
                _given.Add((turn, actor, point, block ?? (char)actor + new string('\0', 71), gil));
                return Yes;
            }

            /// <summary>The battle is shared no more and goes on alone; the role and the seats stay for the next one.</summary>
            public void Alone(string why)
            {
                if (!Shared && _asked == null) return;
                (Aborted, Shared, _asked, Menu, Waits) = (why, false, null, -1, -1);
                _given.Clear();
                Tell("fault", ("why", why));
                Notice?.Invoke("You play this battle alone now: " + why);
                Battle = 0;
            }

            /// <summary>Nothing is shared any more, until the mod arms anew.</summary>
            public void End(string why)
            {
                Alone(why);
                (Role, _seated) = (null, false);
                Seats = Enumerable.Repeat("ai", 31).ToArray();
            }

            /// <summary>The mod holds the battle no more, and hears nothing of it: what FFXU does when the player forbids network mods.</summary>
            public void LetGo()
            {
                End("the mod let it go");
                _events.Clear();
                Held = false;
            }

            /// <summary>The player loads a save or goes to the title: the battle is left, and a guest's own save is back at once.</summary>
            public void Leave()
            {
                Tell("ended", ("result", "aborted"), ("turn", (double)Turn), ("hash", (double)Hash), ("save_hash", 0.0));
                (Shared, Battle, Menu, Waits, Aborted) = (false, 0, -1, -1, "left");
                Finish();
            }

            /// <summary>A battle that goes on alone is over.</summary>
            public void Finish()
            {
                InBattle = false;
                Scores?.Over();
                if (Borrowed) { Borrowed = false; Tell(_lent, "restored", ("exit", "abort"), ("spoils", 0)); }
            }

            private static string Instinct(int actor) => (char)actor + new string('\0', 71);

            private void Play(int actor, string block, int gil)
            {
                foreach (char c in Turn + ":" + actor + ":" + block + ":" + gil) Hash = unchecked((Hash ^ c) * 0x01000193);
                Played.Add(Turn + ":" + actor + ":" + (block.Skip(1).All(c => c == '\0') ? "instinct" : ((int)block[8]).ToString("x")));
                Menu = Waits = -1;
                if (Scores != null && block[8] == Overdrive && actor is 0 or 2 or 4 or 5) Scores.Open(actor);
            }

            /// <summary>The player picks something in the open menu.</summary>
            /// <remarks><c>late</c>: after FFXU has looked at the game in this frame. It learns of the choice in the next one,
            /// and takes a command for the same menu point until then, which the game does not use.</remarks>
            public void Choose(byte what = 0x30, bool late = false)
            {
                Assert.That(Menu, Is.GreaterThanOrEqualTo(0), "no menu is open");
                int actor = Menu;
                byte[] block = AttackBlock((byte)actor);
                block[8] = what;
                if (late) _unseen = ((uint)Turn, actor); else Chosen((uint)Turn, actor);
                Tell("local", ("turn", (double)Turn), ("actor", (double)actor), ("point", (double)_point), ("block", FakeRelay.Text(block)), ("gil", 0.0));
                Play(actor, FakeRelay.Text(block), 0);
            }

            private (uint Turn, int Actor)? _unseen;
            private void Chosen(uint turn, int actor)
            {
                _count.TryGetValue((turn, actor), out uint given);
                _count[(turn, actor)] = given + 1;
            }

            /// <summary>The battle comes to an actor's menu point.</summary>
            private void Point(int actor)
            {
                Waits = actor;
                Tell("menu", ("turn", (double)Turn), ("actor", (double)actor), ("point", (double)++_point), ("seat", Seats[actor]));
            }

            public void Tick()
            {
                if (_unseen is { } seen) Chosen(seen.Turn, seen.Actor);
                _unseen = null;
                if (_asked != null)
                {
                    // it is tried for twelve seconds, at sixty updates each
                    if (Busy != null) { if (++_tries > 750) Alone("the battle could not start in time: " + Busy); return; }
                    string body = _asked;
                    _asked = null;
                    (Borrowed, _lent) = (true, Battle);
                    Fresh(true, Battle);
                    Tell("starting", ("label", 50.0), ("rules", Read(body).Table.Get("rules").Number));
                    return;
                }
                if (!Shared) return;
                if (!Loaded)
                {
                    // the host's waits for its Start to be made, a guest's is there with it
                    if (Battle == 0 || --_loading > 0) return;
                    Loaded = true;
                    Tell("loaded");
                    return;
                }
                if (!Going) return;
                if (Scores != null)
                {
                    for (; _dealt < Scores.Dealt.Count; _dealt++)
                        foreach (char c in Scores.Dealt[_dealt].Chr + ":" + Scores.Dealt[_dealt].Result) Hash = unchecked((Hash ^ c) * 0x01000193);
                    if (Scores.Up >= 0) return;
                }
                if (Turn == 0 && Waits < 0) Tell("began");
                if (Waits < 0)
                {
                    if (Turn == TwiceAt && _point == 1) { Point(Order[(Turn - 1) % Order.Length]); return; }
                    if (Turn == SwitchAt && !_switched) { (_switched, _point) = (true, 0); Point(SwitchTo); return; }
                    if (--_playing > 0) return;
                    _playing = TurnFrames;
                    if (Turn == Turns)
                    {
                        Tell("ended", ("result", Ends), ("turn", (double)Turn), ("hash", (double)Hash), ("save_hash", (double)SaveHash));
                        (Shared, InBattle, Over, Battle) = (false, false, true, 0);
                        Scores?.Over();
                        if (Borrowed) { Borrowed = false; Tell(_lent, "restored", ("exit", "win"), ("spoils", 250)); }
                        return;
                    }
                    Turn++;
                    (_point, _switched) = (0, false);
                    int next = Order[(Turn - 1) % Order.Length];
                    if (Turn == SplitAt) Hash ^= 1;
                    Hashes.Add(Hash);
                    Tell("turn", ("turn", (double)Turn), ("actor", (double)next), ("hash", (double)Hash));
                    if (next >= 0x14 && Seats[next] == "ai") { Play(next, Instinct(next), 0); return; }
                    Point(next);
                }
                int at = _given.FindIndex(g => g.Turn == Turn && g.Actor == Waits && g.Point == _point);
                if (at >= 0)
                {
                    var g = _given[at];
                    _given.RemoveAt(at);
                    if (IsFiend(Waits) && !Fits(Waits, g.Block))
                    {
                        Tell("unfit", ("turn", (double)Turn), ("actor", (double)Waits), ("point", (double)_point), ("why", "the actor does not have it now"));
                        g.Block = Instinct(Waits);
                    }
                    Play(g.Actor, g.Block, g.Gil);
                }
                // the game has no menu for a monster: it waits for its command, or handed back chooses by itself
                else if (IsFiend(Waits)) { if (Seats[Waits] == "ai") Play(Waits, Instinct(Waits), 0); }
                else Menu = Seats[Waits] == "local" || Seats[Waits] == "ai" ? Waits : -1;
            }
        }

        /// <summary>The mod's services with the toasts it raised.</summary>
        internal sealed class Services : ModNetServices, IModServices
        {
            public readonly List<string> Toasts = new List<string>();
            void IModServices.Toast(string modId, string text, bool error) { if (!text.StartsWith("Multiplayer keys:", StringComparison.Ordinal)) Toasts.Add(text); } // (lib/marks.lua's: once, in the first room)
        }

        /// <summary>One player: a mod host over a link without a socket, and the game.</summary>
        internal sealed class Player : IDisposable
        {
            public readonly uint Id;
            public readonly string Name;
            public readonly Services Services = new Services();
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public readonly ModState State = new ModState { Map = 7, Update = 1 };
            public readonly Game Game = new Game();
            public readonly ModHost Host;
            public readonly Queue<byte[]> Coming = new Queue<byte[]>();
            public NetLink Link;
            public long MostSteps;
            /// <summary>What the relay sends does not arrive yet; the player presses nothing; the game's loop stands still.</summary>
            public bool Deaf, Idle, Frozen;
            /// <summary>The player picks after the mod has asked what happened, in the frame whose instinct would come next.</summary>
            public bool Late;
            /// <summary>What else this player does in a frame, when they are not idle.</summary>
            public Action<Player> Acts;
            /// <summary>What this player picks.</summary>
            public byte Pick = 0x30;
            public int Read;
            private double _now;
            private long _heardMs;

            public Player(string dir, string main, string stores, uint id, string name, double now, bool sync = true)
            {
                (Id, Name, _now) = (id, name, now);
                Host = new ModHost(Services, State, x => x == MultiplayerCoopTests.Id, () => _now / 1000) { StoreFolder = Path.Combine(stores, name), MonotonicMs = () => _now };
                Host.NetOpen = (address, hello) => Link = new NetLink(Dialer, hello, () => 1000 + (long)_now, () => 0.5, false);
                MultiplayerModLoads.Load(Host, dir, main);
                (Game.Lua, Game.Budget, Game.Notice) = (Mod.Script, Mod.Budget, Services.Toasts.Add);
                if (sync) Mod.Script.Globals["SIM"] = DynValue.NewCallback(Game.Call, "SIM");
                Assert.That(Host.RunAction(MultiplayerCoopTests.Id, "window"), Is.Null);
            }

            public ModHost.Mod Mod => Host.Find(MultiplayerCoopTests.Id);
            public ModWindow Window => Mod.OpenWindows.First(w => w.Id == "lobby");
            public string Text => string.Join("\n", Window.Items.Take(Window.Count).Select(x => x.Kind + " " + x.Text + " " + x.Value));
            public string Said => string.Join("\n", Services.Toasts);
            public string Log => string.Join("\n", Services.Logs);

            /// <summary>The battle's window, or null.</summary>
            public ModWindow Hud => Mod.OpenWindows.FirstOrDefault(w => w.Id == "battle");

            public void Click(string button, ModWindow window = null)
            {
                window ??= Window;
                for (int i = 0; i < window.Count; i++)
                    if (window.Items[i].Kind == ModItemKind.Button && window.Items[i].Text == button) { Host.Click(window, i); return; }
                Assert.Fail("no " + button + " in:\n" + Text);
            }

            public void Tab(string tabs, string tab)
            {
                for (int i = 0; i < Window.Count; i++) if (Window.Items[i].Id == tabs) { Host.ClickTab(Window, i, tab); return; }
                Assert.Fail("no " + tabs + " in:\n" + Text);
            }

            /// <summary>All the mod has sent of a type, in hex.</summary>
            public List<string> Sent(byte type) => Dialer.All.SelectMany(c => c.Written).Where(b => b[0] == type).Select(FakeRelay.Hex).ToList();

            public void Frame(double now)
            {
                Game.Scores?.Step(now - _now);
                _now = now;
                if (Link != null && now - _heardMs >= 1000)
                {
                    _heardMs = (long)now;
                    if (Link.State == NetState.Up) Dialer.Say(Link, FakeRelay.Body(0x94, w => w.Write((byte)0)));
                }
                while (!Deaf && Link != null && Coming.Count > 0) Dialer.Say(Link, Coming.Dequeue());
                Link?.Pump();
                if (Frozen) return;
                Game.Tick();
                if (Game.Menu >= 0 && !Idle) Game.Choose(Pick);
                if (!Idle) Acts?.Invoke(this);
                Game.Late = Late ? (() => { if (Game.Menu >= 0) Game.Choose(Pick, late: true); }) : (Action)null;
                Host.BeginFrame();
                Host.PollNet();
                MostSteps = Math.Max(MostSteps, ModFrames.Fire(Host, Mod));
                Assert.That(Mod.Running, Is.True, Name + ": " + Mod.Error);
                Link?.Pump();
            }

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        /// <summary>A room on a relay that hands every message on in one order, the same for all.</summary>
        internal sealed class Table_ : IDisposable
        {
            public readonly List<Player> Players = new List<Player>();
            public double Now = 1000;
            public string Settings = "{}";
            public byte Mode = CoopMode;
            public uint Host = 9;
            /// <summary>All that was relayed on the battle channel, and the host's ctx, in the relay's order.</summary>
            public readonly List<(uint From, uint Target, byte[] Payload)> Battle = new List<(uint, uint, byte[])>();
            public readonly List<string> Contexts = new List<string>();
            /// <summary>Who plays the desktop mod or the web version, and the two capability bytes of their Poses; null: none comes.
            /// Neither do those hear an announce of FFXU's, nor does anybody hear one of theirs. (Their games here are FFXU's
            /// all the same, which take everybody else for other games: so they play by the desktop's rules.)</summary>
            public readonly Dictionary<uint, (byte Caps, byte Caps2)?> Others = new Dictionary<uint, (byte, byte)?>();
            private readonly string _stores;
            private ulong _seq;

            /// <summary>Tidus (9) hosts; Yuna is 7, Wakka 12, Lulu 15. <paramref name="greet"/>: the relay's answer to a Hello, when it is not the usual one.</summary>
            public Table_(string dir, int count = 2, string settings = "{}", bool join = true, bool sync = true, Action<Player> before = null, byte mode = CoopMode, Action<Player> greet = null)
            {
                (Settings, Mode) = (settings, mode);
                _stores = Path.Combine(dir, "stores");
                string main = (sync ? Prelude : Without) + MultiplayerModLoads.Main;
                var names = new (uint, string)[] { (9, "Tidus"), (7, "Yuna"), (12, "Wakka"), (15, "Lulu") };
                foreach (var (id, name) in names.Take(count))
                {
                    var p = new Player(dir, main, _stores, id, name, Now, sync);
                    before?.Invoke(p);
                    Players.Add(p);
                }
                Frame(250);
                foreach (var p in Players) p.Click("Connect");
                Frame();
                foreach (var p in Players) if (greet != null) greet(p); else p.Dialer.Welcome(p.Link, p.Id);
                Frame();
                if (join) Join();
            }

            public Player this[string name] => Players.First(p => p.Name == name);

            public void Join()
            {
                var members = Players.Select(p => new FakeRelay.Member(p.Id, p.Name)).ToArray();
                foreach (var p in Players)
                {
                    p.Coming.Enqueue(FakeRelay.RoomJoined("BCDF", "Besaid", Mode, 8, Host, p.Id, Settings, members));
                    p.Coming.Enqueue(FakeRelay.ReplayDone(0));
                }
                Frames(20, 32);
            }

            private byte[] _announce;

            /// <summary>Fills the room: a fourth to an eighth player and eight who watch, all with FFXU, whose games are not here.</summary>
            public void Fill(int count)
            {
                for (uint id = 30; Players.Count + id - 30 < count; id++)
                {
                    ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(id, "Player number " + id, spectator: 1)));
                    Relay(id, 0, 0xF0, _announce);
                }
                Frames(40, 32);
            }

            public void ToAll(byte[] body, uint but = 0) { foreach (var p in Players) if (p.Id != but) p.Coming.Enqueue(body); }

            public void Relay(uint from, uint target, byte channel, byte[] payload)
            {
                if (Others.TryGetValue(from, out var other))
                {
                    if (channel == 0xF0 || channel == 1 && other == null) return;
                    if (channel == 1) (payload[35], payload[39]) = (other.Value.Caps, other.Value.Caps2);
                }
                if (channel == 3) Battle.Add((from, target, payload));
                if (channel == 0xF0) _announce = payload;
                byte[] body = FakeRelay.Relayed(from, channel, 0, ++_seq, payload);
                BitConverter.GetBytes((ulong)Now).CopyTo(body, 15); // the relay's clock, the same for whoever hears it late
                foreach (var p in Players.Where(p => channel != 0xF0 || !Others.ContainsKey(p.Id)))
                    if (target == 0 ? p.Id != from : target == 0xFFFFFFFF || target == p.Id) p.Coming.Enqueue(body);
            }

            public void Frame(double ms = 16)
            {
                Now += ms;
                foreach (var p in Players) p.Frame(Now);
                foreach (var p in Players.ToArray())
                {
                    if (p.Link == null) continue;
                    var written = p.Dialer.All.SelectMany(c => c.Written).ToList();
                    foreach (byte[] b in written.Skip(p.Read))
                        if (b[0] == 0x06) Relay(p.Id, BitConverter.ToUInt32(b, 2), b[1], b.Skip(11).ToArray());
                        else if (b[0] == 0x08) ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(p.Id, p.Name) { Ready = b[1], Role = b[2] }));
                        else if (b[0] == 0x17) Contexts.Add(Battle.Count + ":" + FakeRelay.Hex(b.Skip(7).ToArray()));
                        else if (b[0] == 0x05)
                        {
                            p.Coming.Enqueue(FakeRelay.RoomLeft(0));
                            ToAll(FakeRelay.MemberLeft(p.Id, 0), p.Id);
                        }
                    p.Read = written.Count;
                }
            }

            public void Frames(int count, double ms = 16) { for (int i = 0; i < count; i++) Frame(ms); }

            /// <summary>Frames until something is so; fails when it never is.</summary>
            public void Until(Func<bool> so, string what, int most = 4000, double ms = 16)
            {
                for (int i = 0; i < most; i++) { if (so()) return; Frame(ms); }
                Assert.Fail("never: " + what + "\n" + string.Join("\n", Players.Select(p => p.Name + ": turn " + p.Game.Turn + ", waits for " + p.Game.Waits + ", shared " +
                    p.Game.Shared + ", alone: " + p.Game.Aborted + ", said: " + p.Said + "\n  " + string.Join("\n  ", p.Services.Logs.Skip(Math.Max(0, p.Services.Logs.Count - 6))))));
            }

            /// <summary>The battle's messages of a kind.</summary>
            public List<(uint From, uint Target, byte[] Payload)> Of(byte kind) => Battle.Where(m => m.Payload[0] == kind).ToList();

            /// <summary>The host's game begins a battle, and it goes as far as all games running.</summary>
            public void Fight()
            {
                Until(() => Players.All(p => p.Game.Role == (p.Id == Host ? "host" : "guest")), "everybody is armed");
                this["Tidus"].Game.Encounter();
                Until(() => Players.All(p => p.Game.Turn > 0), "the battle begins everywhere");
            }

            /// <summary>Every game that plays with the others has the same battle behind it.</summary>
            public void Same(params string[] names)
            {
                var games = Players.Where(p => names.Length == 0 || names.Contains(p.Name)).ToList();
                foreach (var p in games)
                {
                    Assert.That(p.Game.Over, Is.True, p.Name + "'s battle is over, shared to the end");
                    Assert.That(p.Game.Played, Is.EqualTo(games[0].Game.Played), p.Name);
                    Assert.That(p.Game.Hashes, Is.EqualTo(games[0].Game.Hashes), p.Name);
                    Assert.That(p.Said, Does.Not.Contain("step"), p.Name);
                }
            }

            public void Dispose() { foreach (var p in Players) p.Dispose(); }
        }

        internal static uint U32(byte[] b, int at) => BitConverter.ToUInt32(b, at);

        [Test]
        public void ABattleIsSharedFromItsStartToItsEnd([Values(2, 3, 4)] int count, [Values(false, true)] bool takeTurns)
        {
            using var t = new Table_(_dir, count, takeTurns ? "{\"take_turns\":true}" : "{}");
            byte pick = 0x30;
            foreach (var p in t.Players) p.Pick = pick++;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the battle ends everywhere");
            t.Frames(20);
            t.Same();
            // the Start went to the others, after the relay was told of it, and what came then is Ready, Go, commands and hashes
            var start = t.Of(1).Single();
            uint battle = U32(start.Payload, 1);
            Assert.That((start.From, start.Target, battle), Is.EqualTo((9u, 0u, (9u << 16) + 1)));
            Assert.That(t.Contexts.Count, Is.EqualTo(2));
            Assert.That(t.Contexts[0], Is.EqualTo("0:01" + FakeRelay.Hex(BitConverter.GetBytes(battle))), "before the Start");
            Assert.That(t.Contexts[1], Does.EndWith(":"), "and none any more");
            Assert.That((t.Of(2).Count, t.Of(3).Count, t.Of(7).Count, t.Of(9).Count, t.Of(10).Count), Is.EqualTo((count - 1, 1, 1, 0, 0)));
            Assert.That(t.Battle.FindIndex(m => m.Payload[0] == 3), Is.GreaterThan(t.Battle.FindLastIndex(m => m.Payload[0] == 2)), "no Go before all are Ready");
            Assert.That(t.Of(3).Single().Target, Is.EqualTo(0xFFFFFFFF));
            Assert.That(t.Of(5).Count, Is.EqualTo(12 * count), "a hash a turn from everybody");
            // everybody's own choices came through: nine of the twelve turns are the party's
            Assert.That(t.Of(4).Count, Is.EqualTo(9));
            var whose = t.Players[0].Game.Played.Where(x => !x.EndsWith("instinct")).Select(x => x.Split(':')).ToList();
            uint[] ids = t.Players.Select(p => p.Id).ToArray();
            for (int i = 0; i < whose.Count; i++)
            {
                int owner = takeTurns ? i % count : int.Parse(whose[i][1]) % count;
                Assert.That(whose[i][2], Is.EqualTo((0x30 + owner).ToString("x")), "turn " + whose[i][0]);
            }
            foreach (var p in t.Players.Skip(1)) Assert.That(p.Said, Does.Contain("Your own save is back, with 250 gil won."));
            // (a game that is ahead at the end has not heard the others' last hashes: what it did compare was equal)
            foreach (var p in t.Players)
            {
                var said = System.Text.RegularExpressions.Regex.Match(p.Log, "after 12 turns, ([0-9]+) hashes compared, ([0-9]+) equal");
                Assert.That(said.Success, Is.True, p.Log);
                Assert.That(int.Parse(said.Groups[1].Value), Is.InRange(8 * (count - 1), 12 * (count - 1)), p.Name);
                Assert.That(said.Groups[2].Value, Is.EqualTo(said.Groups[1].Value), p.Name);
            }
        }

        [Test]
        public void ASecondBattleFollowsTheFirst()
        {
            using var t = new Table_(_dir);
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the first ends");
            foreach (var p in t.Players) { p.Game.Played.Clear(); p.Game.Hashes.Clear(); p.Game.Turn = 0; }
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the second ends");
            t.Same();
            Assert.That(t.Of(1).Select(m => U32(m.Payload, 1)), Is.EqualTo(new[] { (9u << 16) + 1, (9u << 16) + 2 }));
        }

        [Test]
        public void AStartWithALargeSaveIsPlayedToo()
        {
            using var t = new Table_(_dir, before: p => p.Game.StartSize = 33000);
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
            foreach (var p in t.Players) Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10), p.Name);
        }

        /// <summary>
        /// While a battle runs no Start can count, so a message as long as one is not looked at. The host's End ends that at once:
        /// its next Start, with a large save, may lie right behind it in the link of a guest who heard nothing for a while.
        /// </summary>
        [Test]
        public void ALargeStartRightBehindTheLastBattlesEndIsHeard([Values(false, true)] bool deaf)
        {
            using var t = new Table_(_dir, before: p => p.Game.StartSize = 33000);
            t.Fight();
            var (tidus, yuna) = (t["Tidus"], t["Yuna"]);
            Assert.That((Lua(tidus.Mod.Script, "LONG()"), Lua(yuna.Mod.Script, "LONG()")), Is.EqualTo(("false", "false")), "none is looked at now");
            t.Until(() => yuna.Game.Turn >= 11, "the last turns");
            yuna.Deaf = deaf;
            t.Until(() => tidus.Game.Over || tidus.Game.Turn == 12, "the host is at the end", 400);
            if (!deaf) t.Until(() => tidus.Game.Over, "the host's is over");
            else t.Frames(40);
            yuna.Deaf = false;
            t.Until(() => t.Players.All(p => p.Game.Over), "the first ends everywhere");
            foreach (var p in t.Players) { p.Game.Played.Clear(); p.Game.Hashes.Clear(); p.Game.Turn = 0; }
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the second ends");
            t.Same();
            Assert.That(t.Of(9), Is.Empty, "nobody dropped out");
        }

        /// <summary>The End and the next Start come to a guest in one frame, by the relay's order alone.</summary>
        [Test]
        public void AnEndAndTheNextLargeStartInOneFrameAreBothHeard()
        {
            using var t = new Table_(_dir, before: p => p.Game.StartSize = 33000);
            t.Fight();
            var yuna = t["Yuna"];
            uint battle = U32(t.Of(1).Single().Payload, 1);
            byte[] start = t.Of(1).Single().Payload.ToArray();
            BitConverter.GetBytes(battle + 1).CopyTo(start, 1);
            t.Relay(9, 0, 3, Small(7, battle, 1, 0));
            t.Relay(9, 0, 3, start);
            Assert.That(Lua(yuna.Mod.Script, "LONG()"), Is.EqualTo("false"));
            t.Frame();
            Assert.That(Lua(yuna.Mod.Script, "ASIDES()"), Is.EqualTo("2"), "the first battle's Start, and the next one's");
        }

        /// <summary>Who sends messages as long as a Start in a battle is not looked at for it; after an End they count again.</summary>
        [Test]
        public void LongMessagesInABattleCostNoLook()
        {
            using var t = new Table_(_dir, 3, before: p => p.Game.Turns = 100000);
            t.Fight();
            t.Frames(30);
            var yuna = t["Yuna"];
            yuna.MostSteps = 0;
            t.Frames(30);
            long quiet = yuna.MostSteps;
            byte[] body = Bytes(w => { w.Write((byte)1); w.Write(77u); w.Write(new byte[33000 - 5]); });
            for (int i = 0; i < 4; i++) t.Relay(12, 0, 3, body);
            t.Frame();
            TestContext.Out.WriteLine($"quiet {quiet}, with four long messages {yuna.MostSteps} steps");
            Assert.That(yuna.MostSteps, Is.LessThan(quiet + 2000), "33,000 bytes looked at once are 2,062 steps");
            Assert.That(Lua(yuna.Mod.Script, "ASIDES()"), Is.EqualTo("1"));
        }

        [Test]
        public void TheHostWaitsForWhoLoadsSlowly()
        {
            using var t = new Table_(_dir, 3, before: p => { if (p.Name == "Wakka") p.Game.LoadFrames = 500; });
            t.Until(() => t["Tidus"].Game.Role == "host" && t["Wakka"].Game.Role == "guest" && t["Yuna"].Game.Role == "guest", "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Of(2).Count == 1, "Yuna is ready");
            t.Frames(300);
            Assert.That((t.Of(3).Count, t["Tidus"].Game.Turn, t["Yuna"].Game.Turn), Is.EqualTo((0, 0, 0)), "nobody begins without Wakka");
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
        }

        [Test]
        public void WhoIsTooLateToLoadIsPlayedForByTheHost()
        {
            using var t = new Table_(_dir, 3, before: p => { if (p.Name == "Wakka") p.Game.LoadFrames = 1500; });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t["Tidus"].Game.Loaded, "the host has loaded");
            double loaded = t.Now;
            t.Until(() => t.Of(3).Count > 0, "Go");
            Assert.That(t.Now - loaded, Is.InRange(12000, 12200), "twelve seconds after the host's own battle was there");
            var seat = t.Of(10).Single();
            Assert.That((seat.From, seat.Target, U32(seat.Payload, 5), U32(seat.Payload, 9)), Is.EqualTo((9u, 0xFFFFFFFFu, 12u, 9u)));
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all, who came late too");
            t.Same();
            Assert.That(t.Of(4).Select(m => m.From).Distinct(), Is.EquivalentTo(new[] { 9u, 7u }), "Wakka's player only watched");
        }

        [Test]
        public void WhoLetsTheirTimePassActsOnInstinctInEveryGame([Values(false, true)] bool takeTurns)
        {
            using var t = new Table_(_dir, 2, "{\"turn_timeout_s\":10" + (takeTurns ? ",\"take_turns\":true}" : "}"));
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t["Yuna"].Game.Menu >= 0, "Yuna's menu opens");
            double opened = t.Now;
            t.Until(() => t.Of(4).Any(m => m.From == 7), "her time runs out");
            Assert.That(t.Now - opened, Is.InRange(9900, 10200));
            var plain = t.Of(4).First(m => m.From == 7).Payload;
            Assert.That(plain.Skip(11).Take(75).All(b => b == 0), Is.True, "an instinct: nothing but the actor");
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends", 4000, 48);
            t.Same();
            Assert.That(t["Tidus"].Game.Played.Count(x => x.EndsWith("instinct")), Is.EqualTo(5 + 2), "each of her five turns, and the monsters'");
            Assert.That((t.Of(9).Count, t.Of(10).Count), Is.EqualTo((0, 0)), "she keeps her characters");
            Assert.That(t["Yuna"].Said, Does.Contain("Your time is up"));
        }

        [Test]
        public void WhoLeavesTheRoomIsPlayedForByTheHost([Values(false, true)] bool takeTurns)
        {
            using var t = new Table_(_dir, 3, takeTurns ? "{\"take_turns\":true}" : "{}");
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t["Yuna"].Game.Menu >= 0 && t["Tidus"].Game.Turn == 2, "all wait for Yuna");
            t["Yuna"].Click("Leave the room");
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the others play on to the end");
            t.Same("Tidus", "Wakka");
            var seat = t.Of(10).Single();
            Assert.That((seat.From, U32(seat.Payload, 5), U32(seat.Payload, 9)), Is.EqualTo((9u, 7u, 9u)));
            foreach (string name in new[] { "Tidus", "Wakka" }) Assert.That(t[name].Said, Does.Contain("Yuna left: the host plays for them."));
            // she is out of it and has her own save back when her battle is over
            var yuna = t["Yuna"].Game;
            Assert.That((yuna.Shared, yuna.Aborted, yuna.Held), Is.EqualTo((false, "you are out of the room", false)));
        }

        /// <summary>The lobby lets go of what waits of a member who left; what they chose before that is part of the battle.</summary>
        [Test]
        public void WhatALeaverChoseLastStillCountsInEveryGame()
        {
            using var t = new Table_(_dir, 3);
            var yuna = t["Yuna"];
            yuna.Idle = true;
            t.Fight();
            t.Until(() => yuna.Game.Menu >= 0 && t["Tidus"].Game.Waits == 1 && t["Wakka"].Game.Waits == 1, "all wait for Yuna");
            t["Tidus"].Deaf = t["Wakka"].Deaf = true;
            yuna.Game.Choose(0x3A);
            t.Frames(3);
            yuna.Click("Leave the room");
            t.Frames(3);
            Assert.That(t.Of(4).Count(m => m.From == 7), Is.EqualTo(1));
            t["Tidus"].Deaf = t["Wakka"].Deaf = false; // the command and the leave come in one frame
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the others play on to the end");
            t.Same("Tidus", "Wakka");
            Assert.That(t["Tidus"].Game.Played, Does.Contain("2:1:3a"));
        }

        [Test]
        public void WhoGoesSilentIsPlayedForByTheHost()
        {
            using var t = new Table_(_dir, 2, "{\"turn_timeout_s\":10}");
            t.Fight();
            t["Yuna"].Frozen = true;
            t.Until(() => t["Tidus"].Game.Waits == 1 && t["Tidus"].Game.Menu < 0, "Tidus waits for Yuna");
            double since = t.Now;
            t.Until(() => t.Of(10).Count > 0, "the host takes her seats", 4000);
            Assert.That(t.Now - since, Is.InRange(19900, 20600), "twice the turn's time, twenty seconds at least");
            t.Until(() => t["Tidus"].Game.Over, "and plays to the end");
            // she comes back and watches: her game takes the same commands, late
            t["Yuna"].Frozen = false;
            t.Until(() => t["Yuna"].Game.Over || !t["Yuna"].Game.Shared, "hers ends too");
            Assert.That(t["Yuna"].Game.Over ? t["Yuna"].Game.Played : t["Tidus"].Game.Played, Is.EqualTo(t["Tidus"].Game.Played));
        }

        [Test]
        public void WhenTheHostLeavesEverybodyPlaysOnAloneAndGetsTheirSaveBack([Values(false, true)] bool handover)
        {
            using var t = new Table_(_dir, 3);
            foreach (var p in t.Players) p.Idle = true;
            t.Fight();
            t["Tidus"].Frozen = true;
            if (handover)
            {
                t.ToAll(FakeRelay.Body(0x9B, w => { w.Write((ushort)0); w.Write(1u); w.Write((byte)2); w.Write(9u); w.Write(7u); w.Write(8000u); }), 9);
                t.ToAll(FakeRelay.MemberLeft(9, 0), 9);
                t.ToAll(FakeRelay.Body(0x9D, w => { w.Write((ushort)0); w.Write(1u); w.Write((byte)2); w.Write(7u); w.Write((byte)3); w.Write(0u); }), 9);
            }
            else
            {
                t.ToAll(FakeRelay.HostChanged(7), 9);
                t.ToAll(FakeRelay.MemberLeft(9, 3), 9);
            }
            t.Until(() => !t["Yuna"].Game.Shared && !t["Wakka"].Game.Shared, "both are let go", 100);
            foreach (string name in new[] { "Yuna", "Wakka" })
            {
                Assert.That(t[name].Services.Toasts.Count(x => x == "You play this battle alone now: the host is gone"), Is.EqualTo(1), name + ": " + t[name].Said);
                Assert.That(t[name].Log, Does.Contain("You play on alone: the host is gone."));
                Assert.That(t[name].Game.Borrowed, Is.True, "until the battle is over");
                t[name].Game.Finish();
            }
            t.Frames(10);
            foreach (string name in new[] { "Yuna", "Wakka" }) Assert.That(t[name].Said, Does.EndWith("Your own save is back."), name);
            Assert.That(t.Of(10), Is.Empty, "nobody takes a seat without a host");
            // and the room goes on: who hosts now can share the next one
            t.Until(() => t["Yuna"].Game.Role == "host" && t["Wakka"].Game.Role == "guest", "armed anew");
        }

        [Test]
        public void GamesThatDriftApartSayItOnceAndPlayOn()
        {
            using var t = new Table_(_dir, 2, before: p => { if (p.Name == "Yuna") p.Game.SplitAt = 4; });
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends all the same");
            t.Frames(20);
            foreach (var p in t.Players)
            {
                Assert.That(p.Services.Toasts.Count(x => x.Contains("Out of step since turn 4")), Is.EqualTo(1), p.Name + ": " + p.Said);
                Assert.That(p.Log, Does.Contain("DESYNC at turn 4 with " + (p.Name == "Yuna" ? "Tidus" : "Yuna")));
            }
        }

        [Test]
        public void WithoutBattleSyncThereAreWanderRoomsAndNothingElse()
        {
            using var t = new Table_(_dir, 2, join: false, sync: false);
            t.Mode = 4;
            t.Join();
            foreach (var p in t.Players) Assert.That(p.Text, Does.Contain("Leave the room"), p.Name);
            t.Relay(9, 0, 3, Small(2, Battle));
            t.Frames(10);
            Assert.That(t["Yuna"].Services.Toasts, Is.Empty);
            t.ToAll(FakeRelay.RoomUpdated(CoopMode, "{}"));
            t.Until(() => t.Players.All(p => p.Text.Contains("Co-op needs a later version")), "a Co-op room is left");
        }

        [Test]
        public void AGameThatCannotKeepBattlesEqualYetSharesNone()
        {
            using var t = new Table_(_dir, 2, before: p => p.Game.Parity2 = false);
            Assert.That(t.Players.Select(p => p.Game.Role), Is.All.Null, "what FFXU has today: no ParityV2 before its lane lands");
            Assert.That(t.Players.All(p => p.Text.Contains("Co-op needs a later version")), Is.True, t.Players[0].Text);
        }

        [Test]
        public void OneWithOtherDataKeepsTheRoomFromSharing()
        {
            using var t = new Table_(_dir, 3, before: p => { if (p.Name == "Wakka") p.Game.DataHash = 9; });
            t.Frames(60);
            Assert.That(t.Players.Select(p => p.Game.Role), Is.All.Null);
            t["Tidus"].Game.Encounter();
            t.Frames(60);
            Assert.That(t.Battle, Is.Empty, "the host's battle is its own");
        }

        [Test]
        public void AStartThatIsNotPlayedHereIsDeclinedAndTheOthersPlayOn()
        {
            using var t = new Table_(_dir, 3, before: p => { if (p.Name == "Wakka") p.Game.Unreadable = "the save block does not unpack"; });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t["Tidus"].Game.Over && t["Yuna"].Game.Over, "the two play it");
            t.Same("Tidus", "Yuna");
            Assert.That((t.Of(9).Single().From, U32(t.Of(9).Single().Payload, 5)), Is.EqualTo((12u, 9u)));
            Assert.That((t["Wakka"].Game.Borrowed, t["Wakka"].Game.InBattle), Is.EqualTo((false, false)), "nothing of the player's was touched");
        }

        [Test]
        public void AGuestWhoIsNotInTheFieldInTimeIsLetGo()
        {
            using var t = new Table_(_dir, 3, before: p => { if (p.Name == "Wakka") p.Game.Busy = "a room change, a menu or a movie is in the way"; });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t["Tidus"].Game.Over && t["Yuna"].Game.Over, "the two play it");
            t.Until(() => t["Wakka"].Log.Contains("No shared battle: the battle could not start in time: a room change"), "Wakka is told");
            t.Same("Tidus", "Yuna");
            Assert.That((t.Of(9).First().From, U32(t.Of(9).First().Payload, 5)), Is.EqualTo((12u, 3u)), "too late, and out of it");
            Assert.That((t["Wakka"].Game.Borrowed, t["Wakka"].Game.InBattle), Is.EqualTo((false, false)));
        }

        [Test]
        public void SwitchingNetworkModsOffEndsTheSharingAndTheOthersPlayOn()
        {
            using var t = new Table_(_dir, 2);
            t["Yuna"].Idle = true;
            t.Fight();
            t["Yuna"].Game.LetGo(); // no event tells of it
            t["Yuna"].Game.Allowed = false;
            t.Until(() => t["Tidus"].Game.Over, "the host plays it to the end");
            Assert.That(t.Of(9).Single().From, Is.EqualTo(7u));
            Assert.That(t["Yuna"].Log, Does.Contain("You play on alone: FFXU shares no battles any more."));
            // allowed again, the next battle is shared as if nothing had been
            t["Yuna"].Game.Allowed = true;
            t["Yuna"].Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed anew");
        }

        /// <summary>FFXU ends the sharing between two battles too (another link, a game that stopped): the mod arms again.</summary>
        [Test]
        public void WhatFfxuDisarmedIsArmedAgain([Values("Tidus", "Yuna")] string who)
        {
            using var t = new Table_(_dir, 2);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t[who].Game.End("the link to the other players is gone");
            t.Until(() => t[who].Game.Role != null, "armed anew", 60);
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "and a battle is shared");
            t.Same();
        }

        /// <summary>The player picks "Leave the shared battle" in the Esc menu, which is FFXU's own.</summary>
        [Test]
        public void WhoLeavesByFfxusOwnMenuIsPlayedFor()
        {
            using var t = new Table_(_dir, 2);
            t["Yuna"].Idle = true;
            t.Fight();
            t["Yuna"].Game.Alone("the player left the shared battle");
            t.Until(() => t["Tidus"].Game.Over, "the host plays it to the end");
            Assert.That(t.Of(9).Single().From, Is.EqualTo(7u));
            Assert.That(t["Yuna"].Log, Does.Contain("You play on alone: the player left the shared battle."));
            Assert.That(t["Yuna"].Services.Toasts.Count, Is.EqualTo(1), "said once, not by FFXU and by the mod too: " + t["Yuna"].Said);
        }

        /// <summary>A guest loads a save in the middle: their battle is over, the others' is not, and nobody waits for them.</summary>
        [Test]
        public void AGuestWhoLoadsASaveIsPlayedFor([Values(0, 10)] int limit)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":" + limit + "}");
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t["Yuna"].Game.Menu >= 0, "her menu");
            t["Yuna"].Game.Leave();
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the two play it to the end", 400);
            t.Same("Tidus", "Wakka");
            Assert.That((t.Of(9).Single().From, U32(t.Of(9).Single().Payload, 5)), Is.EqualTo((7u, 1u)));
            t.Frames(20);
            Assert.That(t["Yuna"].Said, Does.Not.Contain("ended this battle differently").And.Contain("Your own save is back."));
        }

        /// <summary>Connected at the title: what the battles are played with is known only later, and told then.</summary>
        [Test]
        public void AGameThatReadsItsDataLaterSharesFromThenOn()
        {
            using var t = new Table_(_dir, 2, before: p => { if (p.Name == "Yuna") p.Game.DataHash = 0; });
            t.Frames(60);
            Assert.That(t.Players.Select(p => p.Game.Role), Is.All.Null);
            Assert.That(t["Tidus"].Text, Does.Contain("Yuna's game has not read its battle data yet"));
            Assert.That(t["Yuna"].Text, Does.Contain("your game has not read its battle data yet"));
            t["Yuna"].Game.DataHash = t["Tidus"].Game.DataHash;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
        }

        /// <summary>The host's rules go with its arming, and follow who is in the room.</summary>
        [Test]
        public void TheRulesAreThoseEverybodyKnows()
        {
            using var t = new Table_(_dir, 3, before: p => { if (p.Name == "Wakka") p.Game.NoCues = false; });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            Assert.That((t["Tidus"].Game.Rules, t["Yuna"].Game.Rules), Is.EqualTo((3u, 0u)), "both parities, and no more than Wakka can");
            t["Wakka"].Click("Leave the room");
            t.Until(() => t["Tidus"].Game.Rules == 131, "without him the hash leaves out the cues", 60);
            t["Tidus"].Game.Encounter();
            t.Until(() => t["Tidus"].Game.Over && t["Yuna"].Game.Over, "it ends");
            Assert.That(t.Of(1).Single().Payload[10], Is.EqualTo(131));
            t.Same("Tidus", "Yuna");
        }

        [Test]
        public void AStartWithRulesThisGameDoesNotKnowIsDeclined()
        {
            using var t = new Table_(_dir, 3, before: p => { if (p.Name == "Wakka") p.Game.Unplayable = "this game does not play by the rules 0x02"; });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t["Tidus"].Game.Over && t["Yuna"].Game.Over, "the two play it", 1000);
            t.Same("Tidus", "Yuna");
            Assert.That((t.Of(9).Single().From, U32(t.Of(9).Single().Payload, 5)), Is.EqualTo((12u, 9u)));
            Assert.That(t["Wakka"].Log, Does.Contain("No shared battle: this game does not play by the rules 0x02."));
        }

        /// <summary>A Switch out and in again: the same actor chooses twice in one turn. It is their player both times; taking turns it is
        /// the next player's.</summary>
        [Test]
        public void ASecondMenuPointInATurnIsItsCharactersPlayersOrTheNextOnes([Values(false, true)] bool takeTurns, [Values(false, true)] bool idle)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":5,\"take_turns\":" + (takeTurns ? "true}" : "false}"), before: p => p.Game.TwiceAt = 2);
            t["Yuna"].Idle = idle;
            t["Yuna"].Pick = 0x3A;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "it ends for all", 12000);
            var second = t["Tidus"].Game.Played.Where(x => x.StartsWith("2:")).ToList();
            Assert.That(second.Count, Is.EqualTo(2), string.Join(" ", t["Tidus"].Game.Played));
            t.Same("Tidus", "Wakka");
            if (!idle || takeTurns) Assert.That(second, Is.EqualTo(new[] { idle ? "2:1:instinct" : "2:1:3a", takeTurns ? "2:1:30" : "2:1:3a" }));
            Assert.That(t.Players.All(p => !p.Log.Contains("DESYNC")), Is.True);
        }

        /// <summary>The time ran out at an actor's first menu point; at the second one in that turn its player chooses in time: the same
        /// one, or taking turns the next.</summary>
        [Test]
        public void AfterAnInstinctTheSecondMenuPointIsStillAPlayers([Values(false, true)] bool takeTurns, [Values(0, 400)] int waits)
        {
            using var t = new Table_(_dir, 2, "{\"turn_timeout_s\":10,\"take_turns\":" + (takeTurns ? "true}" : "false}"), before: p => p.Game.TwiceAt = 2);
            Player yuna = t["Yuna"], next = takeTurns ? t["Tidus"] : yuna;
            yuna.Idle = true;
            t.Fight();
            t.Until(() => yuna.Game.Turn == 2, "her turn");
            next.Idle = true;
            t.Until(() => yuna.Game.Played.Contains("2:1:instinct"), "her time runs out", 334, 48);
            t.Until(() => next.Game.Menu >= 0 && next.Game.Turn == 2 && next.Game.Played.Count == 2, "and the second menu opens", 40);
            t.Frames(waits / 16);
            next.Game.Choose(0x3A);
            yuna.Idle = next.Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "it ends for both");
            t.Same();
            Assert.That(t["Tidus"].Game.Played.Where(x => x.StartsWith("2:")), Is.EqualTo(new[] { "2:1:instinct", "2:1:3a" }));
        }

        /// <summary>
        /// The player picks in the very frame their time runs out, before FFXU or the mod has heard of it. The game goes by
        /// the choice and not by the instinct that came after it, so the others are told of the choice, and nobody drops out.
        /// </summary>
        [Test]
        public void AChoiceInTheLastMomentCounts([Values(false, true)] bool takeTurns)
        {
            using var t = new Table_(_dir, 2, "{\"turn_timeout_s\":10,\"take_turns\":" + (takeTurns ? "true}" : "false}"));
            var yuna = t["Yuna"];
            yuna.Idle = true;
            t.Fight();
            t.Until(() => yuna.Game.Menu >= 0, "her menu");
            double opened = t.Now;
            t.Until(() => t.Now - opened > 9000, "almost");
            // the time is over between two frames in which the game took her choice: every frame around it is tried
            yuna.Late = true;
            t.Until(() => t.Of(4).Any(m => m.From == 7), "her command goes out");
            yuna.Late = yuna.Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for both");
            t.Same();
            Assert.That(t["Tidus"].Game.Played[1], Is.EqualTo("2:1:30"), "her own choice");
            Assert.That(t.Of(4).Count(m => m.From == 7 && U32(m.Payload, 5) == 2), Is.EqualTo(1), "and no other word of hers for that turn");
            Assert.That(yuna.Said, Does.Not.Contain("Your time is up"));
        }

        [Test]
        public void ALateLinkStopsTheTurnsClock()
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}");
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t["Yuna"].Game.Menu >= 0, "her menu");
            t.ToAll(FakeRelay.Body(0x93, w => { w.Write(12u); w.Write((byte)1); w.Write(30000u); }), 12);
            t.Frames(333, 48);
            Assert.That(t.Of(4).Count(m => m.From == 7), Is.EqualTo(0), "sixteen seconds, and none of them counted");
            t.ToAll(FakeRelay.Body(0x93, w => { w.Write(12u); w.Write((byte)0); w.Write(0u); }), 12);
            t.Until(() => t.Of(4).Any(m => m.From == 7), "then they do", 700);
        }

        // ---- the battle's window, and Co-op rooms in the lobby --------------------------------------------------------

        internal static string Shown(ModWindow w) => string.Join("\n", w.Items.Take(w.Count).Select(x => (x.Text + " | " + x.Value).TrimEnd(' ', '|')));

        [Test]
        public void TheBattlesWindowShowsWhoseTurnItIsAndGoesWithTheBattle()
        {
            using var t = new Table_(_dir, 2, "{\"turn_timeout_s\":45}");
            Assert.That(t.Players.All(p => p.Hud == null), Is.True, "none without a battle");
            t["Yuna"].Game.LoadFrames = 200;
            t["Yuna"].Idle = true;
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t["Tidus"].Hud != null && Shown(t["Tidus"].Hud).Contains("Waiting for Yuna..."), "the host waits for her", 200);
            t.Until(() => Shown(t["Yuna"].Hud).StartsWith("Loading the battle..."), "hers says that it loads", 30);
            t.Until(() => t["Yuna"].Game.Menu >= 0, "her menu");
            t.Frames(20);
            string rows = "Tidus | Tidus, Auron, Wakka, Rikku\n> Yuna | Yuna, Kimahri, Lulu\nGames | in step, turn 2\n";
            Assert.That(Shown(t["Yuna"].Hud), Is.EqualTo("Your turn: Yuna\nTime | 45 s\n" + rows + "Leave the shared battle"));
            Assert.That(Shown(t["Tidus"].Hud), Is.EqualTo("Yuna's turn: Yuna\nTime | 45 s\n" + rows + "End the shared battle"));
            t.Frames(36 * 1000 / 48, 48);
            var time = t["Yuna"].Hud.Items.First(x => x.Id == "time");
            Assert.That(int.Parse(time.Value.Split(' ')[0]), Is.InRange(8, 9), "it counts down");
            Assert.That(time.Color, Is.Not.EqualTo(t["Yuna"].Hud.Items.First(x => x.Text == "Games").Color));
            t["Yuna"].Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Frames(20);
            Assert.That(t.Players.All(p => p.Hud == null), Is.True, "and goes with it");
        }

        [Test]
        public void TheBattlesWindowSaysHowTurnsAreTakenAndWhenTheGamesDrift()
        {
            using var t = new Table_(_dir, 3, "{\"take_turns\":true,\"turn_timeout_s\":0}", before: p => { if (p.Name == "Yuna") p.Game.SplitAt = 2; });
            t["Wakka"].Idle = true;
            t.Fight();
            t.Until(() => t["Wakka"].Game.Menu >= 0, "Wakka's menu");
            t.Frames(20);
            Assert.That(Shown(t["Wakka"].Hud), Does.StartWith("Your turn: Auron\nTime | -\nTidus | turn 1\nYuna | turn 2\n> Wakka | turn 3\nGames | out of step since turn 2\n"));
            t["Yuna"].Click("Leave the room");
            t.Until(() => Shown(t["Tidus"].Hud).Contains("Tidus | turn 1, 2"), "her place is the host's", 200);
            Assert.That(Shown(t["Tidus"].Hud), Does.Not.Contain("Yuna"));
        }

        [Test]
        public void OneClickLeavesTheSharedBattle([Values(false, true)] bool host)
        {
            using var t = new Table_(_dir, 3);
            foreach (var p in t.Players) p.Idle = true;
            t.Fight();
            t.Until(() => t["Yuna"].Hud != null && t["Tidus"].Hud != null, "the windows");
            var who = t[host ? "Tidus" : "Yuna"];
            who.Click(host ? "End the shared battle" : "Leave the shared battle", who.Hud);
            t.Until(() => !who.Game.Shared && who.Hud == null, "at once", 20);
            Assert.That(who.Said, Does.Contain("You play this battle alone now: you"));
            Assert.That(who.Text, Does.Contain("Leave the room"), "still in the room");
            t.Frames(20);
            if (host)
            {
                Assert.That(t.Players.Select(p => p.Game.Shared), Is.All.False, "the host ends it for all");
                Assert.That(t["Yuna"].Log, Does.Contain("Tidus ended the shared battle"));
                foreach (string name in new[] { "Yuna", "Wakka" }) t[name].Game.Finish();
                t.Until(() => t["Yuna"].Said.EndsWith("Your own save is back."), "a guest has its own save back");
                return;
            }
            foreach (var p in t.Players) p.Idle = false;
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the others play on");
            t.Same("Tidus", "Wakka");
        }

        [Test]
        public void ACoopRoomIsMadeWithItsTagAndSettings()
        {
            using var t = new Table_(_dir, 1, join: false);
            var p = t["Tidus"];
            t.Frames(20);
            Assert.That(p.Text, Does.Contain("Create a room"));
            Assert.That(p.Text, Does.Not.Contain("together"), "Wander is what it offers first");
            p.Tab("mode", "coop");
            t.Frames(20);
            Assert.That(p.Text, Does.Contain("You fight the host's battles together."));
            p.Tab("turns", "turns");
            t.Frames(20);
            p.Click("Create");
            t.Frames(2);
            Assert.That(p.Sent(0x03).Single(), Is.EqualTo(FakeRelay.Hex(FakeRelay.CreateRoom("Player's room [FFXU]", "", 1, 8, "{\"take_turns\":true}"))));
        }

        [TestCase("a", "a [FFXU]")]
        [TestCase("12345678901234567890123456789012", "1234567890123456789012345 [FFXU]")]
        [TestCase("123456789012345678901234\U0001F600", "123456789012345678901234 [FFXU]")]
        public void TheTagFitsIntoARoomsName(string name, string tagged)
        {
            var got = Libraries("Lobby = require('lib.lobby')").DoString("return Lobby.tagged(" + JsonString(name) + ")").String;
            Assert.That((got, got.Length <= 32), Is.EqualTo((tagged, true)));
        }

        private static string JsonString(string s) => "'" + s + "'";

        [Test]
        public void CoopRoomsOfEveryGameCanBeJoinedFromTheList()
        {
            using var t = new Table_(_dir, 1, join: false, before: p => p.Game.FiendSeats = false);
            var p = t["Tidus"];
            p.Coming.Enqueue(FakeRelay.RoomList(("BCDF", "Besaid", 4, 2, 8, false), ("GHJK", "Kilika", 1, 1, 4, false), ("LMNP", "Luca [FFXU]", 1, 1, 4, false),
                ("QRST", "Zanarkand [FFXU]", 2, 1, 4, false)));
            t.Frames(30);
            var cards = p.Window.Items.First(x => x.Id == "rooms").Cards;
            Assert.That(cards.Select(c => c.Badge + (c.Muted ? " grey" : "")), Is.EqualTo(new[] { "BCDF", "GHJK", "LMNP", "QRST grey" }));
            Assert.That(p.Text, Does.Contain("Grey rooms need a later version of this mod."));
        }

        /// <summary>An FFXU without shared Overdrives cannot play with the desktop mod or the web version, whose games share them always.
        /// (With them it can: MultiplayerMixedRoomTests.)</summary>
        [Test]
        public void WithoutSharedOverdrivesADesktopPlayerIsNamedAndNothingIsShared()
        {
            using var t = new Table_(_dir, 2);
            foreach (var p in t.Players) Assert.That(p.Text, Does.Contain("Battles are shared."), p.Name);
            t.ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(20, "Cid")));
            t.Frames(800);
            foreach (var p in t.Players)
            {
                Assert.That(p.Text, Does.Contain("Battles are not shared: your FFXU cannot share Overdrives, as Cid's game does."), p.Name);
                Assert.That(p.Services.Toasts.Count(x => x.Contains("your FFXU cannot")), Is.EqualTo(1), "said once: " + p.Said);
            }
            t["Tidus"].Game.Encounter();
            t.Frames(60);
            Assert.That(t.Battle, Is.Empty);
            t.ToAll(FakeRelay.MemberLeft(20, 0));
            t.Until(() => t.Players.All(p => p.Text.Contains("Battles are shared.")), "without him they are again", 200);
        }

        [Test]
        public void WhoJoinsACoopRoomOfDesktopPlayersStays()
        {
            using var t = new Table_(_dir, 1, join: false);
            var p = t["Tidus"];
            p.Coming.Enqueue(FakeRelay.RoomJoined("BCDF", "Besaid", 1, 8, 20, 9, "{}", new FakeRelay.Member(20, "Cid"), new FakeRelay.Member(9, "Tidus")));
            p.Coming.Enqueue(FakeRelay.ReplayDone(0));
            t.Frames(2000);
            Assert.That(p.Sent(0x05), Is.Empty, "half a minute without an announce of his, and we are still there");
            Assert.That(p.Text, Does.Contain("Leave the room"));
        }

        // ---- floods, and everything going wrong at once --------------------------------------------------------------

        /// <summary>What a frame may take: a tenth of the steps a call is never stopped under stays for what no test thought of.</summary>
        internal const long MostInAFrame = ModBudget.FreeSteps * 9 / 10;

        /// <summary>An announce with as many features as one may name, and another game's data each time.</summary>
        private static byte[] Announce_(int i) => Bytes(w =>
        {
            w.Write(new byte[] { 0x46, 0x46, 0x58, 0x55, 1, 16 });
            foreach (string name in new[] { "coop2", "parity1", "parity2" }.Concat(Enumerable.Range(0, 13).Select(k => "feature number " + k))) FakeRelay.Str(w, name);
            w.Write((byte)4); w.Write(i);
        });

        /// <summary>A Pose of 40 bytes in another room of the game.</summary>
        internal static byte[] PoseOf(int i) => Bytes(w =>
        {
            w.Write((byte)1); w.Write((uint)i); w.Write((ushort)300);
            foreach (float v in new[] { i % 1000, 0f, 0f, 0f, 30f }) w.Write(v);
            w.Write((byte)0); w.Write((byte)1); w.Write((ushort)(1 + i % 7)); w.Write(20f); w.Write(new byte[5]);
        });

        /// <summary>The i-th message of a flood on the battle channel; battle: the one that runs, or would.</summary>
        private static byte[] Flood(string what, int i, uint battle) => what switch
        {
            "hashes" => Small(5, battle, (uint)(1 + i % 5000), (uint)i),
            "commands" => Cmd(battle, (uint)(1 + i % 30), (byte)(i % 7), AttackBlock((byte)(i % 7))),
            "commands for far turns" => Cmd(battle, (uint)(500 + i % 500), 1, AttackBlock(1)),
            "Starts of 33 KiB" => Bytes(w => { w.Write((byte)1); w.Write(battle + 1 + (uint)i); w.Write(new byte[33000 - 5]); }),
            "Starts" => Bytes(w => { w.Write((byte)1); w.Write(battle + 1 + (uint)i); w.Write(new byte[421]); }),
            "Ready, Go, End, Dropped and Seat" => Small(new byte[] { 2, 3, 7, 9, 10 }[i % 5], battle, 1 + (uint)i % 10, 9),
            "another battle's" => Small(5, battle + 77, (uint)(1 + i), 1),
            "bytes of a wrong length" => new byte[1 + i % 290 == 13 || 1 + i % 290 == 86 ? 14 : 1 + i % 290],
            _ => Small((byte)(i % 16), battle, (uint)(i % 20), (uint)(i % 20)),
        };

        /// <summary>
        /// One member of a full room sends all that the relay lets it on the battle channel, while three games share a battle and
        /// the others walk about. No game does more in a frame than it may, no link's inbox grows, and nobody is caught in the battle.
        /// </summary>
        // (what a watcher or the host sends of the other kinds is dropped at the same place as the hashes or the commands here, for the same steps or nearly)
        [TestCase("announces", "watcher", 10)]
        [TestCase("hashes", "watcher", 10)]
        [TestCase("Starts of 33 KiB", "watcher", 10)]
        [TestCase("Starts", "watcher", 10)]
        [TestCase("bytes of a wrong length", "watcher", 10)]
        [TestCase("all kinds and SetState", "watcher", 10)]
        [TestCase("announces", "player", 10)]
        [TestCase("hashes", "player", 10)]
        [TestCase("commands", "player", 10)]
        [TestCase("commands for far turns", "player", 10)]
        [TestCase("Starts of 33 KiB", "player", 10)]
        [TestCase("Starts", "player", 10)]
        [TestCase("Ready, Go, End, Dropped and Seat", "player", 10)]
        [TestCase("another battle's", "player", 10)]
        [TestCase("bytes of a wrong length", "player", 10)]
        [TestCase("all kinds and SetState", "player", 10)]
        [TestCase("announces", "host", 10)]
        [TestCase("hashes", "host", 10)]
        [TestCase("commands", "host", 10)]
        [TestCase("Starts of 33 KiB", "host", 10)]
        [TestCase("Starts", "host", 10)]
        [TestCase("Ready, Go, End, Dropped and Seat", "host", 10)]
        [TestCase("bytes of a wrong length", "host", 10)]
        [TestCase("all kinds and SetState", "host", 10)]
        [TestCase("announces", "watcher", 30)]
        [TestCase("commands for far turns", "player", 30)]
        [TestCase("all kinds and SetState", "host", 30)]
        public void AFloodOnTheBattleChannelStopsNobody(string what, string who, int fps)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => { p.Game.Turns = 100000; p.Game.StartSize = 33000; });
            t.Fill(16);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed in a full room");
            uint from = who == "watcher" ? 30u : who == "player" ? 7u : 9u;
            foreach (var p in t.Players) p.Game.TurnFrames = fps; // a turn a second: faster than any battle is played
            t.Fight();
            uint battle = (9u << 16) + 1;
            foreach (var p in t.Players) p.MostSteps = 0;
            double messages = 600, bytes = 2 << 20, poses = 0;
            int n = 0;
            for (int frame = 0; frame < 12 * fps; frame++)
            {
                for (; messages >= 1 && bytes > 40000; messages--, n++)
                {
                    byte[] one = Flood(what, n, battle);
                    bytes -= one.Length + 27;
                    if (what == "announces") t.Relay(from, 0, 0xF0, Announce_(n));
                    else if (what == "all kinds and SetState" && n % 2 == 0) t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(from, "Player") { Ready = (byte)(n % 4) }), from);
                    else t.Relay(from, 0, 3, one);
                }
                messages = Math.Min(600, messages + 300.0 / fps);
                bytes = Math.Min(2 << 20, bytes + (double)(1 << 20) / fps);
                // (what fourteen who walk about send at the protocol's pace, fifteen a second each)
                for (poses += 210.0 / fps; poses >= 1; poses--) t.Relay(31 + (uint)poses % 12, 0, 1, PoseOf(frame));
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, p.Name + ": the link closed in frame " + frame);
            }
            TestContext.Out.WriteLine($"{what} from the {who}, {fps} fps: {n} messages, most steps {string.Join(" ", t.Players.Select(p => p.MostSteps))}, waiting {string.Join(" ", t.Players.Select(p => p.Link.Stats().Waiting))}");
            foreach (var p in t.Players)
            {
                Assert.That(p.MostSteps, Is.LessThan(MostInAFrame), p.Name);
                Assert.That(p.Link.Stats().Waiting, Is.LessThan(200), p.Name + ": what waits does not grow");
            }
            // two that do not flood go on together, or each was let go
            foreach (var p in t.Players) p.Game.TurnFrames = 0;
            int last = t.Players.Max(p => p.Game.Turn) + 3;
            foreach (var p in t.Players) p.Game.Turns = last;
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "everybody comes out of the battle", 2600, 50);
        }

        /// <summary>A game that stood still (a load, another window) reads what came meanwhile without a frame over its steps.</summary>
        [TestCase(2000, true)]
        [TestCase(8900, false)]
        [TestCase(9000, true)]
        [TestCase(9500, false)]
        public void AfterAStallTheBattleCatchesUp(int ms, bool takeTurns)
        {
            using var t = new Table_(_dir, 3, takeTurns ? "{\"take_turns\":true}" : "{}", before: p => p.Game.Turns = 60);
            t.Fill(16);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed in a full room");
            t.Fight();
            for (int round = 0; round < 3; round++)
            {
                var p = t.Players[round];
                p.Frozen = true;
                for (int i = 0; i < ms / 16; i += 3)
                {
                    for (int k = i; k < i + 3; k++) for (uint id = 31; id < 43; id += 4) t.Relay(id + (uint)k % 4, 0, 1, PoseOf(k));
                    t.Frame(48);
                }
                p.Frozen = false;
                t.Frames(60);
            }
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
            TestContext.Out.WriteLine($"stall of {ms} ms: most steps {string.Join(" ", t.Players.Select(p => p.MostSteps))}");
            foreach (var p in t.Players) Assert.That(p.MostSteps, Is.LessThan(MostInAFrame), p.Name);
        }

        /// <summary>
        /// Taking turns, the game goes on to another's turn as soon as our player has chosen, and our menu has to be shut by
        /// then: else an honest player answers a turn that is not theirs, and is out of the battle. So the mod takes that in at
        /// once, also while it works through a pile of messages (a link that was late).
        /// </summary>
        [Test]
        public void OurMenuShutsWhenWeHaveChosenHoweverManyMessagesWait([Values("poses", "battle messages")] string what, [Values(1, 2, 4, 6, 10, 16)] int later)
        {
            using var t = new Table_(_dir, 4, "{\"take_turns\":true}");
            t.Fill(16);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed in a full room");
            var yuna = t["Yuna"];
            yuna.Idle = true;
            t.Fight();
            t.Until(() => yuna.Game.Menu >= 0, "her menu");
            yuna.Deaf = true;
            t.Frames(30);
            uint turn = (uint)yuna.Game.Turn;
            for (int i = 0; i < 900; i++)
            {
                if (what == "poses") t.Relay(31 + (uint)i % 12, 0, 1, PoseOf(i));
                else if (i < 300) t.Relay(new uint[] { 9, 12, 15 }[i % 3], 0, 3, Small(5, (9u << 16) + 1, turn, yuna.Game.Hashes[(int)turn - 1]));
            }
            yuna.Deaf = false;
            t.Frames(later);
            yuna.Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "everybody comes out of the battle");
            foreach (var p in t.Players) Assert.That(p.Game.Over, Is.True, p.Name + ": " + p.Said + p.Game.Aborted);
            t.Same();
        }

        /// <summary>
        /// What a player chose before the host took their seats counts in every game, the host's too, whose own the character
        /// is by the time the command is used: both come in one frame, or the turn is still some way ahead.
        /// </summary>
        [Test]
        public void WhatWasChosenBeforeASeatMovedCountsForItsNewPlayerToo([Values(2, 6)] int turn)
        {
            using var t = new Table_(_dir, 3);
            uint battle = (9u << 16) + 1;
            t[turn == 2 ? "Yuna" : "Tidus"].Idle = true;
            t.Fight();
            int at = turn == 2 ? 2 : 1;
            t.Until(() => t["Tidus"].Game.Turn == at && t["Wakka"].Game.Turn == at && t["Tidus"].Game.Waits >= 0, "all stand at turn " + at);
            t["Tidus"].Deaf = t["Wakka"].Deaf = true;
            byte[] block = AttackBlock(1);
            block[8] = 0x3A;
            t.Relay(7, 0, 3, Cmd(battle, (uint)turn, 1, block));
            t.Relay(9, 0xFFFFFFFF, 3, Small(10, battle, 7, 9));
            t["Tidus"].Deaf = t["Wakka"].Deaf = t["Tidus"].Idle = false;
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the two play on to the end");
            t.Same("Tidus", "Wakka");
            Assert.That(t["Tidus"].Game.Played, Does.Contain(turn + ":1:3a"));
        }

        /// <summary>
        /// The host gives a silent player's seats away while that player, who hears nothing, chooses and goes on. The others
        /// refuse the choice, so that player's game is another one from there: it must see that and leave, not play on.
        /// </summary>
        [Test]
        public void AChoiceTheOthersRefusedIsNoticedATurnLater()
        {
            using var t = new Table_(_dir, 2, "{\"turn_timeout_s\":0}");
            var yuna = t["Yuna"];
            yuna.Idle = true;
            t.Fight();
            t.Until(() => yuna.Game.Menu >= 0 && t["Tidus"].Game.Waits == 1, "all wait for Yuna");
            yuna.Deaf = true;
            t.Relay(9, 0xFFFFFFFF, 3, Small(10, (9u << 16) + 1, 7, 9)); // the host's word, before hers
            t.Frame();
            yuna.Game.Choose(0x3A);
            int turn = yuna.Game.Turn;
            t.Until(() => yuna.Game.Turn > turn, "her game goes on", 100);
            t.Frames(10);
            yuna.Deaf = false;
            t.Until(() => !yuna.Game.Shared, "she is out of it", 200);
            Assert.That(yuna.Game.Aborted, Is.EqualTo("the host took your characters over"));
            t.Until(() => t["Tidus"].Game.Over, "the host plays to the end");
            Assert.That(t["Tidus"].Game.Played, Does.Not.Contain("2:1:3a"));
            Assert.That(t.Players.All(p => !p.Log.Contains("DESYNC")), Is.True);
        }

        /// <summary>
        /// Everything at once, by the dice: games that stand still, links that are late, players who think too long, press
        /// Leave or drop out, a host who goes, settings that change, and bytes nobody would send. Whatever happens, no game is
        /// caught in a battle, and games that played it to its end together played the same one.
        /// </summary>
        [Test]
        public void WhateverHappensNobodyIsCaughtAndTheGamesStayEqual([Values(1, 3, 5, 6, 7, 8, 10, 12, 14, 15)] int seed)
        {
            var random = new System.Random(seed);
            int count = 2 + seed % 3;
            string settings = "{\"take_turns\":" + (seed % 2 == 0 ? "true" : "false") + ",\"turn_timeout_s\":" + (seed % 5 == 0 ? 0 : 10) + "}";
            using var t = new Table_(_dir, count, settings, before: p => { p.Game.Turns = 40; p.Game.LoadFrames = 1 + random.Next(300); });
            byte pick = 0x30;
            foreach (var p in t.Players) p.Pick = pick++;
            t.Fill(count + 1); // and one who watches, and sends the bytes nobody would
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
                    case 8 when random.Next(20) == 0 && p.Id != t.Host && !p.Frozen && left.Add(p.Name) | p.Text.Contains("Leave the room"):
                        did += $"{i} {p.Name} leaves the room\n";
                        p.Click("Leave the room");
                        break;
                    case 9: t.ToAll(FakeRelay.RoomUpdated(CoopMode, "{\"turn_timeout_s\":" + (5 + random.Next(20)) + "}")); break;
                    case 10: t.ToAll(FakeRelay.Body(0x93, w => { w.Write(p.Id); w.Write((byte)random.Next(4)); w.Write(1000u); }), p.Id); break;
                    case 11 when random.Next(40) == 0:
                        did += $"{i} the host is gone\n";
                        t.ToAll(FakeRelay.HostChanged(t.Players[1].Id), t.Host);
                        break;
                    case 12: case 13:
                        var junk = new byte[random.Next(3) == 0 ? 13 : random.Next(2) == 0 ? 86 : random.Next(1, 500)];
                        random.NextBytes(junk);
                        junk[0] = (byte)random.Next(12);
                        if (junk.Length > 5 && random.Next(3) > 0) BitConverter.GetBytes((9u << 16) + 1).CopyTo(junk, 1);
                        // (from who only watches: what a player says of their own turns they may say)
                        t.Relay(30, 0, 3, junk);
                        break;
                }
                t.Frame();
            }
            foreach (var p in t.Players) p.Frozen = p.Deaf = p.Idle = false;
            foreach (var p in t.Players) t.ToAll(FakeRelay.Body(0x93, w => { w.Write(p.Id); w.Write((byte)0); w.Write(0u); }), p.Id);
            t.Until(() => t.Players.All(p => !p.Game.Shared), "everybody is out of it\n" + did, 4000, 48);
            var together = t.Players.Where(p => p.Game.Over).ToList();
            foreach (var p in together)
                Assert.That(string.Join(" ", p.Game.Played), Is.EqualTo(string.Join(" ", together[0].Game.Played)), $"{p.Name} and {together[0].Name}\n{did}{p.Log}");
            // and who dropped out had played the same battle until then: all but the last turn, which may be why they did
            foreach (var a in t.Players)
                foreach (var b in t.Players)
                {
                    int same = Math.Min(a.Game.Played.Count - (a.Game.Over ? 0 : 1), b.Game.Played.Count - (b.Game.Over ? 0 : 1));
                    if (same > 0) Assert.That(string.Join(" ", a.Game.Played.Take(same)), Is.EqualTo(string.Join(" ", b.Game.Played.Take(same))), $"{a.Name} and {b.Name}\n{did}{a.Log}\n{b.Log}");
                }
            foreach (var p in t.Players)
            {
                Assert.That(p.Log, Does.Not.Contain("DESYNC"), p.Name + "\n" + did);
                Assert.That(p.MostSteps, Is.LessThan(MostInAFrame), p.Name);
                p.Game.Finish();
            }
            t.Frames(60);
            foreach (var p in t.Players) Assert.That(p.Game.Borrowed, Is.False, p.Name);
            TestContext.Out.WriteLine($"seed {seed}: {together.Count} of {count} to the end");
        }

        // ---- review 1: hostile, late and heavy traffic ----------------------------------------------------------------

        /// <summary>What the relay lets one member send: 600 messages and 2 MiB at once, then 300 and 1 MiB a second.</summary>
        private sealed class Allowance
        {
            private double _messages = 600, _bytes = 2 << 20;
            public bool Take(int size)
            {
                if (_messages < 1 || _bytes < size) return false;
                _messages--;
                _bytes -= size;
                return true;
            }

            public void Pass(double seconds)
            {
                _messages = Math.Min(600, _messages + 300 * seconds);
                _bytes = Math.Min(2 << 20, _bytes + (1 << 20) * seconds);
            }
        }

        /// <summary>The poses of a full room that walks about, fifteen a second each, for one frame.</summary>
        private static void Walk(Table_ t, int members, int frame, double fps)
        {
            for (int i = (int)(frame * 15.0 * (members - 2) / fps); i < (int)((frame + 1) * 15.0 * (members - 2) / fps); i++)
                t.Relay(31 + (uint)(i % (members - 4)), 0, 1, PoseOf(i));
        }

        private static void Quiet(Table_ t) { foreach (var p in t.Players) p.MostSteps = 0; }

        private static void InBudget(Table_ t, string what)
        {
            TestContext.Out.WriteLine($"{what}: most steps {string.Join(" ", t.Players.Select(p => p.MostSteps))}");
            foreach (var p in t.Players) Assert.That(p.MostSteps, Is.LessThan(MostInAFrame), p.Name + ": " + what);
        }

        /// <summary>Everybody is ready for another battle, some seconds later, as after the last one's results.</summary>
        private static void Again(Table_ t, int turns = 12)
        {
            t.Frames(50, 100);
            foreach (var p in t.Players)
            {
                p.Game.Finish();
                (p.Game.Turns, p.Game.TurnFrames, p.Game.Turn, p.Game.Over) = (turns, 0, 0, false);
                p.Game.Played.Clear();
                p.Game.Hashes.Clear();
            }
        }

        private static bool Muted(Player p) => p.Log.Contains("too much");

        /// <summary>Settings of the relay's full 4 KiB cost some thousand steps to read, whoever needs them (review 1, A1).</summary>
        [TestCase("list", 5000)]
        [TestCase("keys", 8100)]
        [TestCase("nested", 5000)]
        public void SettingsOf4KiBAreReadAtTheirPriceWhenABattleBegins(string kind, int start)
        {
            string s = "{\"turn_timeout_s\":10";
            if (kind == "keys") for (int i = 0; s.Length < 4070; i++) s += ",\"" + i.ToString("x") + "\":0";
            else
            {
                s += ",\"a\":[0";
                while (s.Length < (kind == "list" ? 4090 : 4084)) s += kind == "list" ? ",0" : ",[],{}";
                s += "]";
            }
            s += "}";
            Assert.That(s.Length, Is.InRange(4070, 4093));
            using var t = new Table_(_dir, 4, s, before: p => p.Game.StartSize = start);
            t.Fill(16);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t.Frames(100);
            Quiet(t);
            for (int n = 0; n < 5; n++)
            {
                t["Tidus"].Game.Encounter();
                for (int i = 0; i < 700 && !t.Players.All(p => p.Game.Over); i++)
                {
                    if (i == n) t.ToAll(FakeRelay.RoomUpdated(CoopMode, s + new string(' ', n % 4)));
                    for (int k = 0; k < 3; k++) t.Relay(31 + (uint)(i + k) % 12, 0, 1, PoseOf(i));
                    t.Frame();
                }
                t.Same();
                Again(t);
            }
            InBudget(t, $"settings of 4 KiB ({kind}), a Start of {start}");
        }

        /// <summary>The Start of the next battle comes while a guest is still in the last one, and hundreds of messages behind it (A2).</summary>
        [TestCase("one watcher", 1, 180)]
        [TestCase("the host", 0, 180)]
        [TestCase("six watchers", 6, 2)]
        [TestCase("twelve watchers", 12, 2)]
        public void WhatComesForTheNextBattleCostsNoFrameMoreThanItMay(string who, int senders, int seconds)
        {
            using var t = new Table_(_dir, 2, "{\"turn_timeout_s\":0}");
            t.Fill(16);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            var yuna = t["Yuna"];
            yuna.Idle = true;
            t.Fight();
            t.Until(() => yuna.Game.Menu >= 0, "her menu");
            uint next = (9u << 16) + 2;
            t["Tidus"].Frozen = true; // the host's game is another program from here
            byte[] start = t.Of(1).Single().Payload.ToArray();
            BitConverter.GetBytes(next).CopyTo(start, 1);
            t.Relay(9, 0, 3, start);
            t.Frames(10);
            Quiet(t);
            int sent = 0;
            for (int frame = 0; frame < seconds * 20; frame++)
            {
                if (senders == 0) { if (sent < 60 + frame / 20.0 * 3.8) { t.Relay(9, 0, 3, Small(3, next)); sent++; } }
                else for (uint s = 0; s < senders; s++) if (sent < senders * (120 + frame / 20.0 * 3.8)) { t.Relay(30 + s, 0, 3, Small(2, next)); sent++; }
                for (uint s = 0; seconds < 10 && s < 2 * senders; s++) { t.Relay(30 + s % (uint)senders, 0, 3, Small(2, next)); sent++; }
                t.Frame(50);
            }
            yuna.Game.Leave();
            t.Frames(120);
            Assert.That(sent, Is.GreaterThan(senders == 0 ? 700 : 240));
            Assert.That(Muted(yuna) && senders < 2, Is.False, "all within what a member may send");
            InBudget(t, sent + " messages behind the next Start, from " + who);
            if (seconds < 10) Assert.That(t.Of(2).Any(m => m.From == 7 && U32(m.Payload, 1) == next), Is.True, "and she plays the next one: " + yuna.Log);
        }

        /// <summary>
        /// Commands for turns far ahead take nobody's place: one player sends forty-eight of them once, and then everybody only
        /// plays, each game at its own pace (A3).
        /// </summary>
        [TestCase(false, 700, 75)]
        [TestCase(true, 700, 14)]
        [TestCase(false, 65, 14)]
        [TestCase(true, 65, 60)]
        [TestCase(false, 12, 120)]
        [TestCase(true, 12, 75)]
        public void CommandsForFarTurnsTakeNobodysPlace(bool takeTurns, int first, int pace)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":45,\"take_turns\":" + (takeTurns ? "true}" : "false}"), before: p => p.Game.Turns = 24);
            // (frames of 32 ms: a turn takes half as many)
            t["Tidus"].Game.TurnFrames = t["Yuna"].Game.TurnFrames = pace == 14 ? 5 : 30;
            t["Wakka"].Game.TurnFrames = pace / 2;
            t.Fight();
            for (int i = 0; i < 48; i++) t.Relay(7, 0, 3, Cmd((9u << 16) + 1, (uint)(first + 13 + i), 1, AttackBlock(1)));
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "it ends", 6000, 32);
            t.Same();
            Assert.That(t.Players.Any(Muted), Is.False, string.Join("\n", t.Players.Select(p => p.Log)));
            Assert.That((t.Of(9).Count, t.Of(10).Count), Is.EqualTo((0, 0)), "nobody drops out, and nobody is played for");
        }

        /// <summary>A guest far behind the others gets every command of theirs, many turns' worth of them, and ends in step.</summary>
        [Test]
        public void AGuestManyTurnsBehindMissesNoCommand([Values(false, true)] bool takeTurns)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10,\"take_turns\":" + (takeTurns ? "true}" : "false}"), before: p => { p.Game.Turns = 70; p.Game.TurnFrames = 10; });
            t.Fight();
            t["Wakka"].Frozen = true;
            t.Until(() => t["Tidus"].Game.Turn >= 60, "the others play on without him", 10000, 64);
            Assert.That(t["Wakka"].Game.Turn, Is.LessThan(10));
            t["Wakka"].Frozen = false;
            t.Until(() => t.Players.All(p => !p.Game.Shared), "it ends for all", 10000, 64);
            t.Same("Tidus", "Yuna");
            var wakka = t["Wakka"].Game;
            Assert.That(wakka.Over || wakka.Aborted != null, Is.True);
            int same = wakka.Over ? wakka.Played.Count : Math.Max(0, wakka.Played.Count - 1);
            Assert.That(wakka.Played.Take(same), Is.EqualTo(t["Tidus"].Game.Played.Take(same)), t["Wakka"].Log);
        }

        /// <summary>
        /// A player sends far more hashes than a game does, and then their command. Whose link is late gets it all at once, and
        /// judges it as the others did: by the relay's order and clock, not by when it came (A4).
        /// </summary>
        [TestCase("Tidus", 140)]
        [TestCase("Wakka", 140)]
        [TestCase("nobody", 140)]
        [TestCase("Tidus", 400)]
        [TestCase("Wakka", 100)]
        public void ALateLinkJudgesAFloodAsTheOthersDid(string late, int count)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}");
            var yuna = t["Yuna"];
            yuna.Idle = true;
            t.Fight();
            t.Until(() => t["Tidus"].Game.Waits == 1 && t["Wakka"].Game.Waits == 1, "all wait for Yuna");
            yuna.Frozen = true; // her game is another program from here
            uint battle = (9u << 16) + 1;
            if (late != "nobody") t[late].Deaf = true;
            for (int i = 0; i < count; i++) { t.Relay(7, 0, 3, Small(5, battle, 900, (uint)i)); t.Frame(48); }
            byte[] block = AttackBlock(1);
            block[8] = 0x3A;
            t.Relay(7, 0, 3, Cmd(battle, 2, 1, block));
            t.Frames(3);
            foreach (var p in t.Players) p.Deaf = false;
            t["Tidus"].Pick = t["Wakka"].Pick = 0x31;
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the two play it to the end together", 8000);
            t.Same("Tidus", "Wakka");
            foreach (string name in new[] { "Tidus", "Wakka" }) Assert.That(t[name].Log, Does.Not.Contain("DESYNC"), name);
            if (count == 140) Assert.That(t["Tidus"].Game.Played, Does.Contain("2:1:3a"), "in both games the command counts");
            Assert.That(t.Of(10).Select(m => m.From), Is.All.EqualTo(9u), "the host alone moves a seat");
        }

        /// <summary>One player floods with commands and hashes for the turns that are due, while the honest games' links are late by turns.</summary>
        [TestCase("commands", 10, 3)]
        [TestCase("commands", 30, 2)]
        [TestCase("commands", 60, 1)]
        [TestCase("mixed", 10, 1)]
        [TestCase("mixed", 30, 3)]
        [TestCase("mixed", 60, 2)]
        public void AFloodOfCommandsIsCutAtTheSamePlaceInEveryGame(string what, int fps, int seed)
        {
            var random = new System.Random(seed);
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => p.Game.Turns = 60);
            t.Fight();
            uint battle = (9u << 16) + 1;
            for (int f = 0; f < Math.Min(40 * fps, 550); f++)
            {
                for (int k = 0; k < 6; k++)
                {
                    uint turn = (uint)(t["Tidus"].Game.Turn + random.Next(4));
                    byte[] block = AttackBlock(1);
                    block[8] = (byte)(0x30 + random.Next(16));
                    t.Relay(7, 0, 3, what == "commands" || random.Next(2) == 0 ? Cmd(battle, Math.Max(1, turn), 1, block) : Small(5, battle, Math.Max(1, turn), 1));
                }
                foreach (string n in new[] { "Tidus", "Wakka" }) if (random.Next(20) == 0) t[n].Deaf = !t[n].Deaf;
                t.Frame(1000.0 / fps);
            }
            foreach (var p in t.Players) p.Deaf = false;
            t.Until(() => t.Players.All(p => !p.Game.Shared), "it ends", 4000, 32);
            var (a, b) = (t["Tidus"], t["Wakka"]);
            Assert.That(a.Game.Over && b.Game.Over, Is.True, "the two who only play do so to the end: " + a.Game.Aborted + " / " + b.Game.Aborted);
            Assert.That(string.Join(" ", b.Game.Played), Is.EqualTo(string.Join(" ", a.Game.Played)), a.Log + "\n----\n" + b.Log);
            Assert.That((a.Log + b.Log).Contains("with Wakka") || b.Log.Contains("with Tidus"), Is.False);
            InBudget(t, what + ", " + fps + " fps");
        }

        /// <summary>
        /// A seat that was another player's opens its menu only when the battle has come to it and nothing was chosen for it
        /// before: else the new player's menu could be quicker than the old one's command, in one game and not in the others.
        /// </summary>
        [Test]
        public void TheMenuOfASeatThatMovedOpensOnlyWhenNothingWasChosenForIt()
        {
            var lua = Libraries(WithSeats + "s = game({ 9, 7 }, 9, false) a = text(s:here(9)) s:move(7, 9)");
            Assert.That(Lua(lua, "a:sub(1, 26)"), Is.EqualTo("local remote local remote "), "Tidus and Auron are ours, Yuna and Kimahri hers");
            Assert.That(Lua(lua, "text(s:here(9)):sub(1, 26)"), Is.EqualTo("local remote local remote "), "hers are ours now, and wait");
            Assert.That(Lua(lua, "text(s:here(9, true)):sub(1, 24)"), Is.EqualTo("local local local local "), "until the battle asks");
            Assert.That((Lua(lua, "s:asks(1)"), Lua(lua, "s:asks(0)")), Is.EqualTo(("true", "false")));
        }

        /// <summary>
        /// A game that stood still for a hundred turns gets the host's messages of all that time at once. It may be too late for
        /// that battle, and then says so; the host is heard all the same, and the next battle is shared (A4).
        /// </summary>
        [TestCase(45, true)]
        [TestCase(100, false)]
        public void WhoStoodStillNeverShutsTheHostOut(int turns, bool takeTurns)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10,\"take_turns\":" + (takeTurns ? "true}" : "false}"), before: p => { p.Game.Turns = 300; p.Game.TurnFrames = 15; }); // (a turn a second)
            t.Fight();
            var yuna = t["Yuna"];
            yuna.Frozen = true;
            int from = t["Tidus"].Game.Turn;
            t.Until(() => t["Tidus"].Game.Turn >= from + turns, "the others play on", 15000, 64);
            yuna.Frozen = false;
            t.Frames(100, 32);
            Assert.That(yuna.Log, Does.Not.Contain("Tidus sends"), "an honest host is never taken for a flood");
            if (turns == 100)
            {
                Assert.That(yuna.Game.Shared, Is.False, "a hundred turns are too many to catch up with");
                Assert.That(yuna.Said, Does.Contain("Your game is too far behind the others."), "and she is told");
            }
            else Assert.That(yuna.Game.Shared, Is.True, yuna.Game.Aborted);
            foreach (var p in t.Players) (p.Game.Turns, p.Game.TurnFrames) = (t["Tidus"].Game.Turn + 2, 0);
            t.Until(() => t.Players.All(p => !p.Game.Shared), "it ends", 6000, 32);
            t.Same("Tidus", "Wakka");
            Again(t);
            t.Frames(60);
            Assert.That(yuna.Text, Does.Contain("Battles are shared."));
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the next one is everybody's");
            t.Same();
        }

        /// <summary>The host's game sends more than any does. Nobody plays on beside it unheard: the guests are let go and told why, and the next battle is shared.</summary>
        [Test]
        public void AHostWhoFloodsEndsTheSharingAndIsHeardAgainInTheNextBattle()
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => { p.Game.Turns = 40; p.Game.TurnFrames = 30; });
            t.Fight();
            for (int i = 0; i < 400; i++) t.Relay(9, 0, 3, Small(2, (9u << 16) + 1));
            t.Frames(120);
            foreach (string name in new[] { "Yuna", "Wakka" })
            {
                Assert.That(t[name].Game.Shared, Is.False, name);
                Assert.That(t[name].Said, Does.Contain("The host's game sends too much."), name + " is told why");
            }
            foreach (var p in t.Players) p.Game.TurnFrames = 0;
            t.Until(() => t["Tidus"].Game.Over, "the host plays its battle to the end", 8000);
            Again(t);
            t.Frames(100, 100);
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the next one is everybody's");
            t.Same();
        }

        /// <summary>Who was too loud in one battle is heard in the next: nothing of it outlives the battle.</summary>
        [Test]
        public void WhoWasTooLoudInOneBattleIsHeardInTheNext()
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}");
            foreach (var p in t.Players) p.Idle = true;
            t.Fight();
            for (int i = 0; i < 400; i++) t.Relay(7, 0, 3, Small(5, (9u << 16) + 1, 900, (uint)i));
            t.Until(() => t.Of(10).Count > 0, "the host takes Yuna's characters", 200);
            Assert.That(t["Tidus"].Log, Does.Contain("Yuna sends too much: the host plays for them."));
            foreach (var p in t.Players) p.Idle = false;
            t.Until(() => t.Players.All(p => !p.Game.Shared), "it ends", 8000);
            t.Same("Tidus", "Wakka");
            Again(t);
            int seats = t.Of(10).Count, commands = t.Of(4).Count(m => m.From == 7);
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the next one is everybody's");
            t.Same();
            Assert.That((t.Of(10).Count, t.Of(4).Count(m => m.From == 7) > commands), Is.EqualTo((seats, true)), "Yuna plays her own characters");
        }

        /// <summary>Made-up hashes use up no warning: when two honest games drift apart later, both say so (A4).</summary>
        [Test]
        public void MadeUpHashesDoNotHideARealSplit()
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => { p.Game.TurnFrames = 20; if (p.Name == "Wakka") p.Game.SplitAt = 7; });
            t.Fight();
            t.Until(() => t["Tidus"].Game.Turn == 3 && t["Wakka"].Game.Turn == 3, "the third turn");
            t.Relay(7, 0, 3, Small(5, (9u << 16) + 1, 2, 0xBAD));
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends", 8000);
            t.Frames(20);
            foreach (string name in new[] { "Tidus", "Wakka" })
            {
                Assert.That(t[name].Services.Toasts.Count(x => x.Contains("Out of step since turn 2")), Is.EqualTo(1), t[name].Said);
                Assert.That(t[name].Services.Toasts.Count(x => x.Contains("Out of step since turn 7")), Is.EqualTo(1), name + ": " + t[name].Said);
            }
            Assert.That(t["Tidus"].Log, Does.Contain("DESYNC at turn 7 with Wakka"));
            Assert.That(t["Wakka"].Log, Does.Contain("DESYNC at turn 7 with Tidus"));
        }

        /// <summary>
        /// The presence lane's settings flood, in a Co-op room: the host sends settings at the relay's limits while everybody walks
        /// about, with a battle and without one. The link stays open and what waits does not grow (A5).
        /// </summary>
        // (ten frames a second and sixteen members are the hard case: at thirty nothing waited after five seconds, nor at the end)
        [TestCase("4 KiB", 10, 16, false)]
        [TestCase("4 KiB", 10, 16, true)]
        [TestCase("4 KiB, never the same", 10, 16, false)]
        [TestCase("4 KiB, never the same", 10, 16, true)]
        [TestCase("small", 10, 8, true)]
        [TestCase("small", 10, 16, false)]
        [TestCase("4 KiB, never the same", 30, 8, true)]
        public void SettingsAtTheRelaysLimitsDoNotFillTheInboxInACoopRoom(string what, int fps, int count, bool fight)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => p.Game.Turns = 100000);
            t.Fill(count);
            foreach (var p in t.Players) p.Game.TurnFrames = fps;
            if (fight) t.Fight();
            Quiet(t);
            var allowed = new Allowance();
            int n = 0, early = 0, seconds = fps == 10 ? 16 : 12;
            for (int f = 0; f < seconds * fps; f++)
            {
                for (; ; n++)
                {
                    string text = what == "small" ? "{\"turn_timeout_s\":" + (10 + n % 90) + "}" : "{\"x\":\"" + new string('x', 4080 - (what == "4 KiB" ? 0 : n * 7 % 1900)) + "\"}";
                    byte[] one = FakeRelay.RoomUpdated(CoopMode, text);
                    if (!allowed.Take(one.Length)) break;
                    t.ToAll(one, 9);
                }
                allowed.Pass(1.0 / fps);
                Walk(t, count, f, fps);
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, $"{p.Name}: the link closed after {f / fps} s, {n} messages");
                if (f == 5 * fps) early = t.Players.Max(p => p.Link.Stats().Waiting);
            }
            int late = t.Players.Max(p => p.Link.Stats().Waiting);
            InBudget(t, $"settings ({what}), {count} members, {fps} fps, battle {fight}: {n} messages, waiting {early} after 5 s, {late} at the end");
            Assert.That(late, Is.LessThanOrEqualTo(Math.Max(early, 60)), "what waits grows until the link closes");
            if (!fight) return;
            Assert.That(t.Players.Select(p => p.Game.Shared), Is.All.True, string.Join(", ", t.Players.Select(p => p.Game.Aborted)));
            // (slower while it lasts: the made-up game plays a turn a second, and the worst of these floods lets one through in three or four)
            Assert.That(t.Players.Min(p => p.Game.Turn), Is.GreaterThan(seconds / 5), "and the battle goes on");
        }

        /// <summary>Somebody who only watches sends large bodies, on this channel or on another: the host's large Start is heard all the same (B1).</summary>
        [TestCase((byte)3, 33000, 1000)]
        [TestCase((byte)3, 9000, 2)]
        [TestCase((byte)4, 33000, 2)]
        [TestCase((byte)4, 9000, 1000)]
        public void AWatchersLargeBodiesKeepNoStartFromTheGuests(byte channel, int size, int perSecond)
        {
            using var t = new Table_(_dir, 3, before: p => p.Game.StartSize = 33000);
            t.Fill(16);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            var big = new byte[size];
            big[0] = 1;
            var allowed = new Allowance();
            const int fps = 20;
            int frame = 0;
            void Step()
            {
                for (int k = 0; k < Math.Max(1, perSecond / fps) && (perSecond >= fps || frame % (fps / perSecond) == 0) && allowed.Take(size + 27); k++) t.Relay(30, 0, channel, big);
                allowed.Pass(1.0 / fps);
                Walk(t, 16, frame++, fps);
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, p.Name + ": the link closed");
            }
            for (int battle = 0; battle < 2; battle++)
            {
                for (int i = 0; i < (battle == 0 ? 12 : 4) * fps; i++) Step();
                if (battle == 0) Quiet(t);
                t["Tidus"].Game.Encounter();
                for (int i = 0; i < 20 * fps && !t.Players.All(p => p.Game.Over); i++) Step();
                t.Same(); // (all three played it, from the start to the end)
                Again(t);
            }
            InBudget(t, $"bodies of {size} on channel {channel}, {perSecond} a second at most");
        }

        /// <summary>
        /// Yuna connected at the title; the room turns Co-op while Tidus's game stands still. Her second announce comes to him with
        /// the change, in one frame (B2).
        /// </summary>
        [Test]
        public void ASecondAnnounceThatComesWithTheChangeToCoopCounts([Values(false, true)] bool still)
        {
            using var t = new Table_(_dir, 2, join: false, before: p => { if (p.Name == "Yuna") p.Game.DataHash = 0; });
            t.Mode = 4;
            t.Join();
            t["Yuna"].Game.DataHash = t["Tidus"].Game.DataHash;
            t["Tidus"].Frozen = still;
            t.ToAll(FakeRelay.RoomUpdated(CoopMode, "{}"));
            t.Frames(60);
            t["Tidus"].Frozen = false;
            t.Until(() => t.Players.All(p => p.Game.Role != null), "both are armed", 200);
            t.Until(() => t["Tidus"].Text.Contains("Battles are shared."), "and he sees it", 60);
        }

        /// <summary>A guest's battle, another one already, ends before the others' does: she says so, and nobody waits for her (B3).</summary>
        [Test]
        public void AGuestWhoseBattleEndsFirstKeepsNobodyWaiting([Values(0, 45)] int limit, [Values(0, 40)] int turnFrames)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":" + limit + "}", before: p =>
            {
                (p.Game.Turns, p.Game.TurnFrames) = (20, turnFrames);
                if (p.Name == "Yuna") (p.Game.SplitAt, p.Game.Turns) = (3, 9);
            });
            t.Fight();
            t.Until(() => t["Yuna"].Game.Over, "hers ends");
            double at = t.Now;
            t.Until(() => t["Tidus"].Game.Turn >= 12 && t["Wakka"].Game.Turn >= 12, "the others are past the turn that was hers", 6000);
            Assert.That(t.Now - at, Is.LessThan(5000), "and did not wait for it");
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "they play it to the end");
            Assert.That(t["Wakka"].Game.Played, Is.EqualTo(t["Tidus"].Game.Played));
            Assert.That(t.Of(9).Select(m => (m.From, U32(m.Payload, 5))), Is.EqualTo(new[] { (7u, 4u) }), "Dropped, once: she has lost the battle's end");
            Assert.That(U32(t.Of(10).Single().Payload, 5), Is.EqualTo(7u));
        }

        /// <summary>The same floods with no battle running: a frame has more room to take messages then, and may do no more in all (B4).</summary>
        // (without a battle the kinds that are not here are dropped as the hashes are, step for step)
        [TestCase("announces", "watcher", 10)]
        [TestCase("announces", "host", 10)]
        [TestCase("hashes", "watcher", 10)]
        [TestCase("hashes", "host", 10)]
        [TestCase("Starts of 33 KiB", "watcher", 10)]
        [TestCase("Starts of 33 KiB", "host", 10)]
        [TestCase("Starts", "watcher", 10)]
        [TestCase("Starts", "host", 10)]
        [TestCase("bytes of a wrong length", "watcher", 10)]
        [TestCase("bytes of a wrong length", "host", 10)]
        [TestCase("all kinds and SetState", "watcher", 10)]
        [TestCase("all kinds and SetState", "host", 10)]
        [TestCase("announces", "watcher", 30)]
        [TestCase("all kinds and SetState", "host", 30)]
        public void AFloodInACoopRoomWithoutABattleStaysInItsBudget(string what, string who, int fps)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}");
            t.Fill(16);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed in a full room");
            uint from = who == "watcher" ? 30u : 9u;
            Quiet(t);
            var allowed = new Allowance();
            int n = 0;
            for (int frame = 0; frame < 8 * fps; frame++)
            {
                for (; ; n++)
                {
                    byte[] one = Flood(what, n, (9u << 16) + 1);
                    if (!allowed.Take(one.Length + 27)) break;
                    if (what == "announces") t.Relay(from, 0, 0xF0, Announce_(n));
                    else if (what == "all kinds and SetState" && n % 2 == 0) t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(from, "Player") { Ready = (byte)(n % 4) }), from);
                    else t.Relay(from, 0, 3, one);
                }
                allowed.Pass(1.0 / fps);
                Walk(t, 16, frame, fps);
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, p.Name + ": the link closed in frame " + frame);
            }
            InBudget(t, $"no battle, {what} from the {who}, {fps} fps, {n} messages");
        }

        // ---- review 2: what a frame takes from the link, at its price -------------------------------------------------

        /// <summary>
        /// The relay's words on who hosts, the i-th: two members of an older room who hand it to each other, or a host whose
        /// offers another player's game declines, again and again (a room with handover: HostPending, then HostSettled).
        /// </summary>
        private static byte[] HostWord(string kind, int i)
        {
            if (kind == "changed") return FakeRelay.HostChanged(i % 2 == 0 ? 7u : 9u);
            uint epoch = 1 + (uint)i / 2;
            return i % 2 == 0
                ? FakeRelay.Body(0x9B, w => { w.Write((ushort)0); w.Write(epoch); w.Write((byte)1); w.Write(9u); w.Write(7u); w.Write(8000u); })
                : FakeRelay.Body(0x9D, w => { w.Write((ushort)0); w.Write(epoch); w.Write((byte)0); w.Write(9u); w.Write((byte)3); w.Write(0u); });
        }

        /// <summary>Many words on who hosts in one frame, in a Co-op room and in a Wander room (C1).</summary>
        [Test, Pairwise]
        public void ABurstOfWordsOnWhoHostsStaysInItsBudget([Values("changed", "declined")] string kind, [Values("Wander", "Co-op", "Co-op, in a battle")] string room,
            [Values(3, 16)] int count, [Values(20, 40, 60, 128)] int burst)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":0}", join: false, before: p => { p.Game.Turns = 200; p.Game.TurnFrames = 60; });
            t.Mode = room == "Wander" ? (byte)4 : CoopMode;
            t.Join();
            if (count > 3) t.Fill(count);
            t.Frames(60);
            if (room.EndsWith("battle")) t.Fight();
            Quiet(t);
            int n = 0;
            for (int round = 0; round < 5; round++)
            {
                for (int i = 0; i < burst; i++) t.ToAll(HostWord(kind, n++));
                t.Frames(37);
            }
            InBudget(t, $"{burst} words on who hosts at once ({kind}), {room}, {count} members");
        }

        /// <summary>The same words as the relay brings them, 386 a second, to a game that stands still for a moment, as in a load (C1).</summary>
        [TestCase("changed", CoopMode, 16, 3000)]
        [TestCase("changed", (byte)4, 3, 3000)]
        [TestCase("changed", (byte)4, 16, 300)]
        [TestCase("changed", CoopMode, 3, 1000)]
        [TestCase("declined", CoopMode, 3, 300)]
        [TestCase("declined", (byte)4, 16, 1000)]
        [TestCase("declined", CoopMode, 16, 500)]
        [TestCase("declined", (byte)4, 3, 500)]
        [TestCase("declined", CoopMode, 3, 3000)]
        public void WhoStoodStillReadsTheWordsOnWhoHostsInItsBudget(string kind, byte mode, int count, int ms)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":0}", join: false);
            t.Mode = mode;
            t.Join();
            if (count > 3) t.Fill(count);
            t.Frames(60);
            Quiet(t);
            double owed = 0;
            int n = 0;
            void Step(double by = 16)
            {
                for (owed += 386 * by / 1000; owed >= 1; owed--) t.ToAll(HostWord(kind, n++));
                t.Frame(by);
            }
            for (int round = 0; round < 3; round++)
            {
                t["Wakka"].Frozen = true;
                for (int f = 0; f < ms / 48; f++) Step(48);
                t["Wakka"].Frozen = false;
                for (int f = 0; f < 90 + round * 7; f++) Step();
            }
            InBudget(t, $"words on who hosts ({kind}) after {ms} ms, mode {mode}, {count} members");
        }

        /// <summary>A Start for the three games, of a given size.</summary>
        private static byte[] StartOf(uint battle, int size) => Bytes(w =>
        {
            w.Write((byte)1); w.Write(battle); w.Write(50u); w.Write((byte)0); w.Write((byte)3);
            for (int slot = 0; slot < 31; slot++) w.Write(slot < 0x12 ? new uint[] { 9, 7, 12 }[slot % 3] : 0u);
            w.Write(new byte[size - 134]);
        });

        /// <summary>
        /// Starts just under the size a room's other messages may have, as many at once as a host may send before nobody hears
        /// it: every look at one costs by its length, and each is counted (C2).
        /// </summary>
        [TestCase(1, 8160, 60, false, 16)]
        [TestCase(5, 8160, 0, true, 16)]
        [TestCase(1, 4000, 60, true, 3)]
        [TestCase(5, 4000, 60, false, 3)]
        [TestCase(1, 4000, 0, false, 16)]
        [TestCase(5, 8160, 0, false, 3)]
        public void StartsOfAnySizeCostWhatIsCountedForThem(int starts, int size, int small, bool fight, int count)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":0}", before: p => { p.Game.Turns = 400; p.Game.TurnFrames = 30; });
            if (count > 3) t.Fill(count);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            if (fight) t.Fight();
            t["Tidus"].Frozen = true; // (his game is another program from here on)
            t.Frames(187, 48);
            Quiet(t);
            uint battle = (9u << 16) + 1;
            for (int round = 0; round < 2; round++)
            {
                for (int i = 0; i < small; i++) t.Relay(9, 0, 3, Small(5, battle, 900, (uint)i));
                for (int i = 0; i < starts; i++) t.Relay(9, 0, 3, StartOf(battle + 5 + (uint)(round * 10 + i), size));
                // (a second as a game runs, and then what is left of the relay's window in longer frames)
                for (int f = 0; f < 217 + round * 7; f++)
                {
                    if (count > 3) Walk(t, count, f, f < 60 ? 60 : 20);
                    t.Frame(f < 60 ? 16 : 48);
                }
                foreach (var p in t.Players) p.Game.Finish();
            }
            InBudget(t, $"{starts} Starts of {size} at once, {small} small before them, in a battle {fight}, {count} members");
        }

        /// <summary>The host floods the channel and begins one battle after another, each with a Start of 8,000 bytes (C2).</summary>
        [TestCase("announces", 10)]
        [TestCase("commands", 10)]
        [TestCase("Starts of 33 KiB", 10)]
        [TestCase("Starts", 10)]
        [TestCase("Ready, Go, End, Dropped and Seat", 10)]
        [TestCase("bytes of a wrong length", 10)]
        [TestCase("all kinds and SetState", 10)]
        [TestCase("hashes", 30)]
        public void AFloodWithStartsOf8000BytesInItStaysInItsBudget(string what, int fps)
        {
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => p.Game.StartSize = 8000);
            t.Fill(16);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed in a full room");
            Quiet(t);
            var allowed = new Allowance();
            int n = 0;
            for (int frame = 0; frame < 34 * fps; frame++)
            {
                for (; ; n++)
                {
                    byte[] one = Flood(what, n, (9u << 16) + 1);
                    if (!allowed.Take(one.Length + 27)) break;
                    if (what == "announces") t.Relay(9, 0, 0xF0, Announce_(n));
                    else if (what == "all kinds and SetState" && n % 2 == 0) t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(9, "Player") { Ready = (byte)(n % 4) }), 9);
                    else t.Relay(9, 0, 3, one);
                }
                allowed.Pass(1.0 / fps);
                Walk(t, 16, frame, fps);
                if (frame % (8 * fps) == 7 * fps) // (whatever became of the last one)
                {
                    foreach (var p in t.Players) { p.Game.Finish(); (p.Game.Turn, p.Game.Over) = (0, false); }
                    t["Tidus"].Game.Encounter();
                }
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, p.Name + ": the link closed in frame " + frame);
            }
            int began = t.Battle.Count(m => m.Payload[0] == 1 && m.Payload.Length == 8000);
            Assert.That(began, Is.GreaterThan(1), "battles began");
            InBudget(t, $"{what} and {began} battles from the host, {fps} fps, {n} messages");
        }

        /// <summary>
        /// Settings at the relay's limits, in a battle of a full room at 10 frames a second: 3,440 bytes use up the limit of messages,
        /// 4,080 that of bytes. A frame has to take on average what comes in one: what waits is what the first moment brought, and gets
        /// less (A5), until now and then nothing waits.
        /// </summary>
        [Test]
        public void MinutesOfSettingsAtTheRelaysLimitsCloseNoLink([Values(3440, 4080)] int size)
        {
            const int fps = 10, seconds = 80;
            string text = "{\"turn_timeout_s\":10,\"x\":\"" + new string('a', size - 30) + "\"}";
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => p.Game.Turns = 100000);
            t.Fill(16);
            foreach (var p in t.Players) p.Game.TurnFrames = fps;
            t.Fight();
            Quiet(t);
            var allowed = new Allowance();
            int n = 0, first = 0, most = 0, least = int.MaxValue;
            var minutes = new List<int>();
            for (int f = 0; f < seconds * fps; f++)
            {
                for (; ; n++)
                {
                    byte[] one = FakeRelay.RoomUpdated(CoopMode, text + new string(' ', n % 7));
                    if (!allowed.Take(one.Length)) break;
                    t.ToAll(one, 9);
                }
                allowed.Pass(1.0 / fps);
                Walk(t, 16, f, fps);
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, $"{p.Name}: the link closed after {f / fps} s; waiting each 20 s {string.Join(" ", minutes)}");
                int waits = t.Players.Max(p => p.Link.Stats().Waiting);
                if (f < 30 * fps) first = Math.Max(first, waits); else most = Math.Max(most, waits);
                if (f >= (seconds - 30) * fps) least = Math.Min(least, waits);
                if (f % (20 * fps) == 10 * fps) minutes.Add(waits);
            }
            InBudget(t, $"settings of {size} bytes for {seconds} s: {n} messages, waiting {first} at most in the first 30 s, {most} after, {least} at least in the last; each 20 s {string.Join(" ", minutes)}; turn {t.Players.Min(p => p.Game.Turn)}");
            Assert.That(most, Is.LessThan(200), "what waits does not grow: each 20 s " + string.Join(" ", minutes));
            Assert.That(least, Is.LessThanOrEqualTo(10), "and every now and then nothing does");
            Assert.That(t.Players.Select(p => p.Game.Shared), Is.All.True, string.Join(", ", t.Players.Select(p => p.Game.Aborted)));
            Assert.That(t.Players.Min(p => p.Game.Turn), Is.GreaterThan(seconds / 5), "and the battle goes on");
        }

        /// <summary>
        /// The room turns Co-op and the host walks into a battle while Yuna's game stands still: the change and the Start come to
        /// her in one frame, and she plays the battle with the others (C5).
        /// </summary>
        [Test]
        public void AStartThatComesWithTheChangeToCoopIsPlayed([Values(426, 8000, 33000)] int size, [Values(1, 3)] int changes)
        {
            using var t = new Table_(_dir, 3, join: false, before: p => p.Game.StartSize = size);
            t.Mode = 4;
            t.Join();
            t["Yuna"].Frozen = true;
            for (int i = 0; i < changes; i++) t.ToAll(FakeRelay.RoomUpdated(CoopMode, "{\"max_fiends\":" + (4 + i) + "}"));
            t.Until(() => t["Tidus"].Game.Role == "host", "the host is armed", 400);
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Of(1).Count > 0, "the Start is out", 200);
            t.Frame();
            Assert.That(t["Yuna"].Link.Stats().Waiting, Is.GreaterThan(changes), "and lies in her link, behind the change");
            t["Yuna"].Frozen = false;
            double at = t.Now;
            t.Until(() => t.Of(3).Count > 0, "Go");
            Assert.That(t.Now - at, Is.LessThan(5000), "nobody waits for her");
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "it ends");
            t.Same();
        }

        /// <summary>A change to Co-op that is taken back in the same frame leaves nothing behind: no Start is heard in a Wander room.</summary>
        [Test]
        public void AChangeToCoopThatIsTakenBackHearsNoStart([Values(426, 8000)] int size)
        {
            using var t = new Table_(_dir, 2, join: false);
            t.Mode = 4;
            t.Join();
            t.ToAll(FakeRelay.RoomUpdated(CoopMode, "{}"));
            t.Relay(9, 0, 3, StartOf((9u << 16) + 1, size));
            t.ToAll(FakeRelay.RoomUpdated(4, "{}"));
            t.Frames(60);
            Assert.That(t["Yuna"].Game.Calls, Has.None.Contains("start"), string.Join(" ", t["Yuna"].Game.Calls));
            Assert.That(t.Of(9), Is.Empty, "and none is declined");
            // and the next change is one like any other
            t.ToAll(FakeRelay.RoomUpdated(CoopMode, "{}"));
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "a battle is shared and ends");
            t.Same();
        }

        /// <summary>What still comes of a Co-op room that is left, its settings and its battles, is heard by nobody and does no harm.</summary>
        [Test]
        public void WhatStillComesOfARoomThatIsLeftIsNotHeard([Values(426, 8000)] int size)
        {
            using var t = new Table_(_dir, 2);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            var p = t["Yuna"];
            p.Coming.Enqueue(FakeRelay.RoomLeft(4));
            t.Frames(10);
            Assert.That(p.Game.Role, Is.Null, "she is out of the room");
            p.Game.Calls.Clear();
            for (int i = 0; i < 3; i++)
            {
                p.Coming.Enqueue(FakeRelay.RoomUpdated(CoopMode, "{}"));
                t.Relay(9, 7, 3, Small(5, (9u << 16) + 1, 1, 1));
                t.Relay(9, 7, 3, StartOf((9u << 16) + 1, size));
                t.Frames(10);
            }
            Assert.That(p.Game.Calls, Is.Empty, string.Join(" ", p.Game.Calls));
        }

        // ---- review 3 ----

        /// <summary>
        /// Long messages on the battle channel that are no Start, at the relay's limits, from who is heard in a battle. Each costs
        /// the most there is and counts like any other, so soon nobody hears the sender: no link closes, the host plays for a
        /// player who does it, and a host who does it has no guests any more (D1).
        /// </summary>
        [Test, Pairwise]
        public void LongMessagesThatAreNoStartCountForTheirSender([Values("player", "host")] string who, [Values(1500, 3440)] int size,
            [Values("3 members, 10 fps", "3 members, 15 fps", "16 members, 15 fps")] string room)
        {
            const int seconds = 20;
            int count = room.StartsWith("16") ? 16 : 3, fps = room.EndsWith("10 fps") ? 10 : 15;
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => p.Game.Turns = 100000);
            if (count > 3) t.Fill(count);
            foreach (var p in t.Players) p.Game.TurnFrames = fps;
            t.Fight();
            Quiet(t);
            uint from = who == "host" ? 9u : 7u;
            var others = t.Players.Where(p => p.Id != from).ToList();
            var payload = new byte[size - 27];
            payload[0] = 5; // (a Hash, by its first byte, and far too long for one)
            var allowed = new Allowance();
            int n = 0, most = 0;
            for (int f = 0; f < seconds * fps; f++)
            {
                for (; allowed.Take(size); n++) t.Relay(from, 0, 3, payload);
                allowed.Pass(1.0 / fps);
                if (count > 3) Walk(t, count, f, fps);
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, $"{p.Name}: the link closed after {f / fps} s, {n} messages");
                if (f >= seconds * fps / 2) most = Math.Max(most, others.Max(p => p.Link.Stats().Waiting));
            }
            InBudget(t, $"{size} bytes that are no Start from the {who}, {room}: {n} messages, waiting {most} at most in the second half, turns {string.Join(" ", t.Players.Select(p => p.Game.Turn))}");
            Assert.That(most, Is.LessThan(200), "what waits does not grow");
            foreach (var p in others) Assert.That(p.Services.Logs.Count(x => x.Contains("sends too much on the battle channel")), Is.EqualTo(1), p.Name + " hears no more of it:\n" + p.Log);
            if (who == "host")
            {
                foreach (var p in others) Assert.That((p.Game.Shared, p.Said.Contains("The host's game sends too much.")), Is.EqualTo((false, true)), p.Name + " is let go and told why");
                return;
            }
            Assert.That(t["Tidus"].Log, Does.Contain("Yuna sends too much: the host plays for them."));
            foreach (var p in others)
            {
                Assert.That(p.Game.Shared, Is.True, p.Name + ": " + p.Game.Aborted);
                Assert.That(p.Game.Turn, Is.GreaterThan(seconds / 5), p.Name + ": and the battle goes on");
            }
        }

        /// <summary>
        /// The host's settings at the relay's limits, with another mode each time, in a battle of a full room at 10 frames a second:
        /// only the newest wait, whatever their mode is. No link closes, what waits does not grow, and the last mode counts (D2).
        /// </summary>
        [TestCase(3440, CoopMode)]
        [TestCase(3600, (byte)4)]
        public void SettingsWhoseModeChangesEachTimeCloseNoLink(int size, byte last)
        {
            const int fps = 10, seconds = 60;
            string text = "{\"turn_timeout_s\":10,\"x\":\"" + new string('a', size - 30) + "\"}";
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => p.Game.Turns = 100000);
            t.Fill(16);
            foreach (var p in t.Players) p.Game.TurnFrames = fps;
            t.Fight();
            Quiet(t);
            var allowed = new Allowance();
            int n = 0, first = 0, most = 0;
            for (int f = 0; f < seconds * fps; f++)
            {
                for (; ; n++)
                {
                    byte[] one = FakeRelay.RoomUpdated(n % 2 == 0 ? (byte)4 : CoopMode, text + new string(' ', n % 7));
                    if (!allowed.Take(one.Length)) break;
                    t.ToAll(one, 9);
                }
                allowed.Pass(1.0 / fps);
                Walk(t, 16, f, fps);
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, $"{p.Name}: the link closed after {f / fps} s, {n} messages, waiting {first} at most in the first 30 s, {most} after");
                int waits = t.Players.Max(p => p.Link.Stats().Waiting);
                if (f < 30 * fps) first = Math.Max(first, waits); else most = Math.Max(most, waits);
            }
            InBudget(t, $"settings of {size} bytes with another mode each time for {seconds} s: {n} messages, waiting {first} at most in the first 30 s, {most} after; turn {t.Players.Min(p => p.Game.Turn)}");
            Assert.That(most, Is.LessThan(200), "what waits does not grow");
            Assert.That(t.Players.Select(p => p.Game.Shared), Is.All.True, string.Join(", ", t.Players.Select(p => p.Game.Aborted)));
            Assert.That(t.Players.Min(p => p.Game.Turn), Is.GreaterThan(seconds / 5), "and the battle goes on");
            // the last word is the one that counts, for the window and for the next battle
            t.ToAll(FakeRelay.RoomUpdated(last == 4 ? CoopMode : (byte)4, text));
            t.ToAll(FakeRelay.RoomUpdated(last, text + " "));
            foreach (var p in t.Players) p.Game.Turns = t.Players.Max(x => x.Game.Turn) + 3;
            t.Until(() => t.Players.All(p => p.Game.Over), "the battle ends");
            t.Frames(400);
            foreach (var p in t.Players)
            {
                Assert.That(p.Text, Does.Contain("Mode " + (last == 4 ? "Wander" : "Co-op")), p.Name);
                Assert.That(p.Game.Role, Is.EqualTo(last == 4 ? null : p.Id == 9 ? "host" : "guest"), p.Name);
            }
        }

        /// <summary>
        /// Long settings that overwrite each other while Yuna's game stands still, with a battle's Start behind them. When the last
        /// mode is Co-op she hears the Start and plays the battle; when it was taken back she hears none (D2, and C5 again).
        /// </summary>
        [Test]
        public void LongSettingsThatOverwriteEachOtherLoseNoChangeOfMode([Values("C", "W C", "C W C", "W C W C", "C W", "W C W")] string modes, [Values(426, 8000)] int size)
        {
            using var t = new Table_(_dir, 3, join: false, before: p => p.Game.StartSize = size);
            t.Mode = 4;
            t.Join();
            t["Yuna"].Frozen = true;
            bool coop = modes.EndsWith("C");
            int n = 0;
            foreach (string mode in modes.Split(' ')) t.ToAll(FakeRelay.RoomUpdated(mode == "C" ? CoopMode : (byte)4, "{\"x\":\"" + new string('a', 3000 + n++) + "\"}"));
            if (!coop)
            {
                t.Frames(60);
                t.Relay(9, 7, 3, StartOf((9u << 16) + 1, size)); // (one that was on its way when the change was taken back)
                t["Yuna"].Frozen = false;
                t.Frames(60);
                Assert.That(t["Yuna"].Game.Calls, Has.None.Contains("start"), string.Join(" ", t["Yuna"].Game.Calls));
                Assert.That(t.Of(9), Is.Empty, "and none is declined");
                foreach (var p in t.Players) Assert.That((p.Game.Role, p.Text.Contains("Mode Wander")), Is.EqualTo(((string)null, true)), p.Name);
                return;
            }
            t.Until(() => t["Tidus"].Game.Role == "host", "the host is armed", 400);
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Of(1).Count > 0, "the Start is out", 200);
            t.Frame();
            t["Yuna"].Frozen = false;
            double at = t.Now;
            t.Until(() => t.Of(3).Count > 0, "Go");
            Assert.That(t.Now - at, Is.LessThan(5000), "nobody waits for her");
            t.Until(() => t.Players.All(p => p.Game.Over || !p.Game.Shared), "it ends");
            t.Same();
        }

        // ---- review 4 ----

        /// <summary>
        /// The flood of long messages that are no Start, and one word of the relay that somebody else hosts now, a second after it began.
        /// While that word waits, a Start may come from anybody, but who floods stays unheard: the word is read, no link closes, and
        /// the shared battle ends for everybody (E1).
        /// </summary>
        [Test]
        public void AWordOnWhoHostsLetsNobodyBackInWhoFloods([Values("player", "host")] string who, [Values(10, 15)] int fps)
        {
            const int seconds = 20, size = 3440;
            using var t = new Table_(_dir, 3, "{\"turn_timeout_s\":10}", before: p => p.Game.Turns = 100000);
            foreach (var p in t.Players) p.Game.TurnFrames = fps;
            t.Fight();
            Quiet(t);
            uint from = who == "host" ? 9u : 7u;
            var others = t.Players.Where(p => p.Id != from).ToList();
            var payload = new byte[size - 27];
            payload[0] = 5;
            var allowed = new Allowance();
            int n = 0, most = 0;
            for (int f = 0; f < seconds * fps; f++)
            {
                if (f == fps) t.ToAll(FakeRelay.HostChanged(who == "host" ? 7u : 12u));
                for (; allowed.Take(size); n++) t.Relay(from, 0, 3, payload);
                allowed.Pass(1.0 / fps);
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That(p.Link.Over, Is.False, $"{p.Name}: the link closed after {f / fps} s, {n} messages");
                if (f >= seconds * fps / 2) most = Math.Max(most, others.Max(p => p.Link.Stats().Waiting));
            }
            InBudget(t, $"{size} bytes that are no Start from the {who}, {fps} fps, and another host after 1 s: {n} messages, waiting {most} at most in the second half");
            Assert.That(most, Is.LessThan(200), "what waits does not grow");
            foreach (var p in others) Assert.That(p.Services.Logs.Count(x => x.Contains("sends too much on the battle channel")), Is.EqualTo(1), p.Name + " hears no more of it:\n" + p.Log);
            foreach (var p in t.Players) Assert.That(p.Game.Shared, Is.False, p.Name + " has read who hosts now");
        }
    }
}
