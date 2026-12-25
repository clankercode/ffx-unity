// FFXU (lane mp-plugin-scene): lib/scene_mirror.lua and lib/possess.lua of the multiplayer mod. A friend's scene played by
// our own room's characters (channel 7), and walking as somebody of the room (the Pose's bytes 36 to 38). The game's side,
// which lane mp-scene-actors will bring, is a table made here; the wire is written here apart from the mod's own Lua.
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
    public sealed class MultiplayerSceneTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-scene-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>A host with the mod's libraries in a mod's sandbox and <paramref name="main"/> in place of its main.lua.</summary>
        private ModHost Load(string main, IModServices services = null)
        {
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(services ?? new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host;
        }

        private static string Get(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;

        // ---- channel 7, the message ----------------------------------------------------------------------------------

        /// <summary>One actor of a scene frame as another client writes it: 39 bytes.</summary>
        private struct Row
        {
            public byte Slot, Flags, Serial;
            public ushort Key;
            public float X, Y, Z, Facing;
            public uint Motion;
            public int Frame, ClipStart, ClipEnd;
            public short Loops;
            public Row(byte slot, ushort key, float x = 0, float y = 0, float z = 0, byte flags = 0) : this()
            { Slot = slot; Key = key; X = x; Y = y; Z = z; Flags = flags; }
        }

        private static byte[] Scene(uint tick, ushort room, byte flags, params Row[] rows) => Scene(tick, room, flags, (byte)rows.Length, 1, rows);

        private static byte[] Scene(uint tick, ushort room, byte flags, byte n, byte kind, Row[] rows)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream))
            {
                w.Write(kind); w.Write(tick); w.Write(room); w.Write(flags); w.Write(n);
                foreach (var a in rows)
                {
                    w.Write(a.Slot); w.Write(a.Key); w.Write(a.X); w.Write(a.Y); w.Write(a.Z); w.Write(a.Facing); w.Write(a.Motion);
                    w.Write(a.Frame); w.Write(a.Flags); w.Write(a.ClipStart); w.Write(a.ClipEnd); w.Write(a.Loops); w.Write(a.Serial);
                }
            }
            return stream.ToArray();
        }

        private static bool Clips(int i) => (i & 2) != 0;
        private static bool Holds(int i) => (i & 10) == 10;

        /// <summary><paramref name="n"/> different actors, each field with something in it, as a desktop would send them:
        /// clip numbers only with a clip, and a held one stands on its last frame.</summary>
        private static Row[] Crowd(int n) => Enumerable.Range(0, n).Select(i => new Row((byte)i, (ushort)(0x2001 + i), i * 1.5f, -i, 1000 - i, (byte)(i & 7 | (Holds(i) ? 8 : 0)))
        {
            Facing = i / 8f - 3, Motion = 0xFFFFFFFF - (uint)i, Frame = Holds(i) ? 256 * (i + 4) : 256 * i + 128, Serial = (byte)(255 - i),
            ClipStart = Clips(i) ? 256 * (i / 2) : 0, ClipEnd = Clips(i) ? 256 * (i + 5) : 0, Loops = (short)(Clips(i) && !Holds(i) ? i : 0),
        }).ToArray();

        /// <summary>Why a desktop player's mod would drop this whole frame, or null when it reads it: the rules of channel 7
        /// in the relay's docs/protocol.md. It is stricter than our own reader.</summary>
        private static string DesktopDrops(byte[] p)
        {
            if (p.Length < 9 || p[0] != 1 || p[8] > 48 || p.Length != 9 + 39 * p[8]) return "length";
            if (p[7] > 1 || p[7] == 1 && p[8] > 0) return "header flags";
            var slots = new HashSet<byte>();
            for (int o = 9; o < p.Length; o += 39)
            {
                int frame = BitConverter.ToInt32(p, o + 23), flags = p[o + 27], start = BitConverter.ToInt32(p, o + 28), end = BitConverter.ToInt32(p, o + 32);
                int loops = BitConverter.ToInt16(p, o + 36);
                if (p[o] > 127 || !slots.Add(p[o])) return "slot " + p[o];
                for (int axis = 0; axis < 3; axis++) if (!(Math.Abs(BitConverter.ToSingle(p, o + 3 + 4 * axis)) < 100000)) return "place";
                if (!(Math.Abs(BitConverter.ToSingle(p, o + 15)) <= 8)) return "facing";
                if (flags > 15) return "flags";
                if (frame < 0 || start < 0 || end < start) return $"frame {frame} of {start} to {end}";
                bool clip = (flags & 2) != 0;
                if (clip && (end == start || start % 256 != 0 || end % 256 != 0 || end > 32767 * 256 || loops < 0 || frame < start || frame > end + 256))
                    return $"clip: frame {frame} of {start} to {end}, loops {loops}";
                if ((flags & 8) != 0 && (!clip || loops != 0 || frame != end - 256)) return $"held: frame {frame} of {start} to {end}, loops {loops}";
            }
            return null;
        }

        private static DynValue Decode(Script lua, byte[] payload) =>
            lua.Call(lua.DoString("return require('lib.scene_mirror').decode"), DynValue.NewString(FakeRelay.Text(payload))).ToScalar();

        private static bool Refused(Script lua, byte[] payload) => Decode(lua, payload).IsNil();

        /// <summary>The frame <paramref name="lua"/> writes for a decoded one, or null when it refuses.</summary>
        private static byte[] Encode(Script lua, DynValue frame)
        {
            var got = lua.Call(lua.DoString("return require('lib.scene_mirror').encode"), frame).ToScalar();
            return got.IsNil() ? null : got.String.Select(c => (byte)c).ToArray();
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(47)]
        [TestCase(48)]
        public void ASceneFrameReadsFieldByFieldAndIsWrittenAgainByteForByte(int n)
        {
            var lua = Load("").Find(Id).Script;
            var rows = Crowd(n);
            byte[] wire = Scene(0xFFFFFFFE, 0xFFFF, 0, rows);
            Assert.That(wire.Length, Is.EqualTo(9 + 39 * n));
            var frame = Decode(lua, wire);
            Assert.That(frame.Type, Is.EqualTo(DataType.Table));
            Assert.That((frame.Table.Get("tick").Number, frame.Table.Get("room").Number, frame.Table.Get("ended").Boolean, frame.Table.Get("rows").Table.Length),
                Is.EqualTo((4294967294.0, 65535.0, false, n)));
            for (int i = 0; i < n; i++)
            {
                var got = frame.Table.Get("rows").Table.Get(i + 1).Table;
                double N(string key) => got.Get(key).Number;
                bool B(string key) => got.Get(key).Boolean;
                Assert.That((N("slot"), N("id"), N("x"), N("y"), N("z"), N("yaw"), N("motion")),
                    Is.EqualTo(((double)i, 0x2001 + (double)i, i * 1.5, -(double)i, 1000.0 - i, i / 8.0 - 3, 4294967295.0 - i)), "actor " + i);
                Assert.That((N("frame"), N("clip_start"), N("clip_end"), N("loops"), N("serial")),
                    Is.EqualTo((Holds(i) ? i + 4.0 : i + 0.5, Clips(i) ? i / 2 : 0.0, Clips(i) ? i + 5.0 : 0, Clips(i) && !Holds(i) ? i : 0.0, 255.0 - i)), "actor " + i + ": frames, in 256ths on the wire");
                Assert.That((B("hidden"), B("clip"), B("lead"), B("held")),
                    Is.EqualTo(((i & 1) != 0, Clips(i), (i & 4) != 0, Holds(i))), "actor " + i);
            }
            Assert.That(FakeRelay.Hex(Encode(lua, frame)), Is.EqualTo(FakeRelay.Hex(wire)));
            Assert.That(DesktopDrops(wire), Is.Null);
        }

        [Test]
        public void AnEndIsNineBytes()
        {
            var lua = Load("").Find(Id).Script;
            byte[] end = Scene(5, 53, 1);
            Assert.That(FakeRelay.Hex(end), Is.EqualTo("010500000035000100"));
            Assert.That(Decode(lua, end).Table.Get("ended").Boolean, Is.True);
            Assert.That(FakeRelay.Hex(Encode(lua, lua.DoString("return { tick = 5, room = 53, ended = true }"))), Is.EqualTo("010500000035000100"));
            Assert.That(Encode(lua, Decode(lua, Scene(5, 53, 1, Crowd(1)))), Is.Null, "read with an actor, but never written: a desktop drops it");
        }

        [Test]
        public void FlagsNobodyDefinedAreRefused()
        {
            var lua = Load("").Find(Id).Script;
            for (int flags = 0; flags < 256; flags++)
            {
                Assert.That(Refused(lua, Scene(1, 7, (byte)flags, new Row(1, 2))), Is.EqualTo(flags > 1), "header " + flags);
                Assert.That(Refused(lua, Scene(1, 7, 0, new Row(1, 2, flags: (byte)flags))), Is.EqualTo(flags > 15), "actor " + flags);
            }
        }

        [Test]
        public void OnlyTheExactLengthIsRead()
        {
            var lua = Load("").Find(Id).Script;
            byte[] two = Scene(1, 7, 0, Crowd(2));
            for (int size = 0; size <= two.Length + 40; size++)
                Assert.That(Refused(lua, two.Concat(new byte[80]).Take(size).ToArray()), Is.EqualTo(size != two.Length), size + " bytes for two actors");
            byte[] end = Scene(1, 7, 1);
            Assert.That(Refused(lua, end.Concat(new byte[1]).ToArray()), Is.True, "a byte after an End");
            Assert.That(Refused(lua, Scene(1, 7, 0, 49, 1, Crowd(49))), Is.True, "49 actors, all there");
            Assert.That(Refused(lua, Scene(1, 7, 0, 255, 1, Crowd(48))), Is.True, "a count that lies");
            Assert.That(Refused(lua, Scene(1, 7, 0, 47, 1, Crowd(48))), Is.True, "one more than the count");
            foreach (byte kind in new byte[] { 0, 2, 255 }) Assert.That(Refused(lua, Scene(1, 7, 0, 1, kind, Crowd(1))), Is.True, "kind " + kind);
        }

        [Test]
        public void OneActorWhoCannotBeSpoilsTheWholeFrame([Values(0, 24, 47)] int at)
        {
            var lua = Load("").Find(Id).Script;
            byte[] With(Func<Row, Row> change)
            {
                var rows = Crowd(48);
                rows[at] = change(rows[at]);
                return Scene(1, 7, 0, rows);
            }
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 100000.01f, -100000.01f, float.MaxValue })
            {
                Assert.That(Refused(lua, With(a => { a.X = bad; return a; })), Is.True, "x " + bad);
                Assert.That(Refused(lua, With(a => { a.Y = bad; return a; })), Is.True, "y " + bad);
                Assert.That(Refused(lua, With(a => { a.Z = bad; return a; })), Is.True, "z " + bad);
                Assert.That(Refused(lua, With(a => { a.Facing = bad; return a; })), Is.True, "facing " + bad);
            }
            foreach (float bad in new[] { 12.567f, -12.567f }) Assert.That(Refused(lua, With(a => { a.Facing = bad; return a; })), Is.True, "facing " + bad);
            foreach (float good in new[] { 100000f, -100000f, 0f, -0f, 1e-40f })
                Assert.That(Refused(lua, With(a => { a.X = a.Y = a.Z = good; a.Facing = good == 1e-40f ? good : 12.566f; return a; })), Is.False, "place " + good);
            Assert.That(Refused(lua, With(a => { a.Slot = (byte)(at == 0 ? 1 : at - 1); return a; })), Is.True, "two in one slot");
            // a clip runs from its start to its end, and its frame is at most one past it
            Row Clip(Row a, int start, int end, int frame, byte flags) { a.ClipStart = start; a.ClipEnd = end; a.Frame = frame; a.Flags = flags; return a; }
            Assert.That(Refused(lua, With(a => Clip(a, 512, 1024, 1280, 2))), Is.False);
            Assert.That(Refused(lua, With(a => Clip(a, 512, 1024, 1281, 2))), Is.True, "past the end");
            Assert.That(Refused(lua, With(a => Clip(a, 1025, 1024, 1024, 2))), Is.True, "it ends before it starts");
            Assert.That(Refused(lua, With(a => Clip(a, -1, 1024, 0, 2))), Is.True, "before the first frame");
            Assert.That(Refused(lua, With(a => Clip(a, int.MinValue, int.MaxValue, int.MaxValue, 2))), Is.True);
            Assert.That(Refused(lua, With(a => Clip(a, int.MaxValue, int.MinValue, int.MinValue, 0))), Is.False, "nobody looks at them without a clip");
        }

        /// <summary>Whatever comes: never an error. All that a desktop reads we read too, and write again as it came, so nothing
        /// was made up (only the numbers of a clip nobody claims are 0 then); of the rest nothing goes out that a desktop would
        /// drop.</summary>
        [Test]
        public void NoiseIsRefusedOrReadExactly()
        {
            var lua = Load("").Find(Id).Script;
            var random = new System.Random(7);
            int read = 0, more = 0;
            for (int i = 0; i < 1500; i++)
            {
                byte[] b = Scene((uint)i, 7, (byte)(i % 9 == 0 ? 1 : 0), Crowd(random.Next(0, 6)));
                for (int k = random.Next(0, 4); k > 0; k--) b[random.Next(b.Length)] = (byte)random.Next(256);
                if (random.Next(5) == 0) b = b.Take(random.Next(b.Length)).ToArray();
                if (random.Next(20) == 0) { b = new byte[random.Next(200)]; random.NextBytes(b); }
                var frame = Decode(lua, b);
                bool theirs = DesktopDrops(b) == null;
                Assert.That(!theirs || !frame.IsNil(), Is.True, "case " + i + ": only a desktop reads it");
                if (frame.IsNil()) continue;
                byte[] again = Encode(lua, frame);
                for (int o = 9; theirs && o < b.Length; o += 39) if ((b[o + 27] & 2) == 0) Array.Clear(b, o + 28, 10);
                if (theirs) { read++; Assert.That(FakeRelay.Hex(again), Is.EqualTo(FakeRelay.Hex(b)), "case " + i); }
                else { more++; Assert.That(again == null ? null : DesktopDrops(again), Is.Null, "case " + i); }
            }
            Assert.That((read > 300, more > 100, read + more < 1300), Is.EqualTo((true, true, true)), $"every kind came up: {read} and {more}");
        }

        [Test]
        public void WhatNobodyCouldReadIsNotWritten()
        {
            var lua = Load("").Find(Id).Script;
            byte[] Write(string rows) => Encode(lua, lua.DoString("local function a(t) local e = { slot = 1, id = 2, x = 0, y = 0, z = 0, yaw = 0, motion = 0, frame = 0 } " +
                "for k, v in pairs(t) do e[k] = v end return e end local nan, inf = 0 / 0, math.huge return { tick = 1, room = 7, rows = " + rows + " }"));
            Assert.That(FakeRelay.Hex(Write("{ a{} }")), Is.EqualTo(FakeRelay.Hex(Scene(1, 7, 0, new Row(1, 2)))));
            foreach (string bad in new[] { "x = nan", "y = inf", "z = -inf", "x = 100001", "x = 100000", "z = -100000", "yaw = 13", "yaw = -8.01", "yaw = nan", "slot = 128", "slot = -1" })
                Assert.That(Write("{ a{" + bad + "} }"), Is.Null, bad);
            Assert.That(Write("(function() local t = {} for i = 1, 49 do t[i] = a{ slot = i } end return t end)()"), Is.Null, "49 actors");
            Assert.That(Write("{ a{}, a{ id = 3 } }"), Is.Null, "two in one slot");
            foreach (string odd in new[] { "nan", "inf", "-inf", "1e10", "-1" })
                Assert.That(FakeRelay.Hex(Write("{ a{ frame = " + odd + " } }")), Is.EqualTo(FakeRelay.Hex(Scene(1, 7, 0, new Row(1, 2)))), "a frame that is no number is the first one");
        }

        // ---- the game the two libraries drive ------------------------------------------------------------------------

        /// <summary>
        /// The room as main.lua keeps it, fed with the relay's messages (hear), and a game that knows who is borrowed and
        /// stops the test at a call the real one could not take: an actor borrowed twice, posed without being borrowed, or
        /// the player's own. `calls` says what was asked: b3 borrowed slot 3, r3 released it, lead 7, lead off.
        /// busy[slot]: a borrow is refused; script[slot]: the actor's own script takes it at the next pose.
        /// </summary>
        private const string World = @"
