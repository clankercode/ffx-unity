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
        private ModHost _host;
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
            var host = _host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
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

        private static Fiend At(ushort id, float x, float z, byte mood = 1, float facing = 0, uint label = 0x02630009, byte hidden = 0, float y = 0, uint hunter = 0) =>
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
            Assert.That(FakeRelay.Hex(Settled(again.String.Select(c => (byte)c).ToArray())), Is.EqualTo(FakeRelay.Hex(Settled(payload))), what);
            return got.ToScalar().Table;
        }

        /// <summary>Where the facing of a Set's fiend <paramref name="i"/> (from 0) lies.</summary>
        private static int FacingAt(int i) => 4 + 28 * i + 18;

        /// <summary>
        /// A Set whose angles of less than a millionth are 0. The mod turns each facing by a quarter on the way in and back on
        /// the way out, and an angle far smaller than that quarter's last digit does not come out as it went in.
        /// </summary>
        private static byte[] Settled(byte[] payload)
        {
            if (payload.Length < 4 || payload[0] != 1 && payload[0] != 6) return payload;
            var copy = (byte[])payload.Clone();
            for (int i = 0; i < copy[3]; i++)
                if (Math.Abs(BitConverter.ToSingle(copy, FacingAt(i))) < 1e-6f) Array.Clear(copy, FacingAt(i), 4);
            return copy;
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
                Is.EqualTo((258.0, (double)0x02630017, 1.0, -2.0, 0.5, Math.PI / 2)), "0 on the wire is along +z");
            Assert.That((f.Get("mood").Number, f.Get("hunter").Number, f.Get("hidden").Boolean), Is.EqualTo((2.0, 9.0, true)));

            Assert.That(FakeRelay.Hex(Set(0x00DF, null, At(0x0102, 1, 0.5f, 2, 0, 0x02630017, 1, -2, 9))), Is.EqualTo(hex), "the test's own writer");
            for (int n = 0; n <= 32; n++)
            {
                var many = Enumerable.Range(1, n).Select(i => At((ushort)i, i, -i, (byte)(i % 5), i / 8f)).ToArray();
                Assert.That(RoundTrip(lua, Set(7, null, many), n + " fiends").Get("fiends").Table.Length, Is.EqualTo(n));
            }
        }

        /// <summary>
        /// The desktop measures a fiend's facing from +z towards +x, FFXU (and every Pose) from +x towards +z. Both ways through the
        /// codec against bytes written by hand: a Set that is only read back by its own writer cannot tell the two apart.
        /// </summary>
        [Test]
        public void AFacingOnTheWireIsMeasuredFromZTowardsX()
        {
            var lua = Libraries(Ground);
            // one fiend that walks along +x: a quarter turn (3fc90fdb) on the wire
            const string east = "01" + "0700" + "01" + "0100" + "09006302" + "0000c842" + "00000000" + "00000000" + "db0fc93f" + "01" + "00000000" + "00";
            foreach (string hex in new[] { east, "06" + east.Substring(2) + "09000000" })
            {
                var f = RoundTrip(lua, FakeRelay.FromHex(hex), hex).Get("fiends").Table.Get(1).Table;
                Assert.That(f.Get("facing").Number, Is.EqualTo(0).Within(1e-6), "here 0 looks along +x");
            }
            // and what our own fiends say while they run at a player, all the way round
            for (int i = 0; i < 16; i++)
            {
                double dx = Math.Cos(i * Math.PI / 8), dz = Math.Sin(i * Math.PI / 8);
                string N(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                string sent = lua.DoString($"new(floor) players = {{ player(1, {N(200 * dx)}, {N(200 * dz)}) }} f = put(0, 0) go(100, 3) assert(f.mood == Fiends.CHASE and math.abs(f.x) + math.abs(f.z) > 20) tx, tz = players[1].x - f.x, players[1].z - f.z return Fiends.encode{{ kind = 1, room = 7, fiends = field.list }}").String;
                double said = BitConverter.ToSingle(sent.Select(c => (byte)c).ToArray(), FacingAt(0)), right = Math.Atan2(Num(lua, "return tx"), Num(lua, "return tz"));
                Assert.That(Math.Cos(said - right), Is.EqualTo(1).Within(1e-9), $"along ({dx:0.00}, {dz:0.00}) it says {said:0.000}, the desktop {right:0.000}");
            }
        }

        [Test]
        public void ATargetedSetEndsInOnePlayerForAllItsFiends()
        {
            var lua = Libraries();
            // one more u32 than a plain Set of as many: who is chased belongs to the message and not to each fiend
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
                // (a guest's reader opens them without decode()'s look at the length)
                Assert.That(lua.Call(lua.DoString("return require('lib.fiends').open"), DynValue.NewString(FakeRelay.Text(Set(7, null, many)))).Tuple[0].IsNil(), Is.True);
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

        // ---- the fiends' own rules (fiends.field): plain Lua on the test's clock, ground and dice ----------------------

        /// <summary>
        /// A field with even dice (the same ones each run) and a ground that ends at <c>wall</c> units from the middle on
        /// every side. <c>go(ms, times)</c> steps it with <c>players</c> and keeps the touches.
        /// </summary>
        private const string Ground = @"
Fiends = require('lib.fiends')
seed, wall, steps, touches = 1, 1e9, 0, {}
function dice() seed = ffxu.bytes.mul32(seed, 1103515245) + 12345 seed = seed % 0x100000000 return math.floor(seed / 65536) / 65536 end
local function on(x, z) return math.abs(x) <= wall and math.abs(z) <= wall end
floor = {
  nearest = function(x, y, z, most)
    local nx, nz = math.max(-wall, math.min(wall, x)), math.max(-wall, math.min(wall, z))
    if (nx - x) ^ 2 + (nz - z) ^ 2 > most * most then return nil end
    return nx, 5, nz
  end,
  step = function(x, y, z, dx, dz) steps = steps + 1 if on(x + dx, z + dz) then return x + dx, y, z + dz end end,
}
function new(floors)
  field = Fiends.field{ random = dice, floor = floors }
  field:zone(0x263, { { formation = 3, weight = 1 }, { formation = 9, weight = 3 }, { formation = 11, weight = 0 } })
  touches = {}
end
function player(id, x, z, facing, out) return { id = id, x = x, y = 5, z = z, facing = facing or 0, out = out } end
function go(ms, times)
  for _ = 1, times or 1 do
    local touch = field:step(ms, players)
    if touch then touches[#touches + 1] = touch end
  end
end
function put(x, z, facing) return field:add(9, x, 5, z, facing or 0) end
function dist(f, p) return math.sqrt((f.x - p.x) ^ 2 + (f.z - p.z) ^ 2) end
new(floor)
players = { player(1, 0, 0) }
";

        private static double Num(Script lua, string code) => lua.DoString(code).Number;

        [Test]
        public void FiendsAppearInTheirRangeOnWalkableGroundAndNearNobody()
        {
            var lua = Libraries(Ground);
            string got = lua.DoString(@"
wall = 400
players = { player(1, 0, 0), player(2, 250, 50), player(3, -200, -200, 0, true), player(4, 40, 330) }
local n, off, close, out, labels = 0, 0, 1e9, 0, {}
field.max, field.chasing = 1, false
for i = 1, 40000 do
  -- everybody walks to and fro: a fiend comes by the steps taken
  for _, p in ipairs(players) do p.x = p.x + (i % 20 < 10 and 5 or -5) end
  go(100)
  local f = field.list[1]
  if f then
    local ranged = false
    for _, p in ipairs(players) do
      close = math.min(close, dist(f, p))
      if not p.out and dist(f, p) >= 196 and dist(f, p) <= 484 then ranged = true end
    end
    n, off = n + 1, off + (ranged and 0 or 1)
    if math.abs(f.x) > wall or math.abs(f.z) > wall or f.y ~= 5 then out = out + 1 end
    labels[f.label] = (labels[f.label] or 0) + 1
    field:remove(f)
  end
  if n == 400 then break end
end
return n .. ' ' .. off .. ' ' .. tostring(close >= 86) .. ' ' .. out
  .. ' ' .. tostring(labels[0x2630003] > 60 and labels[0x2630009] > 240 and labels[0x263000B] == nil)").String;
            // (they were placed before their first step of up to 4 units)
            Assert.That(got, Is.EqualTo("400 0 true 0 true"));
        }

        [Test]
        public void NobodyWalksNothingComesAndNeverMoreThanTheRoomAllows()
        {
            var lua = Libraries(Ground);
            lua.DoString("go(100, 3000)");
            Assert.That(Num(lua, "return #field.list"), Is.Zero, "a player who stands still meets none");
            lua.DoString("field.max, field.chasing = 3, false for i = 1, 3000 do players[1].x = (i % 40 < 20 and i % 40 or 40 - i % 40) * 5 go(100) end");
            Assert.That(Num(lua, "return #field.list"), Is.EqualTo(3));
            Assert.That(Lua(lua, "field.list[1].id ~= field.list[2].id and field.list[2].id ~= field.list[3].id"), Is.EqualTo("true"));
            lua.DoString("new(floor) field:zone(0x263, {}) for i = 1, 2000 do players[1].x = i % 50 go(100) end");
            Assert.That(Num(lua, "return #field.list"), Is.Zero, "a place without random battles has no fiends");
        }

        [Test]
        public void AFiendWandersSeesChasesAndLosesAtTheProtocolsNumbers()
        {
            var lua = Libraries(Ground);
            // out of sight: it walks at 38 units a second and stands about between
            string wander = lua.DoString(@"
local f = put(241, 0) players[1].x = 0
local most, walked, stood = 0, 0, 0
field.list[1].x, field.list[1].z = 1000, 0 players[1].x = 600
for i = 1, 600 do
  local x, z = f.x, f.z
  players[1].x, players[1].z = f.x - 400, f.z
  go(100)
  local d = math.sqrt((f.x - x) ^ 2 + (f.z - z) ^ 2)
  most = math.max(most, d)
  if d > 0 then walked = walked + 1 if f.mood ~= Fiends.WANDER then return 'mood ' .. f.mood end
  else stood = stood + 1 end
end
return string.format('%.2f %s %s', most, tostring(walked > 200), tostring(stood > 50))").String;
            Assert.That(wander, Is.EqualTo("3.80 true true"));

            string Sees(double at) => lua.DoString($"new(floor) players = {{ player(1, 0, 0) }} f = put({at.ToString(System.Globalization.CultureInfo.InvariantCulture)}, 0) f.pause = 1e9 go(100, 2) return f.mood == Fiends.CHASE and 'chases' or 'does not'").String;
            Assert.That((Sees(239), Sees(241)), Is.EqualTo(("chases", "does not")), "sight 240");

            string chase = lua.DoString("new(floor) players = { player(1, 0, 0) } f = put(200, 0) go(100, 2) local x, z = f.x, f.z go(100, 5) return string.format('%.1f %s', math.sqrt((x - f.x) ^ 2 + (z - f.z) ^ 2), tostring(math.abs(z / x - f.z / f.x) < 1e-6))").String;
            Assert.That(chase, Is.EqualTo("59.0 true"), "118 units a second, straight at them");

            string lose = lua.DoString("players[1].x = f.x - 415 go(100) local a = f.mood players[1].x = f.x - 425 go(100, 2) return a .. ' ' .. tostring(f.mood == Fiends.CHASE)").String;
            Assert.That(lose, Is.EqualTo("2 false"), "it goes on to 420 and no further");

            string quiet = lua.DoString("new(floor) field.chasing = false players = { player(1, 0, 0) } f = put(100, 0) go(100, 20) return f.mood").Number.ToString();
            Assert.That(quiet, Is.Not.EqualTo("2"), "a room without chasing fiends");
        }

        [Test]
        public void AllChaseOnePlayerTheOneNearestToAnyOfThem()
        {
            var lua = Libraries(Ground);
            string got = lua.DoString(@"
players = { player(1, 0, 0), player(2, 300, 0) }
a, b = put(100, 0), put(270, 100)
go(100, 3)
local first = field.target
players[1].out = true
go(100, 3)
return first .. ' ' .. field.target .. ' ' .. a.mood .. ' ' .. b.mood").String;
            Assert.That(got, Is.EqualTo("1 2 2 2"), "1 is 100 from the first fiend, 2 is 104 from the second");
            Assert.That(lua.DoString("players[2].out = true go(100, 3) return tostring(field.target)").String, Is.EqualTo("nil"), "nobody to chase");
        }

        [Test]
        public void AtAWallAFiendTurnsRoundAndWalksOn()
        {
            var lua = Libraries(Ground);
            string got = lua.DoString(@"
wall, field.chasing = 60, false
players = { player(1, 0, 300) }
local f = put(55, 55)
local walked, left, seen = 0, 0, {}
for i = 1, 3000 do
  local x, z = f.x, f.z
  go(100)
  walked = walked + math.abs(f.x - x) + math.abs(f.z - z)
  if math.abs(f.x) > wall or math.abs(f.z) > wall then left = left + 1 end
  seen[(f.x > 0 and 1 or 0) + (f.z > 0 and 2 or 0)] = true
end
return left .. ' ' .. tostring(walked > 3000) .. ' ' .. tostring(seen[0] and seen[1] and seen[2] and seen[3])").String;
            Assert.That(got, Is.EqualTo("0 true true"), "never off the ground, never stuck in its corner");
            // a chase that a wall stops waits there, it does not go through
            string chase = lua.DoString("new(floor) wall = 60 players = { player(1, 200, 0) } f = put(0, 0) go(100, 50) return tostring(f.x <= 60 and f.x > 40) .. ' ' .. f.mood").String;
            Assert.That(chase, Is.EqualTo("true 2"));
        }

        /// <summary>API 68 answers nil for a wall and for no floor at all, as while the player here is in a battle.</summary>
        [Test]
        public void WhileThereIsNoFloorToAskAFiendStandsStillAndDoesNotTurn()
        {
            var lua = Libraries(Ground);
            string got = lua.DoString(@"
local none = false
new{ nearest = function(...) if none then return nil, 'no field room' end return floor.nearest(...) end,
  step = function(...) if none then return nil, 'no field room' end return floor.step(...) end }
players = { player(1, 0, 700), player(2, 4880, 0) }
local chases, walks = put(5100, 0), put(0, 0)
local function watch(f, times)
  local moved, turned = 0, 0
  for _ = 1, times do
    local x, z, facing = f.x, f.z, f.facing
    go(100)
    moved = moved + math.abs(f.x - x) + math.abs(f.z - z)
    if f.facing ~= facing then turned = turned + 1 end
  end
  return moved, turned
end
go(100, 5)
none = true
local moved, turned = watch(walks, 300)
local x = chases.x go(100, 20)
local held = moved .. ' ' .. turned .. ' ' .. walks.mood .. ' ' .. chases.x - x .. ' ' .. chases.mood
none = false
moved = watch(walks, 300)
return held .. ' ' .. tostring(moved > 300) .. ' ' .. tostring(chases.x < x - 100)").String;
            Assert.That(got, Is.EqualTo("0 0 0 0 2 true true"), "it neither moves nor turns, and goes on when there is a floor again");
        }

        [Test]
        public void WithoutTheFloorCallsTheGroundIsFlat()
        {
            var lua = Libraries(Ground);
            string got = lua.DoString(@"
new(nil) players = { player(1, 0, 0) }
for i = 1, 3000 do players[1].x = i % 50 * 4 field.chasing = false go(100) if #field.list > 1 then break end end
local f = field.list[1]
field.chasing = true
local n = #field.list
put(players[1].x + 100, 0)
go(100, 20)
return n .. ' ' .. f.y .. ' ' .. steps .. ' ' .. tostring(#touches > 0)").String;
            Assert.That(got, Is.EqualTo("2 5 0 true"));
        }

        [TestCase(25.9, 0, true)]
        [TestCase(26.1, 0, false)]
        [TestCase(10, 25, false, Description = "on the bridge over it")]
        public void ATouchIsWithin26Units(double x, double higher, bool touched)
        {
            var lua = Libraries(Ground);
            string N(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
            lua.DoString($"field.chasing = false players = {{ player(1, 0, 0) }} players[1].y = 5 - {N(higher)} f = put({N(x)}, 0) f.pause = 1e9 go(100)");
            Assert.That(Num(lua, "return #touches"), Is.EqualTo(touched ? 1 : 0));
            if (touched) Assert.That(Lua(lua, "touches[1].player .. ' ' .. tostring(touches[1].fiend == f)"), Is.EqualTo("1 true"));
        }

        [Test]
        public void WhoComesFromBehindStrikesFirst()
        {
            var lua = Libraries(Ground);
            string Strike(string fiendFacing, string playerFacing, bool chasing) => lua.DoString($@"
new(floor) field.chasing = {(chasing ? "true" : "false")} players = {{ player(1, 0, 0, {playerFacing}) }}
f = put(20, 0, {fiendFacing}) f.pause = 1e9 f.mood = {(chasing ? 2 : 1)} go(100) return tostring(touches[1].strike)").String;
            Assert.That(Strike("0", "0", false), Is.EqualTo("party"), "it looks away from the player");
            Assert.That(Strike("math.pi", "0", false), Is.EqualTo("nil"), "face to face");
            Assert.That(Strike("math.pi / 2", "0", false), Is.EqualTo("nil"), "from its side");
            Assert.That(Strike("math.pi", "math.pi", true), Is.EqualTo("fiends"), "it caught a player who ran away");
            Assert.That(Strike("math.pi", "0", true), Is.EqualTo("nil"));
        }

        [Test]
        public void WhoIsInAMenuOrABattleIsNeitherChasedNorTouched()
        {
            var lua = Libraries(Ground);
            lua.DoString("players = { player(1, 0, 0, 0, true) } f = put(20, 0) go(100, 20)");
            Assert.That(Lua(lua, "#touches .. ' ' .. tostring(field.target)"), Is.EqualTo("0 nil"));
        }

        [Test]
        public void AfterAnOverkillTheFiendsKeepAwayForEightSeconds()
        {
            var lua = Libraries(Ground);
            string got = lua.DoString(@"
players = { player(1, 0, 0) }
local hit, other = put(20, 0), put(60, 0)
field:over(hit, 'won', true)
local n, moods, d = #field.list, {}, 0
for i = 1, 79 do go(100) moods[other.mood] = true if dist(other, players[1]) < d then return 'nearer' end d = dist(other, players[1]) end
local far, early = dist(other, players[1]), #touches
players[1].x = other.x - 100
go(100, 40)
return n .. ' ' .. early .. ' ' .. tostring(far > 300) .. ' ' .. tostring(moods[1] and not moods[0] and not moods[2] and not moods[3]) .. ' ' .. #touches").String;
            Assert.That(got, Does.StartWith("1 0 true true"), "no touch, no chase, away from the player, and shown as wandering");
            Assert.That(Num(lua, "return #touches"), Is.GreaterThan(0), "and after it they come again");
            // a wipe after an overkill, or a room without the rule, changes nothing but the short stop
            foreach (string how in new[] { "field:over(hit, 'lost', true)", "field.pacing = false field:over(hit, 'won', true)", "field:over(hit, 'won', false)" })
                Assert.That(lua.DoString($"new(floor) players = {{ player(1, 0, 0) }} hit, other = put(20, 0), put(60, 0) {how} go(100, 24) local a = #touches .. ' ' .. other.mood go(100, 10) return a .. ' ' .. tostring(#touches > 0)").String,
                    Is.EqualTo("0 3 true"), how);
        }

        [Test]
        public void AfterAFlightTheNextOneComesSoonerAndNearer()
        {
            var lua = Libraries(Ground);
            string Next(string end) => lua.DoString($@"
local walked, away = 0, 0
for round = 1, 30 do
  new(floor) players = {{ player(1, 0, 0) }} field.max, field.chasing = 1, false
  field:over(put(20, 0), {end})
  for i = 1, 3000 do
    players[1].x = players[1].x + 5 go(100)
    if field.list[1] then walked, away = walked + i, away + dist(field.list[1], players[1]) break end
  end
end
return walked / 30 .. ' ' .. away / 30").String;
            double[] Parts(string s) => s.Split(' ').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            double[] won = Parts(Next("'won', false")), fled = Parts(Next("'fled', false")), over = Parts(Next("'won', true"));
            TestContext.Out.WriteLine($"steps walked and distance of the next: won {won[0]:0} {won[1]:0}, fled {fled[0]:0} {fled[1]:0}, overkill {over[0]:0} {over[1]:0}");
            Assert.That(fled[0], Is.LessThan(won[0]));
            Assert.That(fled[1], Is.LessThan(won[1] - 40).And.GreaterThan(196));
            Assert.That(over[0], Is.GreaterThan(won[0]));
            Assert.That(over[1], Is.GreaterThan(won[1] + 40));
        }

        // ---- in a room (fiends.new): the relay's messages in, the mod's own out, and the game's calls made up -----------

        /// <summary>
        /// We (9) in a room of players with the visible fiends' rule on, everybody's pose by hand, and calls of API 61, 63 and
        /// 68 that write down what they were asked.
        /// </summary>
        private const string Bench = Ground + @"
proto, Room = require('lib.proto'), require('lib.room')
function from_json(b) local text = ffxu.bytes.from_utf8(b) return text and ffxu.json.decode(text) end
clock, sent, full, begun, figures, made, labels, markers, off, asked, logs = 1000, {}, false, {}, {}, 0, {}, {}, false, 0, {}
begin_answer, begin_why, enabled, enabled_who, figure_no = true, nil, true, nil, nil
room = Room.new{ decode = from_json, encode = ffxu.json.encode, on = function(e, a) if fiends then fiends:event(e, type(a) == 'table' and a.id or a) end end }
zones = { [7] = { map = 0x263, formations = { { formation = 3, weight = 1, monsters = { 0x1005, 0x1006 } }, { formation = 9, weight = 3, monsters = { 0x1009 } } } } }
poses = {}
local function handle(kept, spec)
  local h = { spec = {}, poses = 0 }
  for k, v in pairs(spec) do h.spec[k] = v end
  function h:pose(p) if h.gone then return false, 'removed' end h.at, h.poses = p, h.poses + 1 return true end
  function h:set(p) if h.gone then return false, 'removed' end for k, v in pairs(p) do h.spec[k] = v end return true end
  function h:remove() h.gone = true kept[h] = nil return true end
  kept[h] = true
  return h
end
api = {
  encounters = {
    enabled = function() if not enabled then return false, enabled_who end if off then return false, 'multiplayer' end return true end,
    set = function(on) asked = asked + 1 if set_no then return false, set_no end off = not on return true end,
    hold = function(on) return true end,
    zone = function(id) return zones[id] end,
  },
  battle_sync = { begin = function(label, strike) begun[#begun + 1] = string.format('%x', label) .. ' ' .. tostring(strike) return begin_answer, begin_why end },
  field = {
    floor_nearest = floor.nearest, floor_step = floor.step,
    figure = function(spec)
      charge(20)
      if figure_no then return nil, figure_no end
      if type(spec.fiend) ~= 'number' then error('fiend must be a number') end
      if not (spec.fiend >= 1 and spec.fiend <= 999 and spec.fiend % 1 == 0) then return nil, 'fiend must be 1 to 999' end
      made = made + 1 return handle(figures, spec) end,
  },
  world = { label = function(spec)
    if not spec.icon and not spec.text:find('%S') then error('a label needs a text or an icon') end
    return handle(labels, spec)
  end },
  map_markers = {
    set = function(id, spec) if markers_no then error(markers_no) end local m = {} for k, v in pairs(spec) do m[k] = v end markers[id] = m return true end,
    remove = function(id) markers[id] = nil return true end,
  },
}
state = { room = { id = 7 }, leader = { x = 0, y = 5, z = 0, yaw = 0 }, scene = { bits = 0 }, enemies = {}, battle_scene = 0 }
function charge() end
function lighten()
  local function costs(n) return function() charge(n) return true end end
  local figure, label = { pose = costs(4), set = costs(4), remove = costs(2) }, { set = costs(8), remove = costs(4) }
  api.field.figure = function() charge(20) return figure end
  api.world.label = function() charge(16) return label end
  api.map_markers.set, api.map_markers.remove = costs(8), costs(4)
  local step, nearest, zone, set, begin = api.field.floor_step, api.field.floor_nearest, api.encounters.zone, api.encounters.set, api.battle_sync.begin
  api.field.floor_step = function(...) charge(100) return step(...) end
  api.field.floor_nearest = function(x, y, z, r) charge(100 + r) return nearest(x, y, z, r) end
  api.encounters.set = function(on) charge(8) return set(on) end
  api.encounters.zone = function(id)
    local z, n = zone(id), 0
    for _, g in ipairs(z and (z.groups or { z }) or {}) do n = n + #g.formations end
    charge(64 + 16 * n)
    return z
  end
end
function send(m) if full then return false, 'rate' end sent[#sent + 1] = m return true end
fiends = Fiends.new{ room = room, send = send, pose = function(id) return poses[id] end, api = api, random = dice, log = function(t) logs[#logs + 1] = t end }
function pose(id, x, z, more)
  local p = { room = 7, x = x, y = 5, z = z, facing = 0, state = 0, caps2 = 0x30, t = clock }
  for k, v in pairs(more or {}) do p[k] = v end
  poses[id] = p
end
function feed(body)
  if body:unicode(1) == 0x89 and body:unicode(6) == 4 then fiends:offer(body:unicode(2), body) else room:take(assert(proto.decode(body))) end
end
function frame(ms) clock = clock + (ms or 16) work = fiends:tick(clock, state) end
function run(ms, by) for _ = 1, math.ceil(ms / (by or 16)) do frame(by) end end
function count(t) local n = 0 for _ in pairs(t) do n = n + 1 end return n end
function shown() local n = 0 for h in pairs(figures) do if h.spec.visible ~= false and h.at then n = n + 1 end end return n end
";

        /// <summary>
        /// Calls that keep nothing and charge the mod what FFXU's own charge it (ModHost.Api37, 60, 62, 63 and 68), for the tests
        /// that count steps: `charge` is the budget's own.
        /// </summary>
        private void ChargeAsFfxuDoes(Script lua) =>
            lua.Globals.Set("charge", DynValue.NewCallback((c, a) => { _mod.Budget.Charge((long)a[0].Number); return DynValue.Nil; }));

        private const string On = "{\"overworld_fiends\":true}";

        private static void Feed(Script lua, params byte[][] bodies)
        {
            foreach (byte[] b in bodies) lua.Call(lua.Globals.Get("feed"), DynValue.NewString(FakeRelay.Text(b)));
        }

        private static byte[] FromHost(byte[] payload, uint host = 7, bool sticky = true, ulong seq = 1) => FakeRelay.Relayed(host, 4, (byte)(sticky ? 1 : 0), seq, payload);

        /// <summary>In a room of <paramref name="host"/>'s (we are 9), where all can show fiends.</summary>
        private Script InARoom(uint host, byte mode = 1, string settings = On, params uint[] others)
        {
            var lua = Libraries(Bench);
            Join(lua, host, mode, settings, others);
            return lua;
        }

        private static void Join(Script lua, uint host, byte mode = 1, string settings = On, params uint[] others)
        {
            var ids = new[] { host, 9u }.Concat(others).Distinct().ToArray();
            Feed(lua, FakeRelay.RoomJoined("BCDF", "Besaid", mode, 8, host, 9, settings, ids.Select(i => new FakeRelay.Member(i, "P" + i)).ToArray()), FakeRelay.ReplayDone(0));
            foreach (uint id in ids) if (id != 9) lua.DoString($"pose({id}, 600, 600)");
            lua.DoString("run(60)");
        }

        /// <summary>What we sent on channel 4 since the last call: the flags, the target and the message.</summary>
        private static List<(int Flags, uint To, Table Message)> Sent(Script lua)
        {
            var list = lua.DoString("local out = {} for i, m in ipairs(sent) do assert(m.type == 'Relay' and m.channel == 4) out[i] = { m.flags, m.target, assert(Fiends.decode(m.payload)) } end sent = {} return out").Table;
            return Enumerable.Range(1, list.Length).Select(i => list.Get(i).Table).Select(t => ((int)t.Get(1).Number, (uint)t.Get(2).Number, t.Get(3).Table)).ToList();
        }

        private static int Kind((int Flags, uint To, Table Message) m) => (int)m.Message.Get("kind").Number;
        private static int Fiends_((int Flags, uint To, Table Message) m) => (int)m.Message.Get("fiends").Table.Length;

        /// <summary>We host, and one fiend stands at (<paramref name="x"/>, 0).</summary>
        private Script Hosting(double x = 150, byte mode = 1, string settings = On, params uint[] others)
        {
            var lua = InARoom(9, mode, settings, others.Length > 0 ? others : new uint[] { 7 });
            lua.DoString($"run(200) f = fiends.field:add(9, {x.ToString(System.Globalization.CultureInfo.InvariantCulture)}, 5, 0, 0)");
            NoFault(lua);
            return lua;
        }

        private static void NoFault(Script lua) => Assert.That(Lua(lua, "fiends.broken"), Is.EqualTo("nil"));

        [Test]
        public void TheHostTellsTheZoneOnceAndTheFiendsTenTimesASecond()
        {
            var lua = InARoom(9, 1, "{\"overworld_fiends\":true,\"chasing_fiends\":false}", 7);
            var first = Sent(lua);
            Assert.That(first.Select(Kind), Is.EquivalentTo(new[] { 1, 4 }));
            Assert.That(first.All(m => m.Flags == 1 && m.To == 0), Is.True, "sticky, to the others");
            var zone = first.Single(m => Kind(m) == 4).Message;
            Assert.That((zone.Get("room").Number, zone.Get("map").Number, zone.Get("formations").Table.Length), Is.EqualTo((7.0, (double)0x263, 2)));

            lua.DoString("fiends.field:add(9, 300, 5, 0, 0)");
            lua.DoString("for i = 1, 300 do state.leader.x = i % 40 frame(10) end");
            var said = Sent(lua);
            Assert.That(said.Count(m => Kind(m) == 1), Is.InRange(26, 31), "3 seconds");
            Assert.That(said.Count(m => Kind(m) == 4), Is.Zero, "the zone is the same");
            var last = said.Last(m => Kind(m) == 1);
            Assert.That(last.Message.Get("room").Number, Is.EqualTo(7));
            var row = last.Message.Get("fiends").Table.Get(1).Table;
            Assert.That(row.Get("label").Number, Is.EqualTo((double)0x2630009));
            // each fiend that comes is announced by its id, once
            lua.DoString("for i = 1, 400 do state.leader.x = i % 40 * 5 frame(50) end");
            said.AddRange(Sent(lua));
            var spawns = said.Where(m => Kind(m) == 3).ToList();
            Assert.That(spawns.Select(m => m.Message.Get("id").Number), Is.EquivalentTo(new[] { 1.0, 2, 3, 4 }));
            Assert.That(spawns.All(m => m.Flags == 0), Is.True);
            NoFault(lua);
        }

        [Test]
        public void AChaseIsToldWithItsTargetEvery300Milliseconds()
        {
            var lua = Hosting(230);
            Sent(lua);
            lua.DoString("run(900, 10)");
            var said = Sent(lua);
            var targeted = said.Where(m => Kind(m) == 6).ToList();
            Assert.That(targeted.Count, Is.InRange(3, 4));
            Assert.That(targeted.All(m => m.Flags == 0 && m.Message.Get("target").Number == 9 && Fiends_(m) == 1), Is.True, "not sticky; we are the one it runs at");
            // it changes hands at once
            lua.DoString("fiends.field:remove(f) f = fiends.field:add(9, 100, 5, 0, 0) state.leader.x = 5000 pose(7, 200, 0) run(200, 10)");
            Assert.That(Sent(lua).Last(m => Kind(m) == 6).Message.Get("target").Number, Is.EqualTo(7));
        }

        [Test]
        public void ATouchStartsOneBattleAndTheNextOnlyAfterIt()
        {
            var lua = Hosting(100);
            lua.DoString("fiends.field:add(3, 120, 5, 0, 0) run(3000)");
            Assert.That(Lua(lua, "table.concat(begun, ',')"), Is.EqualTo("2630009 fiends").Or.EqualTo("2630009 nil"), "one battle, however long it takes to begin");
            // the battle, its results, and back
            lua.DoString("state.scene.bits = 1 run(5000) state.scene.bits = 34 run(3000) fiends:battle_end('won') state.scene.bits = 0 state.leader.x = 400 run(2000)");
            Assert.That(Lua(lua, "#begun .. ' ' .. #fiends.field.list .. ' ' .. fiends.field.list[1].mood"), Is.EqualTo("1 1 3"), "the one that was fought is gone, the other stands still");
            lua.DoString("state.leader.x = fiends.field.list[1].x run(3000)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(2));
            NoFault(lua);
        }

        [Test]
        public void AGuestsTouchIsTheHostsBattleButNotWhereEverybodyFightsAlone()
        {
            var lua = Hosting(100);
            lua.DoString("state.leader.x = -3000 pose(7, 100, 10) run(500)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1));
            Assert.That(Num(lua, "return fiends.touched.player"), Is.EqualTo(7));
            lua = Hosting(100, 4);
            lua.DoString("state.leader.x = -3000 pose(7, 100, 10) run(500)");
            lua.DoString("run(700)");
            Assert.That(Num(lua, "return #begun"), Is.Zero, "a Wander room shares no battle");
            Assert.That(Num(lua, "return #fiends.field.list"), Is.Zero, "who touched it has it for themselves");
            lua.DoString("fiends.field:add(3, 100, 5, 0, 0) pose(7, -900, 0) state.leader.x = 100 run(500)");
            Assert.That(Lua(lua, "#begun .. ' ' .. #fiends.field.list"), Is.EqualTo("1 0"), "our own touch is ours");
        }

        [Test]
        public void InAWanderRoomAGuestHasTheBattleTheyTouchIfItIsOneOfThePlace()
        {
            foreach (var (label, n) in new[] { (0x2630009u, 1), (0x2630020u, 0), (0x1AE0006u, 0), (0u, 0) })
            {
                var lua = InARoom(7, 4);
                Feed(lua, FromHost(Set(7, null, At(1, 20, 0, 1, 0, label, y: 5))));
                lua.DoString("run(200)");
                Assert.That(Num(lua, "return #begun"), Is.EqualTo(n), "label " + label.ToString("x") + ": no host sends us into a battle that is not here");
                for (int i = 0; i < 100; i++) { Feed(lua, FromHost(Set(7, null, At(1, 20, 0, 1, 0, label, y: 5)))); lua.DoString("run(100)"); }
                Assert.That(Num(lua, "return #begun"), Is.EqualTo(n), "once a fiend");
                NoFault(lua);
            }
            var coop = InARoom(7);
            Feed(coop, FromHost(Set(7, null, At(1, 20, 0, y: 5))));
            coop.DoString("run(500)");
            Assert.That(Num(coop, "return #begun"), Is.Zero, "a shared battle is the host's to begin");
        }

        [Test]
        public void ARoundThatHasBegunEndsWithTheBattleThatComes()
        {
            // little work a frame: the round of twelve fiends takes several, and a story battle begins meanwhile
            var lua = Hosting(900);
            lua.DoString("for i = 1, 11 do fiends.field:add(9, 900 + i, 5, 0, 0) end run(400) repeat clock = clock + 16 fiends:tick(clock, state, 1700) until fiends.moving");
            lua.DoString("for _, f in ipairs(fiends.field.list) do f.x = 5 end state.scene.bits = 1 run(3000)");
            Assert.That(Num(lua, "return #begun"), Is.Zero);
            NoFault(lua);
        }

        [Test]
        public void WhoOnlyWatchesTouchesNothing()
        {
            var lua = Libraries(Bench);
            Feed(lua, FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 9, On, new FakeRelay.Member(7, "Host"), new FakeRelay.Member(9, "We", spectator: 1)), FakeRelay.ReplayDone(0));
            lua.DoString("pose(7, 600, 600) run(60)");
            Feed(lua, FromHost(Set(7, null, At(1, 20, 0, y: 5))));
            lua.DoString("run(500)");
            Assert.That(Lua(lua, "shown() .. ' ' .. #begun"), Is.EqualTo("1 0"));
        }

        [Test]
        public void OurOwnBattleInAWanderRoomDoesNotStopTheOthersFiends()
        {
            var lua = Hosting(10, 4);
            lua.DoString("run(100) fiends.field:add(9, 700, 5, 0, 0) pose(7, 550, 0) run(50) x = fiends.field.list[1].x state.scene.bits = 1 run(400)");
            Assert.That(Lua(lua, "#begun .. ' ' .. tostring(fiends.field.list[1].x < x - 20)"), Is.EqualTo("1 true"), "it goes on after the other player");
            lua.DoString("x = fiends.field.list[1].x fiends:battle_end('won') state.scene.bits = 0 run(200)");
            Assert.That(Lua(lua, "tostring(fiends.field.list[1].x < x - 5) .. ' ' .. #begun"), Is.EqualTo("true 1"));
        }

        /// <summary>The same with the floor as API 68 has it: none while we are in a battle.</summary>
        [Test]
        public void TheOthersFiendsStandStillWhileOurBattleTakesTheFloorAway()
        {
            var lua = InARoom(9, 4, On, 7);
            lua.DoString(@"
local step, nearest = floor.step, floor.nearest
local function none() return state.scene.bits % 2 == 1 end
fiends.field.ground = function(...) if none() then return nil, 'no field room' end return step(...) end
fiends.field.nearest = function(...) if none() then return nil, 'no field room' end return nearest(...) end
state.leader.x = 5000 pose(7, 600, 0) f = fiends.field:add(9, 0, 5, 0, 0) fiends.field.max = 0 run(300)
function watch() local moved, turned = 0, 0
  for i = 1, 300 do local x, z, facing = f.x, f.z, f.facing frame(33) moved = moved + math.abs(f.x - x) + math.abs(f.z - z) if f.facing ~= facing then turned = turned + 1 end end
  return moved, turned end");
            Assert.That(lua.DoString("state.scene.bits = 1 local moved, turned = watch() return moved .. ' ' .. turned").String, Is.EqualTo("0 0"));
            Assert.That(lua.DoString("state.scene.bits = 0 return tostring(watch() > 100)").String, Is.EqualTo("true"), "and after it they walk again");
            NoFault(lua);
        }

        // ---- a Wander room with the network between ----------------------------------------------------------------------

        /// <summary>
        /// Two games in one Wander room, the host (7) and a guest (9), each with fiends of its own from lib/fiends.lua. Messages
        /// and poses (15 a second) arrive <c>lag</c> ms after they were sent. A fiend begins <c>start</c> units behind the guest,
        /// who runs away from it at <c>speed</c>. A battle that begins shows in the guest's Pose 300 ms later.
        /// </summary>
        private const string TwoGames = Bench + @"
local function game(joined, x)
  local g = { out = {}, poses = {}, begun = {}, state = { room = { id = 7 }, leader = { x = x, y = 5, z = 0, yaw = 0 }, scene = { bits = 0 }, enemies = {}, battle_scene = 0 } }
  g.room = Room.new{ decode = from_json, encode = ffxu.json.encode, on = function(e, a) if g.fiends then g.fiends:event(e, type(a) == 'table' and a.id or a) end end }
  local figure = { pose = function() end, set = function() end, remove = function() end }
  g.fiends = Fiends.new{ room = g.room, send = function(m) g.out[#g.out + 1] = m return true end, pose = function(id) return g.poses[id] end, random = dice,
    log = function(t) logs[#logs + 1] = t end, api = {
      encounters = { enabled = function() return true end, set = function() return true end, zone = function(id) return zones[id] end },
      battle_sync = { begin = function(label, strike) g.begun[#g.begun + 1], g.at = tostring(strike), g.now return true end },
      field = { floor_nearest = floor.nearest, floor_step = floor.step, figure = function() return figure end } } }
  for _, body in ipairs(joined) do g.room:take(assert(proto.decode(body))) end
  return g
end
local function at(x, facing, state) return { room = 7, x = x, y = 5, z = 0, facing = facing, state = state, caps2 = 0x30 } end
function meet(lag, speed, fps, start)
  local host, guest = game(as_host, 9000), game(as_guest, 0)
  host.poses[9], guest.poses[7] = at(0, math.pi, 0), at(9000, 0, 0)
  local now, wire, next_pose, fiend, gone, seq = 1000, {}, 0, nil, nil, 0
  local function post(what) what.at = now + lag wire[#wire + 1] = what end
  for i = 1, 8 * fps do
    now = now + 1000 / fps
    host.now, guest.now = now, now
    if i == fps then host.fiends.field.max = 0 fiend = host.fiends.field:add(9, start, 5, 0, 0) end
    local me = guest.state
    if guest.at and now - guest.at >= 300 then me.scene.bits = 1
    elseif fiend then me.leader.x, me.leader.yaw = me.leader.x - speed / fps, math.pi end
    if now >= next_pose then next_pose = now + 1000 / 15 post{ pose = at(me.leader.x, math.pi, me.scene.bits) } end
    while wire[1] and wire[1].at <= now do
      local w = table.remove(wire, 1)
      if w.pose then host.poses[9] = w.pose
      else
        seq = seq + 1
        guest.fiends:offer(7, ffxu.bytes.writer():u8(0x89):u32(7):u8(4):u8(w.flags):u64(tostring(seq)):u64(string.format('%d', now)):u32(#w.body):bytes(w.body):str())
      end
    end
    host.fiends:tick(now, host.state)
    for _, m in ipairs(host.out) do post{ body = m.payload, flags = m.flags } end
    host.out = {}
    guest.fiends:tick(now, guest.state)
    assert(not host.fiends.broken and not guest.fiends.broken, host.fiends.broken or guest.fiends.broken)
    if fiend and #host.fiends.field.list == 0 then gone = gone or now end
    if gone and now - gone > 1000 then break end
  end
  return (guest.begun[1] or 'no battle') .. (guest.begun[2] and ' twice' or '') .. (gone and '' or ', and it is still there') .. (#host.begun > 0 and ', and one for the host' or '')
end
";

        [Test]
        public void AFiendThatCatchesARunningGuestStartsTheirBattleWhateverTheDelay([Values(20, 60, 80)] int lag, [Values(37, 63)] int speed)
        {
            var lua = Libraries(TwoGames);
            var members = new[] { new FakeRelay.Member(7, "Host"), new FakeRelay.Member(9, "Guest") };
            foreach (var (name, id) in new[] { ("as_host", 7u), ("as_guest", 9u) })
                lua.Globals.Set(name, DynValue.NewTable(lua, DynValue.NewString(FakeRelay.Text(FakeRelay.RoomJoined("BCDF", "", 4, 8, 7, id, On, members))), DynValue.NewString(FakeRelay.Text(FakeRelay.ReplayDone(0)))));
            var ends = new List<string>();
            foreach (int fps in new[] { 30, 60 })
                for (int i = 0; i < 12; i++)
                    ends.Add(lua.DoString($"return meet({lag}, {speed}, {fps}, {(100 + i * 3.7).ToString(System.Globalization.CultureInfo.InvariantCulture)})").String);
            // caught from behind, once, and then the fiend is gone
            Assert.That(ends.GroupBy(x => x).Select(g => g.Count() + " x " + g.Key), Is.EqualTo(new[] { "24 x fiends" }));
        }

        [Test]
        public void AFiendStaysOnTheGuestItCaughtUntilTheirBattleIsOnOrNeverCame()
        {
            const string count = "return #fiends.field.list";
            var lua = Hosting(100, 4);
            lua.DoString("fiends.field.max, state.leader.x = 0, -3000 pose(7, 90, 0) run(150)");
            lua.DoString("for i = 1, 4 do pose(7, 90 - i * 10, 0) run(100) end");
            Assert.That(Num(lua, count), Is.EqualTo(1), "they may not have heard of it yet");
            Assert.That(Lua(lua, "math.abs(f.x - poses[7].x) <= 12"), Is.EqualTo("true"), "it keeps up with them: " + Lua(lua, "f.x"));
            lua.DoString("pose(7, 50, 0, { state = 1 }) run(150)");
            Assert.That(Lua(lua, "#fiends.field.list .. ' ' .. #begun"), Is.EqualTo("0 0"), "their battle is on, and it is theirs alone");

            lua = Hosting(100, 4);
            lua.DoString("fiends.field.max, state.leader.x = 0, -3000 pose(7, 90, 0) run(900)");
            Assert.That(Num(lua, count), Is.EqualTo(1));
            lua.DoString("run(400)");
            Assert.That(Num(lua, count), Is.Zero, "about a second without a battle");

            // who leaves meanwhile keeps nothing: it goes in its time
            lua = Hosting(100, 4);
            lua.DoString("fiends.field.max, state.leader.x = 0, -3000 pose(7, 90, 0) run(200)");
            Feed(lua, FakeRelay.MemberLeft(7, 0));
            lua.DoString("run(1200)");
            Assert.That(Num(lua, count), Is.Zero);
            NoFault(lua);
        }

        /// <summary>One fiend a battle: it would else be gone for nothing, since a game begins one battle and gives a rest after it.</summary>
        [Test]
        public void NoOtherFiendIsSpentOnAGuestWhoIsCaughtOrJustBackFromABattle()
        {
            var lua = Hosting(100, 4);
            lua.DoString("fiends.field.max, state.leader.x = 0, -3000 other = fiends.field:add(9, 110, 5, 0, 0) f.pause, other.pause = 1e9, 1e9 pose(7, 90, 0) run(500) pose(7, 90, 0, { state = 1 }) run(1000)");
            Assert.That(Num(lua, "return #fiends.field.list"), Is.EqualTo(1), "one of the two had the battle");
            lua.DoString("pose(7, fiends.field.list[1].x, fiends.field.list[1].z, { state = 34 }) run(5000) poses[7].state = 0 run(2300)");
            Assert.That(Lua(lua, "#fiends.field.list .. ' ' .. tostring(fiends.field.target)"), Is.EqualTo("1 nil"), "they rest, as we would");
            lua.DoString("run(1700)");
            Assert.That(Num(lua, "return #fiends.field.list"), Is.Zero, "and then it may");
            NoFault(lua);
        }

        [TestCase(-10, 0, "0", "party", Description = "from behind")]
        [TestCase(0, -10, "math.pi / 2", "nil", Description = "from its side")]
        [TestCase(0, 10, "-math.pi / 2", "nil", Description = "from its other side")]
        [TestCase(10, 0, "math.pi", "nil", Description = "face to face")]
        public void AWanderGuestStrikesFirstOnlyFromBehindTheDesktopsFiend(int x, int z, string yaw, string strike)
        {
            var lua = InARoom(7, 4);
            // it walks along +x, which the desktop writes as a quarter turn
            lua.DoString($"state.leader.x, state.leader.z, state.leader.yaw = {x}, {z}, {yaw}");
            Feed(lua, FromHost(Set(7, null, At(1, 0, 0, 1, (float)(Math.PI / 2), y: 5))));
            lua.DoString("run(200)");
            Assert.That(Lua(lua, "table.concat(begun, ',')"), Is.EqualTo("2630009 " + strike));
        }

        /// <summary>A host numbers its fiends from 1 again whenever it comes into a room of the game.</summary>
        [Test]
        public void AFiendWithTheNumberOfOneThatIsGoneIsAnother()
        {
            var lua = InARoom(7, 4);
            ulong seq = 1;
            void Hear(params Fiend[] all) { Feed(lua, FromHost(Set(7, null, all), seq: seq += 100)); lua.DoString("run(100)"); }
            void Battle() => lua.DoString("state.scene.bits = 1 run(1000) fiends:battle_end('won') state.scene.bits = 0 run(3000)");
            Hear(At(1, 20, 0, y: 5));
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1));
            Battle();
            Hear(At(1, 20, 0, y: 5), At(2, 300, 0, y: 5));
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1), "the same one still: once a fiend");
            Hear(At(2, 300, 0, y: 5));
            Hear(At(1, 20, 0, y: 5));
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(2), "the last Set was without it, so this is a new one");
            Battle();
            // gone and come again while we were in the battle
            lua.DoString("state.scene.bits = 1 run(100)");
            Hear(At(2, 300, 0, y: 5));
            Hear(At(1, 20, 0, y: 5));
            lua.DoString("run(1000) fiends:battle_end('won') state.scene.bits = 0 run(3000)");
            Hear(At(1, 20, 0, y: 5));
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(3));
            Battle();
            // the host walks somewhere else and comes back
            Feed(lua, FromHost(Set(8, null, At(1, 20, 0, y: 5)), seq: seq += 100));
            lua.DoString("run(100)");
            Hear(At(1, 20, 0, y: 5));
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(4));
            NoFault(lua);
        }

        [TestCase("game")]
        [TestCase("player")]
        [TestCase("gear")]
        public void AWanderGuestWithoutRandomBattlesTouchesNoFiend(string who)
        {
            var lua = Libraries(Bench);
            lua.DoString($"enabled, enabled_who = false, '{who}'");
            Join(lua, 7, 4);
            Feed(lua, FromHost(Set(7, null, At(1, 20, 0, y: 5))));
            lua.DoString("run(600)");
            Assert.That(Lua(lua, "shown() .. ' ' .. #begun"), Is.EqualTo("1 0"));
            lua.DoString("enabled = true run(600)");
            Feed(lua, FromHost(Set(7, null, At(1, 20, 0, y: 5)), seq: 900));
            lua.DoString("run(100)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1), "they are back");
            NoFault(lua);
        }

        /// <summary>State 64 of a Pose: the chat is open. They still stand in the field.</summary>
        [TestCase(64, 1)]
        [TestCase(66, 0, Description = "typing in a menu")]
        [TestCase(2, 0)]
        public void WhoTypesIsChasedAndTouchedAllTheSame(int bits, int n)
        {
            var lua = Hosting(230);
            lua.DoString($"fiends.field.max, state.leader.x = 0, -3000 pose(7, 30, 0, {{ state = {bits} }}) run(300)");
            Assert.That(Lua(lua, "fiends.field.target"), Is.EqualTo(n == 1 ? "7" : "nil"));
            lua.DoString("run(3000)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(n));
        }

        [Test]
        public void AFloodOfUpdatesOrSettingsNeitherAsksAllAgainEachFrameNorHidesWhoCannot()
        {
            var lua = InARoom(9, others: new uint[] { 7, 5 });
            lua.DoString("looks, lacking = 0, fiends.lacking function fiends:lacking() looks = looks + 1 return lacking(self) end");
            for (int i = 0; i < 100; i++) { Feed(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(7, "P" + i))); lua.DoString("frame()"); }
            Assert.That(Num(lua, "return looks"), Is.InRange(2, 20), "1.6 seconds");
            string big = "{\"overworld_fiends\":true,\"x\":\"" + new string('x', 4000) + "\"}";
            lua.DoString("poses[5].caps2 = 0");
            for (int i = 0; i < 100; i++) { Feed(lua, FakeRelay.RoomUpdated(1, big)); lua.DoString("frame()"); }
            Assert.That(Lua(lua, "tostring(fiends.on) .. ' ' .. tostring(off)"), Is.EqualTo("false false"));
        }

        [Test]
        public void ABattleThatIsRefusedOrNeverComesDoesNotRepeatEveryFrame()
        {
            var lua = Hosting(10);
            lua.DoString("begin_answer, begin_why = false, 'a menu is open' run(2000)");
            Assert.That(Lua(lua, "#begun .. ' ' .. #logs"), Is.EqualTo("1 1"));
            lua.DoString("run(8000)");
            Assert.That(Num(lua, "return #begun"), Is.InRange(2, 5), "it tries again after a while");
            Assert.That(Num(lua, "return #logs"), Is.EqualTo(1), "and says why once");
            lua = Hosting(10);
            lua.DoString("run(4000)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1));
            lua.DoString("run(12000)");
            Assert.That(Num(lua, "return #begun"), Is.InRange(2, 3), "no battle was seen for it");
        }

        [Test]
        public void TheEndOfABattlePacesTheFiends()
        {
            var lua = Hosting(10);
            lua.DoString("fiends.field:add(9, 60, 5, 0, 0) run(100) state.scene.bits = 1 state.enemies = { { overkill = false }, { overkill = true } } run(1000) state.enemies = {} fiends:battle_end('won') state.scene.bits = 0 run(100)");
            Assert.That(Lua(lua, "fiends.field.list[1].mood .. ' ' .. #begun"), Is.EqualTo("1 1"));
            lua.DoString("run(6000)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1), "an overkill keeps them away");
            Assert.That(Num(lua, "return fiends.field.list[1].x"), Is.GreaterThan(200));
            lua = Hosting(10);
            lua.DoString("run(100) state.scene.bits = 1 run(1000) fiends:battle_end('fled') state.scene.bits = 0 run(100)");
            Assert.That(Lua(lua, "fiends.field.close"), Is.EqualTo("true"));
        }

        [Test]
        public void RandomBattlesAreOffExactlyWhileFiendsWalk()
        {
            var lua = InARoom(9, others: 7);
            string Off() => Lua(lua, "off");
            Assert.That(Off(), Is.EqualTo("true"));
            lua.DoString("run(2000)");
            Assert.That(Num(lua, "return asked"), Is.InRange(1, 3), "not every frame");
            // the player turns "Allow network mods" off: FFXU lets go of the wish by itself, and the fiends go too
            lua.DoString("off, set_no = false, 'network mods are off' run(2500)");
            Assert.That(Lua(lua, "tostring(fiends.on) .. ' ' .. tostring(fiends.field)"), Is.EqualTo("false nil"));
            lua.DoString("set_no = nil run(2500)");
            Assert.That(Off(), Is.EqualTo("true"));
            Feed(lua, FakeRelay.RoomUpdated(1, "{}"));
            lua.DoString("frame()");
            Assert.That(Off(), Is.EqualTo("false"), "the rule was switched off");
            Feed(lua, FakeRelay.RoomUpdated(1, On));
            lua.DoString("run(600)");
            Assert.That(Off(), Is.EqualTo("true"));
            Assert.That(Lua(lua, "fiends.field ~= nil"), Is.EqualTo("true"), "and we run them again");
            Feed(lua, FakeRelay.RoomLeft(0));
            Assert.That(Off(), Is.EqualTo("false"), "we left");
            Join(lua, 9, 1, On, 7);
            Assert.That(Lua(lua, "tostring(off) .. ' ' .. tostring(fiends.field ~= nil)"), Is.EqualTo("true true"), "a room of our own again");
            Feed(lua, FakeRelay.RoomLeft(0));

            Join(lua, 7);
            Assert.That(Off(), Is.EqualTo("true"), "a guest's too");
            lua.DoString("fiends:stop() frame()");
            Assert.That(Off(), Is.EqualTo("false"), "the mod stops");

            // a fault in here ends the fiends, not the mod, and the game has its battles back
            lua = InARoom(9, others: 7);
            lua.DoString("fiends.field.round = function() error('broken') end run(200)");
            Assert.That(Lua(lua, "tostring(off) .. ' ' .. tostring(fiends.broken ~= nil) .. ' ' .. #logs"), Is.EqualTo("false true 1"));
            Assert.That(_mod.Running, Is.True);
            var last = Sent(lua).Last();
            Assert.That((Kind(last), Fiends_(last), last.Flags), Is.EqualTo((1, 0, 1)), "the others' last Set is emptied");
        }

        /// <summary>What raises while the fiends are taken away keeps neither the random battles off nor the other figures there.</summary>
        [TestCase("a marker", "api.map_markers.remove = function() error('raises') end")]
        [TestCase("a figure", "for h in pairs(figures) do local remove = h.remove h.remove = function(x) remove(x) error('raises') end end")]
        [TestCase("all of it", "api.map_markers.remove = function() error('raises') end for h in pairs(figures) do local remove = h.remove h.remove = function(x) remove(x) error('raises') end end")]
        public void RandomBattlesComeBackAlsoWhenTakingTheFiendsAwayRaises(string what, string code)
        {
            foreach (string end in new[] { "the rule", "a fault", "left", "stop" })
            {
                var lua = Hosting(100);
                lua.DoString("fiends.field.chasing = false fiends.field:add(9, 100, 5, 60, 0) fiends.field:add(9, 100, 5, -60, 0) run(200)");
                Assert.That(Lua(lua, "tostring(off) .. ' ' .. count(figures)"), Is.EqualTo("true 3"));
                lua.DoString(code);
                // (what is asked of the game first is what counts: nothing may stand before it)
                lua.DoString("local set = api.encounters.set api.encounters.set = function(on) if on then before = count(figures) end return set(on) end");
                switch (end)
                {
                    case "the rule": Feed(lua, FakeRelay.RoomUpdated(1, "{}")); break;
                    case "a fault": lua.DoString("fiends.field.round = function() error('broken') end"); break;
                    case "left": Feed(lua, FakeRelay.RoomLeft(0)); break;
                    case "stop": lua.DoString("fiends:stop()"); break;
                }
                lua.DoString("run(600)");
                Assert.That(Lua(lua, "tostring(off) .. ' ' .. count(figures) .. ' ' .. fiends.shown .. ' ' .. before"), Is.EqualTo("false 0 0 3"), what + ", " + end);
                Assert.That(_mod.Running, Is.True);
            }
        }

        /// <summary>Also where nothing else asks any more: we are in no room, the mod's part has stopped or it has failed.</summary>
        [TestCase("the rule")]
        [TestCase("a fault")]
        [TestCase("left")]
        [TestCase("stop")]
        public void RandomBattlesAreGivenBackAgainWhenTheFirstCallRaised(string end)
        {
            var lua = Hosting(100);
            lua.DoString("local set, n = api.encounters.set, 0 api.encounters.set = function(on) if on then n = n + 1 if n == 1 then error('raises') end end return set(on) end");
            switch (end)
            {
                case "the rule": Feed(lua, FakeRelay.RoomUpdated(1, "{}")); break;
                case "a fault": lua.DoString("fiends.field.round = function() error('broken') end run(150)"); break;
                case "left": Feed(lua, FakeRelay.RoomLeft(0)); break;
                case "stop": lua.DoString("fiends:stop()"); break;
            }
            lua.DoString("run(50)");
            Assert.That(Lua(lua, "tostring(off) .. ' ' .. count(figures) .. ' ' .. tostring(fiends.on)"), Is.EqualTo("true 0 false"));
            lua.DoString("run(600)");
            Assert.That(Lua(lua, "off"), Is.EqualTo("false"));
            Assert.That(_mod.Running, Is.True);
        }

        [Test]
        public void WhereRandomBattlesCannotBeStoppedNoFiendWalks()
        {
            var lua = Libraries(Bench);
            lua.DoString("set_no = 'network mods are off'");
            Join(lua, 9, 1, On, 7);
            lua.DoString("for i = 1, 500 do state.leader.x = i % 40 * 5 frame(50) end");
            Assert.That(Lua(lua, "tostring(fiends.field) .. ' ' .. #sent .. ' ' .. tostring(asked < 30)"), Is.EqualTo("nil 0 true"));
            lua.DoString("set_no = nil run(3000)");
            Assert.That(Sent(lua).Count, Is.GreaterThan(0));
        }

        [TestCase("game", 0)]
        [TestCase("player", 0)]
        [TestCase("gear", 0)]
        [TestCase("multiplayer", 1)]
        public void WhereTheGameOrThePlayerHasNoRandomBattlesNoFiendComes(string who, int least)
        {
            var lua = Libraries(Bench);
            lua.DoString($"enabled, enabled_who = false, '{who}'");
            Join(lua, 9, 1, On, 7);
            lua.DoString("for i = 1, 500 do state.leader.x = i % 40 * 5 frame(50) end");
            Assert.That(Num(lua, "return #fiends.field.list + #begun"), least == 0 ? Is.Zero : (NUnit.Framework.Constraints.IResolveConstraint)Is.GreaterThan(0));
        }

        [Test]
        public void TheZoneReadsAsApi63HasItAndAsThePlanHadIt()
        {
            var lua = Libraries(Ground);
            string Zone(string z) => lua.DoString("local z = Fiends.zone_of(" + z + ", 7) if not z then return 'none' end local out = { z.map } " +
                "for _, f in ipairs(z.formations) do out[#out + 1] = f.formation .. '/' .. f.weight .. '/' .. tostring(f.monsters and f.monsters[1]) end return table.concat(out, ' ')").String;
            Assert.That(Zone("{ map = 5, formations = { { formation = 3, weight = 2, monsters = { 7 } } } }"), Is.EqualTo("5 3/2/7"));
            // API 63: groups, each with a rate (0: only scripts start its battles); a formation of two groups counts once, by both weights
            Assert.That(Zone("{ room = 7, map = 5, groups = { { rate = 9, level = 'x', formations = { { id = 3, weight = 2, label = 327683 }, { id = 4, weight = 0, label = 327684 } } }, " +
                "{ rate = 0, level = 'x', formations = { { id = 8, weight = 5, label = 327688 } } }, { rate = 3, level = 'x', formations = { { id = 3, weight = 1, label = 327683 }, { id = 5, weight = 1, label = 327685 } } } } }"),
                Is.EqualTo("5 3/3/nil 5/1/nil"));
            Assert.That((Zone("nil"), Zone("{ room = 7, groups = {} }")), Is.EqualTo(("none", "none")), "no random battles here");
            string many = lua.DoString("local fs = {} for i = 1, 40 do fs[i] = { id = i, weight = 200, label = i } end return #Fiends.zone_of({ map = 5, groups = { { rate = 1, formations = fs }, { rate = 1, formations = fs } } }).formations").Number.ToString();
            Assert.That(many, Is.EqualTo("16"), "what a Zone message holds");
            Assert.That(lua.DoString("return Fiends.zone_of({ map = 5, groups = { { rate = 1, formations = { { id = 3, weight = 200 } } }, { rate = 1, formations = { { id = 3, weight = 200 } } } } }).formations[1].weight").Number, Is.EqualTo(255));
        }

        [Test]
        public void AZoneReadsThroughFfxusReadOnlyViews()
        {
            var lua = Libraries(Bench);
            lua.Globals.Set("view", _mod.ReadOnly);
            lua.DoString("local function f(id, w) return view({ id = id, weight = w, label = 0x2630000 + id }, 'a formation') end " +
                "local function g(rate, ...) return view({ rate = rate, level = 'x', formations = view({ ... }, 'formations') }, 'a group') end " +
                "zones[7] = view({ room = 7, map = 0x263, groups = view({ g(5, f(3, 1), f(9, 3)), g(0, f(4, 9)) }, 'groups') }, 'a zone')");
            Join(lua, 9, 1, On, 7);
            lua.DoString("run(200)");
            NoFault(lua);
            Assert.That(Lua(lua, "#fiends.field.formations .. ' ' .. fiends.field.total .. ' ' .. fiends.field.map"), Is.EqualTo("2 4 611"));
        }

        [Test]
        public void AnotherRoomOfTheGameStartsANewFieldAndItsZone()
        {
            var lua = Hosting();
            lua.DoString("run(200) zones[8] = { map = 0x300, formations = { { formation = 1, weight = 1, monsters = { 0x1001 } } } }");
            Assert.That(Num(lua, "return shown()"), Is.EqualTo(1));
            Sent(lua);
            lua.DoString("state.room.id, state.scene.bits = 8, 16 frame()");
            Assert.That(Num(lua, "return count(figures) + count(markers) + count(labels)"), Is.Zero);
            lua.DoString("state.scene.bits = 0 run(200)");
            var said = Sent(lua);
            Assert.That(said.Where(m => Kind(m) == 1).All(m => m.Message.Get("room").Number == 8 && Fiends_(m) == 0), Is.True);
            Assert.That(said.Single(m => Kind(m) == 4).Message.Get("map").Number, Is.EqualTo(0x300));
        }

        // ---- what a guest sees ----------------------------------------------------------------------------------------

        [Test]
        public void AGuestDrawsWhatTheHostSaysWithTheModelOfTheFormation()
        {
            var lua = InARoom(7);
            Feed(lua, FromHost(Set(7, null, At(1, 100, 20, 1, 0.5f, 0x2630009), At(2, 50, -30, 0, 0, 0x2630003), At(3, 60, 0, 4, 0, 0x2630003))));
            lua.DoString("run(100)");
            Assert.That(Num(lua, "return shown()"), Is.EqualTo(2), "the third is gone (mood 4)");
            string all = lua.DoString("local out = {} for h in pairs(figures) do out[#out + 1] = h.spec.kind .. ' ' .. h.spec.fiend .. ' ' .. h.at.room .. ' ' .. h.at.x .. ' ' .. h.at.z .. ' ' .. string.format('%.3f', h.at.facing) .. ' ' .. h.at.t end table.sort(out) return table.concat(out, '\\n')").String;
            Assert.That(all, Is.EqualTo("fiend 5 7 50 -30 1.571 1001\nfiend 9 7 100 20 1.071 1001"), "placed in the relay's time, and turned as a figure is");
            Assert.That(Num(lua, "return count(markers)"), Is.EqualTo(2));
            // the next Set moves them; who is no more in it goes
            Feed(lua, FromHost(Set(7, null, At(1, 110, 20, 1, 0.5f, 0x2630009)), seq: 101));
            lua.DoString("run(100)");
            Assert.That(Lua(lua, "shown() .. ' ' .. made .. ' ' .. count(markers) .. ' ' .. next(figures).at.x"), Is.EqualTo("1 2 1 110"));
            Assert.That(Num(lua, "return #begun + #sent"), Is.Zero, "a guest decides nothing");
            NoFault(lua);
        }

        [Test]
        public void OnlyTheHostIsBelieved()
        {
            var lua = InARoom(7, others: 5);
            Feed(lua, FromHost(Set(7, null, At(1, 10, 0)), 5), FromHost(Set(7, null, At(1, 10, 0)), 9), FromHost(Set(7, null, At(1, 10, 0)), 77));
            lua.DoString("run(300)");
            Assert.That(Num(lua, "return shown()"), Is.Zero);
            // a Set that has one fiend nobody could draw counts for nothing, the last good one stands
            Feed(lua, FromHost(Set(7, null, At(1, 10, 0), At(2, 20, 0))));
            lua.DoString("run(100)");
            Feed(lua, FromHost(Set(7, null, At(1, 10, 0), At(2, float.NaN, 0), At(3, 0, 0))), FromHost(new byte[] { 1, 7 }), FromHost(new byte[0]), FromHost(new byte[] { 2, 9, 9 }));
            lua.DoString("run(300)");
            Assert.That(Num(lua, "return shown()"), Is.EqualTo(2));
            // the new host's Set may come before the message that names them is read
            Feed(lua, FromHost(Set(7, null, At(1, 10, 0), At(2, 20, 0), At(3, 30, 0)), 5));
            lua.DoString("run(100)");
            Feed(lua, FakeRelay.HostChanged(5));
            lua.DoString("run(100)");
            Assert.That(Num(lua, "return shown()"), Is.EqualTo(3));
            NoFault(lua);
        }

        [Test]
        public void OfManyFiendsTheSixteenNearestAreDrawn()
        {
            var lua = InARoom(7);
            // 32 fiends in no order; the near half within 160 units
            var all = Enumerable.Range(1, 32).Select(i => At((ushort)i, (i * 13 % 32 + 1) * 10, 0)).ToArray();
            Feed(lua, FromHost(Set(7, null, all)));
            lua.DoString("run(400)");
            Assert.That(Lua(lua, "shown() .. ' ' .. count(figures) .. ' ' .. (count(markers) <= 16 and 'ok' or count(markers))"), Is.EqualTo("16 16 ok"));
            Assert.That(Num(lua, "local far = 0 for h in pairs(figures) do far = math.max(far, h.at.x) end return far"), Is.EqualTo(160));
            // we walk to the other end: others now, and never more than sixteen on the way
            lua.DoString("most = 0 for i = 1, 40 do state.leader.x = i * 10 pending = true frame() end");
            for (int i = 0; i < 20; i++)
            {
                Feed(lua, FromHost(Set(7, null, all), seq: (ulong)(200 + 100 * i)));
                lua.DoString("for _ = 1, 6 do frame() most = math.max(most, count(figures)) end");
            }
            Assert.That(Lua(lua, "most .. ' ' .. count(figures)"), Is.EqualTo("16 16"));
            Assert.That(Num(lua, "local near = 1e9 for h in pairs(figures) do near = math.min(near, h.at.x) end return near"), Is.EqualTo(170));
        }

        [TestCase("our room changes", "state.room.id = 8")]
        [TestCase("the host's room changes", null)]
        [TestCase("a battle begins", "state.scene.bits = 1")]
        [TestCase("a room loads", "state.scene.bits = 16")]
        [TestCase("the host gives the role up", null)]
        [TestCase("somebody else hosts", null)]
        [TestCase("the rule goes off", null)]
        [TestCase("we leave", null)]
        [TestCase("the mod stops", "fiends:stop()")]
        [TestCase("the host falls silent", "run(6000)")]
        public void EveryFigureGoesWhen(string what, string code)
        {
            var lua = InARoom(7, others: 5);
            Feed(lua, FromHost(Set(7, 9, At(1, 100, 0, 2), At(2, 50, 0), At(3, 60, 0))));
            lua.DoString("run(200)");
            Assert.That(Lua(lua, "shown() .. ' ' .. count(markers)"), Is.EqualTo("3 3"));
            if (code != null) lua.DoString(code);
            switch (what)
            {
                case "the host's room changes": Feed(lua, FromHost(Set(8, null, At(1, 100, 0)))); break;
                case "the host gives the role up": Feed(lua, FromHost(Set(7, null))); break;
                case "somebody else hosts": Feed(lua, FakeRelay.HostChanged(5)); break;
                case "the rule goes off": Feed(lua, FakeRelay.RoomUpdated(1, "{}")); break;
                case "we leave": Feed(lua, FakeRelay.RoomLeft(0)); break;
            }
            lua.DoString("run(150)");
            Assert.That(Lua(lua, "count(figures) .. ' ' .. count(markers) .. ' ' .. count(labels) .. ' ' .. tostring(fiends.target)"), Is.EqualTo("0 0 0 nil"), what);
            NoFault(lua);
        }

        [Test]
        public void AfterABattleTheHostsNextSetBringsThemBack()
        {
            var lua = InARoom(7);
            Feed(lua, FromHost(Set(7, null, At(1, 100, 0))));
            lua.DoString("run(100) state.scene.bits = 1 run(100)");
            Feed(lua, FromHost(Set(7, null, At(1, 100, 0), At(2, 50, 0)), seq: 50));
            lua.DoString("run(100)");
            Assert.That(Num(lua, "return count(figures)"), Is.Zero);
            lua.DoString("state.scene.bits = 0 run(100)");
            Assert.That(Num(lua, "return shown()"), Is.EqualTo(2), "what came during it was kept");
        }

        [Test]
        public void ASetOfTheRoomWeComeToWaitsUntilItIsLoaded()
        {
            var lua = InARoom(7);
            lua.DoString("zones[8] = zones[7] state.scene.bits = 16 run(50)");
            Feed(lua, FromHost(Set(8, null, At(1, 100, 0))));
            lua.DoString("run(100) state.room.id = 8 run(100) state.scene.bits = 0 run(100)");
            Assert.That(Num(lua, "return shown()"), Is.EqualTo(1), "without waiting for the host's next one");
        }

        [Test]
        public void ATargetStandsHalfASecondUnlessTheChaseGoesOn()
        {
            var lua = InARoom(7);
            byte[] chase = Set(7, null, At(1, 100, 0, 2)), rest = Set(7, null, At(1, 100, 0));
            string Target() => Lua(lua, "fiends.target");
            Feed(lua, FromHost(chase));
            lua.DoString("run(100)");
            Assert.That(Target(), Is.EqualTo("nil"), "nobody guesses whom it runs at");
            Feed(lua, FromHost(Set(7, 9, At(1, 100, 0, 2)), sticky: false));
            lua.DoString("run(400)");
            Assert.That(Target(), Is.EqualTo("9"));
            Assert.That(Lua(lua, "next(figures).spec.name"), Is.EqualTo("!"), "it is after us");
            lua.DoString("run(200)");
            Assert.That(Target(), Is.EqualTo("nil"), "500 ms without a word");
            Assert.That(Lua(lua, "next(figures).spec.name"), Is.EqualTo(""));

            // Sets of a chase that goes on hold it; one where nobody chases ends it at once
            Feed(lua, FromHost(Set(7, 9, At(1, 100, 0, 2)), sticky: false));
            for (int i = 0; i < 12; i++) { lua.DoString("run(100)"); Feed(lua, FromHost(chase, seq: (ulong)(100 * i))); }
            lua.DoString("run(50)");
            Assert.That(Target(), Is.EqualTo("9"));
            Feed(lua, FromHost(rest));
            lua.DoString("run(50)");
            Assert.That(Target(), Is.EqualTo("nil"));
            Feed(lua, FromHost(Set(8, 9, At(1, 100, 0, 2)), sticky: false));
            lua.DoString("run(50)");
            Assert.That(Target(), Is.EqualTo("nil"), "a chase in another room of the game");
        }

        [Test]
        public void AHiddenFiendShowsWithin110Units()
        {
            var lua = InARoom(7);
            Feed(lua, FromHost(Set(7, null, At(1, 200, 0, hidden: 1), At(2, 200, 50))));
            lua.DoString("run(100)");
            Assert.That(Lua(lua, "shown() .. ' ' .. count(markers)"), Is.EqualTo("1 1"));
            foreach (var (x, n) in new[] { (89, 1), (91, 2), (150, 2), (89, 1) })
            {
                lua.DoString($"state.leader.x = {x}");
                Feed(lua, FromHost(Set(7, null, At(1, 200, 0, hidden: 1), At(2, 200, 50))));
                lua.DoString("run(100)");
                Assert.That(Lua(lua, "shown() .. ' ' .. count(markers)"), Is.EqualTo(n + " " + n), "from " + (200 - x));
            }
        }

        [Test]
        public void WithoutAModelALabelStandsThereAndABattleTeachesIt()
        {
            var lua = InARoom(7);
            lua.DoString("zones = {}");
            lua.DoString("fiends:stop() fiends:start()");
            Feed(lua, FromHost(Set(7, null, At(1, 100, 0, label: 0x2630020))));
            lua.DoString("run(100)");
            Assert.That(Lua(lua, "count(figures) .. ' ' .. count(labels)"), Is.EqualTo("0 1"));
            lua.DoString("state.scene.bits, state.battle_scene, state.enemies = 1, 0x2630020, { { monster_id = 0x1033 }, { monster_id = 0x1002 } } run(1000) state.scene.bits = 0");
            Feed(lua, FromHost(Set(7, null, At(1, 100, 0, label: 0x2630020))));
            lua.DoString("run(100)");
            Assert.That(Lua(lua, "count(figures) .. ' ' .. count(labels) .. ' ' .. tostring(next(figures) and next(figures).spec.fiend)"), Is.EqualTo("1 0 51"));
            // a model the game does not have
            lua.DoString("figure_no = 'model not supported yet' fiends:stop() fiends:start()");
            Feed(lua, FromHost(Set(7, null, At(1, 100, 0, label: 0x2630020))));
            lua.DoString("run(100)");
            Assert.That(Lua(lua, "count(figures) .. ' ' .. count(labels)"), Is.EqualTo("0 1"));
            NoFault(lua);
        }

        /// <summary>
        /// A monster's id (0x1005) is not its model's number (5), which API 68 takes; an id that names no model is no reason to ask.
        /// </summary>
        [Test]
        public void AMonsterIsShownByItsModelsNumber()
        {
            foreach (var (id, shown) in new[] { ("0x1005", "1 0"), ("5", "1 0"), ("0x13E7", "1 0"), ("0x1000", "0 1"), ("0x13E8", "0 1"), ("0", "0 1") })
            {
                var lua = Libraries(Bench);
                lua.DoString("zones[7].formations[2].monsters = { " + id + " }");
                Join(lua, 7);
                Feed(lua, FromHost(Set(7, null, At(1, 100, 0))));
                lua.DoString("run(200)");
                Assert.That(Lua(lua, "count(figures) .. ' ' .. count(labels)"), Is.EqualTo(shown), id);
                NoFault(lua);
            }
        }

        [Test]
        public void AFullMapAndTheRoomsRuleLeaveTheMarkersOut()
        {
            var lua = InARoom(7);
            lua.DoString("markers_no = 'at most 128 markers'");
            Feed(lua, FromHost(Set(7, null, At(1, 100, 0))));
            lua.DoString("run(200)");
            Assert.That(Num(lua, "return shown()"), Is.EqualTo(1));
            NoFault(lua);
            lua = InARoom(7, 1, "{\"overworld_fiends\":true,\"minimap_fiends\":false}");
            Feed(lua, FromHost(Set(7, null, At(1, 100, 0))));
            lua.DoString("run(200)");
            Assert.That(Lua(lua, "shown() .. ' ' .. count(markers)"), Is.EqualTo("1 0"));
        }

        // ---- who may ---------------------------------------------------------------------------------------------------

        [Test]
        public void TheCapabilitiesAreTheProtocolsBits()
        {
            var lua = Libraries(Bench);
            Assert.That(Lua(lua, "Fiends.CAPS2_FIEND_MASTER .. ' ' .. Fiends.CAPS2_VISIBLE_FIENDS .. ' ' .. Fiends.CAPS2_HUNT"), Is.EqualTo("16 32 48"));
            Assert.That(Lua(lua, "fiends:caps2()"), Is.EqualTo("32"));
            foreach (string gone in new[] { "encounters", "battle_sync" })
                Assert.That(Lua(lua, $"(function() local a = {{}} for k, v in pairs(api) do a[k] = v end a.{gone} = nil return Fiends.new{{ room = room, send = send, pose = function() end, api = a }}:caps2() end)()"), Is.EqualTo("0"), gone);
        }

        [Test]
        public void OneWhoCannotShowFiendsKeepsThemOffForAll()
        {
            var lua = InARoom(9, others: new uint[] { 7, 5 });
            string Now() { lua.DoString("run(600)"); return Lua(lua, "tostring(fiends.on) .. ' ' .. tostring(off)"); }
            Assert.That(Now(), Is.EqualTo("true true"));
            foreach (int caps in new[] { 0, 0x10, 0x5F })
            {
                lua.DoString($"poses[5].caps2 = {caps}");
                Assert.That(Now(), Is.EqualTo("false false"), "caps2 " + caps);
                Assert.That(Lua(lua, "fiends:lacking()[1].name"), Is.EqualTo("P5"));
                lua.DoString("poses[5].caps2 = 0x20");
                Assert.That(Now(), Is.EqualTo("true true"));
            }
            Assert.That(Sent(lua).Count(m => Kind(m) == 1 && Fiends_(m) == 0 && m.Flags == 1), Is.GreaterThanOrEqualTo(3), "and the others' last Set is emptied");
            // who only watches does not count, whatever their game can do
            Feed(lua, FakeRelay.MemberJoined(new FakeRelay.Member(3, "Watcher", spectator: 1)));
            Assert.That(Now(), Is.EqualTo("true true"));
            // a player who has just come has no pose yet: they get a while, and then count as one who cannot
            Feed(lua, FakeRelay.MemberJoined(new FakeRelay.Member(4, "New")));
            Assert.That(Now(), Is.EqualTo("true true"));
            lua.DoString("run(6000)");
            Assert.That(Now(), Is.EqualTo("false false"));
            lua.DoString("pose(4, 0, 900)");
            Assert.That(Now(), Is.EqualTo("true true"));
            lua.DoString("fiends:stop() fiends:start() poses[4] = nil");
            Assert.That(Now(), Is.EqualTo("false false"), "nothing goes on before all have said they can");
        }

        [Test]
        public void WithoutTheGamesCallsNothingHappensAndNothingBreaks()
        {
            var lua = Libraries(Bench);
            lua.DoString("for k in pairs(api) do api[k] = nil end fiends = Fiends.new{ room = room, send = send, pose = function(id) return poses[id] end, api = api }");
            Join(lua, 9, 1, On, 7);
            lua.DoString("run(1000)");
            Feed(lua, FakeRelay.HostChanged(7), FromHost(Set(7, null, At(1, 100, 0))));
            lua.DoString("run(1000)");
            Assert.That(Lua(lua, "tostring(fiends.on) .. ' ' .. #sent .. ' ' .. tostring(fiends.broken)"), Is.EqualTo("false 0 nil"));
            // and by default it asks FFXU itself, which has them since API 61, 63 and 68
            Assert.That(Lua(lua, "Fiends.new{ room = room, send = send, pose = function() end }:caps2()"), Is.EqualTo("32"));
        }

        // ---- another host -----------------------------------------------------------------------------------------------

        [Test]
        public void WhoHostsNoMoreSendsOneEmptyStickySet()
        {
            var lua = Hosting();
            lua.DoString("run(200)");
            Sent(lua);
            lua.DoString("full = true");
            Feed(lua, FakeRelay.HostChanged(7));
            lua.DoString("run(300) full = false run(300)");
            var said = Sent(lua);
            Assert.That(said.Count, Is.EqualTo(1), "once, when the link takes it");
            Assert.That((Kind(said[0]), Fiends_(said[0]), said[0].Flags, said[0].Message.Get("room").Number), Is.EqualTo((1, 0, 1, 7.0)));
            Assert.That(Lua(lua, "count(figures) .. ' ' .. tostring(off)"), Is.EqualTo("0 true"), "still no random battles: the new host has the fiends");
            Feed(lua, FromHost(Set(7, null, At(1, 100, 0))));
            lua.DoString("run(200)");
            Assert.That(Num(lua, "return shown()"), Is.EqualTo(1));
            // and back: a new field, nothing of the old one
            Feed(lua, FakeRelay.HostChanged(9));
            lua.DoString("run(200)");
            Assert.That(Lua(lua, "count(figures) .. ' ' .. #fiends.field.list"), Is.EqualTo("0 0"));
        }

        [Test]
        public void AHostsZoneIsNeitherKeptNorBelieved()
        {
            var lua = InARoom(7, 4);
            Feed(lua, FromHost(Zone(7, 0x300, (1, 9), (2, 8))));
            Assert.That(Lua(lua, "fiends.inbox[7]"), Is.EqualTo("nil"), "every game reads its own");
            Feed(lua, FromHost(Set(7, null, At(1, 20, 0, label: 0x3000001, y: 5))));
            lua.DoString("run(300)");
            Assert.That(Lua(lua, "fiends.shown .. ' ' .. #begun"), Is.EqualTo("1 0"), "no battle of a place we are not in");
            NoFault(lua);
        }

        [Test]
        public void WhileTheHostIsBeingSettledNobodyRunsThemAndNoRandomBattleComes()
        {
            var lua = Hosting(230);
            lua.DoString("room.pending = { epoch = 1, reason = 1 } run(200)");
            Sent(lua);
            lua.DoString("x = f.x run(2000)");
            Assert.That(Lua(lua, "tostring(f.x == x) .. ' ' .. tostring(off) .. ' ' .. #begun"), Is.EqualTo("true true 0"));
            Assert.That(Sent(lua).Count(m => Fiends_(m) == 0), Is.Zero, "we may keep the role");
            lua.DoString("room.pending = nil run(300)");
            Assert.That(Lua(lua, "f.x < x"), Is.EqualTo("true"));
            // nobody took the role: everybody has their own battles again
            lua.DoString("room.host, room.pending = 0, { epoch = 2, reason = 6 } run(600)");
            Assert.That(Lua(lua, "off"), Is.EqualTo("false"));
        }

        // ---- Hunt (lib/hunt.lua) ----------------------------------------------------------------------------------------

        /// <summary>The bench in a Hunt room: the hunt ticks before the fiends, as main.lua is to do it.</summary>
        private const string HuntBench = Bench + @"
Hunt = require('lib.hunt')
pins = {}
fiends = Fiends.new{ room = room, send = send, pose = function(id) return poses[id] end, own = function() return 0x30 end, api = api, random = dice, log = function(t) logs[#logs + 1] = t end }
hunt = Hunt.new{ room = room, send = send, pose = function(id) return poses[id] end, fiends = fiends, pin = function(id) pins[#pins + 1] = id end, log = function(t) logs[#logs + 1] = t end }
room.on = function(e, a) local id = type(a) == 'table' and a.id or a hunt:event(e, id) fiends:event(e, id) end
function frame(ms) clock = clock + (ms or 16) work = hunt:tick(clock, state) + fiends:tick(clock, state) end
function body() for h in pairs(figures) do if h.spec.name ~= '' and h.spec.name ~= '!' then return h end end end
function hunter() return body() and body().spec.visible ~= false and body().spec.name .. ' ' .. body().spec.fiend or 'unseen' end
";

        /// <summary>A Hunt of <paramref name="host"/>'s with us (9) and the others; everybody stands far apart, and no fiend walks.</summary>
        private Script Hunting(uint host, string settings = "{}", params FakeRelay.Member[] others)
        {
            var lua = Libraries(HuntBench);
            var members = new[] { new FakeRelay.Member(host, "P" + host) }.Concat(host == 9 ? new FakeRelay.Member[0] : new[] { new FakeRelay.Member(9, "P9") }).Concat(others).ToArray();
            Feed(lua, FakeRelay.RoomJoined("BCDF", "Hunt", 3, 8, host, 9, settings, members), FakeRelay.ReplayDone(0));
            foreach (var m in members) if (m.Id != 9) lua.DoString($"pose({m.Id}, {m.Id * 200}, 900)");
            lua.DoString("run(200)");
            Assert.That(Lua(lua, "tostring(fiends.on) .. ' ' .. tostring(fiends.broken) .. ' ' .. tostring(hunt.broken)"), Is.EqualTo("true nil nil"));
            return lua;
        }

        private static FakeRelay.Member Who(uint id, byte role = 0, byte spectator = 0) =>
            new FakeRelay.Member(id, "P" + id, spectator: spectator) { Role = role };

        private static string Hunter(Script lua) => Lua(lua, "hunt.hunter");

        [Test]
        public void TheHunterIsWhoWantsToBeElseThePinElseTheFirstWhoDoesNotHost()
        {
            string Of(uint host, string settings, params FakeRelay.Member[] others) => Hunter(Hunting(host, settings, others));
            Assert.That(Of(9, "{}", Who(7), Who(5)), Is.EqualTo("7"), "the first who is not the host");
            Assert.That(Of(7, "{}", Who(5)), Is.EqualTo("9"), "we are");
            Assert.That(Of(9, "{}", Who(3, spectator: 1), Who(5)), Is.EqualTo("5"), "who watches hunts nobody");
            Assert.That(Of(9, "{\"fiend_master\":5}", Who(7), Who(5)), Is.EqualTo("5"), "the room's pin");
            Assert.That(Of(9, "{\"fiend_master\":77}", Who(7), Who(5)), Is.EqualTo("7"), "a pin of somebody who left");
            Assert.That(Of(9, "{\"fiend_master\":3}", Who(3, spectator: 1), Who(5)), Is.EqualTo("5"), "or who only watches now");
            Assert.That(Of(9, "{\"fiend_master\":5}", Who(7), Who(5), Who(4, 1), Who(6, 1)), Is.EqualTo("4"), "who asks for it comes first");
            Assert.That(Of(9, "{\"fiend_master\":9}", Who(7), Who(5)), Is.EqualTo("7"), "a pin on the host counts for nothing");
            Assert.That(Of(7, "{\"fiend_master\":7}", Who(5)), Is.EqualTo("9"), "whoever hosts");
            Assert.That(Of(7, "{\"fiend_master\":7}", Who(5, 1)), Is.EqualTo("5"));
            Assert.That(Of(9, "{}"), Is.EqualTo("nil"), "nobody to hunt");
        }

        [Test]
        public void TheHostPinsTheHunterSoThatANewHostChangesNothing()
        {
            var lua = Hunting(9, "{}", Who(7), Who(5));
            lua.DoString("run(3000)");
            Assert.That(Lua(lua, "pins[1] .. ' ' .. tostring(#pins < 4)"), Is.EqualTo("7 true"));
            Feed(lua, FakeRelay.RoomUpdated(3, "{\"fiend_master\":7}"));
            lua.DoString("run(600) pins = {} run(5000)");
            Assert.That(Num(lua, "return #pins"), Is.Zero);
            Feed(lua, FakeRelay.HostChanged(5));
            lua.DoString("run(5000)");
            Assert.That(Lua(lua, "hunt.hunter .. ' ' .. #pins"), Is.EqualTo("7 0"));
            Feed(lua, FakeRelay.HostChanged(7));
            lua.DoString("run(5000)");
            Assert.That(Lua(lua, "hunt.hunter .. ' ' .. #pins"), Is.EqualTo("9 0"), "the hunter hosts now: somebody else hunts, and that is not ours to write");
        }

        [Test]
        public void AHostWhoIsPinnedPinsSomebodyElseAndNeverThemselves()
        {
            var lua = Hunting(9, "{\"fiend_master\":9}", Who(7), Who(5));
            lua.DoString("run(1000)");
            Assert.That(Lua(lua, "hunt.hunter .. ' ' .. pins[1]"), Is.EqualTo("7 7"));
            // the host hunts because it wants to: that pin nobody would read, and it would be written for ever
            Feed(lua, FakeRelay.MemberUpdated(Who(9, 1)));
            lua.DoString("run(100) pins = {} run(8000)");
            Assert.That(Lua(lua, "hunt.hunter .. ' ' .. #pins"), Is.EqualTo("9 0"));
        }

        [TestCase("game")]
        [TestCase("player")]
        [TestCase("gear")]
        public void WhereThereAreNoRandomBattlesTheHunterCatchesNobody(string who)
        {
            var lua = Hunting(9, "{}", Who(7));
            lua.DoString($"enabled, enabled_who = false, '{who}' run(600) pose(7, 10, 0) run(1000)");
            Assert.That(Num(lua, "return #begun"), Is.Zero);
            lua.DoString("enabled = true run(700)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1), "they are back");
        }

        [Test]
        public void AHuntThatCannotTakeItsFigureAwayEndsAllTheSame()
        {
            var lua = Hunting(9, "{}", Who(7));
            lua.DoString("pose(7, 200, 0) run(200) local h = body() local remove = h.remove h.remove = function(x) remove(x) error('raises') end");
            Feed(lua, FakeRelay.RoomLeft(0));
            Assert.That(Lua(lua, "count(figures) .. ' ' .. tostring(hunt.hunter) .. ' ' .. tostring(fiends.hunter) .. ' ' .. fiends.reserved .. ' ' .. tostring(off)"), Is.EqualTo("0 nil nil 0 false"));
        }

        [Test]
        public void TheHuntArmsOnlyWhenTheHunterStood120FromEveryPrey()
        {
            var lua = Hunting(9, "{}", Who(7), Who(5));
            string Armed() { lua.DoString("run(100)"); return Lua(lua, "hunt.armed"); }
            lua = Libraries(HuntBench);
            Feed(lua, FakeRelay.RoomJoined("BCDF", "Hunt", 3, 8, 9, 9, "{}", Who(9), Who(7), Who(5)), FakeRelay.ReplayDone(0));
            lua.DoString("pose(7, 10, 0) pose(5, 300, 0) run(2000)");
            Assert.That(Lua(lua, "tostring(hunt.armed) .. ' ' .. #begun"), Is.EqualTo("false 0"), "arriving together is no catch");
            lua.DoString("pose(7, 119, 0)");
            Assert.That(Armed(), Is.EqualTo("false"));
            lua.DoString("pose(7, 200, 0)");
            Assert.That(Armed(), Is.EqualTo("false"), "100 from the other one");
            lua.DoString("pose(7, -121, 0)");
            Assert.That(Armed(), Is.EqualTo("true"));
            lua.DoString("pose(7, 60, 0)");
            Assert.That(Armed(), Is.EqualTo("true"), "once it is on, coming nearer does not end it");
            lua.DoString("pose(7, 27, 0) run(200)");
            Assert.That(Num(lua, "return #begun"), Is.Zero);
            lua.DoString("pose(7, 25, 0) run(200)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1));
        }

        [Test]
        public void ACatchIsOneBattleAndTheNextNeedsADistanceAgain()
        {
            var lua = Hunting(9, "{}", Who(7));
            lua.DoString("pose(7, 10, 0) run(3000)");
            Assert.That(Lua(lua, "#begun .. ' ' .. tostring(hunt.armed)"), Is.EqualTo("1 false"));
            Assert.That(Lua(lua, "begun[1]:match('^263000[39] ') ~= nil"), Is.EqualTo("true"), "of the zone: " + Lua(lua, "begun[1]"));
            lua.DoString("state.scene.bits = 1 run(2000) fiends:battle_end('won') state.scene.bits = 0 run(20000)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1), "still beside each other after it");
            lua.DoString("pose(7, 130, 0) run(100) pose(7, 10, 0) run(100)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(2));
        }

        [Test]
        public void AfterAnOverkillTheHunterCatchesNobodyForEightSeconds()
        {
            var lua = Hunting(9, "{}", Who(7));
            lua.DoString("fiends.field:add(9, 10, 5, 0, 0) run(150)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1), "a fiend touched us");
            lua.DoString("state.scene.bits, state.enemies = 1, { { overkill = true } } run(1000) fiends:battle_end('won') state.scene.bits = 0 pose(7, 300, 0) run(300) pose(7, 5, 0) run(7000)");
            Assert.That(Lua(lua, "#begun .. ' ' .. tostring(hunt.armed)"), Is.EqualTo("1 true"));
            lua.DoString("run(1500)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(2));
        }

        [TestCase("0", "0", "nil", Description = "face to face")]
        [TestCase("math.pi", "0", "party", Description = "the prey ran into the hunter's back")]
        [TestCase("0", "math.pi", "fiends", Description = "caught from behind")]
        [TestCase("math.pi", "math.pi", "nil", Description = "back to back")]
        public void WhoComesFromBehindStrikesFirstInAHuntToo(string hunterTurn, string preyTurn, string strike)
        {
            // the hunter stands at 20: it looks at us at pi, and we look at it at 0
            var lua = Hunting(9, "{}", Who(7));
            lua.DoString($"state.leader.yaw = {preyTurn} pose(7, 20, 0, {{ facing = math.pi + {hunterTurn} }}) run(200)");
            Assert.That(Lua(lua, "begun[1]:match(' (%a+)$')"), Is.EqualTo(strike));
        }

        [Test]
        public void TheHunterCarriesAFormationOfThePlaceToTheHost()
        {
            var lua = Hunting(7, "{\"fiend_master\":9}", Who(5));
            List<(int Flags, uint To, Table Message)> Carried() => Sent(lua).Where(m => Kind(m) == 5).ToList();
            Assert.That(Hunter(lua), Is.EqualTo("9"));
            Carried();
            Assert.That(Lua(lua, "hunt:carry(9)"), Is.EqualTo("true"));
            lua.DoString("run(600)");
            var said = Carried();
            Assert.That(said.Select(m => (m.Flags, m.To, m.Message.Get("formation").Number)), Is.EqualTo(new[] { (0, 7u, 9.0) }), "to the host alone, once");
            foreach (string bad in new[] { "4", "-1", "300", "'3'", "nil", "0/0" })
                Assert.That(lua.DoString($"local ok, why = hunt:carry({bad}) return tostring(ok) .. ' ' .. type(why)").String, Is.EqualTo("false string"), bad);
            // round the zone's table and back to "the zone decides"
            Assert.That(lua.DoString("local out = {} for i = 1, 4 do out[i] = hunt:cycle(1) end out[5] = hunt:cycle(-1) return table.concat(out, ' ')").String, Is.EqualTo("255 3 9 255 9"));
            lua.DoString("hunt:carry(3) run(600)");
            Assert.That(Carried().Last().Message.Get("formation").Number, Is.EqualTo(3));

            // nobody hosts: it is held, never sent to 0, which would be everybody
            lua.DoString("room.host, room.pending = 0, { epoch = 1, reason = 2 } hunt:carry(9) run(600)");
            Assert.That(Carried(), Is.Empty);
            lua.DoString("room.host, room.pending = 5, nil run(800)");
            Assert.That(Carried().Select(m => (m.To, m.Message.Get("formation").Number)), Is.EqualTo(new[] { (5u, 9.0) }), "the new host hears it");
            // a refused send is owed
            lua.DoString("full = true hunt:carry(3) run(600) full = false run(600)");
            Assert.That(Carried().Count, Is.EqualTo(1));
            // another place has other formations
            lua.DoString("zones[8] = { map = 0x300, formations = { { formation = 3, weight = 1, monsters = { 0x1001 } } } } state.room.id = 8 run(800)");
            Assert.That(Lua(lua, "hunt.picked"), Is.EqualTo("255"));
            Assert.That(Carried().Last().Message.Get("formation").Number, Is.EqualTo(255));
            // it is settled that nobody hosts: nothing goes to 0 then either, and the hunt is over
            lua.DoString("room.host = 0 hunt:carry(3) run(2000)");
            Assert.That(Carried(), Is.Empty);
            Assert.That(Hunter(lua), Is.EqualTo("nil"));
        }

        [Test]
        public void OnlyTheHunterMayCarryAndTheHostTakesNothingElse()
        {
            string Fought(uint from, byte[] payload)
            {
                var lua = Hunting(9, "{}", Who(7), Who(5));
                // the zone would never choose it by itself
                lua.DoString("zones[7].formations[2].weight = 0 table.insert(zones[7].formations, { formation = 12, weight = 1, monsters = { 0x1010 } }) zones[7].formations[3].weight = 1 fiends.zone_ms = 0 run(100)");
                lua.DoString("fiends.field.random = function() return 0 end");
                Feed(lua, FakeRelay.Relayed(from, 4, 0, 1, payload));
                lua.DoString("run(200) pose(7, 10, 0) run(200)");
                NoFault(lua);
                return Lua(lua, "begun[1]").Split(' ')[0];
            }
            Assert.That(Fought(7, new byte[] { 5, 12 }), Is.EqualTo("263000c"), "the hunter's pick");
            Assert.That(Fought(5, new byte[] { 5, 12 }), Is.EqualTo("2630003"), "a prey's word counts for nothing");
            foreach (byte none in new byte[] { 0xFF, 13, 0, 200 }) Assert.That(Fought(7, new byte[] { 5, none }), Is.EqualTo("2630003"), "the zone decides: " + none);
            Assert.That(Fought(7, new byte[] { 5, 12, 0 }), Is.EqualTo("2630003"), "no Carry");
        }

        [Test]
        public void TheHostAsTheHunterFightsWithWhatItCarries()
        {
            var lua = Hunting(9, "{}", Who(9, 1), Who(7));
            Feed(lua, FakeRelay.MemberUpdated(Who(9, 1)));
            lua.DoString("run(100)");
            Assert.That(Hunter(lua), Is.EqualTo("9"));
            lua.DoString("hunt:carry(3) run(100) pose(7, 10, 0) run(200)");
            Assert.That(Lua(lua, "begun[1]").Split(' ')[0], Is.EqualTo("2630003"));
            Assert.That(Sent(lua).Count(m => Kind(m) == 5), Is.Zero, "to nobody");
            Assert.That(Lua(lua, "hunter()"), Is.EqualTo("unseen"), "we do not see ourselves as a fiend");
        }

        [Test]
        public void ThePreySeeTheHunterAsAFiendAndTheHunterSeesThePrey()
        {
            var lua = Hunting(7, "{\"fiend_master\":5}", Who(5));
            lua.DoString("pose(5, 100, 0) run(200)");
            Assert.That(Lua(lua, "hunter()"), Is.EqualTo("P5 9"), "the zone's likeliest");
            Assert.That(Lua(lua, "body().spec.kind .. ' ' .. body().at.x .. ' ' .. count(markers)"), Is.EqualTo("fiend 100 0"), "and on no map");
            Assert.That(Lua(lua, "tostring(hunt:hides(5)) .. ' ' .. tostring(hunt:hides(7)) .. ' ' .. tostring(hunt:hides(9))"), Is.EqualTo("true false false"));
            Assert.That(Lua(lua, "tostring(hunt:secret(5)) .. ' ' .. tostring(hunt:secret(7))"), Is.EqualTo("true false"));
            lua.DoString("pose(5, 140, 0, { t = 5000 }) run(50)");
            Assert.That(Lua(lua, "body().at.x .. ' ' .. body().at.t .. ' ' .. made"), Is.EqualTo("140 5000 1"));

            lua = Hunting(7, "{\"fiend_master\":5}", Who(5));
            lua.DoString("figure_no = 'model not supported yet' hunt:stop() hunt:start() pose(5, 100, 0) run(200)");
            Assert.That(Lua(lua, "hunter() .. ' ' .. count(labels) .. ' ' .. next(labels).spec.text"), Is.EqualTo("unseen 1 P5"), "without a model the name stands there");

            lua = Hunting(7, "{}", Who(5));
            lua.DoString("pose(5, 100, 0) run(200)");
            Assert.That(Lua(lua, "count(figures) .. ' ' .. tostring(hunt:hides(5)) .. ' ' .. tostring(hunt:hides(7))"), Is.EqualTo("0 false false"), "we are the hunter");
            Assert.That(Lua(lua, "tostring(hunt:secret(5))"), Is.EqualTo("true"), "but no tag, arrow or place tells us where they are");
            Feed(lua, FakeRelay.RoomUpdated(3, "{\"minimap_prey\":true}"));
            lua.DoString("run(600)");
            Assert.That(Lua(lua, "tostring(hunt:secret(5))"), Is.EqualTo("false"));
        }

        [Test]
        public void AHunterInHidingShowsWithin110Units()
        {
            var lua = Hunting(9, "{\"hidden_fiends\":true}", Who(7));
            foreach (var (x, seen) in new[] { (111, "unseen"), (109, "P7 9"), (115, "unseen"), (100, "P7 9") })
            {
                lua.DoString($"pose(7, {x}, 0) run(100)");
                Assert.That(Lua(lua, "hunter()"), Is.EqualTo(seen), "from " + x);
            }
            Assert.That(Num(lua, "return made"), Is.EqualTo(1), "the same figure all along");
        }

        [Test]
        public void TheFiendsLetTheHunterBeAndShowThemselvesToThem()
        {
            var lua = Hunting(9, "{\"hidden_fiends\":true}", Who(7));
            lua.DoString("fiends.field:add(9, 510, 5, 0, 0) pose(7, 500, 0) state.leader.x = 2000 run(1000)");
            Assert.That(Lua(lua, "#begun .. ' ' .. tostring(fiends.field.target)"), Is.EqualTo("0 nil"));
            lua = Hunting(7, "{\"hidden_fiends\":true}");
            Feed(lua, FromHost(Set(7, null, At(1, 900, 0, hidden: 1), At(2, 800, 0, hidden: 1))));
            lua.DoString("run(100)");
            Assert.That(Num(lua, "return shown()"), Is.EqualTo(2));
        }

        [Test]
        public void TheHuntersFigureIsOneOfTheSixteen()
        {
            var lua = Hunting(7, "{\"fiend_master\":5}", Who(5));
            lua.DoString("pose(5, 400, 0)");
            Feed(lua, FromHost(Set(7, null, Enumerable.Range(1, 32).Select(i => At((ushort)i, i * 10, 0)).ToArray())));
            lua.DoString("top = 0 for i = 1, 60 do frame() top = math.max(top, count(figures)) end");
            Assert.That(Lua(lua, "count(figures) .. ' ' .. top .. ' ' .. hunter()"), Is.EqualTo("16 16 P5 9"));
        }

        [TestCase("our room changes")]
        [TestCase("the hunter's room changes")]
        [TestCase("a battle begins")]
        [TestCase("the hunter leaves")]
        [TestCase("the hunter only watches now")]
        [TestCase("the hunter's link is lost")]
        [TestCase("somebody else hosts")]
        [TestCase("the room's mode changes")]
        [TestCase("a game cannot do it")]
        [TestCase("we leave")]
        [TestCase("the mod stops")]
        public void TheHuntEndsCleanlyWhen(string what)
        {
            var lua = Hunting(9, "{\"fiend_master\":7}", Who(7), Who(5));
            lua.DoString("pose(7, 200, 0) run(200)");
            Assert.That(Lua(lua, "tostring(hunt.armed) .. ' ' .. hunter()"), Is.EqualTo("true P7 9"));
            string left = "unseen false";
            switch (what)
            {
                case "our room changes": lua.DoString("zones[8] = zones[7] state.room.id = 8"); break;
                case "the hunter's room changes": lua.DoString("pose(7, 200, 0, { room = 8 })"); break;
                case "a battle begins": lua.DoString("state.scene.bits = 1"); break;
                case "the hunter leaves": Feed(lua, FakeRelay.MemberLeft(7, 0)); left = "P5 9 false"; break;
                case "the hunter only watches now": Feed(lua, FakeRelay.MemberUpdated(Who(7, spectator: 1))); left = "P5 9 false"; break;
                case "the hunter's link is lost": Feed(lua, FakeRelay.FromHex("93" + "07000000" + "02" + "00000000")); break;
                case "somebody else hosts": Feed(lua, FakeRelay.HostChanged(5)); lua.DoString("pose(7, 20, 0)"); left = "P7 9 false"; break;
                case "the room's mode changes": Feed(lua, FakeRelay.RoomUpdated(4, "{}")); break;
                case "a game cannot do it": lua.DoString("poses[5].caps2 = 0x20 run(600)"); break;
                case "we leave": Feed(lua, FakeRelay.RoomLeft(0)); break;
                case "the mod stops": lua.DoString("hunt:stop() fiends:stop()"); break;
            }
            // (5 stands near: whoever is the hunter now is not armed at once)
            lua.DoString("if poses[5] then pose(5, 30, 0, { caps2 = poses[5].caps2 }) end run(100)");
            Assert.That(Lua(lua, "hunter() .. ' ' .. tostring(hunt.armed)"), Is.EqualTo(left), what);
            lua.DoString("if poses[7] then pose(7, 5, 0, { room = poses[7].room }) end run(1000)");
            Assert.That(Num(lua, "return #begun"), Is.Zero, "no catch without the distance first");
            Assert.That(Lua(lua, "tostring(hunt.broken) .. tostring(fiends.broken)"), Is.EqualTo("nilnil"));
        }

        [Test]
        public void WhoComesThroughADoorBesideTheHunterIsNoCatchYet()
        {
            var lua = Hunting(9, "{\"fiend_master\":7}", Who(7), Who(5));
            lua.DoString("pose(5, 0, 0, { room = 8 }) pose(7, 500, 0) run(200)");
            Assert.That(Lua(lua, "hunt.armed"), Is.EqualTo("true"));
            lua.DoString("pose(5, 510, 0) run(500)");
            Assert.That(Num(lua, "return #begun"), Is.Zero);
            lua.DoString("pose(5, 630, 0) run(100) pose(5, 510, 0) run(100)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(1));
        }

        [TestCase("in a menu", "{ state = 2 }", 0)]
        [TestCase("in a menu and typing", "{ state = 66 }", 0)]
        [TestCase("typing beside us", "{ state = 64 }", 1)]
        [TestCase("on a bridge over us", "{ y = 40 }", 0)]
        [TestCase("in another room", "{ room = 8 }", 0)]
        [TestCase("beside us", "{}", 1)]
        public void AHunterCatchesNobody(string where, string pose, int n)
        {
            var lua = Hunting(9, "{}", Who(7));
            lua.DoString($"pose(7, 5, 0, {pose}) run(500)");
            Assert.That(Num(lua, "return #begun"), Is.EqualTo(n), where);
        }

        [Test]
        public void APreyWhoTypesIsCaughtAllTheSame()
        {
            // (we host; 7 hunts and 5 is the prey)
            var lua = Hunting(9, "{}", Who(7), Who(5));
            lua.DoString("run(100) pose(5, 510, 0, { state = 64 }) pose(7, 500, 0) run(300)");
            Assert.That(Lua(lua, "#begun .. ' ' .. tostring(fiends.touched and fiends.touched.player)"), Is.EqualTo("1 5"));
        }

        [Test]
        public void OnlyTheHostStartsTheBattle()
        {
            var lua = Hunting(7, "{}", Who(5));
            lua.DoString("run(100) pose(5, 10, 0) run(1000)");
            Assert.That(Lua(lua, "#begun .. ' ' .. tostring(hunt.armed)"), Is.EqualTo("0 true"), "we are the hunter, and it is the host's to say");
            lua = Hunting(9, "{}", Who(7));
            lua.DoString("room.pending = { epoch = 1, reason = 1 } pose(7, 10, 0) run(1000)");
            Assert.That(Num(lua, "return #begun"), Is.Zero, "nobody decides while the host is being settled");
        }

        [Test]
        public void AHunterWithABlankNameEndsNothing()
        {
            var lua = Libraries(HuntBench);
            Feed(lua, FakeRelay.RoomJoined("BCDF", "Hunt", 3, 8, 9, 9, "{}", new FakeRelay.Member(9, "P9"), new FakeRelay.Member(7, " \t ")), FakeRelay.ReplayDone(0));
            lua.DoString("figure_no = 'no model' pose(7, 200, 0) run(300)");
            Assert.That(Lua(lua, "tostring(hunt.broken) .. ' ' .. count(labels)"), Is.EqualTo("nil 1"));
        }

        [Test]
        public void AFaultInTheHuntEndsItAndNotTheMod()
        {
            var lua = Hunting(9, "{}", Who(7));
            lua.DoString("pose(7, 100, 0) run(100) poses[7] = setmetatable({}, { __index = function() error('broken') end }) run(500)");
            Assert.That(_mod.Running, Is.True);
            Assert.That(Lua(lua, "tostring(hunt.broken ~= nil) .. ' ' .. hunter() .. ' ' .. tostring(fiends.hunter)"), Is.EqualTo("true unseen nil"));
        }

        // ---- what a frame takes ----------------------------------------------------------------------------------------

        /// <summary>The bench with its tick in the mod's frame handler, so that a frame's steps are counted as a player's are.</summary>
        private const string Counted = Bench + @"
lighten()
most = nil
ffxu.on('frame', function() fiends:tick(clock, state, most) end)
";

        /// <summary>One frame of the mod's; its steps.</summary>
        private long Steps(ModHost host, Script lua, int ms = 16)
        {
            lua.DoString("clock = clock + " + ms);
            host.BeginFrame();
            host.Fire(ModEvent.Frame, 0.016);
            Assert.That(_mod.Running, Is.True, _mod.Error);
            return _mod.Budget.Steps;
        }

        /// <summary>The largest things done at once: 4 KiB of settings, and a zone of more formations than any room has.</summary>
        [Test]
        public void TheLongestSettingsAndAnEndlessZoneAreCountedAndStayFarUnderTheBudget()
        {
            var lua = Libraries(Counted);
            ChargeAsFfxuDoes(lua);
            lua.DoString("local z = { room = 7, map = 5, groups = {} } for g = 1, 8 do z.groups[g] = { rate = 1, formations = {} } for i = 1, 16 do z.groups[g].formations[i] = { id = g * 16 + i, weight = 1, label = 1 } end end zones[7] = z");
            string ones = "{\"overworld_fiends\":true,\"max_fiends\":7,\"a\":[";
            ones += string.Concat(Enumerable.Repeat("1,", (4096 - ones.Length - 3) / 2)) + "1]}";
            Feed(lua, FakeRelay.RoomJoined("BCDF", "Besaid", 1, 8, 9, 9, ones, Enumerable.Range(0, 16).Select(i => new FakeRelay.Member(i == 0 ? 9u : (uint)i, "P" + i, spectator: (byte)(i > 7 ? 1 : 0))).ToArray()), FakeRelay.ReplayDone(0));
            lua.DoString("for i = 1, 15 do if i ~= 9 then pose(i, 600, 600) end end");
            long most = 0;
            for (int i = 0; i < 40; i++)
            {
                long steps = Steps(_host, lua);
                most = Math.Max(most, steps);
                Assert.That(steps, Is.LessThanOrEqualTo((long)Num(lua, "return fiends.work")));
            }
            NoFault(lua);
            Assert.That(Lua(lua, "fiends.field.max .. ' ' .. #fiends.field.formations"), Is.EqualTo("7 16"));
            // (FFXU charges a zone by all its formations, 128 here where a room has some dozen: that is counted once it is known)
            Assert.That(most, Is.LessThan(MostInAFlood));
            TestContext.Out.WriteLine("most " + most + " steps of " + Num(lua, "return Fiends.WORK"));
        }

        /// <summary>
        /// The work a tick says it did is at least the steps it took, whatever happens in the room, and it stays within what
        /// its caller gave it: main.lua fills a frame by these counts.
        /// </summary>
        [Test]
        public void EveryTickCountsAtLeastTheStepsItTakes([Values(1, 2, 3, 4)] int seed)
        {
            var lua = Libraries(Counted);
            ChargeAsFfxuDoes(lua);
            var random = new System.Random(seed);
            uint host = seed % 2 == 0 ? 9u : 7u;
            // (no floor in a battle, as API 68 has it)
            lua.DoString("for _, name in ipairs{ 'floor_step', 'floor_nearest' } do local ask = api.field[name] api.field[name] = function(x, y, z, a, b) if state.scene.bits == 1 then charge(105) return nil, 'no field room' end return ask(x, y, z, a, b) end end");
            Join(lua, host, (byte)((seed - 1) % 4 > 1 ? 4 : 1), "{\"overworld_fiends\":true,\"max_fiends\":12}", 2, 3, 4, 5, 6, 8);
            // (the players walk beyond it: fiends that go after them try every way round)
            lua.DoString("wall = 150");
            double close = double.MaxValue;
            string worst = "", what;
            long top = 0;
            for (int frame = 0; frame < 6000; frame++)
            {
                what = "";
                for (int n = random.Next(3); n > 0; n--)
                {
                    int id = new[] { 2, 3, 4, 5, 6, 7, 8 }[random.Next(7)], x = random.Next(-300, 300), z = random.Next(-300, 300);
                    switch (random.Next(12))
                    {
                        case 0: case 1: lua.DoString($"pose({id}, {x}, {z}, {{ state = {new[] { 0, 0, 0, 0, 64, 1, 34 }[random.Next(7)]} }})"); what += "pose "; break;
                        case 2: case 3: lua.DoString($"state.leader.x, state.leader.z = state.leader.x + {x / 15}, state.leader.z + {z / 15}"); what += "walk "; break;
                        case 4: case 5: case 6:
                            var all = Enumerable.Range(1, random.Next(33)).Select(i => At((ushort)(i + random.Next(3)), random.Next(-300, 300), random.Next(-300, 300), (byte)random.Next(5), y: 5, hidden: (byte)random.Next(2))).ToArray();
                            Feed(lua, FromHost(Set(7, random.Next(2) == 0 ? (uint?)null : 9, all), host, seq: (ulong)frame)); what += "set of " + all.Length + " "; break;
                        case 7: if (random.Next(20) == 0) { lua.DoString("state.scene.bits = state.scene.bits == 0 and 1 or 0"); what += "battle "; } break;
                        case 8: if (random.Next(20) == 0) { lua.DoString("state.room.id = 15 - state.room.id zones[8] = zones[7]"); what += "door "; } break;
                        case 9: if (random.Next(20) == 0) { Feed(lua, FakeRelay.RoomUpdated(1, "{\"overworld_fiends\":" + (random.Next(3) > 0 ? "true" : "false") + ",\"max_fiends\":12}")); what += "settings "; } break;
                        case 10: if (random.Next(30) == 0) { host = 16 - host; Feed(lua, FakeRelay.HostChanged(host)); what += "host " + host + " "; } break;
                        case 11: lua.DoString($"if fiends.field and #fiends.field.list < 12 then fiends.field:add(9, {x}, 5, {z}, 0) end"); what += "fiend "; break;
                    }
                }
                int most = random.Next(4) == 0 ? random.Next(300, 3000) : 5500;
                lua.DoString("most = " + most);
                long steps = Steps(_host, lua, random.Next(1, 40));
                double work = Num(lua, "return fiends.work");
                NoFault(lua);
                top = Math.Max(top, steps);
                if (work - steps < close) { close = work - steps; worst = $"frame {frame}: {steps} steps, {work} counted, {what}"; }
                // (over it by one fiend's four other ways round and its question for the floor at most, 1070)
                Assert.That(work, Is.LessThanOrEqualTo(Math.Max(most, 780) + 1070), worst);
            }
            TestContext.Out.WriteLine("most " + top + "; nearest: " + worst);
            Assert.That(close, Is.GreaterThanOrEqualTo(0), worst);
        }

        /// <summary>The same for the hunt's tick, with the fiends' beside it as main.lua is to run them.</summary>
        [Test]
        public void EveryTickOfAHuntCountsAtLeastTheStepsItTakes([Values(1, 2, 3, 4)] int seed)
        {
            var lua = Libraries(HuntBench + @"
lighten()
only = true
ffxu.on('frame', function() hunt:tick(clock, state, most) if not only then fiends:tick(clock, state) end end)
");
            ChargeAsFfxuDoes(lua);
            var random = new System.Random(seed);
            uint host = seed % 2 == 0 ? 9u : 7u;
            Feed(lua, FakeRelay.RoomJoined("BCDF", "Hunt", 3, 8, host, 9, "{\"max_fiends\":12,\"hidden_fiends\":true}",
                new uint[] { 7, 9, 2, 3, 4, 5, 6, 8 }.Select(i => new FakeRelay.Member(i, "P" + i)).ToArray()), FakeRelay.ReplayDone(0));
            foreach (int id in new[] { 7, 2, 3, 4, 5, 6, 8 }) lua.DoString($"pose({id}, {id * 90}, 300)");
            lua.DoString("only = false");
            for (int i = 0; i < 30; i++) Steps(_host, lua);
            lua.DoString("only = true");
            double close = double.MaxValue;
            string worst = "";
            for (int frame = 0; frame < 6000; frame++)
            {
                string what = "";
                for (int n = random.Next(3); n > 0; n--)
                {
                    int id = new[] { 2, 3, 4, 5, 6, 7, 8 }[random.Next(7)], x = random.Next(-300, 300), z = random.Next(-300, 300);
                    switch (random.Next(9))
                    {
                        case 0: case 1: case 2: lua.DoString($"pose({id}, {x}, {z})"); what += "pose "; break;
                        case 3: lua.DoString($"state.leader.x, state.leader.z = {x}, {z}"); what += "walk "; break;
                        case 4: if (random.Next(4) == 0) { Feed(lua, FakeRelay.MemberUpdated(Who((uint)id, (byte)random.Next(2)))); what += "role "; } break;
                        case 5: Feed(lua, FakeRelay.Relayed((uint)id, 4, 0, 1, new byte[] { 5, (byte)random.Next(12) })); what += "carry "; break;
                        case 6: if (random.Next(20) == 0) { host = 16 - host; Feed(lua, FakeRelay.HostChanged(host)); what += "host "; } break;
                        case 7: if (random.Next(10) == 0) { lua.DoString("state.scene.bits = state.scene.bits == 0 and 1 or 0"); what += "battle "; } break;
                        case 8: lua.DoString("hunt:cycle(1)"); what += "cycle "; break;
                    }
                }
                lua.DoString("most = " + (random.Next(4) == 0 ? random.Next(400, 2500) : 4000) + " only = " + (frame % 2 == 0 ? "true" : "false"));
                long steps = Steps(_host, lua, random.Next(1, 40));
                Assert.That(Lua(lua, "tostring(hunt.broken) .. tostring(fiends.broken)"), Is.EqualTo("nilnil"));
                if (frame % 2 != 0) continue;
                double work = Num(lua, "return hunt.work");
                if (work - steps < close) { close = work - steps; worst = $"frame {frame}: {steps} steps, {work} counted, {what}"; }
            }
            TestContext.Out.WriteLine("nearest: " + worst);
            Assert.That(close, Is.GreaterThanOrEqualTo(0), worst);
        }

        // ---- floods -------------------------------------------------------------------------------------------------------

        /// <summary>What everything here may take of one frame, the messages taken in and both ticks: half of what a call may always do.</summary>
        private const long MostInAFlood = ModBudget.FreeSteps / 2;

        /// <summary>
        /// The bench whose frame takes `inbox` in as main.lua takes the link's messages, and then runs the hunt and the fiends.
        /// </summary>
        private const string Flooded = HuntBench + @"
lighten()
inbox = {}
function got(from, body) inbox[#inbox + 1] = { from, body } end
ffxu.on('frame', function()
  local list, them = inbox, fiends
  for i = 1, #list do local m = list[i] them:offer(m[1], m[2]) end
  inbox = {}
  hunt:tick(clock, state)
  fiends:tick(clock, state)
end)
";

        private static void Got(Script lua, uint from, byte[] payload, ulong seq = 1) =>
            lua.Call(lua.Globals.Get("got"), DynValue.NewNumber(from), DynValue.NewString(FakeRelay.Text(FakeRelay.Relayed(from, 4, 1, seq, payload))));

        /// <summary>
        /// Sets of 32 fiends, plain and targeted, zones, carries and noise: 120 messages at once from the host and from others,
        /// and then what the relay lets one member send, 30 a frame at 10 frames a second, for 20 seconds. No frame takes more
        /// than half its free steps, the newest Set is what is drawn, and nothing breaks.
        /// </summary>
        [Test]
        public void AFloodOfSetsStaysFarUnderTheFramesBudget([Values("host", "prey", "all")] string from, [Values(3, 1)] int mode)
        {
            var lua = Libraries(Flooded);
            ChargeAsFfxuDoes(lua);
            var ids = new uint[] { 7, 9, 2, 3, 4, 5, 6, 8 };
            Feed(lua, FakeRelay.RoomJoined("BCDF", "", (byte)mode, 8, 7, 9, On, ids.Select(i => new FakeRelay.Member(i, "P" + i)).ToArray()), FakeRelay.ReplayDone(0));
            foreach (uint id in ids) if (id != 9) lua.DoString($"pose({id}, {id * 200}, 900)");
            for (int i = 0; i < 40; i++) Steps(_host, lua);
            var random = new System.Random(1);
            var senders = from == "host" ? new uint[] { 7 } : from == "prey" ? new uint[] { 5 } : ids.Where(i => i != 9).ToArray();
            long burst = 0, most = 0;
            float x = 0;
            void Send(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    uint who = senders[random.Next(senders.Length)];
                    x = random.Next(-300, 300);
                    var all = Enumerable.Range(1, 32).Select(n => At((ushort)n, x + n, 40 + n, (byte)random.Next(3), y: 5)).ToArray();
                    switch (random.Next(10))
                    {
                        case 0: Got(lua, who, Zone(7, 0x263, Enumerable.Range(0, 16).Select(n => ((byte)n, (byte)1)).ToArray())); break;
                        case 1: Got(lua, who, new byte[] { 5, (byte)random.Next(256) }); break;
                        case 2: var noise = new byte[random.Next(0, 950)]; random.NextBytes(noise); Got(lua, who, noise); break;
                        case 3: case 4: case 5: Got(lua, who, Set(7, 9, all)); break;
                        default: Got(lua, who, Set(7, null, all)); break;
                    }
                }
            }
            for (int round = 0; round < 20; round++)
            {
                Send(120);
                burst = Math.Max(burst, Steps(_host, lua, 100));
                for (int i = 0; i < 5; i++) most = Math.Max(most, Steps(_host, lua));
            }
            for (int frame = 0; frame < 200; frame++) { Send(30); most = Math.Max(most, Steps(_host, lua, 100)); }
            TestContext.Out.WriteLine($"{from}, mode {mode}: 120 at once {burst} steps, 30 a frame {most} steps, of {ModBudget.FreeSteps}");
            Assert.That(most, Is.LessThan(MostInAFlood));
            Assert.That(Lua(lua, "tostring(hunt.broken) .. tostring(fiends.broken)"), Is.EqualTo("nilnil"));
            Assert.That(burst, Is.LessThan(ModBudget.FreeSteps * 6 / 10), "four times what a member may send in a tenth of a second, short ones and noise among them");
            // and the last word counts
            Got(lua, 7, Set(7, null, At(500, 77, 0)));
            for (int i = 0; i < 12; i++) Steps(_host, lua);
            Assert.That(Lua(lua, "#fiends.set.fiends .. ' ' .. fiends.set.fiends[1].x .. ' ' .. fiends.shown"), Is.EqualTo("1 77 1"));
        }

        /// <summary>What the host's game sends, 120 of it in one frame, in a Hunt of eight: both ticks and the taking in.</summary>
        [Test]
        public void AHundredAndTwentySetsInOneFrameTakeUnderTenThousandSteps()
        {
            var lua = Libraries(Flooded);
            ChargeAsFfxuDoes(lua);
            var ids = new uint[] { 7, 9, 2, 3, 4, 5, 6, 8 };
            Feed(lua, FakeRelay.RoomJoined("BCDF", "", 3, 8, 7, 9, On, ids.Select(i => new FakeRelay.Member(i, "P" + i)).ToArray()), FakeRelay.ReplayDone(0));
            foreach (uint id in ids) if (id != 9) lua.DoString($"pose({id}, {id * 200}, 900)");
            for (int i = 0; i < 40; i++) Steps(_host, lua);
            long most = 0;
            for (int round = 0; round < 30; round++)
            {
                var all = Enumerable.Range(1, 32).Select(n => At((ushort)n, round + n, 40 + n, 2, y: 5)).ToArray();
                for (int i = 0; i < 120; i++) Got(lua, 7, Set(7, i % 3 == 0 ? (uint?)9 : null, all));
                most = Math.Max(most, Steps(_host, lua, 100));
            }
            TestContext.Out.WriteLine("120 Sets of 32 fiends in every frame: most " + most + " steps");
            Assert.That(most, Is.LessThan(MostInAFlood));
            for (int i = 0; i < 20; i++) Steps(_host, lua);
            Assert.That(Lua(lua, "fiends.shown .. ' ' .. fiends.target .. ' ' .. fiends.set.fiends[1].x .. tostring(fiends.broken)"), Is.EqualTo("16 9 30nil"), "all of it is there, the newest");
        }

        /// <summary>
        /// We host a Hunt of eight, and two members flood us with what the relay lets one send: the fiends are moved and told of
        /// as often as without it. (How often that is depends on the frames there are: the work of a round is shared out.)
        /// </summary>
        [Test]
        public void AFloodedHostTellsOfItsFiendsAsOftenAsOneThatIsLeftAlone([Values(4, 12)] int fiends, [Values(10, 30, 60)] int fps)
        {
            var all = Enumerable.Range(1, 32).Select(n => At((ushort)n, n, 40)).ToArray();
            (long Most, int Told) Run(int flood)
            {
                var lua = Libraries(Flooded);
                ChargeAsFfxuDoes(lua);
                var ids = new uint[] { 9, 7, 2, 3, 4, 5, 6, 8 };
                Feed(lua, FakeRelay.RoomJoined("BCDF", "", 3, 8, 9, 9, "{\"chasing_fiends\":false,\"max_fiends\":" + fiends + "}", ids.Select(i => new FakeRelay.Member(i, "P" + i)).ToArray()), FakeRelay.ReplayDone(0));
                foreach (uint id in ids) if (id != 9) lua.DoString($"pose({id}, {id * 200}, 900)");
                for (int i = 0; i < 40; i++) Steps(_host, lua);
                // (everybody is on a bridge over them: nobody is touched, which would hold the fiends)
                lua.DoString("state.leader.y = 100 for _, p in pairs(poses) do p.y = 100 end");
                lua.DoString($"for i = 1, {fiends} do fiends.field:add(9, 300 + i * 20, 5, 500, 0) end sent = {{}}");
                long most = 0;
                for (int frame = 0; frame < 20 * fps; frame++)
                {
                    for (int i = 0; i < flood / fps; i++) Got(lua, i % 2 == 0 ? 7u : 5u, Set(7, i % 3 == 0 ? (uint?)9 : null, all));
                    most = Math.Max(most, Steps(_host, lua, 1000 / fps));
                }
                Assert.That(Lua(lua, "tostring(hunt.broken) .. tostring(fiends.broken)"), Is.EqualTo("nilnil"));
                Assert.That(Num(lua, "return #begun"), Is.Zero, "(a battle would hold the fiends)");
                return (most, Sent(lua).Count(m => Kind(m) == 1));
            }
            var alone = Run(0);
            var flooded = Run(300);
            TestContext.Out.WriteLine($"host of {fiends} fiends at {fps} fps, 20 s: {alone.Told / 20.0:0.0} Sets a second and most {alone.Most} steps; flooded {flooded.Told / 20.0:0.0} and {flooded.Most}");
            Assert.That(flooded.Most, Is.LessThan(MostInAFlood));
            Assert.That(flooded.Told, Is.GreaterThanOrEqualTo(alone.Told * 0.9));
            // 10 times a second with the four a room has by default; more fiends, or fewer frames, and it is less often
            Assert.That(alone.Told / 20.0, Is.GreaterThanOrEqualTo(fiends == 4 ? fps == 10 ? 3.5 : 9 : fps == 10 ? 1.2 : fps == 30 ? 3.5 : 7));
        }

        /// <summary>A flood never keeps the rules from being read: the host switches the fiends off in the middle of one.</summary>
        [Test]
        public void ARuleThatChangesInAFloodIsReadAllTheSame()
        {
            var lua = Libraries(Flooded);
            ChargeAsFfxuDoes(lua);
            Join(lua, 7);
            var all = Enumerable.Range(1, 32).Select(n => At((ushort)n, n, 40)).ToArray();
            for (int i = 0; i < 100; i++)
            {
                for (int n = 0; n < 60; n++) Got(lua, 7, Set(7, n % 2 == 0 ? (uint?)null : 9, all));
                if (i == 50)
                {
                    Assert.That(Lua(lua, "tostring(fiends.on) .. ' ' .. fiends.shown"), Is.EqualTo("true 16"));
                    Feed(lua, FakeRelay.RoomUpdated(1, "{\"x\":\"" + new string('x', 4080) + "\"}"));
                }
                Steps(_host, lua, 100);
            }
            Assert.That(Lua(lua, "tostring(fiends.on) .. ' ' .. fiends.shown .. ' ' .. tostring(off)"), Is.EqualTo("false 0 false"));
        }

        [Test]
        public void ManySendersWhoAreNoMembersFillNothing()
        {
            var lua = Libraries(Flooded);
            ChargeAsFfxuDoes(lua);
            Join(lua, 7);
            for (uint i = 100; i < 1100; i++) Got(lua, i, Set(7, null, At(1, 0, 0)));
            lua.DoString("for i = 1, #inbox do fiends:offer(inbox[i][1], inbox[i][2]) end inbox = {}");
            Assert.That(Num(lua, "return count(fiends.inbox)"), Is.LessThanOrEqualTo(8));
            Got(lua, 7, Set(7, null, At(1, 100, 0)));
            for (int i = 0; i < 12; i++) Steps(_host, lua);
            Assert.That(Num(lua, "return fiends.shown"), Is.EqualTo(1), "the host is heard all the same");
        }
    }
}
