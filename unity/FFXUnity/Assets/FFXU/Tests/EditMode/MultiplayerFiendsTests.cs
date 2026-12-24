// FFXU (lane mp-plugin-fiends): visible fiends and Hunt of the multiplayer mod. Its Lua libraries lib/fiends.lua and
// lib/hunt.lua run in a mod's sandbox, against bytes written here apart from the mod's own Lua, a clock and a floor of the
// test's own, and made-up versions of the calls that other lanes bring (API 61, 63 and 68).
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
    public sealed class MultiplayerFiendsTests
    {
        private const string Id = "multiplayer";
        private string _dir;
        private ModHost.Mod _mod;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-fiends-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>The mod's libraries in a mod's sandbox with <paramref name="main"/> in place of its main.lua.</summary>
        private Script Libraries(string main = "")
        {
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"));
            _mod = host.Find(Id);
            Assert.That(_mod.Running, Is.True, _mod.Error);
            return _mod.Script;
        }

        private static string Lua(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;

        // ---- the messages of channel 4 -------------------------------------------------------------------------------

        /// <summary>One fiend of a Set, as another client writes it.</summary>
        private struct Fiend
        {
            public ushort Id;
            public uint Label, Hunter;
            public float X, Y, Z, Facing;
            public byte Mood, Hidden;
        }

        private static Fiend At(ushort id, float x, float z, byte mood = 1, float facing = 0, uint label = 0x02630017, byte hidden = 0, float y = 0, uint hunter = 0) =>
            new Fiend { Id = id, Label = label, X = x, Y = y, Z = z, Facing = facing, Mood = mood, Hidden = hidden, Hunter = hunter };

        private static byte[] Payload(Action<BinaryWriter> fields)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) fields(w);
            return stream.ToArray();
        }

        /// <summary>A Set (kind 1), or with a target the same as a targeted one (kind 6), which ends in the player chased.</summary>
        private static byte[] Set(ushort room, uint? target, params Fiend[] fiends) => Payload(w =>
        {
            w.Write((byte)(target == null ? 1 : 6)); w.Write(room); w.Write((byte)fiends.Length);
            foreach (var f in fiends)
            {
                w.Write(f.Id); w.Write(f.Label); w.Write(f.X); w.Write(f.Y); w.Write(f.Z); w.Write(f.Facing);
                w.Write(f.Mood); w.Write(f.Hunter); w.Write(f.Hidden);
            }
            if (target != null) w.Write(target.Value);
        });

        private static byte[] Zone(ushort room, ushort map, params (byte Formation, byte Weight)[] formations) => Payload(w =>
        {
            w.Write((byte)4); w.Write(room); w.Write(map); w.Write((byte)formations.Length);
            foreach (var f in formations) { w.Write(f.Formation); w.Write(f.Weight); }
        });

        private static DynValue Decode(Script lua, byte[] payload) =>
            lua.Call(lua.DoString("return require('lib.fiends').decode"), DynValue.NewString(FakeRelay.Text(payload)));

        private static DynValue Encode(Script lua, DynValue message) =>
            lua.Call(lua.DoString("return require('lib.fiends').encode"), message.ToScalar());

        /// <summary>Decodes, encodes again to the same bytes, and gives what was read.</summary>
        private static Table RoundTrip(Script lua, byte[] payload, string what)
        {
            var got = Decode(lua, payload);
            Assert.That(got.ToScalar().Type, Is.EqualTo(DataType.Table), what + ": " + got);
            var again = Encode(lua, got).ToScalar();
            Assert.That(again.Type, Is.EqualTo(DataType.String), what);
            Assert.That(FakeRelay.Hex(again.String), Is.EqualTo(FakeRelay.Hex(payload)), what);
            return got.ToScalar().Table;
        }

        private static string Refused(Script lua, byte[] payload, string what)
        {
            var got = Decode(lua, payload);
            Assert.That(got.Type == DataType.Tuple && got.Tuple[0].IsNil(), Is.True, what + ": " + got);
            return got.Tuple[1].String;
        }

        [Test]
        public void ASetReadsFieldByFieldAndWritesTheSameBytes()
        {
            var lua = Libraries();
            // spelled out by hand: kind 1, room 0x00DF, one fiend: id 0x0102, label map 0x0263 formation 0x17, x 1, y -2,
            // z 0.5, facing 0, chasing, hunter 9, hidden
            const string hex = "01" + "df00" + "01" + "0201" + "17006302" + "0000803f" + "000000c0" + "0000003f" + "00000000" + "02" + "09000000" + "01";
            var set = RoundTrip(lua, FakeRelay.FromHex(hex), "by hand");
            Assert.That((set.Get("kind").Number, set.Get("room").Number, set.Get("fiends").Table.Length, set.Get("target").IsNil()), Is.EqualTo((1.0, 223.0, 1, true)));
            var f = set.Get("fiends").Table.Get(1).Table;
            Assert.That((f.Get("id").Number, f.Get("label").Number, f.Get("x").Number, f.Get("y").Number, f.Get("z").Number, f.Get("facing").Number),
                Is.EqualTo((258.0, (double)0x02630017, 1.0, -2.0, 0.5, 0.0)));
            Assert.That((f.Get("mood").Number, f.Get("hunter").Number, f.Get("hidden").Boolean), Is.EqualTo((2.0, 9.0, true)));

            Assert.That(FakeRelay.Hex(Set(0x00DF, null, At(0x0102, 1, 0.5f, 2, 0, 0x02630017, 1, -2, 9))), Is.EqualTo(hex), "the test's own writer");
            for (int n = 0; n <= 32; n++)
            {
                var many = Enumerable.Range(1, n).Select(i => At((ushort)i, i, -i, (byte)(i % 5), i / 8f)).ToArray();
                Assert.That(RoundTrip(lua, Set(7, null, many), n + " fiends").Get("fiends").Table.Length, Is.EqualTo(n));
            }
        }

        [Test]
        public void ATargetedSetEndsInOnePlayerForAllItsFiends()
        {
            var lua = Libraries();
            // the desktop mod's design: "the same set followed by a u32 target player ID", so 4 + 28 n + 4 bytes
            byte[] body = Set(7, 0xFFFFFFFE, At(1, 10, 20, 2), At(2, 30, 40, 2), At(3, 50, 60));
            Assert.That(body.Length, Is.EqualTo(4 + 3 * 28 + 4));
            var set = RoundTrip(lua, body, "targeted");
            Assert.That((set.Get("kind").Number, set.Get("target").Number, set.Get("fiends").Table.Length), Is.EqualTo((6.0, 4294967294.0, 3)));
            RoundTrip(lua, Set(7, 9, Enumerable.Range(1, 32).Select(i => At((ushort)i, i, i, 2)).ToArray()), "a full one");
        }

        [Test]
        public void SpawnZoneAndCarryReadAndWriteTheSameBytes()
        {
            var lua = Libraries();
            Assert.That(RoundTrip(lua, FakeRelay.FromHex("030201"), "spawn").Get("id").Number, Is.EqualTo(258));
            var zone = RoundTrip(lua, FakeRelay.FromHex("04" + "de00" + "0302" + "02" + "0003" + "ff01"), "zone");
            Assert.That((zone.Get("room").Number, zone.Get("map").Number, zone.Get("formations").Table.Length), Is.EqualTo((222.0, 515.0, 2)));
            var last = zone.Get("formations").Table.Get(2).Table;
            Assert.That((last.Get("formation").Number, last.Get("weight").Number), Is.EqualTo((255.0, 1.0)));
            Assert.That(RoundTrip(lua, Zone(7, 9), "an empty zone").Get("formations").Table.Length, Is.Zero);
            RoundTrip(lua, Zone(7, 9, Enumerable.Range(0, 16).Select(i => ((byte)i, (byte)(i + 1))).ToArray()), "a full zone");
            Assert.That(RoundTrip(lua, new byte[] { 5, 3 }, "carry").Get("formation").Number, Is.EqualTo(3));
            Assert.That(Lua(lua, "require('lib.fiends').decode('\\5\\255').formation == require('lib.fiends').BY_ZONE"), Is.EqualTo("true"));
        }

        [Test]
        public void TheEmptySetOfAHostWhoGivesUpTheRoleIsFourBytes()
        {
            var lua = Libraries();
            string empty = lua.DoString("return require('lib.fiends').empty(0x1DF)").String;
            Assert.That(FakeRelay.Hex(empty), Is.EqualTo("01" + "df01" + "00"));
            Assert.That(Decode(lua, FakeRelay.FromHex("01df0100")).Table.Get("fiends").Table.Length, Is.Zero);
        }

        [Test]
        public void TheRetiredKindIsPassedOverAndUnknownOnesAreNamed()
        {
            var lua = Libraries();
            foreach (string hex in new[] { "02", "0200", "02df000101", "02" + new string('f', 400) })
                Assert.That(Refused(lua, FakeRelay.FromHex(hex), hex), Is.EqualTo("retired"), hex);
            foreach (string hex in new[] { "00", "07", "ff0102" }) Assert.That(Refused(lua, FakeRelay.FromHex(hex), hex), Is.EqualTo("unknown"), hex);
            Assert.That(Refused(lua, new byte[0], "nothing"), Is.EqualTo("it is empty"));
        }

        [Test]
        public void AnyCutOrLongerMessageIsRefusedAndNeverRaises()
        {
            var lua = Libraries();
            foreach (byte[] body in new[]
                     {
                         Set(7, null, At(1, 1, 2), At(2, 3, 4)), Set(7, 9, At(1, 1, 2), At(2, 3, 4)), Set(7, 9), Set(7, null),
                         new byte[] { 3, 1, 0 }, Zone(7, 9, (1, 2), (3, 4)), new byte[] { 5, 1 },
                     })
            {
                string hex = FakeRelay.Hex(body);
                RoundTrip(lua, body, hex);
                for (int n = 1; n < body.Length; n++) Refused(lua, body.Take(n).ToArray(), hex + " cut at " + n);
                Refused(lua, body.Append((byte)0).ToArray(), hex + " and one more");
                Refused(lua, body.Concat(new byte[2000]).ToArray(), hex + " and 2000 more");
            }
            // the wrong count for the bytes there are, both ways
            byte[] lies = Set(7, null, At(1, 1, 2), At(2, 3, 4));
            foreach (byte n in new byte[] { 0, 1, 3, 32, 33, 255 }) { lies[3] = n; Refused(lua, lies, "a count of " + n); }
        }

        [Test]
        public void TooManyFiendsOrFormationsAreRefusedAlsoWhenTheirBytesAreThere()
        {
            var lua = Libraries();
            foreach (int n in new[] { 33, 64, 255 })
            {
                var many = Enumerable.Range(1, n).Select(i => At((ushort)i, i, i)).ToArray();
                Refused(lua, Set(7, null, many), n + " fiends");
                Refused(lua, Set(7, 9, many), n + " fiends with a target");
            }
            foreach (int n in new[] { 17, 255 }) Refused(lua, Zone(7, 9, new (byte, byte)[n]), n + " formations");
        }

        [Test]
        public void PlacesNoGameHasAndMoodsNobodyKnowsAreRefused()
        {
            var lua = Libraries();
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1000001f, -1000001f, float.MaxValue })
                foreach (uint? target in new uint?[] { null, 9 })
                {
                    Refused(lua, Set(7, target, At(1, 0, 0), At(2, bad, 0)), "x " + bad);
                    Refused(lua, Set(7, target, At(1, 0, 0), At(2, 0, 0, y: bad)), "y " + bad);
                    Refused(lua, Set(7, target, At(1, 0, 0), At(2, 0, bad)), "z " + bad);
                    Refused(lua, Set(7, target, At(1, 0, 0), At(2, 0, 0, facing: bad)), "facing " + bad);
                }
            RoundTrip(lua, Set(7, null, At(1, 1000000, -1000000)), "the farthest place");
            for (int mood = 0; mood < 256; mood++)
                if (mood <= 4) RoundTrip(lua, Set(7, null, At(1, 0, 0, (byte)mood)), "mood " + mood);
                else Refused(lua, Set(7, null, At(1, 0, 0, (byte)mood)), "mood " + mood);
        }

        [Test]
        public void NoiseIsReadOrRefusedAndNeverRaises([Values(1, 2, 3, 4)] int seed)
        {
            var lua = Libraries();
            var random = new System.Random(seed);
            for (int i = 0; i < 1500; i++)
            {
                byte[] body = new byte[random.Next(0, 80)];
                random.NextBytes(body);
                if (body.Length > 0) body[0] = (byte)random.Next(0, 8);
                if (body.Length > 3 && random.Next(2) == 0) body[3] = (byte)random.Next(0, 3);
                var got = Decode(lua, body);
                if (got.ToScalar().Type == DataType.Table) RoundTrip(lua, body, FakeRelay.Hex(body));
                else Assert.That(got.Tuple[1].Type, Is.EqualTo(DataType.String), FakeRelay.Hex(body));
            }
        }

        [TestCase("{ kind = 1, room = -1, fiends = {} }")]
        [TestCase("{ kind = 1, room = 7 }")]
        [TestCase("{ kind = 6, room = 7, fiends = {} }")]
        [TestCase("{ kind = 1, room = 7, fiends = { { id = 1, label = 1, x = 0/0, y = 0, z = 0, facing = 0, mood = 1 } } }")]
        [TestCase("{ kind = 1, room = 7, fiends = { { id = 1, label = 1, x = 0, y = 0, z = 0, facing = 0, mood = 5 } } }")]
        [TestCase("{ kind = 1, room = 7, fiends = { { id = 70000, label = 1, x = 0, y = 0, z = 0, facing = 0, mood = 1 } } }")]
        [TestCase("{ kind = 3 }")]
        [TestCase("{ kind = 4, room = 7, map = 1, formations = { { formation = 256, weight = 1 } } }")]
        [TestCase("{ kind = 5, formation = 1.5 }")]
        [TestCase("{ kind = 2 }")]
        [TestCase("{}")]
        public void WhatNobodyCouldReadIsNotWritten(string message)
        {
            var got = Libraries().DoString("return require('lib.fiends').encode(" + message + ")");
            Assert.That(got.ToScalar().IsNil(), Is.True, message + ": " + got);
        }

        /// <summary>
        /// The desktop mod's own messages, from a recording of a relay (lines of JSON with the frame bodies in hex), read
        /// where it lies and never copied here: a recording holds players' saves.
        /// </summary>
        [Test]
        public void TheDesktopModsOwnMessagesReadAndWriteByteForByte()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_FIENDS_RECORDING");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_FIENDS_RECORDING is unset (a relay recording with fiends in it)");
            var lua = Libraries();
            var seen = new Dictionary<byte, int>();
            var done = new HashSet<string>();
            foreach (string line in File.ReadLines(path))
            {
                if (!line.Contains("\"hex\"")) continue;
                string hex = (string)JObject.Parse(line)["hex"];
                // Relay: type, channel, target u32, flags, length u32; Relayed: type, from u32, channel, flags, seq, ms, length
                int at = hex.StartsWith("0604") ? 11 : hex.StartsWith("89") && hex.Length > 54 && hex.Substring(10, 2) == "04" ? 27 : 0;
                if (at == 0 || !done.Add(hex.Substring(2 * at))) continue;
                byte[] body = FakeRelay.FromHex(hex.Substring(2 * at));
                RoundTrip(lua, body, FakeRelay.Hex(body));
                seen[body[0]] = seen.TryGetValue(body[0], out int n) ? n + 1 : 1;
            }
            TestContext.Out.WriteLine(string.Join(", ", seen.OrderBy(x => x.Key).Select(x => "kind " + x.Key + ": " + x.Value)));
            Assert.That(seen.Keys, Is.SupersetOf(new byte[] { 1, 3, 4, 6 }));
        }
    }
}