proto, Room, Pose, Mirror = require('lib.proto'), require('lib.room'), require('lib.pose'), require('lib.scene_mirror')
now, calls, sent, link_up = 1000, {}, {}, true
state = { room = { id = 7 }, scene = { bits = 0 }, leader = { x = 0, y = 0, z = 0, yaw = 0, model_id = 1, speed = 0, gait = 0 }, speed = 1 }
actors, borrowed, posed, busy, script, lead_of = {}, {}, {}, {}, {}, nil
function put(slot, id, more)
  local a = { slot = slot, id = id, x = slot, y = 0, z = 0, yaw = 0, motion = id * 65536, frame = 0, hidden = false, player = false }
  for k, v in pairs(more or {}) do a[k] = v end
  for i, old in ipairs(actors) do if old.slot == slot then actors[i] = a return end end
  actors[#actors + 1] = a
end
local function at(slot) for _, a in ipairs(actors) do if a.slot == slot then return a end end end
local function say(what) calls[#calls + 1] = what end
deps = {
  clock_ms = function() return now end,
  actors = function() local out = {} for i, a in ipairs(actors) do local c = {} for k, v in pairs(a) do c[k] = v end out[i] = c end return out end,
  borrow = function(slot, key)
    local a = at(slot)
    assert(a and a.id == key, 'borrowed somebody who is not there: ' .. slot)
    assert(not a.player, 'borrowed the player')
    assert(not borrowed[slot], 'borrowed twice: ' .. slot)
    if busy[slot] then say('b' .. slot .. '?') return false, 'busy' end
    borrowed[slot] = key
    say('b' .. slot)
    return true
  end,
  pose = function(slot, entry)
    assert(borrowed[slot], 'posed without being borrowed: ' .. slot)
    if script[slot] then borrowed[slot], script[slot] = nil, nil return false, 'its script took it' end
    posed[slot] = entry
    return true
  end,
  release = function(slot)
    assert(mirror:has(slot), 'forgotten before it was released: ' .. slot)
    borrowed[slot] = nil
    say('r' .. slot)
  end,
  lead = function(id, row) if (row ~= nil) ~= (lead_of ~= nil) then say(row and 'lead ' .. id or 'lead off') end lead_of = row end,
  send = function(m) if not link_up then return false end sent[#sent + 1] = { at = now, body = assert(proto.encode(m)) } return true end,
}
function whole(list) local out = {} for k in pairs(list) do out[#out + 1] = k end table.sort(out) return table.concat(out, ' ') end
function take(list) local s = table.concat(list, ', ') for i = #list, 1, -1 do list[i] = nil end return s end
room = Room.new{ decode = function() end, encode = function() end, on = function(e, a) if on and on[e] then on[e](a) end end }
room:open(Mirror.CHANNEL, Mirror.KIND, Mirror.MOST)
mirror = Mirror.new(room, deps)
on = { joined = function() mirror:reset() end, left = function() mirror:reset() end, member_left = function(m) mirror:drop(m.id) end }
function hear(body)
  if room:skim(body) then return end
  room:take(assert(proto.decode(body)))
end
function run(ms, step)
  local to = now + ms
  while now < to do
    now = math.min(now + (step or 16), to)
    mirror:tick(state)
  end
end
";

        private Script Lua(string more = "") => Load(World + more).Find(Id).Script;

        private static void Hear(Script lua, params byte[][] bodies)
        {
            foreach (byte[] b in bodies) lua.Call(lua.Globals.Get("hear"), DynValue.NewString(FakeRelay.Text(b)));
        }

        private static void Run(Script lua, int ms, int step = 16) => lua.DoString($"run({ms}, {step})");
        private static string Calls(Script lua) => Get(lua, "take(calls)");
        private static string Borrowed(Script lua) => Get(lua, "whole(borrowed)");

        /// <summary>We are player 9, in a room with Yuna (7, who hosts) and whoever else.</summary>
        private static void Join(Script lua, params uint[] others) => Hear(lua,
            FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 9, "{}", new[] { new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus") }
                .Concat(others.Select(id => new FakeRelay.Member(id, "Player " + id))).ToArray()), FakeRelay.ReplayDone(0));

        private ulong _seq = 1;
        /// <summary>A member's scene frame as the relay passes it on.</summary>
        private byte[] From(uint member, byte[] scene) => FakeRelay.Relayed(member, 7, 0, _seq++, scene);

        private static byte[][] Sent(Script lua) => lua.DoString("local out = {} for i, m in ipairs(sent) do out[i] = m.body end sent = {} return out")
            .Table.Values.Select(v => v.String.Select(c => (byte)c).ToArray()).ToArray();

        /// <summary>The scene frames sent since the last call, read here: tick, room, flags, and each actor's slot, key and flags.</summary>
        private static List<(uint Tick, ushort Room, byte Flags, string Actors)> Frames(Script lua) => Sent(lua).Select(b =>
        {
            Assert.That((b[0], b[1], BitConverter.ToUInt32(b, 2), b[6]), Is.EqualTo(((byte)0x06, (byte)7, 0u, (byte)0)), "a relay on channel 7 to the others, not kept");
            byte[] p = b.Skip(11).ToArray();
            Assert.That((p[0], p.Length), Is.EqualTo(((byte)1, 9 + 39 * p[8])));
            return (BitConverter.ToUInt32(p, 1), BitConverter.ToUInt16(p, 5), p[7],
                string.Join(" ", Enumerable.Range(0, p[8]).Select(i => 9 + 39 * i).Select(o => $"{p[o]}:{BitConverter.ToUInt16(p, o + 1):x}/{p[o + 27]}")));
        }).ToList();

        // ---- our scene, to the others --------------------------------------------------------------------------------

        [TestCase(16, 124, 126)]
        [TestCase(7, 142, 144)]
        [TestCase(33, 151, 152)]
        [TestCase(22, 151, 152)]
        [TestCase(100, 100, 101)]
        public void ASceneGoesOutFifteenTimesASecondAtMost(int frame, int least, int most)
        {
            var lua = Lua("put(0, 1, { player = true }) put(3, 0x2017) put(4, 0x2018, { hidden = true })");
            Join(lua);
            Run(lua, 2000, frame);
            Assert.That(Sent(lua), Is.Empty, "walking about");
            lua.DoString("state.scene.bits = 4 began = now");
            Run(lua, 10000, frame);
            var times = lua.DoString("local out = {} for i, m in ipairs(sent) do out[i] = m.at end return out").Table.Values.Select(v => v.Number).ToArray();
            Assert.That(times.Length, Is.InRange(least, most), "in 10 s");
            Assert.That(times.Zip(times.Skip(1), (a, b) => b - a).Min(), Is.GreaterThanOrEqualTo(66), "never two closer than a fifteenth of a second");
            Assert.That(times[0] - lua.DoString("return began").Number, Is.LessThanOrEqualTo(frame), "the first at once");
            var frames = Frames(lua);
            Assert.That(frames.Select(f => (f.Room, f.Flags, f.Actors)).Distinct(), Is.EqualTo(new[] { ((ushort)7, (byte)0, "0:1/4 3:2017/0 4:2018/1") }), "the lead, the shown and the hidden");
            Assert.That(frames.Select(f => (double)f.Tick), Is.Ordered);
        }

        [Test]
        public void WhatStageOneKnowsOfAMotionGoesOutToo()
        {
            var lua = Lua("put(3, 0x2017, { x = 1.5, y = -2, z = 3, yaw = 0.5, motion = 0xFFFFFFFF, frame = 3, clip = true, held = true, clip_start = 1, clip_end = 4, loops = 0, serial = 200 }) " +
                "put(5, 0x2019, { frame = 90, clip = true, clip_start = 1, clip_end = 4 }) put(6, 0x201A, { x = 0 / 0 })");
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 16);
            byte[] body = Sent(lua).Single();
            uint tick = BitConverter.ToUInt32(body, 12);
            var held = new Row(3, 0x2017, 1.5f, -2, 3, 10) { Facing = 0.5f, Motion = 0xFFFFFFFF, Frame = 768, ClipStart = 256, ClipEnd = 1024, Serial = 200 };
            var late = new Row(5, 0x2019, 5) { Motion = 0x20190000, Frame = 90 * 256 };
            Assert.That(FakeRelay.Hex(body.Skip(11).ToArray()), Is.EqualTo(FakeRelay.Hex(Scene(tick, 7, 0, held, late))),
                "a frame past its clip's end would spoil the whole frame for the others, so no clip is claimed; who stands nowhere is left out");
            Assert.That(DesktopDrops(body.Skip(11).ToArray()), Is.Null);
        }

        private const string Clip = "clip = true, clip_start = 1, clip_end = 4, ";

        /// <summary>One actor outside the desktop's rules, beside one who is not: the frame still reads there. What goes out of
        /// the odd one is flags, frame, clip start and end (256ths) and loops, or nothing.</summary>
        [TestCase(Clip + "frame = 2, loops = 2", "2 512 256 1024 2")]
        [TestCase(Clip + "frame = 2, loops = -1", "0 512 0 0 0", Description = "loops")]
        [TestCase(Clip + "frame = 2, loops = 40000", "0 512 0 0 0")]
        [TestCase("clip = true, clip_start = 4, clip_end = 4, frame = 4", "0 1024 0 0 0", Description = "an empty clip")]
        [TestCase("clip = true, clip_start = 5, clip_end = 4, frame = 4", "0 1024 0 0 0")]
        [TestCase(Clip + "frame = 0.5", "0 128 0 0 0", Description = "a frame before its clip")]
        [TestCase(Clip + "frame = 1", "2 256 256 1024 0")]
        [TestCase(Clip + "frame = 5", "2 1280 256 1024 0", Description = "one past the end is the last that may be")]
        [TestCase(Clip + "frame = 5.01", "0 1283 0 0 0")]
        [TestCase("clip = true, clip_start = 1.5, clip_end = 4, frame = 2", "0 512 0 0 0", Description = "no whole frame")]
        [TestCase("clip = true, clip_start = 1, clip_end = 4.25, frame = 2", "0 512 0 0 0")]
        [TestCase("clip = true, clip_start = 0, clip_end = 32767, frame = 2", "2 512 0 8388352 0")]
        [TestCase("clip = true, clip_start = 0, clip_end = 32768, frame = 2", "0 512 0 0 0", Description = "the longest clip")]
        [TestCase("clip = true, clip_start = 0 / 0, clip_end = 4, frame = 2", "0 512 0 0 0")]
        [TestCase("clip = true, clip_end = 4, frame = 2", "0 512 0 0 0")]
        [TestCase("clip = true, clip_start = 1, frame = 2", "0 512 0 0 0")]
        [TestCase(Clip + "frame = 3, held = true", "10 768 256 1024 0")]
        [TestCase(Clip + "frame = 3, held = true, loops = 1", "2 768 256 1024 1", Description = "held with rounds left")]
        [TestCase(Clip + "frame = 2.5, held = true", "2 640 256 1024 0", Description = "held, but not on the last whole frame")]
        [TestCase(Clip + "frame = 4, held = true", "2 1024 256 1024 0")]
        [TestCase("held = true, frame = 3, clip_start = 1, clip_end = 4", "0 768 0 0 0", Description = "held without a clip")]
        [TestCase("frame = 2, clip_start = 4, clip_end = 1, loops = -1", "0 512 0 0 0", Description = "numbers of no clip")]
        [TestCase("frame = 2, clip_start = -1, clip_end = 1", "0 512 0 0 0")]
        [TestCase("frame = 2, clip_start = 1, clip_end = 4, loops = 3", "0 512 0 0 0")]
        [TestCase("frame = -0.5", "0 0 0 0 0", Description = "a frame before the first")]
        [TestCase(Clip + "frame = -2", "0 0 0 0 0")]
        [TestCase("clip = true, clip_start = 0, clip_end = 4, frame = -2", "2 0 0 1024 0")]
        [TestCase("slot = 127", "0 0 0 0 0")]
        [TestCase("slot = 128", "")]
        [TestCase("slot = 255", "")]
        [TestCase("slot = -1", "")]
        [TestCase("yaw = 8", "0 0 0 0 0")]
        [TestCase("yaw = 8.01", "")]
        [TestCase("yaw = -12.5", "")]
        [TestCase("yaw = 0 / 0", "")]
        [TestCase("yaw = math.huge", "")]
        [TestCase("x = 99999.9921875", "0 0 0 0 0", Description = "the last f32 before it")]
        [TestCase("x = 100000", "")]
        [TestCase("y = -100000", "")]
        [TestCase("z = 99999.999", "", Description = "as an f32 that is 100,000")]
        public void AnOddActorDoesNotCostADesktopPlayerTheWholeFrame(string odd, string goesOut)
        {
            var lua = Lua("put(3, 0x2017, { " + odd + " }) put(4, 0x2018)");
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 16);
            byte[] p = Sent(lua).Single().Skip(11).ToArray();
            Assert.That(DesktopDrops(p), Is.Null);
            Assert.That(p[8], Is.EqualTo(goesOut == "" ? 1 : 2));
            Assert.That(p[p.Length - 39], Is.EqualTo(4), "the other one goes out in any case");
            if (goesOut != "")
                Assert.That($"{p[36]} {BitConverter.ToInt32(p, 32)} {BitConverter.ToInt32(p, 37)} {BitConverter.ToInt32(p, 41)} {BitConverter.ToInt16(p, 45)}", Is.EqualTo(goesOut));
        }

        /// <summary>The same for anything a room could hold, all of it at once.</summary>
        [Test]
        public void WhateverTheRoomHoldsADesktopReadsOurFrame()
        {
            var lua = Lua();
            Join(lua);
            var random = new System.Random(11);
            string Of(params string[] some) => some[random.Next(some.Length)];
            string Frames() => Of("0", "1", "3", "4", "5", "8", "2.5", "-1", "-0.001", "32767", "32768", "1e6", "1e9", "0 / 0", "math.huge", "nil");
            string Place() => Of("0", "1.5", "-20", "30", "40", "99999.99", "99999.997", "100000", "-1e9", "0 / 0", "-math.huge");
            string Often(string usual, string odd) => random.Next(12) == 0 ? odd : usual;
            string Mostly(string usual) => random.Next(3) == 0 ? Frames() : usual;
            string Yes() => Of("true", "true", "false", "nil");
            int frames = 0, clips = 0, held = 0, rows = 0;
            for (int i = 0; i < 400; i++)
            {
                lua.DoString("actors = {}");
                for (int k = 0; k < 6; k++)
                    lua.DoString($"actors[{k + 1}] = {{ slot = {Often(k.ToString(), Of("127", "128", "200", "-1", "2"))}, id = 0x2017, x = {Often("1", Place())}, y = {Often("1", Place())}, z = {Often("1", Place())}, " +
                        $"yaw = {Often("1", Of("7.99", "8", "8.1", "-9", "0 / 0"))}, motion = 7, hidden = {Yes()}, frame = {Mostly("3")}, clip = {Yes()}, held = {Yes()}, " +
                        $"clip_start = {Mostly("1")}, clip_end = {Mostly("4")}, loops = {Of("0", "0", "0", "1", "-1", "32767", "32768", "nil")} }}");
                lua.DoString("state.scene.bits = 4");
                Run(lua, 80);
                foreach (byte[] body in Sent(lua))
                {
                    byte[] p = body.Skip(11).ToArray();
                    Assert.That(DesktopDrops(p), Is.Null, "round " + i);
                    frames++;
                    for (int o = 9; o < p.Length; o += 39) { rows++; if ((p[o + 27] & 2) != 0) clips++; if ((p[o + 27] & 8) != 0) held++; }
                }
            }
            Assert.That((frames > 300, rows > 1000, clips > 200, held > 50), Is.EqualTo((true, true, true, true)), $"{frames} frames, {rows} actors, {clips} clips, {held} held");
        }

        /// <summary>The field's characters as FFXU hands them out (API 59): read-only rows without a clip.</summary>
        private sealed class Field : ModNetServices, IModFieldActors
        {
            public void FieldActors(List<ModActor> into)
            {
                into.Add(new ModActor { Slot = 0, Id = 1, Model = "c001", X = 1.5f, Y = -2, Z = 3, Yaw = 0.5f, Motion = 65536, Frame = 2.25f, Player = true });
                into.Add(new ModActor { Slot = 9, Id = 0x2017, Model = "n023", X = 4, Motion = 7, Hidden = true });
            }
        }

        [Test]
        public void TheActorsOfTheFieldAsFfxuGivesThemGoOut()
        {
            var lua = Load(World + "deps.actors = ffxu.field.actors", new Field()).Find(Id).Script;
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 16);
            byte[] body = Sent(lua).Single();
            Assert.That(FakeRelay.Hex(body.Skip(11).ToArray()), Is.EqualTo(FakeRelay.Hex(Scene(BitConverter.ToUInt32(body, 12), 7, 0,
                new Row(0, 1, 1.5f, -2, 3, 4) { Facing = 0.5f, Motion = 65536, Frame = 576 }, new Row(9, 0x2017, 4, flags: 1) { Motion = 7 }))));
        }

        [Test]
        public void ACountOfMotionsMayGrowPastItsByte()
        {
            var lua = Lua("put(3, 0x2017, { serial = 258 })");
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 16);
            Assert.That(Sent(lua).Single().Last(), Is.EqualTo(2));
        }

        [Test]
        public void OneEndSaysTheSceneIsOver()
        {
            var lua = Lua("put(3, 0x2017)");
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 1000);
            // a moment with the player's own control, and a talk, are still the scene
            lua.DoString("state.scene.bits = 0");
            Run(lua, 900);
            lua.DoString("state.scene.bits = 8");
            Run(lua, 3000);
            var frames = Frames(lua);
            Assert.That((frames.Count(f => f.Flags == 1), frames.Count), Is.EqualTo((0, frames.Count)));
            Assert.That(frames.Count, Is.GreaterThan(50));
            lua.DoString("state.scene.bits = 0");
            Run(lua, 984);
            Assert.That(Frames(lua).Any(f => f.Flags == 1), Is.False, "a second of free walking ends it");
            Run(lua, 5000);
            frames = Frames(lua);
            Assert.That(frames.Count(f => f.Flags == 1), Is.EqualTo(1));
            Assert.That((frames.Last().Flags, frames.Last().Room, frames.Last().Actors), Is.EqualTo(((byte)1, (ushort)7, "")), "and nothing after it");
        }

        [TestCase("state.scene.bits = 1")]
        [TestCase("state.scene.bits = 20")]
        [TestCase("state.room.id = 8")]
        [TestCase("state.room.id = 8 state.scene.bits = 0")]
        [TestCase("state.scene.bits = 0 mirror:reset()")]
        public void ABattleALoadAnotherRoomAndLeavingEndItAtOnce(string what)
        {
            var lua = Lua("put(3, 0x2017)");
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 1000);
            Frames(lua);
            lua.DoString(what);
            Run(lua, 16);
            var first = Frames(lua).First();
            Assert.That((first.Flags, first.Room, first.Actors), Is.EqualTo(((byte)1, (ushort)7, "")), "of the room it was in");
            lua.DoString("state.scene.bits = 0");
            Run(lua, 5000);
            Assert.That(Frames(lua).Where(f => f.Room == 7 && f.Flags == 1), Is.Empty, "once");
        }

        [Test]
        public void AnEndTheLinkRefusesGoesOutLater()
        {
            var lua = Lua("put(3, 0x2017)");
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 500);
            lua.DoString("link_up = false state.scene.bits = 1");
            Run(lua, 500);
            Frames(lua);
            lua.DoString("link_up = true");
            Run(lua, 3000);
            Assert.That(Frames(lua).Select(f => (f.Flags, f.Room)), Is.EqualTo(new[] { ((byte)1, (ushort)7) }));
            // of a scene nobody heard of, nobody hears that it is over
            lua.DoString("link_up = false state.scene.bits = 4");
            Run(lua, 500);
            lua.DoString("state.scene.bits = 1");
            Run(lua, 100);
            lua.DoString("link_up = true");
            Run(lua, 3000);
            Assert.That(Sent(lua), Is.Empty);
        }

        [TestCase(4)] // the player's character stands there without the control
        [TestCase(12)]
        [TestCase(32)] // most scenes: nobody is the player's
        [TestCase(40)]
        public void AnEventThatTakesTheCharacterIsAScene(int bits)
        {
            var lua = Lua("put(3, 0x2017)");
            Join(lua);
            lua.DoString("state.scene.bits = " + bits);
            Run(lua, 500);
            Assert.That(Frames(lua).Count, Is.GreaterThan(4));
        }

        [TestCase(0)] // free
        [TestCase(8)] // a talk alone
        [TestCase(2)] // a menu
        [TestCase(34)] // a battle's results
        [TestCase(16)]
        [TestCase(1)]
        public void WhatIsNoSceneIsNotSent(int bits)
        {
            var lua = Lua("put(3, 0x2017)");
            Join(lua);
            lua.DoString("state.scene.bits = " + bits);
            Run(lua, 3000);
            Assert.That(Sent(lua), Is.Empty);
        }

        [Test]
        public void WithNobodyThereOrNobodyToShowNothingIsSent()
        {
            var lua = Lua("state.scene.bits = 4");
            Run(lua, 1000);
            Join(lua);
            Run(lua, 1000);
            Assert.That(Sent(lua), Is.Empty, "no actors");
            lua.DoString("put(3, 0x2017)");
            Hear(lua, FakeRelay.MemberLeft(7, 0));
            Run(lua, 1000);
            Assert.That(Sent(lua), Is.Empty, "alone");
        }

        [Test]
        public void TheLeadIsKnownWithoutThePlayersControl()
        {
            // the player's Yuna (2); the event brought its own, detailed one (0x66)
            var lua = Lua("state.leader.model_id = 2 put(1, 2, { player = true }) put(2, 1) put(6, 0x66)");
            Join(lua);
            Run(lua, 100);
            lua.DoString("state.scene.bits = 36 state.leader = {} actors[1].player = false");
            Run(lua, 16);
            Assert.That(Frames(lua).Single().Actors, Is.EqualTo("1:2/4 2:1/0 6:66/0"));
            lua.DoString("actors[1].hidden = true");
            Run(lua, 80);
            Assert.That(Frames(lua).Last().Actors, Is.EqualTo("1:2/1 2:1/0 6:66/4"), "the one who is seen");
        }

        [Test]
        public void OfACrowdTheLeadAndWhoIsSeenComeFirst()
        {
            var lua = Lua("for i = 1, 60 do put(i, 0x2000 + i, { hidden = i <= 20 }) end put(61, 1, { player = true })");
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 100);
            var slots = Frames(lua).First().Actors.Split(' ').Select(a => a.Split(':', '/')).ToArray();
            Assert.That(slots.Length, Is.EqualTo(48));
            Assert.That((slots[0][0], slots[0][2]), Is.EqualTo(("61", "4")));
            Assert.That(slots.Skip(1).Count(a => a[2] == "0"), Is.EqualTo(40), "all who are seen");
        }

        /// <summary>48 actors take more than one frame of the mod's to write; what goes out is still one moment of the scene.</summary>
        [Test]
        public void AFrameOfTheSceneIsOneMoment()
        {
            var lua = Lua("for i = 1, 48 do put(i, 0x2000 + i) end");
            Join(lua);
            lua.DoString("state.scene.bits = 4 for t = 1, 100 do for _, a in ipairs(actors) do a.x = t end run(16) end");
            var bodies = Sent(lua);
            Assert.That(bodies.Length, Is.GreaterThan(15));
            foreach (byte[] b in bodies)
                Assert.That(Enumerable.Range(0, 48).Select(i => BitConverter.ToSingle(b, 11 + 9 + 39 * i + 3)).Distinct().Count(), Is.EqualTo(1));
        }

        /// <summary>A crowd is written over several ticks: its tick is the moment it was looked at, by which the others play it.</summary>
        [Test]
        public void TheTickIsTheMomentTheActorsWereLookedAt()
        {
            var lua = Lua("for i = 1, 48 do put(i, 0x2000 + i) end local actors_of = deps.actors deps.actors = function() local out = actors_of() for _, a in ipairs(out) do a.x = now end return out end");
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 1000);
            var sentAt = lua.DoString("local out = {} for i, m in ipairs(sent) do out[i] = m.at end return out").Table.Values.Select(v => v.Number).ToArray();
            var bodies = Sent(lua);
            Assert.That(bodies.Length, Is.GreaterThan(5));
            for (int i = 0; i < bodies.Length; i++)
            {
                uint tick = BitConverter.ToUInt32(bodies[i], 12);
                Assert.That((float)tick, Is.EqualTo(BitConverter.ToSingle(bodies[i], 11 + 9 + 3)), "frame " + i);
                Assert.That(sentAt[i], Is.GreaterThan(tick), "and it took a few ticks");
            }
        }

        // ---- a friend's scene, in our room ---------------------------------------------------------------------------

        private const string People = "put(0, 1, { player = true }) put(3, 0x2017) put(4, 0x2018) put(5, 0x2019) ";
        private static readonly Row Three = new Row(3, 0x2017, 10, -1, 20), Four = new Row(4, 0x2018, 30, -1, 40), Five = new Row(5, 0x2019, 50, -1, 60);

        [Test]
        public void TheSamePersonInTheSameSlotPlaysThePart()
        {
            var lua = Lua(People);
            Join(lua);
            var clip = Three;
            clip.Facing = 1; clip.Motion = 77; clip.Frame = 640; clip.Flags = 3; clip.ClipStart = 256; clip.ClipEnd = 1024; clip.Loops = 3; clip.Serial = 9;
            Hear(lua, From(7, Scene(1, 7, 0, clip, new Row(4, 0x2099), new Row(0, 1), new Row(9, 0x2020))));
            Run(lua, 16);
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("b3", "3")), "not another in slot 4, not our player, not one we do not have");
            Assert.That(Get(lua, "table.concat({ posed[3].x, posed[3].y, posed[3].z, posed[3].yaw, posed[3].motion, posed[3].frame, posed[3].clip_start, posed[3].clip_end, posed[3].loops, posed[3].serial }, ' ')"),
                Is.EqualTo("10 -1 20 1 77 2.5 1 4 3 9"));
            Assert.That(Get(lua, "tostring(posed[3].hidden) .. tostring(posed[3].clip) .. tostring(posed[3].held) .. tostring(posed[3].lead)"), Is.EqualTo("truetruefalsefalse"));
            Assert.That(Get(lua, "posed[3].t"), Is.EqualTo((1000 + _seq - 1).ToString()), "the relay's clock, to play it out by");
            Assert.That(Get(lua, "mirror:watching()"), Is.EqualTo("7"));
            Assert.That(Get(lua, "tostring(mirror:has(3)) .. tostring(mirror:has(4))"), Is.EqualTo("truefalse"));
        }

        /// <summary>A desktop sends a clip that is over as held with 0 loops. For the game 0 is "for ever" (API 69), and a
        /// stopped clip that is given loops runs again: only with one round left does it stand still on its last frame.</summary>
        [TestCase(10, 0, 1)]
        [TestCase(10, 5, 1)]
        [TestCase(2, 0, 0)]
        [TestCase(2, 1, 1)]
        [TestCase(2, 5, 5)]
        public void AClipThatIsOverHasOneRoundLeftAndNotForEver(int flags, int loops, int played)
        {
            var lua = Lua(People);
            Join(lua);
            var clip = Three;
            clip.Motion = 77; clip.Frame = 768; clip.Flags = (byte)flags; clip.ClipStart = 256; clip.ClipEnd = 1024; clip.Loops = (short)loops;
            for (uint i = 0; i < 3; i++)
            {
                Hear(lua, From(7, Scene(i, 7, 0, clip)));
                Run(lua, 64);
                Assert.That(Get(lua, "posed[3].loops .. ' ' .. posed[3].frame .. ' ' .. posed[3].clip_start .. ' ' .. posed[3].clip_end .. ' ' .. tostring(posed[3].held)"),
                    Is.EqualTo($"{played} 3 1 4 {(flags == 10 ? "true" : "false")}"));
            }
        }

        [Test]
        public void WhoIsMissingFromALaterFrameIsGivenBack()
        {
            var lua = Lua(People);
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three, Four, Five)));
            Run(lua, 16);
            Assert.That(Calls(lua), Is.EqualTo("b3, b4, b5"));
            Hear(lua, From(7, Scene(2, 7, 0, Three, Five)));
            Run(lua, 16);
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("r4", "3 5")));
            Hear(lua, From(7, Scene(3, 7, 0, new Row(3, 0x2018), Five)));
            Run(lua, 16);
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("r3", "5")), "somebody else's part in slot 3");
            Hear(lua, From(7, Scene(4, 7, 0)));
            Run(lua, 16);
            Assert.That(Borrowed(lua), Is.Empty, "a scene without anybody");
        }

        [Test]
        public void TheLeadGoesToTheSendersOwnFigure()
        {
            var lua = Lua(People);
            Join(lua);
            var lead = Three;
            lead.Flags = 4;
            Hear(lua, From(7, Scene(1, 7, 0, lead, Four)));
            Run(lua, 16);
            Assert.That((Calls(lua), Borrowed(lua), Get(lua, "lead_of.x")), Is.EqualTo(("lead 7, b4", "4", "10")), "our slot 3 stays as it is");
            // the person of slot 3 becomes the lead: given back
            Hear(lua, From(7, Scene(2, 7, 0, Three, Four)));
            Run(lua, 16);
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("b3, lead off", "3 4")));
            Hear(lua, From(7, Scene(3, 7, 0, lead, Four)));
            Run(lua, 16);
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("lead 7, r3", "4")));
        }

        [Test]
        public void OfTwoLeadsTheFirstCounts()
        {
            var lua = Lua(People);
            Join(lua);
            Row a = Three, b = Four;
            a.Flags = b.Flags = 4;
            Hear(lua, From(7, Scene(1, 7, 0, a, b, Five)));
            Run(lua, 16);
            Assert.That((Calls(lua), Get(lua, "lead_of.slot"), Borrowed(lua)), Is.EqualTo(("lead 7, b5", "3", "5")));
        }

        [TestCase("End", "")]
        [TestCase("EmptyEnd", "")]
        [TestCase("their room", "")]
        [TestCase("left", "")]
        [TestCase("cut off", "")]
        [TestCase("", "state.room.id = 8")]
        [TestCase("", "state.scene.bits = 1")]
        [TestCase("", "state.scene.bits = 4")]
        [TestCase("", "state.scene.bits = 8")]
        [TestCase("", "state.scene.bits = 16")]
        [TestCase("", "state.scene.bits = 32")]
        [TestCase("", "state.scene.bits = 10")]
        [TestCase("", "mirror:reset()")]
        [TestCase("", "mirror:drop(7)")]
        [TestCase("room left", "")]
        [TestCase("room lost", "")]
        public void EveryWayOutGivesEverybodyBackAtOnce(string message, string lines)
        {
            var lua = Lua(People);
            Join(lua);
            var lead = Five;
            lead.Flags = 4;
            Hear(lua, From(7, Scene(1, 7, 0, Three, Four, lead)));
            Run(lua, 16);
            Assert.That((Borrowed(lua), Get(lua, "lead_of ~= nil")), Is.EqualTo(("3 4", "true")));
            Calls(lua);
            switch (message)
            {
                case "End": Hear(lua, From(7, Scene(2, 7, 1, Three, Four))); break;
                case "EmptyEnd": Hear(lua, From(7, Scene(2, 7, 1))); break;
                case "their room": Hear(lua, From(7, Scene(2, 8, 0, Three, Four))); break;
                case "left": Hear(lua, FakeRelay.MemberLeft(7, 0)); break;
                case "cut off": Hear(lua, FakeRelay.Body(0x93, w => { w.Write(7u); w.Write((byte)2); w.Write(30000u); })); break;
                case "room left": Hear(lua, FakeRelay.RoomLeft(0)); break;
                case "room lost": lua.DoString("room:lost('the link closed')"); break;
            }
            lua.DoString(lines);
            Run(lua, 16);
            Assert.That((Borrowed(lua), Get(lua, "lead_of"), Get(lua, "mirror:watching()")), Is.EqualTo(("", "nil", "nil")));
            Assert.That(Calls(lua), Is.EqualTo("lead off, r3, r4"), "each by its slot: Possess may hold others");
            Run(lua, 5000);
            Assert.That(Calls(lua), Is.Empty, "and once");
        }

        /// <summary>We and the friend walk into the next room together, and it has the same person in the same slot: the one
        /// we hold is still the last room's.</summary>
        [Test]
        public void NobodyComesAlongIntoAnotherRoom()
        {
            var lua = Lua(People);
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three)));
            Run(lua, 16);
            lua.DoString("state.room.id = 8");
            Hear(lua, From(7, Scene(2, 8, 0, Three)));
            Run(lua, 16);
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("b3, r3, b3", "3")));
        }

        [Test]
        public void WhoLeavesTheRoomEndsTheirSceneWithTheMessage()
        {
            var lua = Lua(People);
            Join(lua);
            var lead = Five;
            lead.Flags = 4;
            Hear(lua, From(7, Scene(1, 7, 0, Three, lead)));
            Run(lua, 16);
            Hear(lua, FakeRelay.MemberLeft(7, 0));
            Assert.That((Borrowed(lua), Get(lua, "lead_of")), Is.EqualTo(("", "nil")), "not a frame later");
        }

        [Test]
        public void SilenceOfTwoSecondsEndsIt()
        {
            var lua = Lua(People);
            Join(lua);
            for (int i = 0; i < 5; i++) { Hear(lua, From(7, Scene(1, 7, 0, Three))); Run(lua, 1900, 100); }
            Assert.That(Borrowed(lua), Is.EqualTo("3"), "late, not silent");
            Hear(lua, From(7, Scene(1, 7, 0, Three)));
            Run(lua, 2000, 10);
            Assert.That(Borrowed(lua), Is.EqualTo("3"));
            Run(lua, 20, 10);
            Assert.That(Borrowed(lua), Is.Empty);
            Assert.That(Calls(lua), Is.EqualTo("b3, r3"));
        }

        [Test]
        public void WhileOurOwnSceneMayGoOnWeWatchNobodys()
        {
            var lua = Lua(People);
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 200);
            lua.DoString("state.scene.bits = 0");
            for (int i = 0; i < 9; i++) { Hear(lua, From(7, Scene(1, 7, 0, Three))); Run(lua, 100, 10); }
            Assert.That(Calls(lua), Is.Empty);
            for (int i = 0; i < 3; i++) { Hear(lua, From(7, Scene(1, 7, 0, Three))); Run(lua, 100, 10); }
            Assert.That(Calls(lua), Is.EqualTo("b3"));
        }

        /// <summary>A scene that ended while our own ran must not come up out of the old frame that still waited.</summary>
        [Test]
        public void AnOldFrameIsNoScene()
        {
            var lua = Lua(People);
            Join(lua);
            lua.DoString("state.scene.bits = 1");
            Hear(lua, From(7, Scene(1, 7, 0, Three)));
            Run(lua, 3000);
            lua.DoString("state.scene.bits = 0");
            Run(lua, 100);
            Assert.That(Calls(lua), Is.Empty);
        }

        [Test]
        public void AShortLookAtAMenuKeepsTheScene()
        {
            var lua = Lua(People);
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three)));
            Run(lua, 16);
            lua.DoString("state.scene.bits = 2");
            Hear(lua, From(7, Scene(2, 7, 0, Three, Four)));
            Run(lua, 490, 10);
            Assert.That(Calls(lua), Is.EqualTo("b3"), "nobody is touched under a menu");
            lua.DoString("state.scene.bits = 0");
            Run(lua, 10);
            Assert.That(Calls(lua), Is.EqualTo("b4"));
            lua.DoString("state.scene.bits = 2");
            Hear(lua, From(7, Scene(3, 7, 0, Three, Four)));
            Run(lua, 530, 10);
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("r3, r4", "")));
        }

        [Test]
        public void ThePersonsOwnScriptComesFirst()
        {
            var lua = Lua(People);
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three, Four)));
            Run(lua, 16);
            Calls(lua);
            lua.DoString("script[3] = true");
            for (int i = 0; i < 19; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three, Four))); Run(lua, 100, 10); }
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("r3", "4")), "released, and left alone for a while");
            for (int i = 0; i < 3; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three, Four))); Run(lua, 100, 10); }
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("b3", "3 4")));
        }

        [Test]
        public void ARefusedPersonIsAskedForAgainAfterAWhile()
        {
            var lua = Lua(People + "busy[3] = true");
            Join(lua);
            for (int i = 0; i < 30; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three))); Run(lua, 100, 10); }
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("b3?, b3?", "")));
            lua.DoString("busy = {}");
            for (int i = 0; i < 20; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three))); Run(lua, 100, 10); }
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("b3", "3")));
        }

        [Test]
        public void SomebodyWhoComesLaterIsFound()
        {
            var lua = Lua("put(0, 1, { player = true })");
            Join(lua);
            for (int i = 0; i < 10; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three))); Run(lua, 100, 10); }
            Assert.That(Calls(lua), Is.Empty);
            lua.DoString("put(3, 0x2017)");
            for (int i = 0; i < 12; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three))); Run(lua, 100, 10); }
            Assert.That(Calls(lua), Is.EqualTo("b3"));
        }

        /// <summary>Who is in the room is not looked up for every frame, but before somebody is asked for it is.</summary>
        [Test]
        public void WhoBecameThePlayerOrAnotherIsNotAskedFor()
        {
            var lua = Lua(People);
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three)));
            Run(lua, 1100, 10);
            lua.DoString("actors[1].player, actors[3].player = false, true put(5, 0x2020)");
            for (int i = 0; i < 5; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three, Four, Five))); Run(lua, 500, 10); }
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("b3", "3")), "the fake game stops the test at a borrow of either");
        }

        /// <summary>The same when there is not enough to spare for a new look: then nobody is asked, instead of by the old one.</summary>
        [Test]
        public void WithoutTheStepsForALookNobodyIsAskedByAnOldOne()
        {
            var lua = Lua(People);
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three)));
            Run(lua, 1100, 10);
            Assert.That(Calls(lua), Is.EqualTo("b3"));
            lua.DoString("actors[1].player, actors[3].player = false, true put(5, 0x2020)");
            for (int i = 0; i < 5; i++)
            {
                Hear(lua, From(7, Scene(2, 7, 0, Three, Four, Five)));
                lua.DoString("for i = 1, 50 do now = now + 10 mirror:tick(state, 3000) end");
            }
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("", "3")), "the fake game stops the test at a borrow of either");
        }

        /// <summary>A look that was begun, and then there was nothing to spare for a second: it is as old as its beginning.</summary>
        [Test]
        public void ALookThatWasLeftHalfDoneIsBegunAgain()
        {
            var lua = Lua(People + "for i = 6, 62 do put(i, 0x2100 + i) end");
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three, Four, Five)));
            lua.DoString("for most = 3000, 6000, 20 do now = now + 1 mirror:tick(state, most) if mirror.view then break end end");
            Assert.That((Get(lua, "mirror.view ~= nil"), Calls(lua)), Is.EqualTo(("true", "")), "half done");
            lua.DoString("put(3, 0x2099) actors[1].player, actors[3].player = false, true for i = 1, 100 do now = now + 10 mirror:tick(state, 0) end");
            Run(lua, 300);
            Assert.That(Calls(lua), Is.EqualTo("b5"), "the fake game stops the test at a borrow of 3 or 4");
        }

        [Test]
        public void OneSceneAtATime()
        {
            var lua = Lua(People);
            Join(lua, 3, 5);
            void Both(bool five = true, bool seven = true, bool three = false)
            {
                if (seven) Hear(lua, From(7, Scene(1, 7, 0, Three)));
                if (five) Hear(lua, From(5, Scene(1, 7, 0, Four)));
                if (three) Hear(lua, From(3, Scene(1, 7, 0, Five)));
                Run(lua, 64);
            }
            Both();
            Assert.That((Calls(lua), Get(lua, "mirror:watching()")), Is.EqualTo(("b4", "5")), "the lowest player's");
            for (int i = 0; i < 10; i++) Both(three: true);
            Assert.That((Calls(lua), Get(lua, "mirror:watching()")), Is.EqualTo(("", "5")), "and it is watched to its end");
            Hear(lua, From(5, Scene(1, 7, 1)));
            Both(five: false, three: true);
            Assert.That((Calls(lua), Borrowed(lua), Get(lua, "mirror:watching()")), Is.EqualTo(("b5, r4", "5", "3")), "straight to the next one: nobody goes to rest between");
        }

        [Test]
        public void WhoSendsNonsenseIsNotWatched()
        {
            var lua = Lua(People);
            Join(lua, 5);
            var nan = Three;
            nan.X = float.NaN;
            byte[] cut = Scene(1, 7, 0, Three).Take(47).ToArray();
            foreach (byte[] bad in new[] { Scene(1, 7, 0, nan), Scene(1, 7, 2, Three), Scene(1, 7, 0, Three, Three), cut })
            {
                for (int i = 0; i < 20; i++) { Hear(lua, From(5, bad), From(7, Scene(1, 7, 0, Three))); Run(lua, 64); }
                Assert.That((Calls(lua), Get(lua, "mirror:watching()")), Is.EqualTo(("b3", "7")), FakeRelay.Hex(bad));
                for (int i = 0; i < 30; i++) { Hear(lua, From(7, bad)); Run(lua, 64); }
                Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("", "3")), "one bad frame changes nothing");
                for (int i = 0; i < 5; i++) { Hear(lua, From(7, bad)); Run(lua, 64); }
                Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("r3", "")), "but nobody is kept with them");
                Run(lua, 2500);
            }
            // a spectator's game is not one to show, our own frames never come back, a stranger is nobody
            Hear(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(5, "Wakka", spectator: 1)));
            Hear(lua, From(5, Scene(1, 7, 0, Three)), From(9, Scene(1, 7, 0, Three)), From(77, Scene(1, 7, 0, Three)));
            Run(lua, 500);
            Assert.That(Calls(lua), Is.Empty);
        }

        [Test]
        public void WhoOnlyWatchesFromNowOnHasNoSceneToShow()
        {
            var lua = Lua(People);
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three)));
            Run(lua, 16);
            Hear(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Yuna", spectator: 1)));
            for (int i = 0; i < 10; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three))); Run(lua, 100, 10); }
            Assert.That((Calls(lua), Get(lua, "mirror:watching()")), Is.EqualTo(("b3, r3", "nil")), "at once, and not again");
        }

        /// <summary>Good frames between bad ones would else make our people jump in and out of a scene all the time.</summary>
        [Test]
        public void WhoSentNonsenseIsLeftAloneForAWhile()
        {
            var lua = Lua(People);
            Join(lua);
            var nan = Three;
            nan.X = float.NaN;
            Hear(lua, From(7, Scene(1, 7, 0, nan)));
            Run(lua, 16);
            for (int i = 0; i < 19; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three))); Run(lua, 100, 10); }
            Assert.That(Calls(lua), Is.Empty);
            for (int i = 0; i < 2; i++) { Hear(lua, From(7, Scene(2, 7, 0, Three))); Run(lua, 100, 10); }
            Assert.That(Calls(lua), Is.EqualTo("b3"));
        }

        /// <summary>What we knew of the last room is worth nothing in the next one: neither who stood where a moment ago (the
        /// fake game stops the test at a borrow of somebody who is not there), nor who was not free there.</summary>
        [Test]
        public void ALookAndARefusalOfTheLastRoomAreForgotten()
        {
            var lua = Lua(People + "busy[4] = true");
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three, Four)));
            Run(lua, 16);
            Assert.That(Calls(lua), Is.EqualTo("b3, b4?"));
            lua.DoString("state.room.id, busy = 8, {} put(3, 0x2099)");
            Hear(lua, From(7, Scene(2, 8, 0, Three, Four)));
            Run(lua, 16);
            Assert.That(Calls(lua), Is.EqualTo("r3, b4"));
        }

        [Test]
        public void TheLastSendersFigureIsItsOwnAgainWhenAnothersSceneIsShown()
        {
            var lua = Lua(People + "leads = {} deps.lead = function(id, row) leads[id] = row end");
            Join(lua, 5);
            var lead = Three;
            lead.Flags = 4;
            Hear(lua, From(5, Scene(1, 7, 0, lead)));
            Run(lua, 16);
            Assert.That(Get(lua, "whole(leads)"), Is.EqualTo("5"));
            Hear(lua, From(5, Scene(2, 7, 1)), From(7, Scene(1, 7, 0, lead)));
            Run(lua, 16);
            Assert.That((Get(lua, "whole(leads)"), Get(lua, "mirror:watching()")), Is.EqualTo(("7", "7")));
        }

        /// <summary>Anything in any order: the fake game stops the test at a wrong call, and what the mirror believes to
        /// hold is what is held. Whatever happened, reset() leaves nobody behind.</summary>
        [Test]
        public void InAnyOrderNobodyIsLeftBehind([Values(1, 2, 3)] int seed)
        {
            var lua = Lua(People + "for i = 6, 30 do put(i, 0x2017 + i) end");
            var random = new System.Random(seed);
            uint[] others = { 3, 5, 7 };
            Join(lua, 3, 5);
            int most = 0;
            for (int i = 0; i < 1500; i++)
            {
                uint who = others[random.Next(3)];
                switch (random.Next(14))
                {
                    case 0: Hear(lua, From(who, Scene(1, 7, 1))); break;
                    case 1: lua.DoString("state.scene.bits = " + new[] { 1, 2, 4, 8, 16, 32 }[random.Next(6)]); break;
                    case 2: lua.DoString("state.room.id = " + random.Next(7, 9)); break;
                    case 3: lua.DoString($"script[{random.Next(3, 31)}] = true"); break;
                    case 4: lua.DoString($"busy[{random.Next(3, 31)}] = {(random.Next(2) == 0 ? "true" : "nil")}"); break;
                    case 5: Hear(lua, FakeRelay.MemberLeft(who, 0), FakeRelay.MemberJoined(new FakeRelay.Member(who, "Again"))); break;
                    case 6: if (random.Next(5) == 0) { Hear(lua, FakeRelay.RoomLeft(0)); Run(lua, 16); Assert.That(Borrowed(lua), Is.Empty); Join(lua, 3, 5); } break;
                    default:
                        lua.DoString("state.scene.bits = 0");
                        var rows = Enumerable.Range(3, 28).Where(_ => random.Next(3) > 0).Select(s => new Row((byte)s, (ushort)(s < 6 ? 0x2014 + s : 0x2017 + s), i, flags: (byte)(random.Next(20) == 0 ? 4 : 0))).ToArray();
                        Hear(lua, From(who, Scene((uint)i, 7, 0, rows)));
                        break;
                }
                Run(lua, random.Next(1, 200));
                lua.DoString("for slot in pairs(borrowed) do assert(mirror:has(slot), 'forgotten: ' .. slot) end for slot in pairs(mirror.borrowed) do assert(borrowed[slot], 'believed: ' .. slot) end");
                most = Math.Max(most, Borrowed(lua).Split(' ').Length);
            }
            Assert.That(most, Is.GreaterThan(10));
            lua.DoString("mirror:reset()");
            Assert.That((Borrowed(lua), Get(lua, "lead_of")), Is.EqualTo(("", "nil")));
        }

        // ---- what a frame of it takes --------------------------------------------------------------------------------

        /// <summary>The steps of `frame()` in a frame handler of its own: the most and the mean of <paramref name="frames"/>
        /// frames, <paramref name="before"/> each of them something outside the count.</summary>
        private static (long Most, long Mean) Steps(ModHost host, int frames, Action<int> before = null)
        {
            long most = 0, all = 0;
            for (int i = 0; i < frames; i++)
            {
                before?.Invoke(i);
                host.Fire(ModEvent.Frame, 0.016);
                Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
                long steps = host.Find(Id).Budget.Steps;
                most = Math.Max(most, steps);
                all += steps;
            }
            return (most, all / frames);
        }

        /// <summary>48 people (or more) and the player, as FFXU's own ffxu.field.actors() gives and charges them.</summary>
        private sealed class Crowded : ModNetServices, IModFieldActors
        {
            public int People = 48;
            public void FieldActors(List<ModActor> into)
            {
                for (int i = 0; i < People; i++) into.Add(new ModActor { Slot = i, Id = 0x2001 + i, Model = "n001", X = i, Motion = 7 });
                into.Add(new ModActor { Slot = 100, Id = 1, Model = "c001", Player = true });
            }
        }

        /// <summary>The game's side at its price: the adapter the libraries need for API 69 (REPORT.md, the table), over calls
        /// that charge what API 69's own do, and a message sent as main.lua sends one. Each frame ticks one library with
        /// `most`, or only reads the poses that came (`reading`).</summary>
        private const string Priced = @"
