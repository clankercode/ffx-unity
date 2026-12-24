// FFXU (lane mp-plugin-coop): Co-op battles of the multiplayer mod. The battle channel's messages against bytes written
// here, apart from the mod's own Lua; the seat plan, the clocks and the lockstep rules as plain Lua; and whole mods joined
// by a scripted relay, each over a made-up ffxu.battle_sync (mod API 61, whose lane has not landed).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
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
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>A copy of the mod under <paramref name="root"/> with <paramref name="main"/> for its main.lua.</summary>
        private static string CopyMod(string root, string main)
        {
            string folder = Path.Combine(root, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            return Path.Combine(root, "mods");
        }

        /// <summary>The mod's libraries in a mod's sandbox, for a test to call into.</summary>
        private Script Libraries(string main = "")
        {
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(CopyMod(_dir, main));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host.Find(Id).Script;
        }

        private static string Lua(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;

        // ---- the battle channel's messages, as another client writes them ---------------------------------------------

        private const uint Battle = 0x00070003;

        private static byte[] Bytes(Action<BinaryWriter> write)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) write(w);
            return stream.ToArray();
        }

        /// <summary>The 13-byte message: kind, battle, A, B.</summary>
        private static byte[] Small(byte kind, uint battle, uint a = 0, uint b = 0) =>
            Bytes(w => { w.Write(kind); w.Write(battle); w.Write(a); w.Write(b); });

        /// <summary>A command: 86 bytes, its block's first byte the actor.</summary>
        private static byte[] Cmd(uint battle, uint turn, byte actor, byte[] block = null, int gil = 0) => Bytes(w =>
        {
            w.Write((byte)4); w.Write(battle); w.Write(turn); w.Write(actor);
            w.Write(block ?? PlainBlock(actor)); w.Write(gil);
        });

        private static byte[] PlainBlock(byte actor) { var b = new byte[0x48]; b[0] = actor; return b; }

        /// <summary>An attack: one group, the command 0x3000 at the first monster.</summary>
        private static byte[] AttackBlock(byte actor)
        {
            var b = PlainBlock(actor);
            b[3] = 1; b[9] = 0x30; b[0x12] = 0x10;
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

        private const string Able = "{ parity1 = true, parity2 = true, hash_no_cues = true, fiend_seats = false, overdrives = false, data_hash = '\\1\\2\\255' }";

        [Test]
        public void TheAnnounceSaysWhatThisGameCanAndItsData()
        {
            var lua = Libraries("Proto = require('lib.battle_proto') Announce = require('lib.ffxu_announce')");
            string Said() => FakeRelay.Hex(lua.DoString("return Announce.encode(Announce.FEATURES, Announce.DATA_HASH)").String);
            Assert.That(Said(), Is.EqualTo("46465855" + "01" + "00" + "00"), "no battle_sync: no feature, no hash");
            Assert.That(Lua(lua, "Announce.plays(1, 4)"), Is.EqualTo("false"));
            lua.DoString("Proto.advertise(Announce, " + Able + ")");
            var names = new[] { "coop", "parity1", "parity2", "hash_no_cues" };
            Assert.That(Said(), Is.EqualTo(FakeRelay.Hex(Bytes(w =>
            {
                w.Write(new byte[] { 0x46, 0x46, 0x58, 0x55, 1, (byte)names.Length });
                foreach (string name in names) FakeRelay.Str(w, name);
                w.Write(new byte[] { 3, 1, 2, 255 });
            }))));
            Assert.That(Lua(lua, "table.concat({ tostring(Announce.plays(1, 4)), tostring(Announce.plays(2, 4)), tostring(Announce.plays(3, 4)), tostring(Announce.plays(4, 4)) }, ' ')"),
                Is.EqualTo("true false false true"), "Co-op and Wander, no fiend modes");
            lua.DoString("Proto.advertise(Announce, nil)");
            Assert.That(Said(), Is.EqualTo("46465855" + "01" + "00" + "00"), "and nothing any more");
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

        [TestCase("nil", "Yuna does not play FFXU")]
        [TestCase("{ features = {}, data_hash = '' }", "Yuna's FFXU cannot share battles")]
        [TestCase("{ features = { coop = true, parity1 = true }, data_hash = '\\1\\2\\255' }", "Yuna's FFXU cannot share battles")]
        [TestCase("{ features = { coop = true, parity1 = true, parity2 = true }, data_hash = '\\9' }", "Yuna's game data is not the same as yours")]
        [TestCase("{ features = { coop = true, parity1 = true, parity2 = true }, data_hash = '\\1\\2\\255' }", "")]
        public void AMemberSharesBattlesOnlyWithFfxuAndTheSameData(string said, string why)
        {
            var lua = Libraries("Proto = require('lib.battle_proto')");
            Assert.That(lua.DoString("return Proto.bars(" + Able + ", { name = 'Yuna', ffxu = " + said + " }) or ''").String, Is.EqualTo(why));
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
            // a Switch comes to a second menu in the same turn: the same player's, and it is not counted
            Assert.That(Lua(lua, "table.concat({ s:point(7, 1), s:point(7, 5), s:point(8, 5) }, ' ')"), Is.EqualTo("12 12 9"));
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
            Assert.That((Row_("a", 0), Row_("a", 1), Row_("a", 2), Row_("a", 8), Row_("a", 7)), Is.EqualTo(("1000", "0100", "0010", "0100", "1000")));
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
    }
}
