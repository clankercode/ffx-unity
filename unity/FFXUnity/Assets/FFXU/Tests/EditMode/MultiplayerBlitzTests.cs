// FFXU (lane mp-plugin-blitz): blitzball duels, channel 10 of the relay. The multiplayer mod's lib/blitz.lua (its messages, the
// way from an invite to the match, the lockstep of the two games) against bytes written here, apart from the mod's own Lua.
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
    public sealed class MultiplayerBlitzTests
    {
        private const string Id = "multiplayer";
        private const uint Match = 0x23450007;
        private const int SaveSize = 0x68C0, SeedSize = 282, StartHead = 298, MostPacked = 0x8000, Movement = 0x254;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-blitz-" + Guid.NewGuid().ToString("N"));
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

        private static byte[] Raw(string text) => text.Select(c => (byte)c).ToArray();

        /// <summary>A raw deflate stream, as another client's library makes it.</summary>
        private static byte[] Deflate(byte[] raw)
        {
            var packed = new MemoryStream();
            using (var d = new DeflateStream(packed, System.IO.Compression.CompressionLevel.Optimal, true)) d.Write(raw, 0, raw.Length);
            return packed.ToArray();
        }

        /// <summary>lib/blitz.lua's decode on a payload: what it gives, and why not. It must never raise.</summary>
        private static (DynValue Got, string Why) Read(Script lua, byte[] payload)
        {
            var both = lua.Call(lua.DoString("return require('lib.blitz').decode"), DynValue.NewString(FakeRelay.Text(payload)));
            var got = both.ToScalar();
            string why = both.Type == DataType.Tuple && both.Tuple.Length > 1 ? both.Tuple[1].CastToString() : null;
            if (got.IsNil()) Assert.That(why, Is.Not.Null.And.Not.Empty, "it says why: " + Hex(payload.Take(40).ToArray()));
            else Assert.That(got.Type, Is.EqualTo(DataType.Table));
            return (got, why);
        }

        private static (byte[] Bytes, string Why) Write(Script lua, DynValue message)
        {
            var both = lua.Call(lua.DoString("return require('lib.blitz').encode"), message);
            var got = both.ToScalar();
            return got.IsNil() ? (null, both.Tuple[1].String) : (Raw(got.String), null);
        }

        private static double N(DynValue table, string key) => table.Table.Get(key).Number;

        // ---- channel 10, the messages ----------------------------------------------------------------------------------

        private static byte[] Head(byte kind, uint id, Action<BinaryWriter> rest = null) =>
            Bytes(w => { w.Write(kind); w.Write(id); rest?.Invoke(w); });
        private static byte[] Invite(uint id = Match, uint to = 9, byte version = 1, byte mode = 0, byte flags = 0, byte[] levels = null) =>
            Head(1, id, w => { w.Write(to); w.Write(version); w.Write(mode); w.Write(flags); w.Write(levels ?? new byte[] { 12, 3, 5, 7, 9, 11 }); });
        private static byte[] Accept(uint id = Match, byte version = 1, byte team = 3) => Head(2, id, w => { w.Write(version); w.Write(team); });
        private static byte[] Decline(uint id = Match, byte reason = 0) => Head(3, id, w => w.Write(reason));
        private static byte[] Ready(uint id = Match) => Head(5, id);
        private static byte[] Go(uint id = Match) => Head(6, id);
        private static byte[] Decide(uint id, uint tick, params (int Site, int Var, int Value)[] choices) =>
            Head(7, id, w =>
            {
                w.Write(tick);
                w.Write((byte)choices.Length);
                foreach (var c in choices) { w.Write((byte)c.Site); w.Write((ushort)c.Var); w.Write((short)c.Value); }
            });
        private static byte[] Aim(uint id, uint tick, params (int X, int Y)[] shots) =>
            Head(8, id, w => { w.Write(tick); w.Write((byte)shots.Length); foreach (var s in shots) { w.Write((sbyte)s.X); w.Write((sbyte)s.Y); } });
        private static byte[] HashOf(uint id, uint tick, uint h) => Head(9, id, w => { w.Write(tick); w.Write(h); });
        private static byte[] End(uint id = Match, byte a = 0, byte b = 0, byte reason = 0) => Head(10, id, w => { w.Write(a); w.Write(b); w.Write(reason); });
        private static byte[] Confirm(uint id = Match) => Head(11, id);

        private static byte[] Seed() => Enumerable.Range(0, SeedSize).Select(i => (byte)(i * 13 + 5)).ToArray();
        /// <summary>A save block of made-up bytes that packs to a few KiB, with Movement on Auto.</summary>
        private static byte[] Save(int salt = 0)
        {
            var save = Enumerable.Range(0, SaveSize).Select(i => (byte)(i % 7 == 0 ? i * 31 + salt : 0)).ToArray();
            Array.Clear(save, Movement, 4);
            return save;
        }
        private static byte[] Start(uint id, byte[] packed, byte ev = 0, byte source = 0, byte team = 3, uint size = SaveSize, uint? length = null) =>
            Head(4, id, w =>
            {
                w.Write(ev); w.Write(source); w.Write(team); w.Write(Seed()); w.Write(size); w.Write(length ?? (uint)packed.Length); w.Write(packed);
            });

        /// <summary>Every short message, its bytes and the table it is in Lua.</summary>
        private static readonly (string Name, byte[] Payload, string Lua)[] Messages =
        {
            ("invite", Invite(0xFFFF0102, 0xFFFFFFFE, 2, 3, 0x81), "{ kind = 1, id = 0xFFFF0102, to = 0xFFFFFFFE, version = 2, mode = 3, flags = 0x81, levels = { 12, 3, 5, 7, 9, 11 } }"),
            ("accept", Accept(0x80000001, 1, 4), "{ kind = 2, id = 0x80000001, version = 1, opp_team = 4 }"),
            ("decline", Decline(reason: 6), "{ kind = 3, id = 0x23450007, reason = 6 }"),
            ("ready", Ready(), "{ kind = 5, id = 0x23450007 }"),
            ("go", Go(), "{ kind = 6, id = 0x23450007 }"),
            ("decide, one", Decide(Match, 1018, (1, 257, -1)), "{ kind = 7, id = 0x23450007, tick = 1018, choices = { { site = 1, var = 257, value = -1 } } }"),
            ("decide, four", Decide(Match, 0xFFFFFFFE, (1, 257, 0), (2, 0xFFFF, 32767), (3, 202, -32768), (8, 0, 2)),
                "{ kind = 7, id = 0x23450007, tick = 0xFFFFFFFE, choices = { { site = 1, var = 257, value = 0 }, { site = 2, var = 0xFFFF, value = 32767 }, " +
                "{ site = 3, var = 202, value = -32768 }, { site = 8, var = 0, value = 2 } } }"),
            ("aim", Aim(Match, 300, (0, -128), (127, 5), (-6, 0)), "{ kind = 8, id = 0x23450007, tick = 300, shots = { { x = 0, y = -128 }, { x = 127, y = 5 }, { x = -6, y = 0 } } }"),
            ("hash", HashOf(Match, 2970, 0xDEADBEEF), "{ kind = 9, id = 0x23450007, tick = 2970, h = 0xDEADBEEF }"),
            ("end", End(Match, 3, 255, 2), "{ kind = 10, id = 0x23450007, score_a = 3, score_b = 255, reason = 2 }"),
            ("confirm", Confirm(), "{ kind = 11, id = 0x23450007 }"),
        };

        private static void Same(DynValue got, DynValue expected, string what)
        {
            Assert.That(got.Type, Is.EqualTo(expected.Type), what);
            if (expected.Type != DataType.Table) { Assert.That(got.ToObject(), Is.EqualTo(expected.ToObject()), what); return; }
            Assert.That(got.Table.Pairs.Count(), Is.EqualTo(expected.Table.Pairs.Count()), what + ": nothing more, nothing less");
            foreach (var field in expected.Table.Pairs) Same(got.Table.Get(field.Key), field.Value, what + "." + field.Key.ToPrintString());
        }

        [Test]
        public void EveryShortMessageIsWrittenAndReadByteForByte()
        {
            var lua = Libraries();
            foreach (var (name, payload, text) in Messages)
            {
                var message = lua.DoString("return " + text);
                var (raw, why) = Write(lua, message);
                Assert.That(raw, Is.Not.Null, name + ": " + why);
                Assert.That(Hex(raw), Is.EqualTo(Hex(payload)), name);
                Same(Read(lua, payload).Got, message, name);
            }
            Assert.That(Messages.Select(m => m.Payload.Length), Is.EqualTo(new[] { 18, 7, 6, 5, 5, 15, 30, 16, 13, 8, 5 }));
        }

        [Test]
        public void AStartCarriesTheSeedAndTheWholeSaveBlock()
        {
            var lua = Libraries();
            byte[] save = Save(), payload = Start(Match, Deflate(save), team: 2);
            var (got, why) = Read(lua, payload);
            Assert.That(got.IsNil(), Is.False, why);
            Assert.That((N(got, "kind"), N(got, "id"), N(got, "event"), N(got, "team_b_source"), N(got, "opp_team")), Is.EqualTo((4.0, (double)Match, 0.0, 0.0, 2.0)));
            Assert.That(Raw(got.Table.Get("seed").String), Is.EqualTo(Seed()));
            Assert.That(Raw(got.Table.Get("save").String), Is.EqualTo(save));
            var (again, whyNot) = Write(lua, got);
            Assert.That(again, Is.Not.Null, whyNot);
            Assert.That(Hex(again.Take(StartHead - 4).ToArray()), Is.EqualTo(Hex(payload.Take(StartHead - 4).ToArray())), "all but the packed block");
            Assert.That(BitConverter.ToUInt32(again, StartHead - 4), Is.EqualTo(again.Length - StartHead), "its length, which ends the message");
            var back = new MemoryStream();
            using (var d = new DeflateStream(new MemoryStream(again, StartHead, again.Length - StartHead), CompressionMode.Decompress)) d.CopyTo(back);
            Assert.That(back.ToArray(), Is.EqualTo(save));
        }

        [Test]
        public void AMessageThatIsNotExactlyItsLengthIsRefused()
        {
            var lua = Libraries();
            foreach (var (name, payload, _) in Messages)
            {
                for (int size = 0; size < payload.Length; size++)
                    Assert.That(Read(lua, payload.Take(size).ToArray()).Got.IsNil(), Is.True, name + ", " + size + " bytes");
                foreach (byte tail in new byte[] { 0, 1, 0xFF })
                    Assert.That(Read(lua, payload.Append(tail).ToArray()).Got.IsNil(), Is.True, name + " and a byte " + tail);
            }
            byte[] start = Start(Match, Deflate(Save()));
            foreach (int size in new[] { 1, 5, 70, 71, StartHead - 1, StartHead, StartHead + 1, start.Length / 2, start.Length - 1 })
                Assert.That(Read(lua, start.Take(size).ToArray()).Got.IsNil(), Is.True, "a Start of " + size + " bytes");
        }

        [Test]
        public void KindsCountsAndSitesThatDoNotExistAreRefused()
        {
            var lua = Libraries();
            void Refused(byte[] payload, string what) => Assert.That(Read(lua, payload).Got.IsNil(), Is.True, what);
            void Reads(byte[] payload, string what) => Assert.That(Read(lua, payload).Got.IsNil(), Is.False, what);
            for (int kind = 0; kind < 256; kind++)
                if (kind < 1 || kind > 11)
                    foreach (int size in new[] { 1, 5, 6, 7, 8, 13, 15, 18, 400 })
                        Refused(new[] { (byte)kind }.Concat(Enumerable.Repeat((byte)1, size - 1)).ToArray(), "kind " + kind);
            // a count that says one thing and a length that says another, and counts over the limit with all their bytes
            for (int n = 0; n < 256; n++)
            {
                byte[] decide = Decide(Match, 5, Enumerable.Repeat((1, 257, 0), n).ToArray()), aim = Aim(Match, 5, Enumerable.Repeat((1, 2), n).ToArray());
                if (n >= 1 && n <= 4) Reads(decide, n + " choices"); else Refused(decide, n + " choices");
                if (n >= 1 && n <= 30) Reads(aim, n + " shots"); else Refused(aim, n + " shots");
                byte[] lies = Decide(Match, 5, (1, 257, 0), (2, 258, 0));
                lies[9] = (byte)n;
                if (n != 2) Refused(lies, "two choices that say " + n);
            }
            for (int site = 0; site < 256; site++)
                if (site >= 1 && site <= 8) Reads(Decide(Match, 5, (site, 257, 0)), "site " + site); else Refused(Decide(Match, 5, (site, 257, 0)), "site " + site);
        }

        /// <summary>The rules leave these to the player's side of the reader: a reason of a later version still ends the match, and
        /// another version is told so.</summary>
        [Test]
        public void AReasonOrAVersionOfLaterStillReads()
        {
            var lua = Libraries();
            Assert.That(N(Read(lua, Decline(reason: 200)).Got, "reason"), Is.EqualTo(200));
            Assert.That(N(Read(lua, End(reason: 200)).Got, "reason"), Is.EqualTo(200));
            Assert.That(N(Read(lua, Invite(version: 9)).Got, "version"), Is.EqualTo(9));
            Assert.That(N(Read(lua, Accept(team: 200)).Got, "opp_team"), Is.EqualTo(200));
        }

        /// <summary>A deflate stream of empty blocks (ten bits each) that never ends: nothing in it, and all of it work.</summary>
        private static byte[] Hollow(int size)
        {
            var hollow = new byte[size];
            for (int bit = 0; bit + 10 <= size * 8; bit += 10) hollow[(bit + 1) / 8] |= (byte)(1 << ((bit + 1) % 8));
            return hollow;
        }

        [Test]
        public void AStartWhoseBlockIsNotOneWholeSaveIsRefused()
        {
            var lua = Libraries();
            byte[] save = Save(), good = Deflate(save), auto = Save();
            void Refused(byte[] payload, string what) => Assert.That(Read(lua, payload).Got.IsNil(), Is.True, what);
            Assert.That(Read(lua, Start(Match, good)).Got.IsNil(), Is.False);
            foreach (int at in new[] { Movement, Movement + 1, Movement + 3 })
            {
                auto = Save();
                auto[at] = 1;
                Refused(Start(Match, Deflate(auto)), "Movement is not Auto, byte " + at);
            }
            Refused(Start(Match, Deflate(save.Take(SaveSize - 1).ToArray())), "a byte short");
            Refused(Start(Match, Deflate(save.Append((byte)0).ToArray())), "a byte over");
            Refused(Start(Match, Deflate(new byte[1 << 20])), "a bomb");
            Refused(Start(Match, good, size: SaveSize - 1), "another size");
            Refused(Start(Match, good, size: 0), "no size");
            Refused(Start(Match, good, length: (uint)good.Length - 1), "a length that is not the rest");
            Refused(Start(Match, good, length: 0xFFFFFFFF), "a length no message has");
            Refused(Start(Match, good.Append((byte)0).ToArray()), "a byte behind the stream");
            Refused(Start(Match, good.Concat(good).ToArray()), "two streams");
            Refused(Start(Match, good.Take(good.Length - 1).ToArray()), "a stream cut short");
            Refused(Start(Match, new byte[0]), "no stream");
            Refused(Start(Match, Enumerable.Repeat((byte)0xFF, 64).ToArray()), "no deflate");
            Refused(Start(Match, Hollow(MostPacked)), "blocks of nothing");
            Refused(Start(Match, new byte[MostPacked + 1]), "more than a packed block may have");
        }

        [Test]
        public void WhatWouldNotReadIsNotWritten()
        {
            var lua = Libraries();
            foreach (string text in new[]
                     {
                         "{}", "{ kind = 12, id = 1 }", "{ kind = 0, id = 1 }", "{ kind = 5 }", "{ kind = 5, id = -1 }", "{ kind = 5, id = 2^32 }", "{ kind = 5, id = 1.5 }", "{ kind = 5, id = 'x' }",
                         "{ kind = 1, id = 1, to = 2, version = 1, mode = 0, flags = 0, levels = { 1, 2, 3, 4, 5 } }",
                         "{ kind = 1, id = 1, to = 2, version = 1, mode = 0, flags = 0, levels = { 1, 2, 3, 4, 5, 256 } }",
                         "{ kind = 2, id = 1, version = 1 }", "{ kind = 3, id = 1, reason = 256 }",
                         "{ kind = 7, id = 1, tick = 1, choices = {} }", "{ kind = 7, id = 1, tick = 1 }",
                         "{ kind = 7, id = 1, tick = 1, choices = { { site = 9, var = 1, value = 1 } } }", "{ kind = 7, id = 1, tick = 1, choices = { { site = 1, var = 1, value = 40000 } } }",
                         "(function() local t = {} for i = 1, 5 do t[i] = { site = 1, var = 1, value = 1 } end return { kind = 7, id = 1, tick = 1, choices = t } end)()",
                         "{ kind = 8, id = 1, tick = 1, shots = {} }", "{ kind = 9, id = 1, tick = 1 }", "{ kind = 10, id = 1, score_a = 1, score_b = 300, reason = 0 }",
                         "{ kind = 4, id = 1, event = 0, team_b_source = 0, opp_team = 1, seed = ('x'):rep(281), save = ('\\0'):rep(0x68C0) }",
                         "{ kind = 4, id = 1, event = 0, team_b_source = 0, opp_team = 1, seed = ('x'):rep(282), save = ('\\0'):rep(0x68BF) }",
                         "{ kind = 4, id = 1, event = 0, team_b_source = 0, opp_team = 1, seed = ('x'):rep(282), save = ('\\1'):rep(0x68C0) }",
                         "{ kind = 4, id = 1, event = 0, team_b_source = 0, opp_team = 1, seed = ('x'):rep(282) }",
                     })
            {
                var (raw, why) = Write(lua, lua.DoString("return " + text));
                Assert.That(raw, Is.Null, text);
                Assert.That(why, Is.Not.Empty, text);
            }
        }

        [Test]
        public void NoiseNeverRaisesAndWhatReadsIsWrittenTheSame([Values(1, 2, 3)] int seed)
        {
            var lua = Libraries();
            var random = new System.Random(seed);
            int read = 0;
            for (int i = 0; i < 1500; i++)
            {
                byte[] payload;
                if (i % 3 == 0) { payload = new byte[random.Next(0, 80)]; random.NextBytes(payload); if (payload.Length > 0) payload[0] = (byte)random.Next(0, 14); }
                else
                {
                    payload = (byte[])Messages[random.Next(Messages.Length)].Payload.Clone();
                    for (int n = random.Next(0, 3); n > 0; n--) payload[random.Next(payload.Length)] = (byte)random.Next(256);
                }
                var got = Read(lua, payload).Got;
                if (got.IsNil()) continue;
                read++;
                Assert.That(Hex(Write(lua, got).Bytes), Is.EqualTo(Hex(payload)));
            }
            Assert.That(read, Is.GreaterThan(300));
        }

        // ---- the desktop mod's vectors, where they are at hand ----------------------------------------------------------

        private static JObject Vectors()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_BLITZ_VECTORS");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_BLITZ_VECTORS is unset (the desktop mod's docs/blitz-vectors.json)");
            return JObject.Parse(File.ReadAllText(path));
        }

        private static uint Fnv(byte[] data) => data.Aggregate(2166136261u, (h, b) => (h ^ b) * 16777619u);

        [Test]
        public void TheVectorsOfChannelTenReadAndAreWrittenTheSame()
        {
            var root = Vectors();
            var lua = Libraries();
            int same = 0, starts = 0, bad = 0;
            foreach (var c in root["messages"])
            {
                string name = (string)c["name"], hex = ((string)c["hex"])?.ToLowerInvariant();
                if (hex == null)
                {
                    // the head alone, with what the block behind it hashes to: start_full is the whole message
                    byte[] full = FakeRelay.FromHex((string)root["messages"].First(m => (string)m["name"] == "start_full")["hex"]);
                    var got = Read(lua, full).Got;
                    Assert.That(got.IsNil(), Is.False, name);
                    byte[] save = Raw(got.Table.Get("save").String), seed = Raw(got.Table.Get("seed").String);
                    Assert.That((save.Length, Fnv(save)), Is.EqualTo(((int)c["save_len"], (uint)c["save_fnv"])), name);
                    Assert.That((BitConverter.ToUInt32(seed, 0), BitConverter.ToUInt32(seed, 268), BitConverter.ToUInt32(seed, 272), BitConverter.ToUInt32(seed, 276), BitConverter.ToUInt16(seed, 280)),
                        Is.EqualTo(((uint)c["seed"]["brnd0"], (uint)c["seed"]["brnd67"], (uint)c["seed"]["rnd"], (uint)c["seed"]["rnd2"], (ushort)c["seed"]["rand_fixed"])), name);
                    string head = ((string)c["head_hex"]).ToLowerInvariant();
                    Assert.That(Hex(Write(lua, got).Bytes), Does.StartWith(head), name + ", written again");
                    starts++;
                    continue;
                }
                var (message, why) = Read(lua, FakeRelay.FromHex(hex));
                Assert.That(message.IsNil(), Is.False, name + ": " + why);
                if (name.StartsWith("start")) { starts++; continue; }
                Assert.That(Hex(Write(lua, message).Bytes), Is.EqualTo(hex), name);
                same++;
            }
            foreach (var c in root["bad_messages"])
            {
                Assert.That(Read(lua, FakeRelay.FromHex((string)c["hex"])).Got.IsNil(), Is.True, (string)c["name"]);
                bad++;
            }
            Assert.That((same, starts, bad), Is.EqualTo((14, 2, 22)));
        }

        [Test]
        public void TheNumbersOfTheVectorsAreOurs()
        {
            var root = Vectors();
            var lua = Libraries();
            double Ours(string name) => lua.DoString("return require('lib.blitz')." + name).Number;
            Assert.That((int)root["channel"], Is.EqualTo(Ours("CHANNEL")));
            foreach (var r in (JObject)root["decline_reasons"]) Assert.That(Ours(r.Key.ToUpperInvariant()), Is.EqualTo((double)r.Value), r.Key);
            var ends = new Dictionary<string, string> { ["full_time"] = "FULL_TIME", ["forfeit"] = "FORFEIT", ["left"] = "GONE", ["called_off"] = "CALLED_OFF" };
            foreach (var r in (JObject)root["end_reasons"]) Assert.That(Ours(ends[r.Key]), Is.EqualTo((double)r.Value), r.Key);
            var sites = new Dictionary<string, string>
            { ["breakthrough"] = "BREAKTHROUGH", ["action"] = "ACTION", ["pass_to"] = "PASS_TO", ["tech_shot"] = "TECH_SHOT", ["tech_pass"] = "TECH_PASS", ["tech_dribble"] = "TECH_DRIBBLE" };
            foreach (var s in sites) Assert.That(Ours(s.Value), Is.EqualTo((double)root["sites"][s.Key]), s.Key);
            Assert.That((Ours("CAPS2_BLITZ"), Ours("CAPS2_BLITZ_OFF")), Is.EqualTo(((double)root["pose_caps2"]["bits"]["blitz"], (double)root["pose_caps2"]["bits"]["blitz_off"])));
        }
    }
}
