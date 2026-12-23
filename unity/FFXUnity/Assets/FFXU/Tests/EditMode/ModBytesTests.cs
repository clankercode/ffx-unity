// FFXU (lane B596, mp-bytes): mod API 57 — ffxu.bytes, ffxu.json and ffxu.clock, each driven from real Lua in a mod.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class ModBytesTests
    {
        private string _dir;
        private EvalServices _services;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-mod-bytes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new EvalServices();
        }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private ModHost Host(string lua, int api = 57)
        {
            string folder = Path.Combine(_dir, "b");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), $"id = \"b\"\nname = \"B\"\nversion = \"1\"\napi = {api}\n");
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
            var host = new ModHost(_services, new ModState(), null, () => 0);
            host.LoadAll(_dir);
            return host;
        }

        /// <summary>Runs a mod's main chunk, which must succeed, and gives what it logged.</summary>
        private List<string> Run(string lua, int api = 57)
        {
            var host = Host(lua, api);
            Assert.That(host.Find("b").Running, Is.True, host.Find("b").Error);
            var said = new List<string>();
            foreach (var line in _services.Lines)
                if (line.StartsWith("b: ", StringComparison.Ordinal) && !line.StartsWith("b: loaded", StringComparison.Ordinal)) said.Add(line.Substring(3));
            return said;
        }

        // Every write's bytes as hex, by Lua's own string functions (not ffxu.bytes.hex, which is under test too).
        private const string Hex = "local function hex(s) local t = {} for i = 1, #s do t[i] = string.format('%02x', string.unicode(s, i)) end return table.concat(t) end\n";

        // ---- the writer and the reader ----------------------------------------------------------------------------------

        [Test]
        public void TheWriterIsLittleEndian()
        {
            var said = Run(Hex + @"
local w = ffxu.bytes.writer()
ffxu.log(hex(w:u8(0x12):u16(0x3456):u32(0x789abcde):str()), w:len())
ffxu.log(hex(ffxu.bytes.writer():i8(-1):i16(-2):i32(-3):str()))
ffxu.log(hex(ffxu.bytes.writer():f32(1):f64(1):str()))
ffxu.log(hex(ffxu.bytes.writer():u64('72623859790382856'):str()))
ffxu.log(hex(ffxu.bytes.writer():bytes('\0\255'):utf8('é'):str16('é'):str()))
ffxu.log(ffxu.bytes.writer():len(), '[' .. ffxu.bytes.writer():str() .. ']')");
            Assert.That(said, Is.EqualTo(new[]
            {
                "125634debc9a78\t7", "fffefffdffffff", "0000803f000000000000f03f", "0807060504030201", "00ffc3a90200c3a9", "0\t[]",
            }));
        }

        [TestCase("u8", "0, 1, 127, 128, 255")]
        [TestCase("u16", "0, 1, 255, 256, 65535")]
        [TestCase("u32", "0, 255, 2147483647, 2147483648, 4294967295")]
        [TestCase("i8", "0, -1, 127, -128")]
        [TestCase("i16", "0, -1, 255, 32767, -32768")]
        [TestCase("i32", "0, -1, 255, 2147483647, -2147483648")]
        [TestCase("f32", "0, -1, 0.5, 16777216, 1/0, -1/0")]
        [TestCase("f64", "0, -1, 0.1, 1e300, 9007199254740991, 1/0, -1/0")]
        [TestCase("u64", "'0', '1', '255', '4294967296', '9007199254740993', '18446744073709551615'")]
        public void EveryTypeComesBackAsItWas(string type, string values)
        {
            var said = Run($@"
local n = 0
for _, v in ipairs({{ {values} }}) do
  local r = ffxu.bytes.reader(ffxu.bytes.writer():{type}(v):u8(77):str())
  local back = r:{type}()
  assert(back == v, tostring(v) .. ' came back as ' .. tostring(back))
  assert(r:u8() == 77 and r:left() == 0 and r:ok(), 'the read took its own size')
  n = n + 1
end
ffxu.log(n > 3 and 'all' or n)");
            Assert.That(said, Is.EqualTo(new[] { "all" }));
        }

        [Test]
        public void NaNAndNegativeZeroKeepTheirMeaning()
        {
            var said = Run(@"
for _, t in ipairs({ 'f32', 'f64' }) do
  local w = ffxu.bytes.writer()
  w[t](w, 0/0) w[t](w, -0.0)
  local r = ffxu.bytes.reader(w:str())
  local a, b = r[t](r), r[t](r)
  ffxu.log(a ~= a, 1 / b < 0)
end");
            Assert.That(said, Is.EqualTo(new[] { "true\ttrue", "true\ttrue" }), "1 / -0 is minus infinity");
        }

        [Test]
        public void ANumberOutsideItsTypeIsAnError()
        {
            var said = Run(@"
local bad = { {'u8', -1}, {'u8', 256}, {'u8', 1.5}, {'u8', 0/0}, {'u8', '7x'}, {'u16', 65536}, {'u32', 4294967296}, {'u32', 1/0}, {'i8', 128},
  {'i8', -129}, {'i16', 32768}, {'i32', 2147483648}, {'u64', '18446744073709551616'}, {'u64', '-1'}, {'u64', ' 1'}, {'u64', '1e3'}, {'u64', ''},
  {'u64', 1e16}, {'u64', -1}, {'u64', true}, {'bytes', '\u{100}'}, {'bytes', nil}, {'str16', ('x'):rep(65536)} }
for _, b in ipairs(bad) do
  local w = ffxu.bytes.writer()
  assert(not pcall(w[b[1]], w, b[2]), b[1] .. ' took ' .. tostring(b[2]))
  assert(w:len() == 0, 'a refused write leaves nothing')
end
ffxu.log(select(2, pcall(function() ffxu.bytes.writer():bytes('ab\u{100}') end)))
ffxu.log(ffxu.bytes.writer():u64(9007199254740992):len())");
            Assert.That(said[0], Does.Contain("character 3 is 256"));
            Assert.That(said[1], Is.EqualTo("8"), "an exact Lua number is taken as a u64");
        }

        [Test]
        public void AU64IsDigitsOnlyAndAnF32NeverTurnsInfinite()
        {
            var said = Run(@"
for _, v in ipairs({ '123\0', '\0', '12\0' .. '3', '1\n', '+1', '1.0', '\u{661}' }) do
  local w = ffxu.bytes.writer()
  assert(not pcall(w.u64, w, v) and w:len() == 0, 'u64 took ' .. ffxu.json.encode(v))
end
for _, v in ipairs({ 1e300, -1e300, 3.5e38 }) do
  local w = ffxu.bytes.writer()
  assert(not pcall(w.f32, w, v) and w:len() == 0, 'f32 took ' .. v)
end
local r = ffxu.bytes.reader(ffxu.bytes.writer():f32(3.4028234663852886e38):f32(1e-300):f32(1/0):u64('007'):str())
ffxu.log(r:f32() == 3.4028234663852886e38, r:f32(), r:f32() == 1/0, r:u64())");
            Assert.That(said, Is.EqualTo(new[] { "true\t0\ttrue\t7" }), "the largest float, one too small for it, and infinity itself are written");
        }

        [Test]
        public void AShortReadFailsTheReaderAndNeverThrows()
        {
            var said = Run(@"
for _, t in ipairs({ 'u16', 'u32', 'i16', 'i32', 'f32', 'f64' }) do
  local r = ffxu.bytes.reader('\1')
  assert(r[t](r) == 0 and not r:ok(), t)
  assert(r:u8() == 0 and r:left() == 0 and r:pos() == 0, 'a failed reader stays failed')
end
local r = ffxu.bytes.reader('')
ffxu.log(r:u64(), r:ok())
r = ffxu.bytes.reader('abc')
ffxu.log('[' .. r:bytes(4) .. ']', r:ok(), r:left(), r:pos())
r = ffxu.bytes.reader('abc')
ffxu.log(r:skip(1), r:pos(), r:left(), r:bytes(), r:ok(), r:left())
for _, n in ipairs({ -1, 0.5, 0/0, 1/0, 1e300 }) do
  local b = ffxu.bytes.reader('abc')
  assert(b:bytes(n) == '' and not b:ok(), 'bytes ' .. n)
  b = ffxu.bytes.reader('abc')
  assert(b:skip(n) == false and not b:ok(), 'skip ' .. n)
end
r = ffxu.bytes.reader('\5\0ab')
ffxu.log('[' .. r:str16() .. ']', r:ok(), r:pos())");
            Assert.That(said, Is.EqualTo(new[] { "0\tfalse", "[]\tfalse\t0\t0", "true\t1\t2\tbc\ttrue\t0", "[]\tfalse\t0" }));
        }

        [Test]
        public void TextGoesThroughUtf8()
        {
            var said = Run(@"
local name = 'Tidus ティーダ \u{1F600}'
local r = ffxu.bytes.reader(ffxu.bytes.writer():str16(name):str16(''):utf8(name):str())
ffxu.log(r:str16() == name, r:str16() == '', r:utf8() == name, r:ok())
ffxu.log(#ffxu.bytes.to_utf8('é'), ffxu.bytes.from_utf8(ffxu.bytes.to_utf8(name)) == name)
ffxu.log(ffxu.bytes.from_utf8('a\255'))
ffxu.log(ffxu.bytes.from_utf8('\192\175'))
local bad = ffxu.bytes.reader('\237\160\128')
ffxu.log('[' .. bad:utf8(3) .. ']', bad:ok())
ffxu.log(#ffxu.bytes.to_utf8(name:sub(1, -2)) == #ffxu.bytes.to_utf8(name) - 1)");
            Assert.That(said, Is.EqualTo(new[]
            {
                "true\ttrue\ttrue\ttrue", "2\ttrue", "nil\tnot valid UTF-8", "nil\tnot valid UTF-8", "[]\tfalse", "true",
            }), "the last: a name cut in the middle of a surrogate pair still encodes as valid UTF-8 (U+FFFD, 3 bytes for 4)");
        }

        [Test]
        public void ALongStringRoundTripsAndTheWriterStopsAtOneMiB()
        {
            var said = Run(@"
local all = {} for i = 0, 255 do all[i + 1] = string.char(i) end
local k = table.concat(all):rep(4096)
local w = ffxu.bytes.writer():bytes(k)
ffxu.log(#k, w:len(), w:str() == k, ffxu.bytes.reader(k):bytes() == k)
ffxu.log(select(2, pcall(function() w:u8(1) end)))
ffxu.log(w:len(), pcall(function() w:bytes('') end))
local n = ffxu.bytes.writer():bytes(('x'):rep(1048575))
ffxu.log(pcall(function() n:u16(1) end) , n:len())
ffxu.log((pcall(function() n:str16('') end)), n:len(), n:u8(1):len())");
            Assert.That(said[0], Is.EqualTo("1048576\t1048576\ttrue\ttrue"));
            Assert.That(said[1], Does.Contain("over 1 MiB"));
            Assert.That(said[2], Is.EqualTo("1048576\ttrue"));
            Assert.That(said[3], Does.StartWith("false").And.EndWith("1048575"));
            Assert.That(said[4], Is.EqualTo("false\t1048575\t1048576"));
        }

        [Test]
        public void TheObjectsAreSealedAndCheckTheirSelf()
        {
            var said = Run(@"
local w, r = ffxu.bytes.writer(), ffxu.bytes.reader('')
ffxu.log(pcall(function() w.u8 = 1 end))
ffxu.log((pcall(function() ffxu.bytes.writer = 1 end)), (pcall(w.u8, r, 1)), (pcall(w.u8, 1)), (pcall(w.u8)), w.nothing, type(w), getmetatable(w))
ffxu.log(tostring(w) ~= nil, w == w, w == ffxu.bytes.writer())");
            Assert.That(said[0], Does.StartWith("false\t").And.Contain("read-only"));
            Assert.That(said[1], Is.EqualTo("false\tfalse\tfalse\tfalse\tnil\tuserdata\tnil"));
            Assert.That(said[2], Is.EqualTo("true\ttrue\tfalse"));
        }

        // ---- raw deflate ------------------------------------------------------------------------------------------------

        private static byte[] FromHex(string hex)
        {
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return b;
        }

        private static byte[] Noise(int n, int seed, int range)
        {
            var random = new Random(seed);
            var b = new byte[n];
            for (int i = 0; i < n; i++) b[i] = (byte)random.Next(range);
            return b;
        }

        [Test]
        public void StreamsAnotherZlibMadeExpand()
        {
            // made with Python's zlib (wbits -15): one stored block, one with the fixed codes, one with its own codes
            byte[] Expand(string hex)
            {
                var data = ModDeflate.Inflate(FromHex(hex), 600, out string why);
                Assert.That(why, Is.Null);
                return data;
            }
            Assert.That(Encoding.ASCII.GetString(Expand("010300fcff616263")), Is.EqualTo("abc"));
            Assert.That(Encoding.ASCII.GetString(Expand("cb48cdc9c957c8402701")), Is.EqualTo("hello hello hello hello"));
            var dynamic = new byte[600];
            for (int i = 0; i < dynamic.Length; i++) dynamic[i] = (byte)((i * i >> 3) & 31);
            Assert.That(Expand("edcd011643400c45d188a88f6044100cf6bfcbb6dbe8e97b0bb8445470292fb43ada129904bd6d9931f8c94d0a42dab9f31b966bbb"
                + "e0a451d9a307569979a2f479e259561cfa58154a8ecbea6cb8bde33d8122357cfa00ce9bf510cab1d8a82d5e527241dffefe0ffa6f"), Is.EqualTo(dynamic));
        }

        [Test]
        public void EveryKindOfDataRoundTrips()
        {
            foreach (int n in new[] { 0, 1, 2, 100, 5000, 70000, 300000 })
                foreach (int range in new[] { 1, 2, 20, 256 })
                {
                    var data = Noise(n, n + range, range);
                    var packed = ModDeflate.Deflate(data);
                    var back = ModDeflate.Inflate(packed, n, out string why);
                    Assert.That(why, Is.Null, $"{n} bytes of {range} values");
                    Assert.That(back.AsSpan().SequenceEqual(data), Is.True, $"{n} bytes of {range} values");
                    if (n == 0) continue;
                    Assert.That(ModDeflate.Inflate(packed, n - 1, out why), Is.Null, "one byte over the cap");
                    Assert.That(why, Is.EqualTo("over the cap"));
                }
        }

        [Test]
        public void OnlyOneWholeStreamIsTaken()
        {
            foreach (var data in new[] { Noise(400, 1, 256), Noise(400, 2, 12), new byte[400] })
            {
                var packed = ModDeflate.Deflate(data);
                for (int n = 0; n < packed.Length; n++)
                {
                    Assert.That(ModDeflate.Inflate(packed.AsSpan(0, n).ToArray(), 1000, out string cut), Is.Null, $"cut at {n} of {packed.Length}");
                    Assert.That(cut, Is.EqualTo("the stream ends early"));
                }
                foreach (int more in new[] { 1, 2, 9 })
                {
                    var longer = new byte[packed.Length + more];
                    packed.CopyTo(longer, 0);
                    Assert.That(ModDeflate.Inflate(longer, 1000, out string trailing), Is.Null);
                    Assert.That(trailing, Is.EqualTo("there is data after the stream"));
                }
            }
        }

        [Test]
        public void ASmallBombStopsAtTheCap()
        {
            var bomb = ModDeflate.Deflate(new byte[32 << 20]);
            Assert.That(bomb.Length, Is.LessThan(64 << 10));
            Assert.That(ModDeflate.Inflate(bomb, ModBytes.MaxBytes, out string why), Is.Null);
            Assert.That(why, Is.EqualTo("over the cap"));
        }

        /// <summary>Bits lowest first, as deflate packs them.</summary>
        private sealed class Bits
        {
            private readonly List<byte> _done = new List<byte>();
            private int _bits, _count;

            public int Bytes => _done.Count;

            public Bits Put(int value, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    _bits |= (value >> i & 1) << _count;
                    if (++_count < 8) continue;
                    _done.Add((byte)_bits);
                    _bits = _count = 0;
                }
                return this;
            }

            /// <summary>A block with the fixed codes and nothing in it but its end: 10 bits.</summary>
            public Bits EmptyFixed(bool last) => Put(last ? 3 : 2, 3).Put(0, 7);

            /// <summary>A block with codes of its own (the end, and one distance) and nothing in it but its end.</summary>
            public Bits EmptyDynamic(bool last)
            {
                Put(last ? 5 : 4, 3).Put(0, 5).Put(0, 5).Put(14, 4);
                foreach (int symbol in new[] { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1 }) Put(symbol == 18 || symbol == 1 ? 1 : 0, 3);
                // 256 lengths of 0 (138 and 118), then a 1 for the end and a 1 for the distance; then the end itself
                return Put(1, 1).Put(127, 7).Put(1, 1).Put(107, 7).Put(0, 1).Put(0, 1).Put(0, 1);
            }

            /// <summary>A block whose own codes give every literal, the end and one distance a code; it holds so many 'a', then its end.</summary>
            public Bits FullTables(bool last, int letters = 0)
            {
                Put(last ? 5 : 4, 3).Put(0, 5).Put(0, 5).Put(14, 4);
                // the code lengths 1, 8, 9 and 16 (repeat) get codes of two bits: 00, 01, 10, 11, highest bit first
                foreach (int symbol in new[] { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1 })
                    Put(symbol == 16 || symbol == 8 || symbol == 9 || symbol == 1 ? 2 : 0, 3);
                // 255 lengths of 8: one, 42 repeats of 6, two more; then 9 for literal 255 and for the end, 1 for the distance
                Put(2, 2);
                for (int i = 0; i < 42; i++) Put(3, 2).Put(3, 2);
                Put(2, 2).Put(2, 2).Put(1, 2).Put(1, 2).Put(0, 2);
                for (int i = 0; i < letters; i++) Put(0x86, 8); // 'a' is its own code, 01100001
                return Put(511, 9);
            }

            /// <summary>A stored block of no bytes, which starts its length at a whole byte.</summary>
            public Bits EmptyStored()
            {
                Put(0, 3);
                if (_count > 0) Put(0, 8 - _count);
                return Put(0, 16).Put(0xFFFF, 16);
            }

            public byte[] Done()
            {
                if (_count > 0) Put(0, 8 - _count);
                return _done.ToArray();
            }
        }

        [TestCase(false, 32769)]
        [TestCase(true, 65)]
        public void AStreamOfEmptyBlocksIsRefusedEarly(bool dynamic, int stopsAt)
        {
            // valid for zlib, but it writes nothing, so the cap never stops it (review 1: 245 ms for 64 KiB). A count, not a clock.
            Bits Empty(Bits to, bool last) => dynamic ? to.EmptyDynamic(last) : to.EmptyFixed(last);
            Assert.That(ModDeflate.Inflate(Empty(Empty(new Bits(), false), true).Done(), 0, out string why), Is.Empty, why);
            var many = new Bits();
            while (many.Bytes < 65500) Empty(many, false);
            var packed = Empty(many, true).Done();
            Assert.That(ModDeflate.Inflate(packed, 65536, out why, out int written, out int blocks), Is.Null);
            Assert.That(why, Is.EqualTo("too many blocks for its data"));
            Assert.That((written, blocks), Is.EqualTo((0, stopsAt)), "it stops near the start, not at the end");
        }

        [Test]
        public void CheapBytesBuyFewBlocksWithCodesOfTheirOwn()
        {
            // 4 KiB of one byte costs a stored block; what it then allows is a table build for every 256 bytes, not for each
            var bits = new Bits().Put(0, 3).Put(0, 5).Put(4096, 16).Put(~4096 & 0xFFFF, 16);
            for (int i = 0; i < 4096; i++) bits.Put('a', 8);
            for (int i = 0; i < 4000; i++) bits.EmptyDynamic(false);
            Assert.That(ModDeflate.Inflate(bits.EmptyDynamic(true).Done(), 65536, out string why, out int written, out int blocks), Is.Null);
            Assert.That(why, Is.EqualTo("too many blocks for its data"));
            Assert.That((written, blocks), Is.EqualTo((4096, 1 + (32768 + 2 * 4096) / 512)), "the stored block, 79 that fit and the one too many");
        }

        [TestCase(319, true)]
        [TestCase(320, false)]
        [TestCase(1085, false)] // review 2: 36 KB, valid for zlib, 5 ms at the 64 KiB cap
        public void MatchesBuyFewBlocksWithFullTables(int blocks, bool fits)
        {
            // 64 KiB from one 'a' and 254 matches of 258 bytes, then blocks that hold only 286 code lengths and their end
            var bits = new Bits().Put(2, 3).Put(0x89, 8);
            for (int i = 0; i < 254; i++) bits.Put(0xA3, 8).Put(0, 5); // length 258 (symbol 285, 11000101), distance 1
            bits.Put(0, 7);
            for (int i = 1; i <= blocks; i++) bits.FullTables(i == blocks);
            var data = ModDeflate.Inflate(bits.Done(), 65536, out string why, out int written, out int begun);
            Assert.That(why, Is.EqualTo(fits ? null : "too many blocks for its data"));
            Assert.That((written, begun), Is.EqualTo((1 + 254 * 258, 1 + Math.Min(blocks, 320))));
            if (fits) Assert.That(data, Has.All.EqualTo((byte)'a'));
        }

        [Test]
        public void ManySmallBlocksWithDataStillExpand()
        {
            // what a sender makes that flushes after every byte: a block of one 'a', then an empty one (28 bits for the two)
            var bits = new Bits();
            const int n = 20000;
            for (int i = 0; i < n; i++) bits.Put(2, 3).Put(0x89, 8).Put(0, 7).EmptyFixed(false); // 'a' is 0x30 + 97, highest bit first
            var back = ModDeflate.Inflate(bits.EmptyFixed(true).Done(), n, out string why);
            Assert.That(why, Is.Null);
            Assert.That(back, Has.Length.EqualTo(n).And.All.EqualTo((byte)'a'));
        }

        [TestCase(256, true)]
        [TestCase(100, false)] // past the bound: over 64 such blocks for under 256 bytes each
        public void ASenderThatFlushesOftenMayUseItsOwnCodes(int step, bool fits)
        {
            // what zlib's sync flush makes: a block with codes of its own, then an empty stored one. By hand, since Mono's
            // DeflateStream.Flush doesn't flush its encoder.
            var bits = new Bits();
            const int flushes = 250;
            for (int i = 0; i < flushes; i++) bits.FullTables(false, step).EmptyStored();
            var back = ModDeflate.Inflate(bits.EmptyFixed(true).Done(), step * flushes, out string why);
            Assert.That(why, Is.EqualTo(fits ? null : "too many blocks for its data"));
            if (fits) Assert.That(back, Has.Length.EqualTo(step * flushes).And.All.EqualTo((byte)'a'));
        }

        [Test]
        public void ARefusedStreamCostsWhatItDidNotItsCap()
        {
            var host = Host("local z = ffxu.bytes.deflate('abc') .. 'x' ffxu.on('update', function() ffxu.log(ffxu.bytes.inflate(z, 1048576)) end)");
            _services.Lines.Clear();
            host.Fire(ModEvent.Update);
            Assert.That(_services.Lines, Is.EqualTo(new[] { "b: nil\tthere is data after the stream" }));
            Assert.That(host.Find("b").BudgetSteps, Is.LessThan(1000));
        }

        [Test]
        public void BrokenStreamsAreRefusedNotThrown()
        {
            // the reserved block kind; a stored length that does not match its check; a distance before the first byte
            foreach (var hex in new[] { "07", "010300fbff616263", "4b04a200" })
                Assert.That(ModDeflate.Inflate(FromHex(hex), 1000, out _), Is.Null, hex);
            var packed = ModDeflate.Deflate(Noise(600, 3, 40));
            var random = new Random(4);
            for (int i = 0; i < 4000; i++)
            {
                var broken = (byte[])packed.Clone();
                for (int k = random.Next(1, 4); k > 0; k--) broken[random.Next(broken.Length)] ^= (byte)(1 << random.Next(8));
                var data = ModDeflate.Inflate(broken, 1000, out string why);
                Assert.That(data == null, Is.EqualTo(why != null));
                if (data != null) Assert.That(data.Length, Is.LessThanOrEqualTo(1000));
            }
            for (int i = 0; i < 4000; i++) ModDeflate.Inflate(Noise(random.Next(60), i, 256), 1000, out _);
        }

        [Test]
        public void LuaDeflatesAndInflates()
        {
            var said = Run(@"
local s = ('spira \0\255'):rep(200)
local z = ffxu.bytes.deflate(s)
ffxu.log(#z < #s, ffxu.bytes.inflate(z, #s) == s, ffxu.bytes.inflate(ffxu.bytes.deflate(''), 0) == '')
ffxu.log(ffxu.bytes.inflate(z, #s - 1))
ffxu.log(ffxu.bytes.inflate(z .. '\0', #s))
ffxu.log(ffxu.bytes.inflate('', 10))
ffxu.log((pcall(ffxu.bytes.inflate, z)), (pcall(ffxu.bytes.inflate, z, 1048577)), (pcall(ffxu.bytes.inflate, z, -1)), (pcall(ffxu.bytes.deflate, '\u{100}')))");
            Assert.That(said, Is.EqualTo(new[]
            {
                "true\ttrue\ttrue", "nil\tover the cap", "nil\tthere is data after the stream", "nil\tthe stream ends early", "false\tfalse\tfalse\tfalse",
            }));
        }

        // ---- hashes and hex ---------------------------------------------------------------------------------------------

        [Test]
        public void HashesMatchThePublishedValues()
        {
            // FNV-1a 32's published test values: "", "a", "b", "foobar"
            var said = Run(@"
local f, h = ffxu.bytes.fnv1a, function(n) return string.format('%08x', n) end
ffxu.log(h(f('')), h(f('a')), h(f('b')), h(f('foobar')))
ffxu.log(f('bar', f('foo')) == f('foobar'), f('', 0), f('\0', 0), f('\255') ~= f('?'))
local mul, all = ffxu.bytes.mul32, true
local x = 0x811C9DC5
for c in ('foobar'):gmatch('.') do x = mul(bit32.bxor(x, c:byte()), 0x01000193) end
ffxu.log(h(x), mul(0xFFFFFFFF, 0xFFFFFFFF), mul(-1, 2), mul(65536, 65536), mul(0, 5))
ffxu.log((pcall(mul, 1.5, 1)), (pcall(mul, 4294967296, 1)), (pcall(mul, 1)), (pcall(f, 'a', -1)), (pcall(f, '\u{100}')))");
            Assert.That(said, Is.EqualTo(new[]
            {
                "811c9dc5\te40c292c\te70c2de5\tbf9cf968", "true\t0\t0\ttrue", "bf9cf968\t1\t4294967294\t0\t0", "false\tfalse\tfalse\tfalse\tfalse",
            }));
        }

        [Test]
        public void HexGoesBothWays()
        {
            var said = Run(@"
local all = {} for i = 0, 255 do all[i + 1] = string.char(i) end
all = table.concat(all)
local hex = ffxu.bytes.hex(all)
ffxu.log(#hex, hex:sub(1, 6), hex:sub(-4), ffxu.bytes.unhex(hex) == all, ffxu.bytes.unhex(hex:upper()) == all, ffxu.bytes.unhex('') == '')
ffxu.log(ffxu.bytes.unhex('abc'))
ffxu.log(ffxu.bytes.unhex('0g'))
ffxu.log((pcall(ffxu.bytes.hex, ('x'):rep(524289))), (pcall(ffxu.bytes.hex, '\u{100}')))");
            Assert.That(said, Is.EqualTo(new[]
            {
                "512\t000102\tfeff\ttrue\ttrue\ttrue", "nil\tnot pairs of hex digits", "nil\tnot pairs of hex digits", "false\tfalse",
            }));
        }

        // ---- JSON -------------------------------------------------------------------------------------------------------

        [Test]
        public void JsonEncodesLuaValues()
        {
            var said = Run(@"
local e = ffxu.json.encode
ffxu.log(e({ 1, 'two', true, { a = 1.5 } }), e({}), e(ffxu.json.list()), e(ffxu.json.list({ 7 })), e(nil), e('x'), e(false))
ffxu.log(e({ -3, 4294967295, 9007199254740992, 0.1, 1e300 }))
ffxu.log(e('q\34 \\ \n\t\r\1 é'))
ffxu.log(e({ a = { b = {} } }), e(ffxu.state.party) ~= nil, e({ gone = nil, 5 }))
local t = { x = 1, y = 2 } t.x = nil
ffxu.log(e(t))
local l = { 1, 2, 3 } l[3] = nil
ffxu.log(e(l))");
            Assert.That(said[0], Is.EqualTo("[1,\"two\",true,{\"a\":1.5}]\t{}\t[]\t[7]\tnull\t\"x\"\tfalse"));
            Assert.That(said[1], Does.StartWith("[-3,4294967295,9007199254740992,0.1,1").And.EndWith("300]"));
            Assert.That(said[2], Is.EqualTo("\"q\\\" \\\\ \\n\\t\\r\\u0001 é\""));
            Assert.That(said.GetRange(3, 3), Is.EqualTo(new[] { "{\"a\":{\"b\":{}}}\ttrue\t[5]", "{\"y\":2}", "[1,2]" }));
        }

        [Test]
        public void JsonRefusesWhatHasNoJson()
        {
            var said = Run(@"
local e = ffxu.json.encode
local loop = {} loop.me = loop
local deep = {} for i = 1, 7 do deep = { deep } end
ffxu.log(e(deep) ~= nil, e({ deep }) == nil)
for _, v in ipairs({ loop, { 0/0 }, { 1/0 }, { f = print }, { 1, x = 2 }, { [1] = 1, [3] = 3 }, { [0] = 1 }, { [1.5] = 1 }, { [true] = 1 }, ('x'):rep(65536) }) do
  local text, why = e(v)
  ffxu.log(text, type(why) == 'string' and #why > 5)
end
ffxu.log((pcall(ffxu.json.list, setmetatable({}, {}))), (pcall(ffxu.json.list, ffxu.state)), (pcall(ffxu.json.list, 5)))");
            Assert.That(said[0], Is.EqualTo("true\ttrue"), "8 tables deep are written, 9 are not");
            Assert.That(said.GetRange(1, 10), Is.All.EqualTo("nil\ttrue"));
            Assert.That(said[11], Is.EqualTo("false\tfalse\tfalse"));
        }

        [Test]
        public void JsonDecodesAndComesBackTheSame()
        {
            var said = Run(@"
local d, e = ffxu.json.decode, ffxu.json.encode
local t = d(' { \34fiend_master\34 : 3, \34list\34:[1, -2.5e1 ,{}], \34none\34: null, \34on\34:true, \34s\34:\34a\\u00e9\\n\\/\\ud83d\\ude00\34 } ')
ffxu.log(t.fiend_master, #t.list, t.list[2], t.none, t.on, t.s == 'aé\n/\u{1F600}')
for _, s in ipairs({ '[]', '{}', '[[],{}]', '[1,\34a\34,true,false]', '{\34a\34:[]}', '0', '\34\34', '-1.5' }) do
  assert(e(d(s)) == s, s .. ' came back as ' .. tostring(e(d(s))))
end
local l = d('[]') table.insert(l, 4)
ffxu.log(e(l), d('null'), select('#', d('null')))
ffxu.log(d('{\34a\34:1,\34a\34:2}').a)");
            Assert.That(said, Is.EqualTo(new[] { "3\t3\t-25\tnil\ttrue\ttrue", "[4]\tnil\t1", "2" }));
        }

        [Test]
        public void JsonWritesAModsOwnObjectNotItsClass()
        {
            var said = Run(@"
local e = ffxu.json.encode
ffxu.log(e(setmetatable({ hp = 5 }, { __index = { kind = 'cls' }, __metatable = 'locked' })))
ffxu.log(e(setmetatable({ hp = 5 }, { __index = { kind = 'cls' }, __metatable = false })))
ffxu.log(e(setmetatable({}, { __index = { kind = 'cls' }, __metatable = 'locked' })))
ffxu.log(e(ffxu.json) == nil, e(ffxu.settings))");
            Assert.That(said, Is.EqualTo(new[] { "{\"hp\":5}", "{\"hp\":5}", "{}", "true\t{}" }), "FFXU's own views are still read through (ffxu.json holds functions)");
        }

        [Test]
        public void JsonNumbersComeBackExactly()
        {
            var script = new MoonSharp.Interpreter.Script();
            void Same(double x)
            {
                string text = ModJson.Encode(MoonSharp.Interpreter.DynValue.NewNumber(x), _ => { }, out string why);
                Assert.That(why, Is.Null);
                Assert.That(ModJson.Decode(text, script, out why).Number, Is.EqualTo(x), text);
            }
            // doubles whose shortest text ("R") Mono gets wrong, by their bits
            foreach (long bits in new long[] { 0x3fe3bd6ff9a77ae0, 0x40f6d91c50a5e239, 0x417745687b84a1f1, 0x3f7d6cb69d07a63a, 0x047bcfb638181703 }) Same(BitConverter.Int64BitsToDouble(bits));
            foreach (double x in new[] { 0.1, 1 / 3.0, double.Epsilon, double.MaxValue, double.MinValue, 1e23, 9007199254740993.0 }) Same(x);
        }

        [Test]
        public void ADecodedListStaysAList()
        {
            var said = Run(@"
local d, e = ffxu.json.decode, ffxu.json.encode
local l = d('[1,2]')
table.remove(l) table.remove(l)
ffxu.log(e(l), e(d('[null]')), e(d('[1,null]')), e(d('{\34a\34:null}')), e(d('-0')))
ffxu.log(e(d('[null,1]')))");
            Assert.That(said[0], Is.EqualTo("[]\t[]\t[1]\t{}\t0"), "as the docs say: nulls at the end are dropped, -0 is 0");
            Assert.That(said[1], Does.StartWith("nil\t"));
        }

        [Test]
        public void BadJsonSaysWhereAndNeverThrows()
        {
            foreach (var bad in new[]
            {
                "", " ", "{", "[", "[1", "[1,", "[1,]", "{\"a\"}", "{\"a\":}", "{\"a\":1,}", "{a:1}", "{'a':1}", "[1 2]", "1 2", "[]]", "01", "-", "1.", ".5", "+1", "1e",
                "NaN", "Infinity", "1e999", "tru", "nul", "\"a", "\"\\x\"", "\"\\u12g4\"", "\"\\u12", "\"a\nb\"", "// c\n1", "[1/**/]", "\u00a01", "\0", "\"\\",
            })
            {
                Assert.That(ModJson.Decode(bad, new MoonSharp.Interpreter.Script(), out string why), Is.Null, bad);
                Assert.That(why, Does.Match(" at character [0-9]+$"), bad);
            }
            Assert.That(ModJson.Decode("[[[[[[[[1]]]]]]]]", new MoonSharp.Interpreter.Script(), out _), Is.Not.Null, "8 deep");
            Assert.That(ModJson.Decode("[[[[[[[[[1]]]]]]]]]", new MoonSharp.Interpreter.Script(), out string deep), Is.Null);
            Assert.That(deep, Does.StartWith("nested deeper than 8"));
            Assert.That(ModJson.Decode(new string('[', 65536), new MoonSharp.Interpreter.Script(), out _), Is.Null);
            Assert.That(ModJson.Decode(new string(' ', 65536) + "1", new MoonSharp.Interpreter.Script(), out string size), Is.Null);
            Assert.That(size, Is.EqualTo("over 64 KiB"));
            Assert.That(Run("ffxu.log(ffxu.json.decode('[1,]')) ffxu.log((pcall(ffxu.json.decode)))"),
                Is.EqualTo(new[] { "nil\ta value is missing at character 4", "false" }));
        }

        // ---- the clock --------------------------------------------------------------------------------------------------

        [Test]
        public void TheClockGivesWholeMillisecondsOfTheHostsClock()
        {
            var host = Host("ffxu.on('update', function() ffxu.log(ffxu.clock.ms()) end)");
            Assert.That(host.Find("b").Running, Is.True, host.Find("b").Error);
            double now = 0;
            host.MonotonicMs = () => now;
            _services.Lines.Clear();
            foreach (double at in new[] { 0, 16.7, 16.9, 5000000000.25 })
            {
                now = at;
                host.Fire(ModEvent.Update);
            }
            Assert.That(_services.Lines, Is.EqualTo(new[] { "b: 0", "b: 16", "b: 16", "b: 5000000000" }));
        }

        [Test]
        public void TheRealClockNeverGoesBack()
        {
            Assert.That(Run(@"
local last, ok = ffxu.clock.ms(), true
for i = 1, 2000 do local now = ffxu.clock.ms() ok = ok and now >= last and now % 1 == 0 last = now end
ffxu.log(ok, last >= 0, ffxu.bytes.reader(ffxu.bytes.writer():u64(last):str()):u64() == string.format('%d', last))"),
                Is.EqualTo(new[] { "true\ttrue\ttrue" }));
        }

        // ---- Lua's own byte functions (the vendored MoonSharp) ------------------------------------------------------------

        [TestCase(1)]
        [TestCase(57)]
        public void StringByteAndCharRoundTripEveryByte(int api)
        {
            // MoonSharp's string.byte gave 63 ('?') for 255; every mod gets the fix, whatever its API
            Assert.That(Run(@"
local wrong, all = {}, {}
for i = 0, 255 do
  local c = string.char(i)
  all[#all + 1] = c
  if #c ~= 1 or c:byte() ~= i then wrong[#wrong + 1] = i end
end
local s = table.concat(all)
ffxu.log(#s, #wrong, table.concat(wrong, ' '))
ffxu.log(('\255\xff'):byte(1, -1))
ffxu.log(s:byte(254, 256))
ffxu.log(s:find('\255', 1, true), s:find('[\254-\255]'))
ffxu.log(string.char(256):byte(), ('\226\130\172'):byte(1, -1))", api), Is.EqualTo(new[]
            {
                "256\t0\t", "255\t255", "253\t254\t255", "256\t255\t255", "63\t226\t130\t172",
            }));
        }

        /// <summary>The worked example of docs/modding.md, as it stands there: it runs, and logs what its comments say.</summary>
        [Test]
        public void TheDocsExampleDoesWhatItSays()
        {
            string doc = null;
            // tools/unity.sh runs the tests in a mirror under .scratch, so the repository's root is at no fixed depth
            for (var dir = new DirectoryInfo(UnityEngine.Application.dataPath); dir != null && doc == null; dir = dir.Parent)
            {
                string at = Path.Combine(dir.FullName, "docs", "modding.md");
                if (File.Exists(at)) doc = File.ReadAllText(at).Replace("\r\n", "\n");
            }
            Assert.That(doc, Is.Not.Null, "docs/modding.md not found above the project");
            const string open = "<!-- ModBytesTests runs this block: keep it whole and its log lines the same. -->\n```lua\n";
            int from = doc.IndexOf(open, StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0), "the example's marker is gone");
            from += open.Length;
            string lua = doc.Substring(from, doc.IndexOf("```", from, StringComparison.Ordinal) - from);
            var said = new List<string>();
            foreach (string line in lua.Split('\n'))
                if (line.StartsWith("ffxu.log(", StringComparison.Ordinal)) said.Add(line.Substring(line.IndexOf("-- ", StringComparison.Ordinal) + 3).Replace("  ", "\t"));
            Assert.That(said, Has.Count.EqualTo(5));
            Assert.That(Run(lua), Is.EqualTo(said));
        }

        [Test]
        public void AnOlderModSeesNoneOfIt()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(57));
            Assert.That(Run("ffxu.log(ffxu.bytes, ffxu.json, ffxu.clock)", 55), Is.EqualTo(new[] { "nil\tnil\tnil" }));
        }

        [Test]
        public void AShortTextInALongMessageCostsItsOwnLength()
        {
            var host = Host(@"
local w = ffxu.bytes.writer() for i = 1, 5 do w:str16('Tidus') end
local r = ffxu.bytes.reader(w:bytes(('x'):rep(65000)):str())
ffxu.on('update', function() for i = 1, 5 do assert(r:str16() == 'Tidus') end end)");
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("b").Running, Is.True, host.Find("b").Error);
            Assert.That(host.Find("b").BudgetSteps, Is.LessThan(500));
        }

        [Test]
        public void JsonIsChargedByTheValueToo()
        {
            var host = Host(@"
local s = '[' .. ('[],'):rep(1999) .. '[]]'
ffxu.on('update', function() assert(#ffxu.json.decode(s) == 2000) end)");
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("b").BudgetSteps, Is.GreaterThan(6000 / 4 + 2000));
        }

        [TestCase("('\\1'):rep(65536)")] // six characters each once escaped
        [TestCase("('x'):rep(65536)")]
        [TestCase("{ ('x'):rep(65000), print }")]
        public void ARefusedEncodeIsChargedForTheTextItWrote(string value)
        {
            // review 2: at 4 steps a call a loop on it ran for 4 s before the 4 ms budget looked at the clock
            var host = Host("local v = " + value + " ffxu.on('update', function() assert(ffxu.json.encode(v) == nil) end)");
            host.Fire(ModEvent.Update);
            // written up to the limit and no further
            Assert.That(host.Find("b").BudgetSteps, Is.InRange(65000 / 4, 65536 / 4 + 200));
        }

        [Test]
        public void TheWorkIsChargedByTheByte()
        {
            // counts, not clocks: one call on 1 MiB must weigh what its bytes do
            var host = Host("local k = ('x'):rep(1048576) ffxu.on('update', function() ffxu.bytes.reader(k) end)");
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("b").BudgetSteps, Is.GreaterThan(1048576 / 16));
        }
    }
}
