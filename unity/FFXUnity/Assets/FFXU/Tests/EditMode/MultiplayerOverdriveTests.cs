// FFXU (lane mp-plugin-overdrive): the Overdrives of a battle the multiplayer mod shares (lib/overdrive.lua). Its messages,
// Limit and Reel, against bytes written here, apart from the mod's own Lua; then the controller over a made-up
// ffxu.overdrive_sync (mod API 64) that does what the native side does, alone and with several games in one room.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerOverdriveTests
    {
        private const string Id = "multiplayer";
        private const uint Battle = 0x00090001;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-overdrive-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        /// <summary>The mod's own folder with <paramref name="main"/> in place of its main.lua, loaded.</summary>
        private static ModHost Load(string dir, string main)
        {
            string from = Path.Combine(Application.streamingAssetsPath, "mods", Id), to = Path.Combine(dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(to, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(from, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(to, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(from, ModManifest.FileName), Path.Combine(to, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(to, "main.lua"), main);
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host;
        }

        // ---- the messages, written here from the protocol's notes ----------------------------------------------------------

        private static byte[] Bytes(Action<BinaryWriter> fields)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) fields(w);
            return stream.ToArray();
        }

        private static byte[] Limit(byte chr = 5, int seq = 1, int count = 1, float x = 1.5f, float y = 4, uint battle = Battle, byte kind = 11) =>
            Bytes(w => { w.Write(kind); w.Write(battle); w.Write(chr); w.Write(seq); w.Write(count); w.Write(x); w.Write(y); });

        /// <summary>The symbols of one spin: <paramref name="reel"/> 0 Element, 1 Attack, 2 Status, 3 Aurochs Reels.</summary>
        private static byte[] Spin(int reel, byte a = 6, byte b = 6, byte c = 5)
        {
            var s = Enumerable.Repeat((byte)0xFF, 12).ToArray();
            (s[3 * reel], s[3 * reel + 1], s[3 * reel + 2]) = (a, b, c);
            return s;
        }

        private static byte[] Reel(int seq = 1, byte[] symbols = null, float time = 7.5f, float start = 20, uint battle = Battle, byte chr = 4, byte kind = 12) =>
            Bytes(w =>
            {
                w.Write(kind); w.Write(battle); w.Write(chr); w.Write(seq); w.Write(symbols ?? Spin(0)); w.Write(time); w.Write(start);
                for (uint i = 0; i < 68; i++) w.Write(unchecked(0x9E3779B9u * (i + 1)));
            });

        private static byte[] With(byte[] body, int at, params byte[] bytes)
        {
            body = (byte[])body.Clone();
            bytes.CopyTo(body, at);
            return body;
        }

        /// <summary>Whether a player's game makes such a message, as the notes have it: for everything a test makes up.</summary>
        private static bool Fits(byte[] b)
        {
            bool Finite(int at) { float f = BitConverter.ToSingle(b, at); return !float.IsNaN(f) && !float.IsInfinity(f); }
            if (b.Length != 22 && b.Length != 302 || b[0] != (b.Length == 22 ? 11 : 12)) return false;
            int seq = BitConverter.ToInt32(b, 6);
            if (seq < 1 || seq > 1024) return false;
            if (b.Length == 22)
            {
                int count = BitConverter.ToInt32(b, 10);
                return b[5] is 0 or 2 or 5 && count >= 0 && count <= (b[5] == 5 ? 16 : 1) && Finite(14) && Finite(18);
            }
            var spins = Enumerable.Range(0, 4).Select(i => b.Skip(10 + 3 * i).Take(3).ToArray()).ToList();
            return b[5] == 4 && Finite(22) && Finite(26) && spins.All(s => s.All(x => x == 0xFF) || s.All(x => x <= 10)) && spins.Any(s => s[0] <= 10);
        }

        private static readonly byte[][] NotNumbers =
        {
            BitConverter.GetBytes(float.NaN), BitConverter.GetBytes(float.PositiveInfinity), BitConverter.GetBytes(float.NegativeInfinity),
            new byte[] { 1, 0, 0x80, 0x7F }, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF },
        };

        /// <summary>The module's own reading and writing, for a test to call.</summary>
        private sealed class Codec
        {
            private readonly Script _lua;
            private readonly Table _module;
            public Codec(string dir)
            {
                _lua = Load(dir, "").Find(Id).Script;
                _module = _lua.DoString("return require('lib.overdrive')").Table;
            }

            public DynValue Call(string name, params DynValue[] args) => _lua.Call(_module.Get(name), args);
            public DynValue Lua(string code) => _lua.DoString("local overdrive = require('lib.overdrive') " + code);

            /// <summary>Why it is refused, or null. All three readers must say the same, and none may raise.</summary>
            public string Refusal(byte[] body) => Refusal(DynValue.NewString(FakeRelay.Text(body)), body.Length > 0 ? body[0] : (byte)0);

            public string Refusal(DynValue body, byte kind)
            {
                string Why(string name)
                {
                    var got = Call(name, body);
                    if (got.ToScalar().Type == DataType.Table) return null;
                    Assert.That((got.Type, got.Tuple?.Length, got.ToScalar().IsNil(), got.Tuple?[1].Type), Is.EqualTo((DataType.Tuple, (int?)2, true, (DataType?)DataType.String)), name);
                    Assert.That(got.Tuple[1].String, Is.Not.Empty, name);
                    return got.Tuple[1].String;
                }
                string why = Why("inspect"), limit = Why("decode_limit"), reel = Why("decode_reel");
                Assert.That((limit == null, reel == null), Is.EqualTo((why == null && kind == 11, why == null && kind == 12)), "the readers agree");
                return why;
            }

            public void Agrees(byte[] body, string what) => Assert.That(Refusal(body) == null, Is.EqualTo(Fits(body)), what + ": " + FakeRelay.Hex(body));

            public byte[] Encode(string name, DynValue message)
            {
                var got = Call(name, message);
                Assert.That(got.Type, Is.EqualTo(DataType.String), got.ToString());
                return got.String.Select(c => checked((byte)c)).ToArray();
            }
        }

        [TestCase((byte)0, 0)]
        [TestCase((byte)0, 1)]
        [TestCase((byte)2, 0)]
        [TestCase((byte)2, 1)]
        [TestCase((byte)5, 0)]
        [TestCase((byte)5, 16)]
        public void ALimitIsReadAndWrittenAgainByteForByte(byte chr, int count)
        {
            var codec = new Codec(_dir);
            byte[] body = Limit(chr, 1024, count, 1.8f, -0.25f, 0xFFFFFFFE);
            var got = codec.Call("decode_limit", DynValue.NewString(FakeRelay.Text(body)));
            Assert.That(got.Type, Is.EqualTo(DataType.Table), got.ToString());
            double N(string key) => got.Table.Get(key).Number;
            Assert.That((N("battle"), N("chr"), N("seq"), N("count"), N("x"), N("y")), Is.EqualTo((4294967294.0, (double)chr, 1024.0, (double)count, (double)1.8f, -0.25)));
            Assert.That(FakeRelay.Hex(codec.Encode("encode_limit", got)), Is.EqualTo(FakeRelay.Hex(body)));
            var head = codec.Call("inspect", DynValue.NewString(FakeRelay.Text(body))).Table;
            Assert.That((head.Get("kind").Number, head.Get("battle").Number, head.Get("chr").Number, head.Get("seq").Number), Is.EqualTo((11.0, 4294967294.0, (double)chr, 1024.0)));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(-1)]
        public void AReelIsReadAndWrittenAgainWithAllItsWords(int reel)
        {
            // Attack, Status and Aurochs Reels leave the first three at 0xFF; -1: all four spins ran
            byte[] symbols = reel >= 0 ? Spin(reel, 0, 10, 9) : new byte[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 0 };
            var codec = new Codec(_dir);
            byte[] body = Reel(3, symbols, 17.433332f);
            var got = codec.Call("decode_reel", DynValue.NewString(FakeRelay.Text(body)));
            Assert.That(got.Type, Is.EqualTo(DataType.Table), got.ToString());
            var t = got.Table;
            Assert.That((t.Get("battle").Number, t.Get("chr").Number, t.Get("seq").Number, t.Get("time").Number, t.Get("start").Number),
                Is.EqualTo(((double)Battle, 4.0, 3.0, (double)17.433332f, 20.0)));
            Assert.That(t.Get("symbols").Table.Values.Select(v => (byte)v.Number), Is.EqualTo(symbols));
            Assert.That(t.Get("brnd").Table.Values.Select(v => (uint)v.Number), Is.EqualTo(Enumerable.Range(1, 68).Select(i => unchecked(0x9E3779B9u * (uint)i))));
            Assert.That(FakeRelay.Hex(codec.Encode("encode_reel", got)), Is.EqualTo(FakeRelay.Hex(body)));
            var head = codec.Call("inspect", DynValue.NewString(FakeRelay.Text(body))).Table;
            Assert.That((head.Get("kind").Number, head.Get("chr").Number, head.Get("seq").Number), Is.EqualTo((12.0, 4.0, 3.0)));
        }

        [Test]
        public void TheBytesAreTheOnesSpelledOut()
        {
            // by hand, so that a slip in this file's own writer cannot hide one of the mod's
            var codec = new Codec(_dir);
            var limit = codec.Lua("return overdrive.encode_limit{ battle = 0x30001, chr = 5, seq = 2, count = 7, x = 1.5, y = 4 }").String;
            Assert.That(FakeRelay.Hex(limit), Is.EqualTo("0b" + "01000300" + "05" + "02000000" + "07000000" + "0000c03f" + "00008040"));
            var reel = codec.Lua("local words = {} for i = 1, 68 do words[i] = i end return overdrive.encode_reel{ battle = 0x30001, chr = 4, seq = 1, "
                + "symbols = { 255, 255, 255, 6, 6, 5, 255, 255, 255, 255, 255, 255 }, time = 7.5, start = 20, brnd = words }").String;
            Assert.That(FakeRelay.Hex(reel).Substring(0, 76), Is.EqualTo("0c" + "01000300" + "04" + "01000000" + "ffffff060605ffffffffffff" + "0000f040" + "0000a041" + "01000000" + "02000000"));
            Assert.That((reel.Length, FakeRelay.Hex(reel).Substring(596)), Is.EqualTo((302, "44000000")));
        }

        [Test]
        public void AnyOtherLengthIsRefused()
        {
            var codec = new Codec(_dir);
            foreach (byte[] whole in new[] { Limit(), Reel() })
            {
                Assert.That(codec.Refusal(whole), Is.Null);
                for (int n = 0; n < 330; n++) codec.Agrees(whole.Concat(new byte[330]).Take(n).ToArray(), n + " bytes");
                Assert.That(codec.Refusal(whole.Concat(whole).ToArray()), Is.Not.Null, "two in one");
            }
        }

        [Test]
        public void AnotherKindCharacterCountOrPlaceInTheRowIsRefused()
        {
            var codec = new Codec(_dir);
            foreach (byte[] good in new[] { Limit(0), Limit(5), Reel() })
            {
                for (int v = 0; v < 256; v++) { codec.Agrees(With(good, 0, (byte)v), "kind"); codec.Agrees(With(good, 5, (byte)v), "character"); }
                foreach (int seq in new[] { 1, 2, 255, 256, 1023, 1024, 1025, 0, -1, 2048, 0x10001, 0x1000001, int.MinValue, int.MinValue + 1, int.MaxValue })
                {
                    codec.Agrees(With(good, 6, BitConverter.GetBytes(seq)), "seq " + seq);
                    Assert.That(codec.Refusal(With(good, 6, BitConverter.GetBytes(seq))) == null, Is.EqualTo(seq >= 1 && seq <= 1024), "seq " + seq);
                }
            }
            foreach (byte chr in new byte[] { 1, 3, 4, 6, 7 }) Assert.That(codec.Refusal(Limit(chr)), Is.Not.Null, "a limit of " + chr);
            foreach (byte chr in new byte[] { 0, 2, 5 })
                foreach (int count in new[] { 0, 1, 2, 15, 16, 17, -1, 0x100, 0x101, 0x10001, 0x1000001, int.MinValue, int.MaxValue })
                    Assert.That(codec.Refusal(Limit(chr, count: count)) == null, Is.EqualTo(count is 0 or 1 || chr == 5 && count is 2 or 15 or 16 && chr == 5), $"{count} of {chr}");
        }

        [Test]
        public void ANumberThatIsNoneIsRefused()
        {
            var codec = new Codec(_dir);
            foreach (byte[] f in NotNumbers)
            {
                foreach (int at in new[] { 14, 18 }) Assert.That(codec.Refusal(With(Limit(), at, f)), Is.Not.Null, "at " + at + ": " + FakeRelay.Hex(f));
                foreach (int at in new[] { 22, 26 }) Assert.That(codec.Refusal(With(Reel(), at, f)), Is.Not.Null, "at " + at + ": " + FakeRelay.Hex(f));
            }
            foreach (float f in new[] { 0f, -0f, float.MaxValue, float.MinValue, float.Epsilon, -1.5f })
                Assert.That((codec.Refusal(Limit(x: f, y: f)), codec.Refusal(Reel(time: f, start: f))), Is.EqualTo(((string)null, (string)null)), "" + f);
        }

        [Test]
        public void EachSpinRanWholeOrNotAtAllAndOneOfThemDid()
        {
            var codec = new Codec(_dir);
            Assert.That(codec.Refusal(Reel(symbols: Enumerable.Repeat((byte)0xFF, 12).ToArray())), Is.Not.Null, "no spin ran: a game that takes it crashes");
            for (int reel = 0; reel < 4; reel++)
            {
                Assert.That(codec.Refusal(Reel(symbols: Spin(reel))), Is.Null, "reel " + reel);
                for (int k = 0; k < 12; k++)
                    for (int v = 0; v < 256; v++)
                    {
                        byte[] symbols = With(Spin(reel), k, (byte)v);
                        bool fits = k / 3 == reel ? v <= 10 : v == 255;
                        Assert.That(codec.Refusal(Reel(symbols: symbols)) == null, Is.EqualTo(fits), $"reel {reel}: {v} at {k}");
                    }
            }
            Assert.That(codec.Refusal(Reel(symbols: Spin(0).Zip(Spin(2), Math.Min).ToArray())), Is.Null, "two spins");
        }

        [Test]
        public void NoiseIsReadAsTheNotesSayOrRefusedAndNeverRaises()
        {
            var codec = new Codec(_dir);
            var random = new System.Random(64);
            int good = 0;
            for (int i = 0; i < 8000; i++)
            {
                byte[] body;
                switch (i % 4)
                {
                    case 0: body = new byte[random.Next(0, 330)]; random.NextBytes(body); break;
                    case 1: body = new byte[random.Next(2) == 0 ? 22 : 302]; random.NextBytes(body); body[0] = (byte)(body.Length == 22 ? 11 : 12); break;
                    case 2: body = With(Limit((byte)(random.Next(3) switch { 0 => 0, 1 => 2, _ => 5 })), random.Next(22), (byte)random.Next(256)); break;
                    default: body = With(Reel(symbols: Spin(random.Next(4))), random.Next(30), (byte)random.Next(256)); break;
                }
                codec.Agrees(body, "noise " + i);
                if (Fits(body)) good++;
            }
            Assert.That(good, Is.InRange(1000, 7000), "both sorts were there");
        }

        [Test]
        public void WhatIsNoByteStringIsRefusedToo()
        {
            var codec = new Codec(_dir);
            foreach (var v in new[] { DynValue.Nil, DynValue.NewNumber(11), DynValue.True, DynValue.NewTable(new Table(null)) })
                Assert.That(codec.Refusal(v, 0), Is.Not.Null, v.ToString());
            // a character over 255 is no byte: ffxu.bytes would raise for it
            foreach (int at in new[] { 0, 1, 5, 6, 10, 14, 17, 21 })
            {
                var text = FakeRelay.Text(Limit()).ToCharArray();
                text[at] = (char)(text[at] + 256);
                var got = codec.Call("decode_limit", DynValue.NewString(new string(text)));
                Assert.That(got.ToScalar().IsNil(), Is.True, "a limit's character " + at);
            }
            foreach (int at in new[] { 0, 1, 5, 6, 10, 13, 22, 25, 30, 301 })
            {
                var text = FakeRelay.Text(Reel()).ToCharArray();
                text[at] = (char)(text[at] + 256);
                var got = codec.Call("decode_reel", DynValue.NewString(new string(text)));
                Assert.That(got.ToScalar().IsNil(), Is.True, "a reel's character " + at);
            }
        }

        [Test]
        public void WhatNoGameGivesIsNotWritten()
        {
            var codec = new Codec(_dir);
            const string Make = "local words = {} for i = 1, 68 do words[i] = i end "
                + "local good = { limit = { battle = 1, chr = 5, seq = 1, count = 16, x = 1, y = 2 }, "
                + "reel = { battle = 1, chr = 4, seq = 1, symbols = { 1, 2, 3, 255, 255, 255, 255, 255, 255, 255, 255, 255 }, time = 1, start = 2, brnd = words } } ";
            string Why(string kind, string change)
            {
                var got = codec.Lua(Make + "local m = good." + kind + " " + change + " return overdrive.encode_" + kind + "(m)");
                if (got.Type == DataType.String) return null;
                Assert.That((got.Tuple?.Length, got.ToScalar().IsNil()), Is.EqualTo(((int?)2, true)), kind + " " + change);
                return got.Tuple[1].String;
            }
            foreach (string kind in new[] { "limit", "reel" })
            {
                Assert.That(Why(kind, ""), Is.Null);
                foreach (string bad in new[] { "m = nil", "m = 5", "m = {}", "m.battle = nil", "m.battle = -1", "m.battle = 2^32", "m.battle = 1.5", "m.battle = '1'", "m.chr = 1",
                             "m.chr = nil", "m.seq = 0", "m.seq = 1025", "m.seq = 1.5", "m.seq = nil", "m.seq = 0/0" })
                    Assert.That(Why(kind, bad), Is.Not.Null.And.Not.Empty, kind + ": " + bad);
            }
            foreach (string bad in new[] { "m.count = 17", "m.count = -1", "m.count = 1.5", "m.count = nil", "m.chr = 0", "m.chr = 2", "m.chr = 4", "m.x = nil", "m.x = '1'", "m.x = 0/0",
                         "m.x = 1/0", "m.y = -1/0", "m.y = 1e300" })
                Assert.That(Why("limit", bad), Is.Not.Null.And.Not.Empty, bad);
            foreach (string bad in new[] { "m.symbols = nil", "m.symbols[1] = 255", "m.symbols[3] = 11", "m.symbols[4] = 1", "m.symbols[12] = 254", "m.symbols[12] = nil", "m.symbols[13] = 255",
                         "m.symbols[1] = 'x'", "m.symbols[1] = 0.5", "for i = 1, 3 do m.symbols[i] = 255 end", "m.time = 0/0", "m.start = 1/0", "m.start = nil", "m.brnd = nil", "m.brnd[68] = nil",
                         "m.brnd[69] = 1", "m.brnd[1] = -1", "m.brnd[1] = 2^32", "m.brnd[34] = 'x'", "m.chr = 5" })
                Assert.That(Why("reel", bad), Is.Not.Null.And.Not.Empty, bad);
        }
    }
}