local actor = { -- ffxu.field's of API 69
  borrow = function(slot, id) charge(32) return true end,
  pose = function(slot, p) charge(24) return assert(p.x and p.yaw) and true end,
  release = function(slot) charge(8) return true end,
}
deps.clock_ms = function() charge(2) return now end
deps.actors = ffxu.field.actors
deps.borrow = function(slot, key)
  if possess and possess:has(slot) then return false end
  if refuse and slot % refuse == 0 then return false end
  borrowed[slot] = key
  return actor.borrow(slot, key)
end
deps.pose = function(slot, row)
  local p = { x = row.x, y = row.y, z = row.z, yaw = row.yaw, motion = row.motion, frame = math.min(row.frame, 1e6), hidden = row.hidden }
  if row.clip and row.loops >= 0 and row.clip_end <= 1e6 then p.clip_start, p.clip_end, p.loops = row.clip_start, row.clip_end, row.loops end
  if lost and slot % lost == 0 then return false end
  return actor.pose(slot, p)
end
deps.release = function(slot) borrowed[slot] = nil return actor.release(slot) end
deps.lead = function(id, row) if row then charge(4) lead_of = { room = 7, x = row.x, y = row.y, z = row.z, facing = row.yaw, speed = 0, gait = -1, t = row.t } end end
deps.send = function(m) local body = proto.encode(m) charge(8 + #body / 16) sent[1] = m return true end
deps.taken = function(slot) return mirror:has(slot) end
deps.set_leader_hidden = function(on) charge(8) hidden = on return true end
deps.borrow_npc = function(slot, key)
  if refuse and slot % refuse == 0 then return false end
  npc[slot] = key
  return actor.borrow(slot, key)
end
deps.pose_npc = function(slot, p)
  local gait = p.gait
  if gait < 0 then gait = math.min(p.speed / 1.5, 200) end
  if lost and slot % lost == 0 then return false end
  return actor.pose(slot, { x = p.x, y = p.y, z = p.z, yaw = p.facing, gait = gait })
end
deps.release_npc = function(slot) npc[slot] = nil return actor.release(slot) end
ffxu.on('frame', function()
  now = now + 16
  if reading then room:newest(Pose.CHANNEL, heard) elseif walking then counted = possess:tick(state, most) else counted = mirror:tick(state, most) end
end)
";

        private ModHost LoadPriced(string more = "", int people = 48)
        {
            ModHost host = null;
            var services = new Crowded { People = people };
            // (main.lua runs in Load: `charge` is there from its first line)
            host = Load("function charge() end\n" + World + Npcs + Priced + more, services);
            host.Find(Id).Script.Globals["charge"] = DynValue.NewCallback((c, a) => { host.Find(Id).Budget.Charge((long)a[0].Number); return DynValue.True; }, "charge");
            return host;
        }

        [Test]
        public void AHundredFramesAtOnceAreOneAndAFramesWorkIsBounded()
        {
            var host = LoadPriced();
            var lua = host.Find(Id).Script;
            var all = Everybody;
            Join(lua, all.Skip(1).ToArray());
            var good = Crowd(48).Select(a => { a.Flags = 0; return a; }).ToArray();
            var nan = good.ToArray();
            nan[47].Z = float.NaN;
            var kinds = new (string Name, Func<int, int, byte[]> Body)[]
            {
                ("48 actors", (i, k) => From(all[0], Scene((uint)k, 7, 0, good))),
                ("48 actors, the last one nowhere", (i, k) => From(all[0], Scene((uint)k, 7, 0, nan))),
                ("49 actors", (i, k) => From(all[0], Scene((uint)k, 7, 0, 49, 1, Crowd(49)))),
                ("from everybody", (i, k) => From(all[k % 15], Scene((uint)k, 7, 0, good))),
                ("good and bad from everybody", (i, k) => From(all[k % 15], Scene((uint)k, 7, (byte)((i + k) % 3 == 0 ? 1 : 0), (i + k) % 2 == 0 ? good : nan))),
                ("everybody in another room", (i, k) => From(all[k % 15], Scene((uint)k, 8, 0, good))),
            };
            long over = 0;
            bool played = false;
            foreach (var (name, body) in kinds)
            {
                Steps(host, 2);
                var (most, mean) = Steps(host, 40, i => Hear(lua, Enumerable.Range(0, 100).Select(k => body(i, k)).ToArray()));
                TestContext.Out.WriteLine($"100 frames of {name}: most {most} steps in a tick, mean {mean}");
                over = Math.Max(over, most);
                played |= Get(lua, "whole(borrowed)") != "";
            }
            Assert.That(over, Is.LessThanOrEqualTo(int.Parse(Get(lua, "Mirror.WORK"))), "a frame of the whole mod has 20,000");
            Assert.That(played, Is.True, "somebody played");
        }

        [Test]
        public void SendingACrowdIsBoundedToo()
        {
            var host = LoadPriced();
            var lua = host.Find(Id).Script;
            Join(lua);
            var (most, mean) = Steps(host, 100);
            TestContext.Out.WriteLine($"nothing going on: most {most} steps, mean {mean}");
            Assert.That(most, Is.LessThan(500));
            lua.DoString("state.scene.bits = 4");
            (most, mean) = Steps(host, 200);
            TestContext.Out.WriteLine($"sending 48 of 49 actors: most {most} steps, mean {mean}");
            Assert.That(most, Is.LessThanOrEqualTo(int.Parse(Get(lua, "Mirror.WORK"))));
            Assert.That(Get(lua, "#sent[1].payload"), Is.EqualTo("1881"));
        }

        private static readonly uint[] Everybody = { 7, 1, 2, 3, 4, 5, 6, 8, 10, 11, 12, 13, 14, 15, 16 };

        /// <summary>What a tick was given is what it takes, API 69's charges and the adapter included, whatever the scene does.
        /// Only giving everybody back is never put off: FLOOR.</summary>
        [Test]
        public void TheMirrorTakesNoMoreThanItIsGiven([Values(-1, 0, 1500, 3000, 5200)] int given, [Values(48, 63)] int people)
        {
            var host = LoadPriced(given < 0 ? "" : "most = " + given, people);
            var lua = host.Find(Id).Script;
            Join(lua, Everybody.Skip(1).ToArray());
            int least = int.Parse(Get(lua, "Mirror.LEAST")), work = int.Parse(Get(lua, "Mirror.WORK")), floor = int.Parse(Get(lua, "Mirror.FLOOR"));
            int most = given < 0 ? work : given;
            Row Play(Row a, int i) { a.Flags = (byte)(a.Flags & ~4); return a; }
            var cast = Crowd(48).Select(Play).ToArray();
            var half = cast.Where((a, i) => i % 2 == 0).ToArray();
            var other = cast.Select(a => { a.Slot += 1; a.Key += 1; return a; }).Where(a => a.Slot < 48).ToArray();
            var led = cast.Select((a, i) => { if (i == 9) a.Flags |= 4; return a; }).ToArray();
            long worst = 0;
            void Ticks(string what, int n, Action<int> before)
            {
                long top = 0;
                double spare = double.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    int held = Get(lua, "whole(borrowed)").Split(' ').Length;
                    long steps = Steps(host, 1, _ => before(i)).Most;
                    top = Math.Max(top, steps);
                    double counted = lua.Globals.Get("counted").Number;
                    spare = Math.Min(spare, counted - steps);
                    Assert.That(steps, Is.LessThanOrEqualTo(counted), $"{what}, tick {i}: more than it counted, {held} held");
                    Assert.That(steps, Is.LessThanOrEqualTo(Math.Max(lua.Globals.Get("most") is var now && now.IsNil() ? work : now.Number, floor)), $"{what}, tick {i}: given {most}, {held} held");
                }
                TestContext.Out.WriteLine($"{people} people, given {most}, {what}: most {top} steps in a tick, {spare} under its own count at least");
                worst = Math.Max(worst, top);
            }
            Ticks("nobody plays", 10, i => { });
            Assert.That(lua.Globals.Get("counted").Number, Is.LessThan(600), "and says so, for main.lua to go by");
            Ticks("a scene of 48", 60, i => Hear(lua, From(7, Scene((uint)i, 7, 0, cast))));
            int borrowed = Get(lua, "whole(borrowed)").Split(' ').Length;
            Ticks("everybody sends", 60, i => Hear(lua, Everybody.Select(id => From(id, Scene((uint)i, 7, 0, led))).ToArray()));
            Ticks("half of them go and come", 90, i => Hear(lua, From(7, Scene((uint)i, 7, 0, i / 30 % 2 == 0 ? half : cast))));
            Ticks("the slots change hands", 90, i => Hear(lua, From(7, Scene((uint)i, 7, 0, i / 30 % 2 == 0 ? other : cast))));
            Ticks("a scene starts and ends all the time", 120, i => Hear(lua, From(7, Scene((uint)i, 7, (byte)(i % 20 == 19 ? 1 : 0), i % 20 == 19 ? new Row[0] : cast))));
            if (most >= least)
            {
                foreach (string way in new[] { "", "state.scene.bits = 1", "state.room.id = 8" })
                {
                    lua.DoString("most = " + (given < 0 ? "nil" : given.ToString()));
                    Ticks("a scene of 48 again", 60, i => Hear(lua, From(7, Scene((uint)i, 7, 0, led))));
                    Assert.That((Get(lua, "whole(borrowed)").Split(' ').Length, Get(lua, "mirror.lead")), Is.EqualTo((47, "7")));
                    lua.DoString("most = 0");
                    Ticks("nothing to spare all at once, and it is over: " + way, 1, i => { lua.DoString(way); Hear(lua, From(7, Scene(1, 7, (byte)(way == "" ? 1 : 0)))); });
                    Assert.That(Get(lua, "whole(borrowed)"), Is.Empty, way);
                    lua.DoString("state.scene.bits, state.room.id = 0, 7");
                    Ticks("", 1, i => { });
                }
                lua.DoString("most = " + (given < 0 ? "nil" : given.ToString()));
            }
            lua.DoString("lost = 3");
            Ticks("a third is taken back by their scripts", 200, i => Hear(lua, From(7, Scene((uint)i, 7, 0, cast))));
            lua.DoString("lost, refuse = nil, 2");
            Ticks("half of them are refused", 200, i => Hear(lua, From(7, Scene((uint)i, 7, 0, cast))));
            lua.DoString("refuse = nil");
            Ticks("a battle now and then", 120, i => { lua.DoString("state.scene.bits = " + (i % 40 == 39 ? 1 : 0)); Hear(lua, From(7, Scene((uint)i, 7, 0, cast))); });
            Ticks("our own scene begins in the middle of theirs", 200, i => { lua.DoString("state.scene.bits = " + (i % 100 < 60 ? 0 : 4)); Hear(lua, From(7, Scene((uint)i, 7, 0, cast))); });
            lua.DoString("state.scene.bits = 0");
            Ticks("everybody at once, and then nobody", 200, i => { if (i < 60) Hear(lua, Everybody.Select(id => From(id, Scene((uint)i, 7, 0, led))).ToArray()); });
            lua.DoString("state.scene.bits = 4 sent[1] = nil");
            Ticks("our own scene", 200, i => { });
            Assert.That(Get(lua, "sent[1] and #sent[1].payload"), Is.EqualTo(most >= least ? "1881" : "nil"), "it goes out whole from LEAST on");
            Ticks("our own scene ends and begins", 200, i => lua.DoString("state.scene.bits = " + (i % 20 == 19 ? 1 : 4)));
            Assert.That(borrowed, Is.EqualTo(most >= least ? 48 : 1), "and everybody plays from LEAST on (1: nobody)");
            TestContext.Out.WriteLine($"{people} people, given {most}: most {worst} steps in a tick (LEAST {least}, WORK {work})");
        }

        /// <summary>One frame of 48, and nothing after it: read and played over several ticks, all of it.</summary>
        [Test]
        public void ASingleCrowdedFrameIsPlayedWhole()
        {
            var lua = Lua("for i = 0, 47 do put(i, 0x2001 + i) end put(60, 1, { player = true })");
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Crowd(48).Select(a => { a.Flags = 0; return a; }).ToArray())));
            Run(lua, 16);
            Assert.That(Calls(lua), Is.Empty, "nobody moves before all are read");
            Run(lua, 16 * 7);
            Assert.That(Calls(lua).Split(',').Length, Is.EqualTo(48));
            Run(lua, 1500);
            Assert.That(Calls(lua), Is.Empty);
        }

        /// <summary>With LEAST to spare a scene comes through, in several ticks; with less it waits. Everybody goes back at once in
        /// any case, and an End is heard.</summary>
        [Test]
        public void WithNothingToSpareNobodyIsBorrowedAndEverybodyStillGoesBack()
        {
            var lua = Lua(People);
            Join(lua);
            void Ticks(int n, string most) => lua.DoString($"for i = 1, {n} do now = now + 16 mirror:tick(state, {most}) end");
            Hear(lua, From(7, Scene(1, 7, 0, Three, Four)));
            Ticks(20, "0");
            Assert.That(Calls(lua), Is.Empty);
            Ticks(20, "-1000");
            Assert.That(Calls(lua), Is.Empty);
            Ticks(4, "Mirror.LEAST");
            Assert.That(Calls(lua), Is.EqualTo("b3, b4"));
            Hear(lua, From(7, Scene(2, 7, 1)));
            Ticks(1, "0");
            Assert.That(Calls(lua), Is.EqualTo("r3, r4"));
        }

        // ---- walking as somebody of the room -------------------------------------------------------------------------

        /// <summary>The game's side of lib/possess.lua, as strict as the one above: h1 and h0 hide and show the player.
        /// The others' Poses come by the relay and are read by lib/pose.lua.</summary>
        private const string Npcs = @"
