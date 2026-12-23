// FFXU (lane B605, mp-plugin-presence): players in a room see each other. The multiplayer mod's Pose (channel 1), the
// figures it moves and the place names (channel 2), each against bytes written here, apart from the mod's own Lua.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerPresenceTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b605-" + Guid.NewGuid().ToString("N"));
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
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host.Find(Id).Script;
        }

        // ---- lib/pose.lua, the message -------------------------------------------------------------------------------

        /// <summary>A Pose as another client writes it: the base, and the tails up to <paramref name="size"/> bytes.</summary>
        private static byte[] Pose(uint tick = 1, ushort room = 7, float x = 0, float y = 0, float z = 0, float facing = 0, float speed = 0,
            byte anim = 0, byte state = 0, ushort model = 0, float gait = -1, byte caps = 0, byte slot = 0xFF, ushort key = 0, byte caps2 = 0,
            int size = 40, byte kind = 1)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream))
            {
                w.Write(kind); w.Write(tick); w.Write(room);
                foreach (float v in new[] { x, y, z, facing, speed }) w.Write(v);
                w.Write(anim); w.Write(state); w.Write(model); w.Write(gait); w.Write(caps); w.Write(slot); w.Write(key); w.Write(caps2);
                for (int i = 40; i < size; i++) w.Write((byte)0xEE);
            }
            return stream.ToArray().Take(size).ToArray();
        }

        private static DynValue Decode(Script lua, byte[] payload) =>
            lua.Call(lua.DoString("return require('lib.pose').decode"), DynValue.NewString(FakeRelay.Text(payload))).ToScalar();

        private static byte[] Encode(Script lua, DynValue pose) =>
            lua.Call(lua.DoString("return require('lib.pose').encode"), pose).ToScalar().String.Select(c => (byte)c).ToArray();

        private static int Bits(double v) => BitConverter.ToInt32(BitConverter.GetBytes((float)v), 0);

        [Test]
        public void TheRelaysPresenceVectorsDecodeBitForBitAndEncodeAgain()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_PRESENCE_VECTORS");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_PRESENCE_VECTORS is unset (the relay's docs/presence-vectors.json)");
            var root = JObject.Parse(File.ReadAllText(path));
            var lua = Libraries();
            var floats = new HashSet<string> { "x", "y", "z", "facing", "speed", "gait" };
            void Fields(JObject expected, Table actual, string name)
            {
                foreach (var f in expected)
                    if (floats.Contains(f.Key)) Assert.That(Bits(actual.Get(f.Key).Number), Is.EqualTo(Bits((double)f.Value)), name + "." + f.Key);
                    else Assert.That(actual.Get(f.Key).Number, Is.EqualTo((double)f.Value), name + "." + f.Key);
            }
            int cases = 0, decodeOnly = 0;
            foreach (var c in root["cases"])
            {
                string name = (string)c["name"], hex = (string)c["hex"];
                var got = Decode(lua, FakeRelay.FromHex(hex));
                Assert.That(got.Type, Is.EqualTo(DataType.Table), name);
                Fields((JObject)c["fields"], got.Table, name);
                byte[] again = Encode(lua, got);
                Assert.That(again.Length, Is.EqualTo(40), name);
                Assert.That(FakeRelay.Hex(again.Take((int)c["len"]).ToArray()), Is.EqualTo(hex), name);
                if ((int)c["len"] == 29) Assert.That(FakeRelay.Hex(again.Skip(29).Take(6).ToArray()), Is.EqualTo("0000000080bf"), name + ": no avatar");
                Assert.That(FakeRelay.Hex(again.Skip(35).ToArray()), Is.EqualTo("00ff000000"), name + ": no claim in the tails");
                cases++;
            }
            foreach (var c in root["decode_only"])
            {
                string name = (string)c["name"];
                var got = Decode(lua, FakeRelay.FromHex((string)c["hex"]));
                if (c["expect"].Type == JTokenType.String) Assert.That(got.IsNil(), Is.True, name);
                else
                {
                    Assert.That(got.Type, Is.EqualTo(DataType.Table), name);
                    Fields((JObject)c["expect"], got.Table, name);
                }
                decodeOnly++;
            }
            Assert.That((cases, decodeOnly), Is.EqualTo((6, 9)));
        }

        [Test]
        public void EachTailIsReadOnlyWhenAllOfItIsThere()
        {
            var lua = Libraries();
            for (int size = 0; size <= 60; size++)
            {
                var got = Decode(lua, Pose(tick: 0xFFFFFFFE, room: 300, x: 1.5f, y: -2, z: 3, facing: 0.5f, speed: 4, anim: 2, state: 64,
                    model: 5, gait: 37.5f, caps: 0x7E, slot: 9, key: 0x201A, caps2: 0x78, size: size));
                if (size < 29) { Assert.That(got.IsNil(), Is.True, size + " bytes"); continue; }
                var p = got.Table;
                double N(string key) => p.Get(key).Number;
                Assert.That(string.Join(" ", new[] { "tick", "room", "x", "y", "z", "facing", "speed", "anim", "state" }.Select(N)),
                    Is.EqualTo("4294967294 300 1.5 -2 3 0.5 4 2 64"), size + " bytes");
                Assert.That((N("model"), N("gait")), Is.EqualTo(size >= 35 ? (5.0, 37.5) : (0.0, -1.0)), size + " bytes");
                Assert.That(N("caps"), Is.EqualTo(size >= 36 ? 0x7E : 0), size + " bytes");
                Assert.That(p.Get("slot").IsNil() ? "none" : N("slot") + " " + N("key"), Is.EqualTo(size >= 39 ? "9 8218" : "none"), size + " bytes");
                Assert.That(N("caps2"), Is.EqualTo(size >= 40 ? 0x78 : 0), size + " bytes");
            }
            Assert.That(Decode(lua, Pose(slot: 128, key: 1)).Table.Get("slot").IsNil(), Is.True, "a slot past the table");
            Assert.That(Decode(lua, Pose(slot: 3, key: 0)).Table.Get("slot").IsNil(), Is.True, "no key");
        }

        [Test]
        public void AnImpossiblePoseIsDroppedAndABadGaitIsUnknown()
        {
            var lua = Libraries();
            float inf = float.PositiveInfinity, nan = float.NaN, pi4 = 4 * Mathf.PI;
            foreach (byte[] bad in new[]
                     {
                         Pose(kind: 2), Pose(x: 100001), Pose(y: -100001), Pose(z: 100001), Pose(x: nan), Pose(y: inf), Pose(z: -inf),
                         Pose(facing: 12.6f), Pose(facing: -12.6f), Pose(facing: nan), Pose(speed: -0.01f), Pose(speed: 2000.1f), Pose(speed: nan), Pose(speed: inf),
                     })
                Assert.That(Decode(lua, bad).IsNil(), Is.True, FakeRelay.Hex(bad));
            foreach (byte[] good in new[] { Pose(x: 100000, y: -100000, z: 100000), Pose(facing: Mathf.Min(pi4, 12.566f)), Pose(speed: 2000), Pose(speed: 0) })
                Assert.That(Decode(lua, good).Type, Is.EqualTo(DataType.Table), FakeRelay.Hex(good));
            foreach (var (sent, read) in new[] { (0f, 0.0), (200f, 200.0), (200.5f, 200.0), (1e9f, 200.0), (-1f, -1.0), (-0.5f, -1.0), (nan, -1.0), (inf, -1.0), (-inf, -1.0) })
                Assert.That(Decode(lua, Pose(gait: sent)).Table.Get("gait").Number, Is.EqualTo(read), "gait " + sent);
        }

        [Test]
        public void APoseWeWriteIsFortyBytesAndClaimsNothing()
        {
            var lua = Libraries();
            var pose = lua.DoString("return { tick = 4294967295, room = 65535, x = 1.25, y = -2, z = 1e5, facing = -3, speed = 57, anim = 0, state = 127, " +
                "model = 7, gait = 37.5, caps = 255, caps2 = 255, slot = 3, key = 9 }");
            Assert.That(FakeRelay.Hex(Encode(lua, pose)), Is.EqualTo(FakeRelay.Hex(
                Pose(0xFFFFFFFF, 65535, 1.25f, -2, 1e5f, -3, 57, 0, 127, 7, 37.5f))), "whatever was read from a peer, none of it goes out again as ours");
        }
    }
}
