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

        /// <summary><paramref name="n"/> different actors, each field with something in it.</summary>
        private static Row[] Crowd(int n) => Enumerable.Range(0, n).Select(i => new Row((byte)i, (ushort)(0x2001 + i), i * 1.5f, -i, 1000 - i, (byte)(i % 16))
        {
            Facing = i / 8f - 3, Motion = 0xFFFFFFFF - (uint)i, Frame = 256 * i + 128, ClipStart = 256 * (i / 2), ClipEnd = 256 * (i + 5) + 1, Loops = (short)(i - 2), Serial = (byte)(255 - i),
        }).ToArray();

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
                    Is.EqualTo((i + 0.5, (double)(i / 2), i + 5 + 1 / 256.0, i - 2.0, 255.0 - i)), "actor " + i + ": frames, in 256ths on the wire");
                Assert.That((B("hidden"), B("clip"), B("lead"), B("held")),
                    Is.EqualTo(((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0)), "actor " + i);
            }
            Assert.That(FakeRelay.Hex(Encode(lua, frame)), Is.EqualTo(FakeRelay.Hex(wire)));
        }

        [Test]
        public void AnEndIsNineBytes()
        {
            var lua = Load("").Find(Id).Script;
            byte[] end = Scene(5, 53, 1);
            Assert.That(FakeRelay.Hex(end), Is.EqualTo("010500000035000100"));
            Assert.That(Decode(lua, end).Table.Get("ended").Boolean, Is.True);
            Assert.That(FakeRelay.Hex(Encode(lua, lua.DoString("return { tick = 5, room = 53, ended = true }"))), Is.EqualTo("010500000035000100"));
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

        /// <summary>Whatever comes: never an error, and what is read is written again as it came, so nothing was made up.</summary>
        [Test]
        public void NoiseIsRefusedOrReadExactly()
        {
            var lua = Load("").Find(Id).Script;
            var random = new System.Random(7);
            int read = 0;
            for (int i = 0; i < 1500; i++)
            {
                byte[] b = Scene((uint)i, 7, (byte)(i % 2), Crowd(random.Next(0, 6)));
                for (int k = random.Next(0, 4); k > 0; k--) b[random.Next(b.Length)] = (byte)random.Next(256);
                if (random.Next(5) == 0) b = b.Take(random.Next(b.Length)).ToArray();
                if (random.Next(20) == 0) { b = new byte[random.Next(200)]; random.NextBytes(b); }
                var frame = Decode(lua, b);
                if (frame.IsNil()) continue;
                read++;
                Assert.That(FakeRelay.Hex(Encode(lua, frame)), Is.EqualTo(FakeRelay.Hex(b)), "case " + i);
            }
            Assert.That(read, Is.InRange(300, 1300), "both kinds came up");
        }

        [Test]
        public void WhatNobodyCouldReadIsNotWritten()
        {
            var lua = Load("").Find(Id).Script;
            byte[] Write(string rows) => Encode(lua, lua.DoString("local function a(t) local e = { slot = 1, id = 2, x = 0, y = 0, z = 0, yaw = 0, motion = 0, frame = 0 } " +
                "for k, v in pairs(t) do e[k] = v end return e end local nan, inf = 0 / 0, math.huge return { tick = 1, room = 7, rows = " + rows + " }"));
            Assert.That(FakeRelay.Hex(Write("{ a{} }")), Is.EqualTo(FakeRelay.Hex(Scene(1, 7, 0, new Row(1, 2)))));
            foreach (string bad in new[] { "x = nan", "y = inf", "z = -inf", "x = 100001", "yaw = 13", "yaw = nan" })
                Assert.That(Write("{ a{" + bad + "} }"), Is.Null, bad);
            Assert.That(Write("(function() local t = {} for i = 1, 49 do t[i] = a{ slot = i } end return t end)()"), Is.Null, "49 actors");
            foreach (string odd in new[] { "nan", "inf", "-inf", "1e10" })
                Assert.That(FakeRelay.Hex(Write("{ a{ frame = " + odd + " } }")), Is.EqualTo(FakeRelay.Hex(Scene(1, 7, 0, new Row(1, 2)))), "a frame that is no number is the first one");
        }

        // ---- the game the two libraries drive ------------------------------------------------------------------------

        /// <summary>
        /// The room as main.lua keeps it, fed with the relay's messages (hear), and a game that knows who is borrowed and
        /// stops the test at a call the real one could not take: an actor borrowed twice, posed without being borrowed, or
        /// the player's own. `calls` says what was asked: b3 borrowed slot 3, r3 released it, all, lead 7, lead off.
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
  release = function(slot) borrowed[slot] = nil say('r' .. slot) end,
  release_all = function() borrowed = {} say('all') end,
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
            var lua = Lua("put(3, 0x2017, { x = 1.5, y = -2, z = 3, yaw = 0.5, motion = 0xFFFFFFFF, frame = 2.5, clip = true, held = true, clip_start = 1, clip_end = 4, loops = -1, serial = 200 }) " +
                "put(5, 0x2019, { frame = 90, clip = true, clip_start = 1, clip_end = 4 }) put(6, 0x201A, { x = 0 / 0 })");
            Join(lua);
            lua.DoString("state.scene.bits = 4");
            Run(lua, 16);
            byte[] body = Sent(lua).Single();
            uint tick = BitConverter.ToUInt32(body, 12);
            var held = new Row(3, 0x2017, 1.5f, -2, 3, 10) { Facing = 0.5f, Motion = 0xFFFFFFFF, Frame = 640, ClipStart = 256, ClipEnd = 1024, Loops = -1, Serial = 200 };
            var late = new Row(5, 0x2019, 5) { Motion = 0x20190000, Frame = 90 * 256, ClipStart = 256, ClipEnd = 1024 };
            Assert.That(FakeRelay.Hex(body.Skip(11).ToArray()), Is.EqualTo(FakeRelay.Hex(Scene(tick, 7, 0, held, late))),
                "a frame past its clip's end would spoil the whole frame for the others, so no clip is claimed; who stands nowhere is left out");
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

        // ---- a friend's scene, in our room ---------------------------------------------------------------------------

        private const string People = "put(0, 1, { player = true }) put(3, 0x2017) put(4, 0x2018) put(5, 0x2019) ";
        private static readonly Row Three = new Row(3, 0x2017, 10, -1, 20), Four = new Row(4, 0x2018, 30, -1, 40), Five = new Row(5, 0x2019, 50, -1, 60);

        [Test]
        public void TheSamePersonInTheSameSlotPlaysThePart()
        {
            var lua = Lua(People);
            Join(lua);
            var clip = Three;
            clip.Facing = 1; clip.Motion = 77; clip.Frame = 640; clip.Flags = 11; clip.ClipStart = 256; clip.ClipEnd = 1024; clip.Loops = 3; clip.Serial = 9;
            Hear(lua, From(7, Scene(1, 7, 0, clip, new Row(4, 0x2099), new Row(0, 1), new Row(9, 0x2020))));
            Run(lua, 16);
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("b3", "3")), "not another in slot 4, not our player, not one we do not have");
            Assert.That(Get(lua, "table.concat({ posed[3].x, posed[3].y, posed[3].z, posed[3].yaw, posed[3].motion, posed[3].frame, posed[3].clip_start, posed[3].clip_end, posed[3].loops, posed[3].serial }, ' ')"),
                Is.EqualTo("10 -1 20 1 77 2.5 1 4 3 9"));
            Assert.That(Get(lua, "tostring(posed[3].hidden) .. tostring(posed[3].clip) .. tostring(posed[3].held) .. tostring(posed[3].lead)"), Is.EqualTo("truetruetruefalse"));
            Assert.That(Get(lua, "posed[3].t"), Is.EqualTo((1000 + _seq - 1).ToString()), "the relay's clock, to play it out by");
            Assert.That(Get(lua, "mirror:watching()"), Is.EqualTo("7"));
            Assert.That(Get(lua, "tostring(mirror:has(3)) .. tostring(mirror:has(4))"), Is.EqualTo("truefalse"));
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
            Assert.That(Calls(lua), Is.EqualTo("lead off, all"));
            Run(lua, 5000);
            Assert.That(Calls(lua), Is.Empty, "and once");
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
            Assert.That(Calls(lua), Is.EqualTo("b3, all"));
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
            Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("all", "")));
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
                Assert.That((Calls(lua), Borrowed(lua)), Is.EqualTo(("all", "")), "but nobody is kept with them");
                Run(lua, 2500);
            }
            // a spectator's game is not one to show, our own frames never come back, a stranger is nobody
            Hear(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(5, "Wakka", spectator: 1)));
            Hear(lua, From(5, Scene(1, 7, 0, Three)), From(9, Scene(1, 7, 0, Three)), From(77, Scene(1, 7, 0, Three)));
            Run(lua, 500);
            Assert.That(Calls(lua), Is.Empty);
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

        /// <summary>The game's side for nothing, so that only the library is counted; 48 people besides the player.</summary>
        private const string Free = @"
