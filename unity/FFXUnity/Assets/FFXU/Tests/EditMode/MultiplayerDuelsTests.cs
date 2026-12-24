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
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>A mod host with the mod's libraries in the mod's sandbox, and <paramref name="main"/> in place of its main.lua.</summary>
        private static ModHost Sandbox(string dir, string main)
        {
            string folder = Path.Combine(dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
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
                if (v <= 8) Read_(Decline(reason: (byte)v), "reason " + v); else Refused(Decline(reason: (byte)v), "reason " + v);
                if (v <= 6 || v == 0xFF) Read_(Pick(chr: (byte)v), "character " + v); else Refused(Pick(chr: (byte)v), "character " + v);
                if (v >= 1 && v <= 3) Read_(Records(new byte[700], n: (byte)v), v + " records"); else Refused(Records(new byte[700], n: (byte)v), v + " records");
            }
            foreach (byte[] nobody in new[] { Challenge(0), Accept(0), Decline(0), Pick(0), Records(new byte[700], 0), Rematch(0), Ready(0) })
                Refused(nobody, "duel 0 is no duel");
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
                         ("a packed team over 4 KiB", Packed(Duel, 3, new byte[4097])),
                     })
                Assert.That(Take(payload).Refused, Is.True, what);
            // the dearest stream that fits: empty blocks with the fixed codes, ten bits each
            var blocks = new List<bool>();
            while (blocks.Count + 10 <= 4096 * 8) blocks.AddRange(new[] { false, true, false, false, false, false, false, false, false, false });
            var hollow = new byte[4096];
            for (int i = 0; i < blocks.Count; i++) if (blocks[i]) hollow[i / 8] |= (byte)(1 << (i % 8));
            var worst = Take(Packed(Duel, 3, hollow));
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
                         "{ kind = 0, id = 1 }", "{ kind = 8, id = 1 }", "{ id = 1 }", "{ kind = 7 }", "{ kind = 7, id = 0 }", "{ kind = 7, id = -1 }", "{ kind = 7, id = 1.5 }",
                         "{ kind = 7, id = 0x100000000 }", "{ kind = 7, id = 'x' }", "{ kind = 3, id = 1, reason = 9 }", "{ kind = 3, id = 1 }", "{ kind = 4, id = 1, seq = 0, chr = 7 }",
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
            foreach (byte[] other in new[] { Block(Of(2), new byte[] { 4 }, bracket: 0), Block(Of(0, 1), new byte[] { 6, 5 }, bracket: 100, id: 0xFFFFFFFF) })
                Assert.That(Hex(Write(lua, "encode_block", Read(lua, "decode_block", other).Got).Bytes), Is.EqualTo(Hex(other)));
        }

        [Test]
        public void ABlockThatIsNoDuelIsRefused()
        {
            var lua = Libraries();
            byte[] them = Of(1, 3, 6);
            var bad = new List<(string, byte[])>
            {
                ("mode 1", Block(them, mode: 1)), ("mode 255", Block(them, mode: 255)), ("aeons", Block(them, flags: 1)), ("flag 0x80", Block(them, flags: 0x80)),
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
    }
}
