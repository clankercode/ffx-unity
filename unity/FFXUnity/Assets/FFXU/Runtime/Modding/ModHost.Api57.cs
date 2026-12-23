// FFXU (lane B596, mp-bytes): mod API 57 — ffxu.bytes (a byte writer and reader, raw deflate, hashes, hex), ffxu.json
// and ffxu.clock, for mods that build and read messages. MoonSharp has no string.pack, its numbers are doubles (no u64,
// no f32 bits) and its strings are UTF-16. Pure computation: nothing here reaches the game, a file or the network, so it
// has no permission gate; each call is charged to the mod's budget by the bytes it touches. The byte work itself is in
// ModBytes.cs and ModInflate.cs, the JSON in ModJson.cs.
// (API 56 is lane B595's, mp-net.)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Interop;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>The largest whole number a Lua number (a double) holds with all its neighbours: 2^53.</summary>
        private const double MaxExact = 9007199254740992.0;

        private static readonly long ClockStart = Stopwatch.GetTimestamp();

        /// <summary>What <c>ffxu.clock.ms</c> reads, in milliseconds: the Stopwatch, which neither the game's speed, a pause
        /// nor a change of the system's time moves. A test puts its own here.</summary>
        internal Func<double> MonotonicMs = () => (Stopwatch.GetTimestamp() - ClockStart) * 1000.0 / Stopwatch.Frequency;

        /// <summary>Adds API 57 to an API 57+ mod's <c>ffxu</c>.</summary>
        private void Api57(Mod m, Table ffxu)
        {
            var bytes = new Table(m.Script);
            BytesWriterReader(m, bytes);
            BytesDeflate(m, bytes);
            BytesHashes(m, bytes);
            ffxu.Set("bytes", ReadOnly(m, bytes, "ffxu.bytes"));
            ffxu.Set("json", ReadOnly(m, Json(m), "ffxu.json"));
            var clock = new Table(m.Script);
            clock.Set("ms", DynValue.NewCallback((c, a) => { m.Budget.Charge(2); return DynValue.NewNumber(Math.Floor(MonotonicMs())); }, "ms"));
            ffxu.Set("clock", ReadOnly(m, clock, "ffxu.clock"));
        }

        /// <summary>What a call costs that works through <paramref name="n"/> bytes: a few steps, and one per 16 bytes, as
        /// the guarded string functions charge (GuardStringWork).</summary>
        private static void ChargeBytes(Mod m, long n) => m.Budget.Charge(2 + (n >> 4));

        /// <summary>A byte-string argument, checked and charged for.</summary>
        private static string ByteArg(Mod m, CallbackArguments a, int i, string what)
        {
            string s = a.AsType(i, what, DataType.String).String;
            if (s.Length > ModBytes.MaxBytes) throw new ScriptRuntimeException(what + ": the byte string is over 1 MiB");
            ChargeBytes(m, s.Length);
            int bad = ModBytes.FirstNonByte(s);
            if (bad >= 0)
                throw new ScriptRuntimeException($"{what}: character {bad + 1} is {(int)s[bad]}, not a byte (0-255); text goes through utf8");
            return s;
        }

        /// <summary>A whole-number argument in a range; anything else is an error, never wrapped or cut.</summary>
        private static double WholeArg(CallbackArguments a, int i, string what, double min, double max)
        {
            double d = a.AsType(i, what, DataType.Number).Number;
            if (d >= min && d <= max && d == Math.Floor(d)) return d;
            throw new ScriptRuntimeException(string.Format(CultureInfo.InvariantCulture,
                "{0}: {1:R} is not a whole number from {2:F0} to {3:F0}", what, d, min, max));
        }

        // ---- ffxu.bytes.writer, ffxu.bytes.reader -----------------------------------------------------------------------

        /// <summary>
        /// The Lua side of a writer or reader: one per mod and kind, whose methods are made once, so a message's writer is
        /// one small object and not a table of closures. No reflection (MoonSharp's own descriptors use it), so nothing
        /// for IL2CPP to strip.
        /// </summary>
        private sealed class ByteObject<T> : IUserDataDescriptor where T : class
        {
            private readonly Dictionary<string, DynValue> _methods = new Dictionary<string, DynValue>(StringComparer.Ordinal);

            public ByteObject(string name) { Name = name; }

            public string Name { get; }
            public Type Type => typeof(T);

            public void Add(string name, Func<T, CallbackArguments, DynValue> run)
            {
                string what = Name + ":" + name;
                _methods[name] = DynValue.NewCallback((c, a) =>
                    a.Count > 0 && a[0].Type == DataType.UserData && a[0].UserData.Object is T self
                        ? run(self, a)
                        : throw new ScriptRuntimeException(what + ": call it with a colon, x:" + name + "(...)"), name);
            }

            /// <summary>An unknown name is nil, as in a table: calling it is Lua's own error.</summary>
            public DynValue Index(Script script, object obj, DynValue index, bool isDirectIndexing) =>
                index.Type == DataType.String && _methods.TryGetValue(index.String, out var method) ? method : DynValue.Nil;

            public bool SetIndex(Script script, object obj, DynValue index, DynValue value, bool isDirectIndexing) =>
                throw new ScriptRuntimeException(Name + " is read-only");

            public string AsString(object obj) => Name;
            public DynValue MetaIndex(Script script, object obj, string metaname) => null;
            public bool IsTypeCompatible(Type type, object obj) => type.IsInstanceOfType(obj);
        }

        private static void BytesWriterReader(Mod m, Table bytes)
        {
            var writer = WriterMethods(m);
            bytes.Set("writer", DynValue.NewCallback((c, a) =>
            {
                ChargeBytes(m, 64);
                return UserData.Create(new ByteWriter(), writer);
            }, "writer"));
            var reader = ReaderMethods(m);
            bytes.Set("reader", DynValue.NewCallback((c, a) =>
                UserData.Create(new ByteReader(ByteArg(m, a, 0, "ffxu.bytes.reader")), reader), "reader"));
            // UTF-8 on its own: a protocol counts a name's bytes, Lua counts its characters
            bytes.Set("to_utf8", DynValue.NewCallback((c, a) =>
            {
                var b = Utf8Arg(m, a, 0, "ffxu.bytes.to_utf8");
                return DynValue.NewString(ModBytes.ToText(b, 0, b.Length));
            }, "to_utf8"));
            bytes.Set("from_utf8", DynValue.NewCallback((c, a) =>
                ModBytes.TryDecodeUtf8(ModBytes.ToArray(ByteArg(m, a, 0, "ffxu.bytes.from_utf8")), out string text)
                    ? DynValue.NewString(text)
                    : Refused("not valid UTF-8"), "from_utf8"));
        }

        /// <summary><c>nil, why</c>: the input (a peer's data, most often) is refused; the mod runs on.</summary>
        private static DynValue Refused(string why) => DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));

        /// <summary>A text argument as UTF-8 bytes, at most 1 MiB of them.</summary>
        private static byte[] Utf8Arg(Mod m, CallbackArguments a, int i, string what)
        {
            string s = a.AsType(i, what, DataType.String).String;
            ChargeBytes(m, s.Length);
            var b = ModBytes.EncodeUtf8(s);
            if (b.Length > ModBytes.MaxBytes) throw new ScriptRuntimeException(what + ": the text is over 1 MiB");
            return b;
        }

        private static ByteObject<ByteWriter> WriterMethods(Mod m)
        {
            var w = new ByteObject<ByteWriter>("writer");
            // every put gives the writer back (its own value, a[0]), so calls chain
            DynValue Put(CallbackArguments a, bool done) =>
                done ? a[0] : throw new ScriptRuntimeException("writer: the message would be over 1 MiB");
            void Whole(string name, int size, double min, double max)
            {
                string what = "writer:" + name;
                w.Add(name, (self, a) =>
                {
                    m.Budget.Charge(2);
                    return Put(a, self.Put((ulong)(long)WholeArg(a, 1, what, min, max), size));
                });
            }
            Whole("u8", 1, 0, byte.MaxValue);
            Whole("u16", 2, 0, ushort.MaxValue);
            Whole("u32", 4, 0, uint.MaxValue);
            Whole("i8", 1, sbyte.MinValue, sbyte.MaxValue);
            Whole("i16", 2, short.MinValue, short.MaxValue);
            Whole("i32", 4, int.MinValue, int.MaxValue);
            w.Add("u64", (self, a) =>
            {
                m.Budget.Charge(2);
                ulong value;
                // a count kept as a Lua number is welcome while it is exact; a number is never read through its text
                if (a[1].Type == DataType.Number) value = (ulong)WholeArg(a, 1, "writer:u64", 0, MaxExact);
                else if (!ModBytes.TryParseU64(a.AsType(1, "writer:u64", DataType.String).String, out value))
                    throw new ScriptRuntimeException("writer:u64: up to 20 decimal digits, 0 to 18446744073709551615");
                return Put(a, self.Put(value, 8));
            });
            w.Add("f32", (self, a) =>
            {
                m.Budget.Charge(2);
                double d = a.AsType(1, "writer:f32", DataType.Number).Number;
                float f = (float)d;
                if (float.IsInfinity(f) && !double.IsInfinity(d))
                    throw new ScriptRuntimeException(string.Format(CultureInfo.InvariantCulture, "writer:f32: {0:R} is too large for 4 bytes", d));
                return Put(a, self.Put((uint)BitConverter.SingleToInt32Bits(f), 4));
            });
            w.Add("f64", (self, a) =>
            {
                m.Budget.Charge(2);
                return Put(a, self.Put((ulong)BitConverter.DoubleToInt64Bits(a.AsType(1, "writer:f64", DataType.Number).Number), 8));
            });
            w.Add("bytes", (self, a) => Put(a, self.PutText(ByteArg(m, a, 1, "writer:bytes"))));
            w.Add("utf8", (self, a) => Put(a, self.PutArray(Utf8Arg(m, a, 1, "writer:utf8"))));
            w.Add("str16", (self, a) =>
            {
                var b = Utf8Arg(m, a, 1, "writer:str16");
                if (b.Length > ushort.MaxValue) throw new ScriptRuntimeException("writer:str16: the text is over 65535 bytes of UTF-8");
                return Put(a, self.PutPrefixed16(b));
            });
            w.Add("len", (self, a) => { m.Budget.Charge(2); return DynValue.NewNumber(self.Length); });
            w.Add("str", (self, a) => { ChargeBytes(m, self.Length); return DynValue.NewString(self.Text()); });
            return w;
        }

        private static ByteObject<ByteReader> ReaderMethods(Mod m)
        {
            var r = new ByteObject<ByteReader>("reader");
            void Number(string name, int size, Func<ulong, double> value) => r.Add(name, (self, a) =>
            {
                m.Budget.Charge(2);
                return DynValue.NewNumber(value(self.Get(size)));
            });
            Number("u8", 1, v => v);
            Number("u16", 2, v => v);
            Number("u32", 4, v => v);
            Number("i8", 1, v => (sbyte)v);
            Number("i16", 2, v => (short)v);
            Number("i32", 4, v => (int)v);
            Number("f32", 4, v => BitConverter.Int32BitsToSingle((int)v));
            Number("f64", 8, v => BitConverter.Int64BitsToDouble((long)v));
            // text, as w:u64 takes it: "0" when it isn't there
            r.Add("u64", (self, a) =>
            {
                m.Budget.Charge(2);
                return DynValue.NewString(self.Get(8).ToString(CultureInfo.InvariantCulture));
            });
            // no count: the rest
            double Count(ByteReader self, CallbackArguments a, string what)
            {
                var n = a.AsType(1, what, DataType.Number, true);
                double count = n.IsNil() ? self.Left : n.Number;
                ChargeBytes(m, count > 0 && count <= self.Left ? (long)count : 0);
                return count;
            }
            r.Add("bytes", (self, a) => DynValue.NewString(self.Bytes(Count(self, a, "reader:bytes"))));
            r.Add("utf8", (self, a) => DynValue.NewString(self.Utf8(Count(self, a, "reader:utf8"))));
            r.Add("str16", (self, a) => { ChargeBytes(m, self.PrefixedLength); return DynValue.NewString(self.Prefixed16()); });
            r.Add("skip", (self, a) =>
            {
                m.Budget.Charge(2);
                return DynValue.NewBoolean(self.Skip(a.AsType(1, "reader:skip", DataType.Number).Number));
            });
            r.Add("left", (self, a) => { m.Budget.Charge(2); return DynValue.NewNumber(self.Left); });
            r.Add("pos", (self, a) => { m.Budget.Charge(2); return DynValue.NewNumber(self.Position); });
            r.Add("ok", (self, a) => { m.Budget.Charge(2); return DynValue.NewBoolean(self.Ok); });
            return r;
        }

        // ---- ffxu.bytes.deflate, ffxu.bytes.inflate ---------------------------------------------------------------------

        private static void BytesDeflate(Mod m, Table bytes)
        {
            bytes.Set("deflate", DynValue.NewCallback((c, a) =>
            {
                string s = ByteArg(m, a, 0, "ffxu.bytes.deflate");
                var packed = ModDeflate.Deflate(ModBytes.ToArray(s));
                // compressing is slower than looking at a byte: a step for every 4, charged once it is known to be done
                m.Budget.Charge(s.Length >> 2);
                // data that does not compress grows by a few bytes, so 1 MiB of it would pass the byte strings' cap
                if (packed.Length > ModBytes.MaxBytes) throw new ScriptRuntimeException("ffxu.bytes.deflate: the result would be over 1 MiB");
                return DynValue.NewString(ModBytes.ToText(packed, 0, packed.Length));
            }, "deflate"));
            bytes.Set("inflate", DynValue.NewCallback((c, a) =>
            {
                string s = ByteArg(m, a, 0, "ffxu.bytes.inflate");
                int max = (int)WholeArg(a, 1, "ffxu.bytes.inflate: max", 0, ModBytes.MaxBytes);
                var data = ModDeflate.Inflate(ModBytes.ToArray(s), max, out string why, out int written, out int blocks);
                m.Budget.Charge((written >> 2) + blocks); // what it did, for a refused stream too
                return data == null ? Refused(why) : DynValue.NewString(ModBytes.ToText(data, 0, data.Length));
            }, "inflate"));
        }

        // ---- ffxu.bytes.fnv1a, mul32, hex, unhex ------------------------------------------------------------------------

        private static void BytesHashes(Mod m, Table bytes)
        {
            bytes.Set("fnv1a", DynValue.NewCallback((c, a) =>
            {
                string s = ByteArg(m, a, 0, "ffxu.bytes.fnv1a");
                uint seed = a[1].IsNil() ? ModBytes.FnvBasis : (uint)WholeArg(a, 1, "ffxu.bytes.fnv1a: seed", 0, uint.MaxValue);
                return DynValue.NewNumber(ModBytes.Fnv1a(s, seed));
            }, "fnv1a"));
            // a double keeps 53 bits, so a 32-bit product's low bits are lost in Lua; signed values are taken as their bits
            bytes.Set("mul32", DynValue.NewCallback((c, a) =>
            {
                m.Budget.Charge(2);
                long x = (long)WholeArg(a, 0, "ffxu.bytes.mul32", int.MinValue, uint.MaxValue);
                long y = (long)WholeArg(a, 1, "ffxu.bytes.mul32", int.MinValue, uint.MaxValue);
                return DynValue.NewNumber(unchecked((uint)x * (uint)y));
            }, "mul32"));
            bytes.Set("hex", DynValue.NewCallback((c, a) =>
            {
                string s = ByteArg(m, a, 0, "ffxu.bytes.hex");
                if (s.Length > ModBytes.MaxBytes / 2) throw new ScriptRuntimeException("ffxu.bytes.hex: the result would be over 1 MiB");
                ChargeBytes(m, s.Length * 2L);
                return DynValue.NewString(ModBytes.Hex(s));
            }, "hex"));
            bytes.Set("unhex", DynValue.NewCallback((c, a) =>
            {
                string s = a.AsType(0, "ffxu.bytes.unhex", DataType.String).String;
                if (s.Length > ModBytes.MaxBytes) throw new ScriptRuntimeException("ffxu.bytes.unhex: the text is over 1 MiB");
                ChargeBytes(m, s.Length);
                string b = ModBytes.Unhex(s);
                return b == null ? Refused("not pairs of hex digits") : DynValue.NewString(b);
            }, "unhex"));
        }

        // ---- ffxu.json --------------------------------------------------------------------------------------------------

        private static Table Json(Mod m)
        {
            var json = new Table(m.Script);
            Action<int> charge = n => m.Budget.Charge(n);
            json.Set("encode", DynValue.NewCallback((c, a) =>
            {
                m.Budget.Charge(4);
                string text = ModJson.Encode(a[0], charge, out string why);
                if (text == null) return Refused(why);
                m.Budget.Charge(text.Length >> 2);
                return DynValue.NewString(text);
            }, "encode"));
            json.Set("decode", DynValue.NewCallback((c, a) =>
            {
                string text = a.AsType(0, "ffxu.json.decode", DataType.String).String;
                m.Budget.Charge(4 + (Math.Min(text.Length, ModJson.MaxText) >> 2));
                var value = ModJson.Decode(text, m.Script, charge, out string why);
                return why == null ? value : Refused(why);
            }, "decode"));
            json.Set("list", DynValue.NewCallback((c, a) =>
            {
                m.Budget.Charge(4);
                var v = a.AsType(0, "ffxu.json.list", DataType.Table, true);
                var t = v.IsNil() ? new Table(m.Script) : v.Table;
                if (!ModJson.MarkList(t, m.Script)) throw new ScriptRuntimeException("ffxu.json.list: the table has a metatable of its own");
                return DynValue.NewTable(t);
            }, "list"));
            return json;
        }
    }
}