for i = 0, 47 do put(i, 0x2001 + i) end
put(60, 1, { player = true })
local list = actors
deps.actors = function() return list end
deps.borrow = function(slot) borrowed[slot] = true return true end
deps.pose = function() return true end
deps.lead = function() end
deps.send = function(m) sent[1] = m return true end
ffxu.on('frame', function() now = now + 16 mirror:tick(state) end)
";

        [Test]
        public void AHundredFramesAtOnceAreOneAndAFramesWorkIsBounded()
        {
            var host = Load(World + Free);
            var lua = host.Find(Id).Script;
            uint[] all = { 7, 1, 2, 3, 4, 5, 6, 8, 10, 11, 12, 13, 14, 15, 16 };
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
            foreach (var (name, body) in kinds)
            {
                Steps(host, 2);
                var (most, mean) = Steps(host, 40, i => Hear(lua, Enumerable.Range(0, 100).Select(k => body(i, k)).ToArray()));
                TestContext.Out.WriteLine($"100 frames of {name}: most {most} steps in a tick, mean {mean}");
                over = Math.Max(over, most);
            }
            Assert.That(over, Is.LessThan(6000), "a frame of the whole mod has 20,000");
            Assert.That(Get(lua, "#whole(borrowed) > 0 or #calls > 0"), Is.EqualTo("true"), "somebody played");
        }

        [Test]
        public void SendingACrowdIsBoundedToo()
        {
            var host = Load(World + Free);
            var lua = host.Find(Id).Script;
            Join(lua);
            var (most, mean) = Steps(host, 100);
            TestContext.Out.WriteLine($"nothing going on: most {most} steps, mean {mean}");
            Assert.That(most, Is.LessThan(400));
            lua.DoString("state.scene.bits = 4");
            (most, mean) = Steps(host, 200);
            TestContext.Out.WriteLine($"sending 48 of 49 actors: most {most} steps, mean {mean}");
            Assert.That(most, Is.LessThan(6000));
            Assert.That(Get(lua, "#sent[1].payload"), Is.EqualTo("1881"));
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

        /// <summary>However little is spared, a scene comes through in the end and everybody goes back at once.</summary>
        [Test]
        public void WithNothingToSpareNobodyIsBorrowedAndEverybodyStillGoesBack()
        {
            var lua = Lua(People);
            Join(lua);
            Hear(lua, From(7, Scene(1, 7, 0, Three, Four)));
            lua.DoString("for i = 1, 20 do now = now + 16 mirror:tick(state, 0) end");
            Assert.That(Calls(lua), Is.Empty);
            lua.DoString("for i = 1, 8 do now = now + 16 mirror:tick(state, 1) end");
            Assert.That(Calls(lua), Is.EqualTo("b3, b4"), "a little each time");
            Hear(lua, From(7, Scene(2, 7, 1)));
            lua.DoString("now = now + 16 mirror:tick(state, 0)");
            Assert.That(Calls(lua), Is.EqualTo("all"));
        }
    }
}
