// FFXU (lane mp-plugin-duels): duels, channel 9 of the relay. The multiplayer mod's lib/duels.lua (its messages, the records
// that travel, the way from a challenge to the Start) against bytes written here, apart from the mod's own Lua.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerDuelsTests
    {
        private const string Id = "multiplayer";
        private const uint Duel = 0x00070001;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-duels-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder()
        {
            try { MultiplayerModLoads.Unload(); }
            finally
            {
                if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            }
        }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>A mod host with the mod's libraries in the mod's sandbox, and <paramref name="main"/> in place of its main.lua.</summary>
        internal static ModHost Sandbox(string dir, string main)
        {
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            MultiplayerModLoads.Load(host, dir, main);
            return host;
        }

        private Script Libraries() => Sandbox(_dir, "").Find(Id).Script;

        private static string Hex(byte[] b) => FakeRelay.Hex(b);

        private static byte[] Bytes(Action<BinaryWriter> write)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) write(w);
            return stream.ToArray();
        }

        private static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

        /// <summary>A raw deflate stream, as another client's library makes it.</summary>
        private static byte[] Deflate(byte[] raw)
        {
            var packed = new MemoryStream();
            using (var d = new DeflateStream(packed, System.IO.Compression.CompressionLevel.Optimal, true)) d.Write(raw, 0, raw.Length);
            return packed.ToArray();
        }

        /// <summary>lib/duels.lua's own function on a payload: what it gives, and why not. It must never raise.</summary>
        private static (DynValue Got, string Why) Read(Script lua, string function, byte[] payload)
        {
            var both = lua.Call(lua.DoString("return require('lib.duels')." + function), DynValue.NewString(FakeRelay.Text(payload)));
            var got = both.ToScalar();
            string why = both.Type == DataType.Tuple && both.Tuple.Length > 1 ? both.Tuple[1].CastToString() : null;
            if (got.IsNil()) Assert.That(why, Is.Not.Null.And.Not.Empty, function + " says why: " + Hex(payload.Take(40).ToArray()));
            else Assert.That(got.Type, Is.EqualTo(DataType.Table), function);
            return (got, why);
        }

        private static (byte[] Bytes, string Why) Write(Script lua, string function, DynValue value)
        {
            var both = lua.Call(lua.DoString("return require('lib.duels')." + function), value);
            var got = both.ToScalar();
            if (got.IsNil()) return (null, both.Tuple[1].String);
            return (got.String.Select(c => (byte)c).ToArray(), null);
        }

        private static double N(DynValue table, string key) => table.Table.Get(key).Number;

        // ---- channel 9, the messages ---------------------------------------------------------------------------------

        private static byte[] Challenge(uint id = Duel, uint to = 9, byte mode = 0, byte bracket = 50, byte flags = 1, byte starter = 2, ushort recipe = 1) =>
            Bytes(w => { w.Write((byte)1); w.Write(id); w.Write(to); w.Write(mode); w.Write(bracket); w.Write(flags); w.Write(starter); w.Write(recipe); });
        private static byte[] Accept(uint id = Duel, byte starter = 2, ushort recipe = 1) =>
            Bytes(w => { w.Write((byte)2); w.Write(id); w.Write(starter); w.Write(recipe); });
        private static byte[] Decline(uint id = Duel, byte reason = 0) => Bytes(w => { w.Write((byte)3); w.Write(id); w.Write(reason); });
        private static byte[] Pick(uint id = Duel, byte seq = 0, byte chr = 0) => Bytes(w => { w.Write((byte)4); w.Write(id); w.Write(seq); w.Write(chr); });
        private static byte[] Packed(uint id, byte n, byte[] packed, uint? length = null) =>
            Bytes(w => { w.Write((byte)5); w.Write(id); w.Write(n); w.Write(length ?? (uint)packed.Length); w.Write(packed); });
        private static byte[] Records(byte[] team, uint id = Duel, byte n = 3) => Packed(id, n, Deflate(team));
        private static byte[] Rematch(uint id = Duel) => Bytes(w => { w.Write((byte)6); w.Write(id); });
        private static byte[] Ready(uint id = Duel) => Bytes(w => { w.Write((byte)7); w.Write(id); });

        private static readonly (string Name, byte[] Payload, string Lua)[] Messages =
        {
            ("challenge", Challenge(0xFFFF0102, 0xFFFFFFFE, 2, 100, 0x81, 5, 0xABCD),
                "{ kind = 1, id = 0xFFFF0102, to = 0xFFFFFFFE, mode = 2, bracket = 100, flags = 0x81, starter = 5, recipe = 0xABCD }"),
            ("accept", Accept(0x80000001, 4, 0x0102), "{ kind = 2, id = 0x80000001, starter = 4, recipe = 0x0102 }"),
            ("decline", Decline(reason: 8), "{ kind = 3, id = 0x70001, reason = 8 }"),
            ("pick", Pick(seq: 5, chr: 6), "{ kind = 4, id = 0x70001, seq = 5, chr = 6 }"),
            ("pass", Pick(seq: 3, chr: 0xFF), "{ kind = 4, id = 0x70001, seq = 3, chr = 0xFF }"),
            ("rematch", Rematch(), "{ kind = 6, id = 0x70001 }"),
            ("ready", Ready(), "{ kind = 7, id = 0x70001 }"),
        };

        [Test]
        public void EveryMessageIsWrittenAndReadByteForByte()
        {
            var lua = Libraries();
            foreach (var (name, payload, text) in Messages)
            {
                var message = lua.DoString("return " + text);
                Assert.That(Hex(Write(lua, "encode", message).Bytes), Is.EqualTo(Hex(payload)), name);
                var got = Read(lua, "decode", payload).Got;
                Assert.That(got.IsNil(), Is.False, name);
                Assert.That(got.Table.Pairs.Count(), Is.EqualTo(message.Table.Pairs.Count()), name + ": nothing more");
                foreach (var field in message.Table.Pairs)
                    Assert.That(got.Table.Get(field.Key).Number, Is.EqualTo(field.Value.Number), name + "." + field.Key.String);
            }
            Assert.That(Messages.Select(m => m.Payload.Length), Is.EqualTo(new[] { 15, 8, 6, 7, 7, 5, 5 }));
        }

        [Test]
        public void RecordsCarryADeflatedTeamBehindItsLength()
        {
            var lua = Libraries();
            byte[] raw = Enumerable.Range(0, 1000).Select(i => (byte)(i * 7)).ToArray();
            var got = Read(lua, "decode", Records(raw, 0x00030002, 2)).Got;
            Assert.That((N(got, "kind"), N(got, "id"), N(got, "n")), Is.EqualTo((5.0, (double)0x00030002, 2.0)));
            Assert.That(Hex(FakeRelay.FromHex(FakeRelay.Hex(got.Table.Get("team").String))), Is.EqualTo(Hex(raw)));
            byte[] again = Write(lua, "encode", got).Bytes;
            using var r = new BinaryReader(new MemoryStream(again));
            Assert.That((r.ReadByte(), r.ReadUInt32(), r.ReadByte()), Is.EqualTo(((byte)5, 0x00030002u, (byte)2)));
            Assert.That(r.ReadUInt32(), Is.EqualTo(again.Length - 10), "the length of the stream, which ends the message");
            var back = new MemoryStream();
            using (var d = new DeflateStream(new MemoryStream(again, 10, again.Length - 10), CompressionMode.Decompress)) d.CopyTo(back);
            Assert.That(Hex(back.ToArray()), Is.EqualTo(Hex(raw)));
        }

        [Test]
        public void AMessageThatIsNotExactlyItsLengthIsRefused()
        {
            var lua = Libraries();
            foreach (var (name, payload, _) in Messages.Append(("records", Records(new byte[700]), null)))
            {
                for (int size = 0; size < payload.Length; size++)
                    Assert.That(Read(lua, "decode", payload.Take(size).ToArray()).Got.IsNil(), Is.True, name + ", " + size + " bytes");
                foreach (byte tail in new byte[] { 0, 1, 0xFF })
                    Assert.That(Read(lua, "decode", payload.Append(tail).ToArray()).Got.IsNil(), Is.True, name + " and a byte " + tail);
            }
        }

        [Test]
        public void ValuesNoGameSendsAreRefused()
        {
            var lua = Libraries();
            void Refused(byte[] payload, string what) => Assert.That(Read(lua, "decode", payload).Got.IsNil(), Is.True, what);
            void Read_(byte[] payload, string what) => Assert.That(Read(lua, "decode", payload).Got.IsNil(), Is.False, what);
            for (int kind = 0; kind < 256; kind++)
                if (kind < 1 || kind > 7)
                    foreach (int size in new[] { 1, 5, 6, 7, 8, 15 })
                        Refused(new[] { (byte)kind }.Concat(Enumerable.Repeat((byte)1, size - 1)).ToArray(), "kind " + kind);
            for (int v = 0; v < 256; v++)
            {
                // the desktop mod reads these, so a later version's do not stop a duel at the codec: who acts on one looks at it
                Read_(Decline(reason: (byte)v), "reason " + v);
                Read_(Pick(chr: (byte)v), "character " + v);
                if (v >= 1 && v <= 3) Read_(Records(new byte[700], n: (byte)v), v + " records"); else Refused(Records(new byte[700], n: (byte)v), v + " records");
            }
            foreach (byte[] nobody in new[] { Challenge(0), Accept(0), Decline(0), Pick(0), Records(new byte[700], 0), Rematch(0), Ready(0) })
                Read_(nobody, "duel 0 reads, and is nobody's");
        }

        /// <summary>A deflate stream of this many bytes that holds little: empty stored blocks, then one with the rest.</summary>
        private static byte[] Stored(int length)
        {
            int empty = 400, rest = length - 5 * empty - 5;
            return Join(Join(Enumerable.Repeat(new byte[] { 0, 0, 0, 0xFF, 0xFF }, empty).ToArray()),
                new byte[] { 1, (byte)rest, (byte)(rest >> 8), (byte)~rest, (byte)(~rest >> 8) }, new byte[rest]);
        }

        [Test]
        public void ABombOrABrokenStreamInRecordsIsRefusedForLittleWork()
        {
            var host = Sandbox(_dir, "local d = require('lib.duels') PAYLOAD = '' ffxu.on('frame', function() GOT, WHY = d.decode(PAYLOAD) end)");
            var lua = host.Find(Id).Script;
            (bool Refused, string Why, long Steps) Take(byte[] payload)
            {
                lua.Globals.Set("PAYLOAD", DynValue.NewString(FakeRelay.Text(payload)));
                host.BeginFrame();
                host.Fire(ModEvent.Frame, 0.016);
                Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
                return (lua.Globals.Get("GOT").IsNil(), lua.Globals.Get("WHY").CastToString(), host.Find(Id).Budget.Steps);
            }
            byte[] good = Deflate(new byte[700]), bomb = Deflate(new byte[1 << 20]);
            Assert.That(bomb.Length, Is.LessThan(4096), "a MiB in one message the relay would carry");
            Assert.That(Take(Packed(Duel, 3, good)).Refused, Is.False);
            var most = Take(Packed(Duel, 3, Deflate(new byte[3211])));
            Assert.That(most.Refused, Is.False, "the longest team there is");
            Assert.That(Take(Packed(Duel, 3, Deflate(new byte[3212]))).Refused, Is.True, "a byte over it");
            var burst = Take(Packed(Duel, 3, bomb));
            Assert.That((burst.Refused, burst.Why), Is.EqualTo((true, "records: over the cap")));
            Assert.That(burst.Steps, Is.LessThan(2000), "it stops at the cap");
            foreach (var (what, payload) in new[]
                     {
                         ("bytes after the stream", Packed(Duel, 3, good.Append((byte)0).ToArray())),
                         ("a second stream", Packed(Duel, 3, Join(good, good))),
                         ("a stream cut short", Packed(Duel, 3, good.Take(good.Length - 1).ToArray())),
                         ("no stream", Packed(Duel, 3, new byte[0])),
                         ("no deflate", Packed(Duel, 3, Enumerable.Repeat((byte)0xFF, 64).ToArray())),
                         ("a length too long", Packed(Duel, 3, good, (uint)good.Length + 1)),
                         ("a length too short", Packed(Duel, 3, good, (uint)good.Length - 1)),
                         ("a length of 4 GiB", Packed(Duel, 3, good, uint.MaxValue)),
                         ("a good stream of 4,097 bytes", Packed(Duel, 3, Stored(4097))),
                     })
                Assert.That(Take(payload).Refused, Is.True, what);
            Assert.That(Take(Packed(Duel, 3, Stored(4096))).Refused, Is.False, "4,096 is the most");
            var worst = Take(Packed(Duel, 3, Hollow()));
            foreach (var (name, payload, _) in Messages) Assert.That(Take(payload).Steps, Is.LessThan(200), name);
            TestContext.Out.WriteLine($"records: {most.Steps} steps for the longest team, {burst.Steps} for a bomb, {worst.Steps} for empty blocks");
            Assert.That(worst.Refused, Is.True);
            Assert.That(worst.Steps, Is.LessThan(5000));
        }

        [Test]
        public void WhatWouldNotReadIsNotWritten()
        {
            var lua = Libraries();
            foreach (string bad in new[]
                     {
                         "{ kind = 0, id = 1 }", "{ kind = 8, id = 1 }", "{ id = 1 }", "{ kind = 7 }", "{ kind = 7, id = -1 }", "{ kind = 7, id = 1.5 }",
                         "{ kind = 7, id = 0x100000000 }", "{ kind = 7, id = 'x' }", "{ kind = 3, id = 1, reason = 256 }", "{ kind = 3, id = 1 }", "{ kind = 4, id = 1, seq = 0, chr = 256 }",
                         "{ kind = 4, id = 1, seq = 256, chr = 0 }", "{ kind = 1, id = 1, to = 2, mode = 0, bracket = 50, flags = 1, starter = 0, recipe = 65536 }",
                         "{ kind = 5, id = 1, n = 0, team = 'x' }", "{ kind = 5, id = 1, n = 4, team = 'x' }", "{ kind = 5, id = 1, n = 1 }", "{ kind = 5, id = 1, n = 1, team = ('x'):rep(3212) }",
                     })
            {
                var (written, why) = Write(lua, "encode", lua.DoString("return " + bad));
                Assert.That(written, Is.Null, bad);
                Assert.That(why, Is.Not.Empty, bad);
            }
        }

        [Test]
        public void NoiseNeverRaisesAndWhatReadsIsWrittenTheSame([Values(1, 2, 3)] int seed)
        {
            var lua = Libraries();
            var random = new System.Random(seed);
            var seeds = Messages.Select(m => m.Payload).Append(Records(new byte[700])).ToArray();
            int read = 0;
            for (int i = 0; i < 1500; i++)
            {
                byte[] payload;
                if (i % 3 == 0) { payload = new byte[random.Next(0, 40)]; random.NextBytes(payload); if (payload.Length > 0) payload[0] = (byte)random.Next(0, 9); }
                else
                {
                    payload = (byte[])seeds[random.Next(seeds.Length)].Clone();
                    for (int n = random.Next(1, 4); n > 0; n--) payload[random.Next(payload.Length)] = (byte)random.Next(256);
                }
                var got = Read(lua, "decode", payload).Got;
                if (got.IsNil()) continue;
                read++;
                Assert.That(payload[0], Is.InRange(1, 7));
                if (payload[0] != 5) Assert.That(Hex(Write(lua, "encode", got).Bytes), Is.EqualTo(Hex(payload)));
            }
            Assert.That(read, Is.GreaterThan(100), "some of it reads");
        }

        // ---- a team's records, and the opponent block of a duel's Start ------------------------------------------------

        private const int PlySave = 0x94, Gear = 0x16;

        private static byte[] Run(int length, int from) => Enumerable.Range(0, length).Select(i => (byte)(from + i)).ToArray();

        /// <summary>The sums of a character: HP and MP, eight stats.</summary>
        private static byte[] Sums(uint hp = 1870, uint mp = 102, byte stat = 27) =>
            Bytes(w => { w.Write(hp); w.Write(mp); for (int i = 0; i < 8; i++) w.Write((byte)(stat + i)); });

        /// <summary>One character as another client writes it. The ply_save's bytes 0x2D and 0x2E name the weapon and the armour
        /// worn (0xFF: none), whose records lead the lists of what is owned.</summary>
        private static byte[] Record(byte chr, int weapons = 2, int armours = 1, byte? saidWeapons = null, byte? saidArmours = null, byte[] sums = null,
            byte[] weapon = null, byte[] armour = null, byte? wears = null, byte? bears = null)
        {
            byte[] ply = Run(PlySave, chr * 16);
            ply[0x2D] = wears ?? (byte)(weapons > 0 ? 0x11 : 0xFF);
            ply[0x2E] = bears ?? (byte)(armours > 0 ? 0x12 : 0xFF);
            byte[] Piece(int kind, int i) => Run(Gear, chr * 40 + kind * 20 + i);
            return Join(new[] { chr }, ply, weapon ?? (weapons > 0 ? Piece(1, 0) : new byte[Gear]), armour ?? (armours > 0 ? Piece(2, 0) : new byte[Gear]),
                Run(12, 60), Run(0x14, 80), sums ?? Sums(),
                new[] { saidWeapons ?? (byte)weapons }, Join(Enumerable.Range(0, weapons).Select(i => Piece(1, i)).ToArray()),
                new[] { saidArmours ?? (byte)armours }, Join(Enumerable.Range(0, armours).Select(i => Piece(2, i)).ToArray()));
        }

        private static readonly byte[] Bag = Join(Bytes(w => { for (int i = 0; i < 0x70; i++) w.Write((ushort)(i < 5 ? 0x2001 + i : 0xFF)); }), Run(0x70, 1));

        private static byte[] Team(params byte[][] records) => Raw(2, (byte)records.Length, records);
        private static byte[] Raw(byte version, byte n, params byte[][] records) => Join(new[] { version, n }, Join(records), Run(0x20, 0), Bag);
        private static byte[] Of(params int[] characters) => Team(characters.Select(c => Record((byte)c)).ToArray());

        private static byte[] Block(byte[] team, byte[] ours = null, byte mode = 0, byte bracket = 50, uint id = Duel, byte flags = 0, byte? said = null, byte[] sums = null)
        {
            ours ??= new byte[] { 0, 2, 5 };
            return Join(Bytes(w => { w.Write(mode); w.Write(bracket); w.Write(id); w.Write(said ?? (byte)ours.Length); w.Write(ours); w.Write(flags); }),
                sums ?? Join(ours.Select(c => Sums(100u + c, 10)).ToArray()), team);
        }

        [Test]
        public void ATeamIsReadFieldByFieldAndWrittenTheSame()
        {
            var lua = Libraries();
            byte[] raw = Of(1, 3, 6);
            var team = Read(lua, "decode_team", raw).Got.Table;
            Assert.That((Lua(team, "shared"), Lua(team, "bag_ids"), Lua(team, "bag_counts")),
                Is.EqualTo((Hex(Run(0x20, 0)), Hex(Bag.Take(0xE0).ToArray()), Hex(Bag.Skip(0xE0).ToArray()))));
            var records = team.Get("records").Table;
            Assert.That(records.Length, Is.EqualTo(3));
            for (int i = 0; i < 3; i++)
            {
                int chr = new[] { 1, 3, 6 }[i];
                var r = records.Get(i + 1).Table;
                byte[] written = Record((byte)chr);
                Assert.That(r.Get("chr").Number, Is.EqualTo(chr));
                int at = 1;
                foreach (var (field, length) in new[] { ("ply_save", 0x94), ("weapon", 0x16), ("armour", 0x16), ("abi_map", 12), ("name", 0x14) })
                {
                    Assert.That(Lua(r, field), Is.EqualTo(Hex(written.Skip(at).Take(length).ToArray())), field);
                    at += length;
                }
                Assert.That((r.Get("hp").Number, r.Get("mp").Number), Is.EqualTo((1870.0, 102.0)));
                Assert.That(r.Get("stats").Table.Values.Select(v => v.Number), Is.EqualTo(new double[] { 27, 28, 29, 30, 31, 32, 33, 34 }));
                Assert.That((Lua(r, "weapons"), Lua(r, "armours")), Is.EqualTo((Hex(Join(Run(Gear, chr * 40 + 20), Run(Gear, chr * 40 + 21))), Hex(Run(Gear, chr * 40 + 40)))));
            }
            Assert.That(Hex(Write(lua, "encode_team", DynValue.NewTable(team)).Bytes), Is.EqualTo(Hex(raw)));
        }

        private static string Lua(Table table, string field) => FakeRelay.Hex(table.Get(field).String);

        [Test]
        public void EveryShapeOfTeamGoesThereAndBack()
        {
            var lua = Libraries();
            foreach (var (what, raw, length) in new[]
                     {
                         ("one character with no gear", Team(Record(4, 0, 0)), 613), ("two", Of(0, 6), -1), ("sixteen of each", Team(Record(5, 16, 16)), -1),
                         ("the longest there is", Team(Record(0, 16, 16), Record(1, 16, 16), Record(2, 16, 16)), 3211),
                         ("sums as large as they go", Team(Record(3, sums: Sums(0x7FFFFFFF, 0x7FFFFFFF, 248))), -1),
                         ("gear owned and none worn", Team(Record(3, 2, 2, weapon: new byte[Gear], armour: new byte[Gear], wears: 0xFF, bears: 0xFF)), -1),
                     })
            {
                if (length > 0) Assert.That(raw.Length, Is.EqualTo(length), what);
                var got = Read(lua, "decode_team", raw);
                Assert.That(got.Got.IsNil(), Is.False, what + ": " + got.Why);
                Assert.That(Hex(Write(lua, "encode_team", got.Got).Bytes), Is.EqualTo(Hex(raw)), what);
            }
        }

        private static IEnumerable<(string What, byte[] Raw)> BadTeams()
        {
            foreach (byte version in new byte[] { 0, 1, 3, 255 }) yield return ("version " + version, Raw(version, 1, Record(0)));
            yield return ("nobody", Raw(2, 0));
            yield return ("four", Of(0, 1, 2, 3));
            yield return ("255 said, one there", Raw(2, 255, Record(0)));
            yield return ("two said, one there", Raw(2, 2, Record(0)));
            yield return ("one said, two there", Raw(2, 1, Record(0), Record(1)));
            yield return ("a character twice", Of(1, 1));
            yield return ("a character twice, apart", Of(1, 2, 1));
            foreach (byte chr in new byte[] { 7, 8, 0x7F, 0xFF }) yield return ("character " + chr, Team(Record(chr, 0, 0)));
            yield return ("seventeen weapons", Team(Record(0, 17, 0)));
            yield return ("seventeen pieces of armour", Team(Record(0, 0, 17)));
            yield return ("255 weapons said", Team(Record(0, 2, 1, saidWeapons: 255)));
            yield return ("255 pieces of armour said", Team(Record(0, 2, 1, saidArmours: 255)));
            yield return ("HP over 31 bits", Team(Record(0, sums: Sums(0x80000000))));
            yield return ("MP over 31 bits", Team(Record(0, sums: Sums(1, 0xFFFFFFFF))));
            yield return ("the weapon worn is not the first", Team(Record(0, weapon: Run(Gear, 200))));
            yield return ("the armour worn is not the first", Team(Record(0, armour: Run(Gear, 200))));
            yield return ("a weapon worn, none owned", Team(Record(0, 0, 0, wears: 0x11)));
            yield return ("armour worn, none owned", Team(Record(0, 0, 0, bears: 0)));
            foreach (byte tail in new byte[] { 0, 1, 0xFF }) yield return ("a byte " + tail + " after it", Of(0).Append(tail).ToArray());
        }

        [Test]
        public void ATeamNoGameSendsIsRefused()
        {
            var lua = Libraries();
            foreach (var (what, raw) in BadTeams())
            {
                Assert.That(Read(lua, "decode_team", raw).Got.IsNil(), Is.True, what);
                Assert.That(Read(lua, "decode_block", Block(raw, new byte[] { 6 })).Got.IsNil(), Is.True, "in a block: " + what);
            }
            byte[] whole = Of(1, 3, 6);
            for (int size = 0; size < whole.Length; size++)
                Assert.That(Read(lua, "decode_team", whole.Take(size).ToArray()).Got.IsNil(), Is.True, size + " bytes");
        }

        [Test]
        public void TheOpponentBlockIsReadFieldByFieldAndWrittenTheSame()
        {
            var lua = Libraries();
            Assert.That(lua.DoString("return require('lib.duels').STAGE_LABEL").Number, Is.EqualTo(0x01A90005));
            byte[] raw = Block(Of(1, 3, 6));
            var got = Read(lua, "decode_block", raw).Got;
            Assert.That(new[] { "mode", "bracket", "id", "flags" }.Select(f => N(got, f)), Is.EqualTo(new double[] { 0, 50, Duel, 0 }));
            Assert.That(got.Table.Get("chars").Table.Values.Select(v => v.Number), Is.EqualTo(new double[] { 0, 2, 5 }));
            var sums = got.Table.Get("sums").Table;
            Assert.That(sums.Values.Select(v => (N(v, "hp"), N(v, "mp"), v.Table.Get("stats").Table.Get(8).Number)),
                Is.EqualTo(new[] { (100.0, 10.0, 34.0), (102.0, 10.0, 34.0), (105.0, 10.0, 34.0) }));
            Assert.That(Hex(Write(lua, "encode_team", got.Table.Get("team")).Bytes), Is.EqualTo(Hex(Of(1, 3, 6))));
            Assert.That(Hex(Write(lua, "encode_block", got).Bytes), Is.EqualTo(Hex(raw)));
            foreach (byte[] other in new[] { Block(Of(2), new byte[] { 4 }, bracket: 0), Block(Of(0, 1), new byte[] { 6, 5 }, bracket: 100, id: 0xFFFFFFFF), Block(Of(1, 3), flags: 0x80) })
                Assert.That(Hex(Write(lua, "encode_block", Read(lua, "decode_block", other).Got).Bytes), Is.EqualTo(Hex(other)));
        }

        [Test]
        public void ABlockThatIsNoDuelIsRefused()
        {
            var lua = Libraries();
            byte[] them = Of(1, 3, 6);
            var bad = new List<(string, byte[])>
            {
                ("mode 1", Block(them, mode: 1)), ("mode 255", Block(them, mode: 255)), ("aeons", Block(them, flags: 1)), ("flag 0x40", Block(them, flags: 0x40)), ("aeons and Auto-Life", Block(them, flags: 0x81)),
                ("duel 0", Block(them, id: 0)), ("nobody of the challenger's", Block(them, new byte[0])), ("four of them", Block(them, new byte[] { 0, 2, 4, 5 })),
                ("255 said", Block(them, said: 255)), ("two said, three there", Block(them, said: 2)), ("one twice", Block(them, new byte[] { 0, 2, 0 })),
                ("character 7", Block(them, new byte[] { 7 })), ("one on both teams", Block(them, new byte[] { 0, 3 })),
                ("HP over 31 bits", Block(them, new byte[] { 0 }, sums: Sums(0x80000000))), ("MP over 31 bits", Block(them, new byte[] { 0 }, sums: Sums(1, 0x80000000))),
                ("a sum missing", Block(them, new byte[] { 0, 2 }, sums: Sums())), ("a byte more", Block(them).Append((byte)0).ToArray()),
            };
            foreach (var (what, raw) in bad) Assert.That(Read(lua, "decode_block", raw).Got.IsNil(), Is.True, what);
            byte[] whole = Block(them);
            for (int size = 0; size < whole.Length; size++)
                Assert.That(Read(lua, "decode_block", whole.Take(size).ToArray()).Got.IsNil(), Is.True, size + " bytes");
        }

        [Test]
        public void ATeamOrABlockThatWouldNotReadIsNotWritten()
        {
            var lua = Libraries();
            lua.Globals.Set("RAW", DynValue.NewString(FakeRelay.Text(Block(Of(1, 3), new byte[] { 0, 2 }))));
            foreach (var (function, change) in new[]
                     {
                         ("team", "team.records = {}"), ("team", "team.records[3], team.records[4] = team.records[1], team.records[2]"), ("team", "team.records[2] = team.records[1]"),
                         ("team", "team.records = nil"), ("team", "team.records[1] = 5"), ("team", "team.records[1].chr = 7"), ("team", "team.records[1].chr = nil"),
                         ("team", "team.records[1].ply_save = 'short'"), ("team", "team.records[1].ply_save = ('\\u{100}'):rep(0x94)"), ("team", "team.records[1].name = nil"),
                         ("team", "team.records[1].weapon = ('x'):rep(22)"), ("team", "team.records[1].weapons = ''"), ("team", "team.records[1].weapons = team.records[1].weapons .. 'x'"),
                         ("team", "team.records[1].weapons = team.records[1].weapon:rep(17)"), ("team", "team.records[1].weapons = {}"), ("team", "team.records[1].armours = nil"),
                         ("team", "team.records[1].hp = 0x80000000"), ("team", "team.records[1].mp = -1"), ("team", "team.records[1].stats[8] = nil"),
                         ("team", "team.records[1].stats[1] = 256"), ("team", "team.shared = ''"), ("team", "team.bag_ids = team.bag_counts"), ("team", "team.bag_counts = nil"),
                         ("block", "block.mode = 1"), ("block", "block.id = 0"), ("block", "block.bracket = 256"), ("block", "block.bracket = nil"), ("block", "block.chars = {}"),
                         ("block", "block.chars[2] = 3"), ("block", "block.chars[2] = 0"), ("block", "block.chars[1] = 7"), ("block", "block.sums[2] = nil"),
                         ("block", "block.sums[1].hp = 2^31"), ("block", "block.team = nil"), ("block", "block.team.records[1].chr = 0"),
                     })
            {
                string code = "local d = require('lib.duels') local block = d.decode_block(RAW) local team = block.team " + change + " return ";
                var both = lua.DoString(code + "d.encode_" + function + "(" + function + ")");
                Assert.That(both.Type == DataType.Tuple && both.Tuple[0].IsNil() && !string.IsNullOrEmpty(both.Tuple[1].CastToString()), Is.True, change);
            }
        }

        [Test]
        public void TheLongestTeamIsLittleWorkToReadAndToWrite()
        {
            var host = Sandbox(_dir, "local d = require('lib.duels') RAW = '' ffxu.on('frame', function() if WRITE then assert(d.encode{ kind = 5, id = 1, n = 3, " +
                "team = assert(d.encode_team(TEAM)) }) else TEAM = d.decode_team(RAW) end end)");
            var lua = host.Find(Id).Script;
            long Frame()
            {
                host.BeginFrame();
                host.Fire(ModEvent.Frame, 0.016);
                Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
                return host.Find(Id).Budget.Steps;
            }
            lua.Globals.Set("RAW", DynValue.NewString(FakeRelay.Text(Team(Record(0, 16, 16), Record(1, 16, 16), Record(2, 16, 16)))));
            long read = Frame();
            Assert.That(lua.Globals.Get("TEAM").IsNil(), Is.False);
            lua.Globals.Set("WRITE", DynValue.True);
            long written = Frame();
            TestContext.Out.WriteLine($"the longest team: {read} steps to read, {written} to write and pack");
            Assert.That(read, Is.LessThan(2500));
            Assert.That(written, Is.LessThan(7500));
        }

        [Test]
        public void NoiseInATeamOrABlockNeverRaises([Values(1, 2, 3)] int seed)
        {
            var lua = Libraries();
            var random = new System.Random(seed);
            byte[] block = Block(Of(1, 3), new byte[] { 0, 2 });
            int read = 0;
            for (int i = 0; i < 600; i++)
            {
                byte[] raw = (byte[])block.Clone();
                // where the counts, the characters and the sums are, more often than not
                int[] marks = { 0, 1, 2, 6, 7, 8, 9, 10, 41, 42, 43, 43 + 1 + 0x94 + 0x2C + 12 + 0x14 + 16 };
                for (int n = random.Next(1, 4); n > 0; n--) raw[random.Next(3) > 0 ? marks[random.Next(marks.Length)] : random.Next(raw.Length)] = (byte)random.Next(random.Next(2) == 0 ? 8 : 256);
                if (random.Next(4) == 0) raw = raw.Take(random.Next(raw.Length)).ToArray();
                var got = Read(lua, "decode_block", raw).Got;
                if (got.IsNil()) continue;
                read++;
                Assert.That(Hex(Write(lua, "encode_block", got).Bytes), Is.EqualTo(Hex(raw)));
            }
            Assert.That(read, Is.InRange(30, 500), "some of it reads, some does not");
        }

        // ---- from a challenge to the Start: two games and a relay between them ----------------------------------------

        /// <summary>What a test's main.lua does with lib/duels.lua: a real room (lib/room.lua), its members' Poses as numbers, a
        /// team of made-up records, and every call into the game written down.</summary>
        private const string Game = @"
            local Room, Duels = require('lib.room'), require('lib.duels')
            NOW, OUT, IN, EVENTS, STARTS, DROPS, CAPS, BUSY, SHARED, REFUSE, TICK = 0, {}, {}, {}, {}, {}, {}, false, false, false, true
            POOL, FRONT = { [0] = true, true, true, true, true, true, true }, { 0, 1, 2 }
            room = Room.new{ decode = function() return {} end, on = function(event, a)
                if event == 'member_left' then duels:on_left(a.id) elseif event == 'left' then duels:reset() end end }
            local function filled(n, c) return string.char(c):rep(n) end
            function TEAM(chars)
              local records = {}
              for i, chr in ipairs(chars) do
                records[i] = { chr = chr, ply_save = filled(0x2D, chr) .. '\17\18' .. filled(0x94 - 0x2F, chr), weapon = filled(22, 1), armour = filled(22, 2), abi_map = filled(12, 3),
                  name = filled(20, 4), hp = 1000 + chr, mp = 100, stats = { 1, 2, 3, 4, 5, 6, 7, ME }, weapons = filled(44, 1), armours = filled(22, 2) }
              end
              return { records = records, shared = filled(32, 0), bag_ids = filled(224, 0), bag_counts = filled(112, 0) }
            end
            deps = { room = room, clock = function() return NOW end, duels_supported = true, caps = function(id) return CAPS[id] end,
              relay = function(channel, target, flags, payload)
                if REFUSE then return false, 'too fast' end
                OUT[#OUT + 1] = { channel, target, flags, payload } return true end,
              busy = function() return BUSY end, shared_save = function() return SHARED end, shared_battle = function() return BATTLE end,
              party = function() return { pool = POOL, front = FRONT } end, team = function(chars, bracket) BRACKET = bracket return TEAM(chars) end,
              start = function(start) if NO_START then return nil, 'no stage' end STARTS[#STARTS + 1] = start return true end,
              drop = function(a, b) if REFUSE then return false end DROPS[#DROPS + 1] = b == 0 and a or a .. '/' .. tostring(b) return true end,
              on = function(event, a) EVENTS[#EVENTS + 1] = event if event == 'closed' then CLOSED = a end end }
            duels = Duels.new(deps)
            function JOIN(me, host, mode, members)
              ME = me
              room:take{ type = 'RoomJoined', code = 'BCDF', name = '', mode = mode, max_players = 8, host = host, you = me, settings = '{}', members = members }
              room:take{ type = 'ReplayDone', seq = '0' }
            end
            function GIVE(from, payload) IN[#IN + 1] = { from, payload } end
            ffxu.on('frame', function()
              local list = IN IN = {}
              for i = 1, #list do duels:on_wire(list[i][1], list[i][2]) end
              if TICK then duels:tick() end
            end)";

        private sealed class Client
        {
            public readonly uint Me;
            public readonly ModHost Host;
            public readonly Script Lua;
            public long Steps, Most;
            private int _read;

            public Client(string dir, uint me)
            {
                Me = me;
                Host = Sandbox(Path.Combine(dir, "client" + me), Game);
                Lua = Host.Find(Id).Script;
            }

            /// <summary>What a Lua expression gives, as text: lists as "a b c", nothing as "nil".</summary>
            public string Say(string expression) => Lua.DoString("local v, why = " + expression + " if v == false and why then return 'no: ' .. tostring(why) end " +
                "if type(v) == 'table' then local t = {} for i = 1, #v do t[i] = tostring(v[i]) end return table.concat(t, ' ') end return tostring(v)").String;
            public void Do(string code) => Lua.DoString(code);
            public string Phase => Say("duels.duel and duels.duel.phase");
            public string Events { get { string e = Say("EVENTS"); Do("EVENTS = {}"); return e; } }
            /// <summary>How the last duel ended: the reason, who ended it, and the winner of a fight.</summary>
            public string Closed => Say("CLOSED and tostring(CLOSED.reason) .. ' by ' .. tostring(CLOSED.by) .. ' winner ' .. tostring(CLOSED.winner)");

            public void Give(uint from, byte[] payload)
            {
                Lua.Globals.Get("GIVE").Function.Call(DynValue.NewNumber(from), DynValue.NewString(FakeRelay.Text(payload)));
            }

            public void Frame()
            {
                Host.BeginFrame();
                Host.Fire(ModEvent.Frame, 0.016);
                Assert.That(Host.Find(Id).Running, Is.True, Host.Find(Id).Error);
                Steps = Host.Find(Id).Budget.Steps;
                Most = Math.Max(Most, Steps);
            }

            /// <summary>What it sent since the last call.</summary>
            public List<byte[]> Sent()
            {
                var fresh = new List<byte[]>();
                var all = Lua.Globals.Get("OUT").Table;
                for (; _read < all.Length; _read++)
                {
                    var o = all.Get(_read + 1).Table;
                    Assert.That((o.Get(1).Number, o.Get(2).Number, o.Get(3).Number), Is.EqualTo((9.0, 4294967295.0, 0.0)), "channel 9, to everyone, never kept");
                    fresh.Add(o.Get(4).String.Select(c => (byte)c).ToArray());
                }
                return fresh;
            }
        }

        /// <summary>A room of Yuna (7, its host), Tidus (9) and more, and the relay: every message goes to everyone, its sender too, in
        /// one order.</summary>
        private sealed class Duelists
        {
            public readonly Client[] All;
            public readonly List<(uint From, byte[] Payload)> Log = new List<(uint, byte[])>();
            public double Now;

            public Duelists(string dir, uint host = 7, byte mode = 4, uint[] ids = null, int more = 0, int watching = 0)
            {
                ids ??= new uint[] { 7, 9 };
                All = ids.Select(id => new Client(dir, id)).ToArray();
                string members = string.Join(", ", ids.Concat(Enumerable.Range(20, more).Select(i => (uint)i)).Select(id => "{ id = " + id + ", name = 'P" + id + "', color = 0, ready = 0, role = 0, spectator = " + (id >= 20 + more - watching ? "true" : "false") + ", ping_ms = 5 }"));
                foreach (var c in All)
                {
                    c.Do("JOIN(" + c.Me + ", " + host + ", " + mode + ", { " + members + " })");
                    foreach (uint id in ids) c.Do("CAPS[" + id + "] = 0x42");
                }
            }

            public Client this[uint id] => All.First(c => c.Me == id);

            /// <summary>Lets time pass and everything sent arrive, in the order the games are listed.</summary>
            public void Frame(double ms = 16)
            {
                Now += ms;
                foreach (var c in All) c.Lua.Globals.Set("NOW", DynValue.NewNumber(Now));
                foreach (var c in All) c.Frame();
                Carry();
            }
            public void Frames(int n, double ms = 16) { for (int i = 0; i < n; i++) Frame(ms); }

            public void Carry()
            {
                foreach (var from in All)
                    foreach (byte[] payload in from.Sent())
                    {
                        Log.Add((from.Me, payload));
                        foreach (var to in All) to.Give(from.Me, payload);
                    }
            }

            /// <summary>The kinds sent since the last call, each behind its sender.</summary>
            public string Kinds()
            {
                string s = string.Join(" ", Log.Select(l => l.From + ":" + l.Payload[0]));
                Log.Clear();
                return s;
            }

            public const string Id = "duels.duel.id";

            /// <summary>Tidus (9) challenges Yuna (7), who hosts the room.</summary>
            public void Challenge(uint from = 9, uint to = 7)
            {
                Assert.That(this[from].Say("duels:challenge(" + to + ", { bracket = 50 })"), Does.Match("^[0-9]+$"));
                Carry();
                Frame();
            }
            public void Agree(uint from = 9, uint to = 7)
            {
                Challenge(from, to);
                Assert.That(this[to].Say("duels:accept(" + Id + ")"), Is.EqualTo("true"));
                Carry();
                Frame();
            }
            /// <summary>The six picks, A 0 3 4 and B 1 2 5, and the records.</summary>
            public void Draft(uint a = 9, uint b = 7)
            {
                int chr = 0;
                foreach (uint who in new[] { a, b, b, a, a, b })
                {
                    Assert.That(this[who].Say("duels:pick(" + chr++ + ")"), Is.EqualTo("true"));
                    Carry();
                    Frame();
                }
                Frames(6);
            }
            public void Both(string expression, string expected, string what = null)
            {
                foreach (var c in All.Take(2)) Assert.That(c.Say(expression), Is.EqualTo(expected), "player " + c.Me + ": " + (what ?? expression));
            }
            public void Phase(string expected) => Both("duels.duel and duels.duel.phase", expected);
            public void Arm()
            {
                Agree();
                Draft();
                Phase("preview");
                foreach (var c in All.Take(2)) Assert.That(c.Say("duels:ready(" + Id + ")"), Is.EqualTo("true"));
                Carry();
                Frame();
                Phase("armed");
            }
            /// <summary>The challenger's Start is out, and the other game took it.</summary>
            public void Load()
            {
                Arm();
                Frame(3000);
                Assert.That(this[9].Say("#STARTS"), Is.EqualTo("1"));
                Take(7, 9);
                Phase("loading");
            }
            public string Take(uint who, uint from, string rules = "0x23", string raw = null)
            {
                this[who].Lua.Globals.Set("RAW", this[9].Lua.Globals.Get("STARTS").Table.Get(1).Table?.Get("block") ?? DynValue.Nil);
                return this[who].Say("(function() local block, drop = duels:takes_start(" + from + ", " + rules + ", " + (raw ?? "RAW") + ") return block and 'took ' .. block.id or 'drop ' .. tostring(drop) end)()");
            }
        }

        [Test]
        public void ADuelGoesFromTheChallengeToTheStartAndTheChallengerJudgesItNotTheHost()
        {
            var d = new Duelists(_dir); // Yuna, 7, hosts
            d.Challenge();
            Assert.That((d[9].Phase, d[7].Phase, d[7].Events), Is.EqualTo(("offered", "asked", "asked")));
            Assert.That(d[7].Say("duels:authority()"), Is.EqualTo("nil"), "nothing to judge yet");
            byte[] challenge = d.Log.Single().Payload;
            uint id = BitConverter.ToUInt32(challenge, 1);
            Assert.That((id >> 16, challenge.Length), Is.EqualTo((9u, 15)), "the challenger's number is in the id");
            Assert.That(Hex(challenge.Skip(5).ToArray()), Is.EqualTo("07000000" + "00" + "32" + "01" + "00" + "0000"));
            Assert.That(d[7].Say("duels:accept(" + Duelists.Id + ")"), Is.EqualTo("true"));
            Assert.That(d[7].Phase, Is.EqualTo("asked"), "an answer counts when the relay brings it back");
            d.Carry();
            d.Frame();
            d.Phase("draft");
            d.Draft();
            d.Phase("preview");
            d.Both("duels.duel.draft.a", "0 3 4");
            d.Both("duels.duel.draft.b", "1 2 5");
            Assert.That(d.Kinds(), Is.EqualTo("9:1 7:2 9:4 7:4 7:4 9:4 9:4 7:4 7:5 9:5").Or.EqualTo("9:1 7:2 9:4 7:4 7:4 9:4 9:4 7:4 9:5 7:5"));
            foreach (var c in d.All)
            {
                Assert.That(c.Say("duels.duel.teams.a.records[2].chr .. ' ' .. duels.duel.teams.a.records[2].hp .. ' ' .. duels.duel.teams.a.records[1].stats[8]"), Is.EqualTo("3 1003 9"));
                Assert.That(c.Say("duels.duel.teams.b.records[3].chr .. ' ' .. duels.duel.teams.b.records[3].stats[8]"), Is.EqualTo("5 7"));
                Assert.That(c.Say("BRACKET"), Is.EqualTo("50"));
            }
            Assert.That(d[7].Say("duels:ready(" + Duelists.Id + ")"), Is.EqualTo("true"));
            d.Carry();
            d.Frames(100);
            d.Phase("preview");
            Assert.That(d[9].Say("#STARTS"), Is.EqualTo("0"), "one yes is no fight");
            Assert.That(d[9].Say("duels:ready(" + Duelists.Id + ")"), Is.EqualTo("true"));
            d.Carry();
            d.Frame();
            d.Phase("armed");
            d.Both("duels:authority()", "9", "the challenger judges, though 7 hosts");
            d.Frame(2900);
            Assert.That(d[9].Say("#STARTS"), Is.EqualTo("0"), "three seconds of countdown");
            d.Frame(100);
            Assert.That((d[9].Say("#STARTS"), d[7].Say("#STARTS")), Is.EqualTo(("1", "0")), "the challenger's game makes the Start");
            Assert.That(d[9].Say("STARTS[1].id .. ' ' .. STARTS[1].label .. ' ' .. STARTS[1].rules .. ' ' .. STARTS[1].challenger .. ' ' .. STARTS[1].accepter"),
                Is.EqualTo(id + " " + 0x01A90005 + " 33 9 7"), "the duel's bit and the parity rule both have");
            Assert.That(d[9].Say("(function() local t = {} for chr = 0, 6 do t[#t + 1] = STARTS[1].seats[chr] or 0 end return t end)()"), Is.EqualTo("9 7 7 9 9 7 0"));
            // the block, read by hand: the challenger's characters and sums, then the other's team
            byte[] block = d[9].Lua.Globals.Get("STARTS").Table.Get(1).Table.Get("block").String.Select(c => (byte)c).ToArray();
            Assert.That(Hex(block.Take(11).ToArray()), Is.EqualTo("0032" + Hex(BitConverter.GetBytes(id)) + "03000304" + "00"));
            Assert.That((BitConverter.ToUInt32(block, 11), BitConverter.ToUInt32(block, 27), BitConverter.ToUInt32(block, 43), block[59], block[60], block[61]),
                Is.EqualTo((1000u, 1003u, 1004u, (byte)2, (byte)3, (byte)1)));
            Assert.That(d.Take(7, 9), Is.EqualTo("took " + id));
            d.Phase("loading");
            foreach (var c in d.All)
            {
                c.Do("room:take{ type = 'HostChanged', host = 9 } room:take{ type = 'HostChanged', host = 7 }");
                Assert.That(c.Say("duels:on_go(7)"), Is.EqualTo("false"), "the room's host says no Go of a duel");
                Assert.That((c.Say("duels:authority()"), c.Say("duels:on_go(9)"), c.Phase), Is.EqualTo(("9", "true", "fighting")));
                Assert.That(c.Say("duels:finish(9)"), Is.EqualTo("true"));
                Assert.That((c.Phase, c.Closed, c.Say("duels:authority()")), Is.EqualTo(("nil", "nil by nil winner 9", "nil")));
            }
        }

        [Test]
        public void AChallengeIsNeverAcceptedByItself()
        {
            var d = new Duelists(_dir);
            d.Challenge();
            d.Kinds();
            d.Frames(1200); // 19.2 s
            Assert.That((d[7].Phase, d[9].Phase, d.Kinds()), Is.EqualTo(("asked", "offered", "")));
            // nor by anything a peer sends: their own Accept, picks, records and Ready
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            foreach (byte[] m in new[] { Accept(id), Pick(id), Records(Of(0, 1, 2), id), Ready(id), Rematch(id), Challenge(id, 7) }) d[7].Give(9, m);
            d.Frame();
            Assert.That((d[7].Phase, d.Kinds()), Is.EqualTo(("asked", "")));
            // nor by an Accept in their own name that they never sent
            d[7].Give(7, Accept(id));
            d[7].Frame();
            Assert.That(d[7].Phase, Is.EqualTo("asked"));
            Assert.That(d[9].Say("duels:accept(" + id + ")"), Does.StartWith("no: "), "the challenger can't answer for them");
            Assert.That(d[7].Say("duels:accept(" + (id + 1) + ")"), Does.StartWith("no: "), "another duel");
            Assert.That(d[7].Say("duels:pick(0)"), Does.StartWith("no: "));
            Assert.That(d[7].Say("duels:ready(" + id + ")"), Does.StartWith("no: "));
            d[7].Do("BUSY = true");
            Assert.That((d[7].Say("duels:accept(" + id + ")"), d[7].Sent().Count), Is.EqualTo(("no: Not in a battle, a scene or a menu.", 0)));
            d[7].Do("BUSY = false");
            Assert.That(d[7].Say("duels:accept(" + id + ")"), Is.EqualTo("true"));
            Assert.That(d[7].Say("duels:accept(" + id + ")"), Does.StartWith("no: "), "once");
        }

        [Test]
        public void AYesIsForTheTermsThePlayerSaw()
        {
            // a challenge taken back and made again under its old id, with other terms: a yes on its way must not fit it
            var d = new Duelists(_dir);
            d[7].Give(9, Challenge(0x00090005, 7, bracket: 50));
            d[7].Frame();
            Assert.That(d[7].Phase, Is.EqualTo("asked"));
            d[7].Give(9, Decline(0x00090005, 5));
            d[7].Give(9, Challenge(0x00090005, 7, bracket: 0));
            d[7].Frame();
            Assert.That((d[7].Phase, d[7].Say("duels:accept(0x90005)")), Is.EqualTo(("nil", "no: That duel is over.")));
            Assert.That(d[7].Sent().Count, Is.EqualTo(0));
            d[7].Give(9, Challenge(0x00090006, 7, bracket: 0));
            d[7].Frame();
            Assert.That(d[7].Say("duels.duel.id .. ' ' .. duels.duel.bracket"), Is.EqualTo(0x00090006 + " 0"), "a new one is a new question");
        }

        [Test]
        public void TwoWhoChallengeEachOtherAtOnceAreBothFreeAgain()
        {
            var d = new Duelists(_dir);
            foreach (var c in d.All) Assert.That(c.Say("duels:challenge(" + (16 - c.Me) + ")"), Does.Match("^[0-9]+$"));
            d.Carry();
            d.Frames(4);
            Assert.That((d[7].Closed, d[9].Closed, d.Kinds()), Is.EqualTo(("2 by 9 winner nil", "2 by 7 winner nil", "7:1 9:1 7:3 9:3")), "both were busy asking");
            d.Agree();
            d.Phase("draft");
        }

        [Test]
        public void WhoAsksEveryFrameKeepsNobodyElseWaiting()
        {
            var d = new Duelists(_dir, more: 5);
            d.Agree();
            d[7].Sent();
            var answered = new List<uint>();
            for (uint i = 1; i <= 60; i++)
            {
                foreach (uint who in new uint[] { 20, 21 }) d[7].Give(who, Challenge(who << 16 | i, 7));
                if (i == 10) d[7].Give(22, Challenge(22u << 16 | 1, 7));
                d.Now += 16;
                d[7].Lua.Globals.Set("NOW", DynValue.NewNumber(d.Now));
                d[7].Frame();
                answered.AddRange(d[7].Sent().Where(m => m[0] == 3).Select(m => BitConverter.ToUInt32(m, 1) >> 16));
            }
            Assert.That(answered.Count(a => a == 22), Is.EqualTo(1), string.Join(" ", answered));
            Assert.That(answered.Count, Is.InRange(4, 7), "and those who ask on hear a no twice a second");
        }

        [Test]
        public void OnlyMembersOfTheRoomAreRemembered()
        {
            var d = new Duelists(_dir);
            for (uint i = 0; i < 400; i++)
            {
                d[7].Give(1000 + i, Challenge((1000 + i) << 16 | 1, 7));
                if (i % 4 == 3) d[7].Frame();
            }
            Assert.That(d[7].Say("(function() local n = 0 for _, t in ipairs{ duels.callers, duels.line, duels.noes, duels.counts, duels.deaf } do for _ in pairs(t) do n = n + 1 end end return n end)()"), Is.EqualTo("0"));
        }

        [Test]
        public void ADeclineClosesBothSides([Values(0, 2, 8)] int reason)
        {
            var d = new Duelists(_dir);
            d.Challenge();
            d.Kinds();
            string id = d[7].Say(Duelists.Id);
            Assert.That(d[7].Say("duels:decline(" + id + (reason == 0 ? "" : ", " + reason) + ")"), Is.EqualTo("true"));
            Assert.That((d[7].Phase, d[7].Closed), Is.EqualTo(("nil", reason + " by 7 winner nil")), "at once");
            d.Carry();
            d.Frames(3);
            Assert.That((d[9].Phase, d[9].Closed), Is.EqualTo(("nil", reason + " by 7 winner nil")));
            Assert.That(d.Kinds(), Is.EqualTo("7:3"));
            Assert.That(d[7].Say("duels:decline(" + id + ")"), Does.StartWith("no: "));
            d.Challenge(); // and there may be another
            Assert.That(d[7].Phase, Is.EqualTo("asked"));
        }

        [Test]
        public void AChallengeTakenBackBeforeItWasReadIsNotAsked()
        {
            var d = new Duelists(_dir);
            d[7].Give(9, Challenge(0x00090005, 7));
            d[7].Give(9, Decline(0x00090005, 5));
            d[7].Frame();
            d[7].Frame();
            Assert.That((d[7].Phase, d[7].Events, d[7].Sent().Count), Is.EqualTo(("nil", "", 0)));
            d[7].Give(9, Challenge(0x00090006, 7));
            d[7].Give(9, Decline(0x00090005, 5));
            d[7].Frame();
            Assert.That(d[7].Phase, Is.EqualTo("asked"), "another one's no");
        }

        [Test]
        public void AYesInTheLastMomentIsGivenItsWayBack()
        {
            var d = new Duelists(_dir);
            d.Challenge();
            d[9].Do("TICK = false");
            d.Frame(19900);
            Assert.That(d[7].Say("duels:accept(" + Duelists.Id + ")"), Is.EqualTo("true"));
            d[7].Do("NOW = NOW + 9000");
            d[7].Frame(); // the relay is slow: their Accept is not back yet
            Assert.That(d[7].Phase, Is.EqualTo("asked"));
            d.Carry();
            d.Frame(0);
            d.Phase("draft");
        }

        [Test]
        public void AYesInTheLastMomentIsNotLostOnTheWay([Values(60, 1000, 1900)] int travel)
        {
            var d = new Duelists(_dir);
            d.Now = 0;
            Assert.That(d[9].Say("duels:challenge(7)"), Does.Match("^[0-9]+$"));
            void At(double ms) { d.Now = ms; foreach (var c in d.All) { c.Lua.Globals.Set("NOW", DynValue.NewNumber(ms)); c.Frame(); } }
            At(travel / 2); // half the way there, half the way back
            d.Carry();
            At(travel / 2);
            Assert.That(d[7].Phase, Is.EqualTo("asked"));
            At(travel / 2 + 19990);
            Assert.That(d[7].Say("duels:accept(" + Duelists.Id + ")"), Is.EqualTo("true"));
            At(travel + 19990);
            d.Carry();
            At(travel + 19990);
            d.Phase("draft");
        }

        [Test]
        public void WhoAsksWithoutEndIsHeldInOnePlace()
        {
            var d = new Duelists(_dir, more: 5);
            for (uint i = 0; i < 200; i++)
            {
                foreach (uint who in new uint[] { 20, 21, 22 }) for (uint n = 0; n < 2; n++) d[7].Give(who, Challenge(who << 16 | (i * 2 + n + 1), 7));
                d[7].Frame();
            }
            Assert.That(int.Parse(d[7].Say("#duels.line")), Is.LessThanOrEqualTo(3), "one each, however long it goes on");
        }

        [Test]
        public void ANoForAReasonOfALaterVersionIsStillANo()
        {
            var d = new Duelists(_dir);
            d.Challenge();
            d[9].Give(7, Decline(uint.Parse(d[7].Say(Duelists.Id)), 200));
            d[9].Frame();
            Assert.That(d[9].Closed, Is.EqualTo("0 by 7 winner nil"));
        }

        [Test]
        public void AnUnansweredChallengeEndsAfterTwentySecondsAndTheChallengerWaitsTwoMore()
        {
            // the asked side's clock alone
            var d = new Duelists(_dir);
            d.Challenge();
            d.Kinds();
            d[9].Do("TICK = false");
            d.Frame(19999);
            Assert.That(d[7].Phase, Is.EqualTo("asked"), "19,999 ms");
            d.Frame(1);
            Assert.That((d[7].Phase, d[7].Closed, Hex(d.Log.Single().Payload.Skip(5).ToArray())), Is.EqualTo(("nil", "1 by 7 winner nil", "01")), "20,000 ms: a Decline, timed out");
            d.Frames(2);
            Assert.That((d[9].Phase, d[9].Closed), Is.EqualTo(("nil", "1 by 7 winner nil")));
            // the challenger's alone: they take it back
            d[9].Do("TICK = true");
            d.Challenge();
            d.Log.Clear();
            d[7].Do("TICK = false");
            d.Frame(21983);
            Assert.That(d[9].Phase, Is.EqualTo("offered"), "21,999 ms: two seconds more than the other has, for a last yes on its way");
            d.Frame(1);
            Assert.That((d[9].Phase, d[9].Closed, Hex(d.Log.Single().Payload.Skip(5).ToArray())), Is.EqualTo(("nil", "1 by 9 winner nil", "05")), "withdrawn");
            d.Frame();
            Assert.That((d[7].Phase, d[7].Closed), Is.EqualTo(("nil", "5 by 9 winner nil")));
            d.Kinds();
            d.Frames(5, 20000);
            Assert.That(d.Kinds(), Is.EqualTo(""), "said once");
        }

        [Test]
        public void WhoTakesNoDuelsSaysSoAndNoCardOpens()
        {
            var d = new Duelists(_dir);
            Assert.That(d[7].Say("duels:caps()"), Is.EqualTo((0x40).ToString()));
            d[7].Do("duels.duels_off = true");
            Assert.That(d[7].Say("duels:caps()"), Is.EqualTo((0xC0).ToString()));
            // the Pose has not said so yet: the challenge crosses it
            d.Challenge();
            Assert.That((d[7].Phase, d[7].Events), Is.EqualTo(("nil", "")));
            d.Frame();
            Assert.That((d[9].Phase, d[9].Closed, d.Kinds()), Is.EqualTo(("nil", "0 by 7 winner nil", "9:1 7:3")), "declined, and not why");
            d[9].Do("CAPS[7] = 0xC2");
            Assert.That(d[9].Say("duels:challenge(7)"), Does.StartWith("no: "));
            d.Carry();
            Assert.That(d.Kinds(), Is.EqualTo(""));
        }

        /// <summary>A challenge already queued when the player unticks still gets a no, not a card.</summary>
        [Test]
        public void AChallengeQueuedBeforeTheSwitchIsStillDeclined()
        {
            var d = new Duelists(_dir);
            d[7].Do("TICK = false");
            d[7].Give(9, Challenge(0x00090005, 7));
            d[7].Frame();
            Assert.That(d[7].Phase, Is.EqualTo("nil"), "queued, not opened");
            d[7].Do("duels.duels_off = true TICK = true");
            d[7].Frame();
            Assert.That((d[7].Phase, d[7].Events, Hex(d[7].Sent().Single())),
                Is.EqualTo(("nil", "", Hex(Decline(0x00090005)))), "declined, no card");
        }

        /// <summary>Unticking duels changes no pose field. Flushing the keep-alive sends the new caps on the next tick,
        /// even inside the 15 Hz gap, rather than waiting out the second.</summary>
        [Test]
        public void AFlushedKeepAliveSendsTheNewCapsOnTheNextTick()
        {
            const string main = @"
Pose = require('lib.pose')
Room = require('lib.room')
room = Room.new{ decode = function() end, encode = function() end }
room:open(1, 1, 256)
room:take{ type = 'RoomJoined', code = 'BCDF', name = '', mode = 4, max_players = 8, host = 7, you = 9, settings = '{}', members = {} }
sent = {}
caps = 0x40
sender = Pose.sender(room, function(m)
  sent[#sent + 1] = Pose.decode(m.payload).caps
  return true
end, function() return caps, 0, 255, 0 end)
state = { leader = { x = 1, y = 2, z = 3, yaw = 0, speed = 0, gait = 0 }, scene = { bits = 0 }, speed = 1, paused = false, room = { id = 7 } }
sender:tick(1000, state, false, 1)
caps = 0xC0
sender:tick(1020, state, false, 1)
Pose.soon()
sender:tick(1040, state, false, 1)
";
            var lua = Sandbox(_dir, main).Find(Id).Script;
            Assert.That(lua.DoString("return table.concat(sent, ' ')").String, Is.EqualTo("64 192"));
        }

        [TestCase("false")]
        [TestCase("nil")]
        [TestCase("1")]
        public void UntilTheGameCanFightADuelNothingIsClaimedTakenOrAnswered(string supported)
        {
            var d = new Duelists(_dir);
            d[7].Do("deps.duels_supported = " + supported + " duels.duels_off = true");
            Assert.That(d[7].Say("duels:caps()"), Is.EqualTo("0"), "neither PVP nor DUELS_OFF");
            Assert.That(d[7].Say("duels:challenge(9)"), Does.StartWith("no: "));
            d.Challenge();
            d.Frames(10);
            Assert.That((d[7].Phase, d[7].Events, d.Kinds()), Is.EqualTo(("nil", "", "9:1")), "the channel is dropped: no Decline either");
            Assert.That(d.Take(7, 9, raw: "'x'"), Is.EqualTo("drop 10"), "for whoever reads the battle channel: this game sits it out");
        }

        [TestCase("CAPS[7] = nil", "a player whose Pose is not in yet")]
        [TestCase("CAPS[7] = 0", "one who can't")]
        [TestCase("CAPS[7] = 0x40", "one without the parity rules")]
        [TestCase("CAPS[7] = 0x02", "one without duels")]
        [TestCase("CAPS[9] = 0x40", "our own game without the parity rules")]
        [TestCase("CAPS[9] = nil", "our own Pose not out yet")]
        [TestCase("CAPS[7] = 0xC2", "one who takes none")]
        [TestCase("room.mode = 1 room.host = 8", "Co-op, where neither of the two hosts")]
        [TestCase("room.mode = 5", "Hunt")]
        [TestCase("room.mode = 6", "a kind of room of a later version")]
        [TestCase("room.mode = 2 BATTLE = true", "Fiend Master while its battle runs")]
        [TestCase("BUSY = true", "a battle of ours")]
        [TestCase("SHARED = true", "the host's save")]
        [TestCase("room.members[7].spectator = true", "one who watches")]
        [TestCase("room.members[9].spectator = true", "we watch")]
        [TestCase("room.members[7].gone = true", "a lost link")]
        [TestCase("REFUSE = true", "the link takes nothing")]
        [TestCase("room.replaying = true", "still joining")]
        [TestCase("room:clear()", "no room")]
        public void NoChallengeGoesOutTo(string change, string what)
        {
            var d = new Duelists(_dir);
            Assert.That(d[9].Say("duels:challenge(9)"), Does.StartWith("no: "), "ourselves");
            Assert.That(d[9].Say("duels:challenge(8)"), Does.StartWith("no: "), "nobody");
            Assert.That(d[9].Say("duels:challenge(7, { bracket = 51 })"), Does.StartWith("no: "), "a bracket there is not");
            d[9].Do(change);
            Assert.That(d[9].Say("duels:challenge(7)"), Does.StartWith("no: "), what);
            Assert.That((d[9].Phase, d[9].Sent().Count), Is.EqualTo(("nil", 0)));
        }

        [TestCase("", "0", 50, 1, -1)]
        [TestCase("room.mode = 1", "0", 50, 1, -1)] // we host
        [TestCase("room.mode = 1 room.host = 9", "0", 50, 1, -1)]
        [TestCase("room.mode = 1 room.host = 8", "0", 50, 1, 4)]
        [TestCase("room.mode = 2 room.host = 8", "0", 50, 1, -1)]
        [TestCase("room.mode = 5", "0", 50, 1, 4)]
        [TestCase("room.members[9].spectator = true", "0", 50, 1, 4)]
        [TestCase("room.members[7].spectator = true", "0", 50, 1, 4)]
        [TestCase("", "1", 50, 1, 4)]
        [TestCase("", "0", 50, 3, 4)]
        [TestCase("", "0", 50, 0, 8)]
        [TestCase("SHARED = true", "0", 50, 1, 7)]
        [TestCase("BUSY = true", "0", 50, 1, 2)]
        [TestCase("duels.duels_off = true BUSY = true", "0", 50, 1, 0)]
        [TestCase("duels.duels_off = true room.mode = 5", "0", 50, 1, 4)]
        [TestCase("", "0", 51, 1, 4)]
        [TestCase("", "0", 0, 1, -1)]
        public void AnIncomingChallengeIsAskedOrDeclinedWith(string change, string mode, int bracket, int flags, int reason)
        {
            var d = new Duelists(_dir);
            d[7].Do(change);
            d[7].Give(9, Challenge(0x00090005, 7, byte.Parse(mode), (byte)bracket, (byte)flags));
            d[7].Frame();
            var sent = d[7].Sent();
            if (reason < 0) Assert.That((d[7].Phase, sent.Count), Is.EqualTo(("asked", 0)));
            else Assert.That((d[7].Phase, Hex(sent.Single())), Is.EqualTo(("nil", Hex(Decline(0x00090005, (byte)reason)))));
        }

        [Test]
        public void AChallengeWithoutANumberIsNobodys()
        {
            var d = new Duelists(_dir, ids: new uint[] { 7, 0x10000 }); // (whose number leaves nothing in an id's upper half)
            d[7].Do("room.members[0x10000].spectator = false");
            d[7].Give(0x10000, Challenge(0, 7));
            d[7].Frame();
            Assert.That((d[7].Phase, d[7].Sent().Count), Is.EqualTo(("nil", 0)), "neither asked nor answered");
            d[7].Give(0x10000, Challenge(1, 7));
            d[7].Frame();
            Assert.That(d[7].Phase, Is.EqualTo("asked"));
        }

        /// <summary>In Co-op the host duels a guest, whichever of them asks; in Fiend Master any two, while no battle of the room
        /// runs.</summary>
        [TestCase(1, 7u, 9u, true)]
        [TestCase(1, 9u, 7u, true)]
        [TestCase(1, 9u, 8u, false)]
        [TestCase(2, 9u, 8u, true)]
        [TestCase(4, 9u, 8u, true)]
        [TestCase(5, 7u, 9u, false)]
        public void WhoMayDuelInAKindOfRoom(int mode, uint from, uint to, bool may)
        {
            var d = new Duelists(_dir, ids: new uint[] { 7, 8, 9 }, mode: (byte)mode);
            string said = d[from].Say("duels:challenge(" + to + ")");
            d.Carry();
            d.Frame();
            Assert.That((said.StartsWith("no: "), d[to].Phase), Is.EqualTo((!may, may ? "asked" : "nil")), said);
        }

        [Test]
        public void SomebodyElsesDuelIsNoneOfOurs()
        {
            var d = new Duelists(_dir, ids: new uint[] { 7, 9, 12 });
            d.Challenge();
            Assert.That((d[12].Phase, d[12].Events), Is.EqualTo(("nil", "")));
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            // a third player answers, picks and declines in it, or uses its id
            foreach (byte[] m in new[] { Accept(id), Decline(id, 5), Pick(id), Ready(id), Challenge(id, 7) }) foreach (var c in d.All.Take(2)) c.Give(12, m);
            d.Frame();
            Assert.That((d[7].Phase, d[9].Phase), Is.EqualTo(("asked", "offered")));
            // and challenges one of the two: busy, once however often they ask at once
            d.Log.Clear();
            for (int i = 1; i < 60; i++) d[7].Give(12, Challenge(0x000C0000u + (uint)i, 7));
            d.Frame();
            d.Frames(3);
            Assert.That(d.Log.Count, Is.InRange(1, 4), "a flood of challenges is no flood of answers");
            Assert.That(d.Log.All(l => l.From == 7 && l.Payload[0] == 3 && l.Payload[5] == 2), Is.True, "busy");
            Assert.That(d[7].Phase, Is.EqualTo("asked"));
            Assert.That(d.Take(12, 9, raw: "'x'"), Is.EqualTo("drop 10"), "who is not in it sits its Start out");
            // an id that is not its sender's, a player who is not here, our own challenge come back
            foreach (var (from, m) in new[] { (9u, Challenge(0x00070001, 12)), (12u, Challenge(0x00090001, 12)), (33u, Challenge(0x00210001, 12)), (12u, Challenge(0x000C0001, 12)) }) d[12].Give(from, m);
            d[12].Frame();
            Assert.That((d[12].Phase, d[12].Sent().Count), Is.EqualTo(("nil", 0)));
        }

        [Test]
        public void PicksGoRoundInOrderAndNobodyIsPickedTwice()
        {
            var d = new Duelists(_dir);
            d.Agree();
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            Assert.That(d[7].Say("duels:pick(1)"), Does.StartWith("no: "), "not their turn");
            Assert.That(d[9].Say("duels:pick(7)"), Does.StartWith("no: "), "no such character");
            d[9].Do("POOL[6] = nil");
            Assert.That(d[9].Say("duels:pick(6)"), Does.StartWith("no: "), "not in their party");
            Assert.That(d[9].Say("duels:pick(0)"), Is.EqualTo("true"));
            Assert.That(d[9].Say("duels:pick(1)"), Does.StartWith("no: "), "one a turn");
            d.Carry();
            d.Frame();
            Assert.That(d[7].Say("duels:pick(0)"), Does.StartWith("no: "), "taken");
            // the other game sends what it may not: out of turn, another seq, one taken; each is as if it never came
            foreach (var c in d.All)
                foreach (var (from, m) in new[] { (9u, Pick(id, 1, 3)), (7u, Pick(id, 0, 3)), (7u, Pick(id, 2, 3)), (7u, Pick(id, 1, 0)), (9u, Pick(id, 0, 4)) }) c.Give(from, m);
            d.Frame();
            d.Both("duels.duel.draft.seq", "1");
            foreach (var c in d.All) { c.Give(7, Pick(id, 1, 5)); c.Give(7, Pick(id, 2, 5)); c.Give(7, Pick(id, 2, 1)); }
            d.Frame();
            d.Both("duels.duel.draft.seq", "3");
            d.Both("duels.duel.draft.b", "5 1");
        }

        [Test]
        public void ATurnThatRunsOutIsPickedFromTheFrontLine()
        {
            var d = new Duelists(_dir);
            d[9].Do("FRONT = { 4, 0xFF, 2 }");
            d[7].Do("FRONT, POOL = { 4, 2, 6 }, { [4] = true, [2] = true, [6] = true }");
            d.Agree();
            d.Frame(14900);
            d.Both("duels.duel.draft.seq", "0");
            d.Frame(100);
            d.Frame();
            d.Both("duels.duel.draft.a", "4", "the first of the front line");
            for (int i = 0; i < 5; i++) { d.Frame(15000); d.Frame(); }
            d.Frames(6);
            d.Both("duels.duel.draft.a", "4 0 1", "the front line, then the lowest there is");
            d.Both("duels.duel.draft.b", "2 6", "nobody left: a pass");
            d.Phase("preview");
            Assert.That(d.Log.Count(l => l.Payload[0] == 4), Is.EqualTo(6), "each turn sent once");
        }

        [Test]
        public void ADraftThatLeavesATeamEmptyEnds()
        {
            var d = new Duelists(_dir);
            d[7].Do("POOL = {}");
            d.Agree();
            for (int i = 0; i < 6; i++) { d.Frame(15000); d.Frame(); }
            Assert.That((d[7].Phase, d[9].Phase), Is.EqualTo(("nil", "nil")));
            Assert.That((d[7].Closed, d[9].Closed), Is.EqualTo(("nil by 7 winner nil", "nil by 7 winner nil")));
        }

        [Test]
        public void SilenceEndsEveryPhaseBeforeTheFight([Values("draft", "records", "preview", "armed")] string phase, [Values(7u, 9u)] uint silent)
        {
            var d = new Duelists(_dir);
            uint other = 16 - silent;
            void Cut() => d[silent].Do("REFUSE, TICK = true, false");
            d.Agree();
            if (phase == "draft") Cut();
            else if (phase == "records")
            {
                foreach (var c in d.All) foreach (var (who, seq) in new[] { (9u, 0), (7u, 1), (7u, 2), (9u, 3), (9u, 4), (7u, 5) })
                    c.Give(who, Pick(uint.Parse(c.Say(Duelists.Id)), (byte)seq, (byte)seq));
                Cut();
            }
            else
            {
                d.Draft();
                if (phase == "armed") foreach (var c in d.All) { c.Say("duels:ready(" + Duelists.Id + ")"); }
                d.Carry();
                d.Frame();
                d.Phase(phase);
                if (phase == "armed") d[9].Do("BUSY = true"); // whose field never comes free
                Cut();
            }
            for (int i = 0; i < 2000 && d[other].Phase != "nil"; i++) d.Frame(100);
            Assert.That(d[other].Phase, Is.EqualTo("nil"));
            Assert.That(d.Now, Is.LessThan(75000));
            var last = d.Log.Last();
            Assert.That((last.From, last.Payload[0]), Is.EqualTo((other, (byte)3)), "and says so");
            d[silent].Do("REFUSE = false");
            d.Frames(3);
            Assert.That(d[silent].Phase, Is.EqualTo("nil"), "both are out of it");
        }

        [Test]
        public void NoReadyCountsBeforeBothTeamsAreThere()
        {
            var d = new Duelists(_dir);
            d.Agree();
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            d[7].Do("TICK = false"); // its records never come
            byte seq = 0;
            foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) { foreach (var c in d.All) c.Give(who, Pick(id, seq, seq)); seq++; }
            d.Frames(10);
            d.Phase("records");
            Assert.That(d[9].Say("duels:ready(" + id + ")"), Does.StartWith("no: "), "nothing to say yes to");
            d[9].Give(7, Ready(id));
            d.Frame();
            Assert.That(d[9].Say("duels.duel.ready[7]"), Is.EqualTo("nil"), "nor may they, before their records");
            d[9].Give(7, Records(Of(1, 2, 5), id));
            d[9].Give(7, Ready(id)); // at once behind them, before we have unpacked them
            d.Frames(6);
            Assert.That((d[9].Phase, d[9].Say("duels.duel.ready[7]")), Is.EqualTo(("preview", "true")));
            Assert.That(d[9].Say("duels:ready(" + id + ")"), Is.EqualTo("true"));
            Assert.That(d[9].Say("duels:ready(" + id + ")"), Does.StartWith("no: "), "once");
            d.Carry();
            d.Frame();
            Assert.That(d[9].Phase, Is.EqualTo("armed"));
        }

        [Test]
        public void RecordsThatNeverComeEndTheDuelOnEitherClock()
        {
            foreach (var (waits, ms, reason) in new[] { (9u, 15000, 6), (7u, 25000, 5) })
            {
                var d = new Duelists(Path.Combine(_dir, "w" + waits));
                d.Agree();
                uint id = uint.Parse(d[7].Say(Duelists.Id));
                d[16 - waits].Do("TICK = false");
                byte seq = 0;
                foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) { foreach (var c in d.All) c.Give(who, Pick(id, seq, seq)); seq++; }
                d.Frame();
                d.Frame(ms - 1);
                Assert.That(d[waits].Phase, Is.EqualTo("records"), "player " + waits);
                d.Frame(1);
                Assert.That(d[waits].Closed, Is.EqualTo($"{reason} by {waits} winner nil"), "the challenger calls the records bad, the other backs out later");
            }
        }

        public static IEnumerable<string> BadRecords => new[] { "another character", "one too few", "n is not the team's", "no deflate", "a bomb", "another version" };

        [Test]
        public void RecordsThatAreNotTheirPicksEndTheDuel([ValueSource(nameof(BadRecords))] string what)
        {
            var d = new Duelists(_dir);
            d.Agree();
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            d[7].Do("TICK = false");
            byte seq = 0;
            foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) { foreach (var c in d.All) c.Give(who, Pick(id, seq, seq)); seq++; }
            d.Frames(4);
            d.Log.Clear();
            d[9].Give(7, what switch
            {
                "another character" => Records(Of(1, 2, 6), id), "one too few" => Records(Of(1, 2), id, 2), "n is not the team's" => Records(Of(1, 2, 5), id, 2),
                "no deflate" => Packed(id, 3, new byte[] { 0xFF, 0xFF, 0xFF }), "a bomb" => Records(new byte[1 << 20], id),
                _ => Records(Raw(1, 3, Record(1), Record(2), Record(5)), id),
            });
            d.Frames(3);
            Assert.That((d[9].Phase, d[9].Closed), Is.EqualTo(("nil", "6 by 9 winner nil")));
            Assert.That(d.Log.Select(l => Hex(l.Payload)), Is.EqualTo(new[] { Hex(Decline(id, 6)) }));
            Assert.That(d[7].Closed, Is.EqualTo("6 by 9 winner nil"));
        }

        [Test]
        public void ATeamTheGameCannotMakeCallsTheDuelOff([Values("TEAM = function() end", "TEAM = function() return { records = {} } end",
            "local make = TEAM TEAM = function() return make{ 6 } end", "local make = TEAM TEAM = function(c) return make{ c[2], c[1], c[3] } end",
            "local make = TEAM TEAM = function(c) local t = make(c) t.records[2].ply_save = t.records[2].ply_save:sub(1, 0x2D) .. '\\255' .. t.records[2].ply_save:sub(0x2F) return t end")] string broken)
        {
            var d = new Duelists(_dir);
            d[7].Do(broken);
            d.Agree();
            d.Draft();
            Assert.That((d[7].Closed, d[9].Closed), Is.EqualTo(("5 by 7 winner nil", "5 by 7 winner nil")));
        }

        /// <summary>As the desktop mod has it: the records stand in the order of the picks, and any other order is no team.</summary>
        [Test]
        public void TheirRecordsComeInTheOrderOfTheirPicks([Values(true, false)] bool ordered)
        {
            var d = new Duelists(_dir);
            uint id = WaitingForRecords(d);
            d[9].Give(7, Records(ordered ? Of(1, 2, 5) : Of(5, 1, 2), id));
            d.Frames(6);
            Assert.That((d[9].Phase, d[9].Closed), Is.EqualTo(ordered ? ("preview", "nil") : ("nil", "6 by 9 winner nil")));
        }

        /// <summary>The game looks at every piece of their gear, with the bytes as they came; a team it could not load is refused
        /// before anybody sees it.</summary>
        [Test]
        public void TheGameItselfLooksAtTheirTeam([Values(true, false)] bool plays)
        {
            var d = new Duelists(_dir);
            d[9].Do("deps.playable = function(raw) PLAYED = raw return " + (plays ? "true" : "false, 'weapon 0: hidden'") + " end");
            uint id = WaitingForRecords(d);
            byte[] team = Of(1, 2, 5);
            d[9].Give(7, Records(team, id));
            d.Frames(6);
            Assert.That(Hex(d[9].Lua.Globals.Get("PLAYED").String.Select(c => (byte)c).ToArray()), Is.EqualTo(Hex(team)));
            Assert.That((d[9].Phase, d[9].Closed), Is.EqualTo(plays ? ("preview", "nil") : ("nil", "6 by 9 winner nil")));
            if (plays) Assert.That(d[9].Say("duels.duel.raws.b == PLAYED and duels.duel.raws.a == duels.duel.raw"), Is.EqualTo("true"), "both teams' bytes stay, for the Start");
        }

        [Test]
        public void AGameMayGiveItsTeamAsBytes()
        {
            var d = new Duelists(_dir);
            foreach (var c in d.All) c.Do("local make = TEAM TEAM = function(chars) return require('lib.duels').encode_team(make(chars)) end");
            d.Agree();
            d.Draft();
            d.Phase("preview");
            foreach (string side in new[] { "a", "b" })
                Assert.That(d[9].Lua.DoString("return duels.duel.raws." + side).String, Is.EqualTo(d[7].Lua.DoString("return duels.duel.raws." + side).String), side);
            d.Both("duels.duel.teams.a.records[2].chr", "3");
        }

        /// <summary>Both are to send their records, and Yuna's game (7) stands still.</summary>
        private static uint WaitingForRecords(Duelists d)
        {
            d.Agree();
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            d[7].Do("TICK = false");
            byte seq = 0;
            foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) { foreach (var c in d.All) c.Give(who, Pick(id, seq, seq)); seq++; }
            d.Frame();
            Assert.That(d[9].Phase, Is.EqualTo("records"));
            return id;
        }

        // 6: gear the game could not load: none worn, a slot past the 200 there are, an empty record
        [TestCase(0x11, 0x12, true, true)]
        [TestCase(199, 199, true, true)]
        [TestCase(0x11, 0xFF, true, true)]
        [TestCase(0xFF, 0x12, true, false)]
        [TestCase(0xFE, 0x12, true, false)]
        [TestCase(200, 0x12, true, false)]
        [TestCase(0x11, 0xFE, true, false)]
        [TestCase(0x11, 200, true, false)]
        [TestCase(0x11, 0x12, false, false)]
        public void ATeamTheGameCouldNotLoadReadsButFightsNoDuel(int wears, int bears, bool there, bool fights)
        {
            byte[] weapon = there ? null : new byte[Gear];
            byte[] second = Record(2, wears: (byte)wears, bears: (byte)bears, weapon: weapon);
            if (!there) Array.Copy(weapon, 0, second, second.Length - 1 - 3 * Gear, Gear); // the first owned is the one worn
            byte[] team = Team(Record(1), second, Record(5));
            Assert.That(Read(Libraries(), "decode_team", team).Got.IsNil(), Is.False, "the layout is right: the desktop mod's vectors have such a team");
            var d = new Duelists(_dir);
            d[9].Give(7, Records(team, WaitingForRecords(d)));
            d.Frames(6);
            Assert.That((d[9].Phase, d[9].Closed), Is.EqualTo(fights ? ("preview", "nil") : ("nil", "6 by 9 winner nil")));
        }

        [Test]
        public void TheFirstRecordsTheySendCount()
        {
            var d = new Duelists(_dir);
            uint id = WaitingForRecords(d);
            d[9].Give(7, Records(Of(1, 2, 5), id));
            d[9].Give(7, Records(Of(1, 2, 6), id));
            d.Frame();
            d[9].Give(7, Records(Of(0, 1), id));
            d.Frames(6);
            Assert.That(d[9].Phase, Is.EqualTo("preview"), "what came behind them changes nothing");
        }

        [Test]
        public void EitherMayBackOutAtAnyCard([Values("offered", "draft", "records", "preview", "armed")] string phase, [Values(7u, 9u)] uint who)
        {
            int reason = phase == "offered" && who == 7 ? 0 : 5; // there they were asked: that is a no
            var d = new Duelists(_dir);
            if (phase == "offered") d.Challenge();
            else if (phase == "armed") d.Arm();
            else
            {
                d.Agree();
                if (phase == "records") foreach (var c in d.All) c.Do("TICK = false");
                if (phase != "draft") d.Draft();
            }
            if (phase != "offered") d.Phase(phase);
            d.Log.Clear();
            Assert.That(d[who].Say("duels:decline(" + Duelists.Id + ")"), Is.EqualTo("true"));
            d.Carry();
            d.Frames(3);
            Assert.That((d[7].Closed, d[9].Closed), Is.EqualTo(($"{reason} by {who} winner nil", $"{reason} by {who} winner nil")));
            Assert.That(d.Kinds(), Is.EqualTo(who + ":3"));
            foreach (var c in d.All) c.Do("TICK = true");
            d.Frame(3000);
            Assert.That(d[9].Say("#STARTS"), Is.EqualTo("0"));
        }

        [Test]
        public void TheAccepterTakesTheStartOfTheirDuelAndNoOther()
        {
            var d = new Duelists(_dir, ids: new uint[] { 7, 9, 12 });
            d.Arm();
            Assert.That(d.Take(9, 7, raw: "'x'"), Is.EqualTo("drop 10"), "the challenger takes none");
            Assert.That(d.Take(9, 9, raw: "'x'"), Is.EqualTo("drop 10"), "not even their own");
            Assert.That(d.Take(7, 12, raw: "'x'"), Is.EqualTo("drop 10"), "nor from anybody else");
            d.Phase("armed");
            d.Frame(3000);
            Assert.That(d.Take(12, 9), Is.EqualTo("drop 10"), "a third player sits it out");
            Assert.That(d.Take(7, 9, "0x03"), Is.EqualTo("drop nil"), "a shared battle's Start is not ours to judge");
            Assert.That(d.Take(7, 9), Does.StartWith("took "));
            Assert.That(d.Take(7, 9), Is.EqualTo("drop 10"), "once");
            Assert.That(d[7].Phase, Is.EqualTo("loading"));
        }

        [TestCase("0x27", "RAW", "10")]
        [TestCase("0x29", "RAW", "10")]
        [TestCase("0x31", "RAW", "10")]
        [TestCase("0x20", "RAW", "10")]
        [TestCase("0x22", "RAW", "10")]
        [TestCase("0x21", "(function() SHARED = true return RAW end)()", "9")]
        [TestCase("0x21", "nil", "10")]
        [TestCase("0x21", "RAW .. '\\0\\0'", "10")]
        [TestCase("0x21", "RAW:sub(1, -2)", "10")]
        [TestCase("0x21", "'\\0' .. string.char(30) .. RAW:sub(3)", "10")]
        [TestCase("0x21", "RAW:sub(1, 2) .. '\\9' .. RAW:sub(4)", "10")]
        [TestCase("0x21", "RAW:sub(1, 7) .. '\\6' .. RAW:sub(9)", "10")]
        [TestCase("0x21", "(function() BUSY = true return RAW end)()", "9")]
        public void AStartThatIsNotWhatWasAgreedEndsTheDuel(string rules, string raw, string drop)
        {
            var d = new Duelists(_dir);
            d.Arm();
            d.Frame(3000);
            Assert.That(d.Take(7, 9, rules, raw), Is.EqualTo("drop " + drop));
            Assert.That(d[7].Phase, Is.EqualTo("nil"));
            // that Dropped is the challenger's to read
            d[9].Do("duels:on_dropped(7, " + drop + ")");
            Assert.That((d[9].Phase, d[9].Closed), Is.EqualTo(("nil", "nil by 7 winner nil")), "called off: nobody won");
        }

        [TestCase("0x46", "0x46", "35")]
        [TestCase("0x46", "0x42", "33")]
        [TestCase("0x42", "0x46", "33")]
        [TestCase("0x46", "0x46", "163", "true")]
        [TestCase("0x42", "0x46", "161", "true")]
        [TestCase("0x46", "0x46", "35", "false")]
        public void TheStartHasTheParityRulesThatBothAdvertise(string challenger, string accepter, string rules, string quiet = null)
        {
            var d = new Duelists(_dir);
            foreach (var c in d.All) c.Do("CAPS[9], CAPS[7] = " + challenger + ", " + accepter);
            if (quiet != null) d[9].Do("deps.no_cues = function() return " + quiet + " end");
            d.Arm();
            d.Frame(3000);
            Assert.That(d[9].Say("STARTS[1].rules"), Is.EqualTo(rules));
            Assert.That(d.Take(7, 9, rules), Does.StartWith("took "));
        }

        [Test]
        public void NoStartGoesOutOnceTheParityRulesAreGone([Values(7, 9)] int whose)
        {
            var d = new Duelists(_dir);
            d.Arm();
            d[9].Do("CAPS[" + whose + "] = 0x40");
            d.Frame(3000);
            d.Frames(2);
            Assert.That((d[9].Say("#STARTS"), d[9].Closed, d[7].Closed), Is.EqualTo(("0", "5 by 9 winner nil", "5 by 9 winner nil")));
        }

        [Test]
        public void TheStartWaitsForAFreeFieldAndAStageThatFailsCallsItOff()
        {
            var d = new Duelists(_dir);
            d.Arm();
            d[9].Do("BUSY = true");
            d.Frame(5000);
            Assert.That((d[9].Say("#STARTS"), d[9].Phase), Is.EqualTo(("0", "armed")));
            d[9].Do("BUSY, NO_START = false, true");
            d.Frames(3);
            Assert.That((d[9].Closed, d[7].Closed), Is.EqualTo(("5 by 9 winner nil", "5 by 9 winner nil")));
        }

        [Test]
        public void ADroppedBattleIsCalledOffBeforeGoAndLostAfterIt()
        {
            Duelists At(string phase, string name)
            {
                var x = new Duelists(Path.Combine(_dir, name), ids: new uint[] { 7, 9, 12 });
                x.Load();
                if (phase == "fighting") foreach (var c in x.All.Take(2)) Assert.That(c.Say("duels:on_go(9)"), Is.EqualTo("true"));
                return x;
            }
            var d = At("loading", "a");
            foreach (var c in d.All) c.Do("duels:on_dropped(12, 10) duels:on_dropped(12, 8)");
            d.Phase("loading"); // the others sit it out
            d[9].Do("duels:on_dropped(7, 10)");
            Assert.That(d[9].Closed, Is.EqualTo("nil by 7 winner nil"), "refused");

            d = At("fighting", "b");
            foreach (var c in d.All.Take(2)) c.Do("duels:on_dropped(12, 10) duels:on_dropped(12, 11) duels:on_dropped(7, 1)");
            Assert.That((d[7].Closed, d[9].Closed), Is.EqualTo(("nil by 7 winner 9", "nil by 7 winner 9")), "who drops out loses");

            // both find each other silent: the first that the relay carried decides, on both
            d = At("fighting", "c");
            foreach (var c in d.All.Take(2)) c.Do("duels:on_dropped(7, 11) duels:on_dropped(9, 11)");
            Assert.That((d[7].Closed, d[9].Closed), Is.EqualTo(("nil by 9 winner 7", "nil by 9 winner 7")), "who was silent loses");
        }

        /// <summary>Everything of the battle channel in the relay's one order, on both games: "go" the challenger's Go, else who and the
        /// Dropped's reason.</summary>
        private static void Ordered(Duelists d, params string[] said)
        {
            foreach (string s in said) foreach (var c in d.All.Take(2)) c.Do(s == "go" ? "WENT = duels:on_go(9)" : "duels:on_dropped(" + s + ")");
        }

        [Test]
        public void ProposalBeforeGoEndsTheDuelOnBothGames()
        {
            var d = new Duelists(_dir);
            d.Load();
            d.Frame(119999);
            Assert.That((d[7].Say("DROPS"), d[7].Phase), Is.EqualTo(("", "loading")), "119,999 ms");
            d[9].Do("TICK = false"); // the challenger's own clock would call it off too
            d.Frame(1);
            d.Frames(200);
            Assert.That((d[7].Say("DROPS"), d[7].Phase), Is.EqualTo(("8/6", "loading")), "no Go: proposed, once, and nothing is over until the relay has ordered it");
            Ordered(d, "7, 8", "go");
            d.Both("CLOSED and tostring(CLOSED.reason) .. ' by ' .. tostring(CLOSED.by) .. ' winner ' .. tostring(CLOSED.winner)", "nil by 7 winner nil", "called off");
            d.Both("WENT", "false", "a Go behind it starts nothing");
            Assert.That((d[7].Say("DROPS"), d[9].Say("DROPS")), Is.EqualTo(("8/6", "")), "and nobody is reported or wins later");
        }

        [Test]
        public void OwnNoGoCrossesGoAndBothFightOn()
        {
            var d = new Duelists(_dir);
            d.Load();
            d[9].Do("TICK = false");
            d.Frame(120000);
            Assert.That(d[7].Say("DROPS"), Is.EqualTo("8/6"));
            Ordered(d, "go", "7, 8");
            d.Both("WENT", "true");
            d.Phase("fighting"); // the Go came first: the proposal is void on both
            d.Both("CLOSED", "nil");
            Ordered(d, "7, 1");
            Assert.That((d[7].Closed, d[9].Closed), Is.EqualTo(("nil by 7 winner 9", "nil by 7 winner 9")), "and it is a fight like any other");
        }

        [Test]
        public void AProposalTheLinkRefusesGoesOutLater()
        {
            var d = new Duelists(_dir);
            d.Load();
            d[9].Do("TICK = false");
            d[7].Do("REFUSE = true");
            d.Frame(120000);
            d.Frames(3);
            Assert.That((d[7].Say("DROPS"), d[7].Phase), Is.EqualTo(("", "loading")));
            d[7].Do("REFUSE = false");
            d.Frames(3);
            Assert.That(d[7].Say("DROPS"), Is.EqualTo("8/6"));
        }

        [Test]
        public void ADroppedOfEitherKindBeforeGoIsReadAlikeOnBothGames([Values("armed", "loading")] string phase)
        {
            Duelists At(string name)
            {
                var x = new Duelists(Path.Combine(_dir, name));
                if (phase == "armed") x.Arm(); else x.Load();
                return x;
            }
            // nobody can be silent in a fight that has not begun
            var d = At("silent");
            Ordered(d, "7, 11", "9, 11");
            d.Phase(phase);
            // a timeout, proposed or final, is a departure
            foreach (int reason in new[] { 8, 5, 10 })
            {
                d = At("r" + reason);
                d[9].Do("duels:on_dropped(7, " + reason + ")");
                Assert.That(d[9].Closed, Is.EqualTo("nil by 7 winner nil"), phase + ", " + reason);
            }
        }

        [Test]
        public void AnOpponentWhoSaysNothingInTheFightIsReportedOnceAndJudgedByTheRelay()
        {
            var d = new Duelists(_dir);
            d.Load();
            foreach (var c in d.All) c.Do("duels:on_go(9)");
            for (int i = 0; i < 100; i++) { d[9].Do("duels:heard(7)"); d.Frame(1000); }
            Assert.That((d[9].Say("DROPS"), d[9].Phase), Is.EqualTo(("", "fighting")), "they were heard");
            Assert.That(d[7].Say("DROPS"), Is.EqualTo("11"), "90 s of nothing: twice the turn's 45 s");
            Assert.That(d[7].Phase, Is.EqualTo("fighting"), "the relay's order decides, not this clock");
            foreach (var c in d.All) c.Do("duels:on_dropped(7, 11)");
            Assert.That((d[7].Closed, d[9].Closed), Is.EqualTo(("nil by 9 winner 7", "nil by 9 winner 7")));
            var lua = d[7].Lua;
            foreach (var (seconds, ms) in new[] { (45, 90000), (5, 20000), (10, 20000), (11, 22000), (600, 1200000), (0, 90000) })
                Assert.That(lua.DoString("return require('lib.duels').silence_ms(" + seconds + ")").Number, Is.EqualTo(ms), seconds + " s a turn");
        }

        [Test]
        public void OnlyTheOpponentsOwnMessagesShowThatTheyAreThere()
        {
            var d = new Duelists(_dir, ids: new uint[] { 7, 9, 12 });
            d.Load();
            foreach (var c in d.All) c.Do("duels:on_go(9)");
            for (int i = 0; i < 91; i++) { d[7].Do("duels:heard(12) duels:heard(7)"); d.Frame(1000); }
            Assert.That(d[7].Say("DROPS"), Is.EqualTo("11"), "a stranger's are not theirs, nor are ours");
        }

        [Test]
        public void ADroppedOfOurOwnFromBeforeEndsNoDuelThatWaitsForItsStart()
        {
            var d = new Duelists(_dir);
            d.Arm();
            foreach (var c in d.All) c.Do("duels:on_dropped(" + c.Me + ", 1)");
            d.Phase("armed");
        }

        [Test]
        public void APreviewLastsThirtySecondsAndTheAccepterWaitsThirtyThreeForTheStart()
        {
            var d = new Duelists(_dir);
            d.Agree();
            d.Draft();
            d[7].Do("TICK = false");
            double since = double.Parse(d[9].Say("duels.duel.since"));
            d.Frame(since + 29999 - d.Now);
            Assert.That(d[9].Phase, Is.EqualTo("preview"), "29,999 ms");
            d.Frame(1);
            Assert.That(d[9].Closed, Is.EqualTo("5 by 9 winner nil"));

            foreach (var (waits, ms) in new[] { (9u, 30000), (7u, 33000) })
            {
                d = new Duelists(Path.Combine(_dir, "w" + waits));
                d.Arm();
                d[9].Do("BUSY = true"); // no Start
                d[16 - waits].Do("TICK = false");
                since = double.Parse(d[waits].Say("duels.duel.since"));
                d.Frame(since + ms - 1 - d.Now);
                Assert.That(d[waits].Phase, Is.EqualTo("armed"), "player " + waits + ", a millisecond early");
                d.Frame(1);
                Assert.That(d[waits].Closed, Is.EqualTo($"5 by {waits} winner nil"), "player " + waits);
            }
        }

        [Test]
        public void OnlyAFightIsFinished([Values("nil", "asked", "draft", "preview", "armed", "loading")] string phase)
        {
            var d = new Duelists(_dir);
            switch (phase)
            {
                case "asked": d.Challenge(); break;
                case "draft": d.Agree(); break;
                case "preview": d.Agree(); d.Draft(); break;
                case "armed": d.Arm(); break;
                case "loading": d.Load(); break;
            }
            Assert.That((d[7].Say("duels:finish(7)"), d[7].Phase), Is.EqualTo(("false", phase)));
        }

        [Test]
        public void EachReadyIsShown()
        {
            var d = new Duelists(_dir);
            d.Agree();
            d.Draft();
            foreach (var c in d.All) Assert.That(c.Events, Does.EndWith("preview"));
            d[7].Say("duels:ready(" + Duelists.Id + ")");
            d.Carry();
            d.Frame();
            foreach (var c in d.All) Assert.That((c.Events, c.Say("duels.duel.ready[7]")), Is.EqualTo(("preview", "true")), "so that a card can say who waits");
            d[9].Give(7, Ready(uint.Parse(d[9].Say(Duelists.Id))));
            d[9].Frame();
            Assert.That(d[9].Events, Is.EqualTo(""), "said again it is nothing new");
        }

        [Test]
        public void NothingOfAMemberOrARoomStaysBehind([Values("MemberLeft", "lost")] string how)
        {
            var d = new Duelists(_dir, ids: new uint[] { 7, 9, 12 });
            d[7].Do("REFUSE, BUSY = true, true");
            d[7].Give(12, Challenge(0x000C0001, 7));
            d[7].Frame();
            Assert.That(d[7].Say("duels.noes[12] ~= nil"), Is.EqualTo("true"), "a no that the link did not take");
            d[7].Do("TICK = false");
            d[7].Give(12, Challenge(0x000C0002, 7));
            d[7].Frame();
            Assert.That(d[7].Say("#duels.line"), Is.EqualTo("1"), "and a challenge not looked into");
            d[7].Do(how == "lost" ? "room:lost('gone')" : "room:take{ type = 'MemberLeft', id = 12, reason = 1 }");
            d[7].Do("REFUSE, BUSY, TICK = false, false, true");
            if (how == "lost") d[7].Do("JOIN(7, 7, 4, { { id = 7, name = 'P7' }, { id = 12, name = 'P12' } })"); // another room, where 12 is somebody else
            for (int i = 0; i < 5; i++) d[7].Frame();
            Assert.That((d[7].Phase, d[7].Events, d[7].Sent().Count), Is.EqualTo(("nil", "", 0)));
            Assert.That(d[7].Say("(function() local n = 0 for _, t in ipairs{ duels.callers, duels.line, duels.noes } do for _ in pairs(t) do n = n + 1 end end return n end)()"), Is.EqualTo("0"));
        }

        [Test]
        public void ALoadThatNeverEndsIsCalledOff([Values(7u, 9u)] uint who)
        {
            var d = new Duelists(_dir);
            d.Load();
            d[16 - who].Do("TICK = false");
            d.Frame(119000);
            Assert.That(d[who].Phase, Is.EqualTo("loading"));
            d.Frame(1000);
            Assert.That(d[who].Say("DROPS"), Is.EqualTo(who == 9 ? "5" : "8/6"), "no load of the challenger's, no Go for the other");
            if (who == 7) Ordered(d, "7, 8"); // the challenger's word is final; the other's counts when it comes back
            Assert.That(d[who].Closed, Is.EqualTo($"nil by {who} winner nil"));
        }

        [Test]
        public void AnOpponentWhoLeavesTheRoomLeavesNothingBehind([Values("asked", "draft", "preview", "armed", "loading", "fighting")] string phase)
        {
            var d = new Duelists(_dir);
            switch (phase)
            {
                case "asked": d.Challenge(); break;
                case "draft": d.Agree(); break;
                case "preview": d.Agree(); d.Draft(); break;
                case "armed": d.Arm(); break;
                default: d.Load(); if (phase == "fighting") d[7].Do("duels:on_go(9)"); break;
            }
            Assert.That(d[7].Phase, Is.EqualTo(phase));
            d.Log.Clear();
            d[7].Do("room:take{ type = 'MemberLeft', id = 9, reason = 1 }");
            Assert.That((d[7].Phase, d[7].Closed, d[7].Say("duels:authority()")), Is.EqualTo(("nil", "3 by 9 winner " + (phase == "fighting" ? "7" : "nil"), "nil")));
            // a challenge of theirs not looked into yet, and messages that were on the way, find nothing
            d[7].Give(9, Challenge(0x00090076, 7));
            d[7].Do("TICK = false");
            d[7].Frame();
            d[7].Do("TICK = true");
            foreach (byte[] m in new[] { Pick(), Ready(), Accept(), Challenge(0x00090077, 7) }) d[7].Give(9, m);
            d[7].Frame();
            Assert.That((d[7].Phase, d[7].Sent().Count), Is.EqualTo(("nil", 0)));
        }

        [Test]
        public void WhoLeavesTheRoomThemselvesSaysSoFirst()
        {
            var d = new Duelists(_dir);
            d.Agree();
            d.Log.Clear();
            d[9].Do("duels:leave()");
            d.Carry();
            d.Frame();
            Assert.That((d[9].Closed, d[7].Closed, d.Kinds()), Is.EqualTo(("3 by 9 winner nil", "3 by 9 winner nil", "9:3")));
            d.Load();
            foreach (var c in d.All) c.Do("duels:on_go(9)");
            d[9].Do("duels:leave()");
            Assert.That((d[9].Closed, d[9].Say("DROPS")), Is.EqualTo(("3 by 9 winner 7", "1")), "in the fight that is a forfeit");
            d[7].Do("duels:on_dropped(9, 1)");
            Assert.That(d[7].Closed, Is.EqualTo("nil by 9 winner 7"));
            // out of the room without a word: nothing stays
            d.Agree();
            d[7].Do("room:lost('gone')");
            d.Log.Clear();
            Assert.That(d[7].Phase, Is.EqualTo("nil"));
            d[7].Frame();
            Assert.That(d[7].Sent().Count, Is.EqualTo(0));
        }

        [Test]
        public void TheHostsSaveEndsWhatWasAgreed()
        {
            var d = new Duelists(_dir);
            d.Challenge();
            d[7].Do("SHARED = true");
            d.Frames(3);
            Assert.That((d[7].Closed, d[9].Closed), Is.EqualTo(("7 by 7 winner nil", "7 by 7 winner nil")));
            d[7].Do("SHARED = false");
            d.Agree();
            d[7].Do("SHARED = true");
            d.Frames(3);
            Assert.That((d[7].Closed, d[9].Closed), Is.EqualTo(("5 by 7 winner nil", "5 by 7 winner nil")));
        }

        [Test]
        public void WhatTheLinkRefusesGoesOutLater()
        {
            var d = new Duelists(_dir);
            d.Challenge();
            d.Log.Clear();
            d[7].Do("REFUSE = true");
            Assert.That(d[7].Say("duels:accept(" + Duelists.Id + ")"), Does.StartWith("no: "), "the player may press again");
            Assert.That(d[7].Say("duels:decline(" + Duelists.Id + ")"), Is.EqualTo("true"), "a no stands");
            d.Frames(5);
            Assert.That((d[7].Phase, d[9].Phase, d.Log.Count), Is.EqualTo(("nil", "offered", 0)));
            d[7].Do("REFUSE = false");
            d.Frames(3);
            Assert.That((d[9].Closed, d.Kinds()), Is.EqualTo(("0 by 7 winner nil", "7:3")));
            // picks and records of an agreed duel too
            d.Agree();
            foreach (var c in d.All) c.Do("REFUSE = true");
            d.Frames(3, 7500);
            foreach (var c in d.All) c.Do("REFUSE = false");
            d.Frames(3);
            d.Both("duels.duel.draft.a", "0");
        }

        // ---- the bundled mod, as long as the game cannot fight a duel ---------------------------------------------------

        /// <summary>PLAN 4.5: with desktop players in a Wander room the mod claims neither 0x40 nor 0x80, and answers nothing on the
        /// channel, not even a no: a desktop challenge then runs out by itself.</summary>
        [Test]
        public void TheBundledModClaimsNoDuelsAndAnswersNoneOfTheChannel()
        {
            double now = 1000;
            var dialer = new ModNetFakeDialer();
            var state = new ModState { Map = 7, Update = 1, HasLeader = true, LeaderModel = "c001", LeaderKey = 1 };
            NetLink link = null;
            var host = new ModHost(new ModNetServices(), state, id => id == Id, () => now / 1000) { StoreFolder = Path.Combine(_dir, "stores"), MonotonicMs = () => now };
            host.NetOpen = (address, hello) => link = new NetLink(dialer, hello, () => (long)now, () => 0.5, false);
            void Frame(params byte[][] said)
            {
                now += 100;
                state.LeaderX += 1;
                if (said.Length > 0) dialer.Say(link, said);
                link?.Pump();
                host.BeginFrame();
                host.PollNet();
                host.Fire(ModEvent.Frame, 0.1);
                Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            }
            try
            {
                host.LoadAll(Path.Combine(_dir, "mods"), Bundled);
                Assert.That(host.RunAction(Id, "window"), Is.Null);
                Frame();
                Frame();
                var window = host.Find(Id).OpenWindows.First();
                host.Click(window, Enumerable.Range(0, window.Count).First(i => window.Items[i].Kind == ModItemKind.Button && window.Items[i].Text == "Connect"));
                Frame();
                dialer.Welcome(link, 9);
                Frame();
                Frame(FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 9, "{}", new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus")), FakeRelay.ReplayDone(0));
                ulong seq = 1;
                foreach (byte[] m in Messages.Select(m => m.Payload).Append(Records(Of(0, 1, 2))).Append(Challenge(0x00070009, 9)))
                    Frame(FakeRelay.Relayed(7, 9, 0, seq++, m));
                Frame();
                Frame();
                link.Pump();
                var relays = dialer.All.SelectMany(c => c.Written).Where(b => b[0] == 0x06).ToList();
                Assert.That(relays.Any(b => b[1] == 9), Is.False, "nothing on channel 9");
                var poses = relays.Where(b => b[1] == 1).Select(b => b.Skip(11).ToArray()).ToList();
                Assert.That(poses.Count, Is.GreaterThan(3), "it is there and walks");
                Assert.That(poses.Select(b => b[35] & 0xC0), Is.All.EqualTo(0), "neither PVP nor DUELS_OFF");
            }
            finally { host.UnloadAll(); host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        // ---- floods, and the frame's budget ----------------------------------------------------------------------------

        private const long FloodSteps = 10000;

        /// <summary>A game in a phase with an opponent who sends anything at all; what their messages cost it.</summary>
        [Test]
        public void AHundredHostileMessagesStayUnderTheFramesBudget([Values("idle", "asked", "offered", "draft", "records", "preview", "armed", "fighting")] string phase,
            [Values("challenges", "one duel's", "records", "noise", "a stranger's", "a full room's")] string flood)
        {
            var d = new Duelists(_dir, ids: new uint[] { 7, 9, 12 }, more: 13);
            switch (phase)
            {
                case "asked": d.Challenge(); break;
                case "offered": d.Challenge(7, 9); break;
                case "draft": case "records": d.Agree(); break;
                case "preview": d.Agree(); d.Draft(); break;
                case "armed": d.Arm(); break;
                case "fighting": d.Load(); d[7].Do("duels:on_go(9)"); break;
            }
            uint id = phase == "idle" ? 0x00090001 : uint.Parse(d[7].Say(Duelists.Id));
            var me = d[7];
            if (phase == "records")
            {
                byte seq = 0;
                foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) me.Give(who, Pick(id, seq, seq++));
                me.Frame();
                Assert.That(me.Phase, Is.EqualTo("records"));
            }
            var random = new System.Random(5);
            byte[] hollow = Hollow();
            long most = 0;
            for (int frame = 0; frame < 6; frame++)
            {
                for (int i = 0; i < 120; i++)
                {
                    uint from = flood == "a stranger's" ? 12u : flood == "a full room's" ? (i % 15) switch { 0 => 9u, 1 => 12u, var n => 18u + (uint)n } : 9u;
                    byte[] m;
                    switch (flood.EndsWith("r's") || flood.EndsWith("m's") ? new[] { "challenges", "one duel's", "records", "noise" }[i / 15 % 4] : flood)
                    {
                        case "challenges": m = Challenge((from << 16) + (uint)(frame * 200 + i + 1), 7); break;
                        case "one duel's": m = new[] { Accept(id), Pick(id, (byte)(i % 6), (byte)(i % 7)), Ready(id), Rematch(id), Challenge(id, 7) }[i % 5]; break;
                        case "records": m = Packed(id, 3, hollow); break;
                        default: m = new byte[random.Next(0, 60)]; random.NextBytes(m); if (m.Length > 4) { m[0] = (byte)random.Next(1, 9); BitConverter.GetBytes(id).CopyTo(m, 1); } break;
                    }
                    me.Give(from, m);
                }
                me.Frame();
                most = Math.Max(most, me.Steps);
            }
            TestContext.Out.WriteLine($"{phase}, {flood}: most {most} steps for 120 messages, then {me.Phase}");
            Assert.That(most, Is.LessThan(FloodSteps * 95 / 100), "steps, a count, not a time");
            Assert.That(me.Sent().Count, Is.LessThan(12), "and few answers");
            if (flood == "a stranger's" && phase != "idle") Assert.That(me.Phase, Is.EqualTo(phase), "a stranger ends nobody's duel");
            // what was put off for the flood is read after it
            me.Frame();
            Assert.That(me.Steps, Is.LessThan(FloodSteps));
            if (phase == "records" && flood == "records") Assert.That(me.Closed, Is.EqualTo("6 by 7 winner nil"));
        }

        /// <summary>4,096 bytes of deflate that hold nothing: empty blocks with the fixed codes, ten bits each. The dearest stream there is.</summary>
        private static byte[] Hollow()
        {
            var hollow = new byte[4096];
            for (int bit = 0; bit + 10 <= 4096 * 8; bit += 10) hollow[(bit + 1) / 8] |= (byte)(1 << ((bit + 1) % 8));
            return hollow;
        }

        /// <summary>Review 1's dearest frame: we wait for the records, 16 are in the room (8 of them watch), and one frame brings the
        /// opponent's hollow stream, five picks of theirs, and challenges of everybody else: 100 messages.</summary>
        [Test]
        public void AHollowStreamAFewPicksAndACrowdOfChallengesStayUnderTheFramesBudget([Values(64, 100)] int total, [Values(true, false)] bool theirsFirst)
        {
            var d = new Duelists(_dir, more: 14, watching: 8);
            d.Agree();
            var me = d[7];
            uint id = uint.Parse(me.Say(Duelists.Id));
            byte seq = 0;
            foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) me.Give(who, Pick(id, seq, seq++));
            me.Frame();
            Assert.That((me.Phase, me.Say("(function() local n = 0 for _, m in pairs(room.members) do if m.spectator then n = n + 1 end end return n end)()")), Is.EqualTo(("records", "8")));
            var theirs = new List<(uint From, byte[] Payload)> { (9, Packed(id, 3, Hollow())) };
            for (int i = 0; i < 5; i++) theirs.Add((9, Pick(id, (byte)i, 3)));
            var crowd = Enumerable.Range(0, total - theirs.Count).Select(i => (From: 20u + (uint)(i % 14), i)).Select(c => (c.From, Payload: Challenge((c.From << 16) + (uint)c.i + 1, 7)));
            foreach (var (from, m) in theirsFirst ? theirs.Concat(crowd) : crowd.Concat(theirs)) me.Give(from, m);
            me.Most = 0;
            for (int i = 0; i < 6; i++) me.Frame(); // whenever it does the work
            TestContext.Out.WriteLine($"a hollow stream, five picks and a crowd: most {me.Most} steps for {total} messages");
            Assert.That(me.Closed, Is.EqualTo("6 by 7 winner nil"), "it was read, and refused");
            Assert.That(me.Most, Is.LessThan(FloodSteps));
        }

        /// <summary>The same crowd in every frame, and the opponent with a few messages in each, so that work cannot wait for a quiet
        /// one. In each of the frames with dear work: a hollow stream, the longest teams, the last pick, the second Ready.</summary>
        [Test]
        public void DearWorkInACrowdThatNeverStopsStaysUnderTheFramesBudget([Values("hollow", "longest", "last pick", "second ready")] string work,
            [Values("pick", "ready", "challenge")] string kind)
        {
            long most = 0;
            string how = "";
            foreach (int few in new[] { 1, 2, 3, 6, 7, 8, 12 })
            {
                var d = new Duelists(Path.Combine(_dir, "few" + few), more: 14, watching: 8);
                LongestTeams(d);
                uint us = work == "last pick" ? 9u : 7u, them = 16 - us;
                var me = d[us];
                d.Agree();
                uint id = uint.Parse(me.Say(Duelists.Id));
                byte[] dear = null;
                if (work == "second ready")
                {
                    d.Draft();
                    Assert.That(me.Say("duels:ready(" + id + ")"), Is.EqualTo("true"));
                    d.Carry();
                    d.Frame();
                    dear = Ready(id);
                }
                else
                {
                    byte seq = 0;
                    foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }.Take(work == "last pick" ? 5 : 6)) me.Give(who, Pick(id, seq, seq++));
                    me.Frame();
                    dear = work == "last pick" ? Pick(id, 5, 5) : work == "hollow" ? Packed(id, 3, Hollow()) : Records(Team(Record(0, 16, 16), Record(3, 16, 16), Record(4, 16, 16)), id);
                }
                me.Most = 0;
                for (int frame = 0; frame < 14; frame++)
                {
                    long before = me.Most;
                    if (frame == 0) me.Give(them, dear);
                    for (int i = frame == 0 ? 1 : 0; i < few; i++)
                        me.Give(them, kind == "pick" ? Pick(id, (byte)(i % 6), 3) : kind == "ready" ? Ready(id) : Challenge((them << 16) + (uint)(frame * 20 + i + 1), us));
                    for (int i = 0; i < 100 - few; i++) { uint from = 20u + (uint)(i % 14); me.Give(from, Challenge((from << 16) + (uint)(frame * 200 + i + 1), us)); }
                    me.Do("NOW = NOW + 16");
                    me.Frame();
                    if (me.Most > before && me.Most > most) { most = me.Most; how = $"frame {frame}, {few} of the opponent's, then {me.Phase}"; }
                }
            }
            TestContext.Out.WriteLine($"{work} and {kind}s in a crowd: most {most} steps for 100 messages ({how})");
            Assert.That(most, Is.LessThan(FloodSteps), how);
        }

        /// <summary>What a frame reads, no less and no more: eight messages of the opponent, three of anybody else, eight of all of those.</summary>
        [Test]
        public void AFrameReadsEightMessagesOfTheOpponentAndEightOfTheCrowd()
        {
            foreach (int before in new[] { 7, 8 })
            {
                var d = new Duelists(Path.Combine(_dir, "b" + before));
                d.Agree();
                uint id = uint.Parse(d[7].Say(Duelists.Id));
                for (int i = 0; i < before; i++) d[7].Give(9, Ready(id));
                d[7].Give(9, Decline(id, 5));
                d[7].Frame();
                Assert.That(d[7].Phase, Is.EqualTo(before == 7 ? "nil" : "draft"), "their no behind " + before + " other messages");
            }
            var e = new Duelists(Path.Combine(_dir, "crowd"), more: 14);
            e[7].Do("TICK = false");
            for (uint i = 0; i < 14; i++) e[7].Give(20 + i, Challenge((20 + i) << 16 | 1, 7));
            e[7].Frame();
            Assert.That(e[7].Say("duels.line"), Is.EqualTo("20 21 22 23 24 25 26 27"));
        }

        /// <summary>An opponent who never stops holds up the work of their own duel, and nothing else: the others are still read and
        /// answered, and no Start goes out before its block is made.</summary>
        [Test]
        public void AnOpponentWhoNeverStopsHoldsUpOnlyTheirOwnDuel()
        {
            var d = new Duelists(_dir, more: 14);
            d.Agree();
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            byte seq = 0;
            foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) d[7].Give(who, Pick(id, seq, seq++));
            var answered = new HashSet<uint>();
            for (uint frame = 0; frame < 40; frame++)
            {
                for (int i = 0; i < 8; i++) d[7].Give(9, Pick(id, 0, 3));
                for (uint i = 0; i < 14; i++) { uint from = 20 + (i + frame) % 14; d[7].Give(from, Challenge(from << 16 | (frame + 1), 7)); }
                d.Now += 100;
                d[7].Lua.Globals.Set("NOW", DynValue.NewNumber(d.Now));
                d[7].Frame();
                foreach (byte[] m in d[7].Sent().Where(m => m[0] == 3)) answered.Add(BitConverter.ToUInt32(m, 1) >> 16);
            }
            Assert.That(d[7].Phase, Is.EqualTo("records"));
            Assert.That(answered.Count, Is.EqualTo(14), "each of the crowd hears that we are busy, not only the eight of the first frame");

            var e = new Duelists(Path.Combine(_dir, "start"));
            e.Agree();
            e.Draft();
            id = uint.Parse(e[9].Say(Duelists.Id));
            foreach (var c in e.All) Assert.That(c.Say("duels:ready(" + id + ")"), Is.EqualTo("true"));
            e.Carry();
            for (int i = 0; i < 40; i++)
            {
                for (int n = 0; n < 8; n++) e[9].Give(7, Pick(id, 0, 3));
                e.Frame(100);
            }
            Assert.That((e[9].Phase, e[9].Say("#STARTS")), Is.EqualTo(("armed", "0")), "4 s, and no block yet");
            e.Frames(2);
            Assert.That(e[9].Say("#STARTS == 1 and STARTS[1].block ~= nil"), Is.EqualTo("true"));
        }

        /// <summary>Our noes to a crowd come back to us too, and after a stall of the link many at once.</summary>
        [Test]
        public void TheEchoesOfOurOwnNoesPushOutNothingOfTheDuel([Values(8, 20)] int noes)
        {
            var d = new Duelists(_dir, more: 14);
            d.Agree();
            uint id = uint.Parse(d[9].Say(Duelists.Id));
            void Echoes() { for (int i = 0; i < noes; i++) d[9].Give(9, Decline((20u + (uint)(i % 14)) << 16 | 1, 2)); }
            Assert.That(d[9].Say("duels:pick(0)"), Is.EqualTo("true"));
            Echoes();
            d[9].Give(9, Pick(id, 0, 0));
            d[9].Frame();
            Assert.That(d[9].Say("duels.duel.draft.a"), Is.EqualTo("0"), "our pick counts behind them, as it does in the other game");
        }

        [Test]
        public void AHollowStreamAmongTheEchoesOfOurNoesStaysUnderTheFramesBudget([Values(2, 8, 32)] int noes, [Values("pick", "ready")] string kind)
        {
            var d = new Duelists(_dir, more: 14, watching: 8);
            d.Agree();
            var me = d[7];
            uint id = uint.Parse(me.Say(Duelists.Id));
            byte seq = 0;
            foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) me.Give(who, Pick(id, seq, seq++));
            me.Frame();
            me.Most = 0;
            me.Give(9, Packed(id, 3, Hollow()));
            for (int frame = 0; frame < 6; frame++)
            {
                for (int i = 0; i < noes; i++) me.Give(7, Decline((20u + (uint)(i % 14)) << 16 | 1, 2));
                for (int i = frame == 0 ? 1 : 0; i < 2; i++) me.Give(9, kind == "pick" ? Pick(id, (byte)i, 3) : Ready(id));
                for (int i = 0; i < 98 - noes; i++) { uint from = 20u + (uint)(i % 14); me.Give(from, Challenge((from << 16) + (uint)(frame * 200 + i + 1), 7)); }
                me.Frame();
            }
            Assert.That(me.Most, Is.LessThan(FloodSteps));
            me.Frame();
            me.Frame();
            Assert.That(me.Closed, Is.EqualTo("6 by 7 winner nil"), "and it is read in the end");
        }

        // the opponent's own noes to others: their game answers whoever challenges it, and we hear every answer

        /// <summary>A no of the opponent's to somebody else, one of many.</summary>
        private static byte[] NoToAnother(int i, uint from = 9) => Decline((20u + (uint)(i % 14)) << 16 | (uint)(i % 0xFFFF + 1), 2);

        /// <summary>Six picks, the same in both games: each side's records are next.</summary>
        private static uint Picked(Duelists d)
        {
            d.Agree();
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            byte seq = 0;
            foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) { foreach (var c in d.All) c.Give(who, Pick(id, seq, seq)); seq++; }
            return id;
        }

        [Test]
        public void ThePickBehindTheOpponentsNoesToOthersCountsInBothGames([Values(8, 20, 60)] int noes)
        {
            var d = new Duelists(_dir, more: 14);
            d.Agree();
            uint id = uint.Parse(d[9].Say(Duelists.Id));
            foreach (var c in d.All)
            {
                for (int i = 0; i < noes; i++) c.Give(9, NoToAnother(i));
                c.Give(9, Pick(id, 0, 0));
                c.Frame();
            }
            d.Both("duels.duel and duels.duel.draft.a", "0", "the pick behind " + noes + " noes");
            d.Phase("draft");
        }

        [Test]
        public void TheOpponentsNoBehindTheirNoesToOthersEndsTheDuel([Values(8, 60)] int noes, [Values(5, 200)] int reason)
        {
            var d = new Duelists(_dir, more: 14);
            d.Agree();
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            for (int i = 0; i < noes; i++) d[7].Give(9, NoToAnother(i));
            d[7].Give(9, Decline(id, (byte)reason));
            d[7].Frame();
            Assert.That(d[7].Closed, Is.EqualTo((reason == 5 ? 5 : 0) + " by 9 winner nil"));
        }

        /// <summary>A challenge of the opponent's own, taken back while we are in a duel with them, is still taken back.</summary>
        [Test]
        public void AChallengeTheOpponentTakesBackIsForgottenAmongTheirNoes()
        {
            var d = new Duelists(_dir, more: 14);
            d.Agree();
            d[7].Do("TICK = false");
            d[7].Give(9, Challenge(0x00090700, 7));
            d[7].Give(9, NoToAnother(1));
            d[7].Give(9, Decline(0x00090700, 5));
            d[7].Frame();
            Assert.That(d[7].Say("duels.callers[9]"), Is.EqualTo("false"));
        }

        /// <summary>They challenged us and took it back while our own challenge was on its way, and said yes to ours: from then on
        /// their noes to others are passed over as in any duel.</summary>
        [Test]
        public void TheOpponentsNoesToOthersArePassedOverAfterAChallengeTheyTookBack()
        {
            var d = new Duelists(_dir, more: 14);
            Assert.That(d[7].Say("duels:challenge(9)"), Does.Match("^[0-9]+$"));
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            d[7].Give(9, Challenge(0x00090700, 7));
            d[7].Give(9, Decline(0x00090700, 5));
            d[7].Frame();
            d[7].Frame();
            d[7].Give(9, Accept(id));
            d[7].Frame();
            Assert.That((d[7].Phase, d[7].Say("duels.duel.mine")), Is.EqualTo(("draft", "a")));
            d[7].Give(7, Pick(id, 0, 0));
            for (int i = 0; i < 20; i++) d[7].Give(9, NoToAnother(i));
            d[7].Give(9, Pick(id, 1, 1));
            d[7].Frame();
            Assert.That(d[7].Say("duels.duel.draft.b"), Is.EqualTo("1"), "their pick behind their noes");
        }

        /// <summary>The opponent challenges us again in the middle of our duel. Once that is taken back, or read, their noes to others are
        /// passed over again: at once, or from the next frame on.</summary>
        [Test]
        public void TheOpponentsNoesToOthersArePassedOverOnceTheirChallengeIsGone([Values("taken back", "read")] string how)
        {
            var d = new Duelists(_dir, more: 14);
            d.Agree();
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            d[7].Give(9, Challenge(0x00090700, 7));
            if (how == "taken back") d[7].Give(9, Decline(0x00090700, 5));
            else d[7].Frame();
            for (int i = 0; i < 20; i++) d[7].Give(9, NoToAnother(i));
            d[7].Give(9, Pick(id, 0, 0));
            d[7].Frame();
            Assert.That(d[7].Say("duels.duel.draft.a"), Is.EqualTo("0"), "their pick behind their noes");
        }

        /// <summary>We challenge somebody whose own challenge waits unread, and then they take theirs back.</summary>
        [Test]
        public void AChallengeThatWaitedWhenOursWentOutCanStillBeTakenBack()
        {
            var d = new Duelists(_dir);
            d[7].Do("TICK = false");
            d[7].Give(9, Challenge(0x00090700, 7));
            d[7].Frame();
            Assert.That(d[7].Say("duels:challenge(9)"), Does.Match("^[0-9]+$"));
            d[7].Give(9, Decline(0x00090700, 5));
            d[7].Frame();
            Assert.That((d[7].Phase, d[7].Say("duels.callers[9]")), Is.EqualTo(("offered", "false")));
        }

        /// <summary>Who was our opponent before is one of the crowd now: their noes hold up no duel of ours with somebody else.</summary>
        [Test]
        public void TheNoesOfAnEarlierOpponentHoldUpNoLaterDuel()
        {
            var d = new Duelists(_dir, ids: new uint[] { 7, 9, 12 }, more: 14);
            d.Agree();
            Assert.That(d[9].Say("duels:decline(" + Duelists.Id + ")"), Is.EqualTo("true"));
            d.Carry();
            d.Frame();
            Assert.That(d[7].Closed, Is.EqualTo("5 by 9 winner nil"));
            d.Agree(12, 7);
            uint id = uint.Parse(d[7].Say(Duelists.Id));
            byte seq = 0;
            foreach (uint who in new[] { 12u, 7u, 7u, 12u, 12u, 7u }) { foreach (uint to in new[] { 7u, 12u }) d[to].Give(who, Pick(id, seq, seq)); seq++; }
            for (int frame = 0; frame < 12; frame++)
            {
                for (int i = 0; i < 20; i++) d[7].Give(9, NoToAnother(frame * 20 + i));
                d.Frame();
            }
            Assert.That((d[7].Phase, d[12].Phase), Is.EqualTo(("preview", "preview")));
        }

        [Test]
        public void TheOpponentsNoesToOthersHoldUpNoRecords([Values(3, 5, 10, 16)] int noes)
        {
            var d = new Duelists(_dir, more: 14);
            LongestTeams(d);
            Picked(d);
            for (int frame = 0; frame < 12; frame++)
            {
                for (int i = 0; i < noes; i++) d[7].Give(9, NoToAnother(frame * noes + i));
                d.Frame();
            }
            d.Phase("preview");
        }

        /// <summary>The opponent plays the desktop mod: 30 updates a second, and a no to the whole room for every challenge at once.
        /// Others challenge them all the time. (Their game is this mod's too, but hears nothing of the crowd, nor its own noes to it.)</summary>
        [TestCase(30, 1, 120)]
        [TestCase(30, 1, 240)]
        [TestCase(60, 1, 180)]
        [TestCase(60, 1, 240)]
        [TestCase(60, 2, 120)]
        [TestCase(20, 1, 290)]
        public void ADesktopOpponentWhomACrowdChallengesStillGetsToThePreview(int fps, int crowd, int rate)
        {
            const int Rounds = 4, Travel = 60;
            int there = 0;
            string how = "";
            for (int round = 0; round < Rounds; round++)
            {
                var d = new Duelists(Path.Combine(_dir, "round" + round), more: crowd);
                d.Agree();
                foreach (var c in d.All) c.Sent();
                var wire = d.All.ToDictionary(c => c.Me, c => new Queue<(double At, uint From, byte[] Payload)>());
                var next = new Dictionary<uint, double> { [7] = d.Now, [9] = d.Now + round * 7 };
                double owed = 0, pickAt = d.Now + 200;
                int asked = 0, tries = round;
                void Post(uint from, byte[] payload) { foreach (var to in d.All) wire[to.Me].Enqueue((d.Now + Travel, from, payload)); }
                for (int ms = 0; ms < 40000 && !(d[7].Phase == d[9].Phase && (d[7].Phase == "preview" || d[7].Phase == "nil")); )
                {
                    for (int until = ms + 50; ms < until; ms++)
                    {
                        d.Now++;
                        for (owed += rate / 1000.0; owed >= 1; owed--, asked++)
                            for (uint who = 20; who < 20 + crowd; who++) Post(who, Challenge(who << 16 | (uint)(asked + 1), 9));
                        foreach (var c in d.All)
                        {
                            if (d.Now < next[c.Me]) continue;
                            next[c.Me] += 1000.0 / (c.Me == 9 ? 30 : fps);
                            c.Lua.Globals.Set("NOW", DynValue.NewNumber(d.Now));
                            if (d.Now >= pickAt && c.Phase == "draft" && c.Say("duels:pick(" + tries++ % 7 + ")") == "true") pickAt = d.Now + 300;
                            for (int n = 0; (c.Me == 9 || n < 64) && wire[c.Me].Count > 0 && wire[c.Me].Peek().At <= d.Now; n++)
                            {
                                var (_, from, m) = wire[c.Me].Dequeue();
                                if (c.Me == 9 && from >= 20) Post(9, Decline(BitConverter.ToUInt32(m, 1), 2));
                                else if (c.Me != 9 || m[0] != 3 || BitConverter.ToUInt32(m, 1) >> 16 < 20) c.Give(from, m);
                            }
                            c.Frame();
                            foreach (byte[] m in c.Sent()) Post(c.Me, m);
                        }
                    }
                }
                if (d[7].Phase == "preview" && d[9].Phase == "preview") there++; else how = d[7].Closed;
            }
            Assert.That(there, Is.EqualTo(Rounds), how);
        }

        /// <summary>A hostile opponent: as many noes to others as a frame holds, and the dearest stream there is among them.</summary>
        [Test]
        public void AHollowStreamAmongTheOpponentsNoesToOthersStaysUnderTheFramesBudget([Values("first", "last")] string stream, [Values(1, 14)] int frames)
        {
            var d = new Duelists(_dir, more: 14, watching: 8);
            uint id = Picked(d);
            var me = d[7];
            me.Frame();
            Assert.That(me.Phase, Is.EqualTo("records"));
            me.Most = 0;
            for (int frame = 0; frame < frames; frame++)
            {
                if (frame == 0 && stream == "first") me.Give(9, Packed(id, 3, Hollow()));
                for (int i = 0; i < 98; i++) me.Give(9, NoToAnother(frame * 98 + i));
                if (frame == 0 && stream == "last") me.Give(9, Packed(id, 3, Hollow()));
                me.Do("NOW = NOW + 16");
                me.Frame();
            }
            for (int i = 0; i < 6; i++) me.Frame();
            TestContext.Out.WriteLine($"98 noes to others and a hollow stream, {frames} frames: most {me.Most} steps");
            Assert.That(me.Most, Is.LessThan(FloodSteps));
            Assert.That(me.Closed, Is.EqualTo("6 by 7 winner nil"), "it was read in the end, and refused");
        }

        /// <summary>The same with a crowd that never stops, and with as much else of the opponent's as a frame still reads, ahead of the
        /// noes or behind them (dearer: once eight are read, nothing more of theirs is looked at). As many messages as main.lua takes.</summary>
        [Test]
        public void TheOpponentsNoesToOthersInACrowdStayUnderTheFramesBudget([Values("draft", "hollow", "longest", "last pick", "second ready")] string at,
            [Values("pick", "ready", "challenge")] string kind)
        {
            const int Taken = 64;
            long most = 0;
            string how = "";
            foreach (int noes in new[] { 4, 16, 17, 47, 62 })
                foreach (var (others, first) in new[] { (0, true), (2, true), (2, false), (8, true), (8, false) })
                {
                    if (noes + others > Taken) continue;
                    var d = new Duelists(Path.Combine(_dir, "noes" + noes + "_" + others + first), more: 14, watching: 8);
                    LongestTeams(d);
                    uint us = at == "last pick" ? 9u : 7u, them = 16 - us;
                    var me = d[us];
                    d.Agree();
                    uint id = uint.Parse(me.Say(Duelists.Id));
                    byte[] dear = null;
                    if (at == "second ready")
                    {
                        d.Draft();
                        Assert.That(me.Say("duels:ready(" + id + ")"), Is.EqualTo("true"));
                        d.Carry();
                        d.Frame();
                        dear = Ready(id);
                    }
                    else if (at != "draft")
                    {
                        byte seq = 0;
                        foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }.Take(at == "last pick" ? 5 : 6)) me.Give(who, Pick(id, seq, seq++));
                        me.Frame();
                        dear = at == "last pick" ? Pick(id, 5, 5) : at == "hollow" ? Packed(id, 3, Hollow()) : Records(Team(Record(0, 16, 16), Record(3, 16, 16), Record(4, 16, 16)), id);
                    }
                    for (int frame = 0; frame < 14; frame++)
                    {
                        var theirs = new List<byte[]>();
                        if (frame == 0 && dear != null) theirs.Add(dear);
                        for (int i = theirs.Count; i < others; i++)
                            theirs.Add(kind == "pick" ? Pick(id, (byte)(i % 6), 3) : kind == "ready" ? Ready(id) : Challenge((them << 16) + (uint)(frame * 20 + i + 1), us));
                        if (first) foreach (byte[] m in theirs) me.Give(them, m);
                        for (int i = 0; i < noes; i++) me.Give(them, NoToAnother(frame * 64 + i));
                        for (int i = 0; i < Taken - noes - theirs.Count; i++) { uint from = 20u + (uint)(i % 14); me.Give(from, Challenge((from << 16) + (uint)(frame * 200 + i + 1), us)); }
                        if (!first) foreach (byte[] m in theirs) me.Give(them, m);
                        me.Do("NOW = NOW + 16");
                        string before = me.Phase;
                        me.Frame();
                        if (me.Steps > most) { most = me.Steps; how = $"frame {frame}, {noes} noes to others and {others} more {(first ? "ahead" : "behind")}, {before} then {me.Phase}"; }
                    }
                }
            TestContext.Out.WriteLine($"{at}, noes to others and {kind}s in a crowd: most {most} steps for {Taken} messages ({how})");
            Assert.That(most, Is.LessThan(FloodSteps), how);
        }

        /// <summary>What a frame with a piece of dear work may still hold: two messages of the opponent's, or eight noes passed over for each.</summary>
        [Test]
        public void DearWorkWaitsForAFrameWithAtMostTwoMessagesOfTheOpponentOrSixteenNoes()
        {
            foreach (var (few, noes, echoes, goes) in new[] { (2, 0, 0, true), (3, 0, 0, false), (1, 0, 8, true), (1, 0, 9, false), (0, 16, 0, true), (0, 17, 0, false), (1, 4, 4, true), (2, 1, 0, false) })
            {
                var d = new Duelists(Path.Combine(_dir, "calm" + few + "_" + noes + "_" + echoes), more: 14);
                uint id = Picked(d);
                d[7].Do("TICK = false");
                d[7].Frame();
                Assert.That((d[7].Phase, d[7].Say("duels.duel.team"), d[7].Say("duels.duel.raw")), Is.EqualTo(("records", "nil", "nil")));
                d[7].Do("TICK = true duels:tick()");
                Assert.That((d[7].Say("duels.duel.team ~= nil"), d[7].Say("duels.duel.raw")), Is.EqualTo(("false", "nil")), "six picks came in this frame");
                d[7].Frame();
                Assert.That((d[7].Say("duels.duel.team ~= nil"), d[7].Say("duels.duel.raw")), Is.EqualTo(("true", "nil")));
                for (int i = 0; i < few; i++) d[7].Give(9, Pick(id, 0, 3));
                for (int i = 0; i < noes; i++) d[7].Give(9, NoToAnother(i));
                for (int i = 0; i < echoes; i++) d[7].Give(7, NoToAnother(i));
                d[7].Frame();
                Assert.That(d[7].Say("duels.duel.raw ~= nil"), Is.EqualTo(goes ? "true" : "false"), $"{few} of theirs, {noes} noes of theirs to others, {echoes} echoes");
                d[7].Frame();
                Assert.That(d[7].Say("duels.duel.raw ~= nil"), Is.EqualTo("true"), "and the next frame does it");
            }
        }

        private static void LongestTeams(Duelists d)
        {
            foreach (var c in d.All)
                c.Do("local make = TEAM TEAM = function(chars) local t = make(chars) for _, r in ipairs(t.records) do r.weapons, r.armours = r.weapon:rep(16), r.armour:rep(16) end return t end");
        }

        [Test]
        public void ACrowdThatFloodsDrownsNoDuel()
        {
            var d = new Duelists(_dir, ids: new uint[] { 7, 9 }, more: 14);
            LongestTeams(d);
            void Crowd()
            {
                foreach (var c in d.All)
                    for (uint i = 0; i < 112; i++) c.Give(20 + i % 14, i % 3 == 0 ? Packed(Duel, 3, new byte[4096]) : Challenge((20 + i % 14) << 16 | (uint)d.Now + i, i % 2 == 0 ? c.Me : 40));
            }
            void Step(string say = null, uint who = 9)
            {
                Crowd(); // ahead of the two in the relay's order
                if (say != null) Assert.That(d[who].Say(say), Is.EqualTo("true"), say);
                d.Carry();
                d.Frame();
            }
            d.Challenge();
            Step("duels:accept(" + Duelists.Id + ")", 7);
            int chr = 0;
            foreach (uint who in new[] { 9u, 7u, 7u, 9u, 9u, 7u }) Step("duels:pick(" + chr++ + ")", who);
            for (int i = 0; i < 12; i++) Step(); // six pieces of work, each at most a frame late for the crowd
            d.Phase("preview");
            foreach (var c in d.All) Step("duels:ready(" + Duelists.Id + ")", c.Me);
            d.Phase("armed");
            TestContext.Out.WriteLine($"a duel in a crowd that floods: most {d.All.Max(c => c.Most)} steps in a frame");
            Assert.That(d.All.Max(c => c.Most), Is.LessThan(FloodSteps * 95 / 100));
        }

        [Test]
        public void AWholeDuelIsLittleWorkInEveryFrame()
        {
            var d = new Duelists(_dir);
            LongestTeams(d);
            d.Load();
            TestContext.Out.WriteLine($"a whole duel: most {d.All.Max(c => c.Most)} steps in a frame");
            Assert.That(d.All.Max(c => c.Most), Is.LessThan(FloodSteps / 2));
        }

        [Test]
        public void NoiseInEveryPhaseNeverRaisesNorAgreesToAnything([Values(1, 2, 3, 4)] int seed)
        {
            var random = new System.Random(seed);
            for (int round = 0; round < 6; round++)
            {
                var d = new Duelists(Path.Combine(_dir, "r" + round));
                if (round > 0) d.Challenge();
                if (round == 2) { d[7].Say("duels:accept(" + Duelists.Id + ")"); d.Carry(); d.Frame(); }
                if (round == 3) { d[7].Say("duels:accept(" + Duelists.Id + ")"); d.Carry(); d.Frame(); d.Draft(); }
                bool agreed = round == 2 || round == 3;
                d.Carry();
                d.Log.Clear();
                for (int frame = 0; frame < 60; frame++)
                {
                    string at = d[7].Say(Duelists.Id.Replace("duels.duel.id", "duels.duel and duels.duel.id or 0x90001"));
                    uint id = uint.Parse(at);
                    for (int i = 0; i < 4; i++)
                    {
                        byte[] m = new[]
                        {
                            Challenge(random.Next(2) == 0 ? id : 0x00090000u + (uint)random.Next(1, 9), 7, (byte)random.Next(2), 50, (byte)random.Next(3)), Accept(id), Pick(id, (byte)random.Next(7), (byte)random.Next(8)),
                            Records(Of(0, 1), id, 2), Ready(id), Rematch(id), Decline(id, (byte)random.Next(12)),
                        }[random.Next(100) < 97 ? random.Next(6) : 6];
                        if (random.Next(3) == 0) m[random.Next(m.Length)] = (byte)random.Next(256);
                        d[7].Give(9, m);
                    }
                    d[7].Do("NOW = NOW + " + random.Next(0, 200));
                    d[7].Frame();
                    foreach (byte[] sent in d[7].Sent())
                        if (!agreed) Assert.That(sent[0], Is.EqualTo(3), "a player who said yes to nothing sends nothing but no");
                    if (!agreed) Assert.That(d[7].Phase, Is.EqualTo("nil").Or.EqualTo("asked"));
                    Assert.That(d[7].Say("#STARTS"), Is.EqualTo("0"));
                    Assert.That(d[7].Phase, Is.Not.EqualTo("armed"), "nobody pressed Fight here");
                }
            }
        }

        // ---- the desktop mod's vectors, where they are at hand -------------------------------------------------------

        private static JObject Vectors()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_PVP_VECTORS");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_PVP_VECTORS is unset (the desktop mod's docs/pvp-vectors.json)");
            return JObject.Parse(File.ReadAllText(path));
        }

        [Test]
        public void TheVectorsOfChannelNineReadAndAreWrittenTheSame()
        {
            var root = Vectors();
            var lua = Libraries();
            var names = new Dictionary<string, string> { ["starter_id"] = "starter", ["recipe_version"] = "recipe" };
            int cases = 0;
            foreach (var c in root["channel9"])
            {
                string name = (string)c["name"], hex = (string)c["hex"];
                var got = Read(lua, "decode", FakeRelay.FromHex(hex)).Got;
                Assert.That(got.IsNil(), Is.False, name);
                foreach (var f in (JObject)c["fields"])
                    Assert.That(N(got, names.TryGetValue(f.Key, out string ours) ? ours : f.Key), Is.EqualTo((double)f.Value), name + "." + f.Key);
                Assert.That(Hex(Write(lua, "encode", got).Bytes), Is.EqualTo(hex), name);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(16));
        }

        [Test]
        public void TheVectorsOfTheOpponentBlockReadOrAreNoDuel()
        {
            var root = (JObject)Vectors()["opponent_block"];
            var lua = Libraries();
            var good = root["good"].ToArray();
            foreach (var c in good)
            {
                string name = (string)c["name"], hex = (string)c["hex"];
                var (got, why) = Read(lua, "decode_block", FakeRelay.FromHex(hex));
                Assert.That(got.IsNil(), Is.False, name + ": " + why);
                Assert.That((N(got, "mode"), N(got, "bracket"), N(got, "flags"), N(got, "id")),
                    Is.EqualTo(((double)c["mode"], (double)c["bracket"], (double)c["pvp_flags"], (double)c["duel_id"])), name);
                Assert.That(got.Table.Get("chars").Table.Values.Select(v => v.Number), Is.EqualTo(c["team_a"].Select(v => (double)v)), name);
                Assert.That(got.Table.Get("team").Table.Get("records").Table.Values.Select(v => N(v, "chr")), Is.EqualTo(c["team_b"].Select(v => (double)v)), name);
                Assert.That(Hex(Write(lua, "encode_block", got).Bytes), Is.EqualTo(hex), name);
            }
            var bad = root["not_a_duel"].ToArray();
            foreach (var c in bad) Assert.That(Read(lua, "decode_block", FakeRelay.FromHex((string)c["hex"])).Got.IsNil(), Is.True, (string)c["name"]);
            string team = (string)root["team_records_hex"];
            Assert.That(Hex(Write(lua, "encode_team", Read(lua, "decode_team", FakeRelay.FromHex(team)).Got).Bytes), Is.EqualTo(team));
            Assert.That((good.Length, bad.Length), Is.EqualTo((2, 14)));
        }

        [Test]
        public void TheVectorsOfTheDraftGoTheSameWay()
        {
            var root = (JObject)Vectors()["draft"];
            var lua = Libraries();
            Assert.That(root["order"].Select(v => ((string)v).ToLowerInvariant()), Is.EqualTo(lua.DoString("return require('lib.duels').ORDER").Table.Values.Select(v => v.String)));
            var verdicts = new Dictionary<string, string>
            { ["Accepted"] = "true", ["Struck"] = "taken", ["NotYourTurn"] = "turn", ["WrongSeq"] = "seq", ["BadCharacter"] = "character", ["Done"] = "done" };
            int cases = 0;
            foreach (var c in root["cases"])
            {
                string name = (string)c["name"];
                lua.DoString("D = require('lib.duels').draft()");
                var said = c["steps"].Select(s => lua.DoString($"local ok, why = require('lib.duels').take_pick(D, '{((string)s["team"]).ToLowerInvariant()}', {s["seq"]}, {s["chr"]}) return ok and 'true' or why").String).ToArray();
                Assert.That(said, Is.EqualTo(c["expect"]["verdicts"].Select(v => verdicts[(string)v])), name);
                Assert.That(lua.DoString("return D.a").Table.Values.Select(v => (int)v.Number), Is.EqualTo(c["expect"]["a"].Select(v => (int)v)), name);
                Assert.That(lua.DoString("return D.b").Table.Values.Select(v => (int)v.Number), Is.EqualTo(c["expect"]["b"].Select(v => (int)v)), name);
                Assert.That(lua.DoString("return tostring(D.done == true) .. ' ' .. tostring(D.failed == true)").String,
                    Is.EqualTo(((bool)c["expect"]["done"] ? "true" : "false") + " " + ((bool)c["expect"]["failed"] ? "true" : "false")), name);
                cases++;
            }
            foreach (var c in root["auto_pick"])
            {
                string Set(string key) => string.Join(", ", Enumerable.Range(0, 7).Where(i => ((int)c[key] >> i & 1) == 1).Select(i => "[" + i + "] = true"));
                Assert.That(lua.DoString($"return require('lib.duels').auto_pick({{ pool = {{ {Set("pool")} }}, front = {{ {string.Join(", ", c["front"])} }} }}, {{ {Set("struck")} }})").Number,
                    Is.EqualTo((double)c["expect"]), (string)c["name"]);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(12));
        }

        [Test]
        public void TheVectorsOfTheRulesByteAreRefusedAndNoOther()
        {
            var bad = Vectors()["rules"]["errors"].Select(v => (int)v).ToArray();
            var lua = Libraries();
            Assert.That(Enumerable.Range(0, 256).Where(r => (r & 0x20) != 0 && !lua.DoString("return require('lib.duels').is_duel(" + r + ")").Boolean), Is.EqualTo(bad));
            Assert.That(Enumerable.Range(0, 256).Where(r => (r & 0x20) == 0).Any(r => lua.DoString("return require('lib.duels').is_duel(" + r + ")").Boolean), Is.False);
            Assert.That(bad.Length, Is.EqualTo(112));
        }
    }
}
