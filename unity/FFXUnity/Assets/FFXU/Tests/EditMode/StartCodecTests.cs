// FFXU (lane B611, mp-battle-api): the battle Start's codec. The layout is checked with the multiplayer project's own
// vectors, which stay where they are (their repository has no licence): FFXU_MP_VECTORS names the folder, as for the
// native tests. Everything a stranger can get wrong is a refusal with a reason, never an exception.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class StartCodecTests
    {
        private const string FolderVariable = "FFXU_MP_VECTORS";

        /// <summary>The published vectors in <paramref name="folder"/>, or null when none is named. A folder without them is a
        /// wrong setting: that fails, or a run that checked nothing would look like one that did.</summary>
        private static JObject Vectors(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            string path = Path.Combine(folder, "start-vectors.json");
            Assert.That(File.Exists(path), Is.True, FolderVariable + " is set, and its folder has no start-vectors.json");
            return JObject.Parse(File.ReadAllText(path));
        }

        /// <summary>A Start with every field set and a save block that is no player's.</summary>
        internal static BattleStart Sample(byte rules = BattleStart.ParityV1)
        {
            var s = new BattleStart { Battle = 0x00070001, Label = 0x00460005, Flags = BattleStart.Random | BattleStart.Preemptive,
                Rnd = 0x11223344, Rnd2 = 0x55667788, RandFixed = 0x0123, Rules = rules, A = 1, B = 2 };
            for (int i = 0; i < s.Brnd.Length; i++) s.Brnd[i] = 0x01010101u * (uint)(i + 1);
            for (int i = 0; i < 7; i++) s.Seats[i] = i % 2 == 0 ? 7u : 9u;
            s.Save = new byte[BattleStart.SaveSize];
            for (int i = 0; i < s.Save.Length; i++) s.Save[i] = (byte)(i * 7 % 253 * (i / 1000 % 2));
            return s;
        }

        private static byte[] Body(BattleStart s)
        {
            byte[] body = StartCodec.Write(s, out string why);
            Assert.That(body, Is.Not.Null, why);
            return body;
        }

        private static string Refused(byte[] body)
        {
            Assert.That(StartCodec.Read(body, out string why), Is.Null);
            Assert.That(why, Is.Not.Null.And.Not.Empty);
            return why;
        }

        // where the save's two lengths are, and what follows the packed bytes
        private const int RawAt = 292, PackedAt = 296, DataAt = 300, SeatBytes = 31 * 4;
        private static byte[] With(byte[] body, int at, params byte[] bytes) { var b = (byte[])body.Clone(); bytes.CopyTo(b, at); return b; }
        private static byte[] Le(uint v) => new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) };
        /// <summary>The sample with another packed stream and its true length.</summary>
        private static byte[] Packed(byte[] stream, uint raw = BattleStart.SaveSize)
        {
            byte[] body = Body(Sample());
            int old = BitConverter.ToInt32(body, PackedAt);
            return body.Take(RawAt).Concat(Le(raw)).Concat(Le((uint)stream.Length)).Concat(stream).Concat(body.Skip(DataAt + old)).ToArray();
        }

        [Test]
        public void AFolderWithoutTheVectorsFails()
        {
            Assert.That(Vectors(null), Is.Null);
            Assert.That(Vectors(""), Is.Null);
            string empty = Path.Combine(Path.GetTempPath(), "ffxu-b611-" + Guid.NewGuid().ToString("N"));
            Assert.Throws<AssertionException>(() => Vectors(empty));
        }

        [Test]
        public void EveryVectorReadsAndIsWrittenBackByteForByte()
        {
            var root = Vectors(Environment.GetEnvironmentVariable(FolderVariable));
            if (root == null) Assert.Ignore("the published vectors were not checked: set " + FolderVariable + " to the multiplayer project's docs folder");
            var cases = (JArray)root["cases"];
            Assert.That(cases.Count, Is.GreaterThanOrEqualTo(3));
            foreach (var c in cases)
            {
                string name = (string)c["name"];
                byte[] body = ModNetSessionTests.Bytes((string)c["hex"]);
                // the vectors have no save block, so that every port can match them
                var s = StartCodec.Read(body, true, out string why);
                Assert.That(s, Is.Not.Null, name + ": " + why);
                Assert.That((s.Battle, s.Label, s.Flags, s.Rules), Is.EqualTo((0x00070001u, 0x00320001u, BattleStart.Scripted, (byte)(int)c["rules"])), name);
                Assert.That(s.Brnd, Is.EqualTo(Enumerable.Range(1, 68).Select(i => 0x01010101u * (uint)i)), name);
                Assert.That((s.Rnd, s.Rnd2, s.RandFixed), Is.EqualTo((0x11223344u, 0x55667788u, (ushort)0x0123)), name);
                Assert.That(s.Seats, Is.EqualTo(Enumerable.Range(0, 31).Select(i => i == 1 || i == 3 ? 7u : i == 2 ? 9u : 0u)), name);
                Assert.That((s.A, s.B, s.Save.Length, s.FirstStrike), Is.EqualTo(((byte)0, (byte)1, 0, -1)), name);
                Assert.That(StartCodec.Write(s, true, out why), Is.EqualTo(body), name + ": " + why);
                Assert.That(Refused(body), Does.Contain("save block"), name + ": without a save block it starts no battle");
                // each of them cut short anywhere, or with a byte too many
                for (int n = 0; n < body.Length; n++)
                {
                    var cut = StartCodec.Read(body.Take(n).ToArray(), true, out why);
                    // the rules byte is optional, so one byte less can be the older layout: other encounter bytes, no more
                    if (cut != null) Assert.That((n, cut.Rules), Is.EqualTo((426, (byte)0)), name);
                    else Assert.That(why, Is.Not.Empty);
                }
                Assert.That(StartCodec.Read(body.Concat(new byte[2]).ToArray(), true, out _), Is.Null, name);
            }
            foreach (var bit in (JObject)root["rules_bits"])
                Assert.That(typeof(BattleStart).GetField(bit.Key)?.GetRawConstantValue(), Is.EqualTo((byte)(int)bit.Value), bit.Key);
        }

        [Test]
        public void AStartWithItsSaveBlockComesBackWhole()
        {
            foreach (byte rules in new byte[] { 0, 1, 0x41, 0x81, 0xC1, 0x03 })
            {
                var s = Sample(rules);
                byte[] body = Body(s);
                Assert.That(body.Length, Is.LessThan(BattleStart.SaveSize), "packed");
                var t = StartCodec.Read(body, out string why);
                Assert.That(t, Is.Not.Null, why);
                Assert.That(t.Save, Is.EqualTo(s.Save));
                Assert.That((t.Battle, t.Label, t.Flags, t.Rules, t.A, t.B), Is.EqualTo((s.Battle, s.Label, s.Flags, rules, (byte)1, (byte)2)));
                Assert.That(t.Brnd, Is.EqualTo(s.Brnd));
                Assert.That(t.Seats, Is.EqualTo(s.Seats));
            }
        }

        [Test]
        public void TheFirstStrikeIsInTheFlags()
        {
            var s = Sample();
            foreach (var (strike, bit) in new[] { (-1, 0), (1, BattleStart.Preemptive), (2, BattleStart.Ambush) })
            {
                s.FirstStrike = strike;
                Assert.That((s.Flags, s.FirstStrike), Is.EqualTo(((byte)(BattleStart.Random | bit), strike)));
            }
            byte[] body = Body(s);
            Assert.That(Refused(With(body, 9, BattleStart.Preemptive | BattleStart.Ambush)), Does.Contain("first strike"));
        }

        [Test]
        public void TheOptionalBlocksAreReadStrictly()
        {
            var s = Sample(BattleStart.ParityV1 | BattleStart.Pursuers | BattleStart.FullParty);
            s.Flags |= BattleStart.Rally;
            s.Front = new byte[] { 0, 4, 1 };
            s.Late.Add(new BattleStart.LateMember(2, 1, 4));
            s.Chasers.Add(new BattleStart.Pursuer(5, 0x1010, 1));
            s.Extras.Add(new BattleStart.Extra(6, 3, 0));
            s.Scale = 1;
            byte[] body = Body(s);
            var t = StartCodec.Read(body, out string why);
            Assert.That(t, Is.Not.Null, why);
            Assert.That(t.Front, Is.EqualTo(s.Front));
            Assert.That(t.Late, Is.EqualTo(s.Late));
            Assert.That(t.Chasers, Is.EqualTo(s.Chasers));
            Assert.That(t.Extras, Is.EqualTo(s.Extras));
            Assert.That(t.Scale, Is.EqualTo(1));
            // from the end: a b | scale, extra (3), count | pursuer (4), count | rules | late (3), count, front (3)
            int end = body.Length;
            Assert.That(Refused(With(body, end - 3, 2)), Does.Contain("scale"));
            Assert.That(Refused(With(body, end - 7, 4)), Does.Contain("extra"));
            Assert.That(Refused(With(body, end - 6, 7)), Does.Contain("extra"));
            Assert.That(Refused(With(body, end - 5, 6)), Does.Contain("extra"));
            Assert.That(Refused(With(body, end - 12, 8)), Does.Contain("pursuer"));
            Assert.That(Refused(With(body, end - 11, 8)), Does.Contain("pursuer"));
            Assert.That(Refused(With(body, end - 10, 0, 0x12)), Does.Contain("pursuer"));
            Assert.That(Refused(With(body, end - 17, 4)), Does.Contain("late"));
            Assert.That(Refused(With(body, end - 16, 3)), Does.Contain("late"));
            // blocks without what they belong to
            Assert.That(Refused(Rules(BattleStart.Pursuers)), Does.Contain("Rally"));
            Assert.That(Refused(Rules(BattleStart.FullParty)), Does.Contain("Rally"));
            Assert.That(Refused(Rules(BattleStart.RallyCall)), Does.Contain("Rally"));
        }

        /// <summary>The sample's body with another rules byte.</summary>
        private static byte[] Rules(byte rules) { byte[] body = Body(Sample()); return With(body, body.Length - 3, rules); }

        [Test]
        public void ABadRulesByteIsRefused()
        {
            Assert.That(Refused(Rules(0)), Does.Contain("rules"), "left out when 0");
            Assert.That(Refused(Rules(BattleStart.ParityV2)), Does.Contain("rules"), "never without ParityV1");
            Assert.That(Refused(Rules(BattleStart.Pvp | BattleStart.ParityV1)), Does.Contain("opponent block"), "a duel's has one: StartCodecDuelTests");
            Assert.That(StartCodec.Write(Sample(BattleStart.Pvp), out string why), Is.Null);
            Assert.That(why, Does.Contain("duel"));
        }

        [Test]
        public void WrongLengthsAreRefused()
        {
            byte[] body = Body(Sample());
            Assert.That(Refused(null), Is.EqualTo(Refused(new byte[0])));
            Assert.That(Refused(With(body, 0, 2)), Does.Contain("no battle start"));
            Assert.That(Refused(With(body, 5, Le(0))), Does.Contain("label"));
            foreach (uint raw in new uint[] { 0, 1, BattleStart.SaveSize - 1, BattleStart.SaveSize + 1, 0x80000000, uint.MaxValue })
                Assert.That(Refused(With(body, RawAt, Le(raw))), Does.Contain("save block"), raw.ToString());
            foreach (uint packed in new uint[] { 0, 1, 0x7fff, 0x8001, 0x7fffffff, 0x80000000, uint.MaxValue })
                Assert.That(Refused(With(body, PackedAt, Le(packed))), Is.Not.Empty, packed.ToString());
            Assert.That(Refused(body.Concat(new byte[] { 0 }).ToArray()), Is.Not.Empty);
            Assert.That(Refused(new byte[1 << 20]), Does.Contain("no battle start"));
            Assert.That(Refused(With(new byte[1 << 20], 0, 1)), Does.Contain("long"));
        }

        [Test]
        public void APackedBlockIsExactlyOneStreamOfTheBlocksLength()
        {
            byte[] good = ModDeflate.Deflate(Sample().Save);
            Assert.That(StartCodec.Read(Packed(good), out string why), Is.Not.Null, why);
            Assert.That(Refused(Packed(good.Concat(new byte[] { 0 }).ToArray())), Does.Contain("save block"));
            Assert.That(Refused(Packed(good.Take(good.Length - 1).ToArray())), Does.Contain("save block"));
            Assert.That(Refused(Packed(ModDeflate.Deflate(new byte[BattleStart.SaveSize - 1]))), Does.Contain("save block"));
            Assert.That(Refused(Packed(new byte[] { 0xff, 0xff, 0xff })), Does.Contain("save block"));
            // bombs: one that expands to 16 MiB, and empty stored blocks without an end
            byte[] bomb = ModDeflate.Deflate(new byte[1 << 24]);
            Assert.That(bomb.Length, Is.LessThan(0x8000));
            Assert.That(Refused(Packed(bomb)), Does.Contain("save block"));
            var hollow = new byte[0x7ffd];
            for (int i = 0; i + 5 <= hollow.Length; i += 5) { hollow[i + 3] = 0xff; hollow[i + 4] = 0xff; }
            Assert.That(Refused(Packed(hollow)), Does.Contain("save block"));
        }

        [Test]
        public void AnythingElseIsRefusedWithoutAnException()
        {
            var random = new Random(611);
            var bodies = new List<byte[]> { Body(Sample()), Body(Sample(0)) };
            var rally = Sample(BattleStart.ParityV1 | BattleStart.Pursuers | BattleStart.FullParty);
            rally.Flags |= BattleStart.Rally;
            rally.Late.Add(new BattleStart.LateMember(2, 1, 4));
            rally.Extras.Add(new BattleStart.Extra(6, 3, 0));
            bodies.Add(Body(rally));
            int read = 0, refused = 0;
            for (int n = 0; n < 6000; n++)
            {
                byte[] b;
                var from = bodies[n % bodies.Count];
                switch (n / 3 % 4)
                {
                    case 0: // some bytes changed, where the numbers are
                        b = (byte[])from.Clone();
                        for (int k = random.Next(1, 4); k > 0; k--)
                        {
                            int at = random.Next(DataAt + 160);
                            b[at < DataAt ? at : b.Length - (at - DataAt) - 1] = (byte)random.Next(256);
                        }
                        break;
                    case 1: // bytes changed in the packed stream
                        b = (byte[])from.Clone();
                        for (int k = random.Next(1, 4); k > 0; k--) b[random.Next(DataAt, b.Length)] ^= (byte)(1 << random.Next(8));
                        break;
                    case 2: b = from.Take(random.Next(from.Length)).ToArray(); break;
                    default: // noise behind a right first byte
                        b = new byte[random.Next(1, 40000)];
                        random.NextBytes(b);
                        b[0] = 1;
                        break;
                }
                BattleStart s = null;
                string why = null;
                Assert.DoesNotThrow(() => s = StartCodec.Read(b, out why), "round " + n);
                if (s == null) { refused++; Assert.That(why, Is.Not.Null.And.Not.Empty, "round " + n); continue; }
                read++;
                Assert.That(s.Save.Length, Is.EqualTo(BattleStart.SaveSize), "round " + n);
                // what was read is a Start that can be written, and reads the same
                var again = StartCodec.Read(Body(s), out why);
                Assert.That(again != null && again.Save.AsSpan().SequenceEqual(s.Save), Is.True, "round " + n + ": " + why); // (NUnit takes some 20 ms to compare two saves)
            }
            Assert.That(read, Is.GreaterThan(100), "changed seeds and seats are other Starts");
            Assert.That(refused, Is.GreaterThan(2900));
        }
    }
}
