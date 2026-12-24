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
        private ModHost Load(string main)
        {
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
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
    }
}
