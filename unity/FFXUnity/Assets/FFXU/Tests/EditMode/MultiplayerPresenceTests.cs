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

        // ---- the bundled mod itself, with a scripted relay behind it and the game's state in hand -------------------

        /// <summary>The mod switched on, connected as player 9 and in a Wander room of Yuna's (7); every clock injected.</summary>
        private sealed class Player : IDisposable
        {
            public readonly ModNetServices Services = new ModNetServices();
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public readonly ModState State = new ModState { Map = 7, Update = 1 };
            public readonly ModHost Host;
            public NetLink Link;
            public double Now;
            public long MostSteps;
            /// <summary>Whether the relay is heard at all: false cuts the line.</summary>
            public bool Heard = true;
            private long _linkMs = 1000, _heardMs;
            private ulong _seq = 1;
            private int _read;

            public Player(string dir, bool join = true, double now = 1000)
            {
                Now = now;
                Host = new ModHost(Services, State, id => id == Id, () => Now / 1000)
                { StoreFolder = Path.Combine(dir, "stores"), MonotonicMs = () => Now };
                Host.NetOpen = (address, hello) => Link = new NetLink(Dialer, hello, () => _linkMs, () => 0.5, false);
                Host.LoadAll(Path.Combine(dir, "mods"), Bundled);
                Assert.That(Mod.Running, Is.True, Mod.Error);
                Assert.That(Host.RunAction(Id, "window"), Is.Null);
                Frame(250);
                Click("Connect");
                Frame();
                Dialer.Welcome(Link, 9);
                Frame();
                if (join) Join();
            }

            public ModHost.Mod Mod => Host.Find(Id);
            public ModWindow Window => Mod.OpenWindows.First();
            public string Text => string.Join("\n", Enumerable.Range(0, Window.Count).Select(i => Window.Items[i]).Select(x => x.Kind + " " + x.Text + " " + x.Value));

            public static byte[] Room(params FakeRelay.Member[] more) => FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 9, "{}",
                new[] { new FakeRelay.Member(7, "Yuna", 0xBA68C8FF), new FakeRelay.Member(9, "Tidus") }.Concat(more).ToArray());

            /// <summary>In the room, its announce sent and out of the way.</summary>
            public void Join(params FakeRelay.Member[] more) { Say(Room(more), FakeRelay.ReplayDone(0)); Relays(); }

            /// <summary>What the relay sends, and the frames that read it.</summary>
            public void Say(params byte[][] bodies) { Dialer.Say(Link, bodies); Frame(); Frame(); }
            public byte[] From(uint member, byte channel, byte[] payload, ulong? ms = null) => FakeRelay.Relayed(member, channel, 1, ms ?? _seq++, payload);

            public void Frame(double ms = 16)
            {
                Now += ms;
                _linkMs = 1000 + (long)Now;
                Link?.Pump();
                if (Heard && Link != null && _linkMs - _heardMs >= 1000)
                {
                    // the relay speaks every second (an empty LinkTable), or the link takes it for lost
                    _heardMs = _linkMs;
                    if (Dialer.All.Count > 0 && Link.State == NetState.Up) Dialer.Say(Link, FakeRelay.Body(0x94, w => w.Write((byte)0)));
                }
                Host.PollNet();
                Host.Fire(ModEvent.Frame, 0.016);
                MostSteps = Math.Max(MostSteps, Mod.Budget.Steps);
                Assert.That(Mod.Running, Is.True, Mod.Error);
            }

            public void Frames(int count, double ms = 16, Action<int> before = null)
            {
                for (int i = 0; i < count; i++) { before?.Invoke(i); Frame(ms); }
            }

            private int Index(Func<ModItem, bool> which, string what)
            {
                for (int i = 0; i < Window.Count; i++) if (which(Window.Items[i])) return i;
                Assert.Fail("no " + what + " in:\n" + Text);
                return -1;
            }
            public ModItem Item(string id) => Window.Items[Index(x => x.Id == id, id)];
            public void Click(string button) => Host.Click(Window, Index(x => x.Kind == ModItemKind.Button && x.Text == button, button));
            public void Pick(string tabs, string tab) => Host.ClickTab(Window, Index(x => x.Id == tabs, tabs), tab);

            /// <summary>The mod's own relays since the last call.</summary>
            public List<(byte Channel, uint Target, byte Flags, byte[] Payload)> Relays()
            {
                Link.Pump();
                var all = Dialer.All.SelectMany(c => c.Written).Where(b => b[0] == 0x06).ToList();
                var fresh = all.Skip(_read).Select(b => (Channel: b[1], Target: BitConverter.ToUInt32(b, 2), Flags: b[6], Payload: b.Skip(11).ToArray())).ToList();
                _read = all.Count;
                return fresh;
            }

            public List<byte[]> Poses()
            {
                var list = Relays().Where(r => r.Channel == 1).ToList();
                foreach (var r in list) Assert.That((r.Target, r.Flags, r.Payload.Length), Is.EqualTo((0u, (byte)1, 40)), "to the others, sticky, all tails");
                return list.Select(r => r.Payload).ToList();
            }

            /// <summary>The player's character: where, and how it moves.</summary>
            public void Leader(float x, float y = -2, float z = 3, float yaw = 0.5f, float speed = 0, float gait = 0)
            {
                State.HasLeader = true;
                State.SceneBits = 0;
                (State.LeaderX, State.LeaderY, State.LeaderZ, State.LeaderYaw, State.LeaderSpeed, State.LeaderGait) = (x, y, z, yaw, speed, gait);
                State.LeaderModel = "c001"; State.LeaderKey = 1;
            }

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        private static float F(byte[] pose, int at) => BitConverter.ToSingle(pose, at);

        [Test]
        public void OurPoseSaysWhereThePlayerIsAndHowTheyMove()
        {
            using var p = new Player(_dir);
            p.State.Map = 300;
            p.State.Speed = 2;
            p.Leader(10, -20, 30, 1.5f, 57, 37.5f);
            p.State.SceneBits = 8;
            p.Frame();
            uint tick = (uint)p.Now;
            var sent = p.Poses();
            Assert.That(sent.Count, Is.EqualTo(1));
            Assert.That(FakeRelay.Hex(sent[0].Take(29).ToArray()), Is.EqualTo(FakeRelay.Hex(Pose(tick, 300, 10, -20, 30, 1.5f, 114, 0, 8, size: 29))),
                "the speed by the wall clock: twice the leader's at game speed 2");
            Assert.That((F(sent[0], 31), FakeRelay.Hex(sent[0].Skip(35).ToArray())), Is.EqualTo((37.5f, "00ff000000")), "the gait, and no claim");
            // the game held: the leader's speed keeps its last value, the wall clock says 0
            p.State.Paused = true;
            p.State.SceneBits = 2;
            p.Frame(100);
            sent = p.Poses();
            Assert.That((sent.Count, F(sent[0], 23), F(sent[0], 31), sent[0][28]), Is.EqualTo((1, 0f, -1f, (byte)2)));
            // a high game speed passes what a Pose may say
            p.State.Paused = false;
            p.State.Speed = 16;
            p.Leader(11, speed: 390, gait: 30);
            p.Frame(100);
            Assert.That(F(p.Poses().Single(), 23), Is.EqualTo(2000f));
        }

        [Test]
        public void WithoutAPlayerTheStateGoesOutWithTheLastPlace()
        {
            using var p = new Player(_dir);
            p.Frames(100);
            Assert.That(p.Poses(), Is.Empty, "no place was ever known");
            p.Leader(10, -20, 30, 1.5f, 57, 37.5f);
            p.Frame();
            p.Poses();
            p.State.HasLeader = false;
            p.State.SceneBits = 1 + 32;
            p.Frame(100);
            var sent = p.Poses().Single();
            Assert.That((F(sent, 7), F(sent, 11), F(sent, 15), F(sent, 19), F(sent, 23), F(sent, 31), sent[28]), Is.EqualTo((10f, -20f, 30f, 1.5f, 0f, -1f, (byte)33)));
        }

        [TestCase(16.0)]
        [TestCase(1000.0 / 60)]
        [TestCase(1000.0 / 144)]
        [TestCase(33.0)]
        public void FifteenPosesASecondWhileWalkingAndOneWhileStanding(double frame)
        {
            using var p = new Player(_dir);
            int perSecond = (int)Math.Round(1000 / frame);
            p.Leader(0);
            p.Frames(perSecond, frame);
            p.Poses();
            p.Frames(10 * perSecond, frame, i => p.Leader(i * 0.5f, speed: 30, gait: 20));
            Assert.That(p.Poses().Count, Is.InRange(146, 151), "10 s of walking");
            p.Leader(10 * perSecond * 0.5f);
            p.Frames(perSecond, frame);
            p.Poses();
            p.Frames(10 * perSecond, frame);
            Assert.That(p.Poses().Count, Is.InRange(9, 11), "10 s of standing");
            p.State.SceneBits = 1;
            p.Frames(1, 70);
            Assert.That(p.Poses().Count, Is.EqualTo(1), "a battle begins");
            p.Frames(10 * perSecond, frame);
            Assert.That(p.Poses().Count, Is.InRange(9, 11), "10 s of battle");
        }

        [TestCase("map")]
        [TestCase("x")]
        [TestCase("y")]
        [TestCase("z")]
        [TestCase("yaw")]
        [TestCase("speed")]
        [TestCase("gait")]
        [TestCase("bits")]
        public void AnyChangeGoesOutWithinATurn(string what)
        {
            using var p = new Player(_dir);
            p.Leader(1);
            p.Frames(3, 100);
            p.Poses();
            switch (what)
            {
                case "map": p.State.Map = 8; break;
                case "x": p.State.LeaderX += 0.1f; break;
                case "y": p.State.LeaderY += 0.1f; break;
                case "z": p.State.LeaderZ += 0.1f; break;
                case "yaw": p.State.LeaderYaw += 0.1f; break;
                case "speed": p.State.LeaderSpeed = 0.5f; break;
                case "gait": p.State.LeaderGait = 0.5f; break;
                case "bits": p.State.SceneBits = 2; break;
            }
            p.Frame(70);
            Assert.That(p.Poses().Count, Is.EqualTo(1));
            p.Frames(3, 100);
            Assert.That(p.Poses(), Is.Empty, "and once");
        }

        [Test]
        public void TheTickWrapsAtThirtyTwoBits()
        {
            using var p = new Player(_dir, now: 4294967296.0 - 1000);
            p.Leader(1);
            p.Now = 4294967296.0 - 50;
            p.Frame(0);
            p.Leader(2);
            p.Frame(100);
            Assert.That(p.Poses().Select(x => BitConverter.ToUInt32(x, 1)), Is.EqualTo(new[] { 4294967246u, 50u }));
        }

        [Test]
        public void NothingIsSentOutsideARoomOrOnTheWayOut()
        {
            using var p = new Player(_dir, join: false);
            void Walk(int from) => p.Frames(60, 16, i => p.Leader(from + i, speed: 30, gait: 20));
            Walk(0);
            Assert.That(p.Relays(), Is.Empty, "in the room list");
            p.Say(Player.Room());
            Walk(100);
            Assert.That(p.Relays(), Is.Empty, "while the join is replayed");
            p.Say(FakeRelay.ReplayDone(0));
            Walk(200);
            Assert.That(p.Poses().Count, Is.GreaterThan(10));
            p.Frame(250);
            p.Click("Leave the room");
            p.Poses();
            Walk(300);
            Assert.That(p.Poses(), Is.Empty, "the leave is asked for");
            p.Say(FakeRelay.RoomLeft(0));
            Walk(400);
            Assert.That(p.Poses(), Is.Empty);
            p.Say(Player.Room(), FakeRelay.ReplayDone(0));
            p.Frame(100);
            Assert.That(p.Poses().Count, Is.GreaterThan(0), "a new room has seen nothing of us");
            p.Poses();
            p.Say(FakeRelay.RoomUpdated(1, "{}"));
            p.Poses();
            Walk(500);
            Assert.That(p.Poses(), Is.Empty, "a room of shared battles is left, not walked in");
        }

        [Test]
        public void APoseTheLinkRefusesIsTriedAgain()
        {
            using var p = new Player(_dir);
            p.Leader(1);
            var body = new byte[] { 0x02 };
            while (p.Link.Send(body) == null) { }
            p.Frame(0);
            Assert.That(p.Poses(), Is.Empty);
            p.Frames(20, 60);
            Assert.That(p.Poses().Count, Is.InRange(1, 2), "nothing changed since, and it still goes out");
        }

        [Test]
        public void TheTypingBitIsTheSendersToAddAndFadesByItself()
        {
            var lua = Libraries(@"
Pose = require('lib.pose')
Room = require('lib.room')
Lobby = require('lib.lobby')
room = Room.new{ decode = function() end, encode = function() end }
room:open(1, 1, 256)
room:take{ type = 'RoomJoined', code = 'BCDF', name = '', mode = 4, max_players = 8, host = 7, you = 9, settings = '{}', members = {} }
sent = {}
sender = Pose.sender(room, function(m) sent[#sent + 1] = Pose.decode(m.payload).state return true end)
state = { leader = { x = 1, y = 2, z = 3, yaw = 0, speed = 0, gait = 0 }, scene = { bits = 2 }, speed = 1, paused = false, room = { id = 7 } }
sender:tick(1000, state, false, 0) sender:tick(1100, state, true, 0) sender:tick(1200, state, true, 0) sender:tick(1300, state, false, 0)
lobby = Lobby.new{}
before = lobby:typing(5000)
lobby.typed_ms = 5000
during, after = lobby:typing(7999), lobby:typing(8000)
");
            Assert.That(lua.DoString("return table.concat(sent, ' ')").String, Is.EqualTo("2 66 2"));
            Assert.That(lua.DoString("return tostring(before) .. ' ' .. tostring(during) .. ' ' .. tostring(after)").String, Is.EqualTo("false true false"));
        }

        // ---- lib/room.lua: the channels whose newest message counts ---------------------------------------------------

        [Test]
        public void OnlyTheNewestMessageOfAMemberWaitsOnAnOpenedChannel()
        {
            var lua = Libraries(@"
proto = require('lib.proto')
Room = require('lib.room')
room = Room.new{ decode = function() end, encode = function() end }
room:open(1, 1, 64)
function skim(body) return (room:skim(body)) end
function take(body) room:skim(body) room:take(proto.decode(body)) end
function waiting()
  local t = {}
  room:newest(1, function(member, body) t[#t + 1] = member.id .. ':' .. body:unicode(29) end)
  return table.concat(t, ' ')
end
");
            string Waiting() => lua.DoString("return waiting()").String;
            void Skim(params byte[][] bodies)
            { foreach (var b in bodies) Assert.That(lua.Call(lua.Globals.Get("skim"), DynValue.NewString(FakeRelay.Text(b))).Boolean, Is.True, "never decoded with the rest"); }
            void Take(byte[] body) => lua.Call(lua.Globals.Get("take"), DynValue.NewString(FakeRelay.Text(body)));
            byte[] On(uint from, byte channel, params byte[] payload) => FakeRelay.Relayed(from, channel, 1, 5, payload);
            Take(Player.Room());
            Skim(On(7, 1, 1, 10), On(7, 1, 1, 11), On(9, 1, 1, 20), On(7, 1, 1, 12));
            Assert.That(Waiting(), Is.EqualTo("7:12 9:20"));
            Assert.That(Waiting(), Is.Empty, "each once");
            Skim(On(7, 1, 2, 10), On(7, 2, 1, 10), On(7, 1, new byte[80]), On(7, 1), On(7, 3, 1, 10));
            Assert.That(Waiting(), Is.Empty, "another kind, a channel not opened, too long, empty, a battle's");
            Assert.That(lua.DoString("return room.ignored .. ' ' .. room.dropped").String, Is.EqualTo("4 1"));
            Skim(On(12, 1, 1, 30));
            Assert.That(Waiting(), Is.Empty);
            Take(FakeRelay.MemberJoined(new FakeRelay.Member(12, "Wakka")));
            Assert.That(Waiting(), Is.EqualTo("12:30"), "it waits for the sender's own arrival to be read");
            Skim(On(12, 1, 1, 31), On(7, 1, 1, 13));
            Take(FakeRelay.MemberLeft(12, 0));
            Take(FakeRelay.MemberJoined(new FakeRelay.Member(12, "Wakka")));
            Assert.That(Waiting(), Is.EqualTo("7:13"), "nothing outlives a stay");
            Skim(On(7, 1, 1, 14));
            Take(Player.Room());
            Assert.That(Waiting(), Is.Empty);
        }
    }
}
