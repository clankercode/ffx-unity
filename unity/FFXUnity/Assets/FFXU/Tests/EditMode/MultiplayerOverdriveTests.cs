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

        internal static byte[] Limit(byte chr = 5, int seq = 1, int count = 1, float x = 1.5f, float y = 4, uint battle = Battle, byte kind = 11) =>
            Bytes(w => { w.Write(kind); w.Write(battle); w.Write(chr); w.Write(seq); w.Write(count); w.Write(x); w.Write(y); });

        /// <summary>The symbols of one spin: <paramref name="reel"/> 0 Element, 1 Attack, 2 Status, 3 Aurochs Reels.</summary>
        internal static byte[] Spin(int reel, byte a = 6, byte b = 6, byte c = 5)
        {
            var s = Enumerable.Repeat((byte)0xFF, 12).ToArray();
            (s[3 * reel], s[3 * reel + 1], s[3 * reel + 2]) = (a, b, c);
            return s;
        }

        internal static byte[] Reel(int seq = 1, byte[] symbols = null, float time = 7.5f, float start = 20, uint battle = Battle, byte chr = 4, byte kind = 12) =>
            Bytes(w =>
            {
                w.Write(kind); w.Write(battle); w.Write(chr); w.Write(seq); w.Write(symbols ?? Spin(0)); w.Write(time); w.Write(start);
                for (uint i = 0; i < 68; i++) w.Write(unchecked(0x9E3779B9u * (i + 1)));
            });

        internal static byte[] With(byte[] body, int at, params byte[] bytes)
        {
            body = (byte[])body.Clone();
            bytes.CopyTo(body, at);
            return body;
        }

        /// <summary>Whether a player's game makes such a message, as the notes have it: for everything a test makes up.
        /// <paramref name="wide"/>: by FFXU's rule for the reels, else by the desktop mod's (ReelSymbols.Check).</summary>
        private static bool Fits(byte[] b, bool wide)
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
            bool stops = wide ? spins.All(s => s.All(x => x == 0xFF) || s.All(x => x <= 10)) && spins.Any(s => s[0] <= 10)
                : b.Skip(10).Take(12).All(x => x <= 10 || x == 0xFF) && !spins[0].Contains((byte)0xFF);
            return b[5] == 4 && Finite(22) && Finite(26) && stops;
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
            private readonly bool _wide;
            /// <summary><paramref name="wide"/>: as in a battle of FFXU players alone.</summary>
            public Codec(string dir, bool wide = false)
            {
                _wide = wide;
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
                    var got = Call(name, body, DynValue.NewBoolean(_wide));
                    if (got.ToScalar().Type == DataType.Table) return null;
                    Assert.That((got.Type, got.Tuple?.Length, got.ToScalar().IsNil(), got.Tuple?[1].Type), Is.EqualTo((DataType.Tuple, (int?)2, true, (DataType?)DataType.String)), name);
                    Assert.That(got.Tuple[1].String, Is.Not.Empty, name);
                    return got.Tuple[1].String;
                }
                string why = Why("inspect"), limit = Why("decode_limit"), reel = Why("decode_reel");
                Assert.That((limit == null, reel == null), Is.EqualTo((why == null && kind == 11, why == null && kind == 12)), "the readers agree");
                return why;
            }

            public void Agrees(byte[] body, string what) => Assert.That(Refusal(body) == null, Is.EqualTo(Fits(body, _wide)), what + ": " + FakeRelay.Hex(body));

            public byte[] Encode(string name, DynValue message)
            {
                var got = Call(name, message, DynValue.NewBoolean(_wide));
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
            // (only among FFXU players: the desktop's rule has no reels but Element's)
            var codec = new Codec(_dir, wide: reel > 0);
            byte[] body = Reel(3, symbols, 17.433332f);
            var got = codec.Call("decode_reel", DynValue.NewString(FakeRelay.Text(body)), DynValue.NewBoolean(reel > 0));
            Assert.That(got.Type, Is.EqualTo(DataType.Table), got.ToString());
            var t = got.Table;
            Assert.That((t.Get("battle").Number, t.Get("chr").Number, t.Get("seq").Number, t.Get("time").Number, t.Get("start").Number),
                Is.EqualTo(((double)Battle, 4.0, 3.0, (double)17.433332f, 20.0)));
            Assert.That(t.Get("symbols").Table.Values.Select(v => (byte)v.Number), Is.EqualTo(symbols));
            Assert.That(t.Get("brnd").Table.Values.Select(v => (uint)v.Number), Is.EqualTo(Enumerable.Range(1, 68).Select(i => unchecked(0x9E3779B9u * (uint)i))));
            Assert.That(FakeRelay.Hex(codec.Encode("encode_reel", got)), Is.EqualTo(FakeRelay.Hex(body)));
            var head = codec.Call("inspect", DynValue.NewString(FakeRelay.Text(body)), DynValue.NewBoolean(reel > 0)).Table;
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
                + "symbols = { 2, 3, 0, 255, 255, 255, 255, 255, 255, 255, 255, 255 }, time = 7.5, start = 20, brnd = words }").String;
            Assert.That(FakeRelay.Hex(reel).Substring(0, 76), Is.EqualTo("0c" + "01000300" + "04" + "01000000" + "020300ffffffffffffffffff" + "0000f040" + "0000a041" + "01000000" + "02000000"));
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

        /// <summary>
        /// The desktop mod's rule, to the byte: every symbol is 0 to 10 or 255, and none of the first spin's is 255. What a desktop
        /// game drops must not count here either, and what it plays must: with a spin half run behind the first, too.
        /// </summary>
        [Test]
        public void WithOtherGamesAReelsFirstSpinRanAndNoSymbolIsMadeUp()
        {
            var codec = new Codec(_dir);
            for (int k = 0; k < 12; k++)
                for (int v = 0; v < 256; v++)
                    Assert.That(codec.Refusal(Reel(symbols: With(Spin(0), k, (byte)v))) == null, Is.EqualTo(v <= 10 || v == 255 && k >= 3), $"{v} at {k}");
            Assert.That(codec.Refusal(Reel(symbols: Enumerable.Repeat((byte)0xFF, 12).ToArray())), Is.EqualTo("the first spin did not run"));
            for (int reel = 1; reel < 4; reel++) Assert.That(codec.Refusal(Reel(symbols: Spin(reel))), Is.EqualTo("the first spin did not run"), "reel " + reel);
            foreach (string live in new[] { "020300", "030200", "020102" }) // (stops the desktop's notes tell of)
                Assert.That(codec.Refusal(Reel(symbols: FakeRelay.FromHex(live + "ffffffffffffffffff"))), Is.Null, live);
            const string Unspun = "local words = {} for i = 1, 68 do words[i] = i end return overdrive.encode_reel({ battle = 1, chr = 4, seq = 1, time = 7.5, start = 20, brnd = words, "
                + "symbols = { 255, 255, 255, 6, 6, 5, 255, 255, 255, 255, 255, 255 } }";
            Assert.That(codec.Lua(Unspun + ")").Tuple?[1].String, Is.EqualTo("the first spin did not run"), "and none is written");
            Assert.That(codec.Lua(Unspun + ", true)").Type, Is.EqualTo(DataType.String), "but among FFXU players");
        }

        /// <summary>Among FFXU players it is what the game itself makes: Attack, Status and Aurochs Reels fill only their own spin.</summary>
        [Test]
        public void AmongFfxuPlayersEachSpinRanWholeOrNotAtAllAndOneOfThemDid()
        {
            var codec = new Codec(_dir, wide: true);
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
        public void NoiseIsReadAsTheNotesSayOrRefusedAndNeverRaises([Values(false, true)] bool wide)
        {
            var codec = new Codec(_dir, wide);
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
                if (Fits(body, wide)) good++;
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
            foreach (string bad in new[] { "m.symbols = nil", "m.symbols[1] = 255", "m.symbols[3] = 11", "m.symbols[4] = 11", "m.symbols[12] = 254", "m.symbols[12] = nil", "m.symbols[13] = 255",
                         "m.symbols[1] = 'x'", "m.symbols[1] = 0.5", "for i = 1, 3 do m.symbols[i] = 255 end", "m.time = 0/0", "m.start = 1/0", "m.start = nil", "m.brnd = nil", "m.brnd[68] = nil",
                         "m.brnd[69] = 1", "m.brnd[1] = -1", "m.brnd[1] = 2^32", "m.brnd[34] = 'x'", "m.chr = 5" })
                Assert.That(Why("reel", bad), Is.Not.Null.And.Not.Empty, bad);
        }

        // ---- a made-up ffxu.overdrive_sync ------------------------------------------------------------------------------

        /// <summary>
        /// The mod API 64 of one game, and the game behind it, by their documentation (docs/modding.md) and what the native
        /// side does: a battle is shared when the sync was armed as it started; a mini-game of a character not played here
        /// waits for its result, a timeout or the end of the sharing; results may come four mini-games early. Reels take only a
        /// result with their own spin: another is refused while they are up, and dropped as they begin when it came early.
        /// </summary>
        internal sealed class Native
        {
            private sealed class Window { public int Seq; public bool Remote; public double Since; public float Limit; public int Reel; public byte[] Given; public string Lost; }
            private sealed class Event { public bool Result; public uint Battle; public int Chr, Seq; public bool Remote; public string From; public Func<uint, byte[]> Body; public byte[] Raw; }

            public readonly List<string> Calls = new List<string>();
            /// <summary>What apply_result was given, and what it answered (null: taken).</summary>
            public readonly List<(string Body, string Why)> Applied = new List<(string, string)>();
            /// <summary>What the game went on with: the character, which of its mini-games, from whom, and the result's bytes.</summary>
            public readonly List<(int Chr, int Seq, string From, string Result)> Dealt = new List<(int, int, string, string)>();
            public string Refuses;
            public Action<int> Charge = n => { };
            public bool Armed, Running, Held;
            public uint Battles;
            public double Now;

            private uint _mask;
            private double _timeout;
            private readonly int[] _count = new int[7];
            private readonly Window[] _windows = new Window[7];
            private readonly List<(int Chr, int Seq, byte[] Body)> _queue = new List<(int, int, byte[])>();
            private readonly List<Event> _events = new List<Event>();
            private int _seen;
            private (uint Native, uint Room)? _named, _before;
            private string _lost;

            public string Mask => string.Join(" ", Enumerable.Range(0, 7).Where(Plays));
            public int Queued => _queue.Count;
            public bool Waits(int chr) => _windows[chr] is { Remote: true };
            /// <summary>The character whose mini-game is up, whoever plays it, or -1.</summary>
            public int Up => Array.FindIndex(_windows, w => w != null);
            private bool Plays(int chr) => (_mask >> chr & 1) != 0;

            // ---- the game

            public void Battle()
            {
                Clear();
                if (!Armed) return;
                Battles++;
                Running = true;
            }

            /// <summary>The battle is over.</summary>
            public void Over() => Clear();

            private void Clear()
            {
                Running = false;
                _queue.Clear();
                for (int i = 0; i < 7; i++) (_count[i], _windows[i]) = (0, null);
            }

            /// <summary>Whether a result is one of these reels': 0 Element, 1 Attack, 2 Status, 3 Aurochs; -1: any is.</summary>
            private static bool Shows(byte[] body, int reel) => reel < 0 || body[10 + 3 * reel] != 0xFF;

            /// <summary>A mini-game opens: whether another player plays it. <paramref name="reel"/>: which of Wakka's.</summary>
            public bool Open(int chr, float limit = 4, int reel = -1)
            {
                if (!Running) return false;
                int seq = ++_count[chr];
                bool remote = !Plays(chr);
                int at = _queue.FindIndex(q => q.Chr == chr && q.Seq == seq && Shows(q.Body, reel));
                _windows[chr] = new Window { Seq = seq, Remote = remote, Since = Now, Limit = limit, Reel = reel, Given = remote && at >= 0 ? _queue[at].Body : null };
                _queue.RemoveAll(q => q.Chr == chr && q.Seq <= seq);
                _events.Add(new Event { Battle = Battles, Chr = chr, Seq = seq, Remote = remote });
                return remote;
            }

            /// <summary>Our own player ends one. <paramref name="body"/>: the result as a message, whatever battle and seq it names.</summary>
            public void Play(int chr, byte[] body)
            {
                Assert.That(_windows[chr] is { Remote: false } || !Running, Is.True, "a mini-game of " + chr + " is up here");
                Close(chr, body, "player");
            }

            private void Close(int chr, byte[] body, string from)
            {
                var w = _windows[chr];
                _windows[chr] = null;
                Dealt.Add((chr, w?.Seq ?? 0, from, FakeRelay.Hex(body.Skip(10).ToArray())));
                if (w == null) return;
                _events.Add(new Event
                {
                    Result = true, Battle = Battles, Chr = chr, Seq = w.Seq, Remote = w.Remote, From = from, Raw = body,
                    Body = room => With(With(body, 1, BitConverter.GetBytes(room)), 6, BitConverter.GetBytes(w.Seq)),
                });
            }

            public void Step(double ms)
            {
                Now += ms;
                for (int chr = 0; chr < 7; chr++)
                {
                    if (_windows[chr] is not { Remote: true } w) continue;
                    if (w.Given == null && w.Lost == null && Now - w.Since >= _timeout) w.Lost = "timeout";
                    if (w.Given != null) Close(chr, w.Given, "owner");
                    // reels nobody stops run out by themselves, and give what they stand at in this game
                    else if (w.Lost != null) Close(chr, chr == 4 ? Reel(symbols: Spin(0, 1, 2, 3), time: 0) : Limit((byte)chr, count: 0, x: 0, y: w.Limit), w.Lost);
                }
            }

            private void Reseat()
            {
                for (int chr = 0; chr < 7; chr++)
                    if (Running && Plays(chr) && _windows[chr] is { Remote: true, Given: null, Lost: null } w)
                        if (chr == 4) w.Remote = false; else w.Lost = "handover";
            }

            public const string OtherReels = "no overdrive gives that, or it is for other reels than the ones here";

            private string Inject(byte[] body)
            {
                int chr = body[5], seq = BitConverter.ToInt32(body, 6);
                if (_windows[chr] is { Remote: true } w && w.Seq == seq)
                {
                    if (w.Given != null || w.Lost != null) return "that overdrive has its result";
                    if (!Shows(body, w.Reel)) return OtherReels;
                    w.Given = body;
                    return null;
                }
                if (Plays(chr)) return "this game plays that character itself";
                if (seq <= _count[chr] || _queue.Any(q => q.Chr == chr && q.Seq == seq)) return "that overdrive has its result";
                if (seq > _count[chr] + 4) return "that overdrive is too far ahead of this game";
                _queue.Add((chr, seq, body));
                return null;
            }

            /// <summary>FFXU lets go of it: the player's switch, a load, a game that stopped.</summary>
            public void Stop(string why) { if (!Held) return; LetGo(); _lost = why; }

            private void LetGo()
            {
                (Held, _named, _before, Armed) = (false, null, null, false);
                foreach (var w in _windows) if (w is { Remote: true, Given: null, Lost: null }) w.Lost = "release";
                if (_windows[4] is { } reels) reels.Remote = false;
                Running = false;
                _queue.Clear();
            }

            // ---- the API

            private uint? Room(uint native) => _named is { } n && n.Native == native ? n.Room : _before is { } b && b.Native == native ? b.Room : (uint?)null;

            private static DynValue Answer(string why) => why == null ? DynValue.True : DynValue.NewTuple(DynValue.False, DynValue.NewString(why));

            public Table Api(Script lua)
            {
                var api = new Table(lua);
                void Call(string name, int cost, Func<CallbackArguments, DynValue> run) => api.Set(name, DynValue.NewCallback((c, a) => { Charge(cost); return run(a); }, name));
                Call("arm", 32, a => Answer(Arm(a[0].Table)));
                Call("disarm", 8, a =>
                {
                    Calls.Add("disarm");
                    if (!Held) return Answer("this mod does not hold the overdrives");
                    LetGo();
                    return DynValue.True;
                });
                Call("apply_result", 32, a =>
                {
                    byte[] body = a[0].String.Select(c => checked((byte)c)).ToArray();
                    string why = !Held ? "this mod does not hold the overdrives" : !Fits(body, wide: true) ? "no overdrive gives that"
                        : !Running || _named is not { } n || n.Native != Battles || n.Room != BitConverter.ToUInt32(body, 1) ? "that battle is not shared here" : Inject(body);
                    Applied.Add((FakeRelay.Hex(body), why));
                    return Answer(why);
                });
                Call("status", 16, a =>
                {
                    var t = new Table(lua);
                    t.Set("armed", DynValue.NewBoolean(Armed));
                    if (Running && Held && Room(Battles) is { } battle) t.Set("battle", DynValue.NewNumber(battle));
                    return DynValue.NewTable(t);
                });
                Call("poll", 8, a =>
                {
                    if (!a[0].IsNil() && !(a[0].Number >= 1)) throw new ScriptRuntimeException("max must be 1 or more");
                    int max = a[0].IsNil() ? 32 : (int)Math.Min(a[0].Number, 32);
                    var list = new Table(lua);
                    if (_lost != null) { list.Append(DynValue.NewTable(lua.DoString("return { kind = 'overdrive_off' }").Table)); list.Get(1).Table.Set("why", DynValue.NewString(_lost)); _lost = null; }
                    while (Held && list.Length < max && _seen < _events.Count) { Charge(16); list.Append(DynValue.NewTable(Tell(lua, _events[_seen++]))); }
                    return DynValue.NewTable(list);
                });
                return api;
            }

            private string Arm(Table t)
            {
                uint mask = 0;
                foreach (var pair in t.Pairs) if (!(pair.Key.String is "actors" or "battle" or "timeout")) throw new ScriptRuntimeException("takes actors (a list), battle and timeout");
                foreach (var actor in t.Get("actors").Table.Values)
                {
                    if (!(actor.Number >= 0 && actor.Number < 7)) throw new ScriptRuntimeException("actors must be a list of characters 0..6");
                    mask |= 1u << (int)actor.Number;
                }
                var battle = t.Get("battle");
                Calls.Add("arm " + string.Join(" ", t.Get("actors").Table.Values.Select(v => v.Number)) + " in " + (battle.IsNil() ? "any" : battle.Number.ToString("F0")) + " for " + t.Get("timeout").Number);
                if (Refuses != null) return Refuses;
                if (!Held) (_seen, _lost) = (_events.Count, null);
                (Held, Armed, _mask, _timeout) = (true, true, mask, 1000 * t.Get("timeout").Number);
                Reseat();
                if (battle.IsNil()) return null;
                uint native = Running ? Battles : Battles + 1;
                if (_named is { } last && last.Native != native) _before = last;
                _named = (native, (uint)battle.Number);
                return null;
            }

            private Table Tell(Script lua, Event e)
            {
                var t = new Table(lua);
                uint? room = Room(e.Battle);
                if (room is { } battle) t.Set("battle", DynValue.NewNumber(battle));
                t.Set("chr", DynValue.NewNumber(e.Chr));
                t.Set("seq", DynValue.NewNumber(e.Seq));
                t.Set("kind", DynValue.NewString(e.Result ? "overdrive_result" : "overdrive_open"));
                t.Set("remote", DynValue.NewBoolean(e.Remote));
                if (!e.Result) return t;
                bool send = e.From is "player" or "handover";
                t.Set("from", DynValue.NewString(e.From));
                t.Set("count", DynValue.NewNumber(e.Chr == 4 ? 0 : BitConverter.ToInt32(e.Raw, 10)));
                t.Set("x", DynValue.NewNumber(BitConverter.ToSingle(e.Raw, e.Chr == 4 ? 22 : 14)));
                t.Set("y", DynValue.NewNumber(BitConverter.ToSingle(e.Raw, e.Chr == 4 ? 26 : 18)));
                t.Set("send", DynValue.NewBoolean(send));
                if (send && room is { } number)
                    if (Fits(e.Body(number), wide: true)) t.Set("body", DynValue.NewString(FakeRelay.Text(e.Body(number))));
                    else t.Set("why", DynValue.NewString("no overdrive gives that"));
                return t;
            }
        }

        // ---- one player's game ------------------------------------------------------------------------------------------

        private const string Main = @"
            local proto, Overdrive = require('lib.proto'), require('lib.overdrive')
            logs, toasts, changes, from, payload = {}, {}, 0, {}, {}
            function begin(api)
              c = Overdrive.new{ overdrive_sync = api, send = function(m) return wire(assert(proto.encode(m))) end,
                log = function(text) logs[#logs + 1] = text end, say = function(text) toasts[#toasts + 1] = text end,
                changed = function() changes = changes + 1 end }
            end
            function hear(frame)
              local m = assert(proto.decode(frame))
              from[#from + 1], payload[#payload + 1] = m.from, m.payload
            end
            ffxu.on('frame', function()
              local c, on_wire, ids, bodies = c, c.on_wire, from, payload
              if ids[1] then from, payload = {}, {} end
              for i = 1, #ids do on_wire(c, ids[i], bodies[i]) end
              c:tick()
            end)";

        /// <summary>One game: the module in the mod's sandbox, over its own <see cref="Native"/>.</summary>
        private sealed class Game
        {
            public readonly uint Id;
            public readonly Native Native = new Native();
            public readonly Script Lua;
            public readonly ModHost.Mod Mod;
            private readonly ModHost _host;
            /// <summary>What it gave the link, as the relay reads it; and how often the link refuses first.</summary>
            public readonly List<byte[]> Sent = new List<byte[]>();
            public int LinkRefuses;
            public long MostSteps;

            public Game(string dir, uint id, bool sync = true)
            {
                Id = id;
                _host = Load(Path.Combine(dir, "game" + id), Main);
                Mod = _host.Find(MultiplayerOverdriveTests.Id);
                Lua = Mod.Script;
                Native.Charge = n => Mod.Budget.Charge(n);
                Lua.Globals.Set("wire", DynValue.NewCallback((c, a) =>
                {
                    if (LinkRefuses > 0) { LinkRefuses--; return DynValue.False; }
                    Sent.Add(a[0].String.Select(x => checked((byte)x)).ToArray());
                    return DynValue.True;
                }));
                Lua.Call(Lua.Globals.Get("begin"), sync ? DynValue.NewTable(Native.Api(Lua)) : DynValue.False);
            }

            public DynValue Run(string code) => Lua.DoString(code);
            public string Say(string expression) => Run("return tostring(" + expression + ")").String;
            public string[] List(string name) => Lua.Globals.Get(name).Table.Values.Select(v => v.String).ToArray();

            private DynValue Call(string method, params DynValue[] args) =>
                Lua.Call(Lua.Globals.Get("c").Table.Get(method).IsNil() ? Run("return c." + method) : Lua.Globals.Get("c").Table.Get(method), new[] { Lua.Globals.Get("c") }.Concat(args).ToArray());

            private DynValue Seats(uint[] owners)
            {
                var t = new Table(Lua);
                for (int i = 0; i < owners.Length; i++) t.Set(DynValue.NewNumber(i), DynValue.NewNumber(owners[i])); // (Set(0, ...) is a place Lua does not see)
                return DynValue.NewTable(t);
            }

            private static (bool, string) Answer(DynValue v) => (v.ToScalar().CastToBool(), v.Type == DataType.Tuple && v.Tuple.Length > 1 ? v.Tuple[1].String : null);

            /// <summary>Everybody in its battles plays FFXU, as lib/battle.lua says it. Else a desktop game is in them.</summary>
            public bool Alike = true;

            public (bool Ok, string Why) Start(uint[] owners, uint host, bool turns = false, uint battle = Battle) =>
                Answer(Call("on_battle_start", DynValue.NewNumber(battle), DynValue.NewNumber(Id), Seats(owners), DynValue.NewBoolean(turns), DynValue.NewNumber(host), DynValue.NewBoolean(Alike)));
            /// <summary>A battle begins, as the mod says it: a guest before its game begins it, a host that stood by after.</summary>
            public (bool Ok, string Why) Begin(uint[] owners, uint host, bool turns = false, uint battle = Battle)
            {
                if (Id == host) { Standby(); Native.Battle(); return Start(owners, host, turns, battle); }
                var said = Start(owners, host, turns, battle);
                Native.Battle();
                return said;
            }
            public void Reseat(uint[] owners, uint host) => Call("on_seats_changed", Seats(owners), DynValue.NewNumber(host));
            public void Turn(uint who) => Call("on_turn", DynValue.NewNumber(who));
            public (bool Ok, string Why) Standby(bool on = true) => Answer(Call("standby", DynValue.NewBoolean(on)));
            public void End() => Call("on_battle_end");
            public void Reset() => Call("reset");
            public (bool Ok, string Why) Wire(uint from, byte[] body) => Answer(Call("on_wire", DynValue.NewNumber(from), DynValue.NewString(FakeRelay.Text(body))));
            public void Hear(uint from, byte[] body) => Lua.Call(Lua.Globals.Get("hear"), DynValue.NewString(FakeRelay.Text(FakeRelay.Relayed(from, 3, 0, 1, body))));

            /// <summary>A frame: the game goes on, then the mod reads what came and ticks, under the mod's budget.</summary>
            public void Frame(double ms = 16) => Assert.That(Goes(ms), Is.True, Mod.Error);

            /// <summary>The same; false when FFXU stopped the mod in it.</summary>
            public bool Goes(double ms = 16)
            {
                Native.Step(ms);
                _host.BeginFrame();
                _host.Fire(ModEvent.Frame, 0.016);
                MostSteps = Math.Max(MostSteps, Mod.Budget.Steps);
                return Mod.Running;
            }

            /// <summary>What the window would show: the character, who plays, whether elsewhere; or "nil".</summary>
            public string Waiting => Run("local w = c.waiting_for_overdrive return w and w.chr .. ' ' .. w.owner_id .. ' ' .. tostring(w.remote) or 'nil'").String;
            public string[] Arms => Native.Calls.ToArray();
        }

        // the room of most tests: Yuna's player hosts, Lulu's is us; a spectator, a fiend master and nobody of the room besides
        private const uint Host = 9, Ours = 15, Seven = 7, Twelve = 12, Spectator = 20, Master = 21, Stranger = 99;

        /// <summary>Tidus and Kimahri 7, Yuna the host, Auron and Wakka 12, Lulu and Rikku us; the first monster is the master's.</summary>
        private static uint[] Seats(Action<uint[]> change = null)
        {
            var s = new uint[31];
            new uint[] { Seven, Host, Twelve, Seven, Twelve, Ours, Ours, Host }.CopyTo(s, 0);
            for (int i = 8; i < 0x12; i++) s[i] = Host;
            s[0x14] = Master;
            change?.Invoke(s);
            return s;
        }

        /// <summary>Us in a battle that runs.</summary>
        private Game InBattle(uint[] seats = null, bool turns = false, uint host = Host)
        {
            var g = new Game(_dir, Ours);
            Assert.That(g.Start(seats ?? Seats(), host, turns), Is.EqualTo((true, (string)null)));
            g.Native.Battle();
            g.Frame();
            return g;
        }

        // ---- a battle begins, its seats move, it ends --------------------------------------------------------------------

        [TestCase(Seven, "0 3")]
        [TestCase(Host, "1")]
        [TestCase(Twelve, "2 4")]
        [TestCase(Ours, "5 6")]
        [TestCase(Spectator, "")]
        [TestCase(Master, "")]
        public void EachGamePlaysTheCharactersOfItsSeats(uint id, string characters)
        {
            var g = new Game(_dir, id);
            Assert.That(g.Begin(Seats(), Host).Ok, Is.True);
            Assert.That(g.Arms.Last(), Is.EqualTo("arm " + characters + " in " + Battle + " for 60"));
            // the seats as lib/seats.lua keeps them
            g.Run("c:on_seats_changed({ owners = { [0] = " + id + ", 1, 1, 1, 1, 1, " + id + ", " + id + " } }, " + Host + ")");
            Assert.That(g.Arms.Last(), Is.EqualTo("arm 0 6 in " + Battle + " for 60"), "Seymour and the aeons have none");
        }

        [Test]
        public void WhatNobodyHoldsIsTheHosts()
        {
            var seats = Seats(s => (s[2], s[5]) = (0, 0));
            foreach (var (id, characters) in new[] { (Host, "1 2 5"), (Ours, "6"), (Seven, "0 3") })
            {
                var g = new Game(_dir, id);
                g.Begin(seats, Host);
                Assert.That(g.Native.Mask, Is.EqualTo(characters), "player " + id);
            }
        }

        [Test]
        public void ASeatThatMovesIsToldAtOnce()
        {
            var g = InBattle();
            g.Reseat(Seats(s => (s[2], s[4]) = (Ours, Ours)), Host);
            Assert.That(g.Arms.Last(), Is.EqualTo("arm 2 4 5 6 in " + Battle + " for 60"));
            g.Reseat(Seats(s => (s[5], s[6]) = (Host, Host)), Host);
            Assert.That(g.Arms.Last(), Is.EqualTo("arm  in " + Battle + " for 60"));
            // the host is another: what nobody holds is ours now
            g.Reseat(Seats(s => (s[0], s[5], s[6]) = (0, Host, Host)), Ours);
            Assert.That(g.Arms.Last(), Is.EqualTo("arm 0 in " + Battle + " for 60"));
        }

        [Test]
        public void TakingTurnsThePlayerWhoseTurnItIsPlaysWhoeversCharacterIsUp()
        {
            var g = InBattle(turns: true);
            Assert.That(g.Native.Mask, Is.EqualTo("5 6"), "nobody's turn yet");
            g.Turn(Seven);
            Assert.That(g.Native.Mask, Is.EqualTo(""));
            g.Turn(Ours);
            Assert.That(g.Native.Mask, Is.EqualTo("0 1 2 3 4 5 6"));
            int said = g.Arms.Length;
            g.Turn(Ours);
            Assert.That(g.Arms.Length, Is.EqualTo(said), "nothing new");
            g.Turn(Twelve);
            g.Native.Open(0);
            g.Frame();
            Assert.That(g.Waiting, Is.EqualTo("0 12 true"), "Tidus is 7's, and 12 chose for him");
            // 12 leaves in the middle of it: their place in the round is the host's
            g.Reseat(Seats(s => (s[2], s[4]) = (Host, Host)), Host);
            Assert.That((g.Native.Mask, g.Waiting), Is.EqualTo(("", "0 9 true")));
            // without the option a turn says nothing
            var h = new Game(_dir, Seven);
            h.Start(Seats(), Host);
            h.Turn(Seven);
            Assert.That(h.Native.Mask, Is.EqualTo("0 3"));
        }

        [Test]
        public void TheEndLetsGoAndForgets()
        {
            var g = InBattle();
            g.Native.Open(0);
            g.Frame();
            Assert.That((g.Wire(Seven, Limit(0)).Ok, g.Wire(Seven, Limit(0)).Ok, g.Waiting), Is.EqualTo((true, false, "0 7 true")));
            g.End();
            Assert.That((g.Arms.Last(), g.Native.Held, g.Waiting), Is.EqualTo(("disarm", false, "nil")));
            Assert.That((g.Wire(Seven, Limit(0, 2)).Ok, g.Native.Applied.Count), Is.EqualTo((false, 1)), "no battle, nothing applied");
            int said = g.Arms.Length;
            g.End();
            g.Reseat(Seats(), Host);
            g.Turn(Ours);
            g.Frame();
            g.Reset();
            Assert.That(g.Arms.Length, Is.EqualTo(said), "nothing is held, nothing let go of or armed");
            // the next battle counts from the start
            g.Start(Seats(), Host, battle: Battle + 1);
            g.Native.Battle();
            Assert.That((g.Wire(Seven, Limit(0, battle: Battle)).Ok, g.Wire(Seven, Limit(0, battle: Battle + 1)).Ok), Is.EqualTo((false, true)));
            g.Reset();
            Assert.That((g.Native.Held, g.Arms.Last()), Is.EqualTo((false, "disarm")));
        }

        [Test]
        public void TheSameBattleSaidAgainForgetsNothing()
        {
            // (a guest's start is tried again until its game can begin)
            var g = InBattle();
            Assert.That(g.Wire(Seven, Limit(0)).Ok, Is.True);
            Assert.That(g.Start(Seats(), Host).Ok, Is.True);
            Assert.That((g.Wire(Seven, Limit(0)).Ok, g.Native.Applied.Count), Is.EqualTo((false, 1)));
        }

        [Test]
        public void AHostThatStandsByHasItsOwnBattleSharedFromTheStart()
        {
            // the host's game begins a battle, and only then does the mod give it a number: armed by then, or it is not shared
            var late = new Game(_dir, Host);
            late.Native.Battle();
            Assert.That(late.Start(Seats(), Host).Ok, Is.False, "and it says so");
            Assert.That((late.Native.Running, late.Native.Open(0)), Is.EqualTo((false, false)), "too late: Tidus's window opens here too");

            var g = new Game(_dir, Host + 100);
            Assert.That(g.Standby().Ok, Is.True);
            Assert.That(g.Arms, Is.EqualTo(new[] { "arm 0 1 2 3 4 5 6 in any for 60" }), "a battle that is not shared after all is played here");
            g.Standby();
            Assert.That(g.Arms.Length, Is.EqualTo(1));
            for (uint n = 1; n <= 3; n++)
            {
                g.Native.Battle();
                g.Frame();
                g.Start(Seats(s => s[1] = Host + 100), Host + 100, battle: Battle + n);
                Assert.That((g.Native.Running, g.Native.Mask, g.Native.Open(0)), Is.EqualTo((true, "1", true)), "battle " + n);
                g.Frame();
                Assert.That(g.Wire(Seven, Limit(0, battle: Battle + n)).Ok, Is.True);
                g.Frame();
                Assert.That(g.Native.Dealt.Last().From, Is.EqualTo("owner"));
                g.Native.Over();
                g.End();
                Assert.That((g.Arms[g.Arms.Length - 2], g.Arms.Last(), g.Native.Armed), Is.EqualTo(("disarm", "arm 0 1 2 3 4 5 6 in any for 60", true)));
            }
            // a mini-game of a battle without a number is nobody else's business
            g.Native.Battle();
            g.Native.Open(0);
            g.Frame();
            Assert.That(g.Waiting, Is.EqualTo("nil"));
            g.Native.Play(0, Limit(0));
            g.Frame();
            Assert.That(g.Sent, Is.Empty);
            g.Standby(false);
            Assert.That(g.Native.Held, Is.False);
            g.End();
            Assert.That(g.Native.Held, Is.False);
        }

        /// <summary>The host, standing by.</summary>
        private Game StandingBy(string name = "host")
        {
            var g = new Game(Path.Combine(_dir, name), Host);
            Assert.That(g.Standby().Ok, Is.True);
            g.Frame();
            return g;
        }

        /// <summary>The host's next battle is shared: held in its game, and said so.</summary>
        private static void IsShared(Game g, uint battle)
        {
            g.Native.Battle();
            g.Frame();
            Assert.That(g.Start(Seats(), Host, battle: battle), Is.EqualTo((true, (string)null)));
            Assert.That((g.Native.Running, g.Native.Open(0), g.Say("c.off")), Is.EqualTo((true, true, "nil")));
        }

        [Test]
        public void AHostThatStandsByDoesSoAgainWhenFfxuLetsGo()
        {
            var g = StandingBy();
            for (uint n = 1; n <= 3; n++)
            {
                g.Native.Stop("a save was loaded");
                for (int i = 0; i < 10; i++) g.Frame();
                Assert.That((g.Native.Armed, g.Arms.Last(), g.Say("c.off")), Is.EqualTo((true, "arm 0 1 2 3 4 5 6 in any for 60", "nil")));
                IsShared(g, Battle + n);
                g.Native.Over();
                g.End();
            }
            Assert.That(g.List("toasts"), Is.Empty, "no battle of the player's was the worse for it");
            // who stands by no more is left alone
            g.Standby(false);
            int said = g.Arms.Length;
            for (int i = 0; i < 10; i++) g.Frame();
            Assert.That((g.Native.Held, g.Arms.Length), Is.EqualTo((false, said)));
        }

        [TestCase(0, TestName = "It began before the mod heard of it")]
        [TestCase(1, TestName = "It began before they were held again")]
        public void ABattleThatBeganWhileFfxuHeldNothingIsNotCalledShared(int frames)
        {
            var g = StandingBy();
            g.Native.Stop("a save was loaded");
            g.Native.Battle();
            for (int i = 0; i < frames; i++) g.Frame(); // (they are held again by now, for the battle after this one)
            var (ok, why) = g.Start(Seats(), Host);
            Assert.That((ok, string.IsNullOrEmpty(why)), Is.EqualTo((false, false)));
            Assert.That((g.Say("c.off"), g.Native.Held, g.List("toasts").Length), Is.EqualTo((why, false, 1)));
            Assert.That((g.Native.Open(0), g.Wire(Seven, Limit(0)).Ok), Is.EqualTo((false, false)), "all is played here");
            int said = g.Arms.Length;
            for (int i = 0; i < 300; i++) g.Frame();
            g.Reseat(Seats(s => s[0] = Host), Host);
            Assert.That((g.Arms.Length, g.Say("c.off")), Is.EqualTo((said, why)), "armed now, it would be for another battle");
            g.Native.Over();
            g.End();
            IsShared(g, Battle + 1);
        }

        [Test]
        public void TheModMayHearOfABattleBeforeItsOverdrivesAreShared()
        {
            // FFXU tells that the host's battle starts a moment before it counts as one with shared Overdrives
            var g = StandingBy();
            for (int i = 0; i < 300; i++) g.Frame();
            Assert.That(g.Start(Seats(), Host), Is.EqualTo((true, (string)null)));
            g.Native.Battle();
            g.Frame();
            Assert.That((g.Native.Open(0), g.Say("c.off")), Is.EqualTo((true, "nil")));
            g.Frame();
            Assert.That((g.Waiting, g.Wire(Seven, Limit(0)).Ok), Is.EqualTo(("0 7 true", true)));
        }

        [Test]
        public void AHostThatStandsByTooLateSaysSo()
        {
            var g = new Game(_dir, Host);
            g.Native.Battle();
            Assert.That(g.Standby().Ok, Is.True, "for the next one");
            Assert.That(g.Start(Seats(), Host).Ok, Is.False);
            g.Native.Over();
            g.End();
            IsShared(g, Battle + 1);
        }

        [Test]
        public void WhoStoodByAndIsAGuestNowSharesTheHostsBattle()
        {
            // a guest says so before its game begins the battle, and at each try: nothing runs yet, and that is well
            var g = StandingBy();
            for (int i = 0; i < 3; i++) { Assert.That(g.Start(Seats(), Seven), Is.EqualTo((true, (string)null))); g.Frame(); }
            g.Native.Battle();
            Assert.That((g.Native.Open(0), g.Say("c.off"), g.List("toasts").Length), Is.EqualTo((true, "nil", 0)));
        }

        [Test]
        public void ABattleThatIsNotSharedIsSaidOnceHoweverOftenItIsAskedFor()
        {
            var g = StandingBy();
            g.Native.Stop("a save was loaded");
            g.Native.Battle();
            for (int i = 0; i < 5; i++) { Assert.That(g.Start(Seats(), Host).Ok, Is.False); g.Frame(); }
            Assert.That((g.List("toasts").Length, g.Native.Held), Is.EqualTo((1, false)));
        }

        [Test]
        public void AHostThatMayNotStandByAsksMoreAndMoreSeldom()
        {
            var g = StandingBy();
            g.Native.Refuses = "network mods are off";
            g.Native.Stop("the player turned network mods off");
            int said = g.Arms.Length;
            for (int i = 0; i < 2000; i++) { g.Frame(); if (i % 100 == 0) Assert.That(g.Standby().Ok, Is.False, "said again, it changes nothing"); }
            Assert.That(g.Arms.Length - said, Is.InRange(8, 20));
            Assert.That(g.List("logs").Length, Is.EqualTo(2), "each reason once: " + string.Join("\n", g.List("logs")));
            g.Native.Battle();
            Assert.That(g.Start(Seats(), Host), Is.EqualTo((false, "network mods are off")));
            Assert.That(g.Say("c.off"), Is.EqualTo("network mods are off"));
            g.Native.Over();
            g.End();
            g.Native.Refuses = null;
            for (int i = 0; i < 260; i++) g.Frame();
            Assert.That(g.Native.Armed, Is.True, "some seconds after it may");
            IsShared(g, Battle + 1);
        }

        [Test]
        public void WithoutTheSyncTheBattleGoesOn()
        {
            void Plays(Game g, string what)
            {
                Assert.That(g.List("logs").Length, Is.EqualTo(1), what + ": said once: " + string.Join("\n", g.List("logs")));
                g.Frame();
                g.Turn(Ours);
                g.Reseat(Seats(s => s[0] = Ours), Host);
                Assert.That((g.Wire(Seven, Limit(0)).Ok, g.Waiting, g.Sent.Count), Is.EqualTo((false, "nil", 0)), what);
                g.End();
                g.Frame();
                g.Reset();
                Assert.That(g.List("logs").Length, Is.EqualTo(1), what);
            }
            var none = new Game(_dir, Ours, sync: false);
            Assert.That(none.Start(Seats(), Host).Ok, Is.False);
            Plays(none, "an FFXU before API 64");
            var refused = new Game(_dir, Seven);
            refused.Native.Refuses = "network mods are off";
            Assert.That(refused.Start(Seats(), Host), Is.EqualTo((false, "network mods are off")));
            Assert.That(refused.List("logs").Single(), Does.Contain("network mods are off"));
            Plays(refused, "refused");
            refused.Native.Refuses = null;
            Assert.That(refused.Start(Seats(), Host, battle: Battle + 1).Ok, Is.True, "and the next battle is asked for again");
            var broken = new Game(_dir, Twelve);
            broken.Run("begin({ arm = function() error('no') end, poll = function() return nil end })");
            Assert.That(broken.Start(Seats(), Host).Ok, Is.False);
            Plays(broken, "a sync that raises");
            // by itself it takes FFXU's own, which this mod's API version may not have
            Assert.That(broken.Say("require('lib.overdrive').new{ send = print }.sync == ffxu.overdrive_sync"), Is.EqualTo("true"));
        }

        // ---- whose word counts -------------------------------------------------------------------------------------------

        [TestCase(Seven, (byte)0, false, true, TestName = "Its owner")]
        [TestCase(Twelve, (byte)2, false, true, TestName = "Its owner, Auron")]
        [TestCase(Twelve, (byte)4, false, true, TestName = "Its owner, Wakka")]
        [TestCase(Host, (byte)0, false, false, TestName = "The host, for a character of another's")]
        [TestCase(Host, (byte)4, false, false, TestName = "The host, for another's Wakka")]
        [TestCase(Twelve, (byte)0, false, false, TestName = "Another player")]
        [TestCase(Seven, (byte)4, false, false, TestName = "Another player, Wakka")]
        [TestCase(Ours, (byte)0, false, false, TestName = "Our own, back from the relay")]
        [TestCase(Ours, (byte)5, false, false, TestName = "Our own, for our own character")]
        [TestCase(Spectator, (byte)0, false, false, TestName = "Who only watches")]
        [TestCase(Master, (byte)0, false, false, TestName = "Who plays the fiends")]
        [TestCase(Stranger, (byte)4, false, false, TestName = "Nobody of the battle")]
        [TestCase(0u, (byte)0, false, false, TestName = "Nobody at all")]
        [TestCase(Twelve, (byte)0, true, true, TestName = "Taking turns: any of the round")]
        [TestCase(Seven, (byte)4, true, true, TestName = "Taking turns: any of the round, Wakka")]
        [TestCase(Host, (byte)2, true, true, TestName = "Taking turns: the host")]
        [TestCase(Ours, (byte)0, true, false, TestName = "Taking turns: our own")]
        [TestCase(Spectator, (byte)0, true, false, TestName = "Taking turns: who only watches")]
        [TestCase(Master, (byte)4, true, false, TestName = "Taking turns: who plays the fiends")]
        [TestCase(Stranger, (byte)0, true, false, TestName = "Taking turns: nobody of the battle")]
        public void AResultCountsOnlyFromWhoMayGiveIt(uint from, byte chr, bool turns, bool counts)
        {
            var g = InBattle(turns: turns);
            byte[] body = chr == 4 ? Reel(symbols: Spin(1)) : Limit(chr);
            var (ok, why) = g.Wire(from, body);
            Assert.That((ok, why == null), Is.EqualTo((counts, counts)));
            // (taking turns it is kept: whether it counts is known when this game comes to the command)
            Assert.That(g.Native.Applied, Is.EqualTo(counts && !turns ? new[] { (FakeRelay.Hex(body), (string)null) } : new (string, string)[0]));
            // the character's own player is still heard
            Assert.That(g.Wire(Seven, Limit(0)).Ok, Is.EqualTo(!(counts && chr == 0) || turns));
        }

        /// <summary>A desktop game in the battle: a result it drops counts here neither, whoever sent it, and is not sent.</summary>
        [Test]
        public void WithADesktopGameInTheBattleReelsWhoseFirstSpinDidNotRunCountNowhere([Values(false, true)] bool alike)
        {
            var g = new Game(_dir, Ours) { Alike = alike };
            Assert.That(g.Begin(Seats(), Host).Ok, Is.True);
            var (ok, why) = g.Wire(Twelve, Reel(symbols: Spin(1)));
            Assert.That((ok, why), Is.EqualTo(alike ? (true, null) : (false, "the first spin did not run")));
            Assert.That(g.Native.Applied.Count, Is.EqualTo(alike ? 1 : 0));
            if (!alike) Assert.That(g.Wire(Twelve, Reel(symbols: Spin(0))).Ok, Is.True, "a real one of Element Reels still does");
        }

        /// <summary>
        /// Taking turns a result counts only from who gave the command: whoever else of the round sends one, first or not, changes
        /// nothing, and every game says the same however far behind it is.
        /// </summary>
        [Test]
        public void TakingTurnsOnlyTheResultOfWhoCommandsCounts([Values((byte)0, (byte)4)] byte chr, [Values("early", "while it is up")] string when)
        {
            byte[] Of(float x) => chr == 4 ? Reel(time: x) : Limit(chr, x: x);
            var g = InBattle(turns: true);
            void All()
            {
                g.Wire(Twelve, Of(1)); // one of the round, whose turn it is not
                g.Frame();
                g.Wire(Host, Of(2)); // nor is it the host's
                g.Frame();
                Assert.That((g.Native.Dealt.Count, g.Native.Applied.Count), Is.EqualTo((0, 0)), "neither counts");
                Assert.That(g.Wire(Seven, Of(3)).Ok, Is.True);
                g.Frame();
            }
            if (when == "early") All();
            g.Turn(Seven);
            Assert.That(g.Native.Open(chr), Is.True);
            g.Frame();
            if (when != "early") All();
            g.Frame();
            Assert.That(g.Native.Dealt.Single(), Is.EqualTo(((int)chr, 1, "owner", FakeRelay.Hex(Of(3).Skip(10).ToArray()))));
        }

        /// <summary>A command that came before its player went is still played, and with it goes their result.</summary>
        [Test]
        public void TakingTurnsTheResultOfWhoCommandedAndWentCounts([Values("the host's game", "ours")] string whose)
        {
            uint heir = whose == "ours" ? Ours : Host;
            var g = InBattle(turns: true);
            Assert.That(g.Wire(Seven, Limit(0, x: 2)).Ok, Is.True);
            g.Frame();
            g.Reseat(Seats(s => (s[0], s[3]) = (heir, heir)), Host);
            g.Turn(heir);
            g.Lua.DoString("c:on_command(0, " + Seven + ")");
            Assert.That(g.Native.Open(0), Is.True, "it is not played again");
            g.Frame();
            g.Frame();
            Assert.That(g.Native.Dealt.Single(), Is.EqualTo((0, 1, "owner", FakeRelay.Hex(Limit(0, x: 2).Skip(10).ToArray()))));
            // and the next of the turn's own player's is theirs
            g.Turn(heir);
            Assert.That(g.Native.Open(0), Is.EqualTo(heir != Ours));
        }

        [Test]
        public void ASeatThatMovesTakesItsWordAlong()
        {
            var g = InBattle();
            g.Reseat(Seats(s => s[0] = Twelve), Host);
            Assert.That((g.Wire(Seven, Limit(0)).Ok, g.Wire(Twelve, Limit(0)).Ok), Is.EqualTo((false, true)));
            g.Reseat(Seats(s => s[2] = 0), Seven);
            Assert.That((g.Wire(Twelve, Limit(2)).Ok, g.Wire(Host, Limit(2)).Ok, g.Wire(Seven, Limit(2)).Ok), Is.EqualTo((false, false, true)), "nobody's: the host's alone, who is another now");
        }

        [Test]
        public void AnotherBattlesResultIsNotUsed()
        {
            var g = new Game(_dir, Ours);
            Assert.That(g.Wire(Seven, Limit(0)).Ok, Is.False, "before any battle");
            g.Start(Seats(), Host);
            g.Native.Battle();
            foreach (uint battle in new[] { 0u, Battle - 1, Battle + 1, Battle + 0x100, Battle ^ 0x80000000 })
            {
                Assert.That((g.Wire(Seven, Limit(0, battle: battle)).Ok, g.Wire(Twelve, Reel(battle: battle)).Ok), Is.EqualTo((false, false)), "" + battle);
                g.Frame();
            }
            Assert.That(g.Native.Applied, Is.Empty);
            Assert.That(g.Wire(Seven, Limit(0)).Ok, Is.True);
        }

        [Test]
        public void TheFirstResultWinsWhoeverSendsTheNext()
        {
            var g = InBattle();
            byte[] first = Limit(0, count: 1, x: 2);
            Assert.That(g.Wire(Seven, first).Ok, Is.True);
            Assert.That((g.Wire(Seven, first).Ok, g.Wire(Seven, Limit(0, count: 0)).Ok, g.Wire(Host, Limit(0, count: 0)).Ok), Is.EqualTo((false, false, false)));
            Assert.That(g.Native.Applied.Count, Is.EqualTo(1), "the game is not even asked");
            g.Native.Open(0);
            g.Frame();
            g.Frame();
            Assert.That(g.Native.Dealt, Is.EqualTo(new[] { (0, 1, "owner", FakeRelay.Hex(first.Skip(10).ToArray())) }));
            Assert.That(g.Wire(Host, Limit(0, count: 0)).Ok, Is.False, "nor when it is over");
            // the same number of another character's, and the next of this one, are others
            Assert.That((g.Wire(Twelve, Limit(2)).Ok, g.Wire(Twelve, Reel()).Ok, g.Wire(Seven, Limit(0, 2)).Ok), Is.EqualTo((true, true, true)));
        }

        [Test]
        public void TheHostsWordForAnothersCharacterCountsInNoGame()
        {
            // whatever a host is up to, every game judges it alike: Lulu is ours, and what we score is what all go on with
            var room = Three();
            foreach (var g in room.Games.Where(g => g.Id != Host)) Assert.That(g.Wire(Host, Limit(5, count: 3, x: 0, y: 0)).Ok, Is.False);
            foreach (var g in room.Games) Assert.That(g.Native.Open(5), Is.EqualTo(g.Id != Ours));
            room.Frame();
            foreach (var g in room.Games.Where(g => g.Id != Host)) Assert.That(g.Wire(Host, Limit(5, count: 3, x: 0, y: 0)).Ok, Is.False);
            room[Ours].Native.Play(5, Limit(5, count: 12));
            room.Frames(3);
            foreach (var g in room.Games) Assert.That((g.Native.Dealt.Single().Result, g.List("logs").Length), Is.EqualTo((FakeRelay.Hex(Limit(5, count: 12).Skip(10).ToArray()), 0)), "player " + g.Id);
        }

        [Test]
        public void AResultThatCameBeforeItsPlayerLeftStillCounts()
        {
            // 7 is ahead: played Tidus's first, told all, and left. Every other game goes on with that result, so this one must
            // too, though Tidus is ours by the time the mini-game comes
            var g = InBattle();
            byte[] theirs = Limit(0, count: 1, x: 3.25f);
            Assert.That(g.Wire(Seven, theirs).Ok, Is.True);
            g.Reseat(Seats(s => (s[0], s[3]) = (Ours, Ours)), Host);
            Assert.That(g.Native.Mask, Is.EqualTo("3 5 6"));
            Assert.That(g.Native.Open(0), Is.True);
            g.Frame();
            g.Frame();
            Assert.That(g.Native.Dealt, Is.EqualTo(new[] { (0, 1, "owner", FakeRelay.Hex(theirs.Skip(10).ToArray())) }));
            Assert.That((g.Native.Mask, g.Sent.Count), Is.EqualTo(("0 3 5 6", 0)), "the next one is ours");
            Assert.That(g.Native.Open(0), Is.False);
            g.Native.Play(0, Limit(0));
            g.Frame();
            Assert.That(g.Sent.Single().Skip(11), Is.EqualTo(Limit(0, 2)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AResultThatWaitsToBeCheckedCountsBeforeTheSeatThatMovesAfterIt(bool good)
        {
            // in one frame: Auron's result, Tidus's, and the word that Tidus is the host's (us) now
            var g = new Game(_dir, Host);
            g.Begin(Seats(), Host);
            g.Native.Open(0);
            g.Frame();
            byte[] theirs = Limit(0, count: 1, x: good ? 2 : float.NaN);
            Assert.That((g.Wire(Twelve, Limit(2)).Ok, g.Wire(Seven, theirs).Ok), Is.EqualTo((true, true)));
            g.Reseat(Seats(s => (s[0], s[3]) = (Host, Host)), Host);
            for (int i = 0; i < 4; i++) g.Frame();
            Assert.That((g.Native.Dealt.Single().From, g.Sent.Count, g.Native.Mask), Is.EqualTo((good ? "owner" : "handover", good ? 0 : 1, "0 1 3")));
        }

        [Test]
        public void TakingTurnsAResultMayComeWhileTheLastTurnIsStillOurs()
        {
            // our game still shows our own turn; 7 has had theirs meanwhile, with Tidus, whom we would play until then
            var g = InBattle(turns: true);
            g.Turn(Ours);
            Assert.That(g.Wire(Seven, Limit(0, x: 2)).Ok, Is.True);
            g.Frame();
            g.Turn(Seven);
            Assert.That(g.Native.Open(0), Is.True);
            g.Frame();
            g.Frame();
            Assert.That(g.Native.Dealt.Single(), Is.EqualTo((0, 1, "owner", FakeRelay.Hex(Limit(0, x: 2).Skip(10).ToArray()))));
        }

        [Test]
        public void ATurnThatIsToldEarlyTakesNoMiniGameFromItsPlayer()
        {
            var g = InBattle(turns: true);
            g.Turn(Seven);
            g.Native.Open(5);
            g.Turn(Ours); // (in the very frame it began, before this game has heard so)
            g.Frame();
            Assert.That((g.Native.Waits(5), g.Waiting, g.Native.Mask), Is.EqualTo((true, "5 7 true", "0 1 2 3 4 6")), "still 7's to end");
            // somebody else's leaving changes nothing about it
            g.Reseat(Seats(s => (s[2], s[4]) = (Host, Host)), Host);
            g.Frame();
            Assert.That((g.Native.Waits(5), g.Waiting), Is.EqualTo((true, "5 7 true")));
            Assert.That(g.Wire(Seven, Limit(5, count: 8)).Ok, Is.True);
            g.Frame();
            g.Frame();
            Assert.That((g.Native.Dealt.Single().From, g.Native.Mask, g.Sent.Count), Is.EqualTo(("owner", "0 1 2 3 4 5 6", 0)));
        }

        [Test]
        public void TakingTurnsWhoLeavesTheirMiniGameLeavesItToTheHost()
        {
            // the next turn is told already, and it is a third player's: only the host may decide this one
            var games = new[] { new Game(_dir, Ours), new Game(_dir, Host) };
            foreach (var g in games)
            {
                g.Begin(Seats(), Host, turns: true);
                g.Turn(Seven);
                g.Native.Open(5);
                g.Frame();
                g.Turn(Ours);
                g.Frame();
                g.Reseat(Seats(s => (s[0], s[3]) = (Host, Host)), Host);
                g.Frame();
                g.Frame();
            }
            Assert.That((games[0].Waiting, games[0].Sent.Count, games[0].Native.Dealt.Count), Is.EqualTo(("5 9 true", 0, 0)));
            Assert.That((games[1].Waiting, games[1].Native.Dealt.Single().From, games[1].Sent.Count), Is.EqualTo(("nil", "handover", 1)));
        }

        // ---- reels take only a result with their own spin

        [TestCase(false, false, TestName = "Both while the reels are up")]
        [TestCase(true, false, TestName = "The one for other reels came early")]
        [TestCase(true, true, TestName = "Both came early")]
        public void AResultForOtherReelsTakesNoPlaceFromTheRightOne(bool wrongEarly, bool rightEarly)
        {
            var g = InBattle();
            byte[] wrong = Reel(symbols: Spin(0)), right = Reel(symbols: Spin(1, 3, 4, 5));
            void Up() { Assert.That(g.Native.Open(4, reel: 1), Is.True); g.Frame(); }
            if (!wrongEarly) Up();
            Assert.That(g.Wire(Twelve, wrong).Ok, Is.EqualTo(wrongEarly), "early, nobody knows which reels will come");
            g.Frame();
            if (wrongEarly && !rightEarly) Up();
            Assert.That(g.Wire(Twelve, wrong).Ok, Is.False, "said again");
            Assert.That(g.Native.Dealt, Is.Empty);
            g.Frame();
            Assert.That(g.Wire(Twelve, right).Ok, Is.True);
            if (rightEarly) { g.Frame(); Up(); }
            Assert.That(g.Wire(Host, Reel(symbols: Spin(1))).Ok, Is.False, "the first of the right ones counts");
            for (int i = 0; i < 3; i++) g.Frame();
            Assert.That(g.Native.Dealt, Is.EqualTo(new[] { (4, 1, "owner", FakeRelay.Hex(right.Skip(10).ToArray())) }));
            // the next is as good as any
            g.Native.Open(4, reel: 2);
            g.Frame();
            Assert.That(g.Wire(Twelve, Reel(2, Spin(2))).Ok, Is.True);
        }

        [TestCase("up", TestName = "Refused, then its player leaves")]
        [TestCase("waits", TestName = "It still waits to be checked when its player leaves")]
        [TestCase("early", TestName = "It came early, then its player leaves")]
        [TestCase("before", TestName = "Its player leaves before the reels come")]
        [TestCase("twice", TestName = "Said twice, and both still wait when its player leaves")]
        public void AResultForOtherReelsDoesNotKeepThemFromTheHost(string when)
        {
            var g = new Game(_dir, Host);
            g.Begin(Seats(), Host);
            byte[] wrong = Reel(symbols: Spin(0)), ours = Reel(symbols: Spin(1, 7, 7, 7));
            void Leaves() => g.Reseat(Seats(s => (s[2], s[4]) = (Host, Host)), Host);
            void Up() { Assert.That(g.Native.Open(4, reel: 1), Is.True); g.Frame(); }
            bool waits = when == "waits" || when == "twice";
            if (when == "up" || waits) Up();
            if (waits) g.Wire(Seven, Limit(0));
            g.Wire(Twelve, wrong);
            if (when == "twice") g.Wire(Twelve, wrong);
            if (!waits) g.Frame();
            if (when == "early") Up();
            Leaves();
            if (when == "before") Up();
            for (int i = 0; i < 4; i++) g.Frame();
            Assert.That((g.Native.Waits(4), g.Native.Mask, g.Waiting), Is.EqualTo((false, "1 2 4", "4 9 false")), "the host's to stop");
            g.Native.Play(4, ours);
            g.Frame();
            Assert.That(g.Sent.Select(m => FakeRelay.Hex(m.Skip(11).ToArray())), Is.EqualTo(new[] { FakeRelay.Hex(ours) }), "nobody has a result for these yet");
        }

        [Test]
        public void AResultForOtherReelsWhileOursAreUpKeepsNothingFromTheOthers()
        {
            // 12 had Wakka and sent a result for other reels than come; then he is ours
            var g = InBattle();
            Assert.That(g.Wire(Twelve, Reel(symbols: Spin(0))).Ok, Is.True);
            g.Frame();
            g.Reseat(Seats(s => s[4] = Ours), Host);
            g.Native.Open(4, reel: 1);
            g.Frame();
            g.Frame();
            Assert.That((g.Native.Waits(4), g.Waiting), Is.EqualTo((false, "4 15 false")), "ours to stop after all");
            g.Native.Play(4, Reel(symbols: Spin(1)));
            g.Frame();
            Assert.That(g.Sent.Select(m => FakeRelay.Hex(m.Skip(11).ToArray())), Is.EqualTo(new[] { FakeRelay.Hex(Reel(symbols: Spin(1))) }), "no other game could use 12's");
            Assert.That((g.Native.Mask, g.Native.Open(4)), Is.EqualTo(("4 5 6", false)), "and the next are ours too");
            // for the very reels that come it is the first in all other games
            var h = InBattle();
            h.Wire(Twelve, Reel(symbols: Spin(1)));
            h.Frame();
            h.Reseat(Seats(s => s[4] = Ours), Host);
            Assert.That(h.Native.Open(4, reel: 1), Is.True);
            h.Frame();
            h.Frame();
            Assert.That((h.Sent.Count, h.Native.Dealt.Single().From, h.Native.Mask), Is.EqualTo((0, "owner", "4 5 6")));
        }

        [Test]
        public void OfSeveralEarlyReelsTheFirstThatFitsCountsWhateverFfxuKept()
        {
            // six ahead FFXU keeps none, and by the time the second comes it does: still the first is every game's
            var both = Spin(0, 1, 1, 1);
            Spin(1, 2, 2, 2).Skip(3).Take(3).ToArray().CopyTo(both, 3);
            byte[] first = Reel(6, Spin(0, 9, 9, 9)), second = Reel(6, both), third = Reel(6, Spin(2));
            foreach (var (reel, wins) in new[] { (0, first), (1, second), (2, third), (3, null) })
            {
                var g = InBattle();
                Assert.That(g.Wire(Twelve, first).Ok, Is.True);
                g.Frame();
                for (int i = 0; i < 5; i++)
                {
                    g.Native.Open(4);
                    g.Frame();
                    g.Wire(Twelve, Reel(i + 1));
                    g.Frame();
                    if (i == 2) Assert.That(g.Wire(Twelve, second).Ok, Is.True);
                    if (i == 3) Assert.That(g.Wire(Twelve, third).Ok, Is.True);
                    g.Frame();
                }
                Assert.That(g.Wire(Twelve, Reel(6, both, time: 3)).Ok, Is.False, "nothing new");
                g.Native.Open(4, reel: reel);
                g.Frame();
                g.Frame();
                Assert.That(g.Native.Dealt.Skip(5).Select(d => d.Result), Is.EqualTo(wins == null ? new string[0] : new[] { FakeRelay.Hex(wins.Skip(10).ToArray()) }), "reels " + reel);
            }
        }

        [Test]
        public void TakingTurnsNobodyTakesReelsFromTheirPlayerWithAResultForOthers()
        {
            // 7 tells of Element Reels in 12's turn; they are Attack Reels. All go on with what 12 stops, whenever they come to it
            var room = Three(turns: true);
            foreach (var g in room.Games) g.Turn(Twelve);
            foreach (var g in room.Games.Where(x => x.Id != Seven)) Assert.That(g.Wire(Seven, Reel(symbols: Spin(0))).Ok, Is.True);
            room.Frame();
            room.Late.Add(Host);
            foreach (var g in room.Games.Where(x => x.Id != Ours)) g.Native.Open(4, reel: 1);
            room.Frames(3);
            byte[] theirs = Reel(symbols: Spin(1, 1, 2, 3));
            room[Twelve].Native.Play(4, theirs);
            room.Frames(3);
            room.Late.Clear();
            room.Frames(3);
            room[Ours].Native.Open(4, reel: 1);
            room.Frames(3);
            Assert.That(room.Games.Select(g => g.Native.Dealt.Single().Result).Distinct().Single(), Is.EqualTo(FakeRelay.Hex(theirs.Skip(10).ToArray())));
        }

        [Test]
        public void ABadMessageTakesNobodysPlace()
        {
            var g = InBattle();
            foreach (byte[] bad in new[] { Limit(0, count: 2), Limit(0, x: float.NaN), Limit(0).Take(21).ToArray(), new byte[0], Limit(0, kind: 12) })
            {
                Assert.That(g.Wire(Seven, bad).Ok, Is.False);
                g.Frame();
            }
            Assert.That(g.Wire(Twelve, Reel(symbols: Enumerable.Repeat((byte)0xFF, 12).ToArray())).Ok, Is.False);
            g.Frame();
            Assert.That(g.Native.Applied, Is.Empty);
            Assert.That((g.Wire(Seven, Limit(0)).Ok, g.Wire(Twelve, Reel()).Ok), Is.EqualTo((true, true)));
        }

        [Test]
        public void AResultMayComeLongBeforeItsMiniGame()
        {
            var g = new Game(_dir, Ours);
            g.Start(Seats(), Host);
            // this game still loads, and the first six of Tidus's are in; the game itself keeps none of them yet
            for (int seq = 1; seq <= 6; seq++)
            {
                Assert.That(g.Wire(Seven, Limit(0, seq, count: seq % 2, x: seq)).Ok, Is.True, "seq " + seq);
                g.Frame();
            }
            Assert.That(g.Native.Applied.All(a => a.Why != null), Is.True);
            Assert.That(g.Wire(Host, Limit(0, 1, count: 0)).Ok, Is.False, "the first counts all the same");
            g.Native.Battle();
            for (int seq = 1; seq <= 6; seq++)
            {
                Assert.That(g.Native.Open(0), Is.True);
                g.Frame();
                g.Frame();
                Assert.That(g.Native.Dealt.Last(), Is.EqualTo((0, seq, "owner", FakeRelay.Hex(Limit(0, seq, seq % 2, seq).Skip(10).ToArray()))));
            }
            Assert.That(g.Native.Dealt.Count, Is.EqualTo(6));
        }

        [Test]
        public void OnlySoManyAreKeptAndOnePlayersNeverPushOutAnothers()
        {
            var g = InBattle(Seats(s => s[4] = Seven));
            int kept = 0;
            for (int seq = 1; seq <= 1024; seq++) { if (g.Wire(Seven, Limit(0, seq)).Ok) kept++; g.Frame(); }
            Assert.That(kept, Is.EqualTo(8));
            Assert.That(g.Wire(Twelve, Limit(2)).Ok, Is.True);
            Assert.That(g.Native.Queued, Is.LessThanOrEqualTo(8));
            // all the characters there are, by the one whose word counts for each
            var h = InBattle(Seats(s => s[5] = Twelve));
            foreach (byte chr in new byte[] { 0, 2, 4, 5 })
            {
                for (int seq = 1; seq <= 8; seq++)
                {
                    Assert.That(h.Wire(chr == 0 ? Seven : Twelve, chr == 4 ? Reel(seq) : Limit(chr, seq)).Ok, Is.True, chr + " " + seq);
                    h.Frame();
                }
            }
            Assert.That(h.Run("local n = 0 for _, of in pairs(c.results) do for _ in pairs(of) do n = n + 1 end end return n").Number, Is.EqualTo(32));
        }

        // ---- what this game tells ----------------------------------------------------------------------------------------

        [Test]
        public void OurResultGoesToTheOthersOnce()
        {
            var g = InBattle();
            Assert.That(g.Native.Open(5), Is.False);
            g.Frame();
            Assert.That(g.Waiting, Is.EqualTo("5 15 false"));
            g.Native.Play(5, Limit(5, count: 9, x: 0, y: 0));
            g.Frame();
            Assert.That(g.Waiting, Is.EqualTo("nil"));
            Assert.That(g.Sent.Select(FakeRelay.Hex), Is.EqualTo(new[] { FakeRelay.Hex(FakeRelay.Relay(3, 0, 0, Limit(5, 1, 9, 0, 0))) }), "to the others, on the battle's channel");
            for (int i = 0; i < 5; i++) g.Frame();
            Assert.That(g.Sent.Count, Is.EqualTo(1));
            g.Native.Open(5);
            g.Native.Play(5, Limit(5, count: 3));
            g.Frame();
            Assert.That(g.Sent.Count, Is.EqualTo(2), "opened and over between two frames");
            Assert.That(FakeRelay.Hex(g.Sent[1]), Is.EqualTo(FakeRelay.Hex(FakeRelay.Relay(3, 0, 0, Limit(5, 2, 3)))));
            Assert.That(g.Wire(Host, Limit(5, 2)).Ok, Is.False, "it has its result: ours");
        }

        [Test]
        public void AnEventSaidTwiceIsSentOnceAndABadOneNever()
        {
            var g = new Game(_dir, Ours);
            g.Run(@"events = {} begin({ arm = function() return true end, disarm = function() return true end, apply_result = function() return true end,
                poll = function(max) asked = max local e = events events = {} return e end })
                c:on_battle_start(" + Battle + ", 15, { [0] = 7, 7, 7, 7, 7, 15, 15 }, false, 9)");
            void Event(string more, byte[] body) => g.Run("events[#events + 1] = { kind = 'overdrive_result', battle = " + Battle + ", chr = 5, seq = 1, remote = false, from = 'player', count = 1, x = 0, y = 0, send = true, body = '"
                + (body == null ? "' .. ''" : string.Concat(body.Select(b => "\\" + b.ToString("000"))) + "'") + (body == null ? ", why = 'no'" : "") + " } local e = events[#events] " + more);
            Event("", Limit(5));
            Event("", Limit(5));
            g.Frame();
            Event("", Limit(5));
            g.Frame();
            Assert.That((g.Sent.Count, g.Say("asked")), Is.EqualTo((1, "16")));
            g.Run("c:tick(3)");
            Assert.That(g.Say("asked"), Is.EqualTo("3"), "a frame that is short of time takes fewer");
            // what fits no event of this battle is no message of ours
            Event("e.seq = 2", Limit(5, 3));
            Event("e.seq = 3", Limit(0, 3));
            Event("e.seq = 4", Limit(5, 4, battle: Battle + 1));
            Event("e.seq = 5 e.battle = nil", Limit(5, 5));
            Event("e.seq = 6 e.send = false", Limit(5, 6));
            Event("e.seq = 7 e.body = nil", null);
            Event("e.seq = 8", Limit(5, 8, count: 17));
            Event("e.chr = 3", Limit(5, 1));
            Event("e.kind = 'overdrive_later'", Limit(5, 9));
            g.Frame();
            Assert.That(g.Sent.Count, Is.EqualTo(1));
            Assert.That(g.List("logs"), Is.Not.Empty, "a result that is owed and cannot be sent is said");
            Event("e.seq = 9", Limit(5, 9));
            g.Frame();
            Assert.That(g.Sent.Count, Is.EqualTo(2));
        }

        [Test]
        public void WhatTheLinkRefusesGoesOutLaterInItsOrderEvenAfterTheBattle()
        {
            var g = InBattle();
            g.LinkRefuses = 3;
            for (int seq = 1; seq <= 2; seq++) { g.Native.Open(5); g.Native.Play(5, Limit(5, count: seq)); g.Frame(); }
            Assert.That(g.Sent, Is.Empty);
            // the last blow of the battle: it is over here, and the others still wait for that result
            g.Native.Open(5);
            g.Native.Play(5, Limit(5, count: 3));
            g.Native.Over();
            g.End();
            for (int i = 0; i < 3; i++) g.Frame();
            Assert.That(g.Sent.Select(FakeRelay.Hex), Is.EqualTo(Enumerable.Range(1, 3).Select(i => FakeRelay.Hex(FakeRelay.Relay(3, 0, 0, Limit(5, i, i))))));
            // but out of the room nobody is left to tell
            var h = InBattle();
            h.LinkRefuses = 1;
            h.Native.Open(5);
            h.Native.Play(5, Limit(5));
            h.Frame();
            h.Reset();
            h.Frame();
            Assert.That(h.Sent, Is.Empty);
        }

        [Test]
        public void ABattleThatEndsWithMuchUntoldStillTellsOurLastResult()
        {
            // frames that were short of time have left all FFXU keeps, 32 events, for the end
            var g = InBattle();
            for (int i = 0; i < 16; i++) { g.Native.Open(5); g.Native.Play(5, Limit(5, count: i)); }
            g.Native.Over();
            g.End();
            for (int i = 0; i < 10; i++) g.Frame();
            Assert.That(g.Sent.Select(m => FakeRelay.Hex(m.Skip(11).ToArray())), Is.EqualTo(Enumerable.Range(0, 16).Select(i => FakeRelay.Hex(Limit(5, i + 1, i))).ToArray()));
        }

        [Test]
        public void WhenFfxuLetsGoTheRestIsPlayedHere()
        {
            var g = InBattle();
            g.Native.Open(0);
            g.Frame();
            g.Native.Stop("the player turned network mods off");
            g.Frame();
            g.Frame();
            Assert.That((g.Waiting, g.List("toasts").Length, g.Native.Dealt.Single().From), Is.EqualTo(("nil", 1, "release")));
            Assert.That(g.List("toasts").Single(), Does.Contain("the player turned network mods off"));
            Assert.That(g.Say("c.off"), Is.EqualTo("the player turned network mods off"));
            int said = g.Arms.Length;
            g.Reseat(Seats(s => s[0] = Ours), Host);
            Assert.That((g.Arms.Length, g.Wire(Seven, Limit(0, 2)).Ok), Is.EqualTo((said, false)), "armed now, it would be for another battle");
            // the same when a seat moves before this game has heard of it
            var h = InBattle();
            h.Native.Stop("a save was loaded");
            said = h.Arms.Length;
            h.Reseat(Seats(s => s[0] = Ours), Host);
            Assert.That((h.Arms.Length, h.Say("c.off"), h.List("toasts").Length), Is.EqualTo((said, "a save was loaded", 1)));
            g.End();
            g.Native.Over();
            Assert.That(g.Start(Seats(), Host, battle: Battle + 1).Ok, Is.True);
            g.Native.Battle();
            Assert.That((g.Say("c.off"), g.Native.Open(0), g.Wire(Seven, Limit(0, battle: Battle + 1)).Ok), Is.EqualTo(("nil", true, true)));
        }

        // ---- several games in one room ----------------------------------------------------------------------------------

        /// <summary>Games that share a battle, and the relay between them: one order for all, nobody's own back.</summary>
        private sealed class Room
        {
            public readonly List<Game> Games;
            /// <summary>All that went over the relay: from whom, and the payload.</summary>
            public readonly List<(uint From, byte[] Payload)> Log = new List<(uint, byte[])>();
            private readonly Dictionary<uint, int> _read = new Dictionary<uint, int>(), _given = new Dictionary<uint, int>();
            /// <summary>Those the relay's messages do not reach for now.</summary>
            public readonly HashSet<uint> Late = new HashSet<uint>();

            public Room(string dir, uint[] seats, uint host, bool turns, params uint[] ids)
            {
                Games = ids.Select(id => new Game(dir, id)).ToList();
                foreach (var g in Games)
                {
                    (_read[g.Id], _given[g.Id]) = (0, 0);
                    Assert.That(g.Begin(seats, host, turns).Ok, Is.True);
                }
            }

            public Game this[uint id] => Games.Single(g => g.Id == id);

            public void Frame(double ms = 16)
            {
                foreach (var g in Games.OrderBy(x => x.Id))
                {
                    for (; _read[g.Id] < g.Sent.Count; _read[g.Id]++)
                    {
                        byte[] f = g.Sent[_read[g.Id]];
                        Assert.That((f[0], f[1], BitConverter.ToUInt32(f, 2), f[6], BitConverter.ToInt32(f, 7)), Is.EqualTo(((byte)6, (byte)3, 0u, (byte)0, f.Length - 11)), "a relay to the others on channel 3");
                        Log.Add((g.Id, f.Skip(11).ToArray()));
                    }
                }
                foreach (var g in Games)
                {
                    for (; !Late.Contains(g.Id) && _given[g.Id] < Log.Count; _given[g.Id]++)
                        if (Log[_given[g.Id]].From != g.Id) g.Hear(Log[_given[g.Id]].From, Log[_given[g.Id]].Payload);
                    g.Frame(ms);
                }
            }

            public void Frames(int n, double ms = 16) { for (int i = 0; i < n; i++) Frame(ms); }
        }

        private Room Three(bool turns = false, uint[] seats = null) => new Room(_dir, seats ?? Seats(), Host, turns, Host, Seven, Twelve, Ours);

        private static IEnumerable<TestCaseData> Overdrives()
        {
            foreach (int count in new[] { 0, 1 })
            {
                yield return new TestCaseData(Seven, (byte)0, Limit(0, count: count, x: 1.8f, y: 3)).SetName("Swordplay, count " + count);
                yield return new TestCaseData(Twelve, (byte)2, Limit(2, count: count, x: 3.2f)).SetName("Bushido, count " + count);
            }
            yield return new TestCaseData(Ours, (byte)5, Limit(5, count: 16, x: 0, y: 0)).SetName("Fury, 16 hits");
            foreach (var (reel, name) in new[] { (0, "Element"), (1, "Attack"), (2, "Status"), (3, "Aurochs") })
                yield return new TestCaseData(Twelve, (byte)4, Reel(symbols: Spin(reel, 9, 0, 10), time: 17.433332f)).SetName(name + " Reels");
        }

        [TestCaseSource(nameof(Overdrives))]
        public void WhatItsPlayerScoresEveryGameGoesOnWith(uint owner, byte chr, byte[] result)
        {
            var room = Three();
            for (int seq = 1; seq <= 2; seq++)
            {
                foreach (var g in room.Games) Assert.That(g.Native.Open(chr), Is.EqualTo(g.Id != owner), "only the owner plays");
                room.Frames(100);
                foreach (var g in room.Games) Assert.That((g.Waiting, g.Native.Dealt.Count), Is.EqualTo((chr + " " + owner + " " + (g.Id != owner ? "true" : "false"), seq - 1)));
                room[owner].Native.Play(chr, result);
                room.Frames(3);
                byte[] sent = With(result, 6, BitConverter.GetBytes(seq));
                Assert.That(room.Log.Count, Is.EqualTo(seq));
                Assert.That((room.Log.Last().From, FakeRelay.Hex(room.Log.Last().Payload)), Is.EqualTo((owner, FakeRelay.Hex(sent))));
                foreach (var g in room.Games)
                {
                    Assert.That(g.Native.Dealt.Last(), Is.EqualTo(((int)chr, seq, g.Id == owner ? "player" : "owner", FakeRelay.Hex(result.Skip(10).ToArray()))), "player " + g.Id);
                    Assert.That(g.Waiting, Is.EqualTo("nil"));
                    if (g.Id != owner) Assert.That(g.Native.Applied.Last(), Is.EqualTo((FakeRelay.Hex(sent), (string)null)), "the very bytes, taken");
                }
            }
        }

        [Test]
        public void WhoLeavesInTheMiddleOfItMissesForAll()
        {
            var room = Three();
            foreach (var g in room.Games) g.Native.Open(0, 3);
            room.Frames(20);
            room.Games.Remove(room[Seven]);
            room.Frames(20);
            Assert.That(room.Games.All(g => g.Native.Waits(0)), Is.True, "nothing moves before the host's word");
            foreach (var g in room.Games) g.Reseat(Seats(s => (s[0], s[3]) = (Host, Host)), Host);
            Assert.That((room[Host].Native.Mask, room[Ours].Native.Mask), Is.EqualTo(("0 1 3", "5 6")));
            room.Frames(3);
            byte[] miss = Limit(0, count: 0, x: 0, y: 3);
            Assert.That(room.Log.Select(l => (l.From, FakeRelay.Hex(l.Payload))), Is.EqualTo(new[] { (Host, FakeRelay.Hex(miss)) }));
            foreach (var g in room.Games)
                Assert.That(g.Native.Dealt.Single(), Is.EqualTo((0, 1, g.Id == Host ? "handover" : "owner", FakeRelay.Hex(miss.Skip(10).ToArray()))), "player " + g.Id);
            Assert.That(room.Games.All(g => g.Waiting == "nil"), Is.True);
        }

        [Test]
        public void TheHostsWordForWhoLeftCountsFromTheSeatOn()
        {
            var g = InBattle();
            g.Native.Open(0);
            g.Frame();
            Assert.That(g.Wire(Host, Limit(0, count: 0, x: 0, y: 0)).Ok, Is.False, "7 has Tidus still");
            g.Reseat(Seats(s => (s[0], s[3]) = (Host, Host)), Host);
            Assert.That(g.Wire(Host, Limit(0, count: 0, x: 0, y: 0)).Ok, Is.True);
            g.Frame();
            Assert.That(g.Native.Dealt.Single().From, Is.EqualTo("owner"));
        }

        [Test]
        public void ReelsWhosePlayerLeavesAreTheHostsToStop()
        {
            var room = Three();
            foreach (var g in room.Games) g.Native.Open(4);
            room.Frames(20);
            room.Games.Remove(room[Twelve]);
            foreach (var g in room.Games) g.Reseat(Seats(s => (s[2], s[4]) = (Host, Host)), Host);
            Assert.That((room[Host].Waiting, room[Ours].Waiting), Is.EqualTo(("4 9 false", "4 9 true")));
            room.Frames(20);
            Assert.That(room.Log, Is.Empty);
            byte[] stopped = Reel(symbols: Spin(1));
            room[Host].Native.Play(4, stopped);
            room.Frames(3);
            Assert.That(room.Log.Select(l => (l.From, FakeRelay.Hex(l.Payload))), Is.EqualTo(new[] { (Host, FakeRelay.Hex(stopped)) }));
            Assert.That(room.Games.Select(g => g.Native.Dealt.Single().Result).Distinct().Single(), Is.EqualTo(FakeRelay.Hex(stopped.Skip(10).ToArray())));
        }

        [Test]
        public void NobodyWaitsLongerThanAMinute()
        {
            var room = Three();
            foreach (var g in room.Games) g.Native.Open(0, 3);
            room.Games.Remove(room[Seven]); // it hangs, and nobody has noticed
            room.Frames(59, 1000);
            Assert.That(room.Games.All(g => g.Native.Waits(0)), Is.True);
            room.Frames(3, 1000);
            foreach (var g in room.Games)
            {
                Assert.That((g.Native.Dealt.Single().From, g.Waiting, g.Sent.Count), Is.EqualTo(("timeout", "nil", 0)), "each game's own miss");
                Assert.That(g.Wire(Seven, Limit(0)).Ok, Is.False, "too late now");
                Assert.That(g.List("logs").Single(), Does.Contain("no result came"));
            }
        }

        [Test]
        public void AGameThatIsBehindUsesWhatCameEarly()
        {
            var room = Three();
            var early = new[] { Limit(0, 1, 1, 0.5f, 3), Limit(0, 2, 0, 0, 3), Limit(0, 3, 1, 2.5f, 3) };
            for (int i = 0; i < 3; i++)
            {
                foreach (var g in room.Games.Where(g => g.Id != Ours)) g.Native.Open(0, 3);
                room.Frame();
                room[Seven].Native.Play(0, early[i]);
                room.Frames(3);
            }
            Assert.That((room[Ours].Native.Dealt.Count, room[Ours].Native.Queued), Is.EqualTo((0, 3)));
            for (int i = 0; i < 3; i++) { room[Ours].Native.Open(0, 3); room.Frames(2); }
            Assert.That(room[Ours].Native.Dealt.Select(d => d.Result), Is.EqualTo(room[Seven].Native.Dealt.Select(d => d.Result)));
            Assert.That(room[Host].Native.Dealt.Select(d => d.Result), Is.EqualTo(room[Seven].Native.Dealt.Select(d => d.Result)));
        }

        [Test]
        public void TakingTurnsEachGameKnowsWhoPlaysIt()
        {
            var room = Three(turns: true);
            byte chr = 0;
            foreach (uint who in new[] { Ours, Seven, Host, Twelve, Ours })
            {
                chr = chr switch { 0 => 5, 5 => 4, 4 => 2, _ => 0 };
                foreach (var g in room.Games) g.Turn(who);
                foreach (var g in room.Games) Assert.That(g.Native.Open(chr), Is.EqualTo(g.Id != who));
                room.Frames(5);
                room[who].Native.Play(chr, chr == 4 ? Reel() : Limit(chr));
                room.Frames(3);
                Assert.That(room.Log.Last().From, Is.EqualTo(who));
                Assert.That(room.Games.Select(g => g.Native.Dealt.Last().Result).Distinct().Count(), Is.EqualTo(1));
                Assert.That(room.Games.Select(g => g.Native.Dealt.Last().From), Is.EquivalentTo(new[] { "player", "owner", "owner", "owner" }));
            }
            Assert.That(room.Log.Count, Is.EqualTo(5));
        }

        // ---- floods -------------------------------------------------------------------------------------------------------

        /// <summary>What a hostile member may think of, one after another.</summary>
        private static byte[] Hostile(string kind, int n)
        {
            switch (kind)
            {
                case "garbage": return Enumerable.Range(0, 302).Select(i => (byte)(i * 31 + n)).ToArray();
                case "long": return With(new byte[4096], 0, 12);
                case "another battle's": return Reel(battle: Battle + 1);
                case "said again": return Reel();
                case "far ahead": return Reel(9 + n);
                case "one after another": return n % 2 == 0 ? Reel(1 + n / 2 % 16) : Limit(2, 1 + n / 2 % 16);
                case "bad at the very end": return Reel(1 + n % 8, start: float.NaN);
                case "of every sort": return Hostile(new[] { "garbage", "another battle's", "one after another", "said again", "bad at the very end", "far ahead" }[n % 6], n);
                default: throw new ArgumentException(kind);
            }
        }

        [TestCase("garbage")]
        [TestCase("long")]
        [TestCase("another battle's")]
        [TestCase("said again")]
        [TestCase("far ahead")]
        [TestCase("one after another")]
        [TestCase("bad at the very end")]
        [TestCase("of every sort")]
        public void AFloodCostsAFrameLittleAndTheOthersNothing(string kind)
        {
            foreach (string who in new[] { "a stranger", "one player", "everybody" })
            {
                var g = InBattle();
                var senders = who == "a stranger" ? new[] { Stranger } : who == "one player" ? new[] { Twelve } : new[] { Twelve, Host, Seven, Ours, Spectator, Master };
                long most = 0;
                int told = 0;
                for (int frame = 0; frame < 60; frame++)
                {
                    for (int i = 0; i < 200; i++) g.Hear(senders[i % senders.Length], Hostile(kind, frame * 200 + i));
                    // (last of all, and heard all the same)
                    if (who != "everybody" && !g.Native.Waits(0)) { g.Native.Open(0); g.Hear(Seven, Limit(0, ++told)); }
                    g.Frame();
                    most = Math.Max(most, g.Mod.Budget.Steps);
                    Assert.That(g.Run("return #c.row").Number, Is.LessThanOrEqualTo(32), "what waits");
                }
                if (who != "everybody")
                {
                    Assert.That(g.Native.Dealt.Select(d => (d.Chr, d.Seq, d.From)), Is.EqualTo(Enumerable.Range(1, g.Native.Dealt.Count).Select(i => (0, i, "owner"))));
                    Assert.That(g.Native.Dealt.Count, Is.GreaterThan(20), "none waits more than a few frames");
                }
                TestContext.WriteLine($"{kind}, {who}: {most} steps in a frame of 200");
                Assert.That(most, Is.LessThan(10000), $"{kind}, {who}");
            }
        }

        [Test]
        public void ManyAtOnceAreAllUsedInTheirOrder()
        {
            // a game that stood still for long hears everybody at once: nothing true is lost, and the first still counts
            var g = InBattle(Seats(s => s[5] = Host));
            var all = new[] { (Seven, Limit(0, 1)), (Twelve, Limit(2, 1)), (Twelve, Reel(1)), (Host, Limit(5, 1, 9)), (Host, Limit(0, 1, 0)), (Seven, Limit(0, 2)), (Host, Limit(2, 1, 0)), (Twelve, Limit(2, 2)) };
            foreach (var (from, body) in all) g.Hear(from, body);
            for (int i = 0; i < 10; i++) g.Frame();
            Assert.That(g.Native.Applied, Is.EqualTo(new[] { 0, 1, 2, 3, 5, 7 }.Select(i => (FakeRelay.Hex(all[i].Item2), (string)null))));
            // who had the seat when it came is who counts, though it moves before it is looked at
            var h = InBattle();
            foreach (var (from, body) in new[] { (Seven, Limit(0, 1)), (Seven, Limit(0, 2)), (Seven, Limit(0, 3)) }) Assert.That(h.Wire(from, body).Ok, Is.True);
            h.Reseat(Seats(s => (s[0], s[3]) = (Host, Host)), Host);
            for (int i = 0; i < 3; i++) h.Frame();
            Assert.That(h.Native.Applied.Count, Is.EqualTo(3));
        }

        [Test]
        public void SeveralWhoSendNonsenseTogetherFillNothingUp()
        {
            // each holds a seat, so each is looked at; all of it reads until the last bytes
            var g = InBattle(Seats(s => (s[0], s[2], s[4], s[5]) = (Seven, Twelve, 30, 31)));
            var senders = new (uint From, Func<int, byte[]> Body)[]
            {
                (Seven, n => Limit(0, 1 + n % 8, y: float.NaN)), (Twelve, n => Limit(2, 1 + n % 8, y: float.NaN)),
                (30, n => Reel(1 + n % 8, start: float.NaN)), (31, n => Limit(5, 1 + n % 8, y: float.NaN)), (Host, n => Limit(0, 1 + n % 8, x: float.NaN)),
            };
            int most = 0;
            for (int frame = 0; frame < 300; frame++)
            {
                foreach (var (from, body) in senders) for (int i = 0; i < 10; i++) g.Hear(from, body(i));
                g.Frame();
                most = Math.Max(most, (int)g.Run("return #c.row").Number);
            }
            Assert.That(most, Is.InRange(1, 32));
            for (int i = 0; i < 40; i++) g.Frame();
            Assert.That((g.Run("return #c.row").Number, g.Native.Applied.Count), Is.EqualTo((0.0, 0)));
            foreach (var (from, _) in senders) Assert.That(g.Wire(from, Limit(0)).Ok, Is.False, from + " is not heard any more in this battle");
            g.End();
            g.Native.Over();
            g.Start(Seats(), Host, battle: Battle + 1);
            Assert.That(g.Wire(Seven, Limit(0, battle: Battle + 1)).Ok, Is.True, "but in the next");
        }

        /// <summary>Two players: all is the host's but Rikku, who is us.</summary>
        private static uint[] Two() => Seats(s => { for (int i = 0; i < 6; i++) s[i] = Host; });

        [Test]
        public void OnlyTheEighthMalformedResultEndsIt()
        {
            byte[] Bad(int seq) => Limit(2, seq, y: float.NaN);
            // a good one and a bad one in a frame, nobody else to send anything
            var g = InBattle(Two());
            Assert.That((g.Wire(Host, Limit(0)).Ok, g.Wire(Host, Bad(1)).Ok), Is.EqualTo((true, true)), "the second waits to be checked");
            for (int i = 0; i < 3; i++) g.Frame();
            Assert.That(g.Wire(Host, Limit(2)), Is.EqualTo((true, (string)null)));
            g.Native.Open(2);
            g.Frame();
            g.Frame();
            Assert.That(g.Native.Dealt.Single().From, Is.EqualTo("owner"));
            // the other way round, and by both ways a result is looked at, up to the seventh
            for (int n = 2; n <= 7; n++)
            {
                if (n % 2 == 0) Assert.That(g.Wire(Host, Bad(n)).Ok, Is.False);
                Assert.That(g.Wire(Host, Limit(0, n)).Ok, Is.True, "with " + n);
                if (n % 2 != 0) Assert.That(g.Wire(Host, Bad(n)).Ok, Is.True, "it waits");
                for (int i = 0; i < 3; i++) g.Frame();
                g.Native.Open(0);
                g.Frame();
                g.Frame();
            }
            Assert.That(g.Wire(Host, Bad(8)).Ok, Is.False);
            for (int i = 0; i < 3; i++) g.Frame();
            Assert.That(g.Wire(Host, Limit(2, 2)).Ok, Is.False, "the eighth was one too many");
        }

        [Test]
        public void WhatIsLostWhenTooMuchComesAtOnceIsSaidOnce()
        {
            // a game that stood still, and one player with four characters who is ahead: six honest results in a frame
            var g = InBattle(Seats(s => (s[0], s[2], s[4], s[5]) = (Seven, Seven, Seven, Seven)));
            var all = new[] { Limit(0), Limit(2), Reel(), Limit(5), Limit(0, 2), Limit(2, 2) };
            foreach (byte[] body in all) g.Hear(Seven, body);
            for (int i = 0; i < 10; i++) g.Frame();
            Assert.That(g.Native.Applied.Select(a => a.Body), Is.EqualTo(all.Take(4).Select(b => FakeRelay.Hex(b))));
            Assert.That(g.List("logs").Single(), Does.Contain("player 7").And.Contain("4"));
            // over and over: not a line for each. One who still waits to be looked at counts too, who has no say never does
            for (int i = 0; i < 100; i++)
            {
                foreach (uint from in new[] { Seven, Host, Stranger, Spectator }) for (int n = 0; n < 10; n++) g.Hear(from, all[n % 6]);
                g.Frame();
            }
            Assert.That(g.List("logs").Length, Is.EqualTo(2), string.Join("\n", g.List("logs")));
            Assert.That(g.List("logs").Last(), Does.Contain("player 9"));
            // four at once are nothing to tell of; four more while those wait are
            var h = InBattle();
            for (int seq = 1; seq <= 4; seq++) h.Hear(Seven, Limit(0, seq));
            h.Frame();
            Assert.That(h.List("logs"), Is.Empty);
            for (int seq = 5; seq <= 8; seq++) h.Hear(Seven, Limit(0, seq));
            h.Frame();
            Assert.That(h.List("logs").Length, Is.EqualTo(1));
            // the next battle tells of its own
            h.Native.Over();
            h.End();
            h.Start(Seats(), Host, battle: Battle + 1);
            for (int seq = 1; seq <= 5; seq++) h.Hear(Seven, Limit(0, seq, battle: Battle + 1));
            h.Frame();
            Assert.That(h.List("logs").Length, Is.EqualTo(2));
        }

        // ---- the worst there is: our turn, so all characters are ours, and everybody of a full round sends for each

        private static readonly uint[] Round = { Seven, Host, Twelve, 30, 31, 32 };

        /// <summary>Results for all four characters in turn, up to eight ahead; some bad at the very end.</summary>
        private static byte[] Ahead(int n, bool bad)
        {
            int seq = 1 + n / 4 % 8;
            float f = bad ? float.NaN : 1 + n;
            return (n % 4) switch { 0 => Limit(0, seq, y: f), 1 => Limit(2, seq, y: f), 2 => Reel(seq, start: f), _ => Limit(5, seq, y: f) };
        }

        /// <summary>Our turn in a round of seven.</summary>
        private Game OurTurnOfSeven(int run)
        {
            var g = new Game(Path.Combine(_dir, "run" + run), Ours);
            g.Start(Seats(s => new uint[] { Seven, Host, Twelve, 30, 31, Ours, 32 }.CopyTo(s, 0)), Host, turns: true);
            g.Native.Battle();
            for (int i = 0; i < 2 * ModHost.WarmUpCalls; i++) g.Frame(); // (the first calls may take longer)
            g.Turn(Ours);
            Assert.That(g.Native.Mask, Is.EqualTo("0 1 2 3 4 5 6"));
            return g;
        }

        [TestCase(24, 10000)]
        [TestCase(200, 18000)]
        public void TakingTurnsAFloodFromAllTheRoundStopsNoMod(int messages, int bar)
        {
            Assert.That(ModHost.FrameBudgetMs, Is.EqualTo(2), "the game's own");
            long most = 0;
            int stopped = 0;
            for (int run = 0; run < 60; run++)
            {
                var g = OurTurnOfSeven(run);
                for (int i = 0; i < messages; i++) g.Hear(Round[i % 6], Ahead(i, bad: run % 3 == 2 && i % 3 == 0));
                if (!g.Goes()) stopped++;
                most = Math.Max(most, g.Mod.Budget.Steps);
            }
            TestContext.WriteLine($"taking turns, 6 senders, {messages} messages: {most} steps in a frame, stopped {stopped} of 60");
            Assert.That((stopped, most < bar), Is.EqualTo((0, true)), $"{most} steps");
        }

        [Test]
        public void TakingTurnsAFloodThatGoesOnLosesNoneOfWhatWasFirst()
        {
            var g = OurTurnOfSeven(0);
            for (int i = 0; i < 24; i++) g.Hear(Round[i % 6], Ahead(i, bad: false));
            g.Frame();
            Assert.That(g.Native.Mask, Is.EqualTo("0 1 2 3 4 5 6"), "the command is ours to give, and so is the result");
            long most = 0;
            for (int frame = 0; frame < 60; frame++)
            {
                for (int i = 0; i < 200; i++) g.Hear(Round[i % 6], Ahead(frame * 7 + i, bad: i % 3 != 0));
                g.Frame();
                most = Math.Max(most, g.Mod.Budget.Steps);
            }
            Assert.That(most, Is.LessThan(18000));
            // (each is kept for a turn of its sender's: nobody else's takes its place)
            for (int i = 0; i < 24; i++)
            {
                byte[] first = Ahead(i, false);
                string kept = g.Run($"local m = c.results[{first[5]}][{BitConverter.ToInt32(first, 6)} + c.apart[{Round[i % 6]}]] return m and m.body or 'none'").String;
                Assert.That(FakeRelay.Hex(kept.Select(c => (byte)c).ToArray()), Is.EqualTo(FakeRelay.Hex(first)), "" + i);
            }
            Assert.That(g.Native.Applied, Is.Empty);
        }

        [Test]
        public void AFrameThatHasMuchToTellStaysSmallToo()
        {
            var g = InBattle();
            long idle = g.Mod.Budget.Steps;
            void Burst() { for (int i = 0; i < 16; i++) { g.Native.Open(5); g.Native.Play(5, Limit(5, count: 16)); } }
            Burst();
            g.Frame();
            long own = g.Mod.Budget.Steps;
            Assert.That(own, Is.LessThan(10000));
            for (int i = 0; i < 10; i++) g.Frame();
            Assert.That(g.Sent.Count, Is.EqualTo(16), "a few a frame, none lost");
            Assert.That(g.Mod.Budget.Steps, Is.LessThan(200), "nothing to do");
            // and a flood in the same frame: more than any game brings about, and still nothing a mod is stopped for
            Burst();
            for (int i = 0; i < 200; i++) g.Hear(i % 2 == 0 ? Twelve : Host, Hostile("one after another", i));
            g.Frame();
            TestContext.WriteLine($"idle {idle}, 16 events {own}, with a flood {g.Mod.Budget.Steps}");
            Assert.That(g.Mod.Budget.Steps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            // the same in our turn of a full round
            g = OurTurnOfSeven(0);
            Burst();
            for (int i = 0; i < 200; i++) g.Hear(Round[i % 6], Ahead(i, bad: false));
            g.Frame();
            TestContext.WriteLine($"taking turns, 32 events and 200 messages of 6 senders: {g.Mod.Budget.Steps}");
            Assert.That(g.Mod.Budget.Steps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            for (int i = 0; i < 40; i++) g.Frame();
            Assert.That(g.Run("local n = 0 for _, of in pairs(c.results) do for _ in pairs(of) do n = n + 1 end end return n").Number, Is.EqualTo(18),
                "of the 24 that are looked at all but the six for Lulu, whose are over");
        }
    }
}