Possess = require('lib.possess')
hidden, npc, npc_at, npc_busy, npc_script, mirrored, changes = false, {}, {}, {}, {}, {}, 0
deps.set_leader_hidden = function(on)
  assert(type(on) == 'boolean')
  if on and hide_no or not on and show_no then calls[#calls + 1] = on and 'h1?' or 'h0?' return false end
  hidden = on
  calls[#calls + 1] = on and 'h1' or 'h0'
  return true
end
deps.borrow_npc = function(slot, key)
  local a
  for _, x in ipairs(actors) do if x.slot == slot then a = x end end
  assert(a and a.id == key and not a.player, 'borrowed somebody who is not there: ' .. slot)
  assert(not npc[slot], 'borrowed twice: ' .. slot)
  if npc_busy[slot] then calls[#calls + 1] = 'b' .. slot .. '?' return false end
  npc[slot], calls[#calls + 1] = key, 'b' .. slot
  return true
end
deps.pose_npc = function(slot, p)
  assert(npc[slot], 'moved without being borrowed: ' .. slot)
  if npc_script[slot] then npc_script[slot] = nil return false end
  npc_at[slot] = { x = p.x, y = p.y, z = p.z, facing = p.facing, speed = p.speed, gait = p.gait, t = p.t }
  return true
end
deps.release_npc = function(slot)
  assert(npc[slot], 'released without being borrowed: ' .. slot)
  npc[slot], calls[#calls + 1] = nil, 'r' .. slot
end
deps.taken = function(slot) return mirrored[slot] == true end
deps.changed = function() changes = changes + 1 end
possess = Possess.new(room, deps)
room:open(Pose.CHANNEL, Pose.KIND, Pose.MOST)
on = { joined = function() possess:reset() end, left = function() possess:reset() end, member_left = function(m) possess:drop(m.id) end }
function heard(member, body)
  local r = ffxu.bytes.reader(body)
  r:skip(23)
  local p = Pose.decode(r:bytes(r:u32()))
  if p then p.t = now possess:heard(member.id, p) end
end
function walk(ms, step)
  local to = now + ms
  while now < to do
    now = math.min(now + (step or 16), to)
    room:newest(Pose.CHANNEL, heard)
    possess:tick(state)
  end
end
";

        private const string Villagers = "put(0, 1, { player = true }) put(3, 0x2017, { x = 10 }) put(4, 0x2018, { x = 20 }) put(5, 0x2019, { x = 30 }) ";
        private Script Village(string more = "") => Load(World + Npcs + Villagers + more).Find(Id).Script;
        private static void Walk(Script lua, int ms, int step = 16) => lua.DoString($"walk({ms}, {step})");
        private static string StepIn(Script lua, string slot = "nil") => Get(lua, $"select(2, possess:step_in(state, {slot})) or 'ok'");
        /// <summary>Whom we walk as, whether our own character is hidden, and who is borrowed.</summary>
        private static (string, string, string) Now(Script lua) => (Get(lua, "table.concat({ possess:fields() }, ' ')"), Get(lua, "hidden"), Get(lua, "whole(npc)"));
        private static readonly (string, string, string) Ourselves = ("255 0", "false", "");

        /// <summary>A Pose of a member's, who walks as somebody unless <paramref name="slot"/> is 255.</summary>
        private byte[] Pose(uint member, byte slot = 255, ushort key = 0, float x = 0, float z = 0, ushort room = 7, byte state = 0, float gait = 16)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1); w.Write(1u); w.Write(room);
                foreach (float v in new[] { x, -1, z, 0.5f, 24 }) w.Write(v);
                w.Write((byte)0); w.Write(state); w.Write((ushort)1); w.Write(gait); w.Write((byte)0); w.Write(slot); w.Write(key); w.Write((byte)0);
            }
            return FakeRelay.Relayed(member, 1, 1, _seq++, stream.ToArray());
        }

        [Test]
        public void ThePoseSaysWhomWeWalkAs()
        {
            var lua = Village();
            Join(lua);
            Walk(lua, 16);
            string pose = "Pose.encode{ tick = 1, room = 7, x = 1, y = 2, z = 3, facing = 0.5, speed = 4, anim = 0, state = 0, model = 1, gait = 5 }";
            string Stamped() => FakeRelay.Hex(lua.DoString($"return Possess.stamp({pose}, possess:fields())").String);
            string plain = FakeRelay.Hex(lua.DoString("return " + pose).String);
            Assert.That(Stamped(), Is.EqualTo(plain), "nobody: 255 and 0, as lib/pose.lua writes it");
            Assert.That(StepIn(lua), Is.EqualTo("ok"));
            Assert.That(Stamped(), Is.EqualTo(plain.Substring(0, 72) + "031720" + "00"), "slot at 36, key at 37, and nothing else changed");
            Assert.That(Get(lua, $"Pose.decode(Possess.stamp({pose}, 127, 65535)).slot"), Is.EqualTo("127"));
        }

        [Test]
        public void SteppingInTakesTheNearestAndHidesUs()
        {
            var lua = Village();
            Join(lua);
            Walk(lua, 16);
            Assert.That(StepIn(lua), Is.EqualTo("ok"));
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("b3, h1", ("3 8215", "true", "3"))));
            Assert.That(StepIn(lua), Is.Not.EqualTo("ok"), "one at a time");
            lua.DoString("state.leader.x, state.leader.y, state.leader.z, state.leader.yaw, state.leader.speed, state.leader.gait, state.speed = 7, -3, 9, 1.5, 24, 16, 2");
            Walk(lua, 16);
            Assert.That(Get(lua, "table.concat({ npc_at[3].x, npc_at[3].y, npc_at[3].z, npc_at[3].facing, npc_at[3].speed, npc_at[3].gait }, ' ')"), Is.EqualTo("7 -3 9 1.5 48 16"), "they walk where we walk");
            Assert.That(Get(lua, "npc_at[3].t"), Is.EqualTo("nil"), "at once: nothing to play out");
            Walk(lua, 60000, 100);
            Assert.That(Calls(lua), Is.Empty, "and for as long as we like");
            lua.DoString("possess:step_out()");
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("h0, r3", Ourselves)));
            lua.DoString("possess:step_out()");
            Walk(lua, 1000);
            Assert.That(Calls(lua), Is.Empty);
            Assert.That(Get(lua, "changes"), Is.EqualTo("2"), "in and out");
            Assert.That(StepIn(lua, "5"), Is.EqualTo("ok"));
            Assert.That(Calls(lua), Is.EqualTo("b5, h1"), "or the one who was asked for");
        }

        [TestCase(40f, 0f, 0f, true)]
        [TestCase(0f, 0f, -40f, true)]
        [TestCase(24f, 0f, 32f, true)]
        [TestCase(24f, 500f, 32f, true)] // on the flat: a stair is no distance
        [TestCase(40.01f, 0f, 0f, false)]
        [TestCase(24.1f, 0f, 32f, false)]
        [TestCase(0f, 0f, -41f, false)]
        [TestCase(float.NaN, 0f, 0f, false)]
        public void WhoIsWithinFortyUnitsCanBeWalkedAs(float x, float y, float z, bool can)
        {
            string N(float v) => float.IsNaN(v) ? "0 / 0" : v.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var lua = Lua(Npcs + $"put(0, 1, {{ player = true }}) put(3, 0x2017, {{ x = 100 + {N(x)}, y = {N(y)}, z = 200 + {N(z)} }}) state.leader.x, state.leader.z = 100, 200");
            Join(lua);
            Walk(lua, 16);
            Assert.That(StepIn(lua) == "ok", Is.EqualTo(can));
            Assert.That(StepIn(lua, "3") == "ok", Is.False);
            Assert.That(Now(lua), Is.EqualTo(can ? ("3 8215", "true", "3") : Ourselves));
        }

        [TestCase("actors[2].hidden = true")]
        [TestCase("actors[2].player = true")]
        [TestCase("actors[2].id = 1", Description = "the player's double")]
        [TestCase("actors[2].id = 0x65", Description = "the player's detailed double")]
        [TestCase("actors[2].id = 0x1005", Description = "a monster")]
        [TestCase("actors[2].id = 0x3005", Description = "a thing")]
        [TestCase("actors[2].id = 0", Description = "a key of 0 means nobody on the wire")]
        [TestCase("actors[2].slot = 128", Description = "past what a Pose can say")]
        [TestCase("actors[2].slot = 255")]
        [TestCase("mirrored[3] = true", Description = "plays a part in a scene")]
        [TestCase("npc_busy[3] = true")]
        [TestCase("hide_no = true")]
        [TestCase("state.scene.bits = 1")]
        [TestCase("state.scene.bits = 2")]
        [TestCase("state.scene.bits = 4")]
        [TestCase("state.scene.bits = 8")]
        [TestCase("state.scene.bits = 16")]
        [TestCase("state.scene.bits = 32 state.leader = {}")]
        [TestCase("room.replaying = true")]
        [TestCase("room:lost('gone')")]
        public void WhoCannotBeWalkedAs(string lines)
        {
            var lua = Lua(Npcs + "put(0, 1, { player = true }) put(3, 0x2017, { x = 10 })");
            Join(lua);
            Walk(lua, 16);
            lua.DoString(lines);
            foreach (string slot in new[] { "nil", "3", "actors[2].slot", "99" })
            {
                string why = StepIn(lua, slot);
                Assert.That(why, Is.Not.EqualTo("ok").And.Not.Empty);
                Assert.That(Now(lua), Is.EqualTo(Ourselves), slot);
            }
            Walk(lua, 100);
            Assert.That(Now(lua), Is.EqualTo(Ourselves));
        }

        [Test]
        public void TheNearestWhoCanBeIsOffered()
        {
            var lua = Village("actors[2].hidden = true npc_busy[4] = true put(6, 6, { x = 25 })");
            Join(lua, 5);
            Hear(lua, Pose(5, 6, 6));
            Walk(lua, 16);
            Assert.That(Get(lua, "possess:nearest(state).slot .. ' ' .. possess:nearest(state).distance"), Is.EqualTo("4 20"));
            Calls(lua);
            Assert.That(StepIn(lua), Is.Not.EqualTo("ok"), "only the game knows who is busy");
            lua.DoString("mirrored[4] = true");
            Assert.That(Get(lua, "possess:nearest(state).slot"), Is.EqualTo("5"), "past Lulu, whom somebody walks as");
            lua.DoString("for _, a in ipairs(actors) do a.x = 41 end");
            Assert.That(Get(lua, "select(2, possess:nearest(state))"), Does.Contain("near"));
            lua.DoString("actors = {}");
            Assert.That(Get(lua, "possess:nearest(state)"), Is.EqualTo("nil"));
        }

        [TestCase("state.scene.bits = 1")]
        [TestCase("state.scene.bits = 2")]
        [TestCase("state.scene.bits = 4")]
        [TestCase("state.scene.bits = 8")]
        [TestCase("state.scene.bits = 16")]
        [TestCase("state.scene.bits = 32 state.leader = {}")]
        [TestCase("state.room.id = 8")]
        [TestCase("npc_script[3] = true npc_script[4] = true")]
        [TestCase("possess:reset()")]
        [TestCase("possess:step_out()")]
        [TestCase("room.replaying = true")]
        [TestCase("hear(left)")]
        [TestCase("room:lost('the link closed')")]
        public void EveryWayOutShowsUsAndGivesThemBack(string way)
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018, 20));
            Walk(lua, 16);
            StepIn(lua);
            Assert.That(Now(lua), Is.EqualTo(("3 8215", "true", "3 4")), "we as one, a friend as another");
            lua.Globals["left"] = FakeRelay.Text(FakeRelay.RoomLeft(0));
            lua.DoString(way);
            if (way.Contains("script")) Hear(lua, Pose(5, 4, 0x2018, 20));
            Walk(lua, way.EndsWith("bits = 2") ? 540 : 16, 10);
            Assert.That(Now(lua), Is.EqualTo(way.Contains("step_out") ? ("255 0", "false", "4") : Ourselves));
            Walk(lua, 1000);
            Assert.That(Get(lua, "hidden"), Is.EqualTo("false"));
            Assert.That(Get(lua, "table.concat({ possess:fields() }, ' ')"), Is.EqualTo("255 0"), "nobody steps back in by itself");
        }

        [Test]
        public void AGameThatWillNotShowUsIsAskedUntilItDoes()
        {
            var lua = Village();
            Join(lua);
            Walk(lua, 16);
            StepIn(lua);
            lua.DoString("show_no = true");
            Hear(lua, FakeRelay.RoomLeft(0));
            Walk(lua, 100);
            Assert.That((Get(lua, "hidden"), Get(lua, "whole(npc)")), Is.EqualTo(("true", "")));
            lua.DoString("show_no = nil");
            Walk(lua, 16);
            Assert.That(Now(lua), Is.EqualTo(Ourselves), "out of the room too");
            Calls(lua);
            Walk(lua, 1000);
            Assert.That(Calls(lua), Is.Empty);
        }

        // ---- the others, who walk as somebody ------------------------------------------------------------------------

        [Test]
        public void AFriendsPersonWalksWhereTheyWalk()
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018, 77, 88));
            Walk(lua, 16);
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("b4", ("255 0", "false", "4"))), "at any distance; we stay who we are");
            Assert.That(Get(lua, "table.concat({ npc_at[4].x, npc_at[4].y, npc_at[4].z, npc_at[4].facing, npc_at[4].speed, npc_at[4].gait }, ' ')"), Is.EqualTo("77 -1 88 0.5 24 16"));
            Assert.That(Get(lua, "tostring(possess:plays(5)) .. ' ' .. tostring(possess:plays(7)) .. ' ' .. tostring(possess:has(4)) .. ' ' .. tostring(possess:has(3))"), Is.EqualTo("4 nil true false"), "their own figure is not needed");
            Hear(lua, Pose(5, 4, 0x2018, 78, 88));
            Walk(lua, 16);
            Assert.That((Calls(lua), Get(lua, "npc_at[4].x")), Is.EqualTo(("", "78")));
            Hear(lua, Pose(5, 3, 0x2017, 78, 88));
            Walk(lua, 112);
            Assert.That(Calls(lua).Split(',').Select(c => c.Trim()).OrderBy(c => c), Is.EqualTo(new[] { "b3", "r4" }), "another one");
            Hear(lua, Pose(5));
            Walk(lua, 16);
            Assert.That((Calls(lua), Now(lua), Get(lua, "possess:plays(5)")), Is.EqualTo(("r3", Ourselves, "nil")));
        }

        [Test]
        public void TenSecondsWithoutAPoseEndIt()
        {
            var lua = Village();
            Join(lua, 5);
            for (int i = 0; i < 4; i++) { Hear(lua, Pose(5, 4, 0x2018)); Walk(lua, 9000, 100); }
            Assert.That(Calls(lua), Is.EqualTo("b4"));
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 10010, 10);
            Assert.That(Calls(lua), Is.Empty, "ten seconds exactly");
            Walk(lua, 10, 10);
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("r4", Ourselves)));
            Walk(lua, 60000, 100);
            Assert.That(Calls(lua), Is.Empty);
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 16);
            Assert.That(Calls(lua), Is.EqualTo("b4"), "and they are back with the next");
        }

        [TestCase("another room")]
        [TestCase("battle")]
        [TestCase("loading")]
        [TestCase("nobody")]
        [TestCase("left")]
        public void AFriendWhoIsElsewhereGivesThemBack(string where)
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 16);
            Calls(lua);
            Hear(lua, where switch
            {
                "another room" => Pose(5, 4, 0x2018, room: 8), "battle" => Pose(5, 4, 0x2018, state: 1), "loading" => Pose(5, 4, 0x2018, state: 16),
                "nobody" => Pose(5, 4, 0x2018, state: 32), _ => FakeRelay.MemberLeft(5, 1),
            });
            Walk(lua, 16);
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("r4", Ourselves)));
        }

        [Test]
        public void WhoOnlyWatchesWalksAsNobody()
        {
            var lua = Village();
            Join(lua);
            Hear(lua, FakeRelay.MemberJoined(new FakeRelay.Member(5, "Wakka", spectator: 1)), Pose(5, 4, 0x2018));
            Walk(lua, 1500);
            Assert.That((Calls(lua), Get(lua, "possess.count")), Is.EqualTo(("", "0")));
            Hear(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(5, "Wakka")), Pose(5, 4, 0x2018));
            Walk(lua, 100);
            Assert.That(Calls(lua), Is.EqualTo("b4"), "they play now");
            Hear(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(5, "Wakka", spectator: 1)));
            Walk(lua, 16);
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("r4", Ourselves)), "and now they only watch, before any pose says so");
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 1500);
            Assert.That((Calls(lua), Get(lua, "possess.count")), Is.EqualTo(("", "0")));
        }

        /// <summary>The news and their next pose may come in one frame of ours.</summary>
        [Test]
        public void WhoOnlyWatchesFromNowOnGivesTheirPersonBack()
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 100);
            Assert.That(Calls(lua), Is.EqualTo("b4"));
            Hear(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(5, "Wakka", spectator: 1)), Pose(5, 4, 0x2018));
            Walk(lua, 32);
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("r4", Ourselves)));
        }

        /// <summary>A lost link (2) or one that is away (3): their last pose would keep the person standing about for ten seconds.</summary>
        [Test]
        public void WhoIsCutOffWalksAsNobodyUntilTheyAreBack([Values((byte)2, (byte)3)] byte link)
        {
            var lua = Village();
            Join(lua, 5);
            byte[] Link(byte state) => FakeRelay.Body(0x93, w => { w.Write(5u); w.Write(state); w.Write(30000u); });
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 100);
            Hear(lua, Link(1));
            Walk(lua, 100);
            Assert.That(Calls(lua), Is.EqualTo("b4"), "a quiet link is only late");
            Hear(lua, Link(link));
            Walk(lua, 16);
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("r4", Ourselves)));
            Hear(lua, Link(0));
            Walk(lua, 200);
            Assert.That(Calls(lua), Is.EqualTo("b4"));
        }

        private const string CountLooks = "looks = 0 local actors_of = deps.actors deps.actors = function() looks = looks + 1 return actors_of() end ";

        [Test]
        public void ThePeopleOfTheRoomAreNotLookedThroughAllTheTime()
        {
            var lua = Village(CountLooks + "for i = 6, 40 do put(i, 0x2017 + i) end");
            Join(lua, 5);
            for (int i = 0; i < 100; i++) { Hear(lua, Pose(5), Pose(7, 3, 0x2017)); Walk(lua, 50, 10); }
            Assert.That((Get(lua, "looks"), Calls(lua)), Is.EqualTo(("1", "b3")), "once for the one, and never for who walks as nobody");
            lua.DoString("looks = 0");
            for (int i = 0; i < 100; i++) { Hear(lua, Pose(5, 99, 0x2022)); Walk(lua, 50, 10); }
            Assert.That(double.Parse(Get(lua, "looks")), Is.InRange(4, 6), "whom we do not have: once a second, for 5 s");
            lua.DoString("looks = 0");
            for (int i = 0; i < 500; i++) { byte slot = (byte)(6 + i % 30); Hear(lua, Pose(5, slot, (ushort)(0x2017 + slot))); Walk(lua, 10); }
            Assert.That(double.Parse(Get(lua, "looks")), Is.InRange(10, 50), "another one every frame: ten times a second at most, for 5 s");
            Assert.That(Calls(lua).Split(',').Length, Is.GreaterThan(100), "and they do change");
        }

        [Test]
        public void ALookForAFriendThatWasLeftHalfDoneIsBegunAgain()
        {
            var lua = Village("for i = 6, 62 do put(i, 0x2100 + i) end");
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018));
            lua.DoString("room:newest(Pose.CHANNEL, heard) for most = 2000, 6000, 20 do now = now + 1 possess:tick(state, most) if possess.view then break end end");
            Assert.That((Get(lua, "possess.view ~= nil"), Calls(lua)), Is.EqualTo(("true", "")), "half done");
            lua.DoString("put(4, 0x2099) for i = 1, 80 do now = now + 10 possess:tick(state, 0) end");
            Walk(lua, 300);
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("", Ourselves)), "the fake game stops the test at a borrow of 4");
        }

        [Test]
        public void WhatWeKnewOfTheLastRoomsPeopleIsForgotten()
        {
            var lua = Village("npc_busy[4] = true");
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018), Pose(7, 3, 0x2099));
            Walk(lua, 100);
            Assert.That(Calls(lua), Is.EqualTo("b4?"));
            // a look of a moment ago says that slot 3 has 0x2017: the fake game stops the test at a borrow of them
            lua.DoString("state.room.id, npc_busy = 8, {} put(3, 0x2099)");
            Hear(lua, Pose(5, 4, 0x2018, room: 8), Pose(7, 3, 0x2099, room: 8));
            Walk(lua, 32);
            Assert.That(Calls(lua).Split(',').Select(c => c.Trim()).OrderBy(c => c), Is.EqualTo(new[] { "b3", "b4" }), "at once, neither refused nor missing any more");
        }

        [TestCase(4, 0x2099)] // somebody else is in that slot here
        [TestCase(0, 1)] // our own player
        [TestCase(6, 0x65)] // our player's double
        [TestCase(7, 0x1005)] // a monster
        [TestCase(8, 0x2020)] // hidden by our own game
        [TestCase(9, 0x2021)] // plays a part in a scene
        [TestCase(99, 0x2022)] // nobody
        [TestCase(128, 0x2023)]
        [TestCase(4, 0)]
        public void WhomWeDoNotHaveStaysAFigure(byte slot, int key)
        {
            var lua = Village("put(6, 0x65) put(7, 0x1005) put(8, 0x2020, { hidden = true }) put(9, 0x2021) put(128, 0x2023) mirrored[9] = true");
            Join(lua, 5);
            for (int i = 0; i < 5; i++) { Hear(lua, Pose(5, slot, (ushort)key)); Walk(lua, 1000, 50); }
            Assert.That((Calls(lua), Now(lua), Get(lua, "possess:plays(5)")), Is.EqualTo(("", Ourselves, "nil")));
        }

        [TestCase("actors[3].hidden = true")]
        [TestCase("mirrored[4] = true")]
        [TestCase("actors[1].player, actors[3].player = false, true")]
        [TestCase("put(4, 0x2099)")]
        public void WhoCannotBeWalkedAsAnyMoreIsNotAskedFor(string lines)
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 3, 0x2017));
            Walk(lua, 1100);
            Hear(lua, Pose(5));
            Walk(lua, 100);
            Calls(lua);
            lua.DoString(lines);
            for (int i = 0; i < 5; i++) { Hear(lua, Pose(5, 4, 0x2018)); Walk(lua, 500, 10); }
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("", Ourselves)));
        }

        /// <summary>A scene of the same second takes somebody: that is asked at once, not remembered.</summary>
        [Test]
        public void WhoHasJustGotAPartIsNotAskedFor()
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 3, 0x2017));
            Walk(lua, 16);
            Calls(lua);
            lua.DoString("mirrored[4] = true");
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 100);
            Assert.That((Calls(lua), Now(lua)), Is.EqualTo(("r3", Ourselves)));
        }

        [Test]
        public void AFriendsPersonDoesNotComeAlongIntoAnotherRoom()
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 16);
            lua.DoString("state.room.id = 8");
            Hear(lua, Pose(5, 4, 0x2018, room: 8));
            Walk(lua, 16);
            Assert.That((Calls(lua), Get(lua, "whole(npc)")), Is.EqualTo(("b4, r4, b4", "4")), "the next room has its own in that slot");
        }

        [Test]
        public void WhoLeavesTheRoomGivesTheirPersonBackWithTheMessage()
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 16);
            Hear(lua, FakeRelay.MemberLeft(5, 0));
            Assert.That(Now(lua), Is.EqualTo(Ourselves), "not a frame later");
        }

        [Test]
        public void WhoIsBusyIsAskedForAgainAfterTwoSeconds()
        {
            var lua = Village("npc_busy[4] = true");
            Join(lua, 5);
            for (int i = 0; i < 39; i++) { Hear(lua, Pose(5, 4, 0x2018)); Walk(lua, 100, 10); }
            Assert.That(Calls(lua), Is.EqualTo("b4?, b4?"));
            lua.DoString("npc_busy = {}");
            for (int i = 0; i < 5; i++) { Hear(lua, Pose(5, 4, 0x2018)); Walk(lua, 100, 10); }
            Assert.That(Calls(lua), Is.EqualTo("b4"));
            lua.DoString("npc_script[4] = true");
            for (int i = 0; i < 19; i++) { Hear(lua, Pose(5, 4, 0x2018)); Walk(lua, 100, 10); }
            Assert.That(Calls(lua), Is.EqualTo("r4"), "their script took them");
        }

        [Test]
        public void OurOwnSceneAndTalkGiveTheOthersPeopleBackAndAShortMenuDoesNot()
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 16);
            lua.DoString("state.scene.bits = 2");
            Walk(lua, 490, 10);
            Assert.That(Calls(lua), Is.EqualTo("b4"));
            Walk(lua, 30, 10);
            Assert.That(Calls(lua), Is.EqualTo("r4"));
            foreach (int bits in new[] { 1, 4, 8, 16, 32, 10 })
            {
                lua.DoString("state.scene.bits = 0");
                Walk(lua, 10);
                Assert.That(Calls(lua), Is.EqualTo("b4"), "free again");
                lua.DoString("state.scene.bits = " + bits);
                Walk(lua, 10);
                Assert.That(Calls(lua), Is.EqualTo("r4"), "bits " + bits);
            }
        }

        [Test]
        public void TheLowestPlayerKeepsAPersonTwoWant()
        {
            var lua = Village();
            Join(lua, 5, 12);
            Walk(lua, 16);
            StepIn(lua);
            Hear(lua, Pose(12, 3, 0x2017, 50));
            Walk(lua, 1000);
            Assert.That((Calls(lua), Now(lua), Get(lua, "possess:plays(12)")), Is.EqualTo(("b3, h1", ("3 8215", "true", "3"), "nil")), "we are 9: 12 steps out");
            Hear(lua, Pose(5, 3, 0x2099));
            Walk(lua, 100);
            Assert.That(Calls(lua), Is.Empty, "another person in that slot of theirs");
            Hear(lua, Pose(5, 3, 0x2017, 60, room: 8));
            Walk(lua, 100);
            Assert.That(Calls(lua), Is.Empty, "in another room");
            Hear(lua, Pose(5, 3, 0x2017, 60));
            Walk(lua, 16);
            Assert.That((Calls(lua), Now(lua), Get(lua, "npc_at[3].x")), Is.EqualTo(("h0, r3, b3", ("255 0", "false", "3"), "60")), "5 goes first");
            Assert.That(Get(lua, "possess:status().why"), Does.Contain("Somebody else"));
            Assert.That(Get(lua, "tostring(possess:plays(5)) .. tostring(possess:plays(12))"), Is.EqualTo("3nil"));
            Assert.That(StepIn(lua, "3"), Does.Contain("Somebody else"), "also a higher one would have them already");
        }

        [Test]
        public void OfTwoFriendsTheLowerHasThemAndThenTheOther([Values(true, false)] bool lowerFirst)
        {
            var lua = Village();
            Join(lua, 5);
            uint first = lowerFirst ? 5u : 7u, second = lowerFirst ? 7u : 5u;
            Hear(lua, Pose(first, 3, 0x2017, first));
            Walk(lua, 100);
            Hear(lua, Pose(second, 3, 0x2017, second));
            Walk(lua, 100);
            Assert.That((Calls(lua), Get(lua, "npc_at[3].x"), Get(lua, "tostring(possess:plays(5)) .. tostring(possess:plays(7))")), Is.EqualTo(("b3", "5", "3nil")), "they are not put down between");
            Hear(lua, Pose(5));
            Walk(lua, 16);
            Assert.That((Calls(lua), Get(lua, "npc_at[3].x"), Get(lua, "possess:plays(7)")), Is.EqualTo(("", "7", "3")));
        }

        /// <summary>Slot 4 gets somebody else in our room while we hold the one who was there for a friend, and another friend
        /// walks as the new one, who is not free or taken back at once. Whoever is looked at first, it is no error.</summary>
        [Test]
        public void ASlotThatChangesHandsWhileTwoWantItIsNoError([Values(5u, 7u)] uint holder, [Values("npc_busy[4] = true", "npc_script[4] = true", "")] string how)
        {
            var lua = Village();
            Join(lua, 5);
            uint other = 12 - holder;
            for (int i = 0; i < 10; i++) { Hear(lua, Pose(holder, 4, 0x2018, i)); Walk(lua, 100, 10); }
            Assert.That(Calls(lua), Is.EqualTo("b4"));
            lua.DoString("put(4, 0x2099) " + how);
            for (int i = 0; i < 40; i++)
            {
                Hear(lua, Pose(holder, 4, 0x2018, i), Pose(other, 4, 0x2099, 90));
                Walk(lua, 100, 10);
                if (i == 10) lua.DoString("npc_busy = {}");
            }
            Assert.That((Get(lua, "npc[4]"), Get(lua, $"possess:plays({other})"), Get(lua, $"possess:plays({holder})"), Get(lua, "npc_at[4].x")),
                Is.EqualTo((0x2099.ToString(), "4", "nil", "90")), "the new one, walked by who walks as them");
        }

        /// <summary>A press comes between two ticks: the friend has let go, and we still hold the person for them.</summary>
        [Test]
        public void WhomAFriendHasJustLeftCanBeWalkedAsAtOnce()
        {
            var lua = Village();
            Join(lua, 5);
            Hear(lua, Pose(5, 4, 0x2018));
            Walk(lua, 16);
            Hear(lua, Pose(5));
            lua.DoString("room:newest(Pose.CHANNEL, heard)");
            Assert.That(StepIn(lua, "4"), Is.EqualTo("ok"));
            Walk(lua, 100);
            Assert.That((Calls(lua), Now(lua), Get(lua, "possess:plays(5)")), Is.EqualTo(("b4, r4, b4, h1", ("4 8216", "true", "4"), "nil")));
        }

        /// <summary>A talk of a friend's with the person we walk as happens in their game, where the person must stand.</summary>
        [TestCase(30f, 0f, 8, true)]
        [TestCase(18f, 24f, 8, true)]
        [TestCase(30.1f, 0f, 8, false)]
        [TestCase(10f, 0f, 0, false)]
        [TestCase(10f, 0f, 2, false)]
        public void AFriendsTalkWithinThirtyUnitsEndsIt(float x, float z, int bits, bool ends)
        {
            var lua = Village();
            Join(lua, 5);
            Walk(lua, 16);
            StepIn(lua);
            Hear(lua, Pose(5, x: x, z: z, state: (byte)bits, room: 8));
            Walk(lua, 16);
            Assert.That(Get(lua, "hidden"), Is.EqualTo("true"), "in another room");
            Hear(lua, Pose(5, x: x, z: z, state: (byte)bits));
            Walk(lua, 16);
            Assert.That(Now(lua), Is.EqualTo(ends ? Ourselves : ("3 8215", "true", "3")));
            Assert.That(Get(lua, $"Possess.in_talk_range({{ x = {x.ToString(System.Globalization.CultureInfo.InvariantCulture)}, z = {z} }}, state.leader)"), Is.EqualTo(x <= 30 ? "true" : "false"));
        }

        /// <summary>Anything in any order: we are hidden exactly while we walk as somebody, and whom the library believes
        /// to hold is who is held.</summary>
        [Test]
        public void InAnyOrderWeAreShownAndNobodyIsKept([Values(1, 2, 3)] int seed)
        {
            var lua = Village("for i = 6, 20 do put(i, 0x2017 + i, { x = i * 3 }) end");
            var random = new System.Random(seed);
            uint[] others = { 3, 5, 7, 12 };
            Join(lua, 3, 5, 12);
            int walked = 0, contested = 0;
            for (int i = 0; i < 2500; i++)
            {
                uint who = others[random.Next(4)];
                byte slot = (byte)random.Next(3, 9);
                switch (random.Next(16))
                {
                    case 0: lua.DoString("state.scene.bits = " + new[] { 1, 2, 4, 8, 16, 32 }[random.Next(6)]); break;
                    case 1: lua.DoString("state.room.id = " + random.Next(7, 9)); break;
                    case 2: lua.DoString($"npc_script[{slot}] = true"); break;
                    case 3: lua.DoString($"npc_busy[{slot}] = {(random.Next(2) == 0 ? "true" : "nil")}"); break;
                    case 4: Hear(lua, FakeRelay.MemberLeft(who, 0), FakeRelay.MemberJoined(new FakeRelay.Member(who, "Again"))); break;
                    case 5: if (random.Next(5) == 0) { Hear(lua, FakeRelay.RoomLeft(0)); Assert.That(Now(lua), Is.EqualTo(Ourselves)); Join(lua, 3, 5, 12); } break;
                    case 6: lua.DoString("possess:step_out()"); break;
                    case 7: lua.DoString($"mirrored[{slot}] = {(random.Next(2) == 0 ? "true" : "nil")}"); break;
                    case 8: case 9: case 10: lua.DoString("state.scene.bits, state.room.id = 0, 7"); StepIn(lua, random.Next(2) == 0 ? "nil" : slot.ToString()); break;
                    default:
                        Hear(lua, Pose(who, random.Next(4) == 0 ? (byte)255 : slot, (ushort)(slot < 6 ? 0x2014 + slot : 0x2017 + slot), random.Next(60), room: (ushort)(random.Next(6) == 0 ? 8 : 7), state: (byte)(random.Next(6) == 0 ? 8 : 0)));
                        break;
                }
                Walk(lua, random.Next(1, 200), 20);
                lua.DoString(@"local slot = possess:fields()
                    assert(hidden == (slot ~= 255), 'hidden is not walking')
                    assert(slot == 255 or npc[slot], 'walks as nobody')
                    for s in pairs(npc) do assert(possess:has(s), 'forgotten: ' .. s) end
                    for s = 0, 127 do assert(not possess:has(s) or npc[s], 'believed: ' .. s) end");
                if (Get(lua, "hidden") == "true") walked++;
                if (Get(lua, "possess:status().why").Contains("Somebody else")) contested++;
            }
            Assert.That((walked > 100, contested > 0), Is.EqualTo((true, true)), $"walked {walked}, contested {contested}");
            lua.DoString("possess:reset()");
            Assert.That(Now(lua), Is.EqualTo(Ourselves));
        }

        [Test]
        public void EverybodyAsSomebodyIsCheapAndSoIsAFloodOfChanges()
        {
            var host = LoadPriced();
            var lua = host.Find(Id).Script;
            var all = Everybody;
            Join(lua, all.Skip(1).ToArray());
            lua.DoString("walking = true");
            var (most, mean) = Steps(host, 50);
            TestContext.Out.WriteLine($"nobody walks as anybody: most {most} steps, mean {mean}");
            Assert.That(most, Is.LessThan(300));
            void Poses(Func<int, byte> slot)
            {
                Hear(lua, all.Select((id, k) => Pose(id, slot(k), (ushort)(0x2001 + slot(k)), k)).ToArray());
                lua.DoString("reading = true");
                host.Fire(ModEvent.Frame, 0.016);
                lua.DoString("reading = false");
            }
            Steps(host, 60, i => Poses(k => (byte)(k + 1)));
            Assert.That(Get(lua, "whole(npc)").Split(' ').Length, Is.EqualTo(15));
            (most, mean) = Steps(host, 100, i => Poses(k => (byte)(k + 1)));
            TestContext.Out.WriteLine($"15 others as 15 people, all with new poses: most {most} steps, mean {mean}");
            Assert.That(most, Is.LessThanOrEqualTo(int.Parse(Get(lua, "Possess.WORK"))));
            (most, mean) = Steps(host, 100, i => Poses(k => (byte)((k + i) % 40)));
            TestContext.Out.WriteLine($"and each as another one every frame: most {most} steps, mean {mean}");
            Assert.That(most, Is.LessThanOrEqualTo(int.Parse(Get(lua, "Possess.WORK"))));
        }

        /// <summary>As above for lib/possess.lua, whatever the others walk as.</summary>
        [Test]
        public void PossessTakesNoMoreThanItIsGiven([Values(-1, 0, 1500, 3000, 4200)] int given, [Values(7, 15)] int members)
        {
            const int people = 63;
            int watchers = 15 - members; // a room has sixteen
            var host = LoadPriced("walking = true" + (given < 0 ? "" : " most = " + given), people);
            var lua = host.Find(Id).Script;
            var watch = Enumerable.Range(20, watchers).Select(i => (uint)i).ToArray(); // (they send poses all the same)
            var all = Everybody.Take(members).Concat(watch).ToArray();
            Join(lua, all.Skip(1).ToArray());
            foreach (uint id in watch) Hear(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(id, "Watcher", spectator: 1)));
            int least = int.Parse(Get(lua, "Possess.LEAST")), work = int.Parse(Get(lua, "Possess.WORK")), floor = int.Parse(Get(lua, "Possess.FLOOR"));
            int most = given < 0 ? work : given;
            long worst = 0;
            void Ticks(string what, int n, Func<int, int, byte> slot, float gait = 16, Action<int> before = null)
            {
                long top = 0;
                double spare = double.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    long steps = Steps(host, 1, _ =>
                    {
                        before?.Invoke(i);
                        Hear(lua, all.Select((id, k) => Pose(id, slot(i, k), (ushort)(slot(i, k) == 255 ? 0 : 0x2001 + slot(i, k)), k, gait: gait)).ToArray());
                        lua.DoString("room:newest(Pose.CHANNEL, heard)"); // (main.lua's work)
                    }).Most;
                    top = Math.Max(top, steps);
                    double counted = lua.Globals.Get("counted").Number;
                    spare = Math.Min(spare, counted - steps);
                    Assert.That(steps, Is.LessThanOrEqualTo(counted), $"{what}, tick {i}: more than it counted");
                    Assert.That(steps, Is.LessThanOrEqualTo(Math.Max(lua.Globals.Get("most") is var now && now.IsNil() ? work : now.Number, floor)), $"{what}, tick {i}: given {most}");
                }
                TestContext.Out.WriteLine($"{members} others and {watchers} watchers, given {most}, {what}: most {top} steps in a tick, {spare} under its own count at least");
                worst = Math.Max(worst, top);
            }
            int Held() => Get(lua, "whole(npc)") is var held && held == "" ? 0 : held.Split(' ').Length;
            Ticks("nobody walks as anybody", 10, (i, k) => 255);
            Assert.That(lua.Globals.Get("counted").Number, Is.LessThan(320 + 170 * 16), "about what it takes, for main.lua to go by");
            Ticks("each as somebody", 60, (i, k) => (byte)(k + 1));
            bool enough = most >= (members == 7 ? least : work); // (a room has eight players)
            if (enough) Assert.That(Held(), Is.EqualTo(members), "everybody who plays has their person");
            if (most == 0) Assert.That(Held(), Is.EqualTo(0));
            if (enough)
            {
                lua.DoString("most = 0");
                Ticks("nothing to spare all at once", 10, (i, k) => 255);
                Assert.That(Held(), Is.EqualTo(members), "they wait, also to go back");
                Ticks("and a battle, while we walk too", 1, (i, k) => 255, before: i => lua.DoString("state.scene.bits = 1"));
                Assert.That(Held(), Is.EqualTo(0), "but not for this");
                lua.DoString("state.scene.bits, most = 0, " + (given < 0 ? "nil" : given.ToString()));
            }
            Ticks("whose gait nobody knows", 30, (i, k) => (byte)(k + 1), gait: -1);
            Ticks("each as another one every frame", 200, (i, k) => (byte)((k + i) % 40));
            Ticks("each as another one every 0.2 s", 200, (i, k) => (byte)((k + i / 12 * 15) % 47));
            Ticks("all as the same one", 100, (i, k) => (byte)(i / 10 % 40));
            Ticks("they come and go", 200, (i, k) => (byte)(i % 20 < 10 ? k + 1 : 255));
            Ticks("as people who are not there", 200, (i, k) => (byte)(70 + k));
            lua.DoString("refuse = 2");
            Ticks("half of them refused", 200, (i, k) => (byte)((k + i / 10) % 40));
            lua.DoString("refuse, lost = nil, 2");
            Ticks("half of them taken back by their scripts", 200, (i, k) => (byte)((k + i / 10) % 40));
            lua.DoString("lost = nil");
            Ticks("a battle now and then", 200, (i, k) => (byte)(k + 1), before: i => lua.DoString("state.scene.bits = " + (i % 40 == 39 ? 1 : 0)));
            Ticks("another room now and then", 200, (i, k) => (byte)(k + 1), before: i => lua.DoString("state.room.id = " + (i % 40 == 39 ? 8 : 7)));
            Ticks("while we walk as one too", 100, (i, k) => (byte)((k + i) % 20), before: i => { if (i == 0) lua.DoString("state.scene.bits, state.room.id = 0, 7 assert(possess:step_in(state, 30))"); });
            Assert.That(Get(lua, "possess:fields()"), Is.EqualTo("30"));
            TestContext.Out.WriteLine($"{members} others and {watchers} watchers, given {most}: most {worst} steps in a tick (LEAST {least}, WORK {work})");
        }

        /// <summary>What seven new poses add to a tick is no more than what they add to its count, API 69's 24 each included:
        /// the spare of the other prices must not hide it.</summary>
        [Test]
        public void ANewPoseIsCountedAtItsPrice()
        {
            var host = LoadPriced("walking = true");
            var lua = host.Find(Id).Script;
            var all = Everybody.Take(7).ToArray();
            Join(lua, all.Skip(1).ToArray());
            (long Steps, double Counted) Tick(bool poses)
            {
                long steps = Steps(host, 1, _ =>
                {
                    if (poses) Hear(lua, all.Select((id, k) => Pose(id, (byte)(k + 1), (ushort)(0x2002 + k), k)).ToArray());
                    lua.DoString("room:newest(Pose.CHANNEL, heard)");
                }).Most;
                return (steps, lua.Globals.Get("counted").Number);
            }
            for (int i = 0; i < 30; i++) Tick(true);
            Assert.That(Get(lua, "whole(npc)"), Is.EqualTo("1 2 3 4 5 6 7"));
            var moved = Tick(true);
            var still = Tick(false);
            TestContext.Out.WriteLine($"seven new poses: {moved.Steps - still.Steps} steps more, {moved.Counted - still.Counted} counted");
            Assert.That(moved.Steps - still.Steps, Is.GreaterThan(7 * 24).And.LessThanOrEqualTo(moved.Counted - still.Counted));
        }

        /// <summary>When there is not enough for all, each gets a turn: nobody who changes all the time keeps the others out.</summary>
        [Test]
        public void WhoFoundNoRoomInATickIsFirstInTheNext()
        {
            var lua = Village("for i = 6, 30 do put(i, 0x2017 + i) end posed_at = {} local pose_npc = deps.pose_npc deps.pose_npc = function(slot, p) posed_at[slot] = now return pose_npc(slot, p) end");
            var all = Everybody.Take(7).ToArray();
            Join(lua, all.Skip(1).ToArray());
            void Tick(int i, string most)
            {
                Hear(lua, all.Select((id, k) => Pose(id, (byte)(k + 10), (ushort)(0x2017 + k + 10), i)).ToArray());
                lua.DoString($"now = now + 16 room:newest(Pose.CHANNEL, heard) possess:tick(state, {most})");
            }
            for (int i = 0; i < 20; i++) Tick(i, "nil");
            Assert.That(Get(lua, "whole(npc)"), Is.EqualTo("10 11 12 13 14 15 16"));
            // so little that only a few of the seven can be moved in a tick
            int least = int.Parse(Get(lua, "Possess.LEAST")), few = 0;
            for (int most = 0; most < least; most += 50)
            {
                lua.DoString("posed_at = {}");
                Tick(100, most.ToString());
                int n = Get(lua, "whole(posed_at)").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
                if (n >= 1 && n <= 3) { few = most; break; }
            }
            Assert.That(few, Is.GreaterThan(0));
            lua.DoString("posed_at = {}");
            for (int i = 0; i < 40; i++) Tick(200 + i, few.ToString());
            Assert.That(Get(lua, "whole(posed_at)"), Is.EqualTo("10 11 12 13 14 15 16"), "all of them in the end");
        }

        // ---- together ------------------------------------------------------------------------------------------------

        /// <summary>Two players of the mod: what one's game plays, the other's people play, until it is over.</summary>
        [Test]
        public void OnePlayersSceneIsPlayedInTheOthersGame()
        {
            Script yuna = Lua(People), tidus = Lua(People);
            Join(tidus);
            Hear(yuna, FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 7, "{}", new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus")), FakeRelay.ReplayDone(0));
            void Both(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    Run(yuna, 16);
                    foreach (byte[] b in Sent(yuna)) Hear(tidus, From(7, b.Skip(11).ToArray()));
                    Run(tidus, 16);
                }
            }
            yuna.DoString("state.scene.bits = 36 state.leader = { model_id = 1 }");
            for (int step = 1; step <= 20; step++)
            {
                yuna.DoString($"actors[2].x, actors[2].motion, actors[3].hidden = {step}, {step}, {(step > 10 ? "true" : "false")}");
                Both(10);
                Assert.That(Get(tidus, "posed[3].x .. ' ' .. posed[3].motion .. ' ' .. tostring(posed[4].hidden)"), Is.EqualTo($"{step} {step} {(step > 10 ? "true" : "false")}"));
            }
            Assert.That((Borrowed(tidus), Get(tidus, "lead_of.slot"), Get(tidus, "mirror:watching()")), Is.EqualTo(("3 4 5", "0", "7")));
            Assert.That(Sent(tidus), Is.Empty, "who watches has no scene");
            yuna.DoString("state.scene.bits = 0");
            Both(70);
            Assert.That((Borrowed(tidus), Get(tidus, "lead_of"), Get(tidus, "mirror:watching()")), Is.EqualTo(("", "nil", "nil")));
        }

        /// <summary>The two libraries wired to each other as the notes for main.lua have it: nobody is in both hands.</summary>
        [Test]
        public void NobodyPlaysAPartAndIsWalkedAsAtOnce()
        {
            var lua = Village(@"
local mirror_borrow, npc_borrow = deps.borrow, deps.borrow_npc
deps.taken = function(slot) return mirror:has(slot) end
deps.borrow = function(slot, key)
  if possess:has(slot) then return false, 'walked as' end
  assert(not npc[slot], 'in both hands: ' .. slot)
  return mirror_borrow(slot, key)
end
deps.borrow_npc = function(slot, key) assert(not borrowed[slot], 'in both hands: ' .. slot) return npc_borrow(slot, key) end
function both(ms) for i = 1, ms / 16 do now = now + 16 mirror:tick(state) room:newest(Pose.CHANNEL, heard) possess:tick(state) end end");
            Join(lua, 5);
            lua.DoString("both(16)");
            Assert.That(StepIn(lua, "3"), Is.EqualTo("ok"));
            Hear(lua, From(7, Scene(1, 7, 0, Three, Four)));
            lua.DoString("both(64)");
            Assert.That((Borrowed(lua), Get(lua, "whole(npc)")), Is.EqualTo(("4", "3")), "whom we walk as stays ours");
            Hear(lua, Pose(5, 4, 0x2018), From(7, Scene(2, 7, 0, Three, Four)));
            lua.DoString("both(64)");
            Assert.That((Borrowed(lua), Get(lua, "whole(npc)"), Get(lua, "possess:plays(5)")), Is.EqualTo(("4", "3", "nil")), "and who plays a part goes on playing");
            Hear(lua, From(7, Scene(3, 7, 1)));
            for (int i = 0; i < 30; i++) { Hear(lua, Pose(5, 4, 0x2018)); lua.DoString("both(80)"); }
            Assert.That((Borrowed(lua), Get(lua, "whole(npc)"), Get(lua, "possess:plays(5)")), Is.EqualTo(("", "3 4", "4")), "until the scene is over");
            Hear(lua, FakeRelay.RoomLeft(0));
            lua.DoString("mirror:reset() both(16)");
            Assert.That((Borrowed(lua), Get(lua, "whole(npc)"), Get(lua, "hidden")), Is.EqualTo(("", "", "false")));
        }

        /// <summary>The counts above begin where lib/room.lua has kept the newest message of each member. Its own look at every
        /// message that comes is main.lua's to bound (take_messages), and it is no small thing for one of 48 actors.</summary>
        [Test]
        public void WhatTheRoomsOwnLookAtAMessageTakes()
        {
            var host = Load(World + @"
flood = {}
function push(body) flood[#flood + 1] = body end
ffxu.on('frame', function() for i = 1, #flood do room:skim(flood[i]) end end)");
            var lua = host.Find(Id).Script;
            Join(lua);
            for (int i = 0; i < 20; i++) lua.Call(lua.Globals.Get("push"), DynValue.NewString(FakeRelay.Text(From(7, Scene((uint)i, 7, 0, Crowd(48))))));
            long each = Steps(host, 5).Most / 20;
            TestContext.Out.WriteLine($"lib/room.lua's look at one message of 48 actors: {each} steps");
            Assert.That(each, Is.LessThan(170 + (28 + 1881) / 16 + 200), "main.lua counts 170 and a step for 16 bytes");
        }
    }
}
