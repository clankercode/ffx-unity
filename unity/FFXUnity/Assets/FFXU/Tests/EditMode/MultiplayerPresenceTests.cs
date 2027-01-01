// FFXU (lane B605, mp-plugin-presence): players in a room see each other. The multiplayer mod's Pose (channel 1), the
// figures it moves and the place names (channel 2), each against bytes written here, apart from the mod's own Lua.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime;
using FFXU.Runtime.Field;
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
            RemoteFigures.ResetForTest();
        }

        [TearDown]
        public void RemoveFolder()
        {
            RemoteFigures.ResetForTest();
            WalkModel.ResetForTest();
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

        // ---- lib/pose.lua, the message -------------------------------------------------------------------------------

        /// <summary>A Pose as another client writes it: the base, and the tails up to <paramref name="size"/> bytes. Of one who walks as
        /// Tidus, unless it says another: 0 is "just my ring".</summary>
        private static byte[] Pose(uint tick = 1, ushort room = 7, float x = 0, float y = 0, float z = 0, float facing = 0, float speed = 0,
            byte anim = 0, byte state = 0, ushort model = 1, float gait = -1, byte caps = 0, byte slot = 0xFF, ushort key = 0, byte caps2 = 0,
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
            public readonly ModNetServices Services;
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

            /// <param name="duels">With a game behind it that can fight duels; without one the mod claims none.</param>
            public Player(string dir, bool join = true, double now = 1000, bool walker = false, bool duels = false)
            {
                Services = duels ? new ModBattleSyncServices() : new ModNetServices();
                Now = now;
                RemoteFigures.ClockForTest = () => Now;
                Host = new ModHost(Services, State, id => id == Id || walker && id == "walk-model", () => Now / 1000)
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
                Host.BeginFrame();
                Host.PollNet();
                MostSteps = Math.Max(MostSteps, ModFrames.Fire(Host, Mod));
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
            using var p = new Player(_dir, duels: true);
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
            Assert.That((F(sent[0], 31), FakeRelay.Hex(sent[0].Skip(35).ToArray())), Is.EqualTo((37.5f, "46ff000040")),
                "the gait; and what this game claims in a Wander room: duels, both parity rules, and the hash without the cues");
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
            p.Say(FakeRelay.RoomUpdated(9, "{}"));
            p.Poses();
            Walk(500);
            Assert.That(p.Poses(), Is.Empty, "a room this version cannot play is left, not walked in");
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

        /// <summary>An Error the relay sends about something else clears the wish to leave; the room is still not one to walk in (review 2).</summary>
        [Test]
        public void ARoomWeCannotPlayGetsNoPoseEvenWhenTheLeaveFails()
        {
            using var p = new Player(_dir);
            void Walk(int from) => p.Frames(30, 16, i => p.Leader(from + i, speed: 30, gait: 20));
            p.Say(p.From(7, 1, Pose()));
            Walk(0);
            Assert.That((p.Poses().Count > 0, RemoteFigures.All.Count), Is.EqualTo((true, 1)));
            p.Say(FakeRelay.RoomUpdated(9, "{}"), FakeRelay.Error(7, "no"));
            p.Relays();
            p.Dialer.Say(p.Link, p.From(7, 1, Pose()), p.From(7, 2, Place(7, "Besaid")));
            Walk(100);
            Assert.That(p.Relays().Where(r => r.Channel == 1 || r.Channel == 2), Is.Empty, "neither poses nor places");
            Assert.That(RemoteFigures.All, Is.Empty);
            p.Say(FakeRelay.RoomUpdated(4, "{}"), p.From(7, 1, Pose()));
            Walk(200);
            Assert.That((p.Poses().Count > 0, RemoteFigures.All.Count), Is.EqualTo((true, 1)), "a Wander room again");
        }

        // ---- lib/avatars.lua, on the figures of API 60 ----------------------------------------------------------------

        private static string Figures() => string.Join(" ", RemoteFigures.All.Select(f => f.Name + ":" + f.Model + (f.Visible ? "" : "-")));
        private static readonly FakeRelay.Member Auron = new FakeRelay.Member(12, "Auron", 0xE57373FF);

        [Test]
        public void AMembersPosesMoveTheirFigure()
        {
            using var p = new Player(_dir);
            p.Leader(0);
            p.Frame();
            Assert.That(RemoteFigures.All, Is.Empty, "a member never seen has no figure");
            p.Say(p.From(7, 1, Pose(tick: 5, room: 7, x: 10, y: -2, z: 30, facing: 1.5f, speed: 57, gait: 37.5f, model: 2), 4000));
            var f = RemoteFigures.All.Single();
            Assert.That((f.Owner, f.Name, f.Model, f.Visible), Is.EqualTo((Id, "Yuna", 2, true)));
            Assert.That(f.Color, Is.EqualTo(new Color32(0xBA, 0x68, 0xC8, 0xFF)), "the relay's colour of them");
            var n = f.Playout.Newest;
            Assert.That((n.T, n.Room, n.X, n.Y, n.Z, n.Facing, n.Speed, n.Gait), Is.EqualTo((5000.0, 7, 10f, -2f, 30f, 1.5f, 57f, 37.5f)),
                "the time is the relay's: a desktop player's tick only counts poses");
            p.Say(p.From(7, 1, Pose(tick: 6, room: 7, x: 11, model: 2), 4066));
            Assert.That((RemoteFigures.All.Single(), f.Playout.Count, f.Playout.Newest.X), Is.EqualTo((f, 2, 11f)), "the same figure walks on");
            p.Frames(20);
            Assert.That(f.Playout.Count, Is.EqualTo(2), "each pose once");
            p.Say(p.From(7, 1, Pose(x: float.NaN), 4100), p.From(7, 1, Pose(size: 20), 4100), p.From(99, 1, Pose(), 4100), p.From(9, 1, Pose(), 4100));
            Assert.That((RemoteFigures.All.Count, f.Playout.Count), Is.EqualTo((1, 2)), "an unreadable pose, a stranger's, our own");
        }

        [Test]
        public void AMemberSomewhereElseIsHiddenAndNotRemoved()
        {
            using var p = new Player(_dir);
            p.Leader(0);
            p.Say(p.From(7, 1, Pose(room: 7, model: 2)));
            var f = RemoteFigures.All.Single();
            foreach (var (room, state, seen) in new[]
                     {
                         (7, 1, false), (7, 0, true), (7, 16, false), (7, 32, false), (7, 2 + 4 + 8 + 64, true), (8, 0, false), (7, 0, true), (7, 1 + 64, false),
                     })
            {
                p.Say(p.From(7, 1, Pose(room: (ushort)room, state: (byte)state, model: 2)));
                Assert.That((RemoteFigures.All.Single() == f, f.Visible), Is.EqualTo((true, seen)), "room " + room + ", state " + state);
            }
            p.Say(p.From(7, 1, Pose(room: 7, model: 2)));
            p.State.Map = 8;
            p.Frame();
            Assert.That(f.Visible, Is.False, "we went elsewhere");
            p.State.Map = 7;
            p.Frame();
            Assert.That(f.Visible, Is.True, "and came back");
        }

        /// <summary>The web version's table (avatar.mjs AVATARS) and the desktop mod's (AvatarModels.All), in the order of both, with
        /// FFXU's id of each.</summary>
        private static readonly (int Key, string Name, string Id)[] Roster =
        {
            (0x0001, "Tidus", "tidus"), (0x0002, "Yuna", "yuna"), (0x0003, "Auron", "auron"), (0x0004, "Kimahri", "kimahri"),
            (0x0005, "Wakka", "wakka"), (0x0006, "Lulu", "lulu"), (0x0007, "Rikku", "rikku"), (0x0008, "Seymour", "seymour"),
            (0x20EE, "Jecht", "jecht"), (0x20FA, "Braska", "braska"), (0x20F8, "Yunalesca", "yunalesca"), (0x2101, "Cid", "cid"),
            (0x211B, "Maester Kinoc", "kinoc"), (0x20AF, "Botta", "botta"),
        };

        [Test]
        public void MembersWalkAsTheirPosesSay()
        {
            using var p = new Player(_dir);
            p.Leader(0);
            p.Say(p.From(7, 1, Pose()));
            var f = RemoteFigures.All.Single();
            foreach (var (key, name, id) in Roster)
            {
                p.Say(p.From(7, 1, Pose(model: (ushort)key)));
                Assert.That((RemoteFigures.All.Single() == f, f.Model, f.Visible), Is.EqualTo((true, key, true)), name);
                Assert.That(WalkModel.TryByKey(key, out var member), Is.True, name);
                Assert.That((member.Id, member.Label), Is.EqualTo((id, name)));
            }
        }

        /// <summary>0 is "just my ring" in the web version and the desktop mod, and a number they do not know is drawn as nobody: no
        /// figure, and all else as for everybody (the arrow, the window).</summary>
        [Test]
        public void WhoSendsNoModelOrOneNobodyKnowsHasNoFigure([Values(0, 9, 0x20F7, 0xFFFF)] int none)
        {
            using var p = new Player(_dir);
            Enter(p, 7, "Besaid - Village");
            p.Leader(0);
            byte[] Ring(float x = 0, byte state = 0) => p.From(7, 1, Pose(x: x, state: state, model: (ushort)none));
            void Seen(string figures, bool arrow, string when)
            {
                p.Frames(3);
                Assert.That(Figures(), Is.EqualTo(figures), when);
                Assert.That(p.Host.Markers.Find(Id, "player-7") != null, Is.EqualTo(arrow), when + ": the arrow");
            }
            p.Say(Ring());
            Seen("", true, "from the first pose on");
            Assert.That(Shown(p), Does.StartWith("Yuna|Besaid - Village|here"));
            p.Say(Ring(5));
            p.Say(FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Lady Yuna", 0x81C784FF)));
            Seen("", true, "moved, and with another name");
            p.Say(p.From(7, 1, Pose(x: 6, model: 2)));
            Seen("Lady Yuna:2", true, "picks somebody");
            Assert.That(RemoteFigures.All.Single().Playout.Newest.X, Is.EqualTo(6f), "who stands where they are at once");
            p.Say(Ring(7));
            Seen("", true, "and the ring again");
            p.Say(Ring(7, state: 1));
            Seen("", false, "in a battle");
            p.Say(p.From(7, 1, Pose(x: 8, model: 0x211B)));
            Seen("Lady Yuna:" + 0x211B, true, "back");
            p.Say(Ring());
            p.Say(FakeRelay.MemberLeft(7, 0));
            Seen("", false, "gone");
        }

        /// <summary>Auto is what a player sends, by the rule all clients share: the place among those who play, round the seven.</summary>
        [Test]
        public void OnAutoWeGoOutAsOurPlaceInTheRoomSays()
        {
            using var p = new Player(_dir, join: false);
            p.Leader(0);
            ushort Ours() { p.Frame(1000); return BitConverter.ToUInt16(p.Poses().Last(), 29); }
            var before = new[] { new FakeRelay.Member(13, "Maechen", spectator: 1) }
                .Concat(Enumerable.Range(20, 6).Select(i => new FakeRelay.Member((uint)i, "P" + i))).ToArray();
            p.Join(before);
            Assert.That(Ours(), Is.EqualTo(2), "the second: after Yuna");
            p.Say(FakeRelay.MemberLeft(7, 0));
            Assert.That(Ours(), Is.EqualTo(1), "one before us left: we move up");
            // the others are drawn as they say, whatever place they have
            p.Say(p.From(20, 1, Pose(model: 7)), p.From(21, 1, Pose(model: 7)), p.From(13, 1, Pose(model: 3)));
            Assert.That(Figures(), Is.EqualTo("P20:7 P21:7"), "and one who watches is nobody");
        }

        /// <summary>No pose of ours says "ring" while Auto does not know yet whom it gives us: the others' figure of us would go.</summary>
        [Test]
        public void NoPoseOfOursIsAFalseRing()
        {
            using var p = new Player(_dir, join: false);
            for (int round = 0; round < 4; round++)
            {
                p.Dialer.Say(p.Link, Player.Room(), FakeRelay.ReplayDone(0));
                p.Frames(40, 40, i => p.Leader(i, speed: 30, gait: 20));
                p.Heard = round % 2 == 0;
                p.Frames(20, 1000, i => p.Leader(i, speed: 30, gait: 20));
                p.Heard = true;
                var sent = p.Poses();
                Assert.That(sent, Is.Not.Empty);
                Assert.That(sent.Select(b => BitConverter.ToUInt16(b, 29)), Is.All.EqualTo(2), "round " + round);
                if (p.Link.State != NetState.Up) break;
                p.Say(FakeRelay.RoomLeft(0));
            }
        }

        [Test]
        public void TheFigureFollowsAMembersRecordAndEndsWithTheirStay()
        {
            using var p = new Player(_dir);
            p.Leader(0);
            p.Say(FakeRelay.MemberJoined(Auron), p.From(7, 1, Pose()), p.From(12, 1, Pose(model: 3)));
            Assert.That(Figures(), Is.EqualTo("Yuna:1 Auron:3"));
            p.Say(FakeRelay.MemberUpdated(new FakeRelay.Member(12, "Sir Auron", 0x81C784FF)));
            Assert.That(Figures(), Is.EqualTo("Yuna:1 Sir Auron:3"));
            Assert.That(RemoteFigures.All[1].Color, Is.EqualTo(new Color32(0x81, 0xC7, 0x84, 0xFF)));
            p.Say(FakeRelay.MemberUpdated(new FakeRelay.Member(12, "Sir Auron", spectator: 1)));
            Assert.That(Figures(), Is.EqualTo("Yuna:1"));
            p.Say(FakeRelay.MemberUpdated(Auron), p.From(12, 1, Pose(model: 3)));
            Assert.That(Figures(), Is.EqualTo("Yuna:1 Auron:3"));
            p.Say(FakeRelay.MemberLeft(12, 2));
            Assert.That(Figures(), Is.EqualTo("Yuna:1"));
            p.Say(FakeRelay.MemberJoined(Auron));
            Assert.That(Figures(), Is.EqualTo("Yuna:1"), "a new stay has shown nothing yet");
        }

        /// <summary>What the relay says of a member's link: 0 up, 1 quiet, 2 lost, 3 away.</summary>
        private static byte[] MemberLink(uint id, byte state) => FakeRelay.Body(0x93, w => { w.Write(id); w.Write(state); w.Write(state == 2 ? 60000u : 0u); });

        /// <summary>Whose link is lost or away sends no poses: the figure would stand about as if they were there (review 2).</summary>
        [Test]
        public void AMemberWhoseLinkIsLostOrAwayIsNotShownAsHere()
        {
            using var p = new Player(_dir);
            Enter(p, 7, "Besaid - Village");
            p.Leader(0);
            p.Say(p.From(7, 1, Pose()));
            var f = RemoteFigures.All.Single();
            foreach (var (link, seen) in new[] { (2, false), (0, true), (3, false), (2, false), (1, true) })
            {
                p.Say(MemberLink(7, (byte)link));
                Assert.That((RemoteFigures.All.Single() == f, f.Visible), Is.EqualTo((true, seen)), "link " + link);
                Assert.That(Shown(p), Is.EqualTo("Yuna|Besaid - Village|" + (seen ? "here" : "") + "; Tidus|Besaid - Village|"), "link " + link);
            }
            p.Say(MemberLink(7, 2), p.From(7, 1, Pose(x: 5)));
            Assert.That((f.Visible, f.Playout.Newest.X), Is.EqualTo((false, 5f)), "a late pose moves the figure and does not show it");
            // one who is away when we first hear of them
            p.Say(FakeRelay.MemberJoined(Auron), MemberLink(12, 3), p.From(12, 1, Pose(model: 3)));
            Assert.That(Figures(), Is.EqualTo("Yuna:1- Auron:3-"));
            p.Say(MemberLink(12, 0), MemberLink(7, 0));
            Assert.That(Figures(), Is.EqualTo("Yuna:1 Auron:3"));
        }

        [TestCase("left")]
        [TestCase("kicked")]
        [TestCase("closed")]
        [TestCase("asked to leave")]
        [TestCase("another mode")]
        [TestCase("link lost")]
        [TestCase("disconnected")]
        [TestCase("mod stopped")]
        public void NobodyStandsAboutOnceWeAreOut(string how)
        {
            using var p = new Player(_dir);
            p.Leader(0);
            p.Say(FakeRelay.MemberJoined(Auron), p.From(7, 1, Pose()), p.From(12, 1, Pose()));
            Assert.That(RemoteFigures.All.Count, Is.EqualTo(2));
            p.Frame(250);
            switch (how)
            {
                case "left": p.Say(FakeRelay.RoomLeft(0)); break;
                case "kicked": p.Say(FakeRelay.RoomLeft(2)); break;
                case "closed": p.Say(FakeRelay.RoomLeft(4)); break;
                case "asked to leave": p.Click("Leave the room"); p.Frame(); break;
                case "another mode": p.Say(FakeRelay.RoomUpdated(9, "{}")); break;
                case "link lost": p.Heard = false; p.Frames(40, 1000); break;
                case "disconnected": p.Click("Disconnect"); p.Frames(3); break;
                case "mod stopped": p.Host.UnloadAll(); break;
            }
            Assert.That(RemoteFigures.All, Is.Empty);
        }

        private static readonly string[] AvatarRows = { "avatar", "avatar_2", "avatar_3" };
        /// <summary>Presses an avatar's button, whichever row it is in.</summary>
        private static void PickAvatar(Player p, string label)
        {
            string row = AvatarRows.Single(r => p.Item(r).Tabs.Any(t => t.Label == label));
            p.Pick(row, p.Item(row).Tabs.Single(t => t.Label == label).Id);
            p.Frame(250);
        }
        private static string PickedAvatar(Player p) => AvatarRows.SelectMany(r => p.Item(r).Tabs).Single(t => t.Active).Label;

        [Test]
        public void ThePlayerPicksTheirAvatarAndItIsKept()
        {
            using (var p = new Player(_dir))
            {
                p.Leader(0);
                p.Frame(250);
                Assert.That(AvatarRows.SelectMany(r => p.Item(r).Tabs).Select(t => t.Label), Is.EqualTo(new[] { "Auto", "Ring only" }.Concat(Roster.Select(r => r.Name))));
                Assert.That(PickedAvatar(p), Is.EqualTo("Auto"));
                Assert.That(BitConverter.ToUInt16(p.Poses().Last(), 29), Is.EqualTo(2), "auto: the second in the room");
                PickAvatar(p, "Rikku");
                Assert.That(PickedAvatar(p), Is.EqualTo("Rikku"));
                Assert.That(BitConverter.ToUInt16(p.Poses().Last(), 29), Is.EqualTo(7));
            }
            using var again = new Player(_dir);
            again.Leader(0);
            again.Frame(250);
            Assert.That(BitConverter.ToUInt16(again.Poses().Last(), 29), Is.EqualTo(7));
            PickAvatar(again, "Auto");
            Assert.That(BitConverter.ToUInt16(again.Poses().Last(), 29), Is.EqualTo(2));
        }

        /// <summary>Everybody goes out under the number the web version and the desktop mod have for them, all sixteen bits, is kept,
        /// and is how our own character is drawn: "Maester Kinoc" is FFXU's kinoc.</summary>
        [Test]
        public void EveryAvatarGoesOutIsWornAndKept()
        {
            foreach (var (key, name, id) in Roster)
            {
                using (var p = new Player(_dir))
                {
                    p.Leader(0);
                    p.Frame(250);
                    PickAvatar(p, name);
                    Assert.That(PickedAvatar(p), Is.EqualTo(name));
                    Assert.That(BitConverter.ToUInt16(p.Poses().Last(), 29), Is.EqualTo(key), name);
                    Assert.That((WalkModel.Overridden, WalkModel.ActiveMember), Is.EqualTo((true, id)), "and our own character is drawn so");
                    Assert.That(p.Services.Logs.Where(l => l.Contains("override_leader_model")), Is.Empty, name);
                }
                using var again = new Player(_dir);
                again.Leader(0);
                again.Frame(250);
                Assert.That(BitConverter.ToUInt16(again.Poses().Last(), 29), Is.EqualTo(key), name + " again");
            }
            var lua = Libraries();
            Assert.That(Decode(lua, Pose(model: 0x20EE)).Table.Get("model").Number, Is.EqualTo(0x20EE));
        }

        /// <summary>"Ring only": 0 goes out, so nobody draws a figure of us, and our own character is as it is outside of rooms.</summary>
        [Test]
        public void RingOnlyGoesOutAsNobodyAndLeavesOurOwnLooksAlone()
        {
            using (var p = Dressed())
            {
                Assert.That(Drawn(), Is.EqualTo("yuna"), "Auto");
                PickAvatar(p, "Ring only");
                Assert.That(PickedAvatar(p), Is.EqualTo("Ring only"));
                Assert.That(BitConverter.ToUInt16(p.Poses().Last(), 29), Is.Zero);
                Assert.That((Drawn(), WalkModel.Overridden), Is.EqualTo(("yuna:wedding", false)), "as the Walking model mod has it");
                PickAvatar(p, "Maester Kinoc");
                Assert.That(Drawn(), Is.EqualTo("kinoc"));
                PickAvatar(p, "Ring only");
                Assert.That(Drawn(), Is.EqualTo("yuna:wedding"));
            }
            using var again = new Player(_dir);
            again.Leader(0);
            again.Frame(250);
            Assert.That((PickedAvatar(again), WalkModel.Overridden), Is.EqualTo(("Ring only", false)), "kept");
            Assert.That(BitConverter.ToUInt16(again.Poses().Last(), 29), Is.Zero);
        }

        // ---- lane B618: our own character is drawn as the others see it -----------------------------------------------

        private static string Drawn() => WalkModel.ActiveMember + (WalkModel.ActiveOutfit.Length > 0 ? ":" + WalkModel.ActiveOutfit : "");

        /// <summary>In a room, connected, with the Walking model mod on Yuna's wedding dress (the owner's report of 2026-12-31).</summary>
        private Player Dressed(bool join = true)
        {
            var p = new Player(_dir, join, walker: true);
            Assert.That(p.Host.SetModSettingValue("walk-model", "walker", "yuna-wedding"), Is.True);
            p.Leader(0);
            p.Frame(250);
            return p;
        }

        [Test]
        public void InARoomWeAreDrawnAsTheOthersSeeUsAndNotAsAnotherModSays()
        {
            using var p = Dressed(join: false);
            Assert.That(Drawn(), Is.EqualTo("yuna:wedding"), "connected, and in no room");
            p.Join();
            p.Frame(250);
            Assert.That(Drawn(), Is.EqualTo("yuna"), "Auto, the second in the room: Yuna in her own clothes, as the others see her");
            PickAvatar(p, "Rikku");
            Assert.That((Drawn(), WalkModel.ChosenOutfit), Is.EqualTo(("rikku", "wedding")), "the other mod's choice is kept");
            PickAvatar(p, "Tidus");
            Assert.That(Drawn(), Is.EqualTo("tidus"), "Tidus too, though he is nobody's walking model");
            PickAvatar(p, "Auto");
            p.Say(FakeRelay.MemberLeft(7, 0));
            p.Frame(250);
            Assert.That(Drawn(), Is.EqualTo("tidus"), "Auto follows the round: we moved up");
            Assert.That(p.Host.Find("walk-model").Running, Is.True);
            Assert.That(p.Services.Logs.Where(l => l.Contains("walk-model")), Is.Empty);
        }

        [TestCase("left")]
        [TestCase("kicked")]
        [TestCase("closed")]
        [TestCase("asked to leave")]
        [TestCase("another mode")]
        [TestCase("link closed")]
        [TestCase("disconnected")]
        [TestCase("mod off")]
        public void OutOfTheRoomTheWalkingModelIsBack(string how)
        {
            using var p = Dressed();
            PickAvatar(p, "Rikku");
            Assert.That(Drawn(), Is.EqualTo("rikku"));
            switch (how)
            {
                case "left": p.Say(FakeRelay.RoomLeft(0)); break;
                case "kicked": p.Say(FakeRelay.RoomLeft(2)); break;
                case "closed": p.Say(FakeRelay.RoomLeft(4)); break;
                case "asked to leave": p.Click("Leave the room"); p.Frame(); break;
                case "another mode": p.Say(FakeRelay.RoomUpdated(9, "{}")); break;
                case "link closed": p.Heard = false; p.Frames(200, 1000); break;
                case "disconnected": p.Click("Disconnect"); p.Frames(3); break;
                case "mod off": p.Host.SetEnabled(Id, false); break;
            }
            Assert.That(Drawn(), Is.EqualTo("yuna:wedding"));
            Assert.That(WalkModel.Overridden, Is.False);
        }

        /// <summary>A link that is lost and comes back leaves us in the room: nobody changes their looks for that while.</summary>
        [Test]
        public void ALinkThatIsTriedAgainChangesNobodysLooks()
        {
            using var p = Dressed();
            PickAvatar(p, "Rikku");
            p.Heard = false;
            for (int i = 0; i < 60 && p.Link.State != NetState.Resuming; i++) p.Frame(1000);
            Assert.That(p.Link.State, Is.EqualTo(NetState.Resuming));
            p.Frame();
            Assert.That(Drawn(), Is.EqualTo("rikku"));
        }

        /// <summary>What the busiest frame may take of the steps a call is never stopped under: a tenth stays for what no test thought of.</summary>
        private const long MostInAFrame = ModBudget.FreeSteps * 9 / 10;

        /// <summary>The others in a full room: seven players, and the eight who watch (the relay's limit), who send poses too.</summary>
        private static uint[] Others(int count) => new uint[] { 7, 20, 21, 22, 23, 24, 25 }.Concat(Enumerable.Range(40, count - 8).Select(i => (uint)i)).ToArray();
        private static FakeRelay.Member Of(uint id, int n = 0) =>
            // (a dark colour of their own each: those take work to make readable)
            new FakeRelay.Member(id, "Player number " + id, 0x101010FF + id * 0x00020300, (byte)(id >= 40 ? 1 : 0)) { Ready = (byte)(n % 2) };
        /// <summary>A room of <paramref name="count"/>, us included.</summary>
        private static uint[] Full(Player p, int count)
        {
            p.Join(Others(count).Skip(1).Select(id => Of(id)).ToArray());
            return Others(count);
        }

        /// <summary>Everybody walking at the desktop's 20 poses a second: steps are the test, the times are for the README.</summary>
        [Test]
        public void AFullRoomWalkingStaysFarUnderTheFramesBudget([Values] bool window, [Values(8, 16)] int count)
        {
            using var p = new Player(_dir, join: false);
            uint[] ids = Full(p, count);
            if (!window) p.Host.RunAction(Id, "window");
            var clock = new System.Diagnostics.Stopwatch();
            var times = new List<double>();
            long most = 0, all = 0;
            int collections = 0;
            double worstOfTheRest = 0;
            void Walk(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    p.Leader(i * 0.5f, speed: 30, gait: 20);
                    if (i % 3 == 0) p.Dialer.Say(p.Link, ids.Select(id => p.From(id, 1, Pose((uint)i, 7, i + id, 0, i, 1, 57, model: 3, gait: 37), (ulong)p.Now)).ToArray());
                    p.Now += 1000.0 / 60;
                    p.Link.Pump();
                    p.Host.PollNet();
                    p.Host.BeginFrame();
                    int before = GC.CollectionCount(0);
                    clock.Restart();
                    long steps = ModFrames.Fire(p.Host, p.Mod);
                    times.Add(clock.Elapsed.TotalMilliseconds);
                    if (GC.CollectionCount(0) != before) collections++;
                    else worstOfTheRest = Math.Max(worstOfTheRest, times[times.Count - 1]);
                    most = Math.Max(most, steps);
                    all += steps;
                    Assert.That(p.Mod.Running, Is.True, p.Mod.Error);
                }
            }
            Walk(300); // compiled and warm
            times.Clear(); most = all = 0; collections = 0; worstOfTheRest = 0;
            Walk(3000);
            double mean = times.Average();
            times.Sort();
            TestContext.Out.WriteLine($"{count} members, window {(window ? "open" : "shut")}: mean {mean:0.000} ms, p99 {times[times.Count * 99 / 100]:0.000} ms, " +
                $"worst {times[times.Count - 1]:0.000} ms, {all / 3000} steps a frame, most {most}; {collections} frames with a garbage collection, worst without {worstOfTheRest:0.000} ms");
            Assert.That(RemoteFigures.All.Count, Is.EqualTo(7));
            Assert.That(RemoteFigures.All.Min(f => f.Playout.Newest.X), Is.GreaterThan(2990), "everybody's poses are read as they come");
            // (eight players: 9,998 in the worst frame, the same in every run. The bound is this test's own, a little over that, and not a
            // limit a player could meet: a mod has ModBudget.FreeSteps, 20,000, in any frame. It was half of those, two steps away.)
            Assert.That(most, Is.LessThan(count == 8 ? 11_000 : MostInAFrame), "steps, a count, not a time");
        }

        /// <summary>Everybody at once with poses that read and records that change: no frame takes the steps the mod may be stopped after.</summary>
        [Test]
        public void AFloodOfPosesNeverStopsTheMod([Values(10, 30)] int fps, [Values(8, 16)] int count)
        {
            using var p = new Player(_dir, join: false);
            uint[] ids = Full(p, count);
            string settings = "{\"x\":\"" + new string('x', 4000) + "\"}";
            p.MostSteps = 0;
            for (int i = 0, n = 0; i < 20 * fps; i++)
            {
                p.Leader(i * 0.5f, speed: 30, gait: 20);
                while (p.Link.Stats().Waiting < 200)
                {
                    uint id = ids[n / 8 % ids.Length];
                    p.Dialer.Say(p.Link, (n++ % 8) switch
                    {
                        0 => p.From(id, 1, Pose((uint)n, (ushort)(7 + n % 2), n % 1000, state: (byte)(n % 3), model: (ushort)(n % 9), size: 200)),
                        1 => FakeRelay.MemberUpdated(Of(id, n)),
                        2 => FakeRelay.MemberLeft(id, 0),
                        3 => FakeRelay.MemberJoined(Of(id, n)),
                        4 => FakeRelay.RoomUpdated(4, settings),
                        5 => p.From(id, 2, Place((ushort)(n % 300), new string('\u5CF6', 32))),
                        _ => p.From(id, 1, Pose((uint)n, 7, n % 1000, model: (ushort)(n % 9))),
                    });
                }
                p.Frame(1000.0 / fps);
            }
            TestContext.Out.WriteLine($"a flood with poses, room of {count}, {fps} fps: most {p.MostSteps} steps");
            Assert.That(p.MostSteps, Is.LessThan(MostInAFrame));
        }

        /// <summary>
        /// The party goes through a door: everybody's pose names another room and everybody's Place comes, all in one frame, or
        /// after a stall of ours with all that came meanwhile (review 1). Tried at each distance from the window's last draw.
        /// </summary>
        [Test]
        public void ARoomThatChangesPlaceTogetherNeverStopsTheMod([Values] bool window, [Values(8, 16)] int count, [Values(0, 500, 5000)] int stallMs)
        {
            using var p = new Player(_dir, join: false);
            uint[] ids = Full(p, count);
            if (!window) p.Host.RunAction(Id, "window");
            Enter(p, 7, "Besaid - Village");
            string longest = new string('\u5CF6', 31);
            int n = 0;
            byte[] At(uint id, ushort room) => p.From(id, 1, Pose((uint)n, room, ++n % 1000, 0, id, 1, 57, model: (ushort)(n % 9), gait: 37));
            p.Frames(60);
            p.MostSteps = 0;
            for (int door = 0; door < 40; door++)
            {
                ushort to = (ushort)(7 + (door + 1) % 2);
                for (int ms = 0; ms < stallMs; ms += 66) p.Dialer.Say(p.Link, ids.Select(id => At(id, (ushort)(15 - to))).ToArray());
                p.Dialer.Say(p.Link, ids.SelectMany(id => new[] { At(id, to), p.From(id, 2, Place(to, longest + door % 10)) }).ToArray());
                if (door % 4 == 0) Enter(p, 7 + door / 4 % 2, "Besaid - Beach");
                p.Leader(door, speed: 30, gait: 20);
                p.Frame(stallMs + 16);
                p.Frames((stallMs > 500 ? 30 : 13) + door, 16, i => { if (i % 4 == 0) p.Dialer.Say(p.Link, ids.Select(id => At(id, to)).ToArray()); });
                Assert.That(RemoteFigures.All.Select(f => (int)f.Playout.Newest.Room), Is.All.EqualTo((int)to), "a new place is known soon, half a second after the longest stall");
            }
            TestContext.Out.WriteLine($"through a door, room of {count}, window {(window ? "open" : "shut")}, {stallMs} ms stall: most {p.MostSteps} steps");
            Assert.That(p.MostSteps, Is.LessThan(MostInAFrame));
            if (window) Assert.That(Shown(p).Split(';').Count(x => x.Contains(longest + "9")), Is.EqualTo(ids.Length), "and everybody's name of it");
        }

        /// <summary>
        /// A full room left and joined again while the window waits to be drawn: the frame that reads the join knows only then how
        /// many cards it draws (review 2). Tried with each amount of traffic before the join, up to more than one frame takes.
        /// </summary>
        [Test]
        public void AFullRoomJoinedAgainNeverStopsTheMod([Values(8, 16)] int count, [Values] bool settings)
        {
            using var p = new Player(_dir, join: false);
            uint[] ids = Full(p, count);
            Enter(p, 7, "Besaid - Village");
            byte[] again = Player.Room(ids.Skip(1).Select(id => Of(id)).ToArray());
            byte[] Walking(int n) => p.From(ids[n % ids.Length], 1, Pose((uint)n, (ushort)(7 + n % 2), n % 1000, model: (ushort)(n % 8 + 1), size: 200));
            long most = 0;
            for (int before = 0; before < 90; before++)
            {
                p.Leader(before, speed: 30, gait: 20);
                p.Frames(20);
                p.Dialer.Say(p.Link, FakeRelay.MemberUpdated(Of(7, before)));
                p.Frame(1100); // drawn
                p.Dialer.Say(p.Link, FakeRelay.RoomLeft(0));
                p.Frame(1); // and to be drawn again, which is not due yet
                p.MostSteps = 0;
                if (settings) p.Dialer.Say(p.Link, FakeRelay.RoomUpdated(4, "{}"), FakeRelay.MemberUpdated(Of(7, before)));
                p.Dialer.Say(p.Link, Enumerable.Range(0, before).Select(Walking).ToArray());
                p.Dialer.Say(p.Link, again, FakeRelay.ReplayDone(0));
                p.Dialer.Say(p.Link, Enumerable.Range(0, 40).Select(Walking).ToArray());
                p.Frame(1100);
                p.Frames(10);
                most = Math.Max(most, p.MostSteps);
                Assert.That(RemoteFigures.All.Count, Is.EqualTo(7), "in the room again, everybody seen");
                Assert.That(Shown(p).Split(';').Length, Is.EqualTo(count), "and in the window");
            }
            TestContext.Out.WriteLine($"joined again, room of {count}, settings {settings}: most {most} steps");
            Assert.That(most, Is.LessThan(MostInAFrame));
        }

        /// <summary>
        /// The host sends settings at the relay's limits (300 messages and 1 MiB a second, 2 s of burst) while the players walk:
        /// what waits in the link does not grow at 10 frames a second, so the link does not close with "inbox full" (review 1).
        /// </summary>
        [Test]
        public void SettingsAtTheRelaysLimitsDoNotFillTheInboxWhileOthersWalk([Values(10, 30)] int fps, [Values(8, 16)] int count)
        {
            using var p = new Player(_dir, join: false);
            uint[] ids = Full(p, count);
            byte[] settings = FakeRelay.RoomUpdated(4, "{\"x\":\"" + new string('x', 4080) + "\"}");
            double messages = 600, bytes = 2 << 20, poses = 0;
            int early = 0, seconds = 55, n = 0;
            p.MostSteps = 0;
            for (int i = 0; i < seconds * fps; i++)
            {
                for (; messages >= 1 && bytes >= settings.Length; messages--, bytes -= settings.Length) p.Dialer.Say(p.Link, settings);
                messages = Math.Min(600, messages + 300.0 / fps);
                bytes = Math.Min(2 << 20, bytes + (double)(1 << 20) / fps);
                for (poses += (count == 8 ? 20.0 : 15.0) / fps; poses >= 1; poses--)
                { n++; p.Dialer.Say(p.Link, ids.Select(id => p.From(id, 1, Pose((uint)n, 7, n, 0, id, 1, 57, model: 3, gait: 37))).ToArray()); }
                p.Leader(i * 0.5f, speed: 30, gait: 20);
                p.Frame(1000.0 / fps);
                Assert.That(p.Link.Over, Is.False, $"the link closed after {i / fps} s");
                if (i == 5 * fps) early = p.Link.Stats().Waiting;
            }
            int late = p.Link.Stats().Waiting;
            TestContext.Out.WriteLine($"settings at the limits, room of {count}, {fps} fps: most {p.MostSteps} steps, waiting {early} after 5 s, {late} after {seconds} s");
            Assert.That(p.MostSteps, Is.LessThan(MostInAFrame));
            Assert.That(late, Is.LessThanOrEqualTo(Math.Max(early, 60)), "what waits grows until the link closes");
        }

        // ---- lib/place.lua: the name of the place each is in ----------------------------------------------------------

        /// <summary>A Place as another client writes it: u8 10, u16 room, then the name behind its u16 length.</summary>
        private static byte[] Place(ushort room, string name, byte kind = 10)
        {
            byte[] text = System.Text.Encoding.UTF8.GetBytes(name);
            return new[] { kind }.Concat(BitConverter.GetBytes(room)).Concat(BitConverter.GetBytes((ushort)text.Length)).Concat(text).ToArray();
        }

        private static string Shown(Player p)
        {
            p.Frame(250); // the window is drawn four times a second
            return string.Join("; ", p.Item("members").Cards.Select(c => $"{c.Title}|{c.Sub}|{(c.Chips.Any(x => x.Text == "here") ? "here" : "")}"));
        }

        private static List<string> Places(Player p)
        {
            var list = p.Relays().Where(r => r.Channel == 2).ToList();
            foreach (var r in list) Assert.That((r.Target, r.Flags), Is.EqualTo((0u, (byte)0)), "to the others, not kept by the relay");
            return list.Select(r => FakeRelay.Hex(r.Payload)).ToList();
        }

        private static void Enter(Player p, int map, string name)
        {
            (p.State.Map, p.State.MapName) = (map, name);
            p.Host.Fire(ModEvent.RoomEnter, map, 0, name);
        }

        [Test]
        public void APlaceIsItsRoomAndItsNameInUtf8()
        {
            var lua = Libraries();
            var encode = lua.DoString("return require('lib.place').encode");
            var decode = lua.DoString("return require('lib.place').decode");
            foreach (var (room, name) in new[] { ((ushort)7, "Besaid - Village"), ((ushort)0xFFFF, "\u30D3\u30B5\u30A4\u30C9\u5CF6"), ((ushort)300, "\u00CEle \uD83C\uDFDD"), ((ushort)1, ""),
                // letters whose low byte alone would be a control character
                ((ushort)2, "\u300C\u4E00\u3001\u5C0A\u3002\u0410 \uD83D\uDC1F") })
            {
                byte[] sent = lua.Call(encode, room, name).ToScalar().String.Select(c => (byte)c).ToArray();
                Assert.That(FakeRelay.Hex(sent), Is.EqualTo(FakeRelay.Hex(Place(room, name))), name);
                var back = lua.Call(decode, FakeRelay.Text(sent)).ToScalar().Table;
                Assert.That((back.Get("room").Number, back.Get("name").String), Is.EqualTo(((double)room, name)));
            }
        }

        [TestCase("a", 96, 1)]
        [TestCase("\u00EE", 48, 2)]
        [TestCase("\u5CF6", 32, 3)]
        [TestCase("\uD83C\uDFDD", 24, 4)]
        public void ALongNameIsCutBetweenTwoLetters(string letter, int most, int bytes)
        {
            var lua = Libraries();
            var encode = lua.DoString("return require('lib.place').encode");
            string Of(string name) => FakeRelay.Hex(lua.Call(encode, 7, name).ToScalar().String.Select(c => (byte)c).ToArray());
            string Times(int n) => string.Concat(Enumerable.Repeat(letter, n));
            Assert.That(Of(Times(most)), Is.EqualTo(FakeRelay.Hex(Place(7, Times(most)))), "just fits");
            Assert.That(Of(Times(most + 1)), Is.EqualTo(FakeRelay.Hex(Place(7, Times(most)))), "one too many");
            // one letter of a single byte first: the last one would end past the 96
            int fit = (96 - 1) / bytes;
            Assert.That(Of("x" + Times(200)), Is.EqualTo(FakeRelay.Hex(Place(7, "x" + Times(fit)))), "no half letter");
        }

        [Test]
        public void APlaceThatDoesNotReadIsDropped()
        {
            var lua = Libraries();
            var decode = lua.DoString("return require('lib.place').decode");
            bool Reads(byte[] payload) => lua.Call(decode, FakeRelay.Text(payload)).ToScalar().Type == DataType.Table;
            byte[] good = Place(7, "Besaid");
            for (int size = 0; size < good.Length; size++) Assert.That(Reads(good.Take(size).ToArray()), Is.False, size + " bytes");
            Assert.That(Reads(good), Is.True);
            Assert.That(Reads(good.Concat(new byte[] { 1, 2, 3 }).ToArray()), Is.True, "a later version's tail");
            Assert.That(Reads(Place(7, "Besaid", kind: 2)), Is.False, "another kind");
            Assert.That(Reads(Place(7, new string('a', 96))), Is.True);
            Assert.That(Reads(Place(7, new string('a', 97))), Is.False, "longer than a name may be");
            Assert.That(Reads(new byte[] { 10, 7, 0, 2, 0, 0xC3, 0x28 }), Is.False, "not UTF-8");
            var odd = lua.Call(decode, FakeRelay.Text(Place(7, "A\nB\tC"))).ToScalar().Table;
            Assert.That(odd.Get("name").String, Is.EqualTo("A B C"), "one line, whatever is in it");
            odd = lua.Call(decode, FakeRelay.Text(Place(7, "A\0B\u007FC\u0085D"))).ToScalar().Table;
            Assert.That(odd.Get("name").String, Is.EqualTo("A B C D"));
            // line and paragraph separators are spaces; marks nobody sees, that turn or join what stands beside them, are gone
            odd = lua.Call(decode, FakeRelay.Text(Place(7, "A\u2028B\u2029C"))).ToScalar().Table;
            Assert.That(odd.Get("name").String, Is.EqualTo("A B C"));
            foreach (char mark in "\u200B\u200C\u200D\u200E\u200F\u202A\u202B\u202C\u202D\u202E\u2060\u2066\u2067\u2068\u2069\uFEFF")
            {
                odd = lua.Call(decode, FakeRelay.Text(Place(7, "A" + mark + "B"))).ToScalar().Table;
                Assert.That(odd.Get("name").String, Is.EqualTo("AB"), "U+" + ((int)mark).ToString("X4"));
            }
            // letters that share their low byte with one of them, or stand beside them, stay
            const string kept = "\u3001\u0128\u012A-.()*f\u2010\u2026\u2027\u202F\u5CF6\uD83C\uDFDD\u30FC";
            odd = lua.Call(decode, FakeRelay.Text(Place(7, kept))).ToScalar().Table;
            Assert.That(odd.Get("name").String, Is.EqualTo(kept));
        }

        [Test]
        public void OurPlaceGoesOutOnJoiningAndOnEachRoomChangeAndNotOtherwise()
        {
            using var p = new Player(_dir, join: false);
            (p.State.Map, p.State.MapName) = (7, "Besaid - Village");
            p.Leader(1);
            p.Frames(60);
            Assert.That(Places(p), Is.Empty, "not in a room of players");
            p.Say(Player.Room(), FakeRelay.ReplayDone(0));
            Assert.That(Places(p), Is.EqualTo(new[] { FakeRelay.Hex(Place(7, "Besaid - Village")) }));
            p.Frames(200, before: i => p.Leader(i));
            Assert.That(Places(p), Is.Empty, "walking about in it");

            // the map's number turns before the load is over and its name is known
            p.State.Map = 8;
            p.Frames(100);
            Assert.That(Places(p), Is.Empty, "still loading");
            Enter(p, 8, "Besaid - Beach");
            p.Frames(100);
            Assert.That(Places(p), Is.EqualTo(new[] { FakeRelay.Hex(Place(8, "Besaid - Beach")) }));
            // the name of the last place on the first frame of a room, put right a little later
            Enter(p, 9, "Besaid - Beach");
            p.Frames(10);
            p.State.MapName = "S.S. Liki - Deck";
            p.Frames(100);
            Assert.That(Places(p), Is.EqualTo(new[] { FakeRelay.Hex(Place(9, "Besaid - Beach")), FakeRelay.Hex(Place(9, "S.S. Liki - Deck")) }));
            // a room without a name says nothing, until it has one
            Enter(p, 10, "");
            p.Frames(100);
            Assert.That(Places(p), Is.Empty);
            p.State.MapName = "Kilika - Port";
            p.Frames(100);
            Assert.That(Places(p), Is.EqualTo(new[] { FakeRelay.Hex(Place(10, "Kilika - Port")) }));
        }

        [Test]
        public void APlaceWaitsForTheReplayAndGoesOutAgainWhenTheLinkRefusesIt()
        {
            using var p = new Player(_dir, join: false);
            p.State.MapName = "Besaid - Village";
            p.Say(Player.Room());
            p.Frames(30);
            Assert.That(Places(p), Is.Empty, "the replay is not over");
            p.Say(FakeRelay.ReplayDone(0));
            Assert.That(Places(p).Count, Is.EqualTo(1));
            var body = new byte[] { 0x02 };
            while (p.Link.Send(body) == null) { }
            Enter(p, 8, "Besaid - Beach");
            p.Frame(0);
            Assert.That(Places(p), Is.Empty, "the link takes no more");
            p.Frames(20, 60);
            Assert.That(Places(p), Is.EqualTo(new[] { FakeRelay.Hex(Place(8, "Besaid - Beach")) }), "once, when it does again");
        }

        [Test]
        public void TheMembersCardsSayWhereEachIs()
        {
            using var p = new Player(_dir);
            Assert.That(Shown(p), Is.EqualTo("Yuna|Unknown|; Tidus||"), "nothing is known yet");
            p.State.MapName = "Besaid - Village";
            Enter(p, 7, "Besaid - Village");
            p.Say(p.From(7, 2, Place(20, "Luca - Dock 3")));
            Assert.That(Shown(p), Is.EqualTo("Yuna|Luca - Dock 3|; Tidus|Besaid - Village|"));
            p.Say(p.From(7, 2, Place(7, "Besaid - Village")));
            Assert.That(Shown(p), Is.EqualTo("Yuna|Besaid - Village|here; Tidus|Besaid - Village|"));
            foreach (byte[] bad in new[] { new byte[] { 10, 7 }, Place(20, "Luca", kind: 2), Place(20, new string('a', 97)), new byte[] { 10, 7, 0, 1, 0, 0xFF } })
                p.Say(p.From(7, 2, bad));
            Assert.That(Shown(p), Is.EqualTo("Yuna|Besaid - Village|here; Tidus|Besaid - Village|"), "what does not read changes nothing");
            // it is we who go
            Enter(p, 8, "Besaid - Beach");
            Assert.That(Shown(p), Is.EqualTo("Yuna|Besaid - Village|; Tidus|Besaid - Beach|"));
            // a stranger's place, and one said in our own name
            p.Say(p.From(99, 2, Place(20, "Luca")), p.From(9, 2, Place(20, "Luca")));
            Assert.That(Shown(p), Is.EqualTo("Yuna|Besaid - Village|; Tidus|Besaid - Beach|"));
            // gone and back: a new stay, nothing known
            p.Say(FakeRelay.MemberLeft(7, 0), FakeRelay.MemberJoined(new FakeRelay.Member(7, "Yuna")));
            Assert.That(Shown(p), Is.EqualTo("Tidus|Besaid - Beach|; Yuna|Unknown|"));
        }

        [Test]
        public void ALongPlaceIsCutToOneLineOfTheCardAndHereComesFirst()
        {
            using var p = new Player(_dir);
            Enter(p, 7, "Besaid - Village");
            string Sub(string name)
            {
                p.Say(p.From(7, 2, Place(7, name)));
                p.Frame(250);
                return p.Item("members").Cards[0].Sub;
            }
            Assert.That(Sub(new string('a', 60)), Is.EqualTo(new string('a', 60)));
            Assert.That(Sub(new string('a', 96)), Is.EqualTo(new string('a', 59) + "\u2026"));
            // letters of two UTF-16 halves each: never half a letter
            string pairs = string.Concat(Enumerable.Repeat("\U0001F41F", 12));
            Assert.That(Sub(new string('a', 48) + pairs), Is.EqualTo(new string('a', 48) + pairs.Substring(0, 10) + "\u2026"));
            Assert.That(Sub(new string('a', 47) + pairs), Is.EqualTo(new string('a', 47) + pairs.Substring(0, 12) + "\u2026"));
            var chips = p.Item("members").Cards[0].Chips;
            Assert.That(chips[0].Text, Is.EqualTo("here"));
            Assert.That(chips[0].Color, Is.Not.EqualTo(0u));
            Assert.That(chips.Skip(1).Select(c => c.Color), Has.None.EqualTo(chips[0].Color), "no other mark looks like it");
        }

        [Test]
        public void WhoWasThereBeforeUsIsKnownByTheirPose()
        {
            // the relay keeps poses for who comes later, and no places
            using var p = new Player(_dir);
            Enter(p, 7, "Besaid - Village");
            p.Say(p.From(7, 1, Pose(room: 7)));
            Assert.That(Shown(p), Is.EqualTo("Yuna|Besaid - Village|here; Tidus|Besaid - Village|"), "here: so in the place we are in");
            p.Say(p.From(7, 1, Pose(room: 20)));
            Assert.That(Shown(p), Is.EqualTo("Yuna|Elsewhere|; Tidus|Besaid - Village|"), "nobody said where");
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
