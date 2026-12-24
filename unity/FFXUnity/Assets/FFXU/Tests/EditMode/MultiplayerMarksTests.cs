// FFXU (lane mp-plugin-marks): the multiplayer mod's marks: the others as arrows on the minimap, pings and waypoints
// (channel 6). Each message is checked against bytes written here, apart from the mod's own Lua.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime.Field;
using FFXU.Runtime.RoomMap;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerMarksTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-marks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            RemoteFigures.ResetForTest();
        }

        [TearDown]
        public void RemoveFolder()
        {
            RemoteFigures.ResetForTest();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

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
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host.Find(Id).Script;
        }

        // ---- the message ---------------------------------------------------------------------------------------------

        private const byte Ping = 0, Set = 1, Clear = 2;

        /// <summary>A MapMark as another client writes it, cut or padded to <paramref name="size"/> bytes.</summary>
        private static byte[] Mark(byte op = Ping, ushort seq = 1, ushort room = 7, float x = 0, float y = 0, float z = 0, byte? ttl = null,
            byte style = 0, byte snapKind = 0, ushort snapId = 0, byte kind = 1, int size = 23)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream))
            {
                w.Write(kind); w.Write(op); w.Write(style); w.Write(ttl ?? (byte)(op == Ping ? 8 : 0)); w.Write(seq); w.Write(room);
                w.Write(x); w.Write(y); w.Write(z); w.Write(snapKind); w.Write(snapId);
                for (int i = 23; i < size; i++) w.Write((byte)0xEE);
            }
            return stream.ToArray().Take(size).ToArray();
        }

        private static DynValue Decode(Script lua, byte[] payload) =>
            lua.Call(lua.DoString("return require('lib.marks').decode"), DynValue.NewString(FakeRelay.Text(payload))).ToScalar();

        /// <summary>The bytes of a mark given as a Lua table, or null when it is refused.</summary>
        private static byte[] Encode(Script lua, string mark)
        {
            var sent = lua.DoString("return require('lib.marks').encode(" + mark + ")").ToScalar();
            return sent.IsNil() ? null : sent.String.Select(c => (byte)c).ToArray();
        }

        private static string Fields(Table m) =>
            string.Join(" ", new[] { "op", "style", "ttl_s", "seq", "room", "x", "y", "z", "snap_kind", "snap_id" }.Select(k => k + "=" + m.Get(k).Number));

        [Test]
        public void TheSharedMarkVectorsDecodeAndEncodeByteForByte()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_MAPMARK_VECTORS");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_MAPMARK_VECTORS is unset (the desktop mod's mapmark-vectors.json)");
            var root = JObject.Parse(File.ReadAllText(path));
            var lua = Libraries();
            Assert.That(lua.DoString("local m = require('lib.marks') return m.CHANNEL .. ' ' .. m.KIND .. ' ' .. m.SIZE").String,
                Is.EqualTo($"{root["channel"]} {root["kind"]} {root["payload_bytes"]}"));
            int cases = 0;
            foreach (var c in root["vectors"])
            {
                string name = (string)c["name"], hex = (string)c["hex"];
                var fields = (JObject)c["fields"];
                var got = Decode(lua, FakeRelay.FromHex(hex));
                Assert.That(got.Type, Is.EqualTo(DataType.Table), name);
                foreach (var f in fields) Assert.That(got.Table.Get(f.Key).Number, Is.EqualTo((double)f.Value), name + "." + f.Key);
                byte[] again = Encode(lua, "{ " + string.Join(", ", fields.Properties().Select(f => f.Name + " = " + f.Value)) + " }");
                Assert.That(again == null ? "refused" : FakeRelay.Hex(again), Is.EqualTo(hex), name);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(7));
        }

        [Test]
        public void AMarkIsTwentyThreeBytesEitherWay()
        {
            var lua = Libraries();
            foreach (var (op, ttl, snap, id) in new[] { (Ping, 8, 0, 0), (Ping, 8, 2, 65535), (Set, 0, 0, 0), (Clear, 0, 0, 0) })
            {
                byte[] wire = Mark(op, 65535, 300, 1.5f, -2.25f, 99999, style: 1, snapKind: (byte)snap, snapId: (ushort)id);
                Assert.That(wire.Length, Is.EqualTo(23));
                Assert.That(Fields(Decode(lua, wire).Table), Is.EqualTo($"op={op} style=1 ttl_s={ttl} seq=65535 room=300 x=1.5 y=-2.25 z=99999 snap_kind={snap} snap_id={id}"));
                Assert.That(FakeRelay.Hex(Encode(lua, $"{{ op = {op}, style = 1, seq = 65535, room = 300, x = 1.5, y = -2.25, z = 99999, snap_kind = {snap}, snap_id = {id} }}")),
                    Is.EqualTo(FakeRelay.Hex(wire)), "the time to live goes with the kind of mark: nobody has to give it");
            }
            Assert.That(FakeRelay.Hex(Encode(lua, "{ op = 0, seq = 1, room = 7, x = 0, y = 0, z = 0 }")), Is.EqualTo(FakeRelay.Hex(Mark())), "a plain ping");
        }

        [Test]
        public void AMarkThatDoesNotReadIsNothingAndNoError()
        {
            var lua = Libraries();
            float inf = float.PositiveInfinity, nan = float.NaN;
            for (int size = 0; size < 23; size++) Assert.That(Decode(lua, Mark(size: size)).IsNil(), Is.True, size + " bytes");
            var bad = new List<byte[]>
            {
                Mark(kind: 0), Mark(kind: 2), Mark(op: 3, ttl: 0), Mark(op: 255, ttl: 8),
                Mark(Ping, ttl: 0), Mark(Ping, ttl: 7), Mark(Ping, ttl: 255), Mark(Set, ttl: 8), Mark(Clear, ttl: 1),
                Mark(size: 1000), // what a mark never is: nobody may make us read a long one
            };
            foreach (float v in new[] { nan, inf, -inf, 100001f, -100001f, float.MaxValue }) bad.AddRange(new[] { Mark(x: v), Mark(y: v), Mark(z: v), Mark(Set, x: v) });
            foreach (byte[] b in bad) Assert.That(Decode(lua, b).IsNil(), Is.True, FakeRelay.Hex(b.Take(23).ToArray()) + ", " + b.Length + " bytes");
            foreach (byte[] good in new[] { Mark(size: 24), Mark(size: 60), Mark(x: 100000, y: -100000, z: 100000), Mark(style: 200), Mark(snapKind: 9, snapId: 9), Mark(room: 0), Mark(room: 65535) })
                Assert.That(Decode(lua, good).Type, Is.EqualTo(DataType.Table), FakeRelay.Hex(good) + ": a later version's tail, style or snap");
        }

        [Test]
        public void WhatNoMarkMayHoldIsNeverWritten()
        {
            var lua = Libraries();
            string With(string field, string value) => "{ op = 0, seq = 1, room = 7, x = 0, y = 0, z = 0, " + field + " = " + value + " }";
            foreach (var (field, values) in new[]
                     {
                         ("room", new[] { "-1", "65536", "1.5", "0/0", "1/0", "'7'", "false" }), ("seq", new[] { "-1", "65536", "0.5", "0/0", "{}" }),
                         ("op", new[] { "3", "-1", "0/0", "'0'", "false" }), ("style", new[] { "256", "-1", "0.5" }),
                         ("snap_kind", new[] { "256", "-1" }), ("snap_id", new[] { "65536", "-1" }),
                         ("x", new[] { "0/0", "1/0", "-1/0", "100001", "'1'" }), ("y", new[] { "0/0", "1/0", "-100001" }), ("z", new[] { "0/0", "-1/0", "{}" }),
                     })
                foreach (string value in values) Assert.That(Encode(lua, With(field, value)), Is.Null, field + " = " + value);
            foreach (string field in new[] { "op", "seq", "room", "x", "y", "z" })
                Assert.That(Encode(lua, "(function() local m = " + With("style", "0") + " m." + field + " = nil return m end)()"), Is.Null, "no " + field);
        }
    }
}
