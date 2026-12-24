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
    }
}
