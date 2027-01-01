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
        private Script Libraries(string main = "") => Libraries(main, out _);

        private Script Libraries(string main, out ModHost host)
        {
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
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

        // ---- the bundled mod itself, with a scripted relay behind it and the game's state in hand -------------------

        /// <summary>The mod's keys as it binds them; <see cref="Taken"/> are somebody else's.</summary>
        private sealed class Services : ModNetServices, IModServices
        {
            public readonly List<string> Bound = new List<string>(), Taken = new List<string>(), Toasts = new List<string>();
            string IModServices.BindKey(string modId, string modName, string name, string key, string label)
            {
                if (Taken.Contains(key)) return "held";
                Bound.Add(name + "=" + key);
                return null;
            }
            void IModServices.Toast(string modId, string text, bool error) => Toasts.Add(text);
        }

        /// <summary>The mod switched on, connected as player 9 (Tidus) and in a Wander room of Yuna's (7); every clock injected.</summary>
        private sealed class Player : IDisposable
        {
            public readonly Services Services = new Services();
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public readonly ModState State = new ModState { Map = 7, Update = 1 };
            public readonly ModHost Host;
            public NetLink Link;
            public double Now = 1000;
            public long MostSteps;
            /// <summary>Whether the relay is heard at all: false cuts the line.</summary>
            public bool Heard = true;
            private long _linkMs = 1000, _heardMs;
            private int _read;

            public Player(string dir, bool join = true, params string[] taken)
            {
                Services.Taken.AddRange(taken);
                RemoteFigures.ClockForTest = () => Now;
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
                Leader(0);
                if (join) Join();
            }

            public ModHost.Mod Mod => Host.Find(Id);
            public ModWindow Window => Mod.OpenWindows.First();

            public static byte[] Room(params FakeRelay.Member[] more) => FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 9, "{}",
                new[] { new FakeRelay.Member(7, "Yuna", 0xBA68C8FF), new FakeRelay.Member(9, "Tidus", 0x4FC3F7FF) }.Concat(more).ToArray());

            /// <summary>In the room, its announce sent and out of the way.</summary>
            public void Join(params FakeRelay.Member[] more) { Say(Room(more), FakeRelay.ReplayDone(0)); Relays(); }

            /// <summary>What the relay sends, and the frames that read it.</summary>
            public void Say(params byte[][] bodies) { Dialer.Say(Link, bodies); Frame(); Frame(); }

            /// <summary>The relay's clock, as the mod's link counts it.</summary>
            public double RelayNow { get { Assert.That(Link.ServerNow(out double ms), Is.True); return ms; } }

            /// <summary>A relay of a member, stamped by the relay <paramref name="ago"/> ms before now.</summary>
            public byte[] From(uint member, byte channel, byte[] payload, double ago = 0) =>
                FakeRelay.Relayed(member, channel, 1, (ulong)(RelayNow - ago - 1000), payload);
            public byte[] Walk(uint member, float x, float z = 0, float facing = 0, ushort room = 7, byte state = 0) =>
                From(member, 1, Pose(room, x, -2, z, facing, state));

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

            public void Click(string button)
            {
                for (int i = 0; i < Window.Count; i++)
                    if (Window.Items[i].Kind == ModItemKind.Button && Window.Items[i].Text == button) { Host.Click(Window, i); return; }
                Assert.Fail("no button " + button);
            }

            /// <summary>The mod's own relays since the last call.</summary>
            public List<(byte Channel, uint Target, byte Flags, byte[] Payload)> Relays()
            {
                Link.Pump();
                var all = Dialer.All.SelectMany(c => c.Written).Where(b => b[0] == 0x06).ToList();
                var fresh = all.Skip(_read).Select(b => (Channel: b[1], Target: BitConverter.ToUInt32(b, 2), Flags: b[6], Payload: b.Skip(11).ToArray())).ToList();
                _read = all.Count;
                return fresh;
            }

            /// <summary>The player's character, free to walk.</summary>
            public void Leader(float x, float y = -2, float z = 0, float yaw = 0)
            {
                State.HasLeader = true;
                State.SceneBits = 0;
                (State.LeaderX, State.LeaderY, State.LeaderZ, State.LeaderYaw) = (x, y, z, yaw);
                State.LeaderModel = "c001"; State.LeaderKey = 1;
            }

            public ModMapMarker Marker(string id) => Host.Markers.Find(Id, id);
            public string Markers => string.Join(" ", Host.Markers.Markers.Select(m => m.Id).OrderBy(x => x, StringComparer.Ordinal));

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        private static byte[] Pose(ushort room, float x, float y, float z, float facing, byte state = 0)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)1); w.Write(1u); w.Write(room);
                foreach (float v in new[] { x, y, z, facing, 0f }) w.Write(v);
                w.Write((byte)0); w.Write(state); w.Write((ushort)0); w.Write(-1f); w.Write((byte)0); w.Write((byte)0xFF); w.Write((ushort)0); w.Write((byte)0);
            }
            return stream.ToArray();
        }

        private static byte[] MemberLink(uint id, byte state) => FakeRelay.Body(0x93, w => { w.Write(id); w.Write(state); w.Write(state == 2 ? 60000u : 0u); });
        private static readonly FakeRelay.Member Auron = new FakeRelay.Member(12, "Auron", 0xE57373FF);

        // ---- the others on the minimap ----------------------------------------------------------------------------------

        [Test]
        public void AMemberInOurRoomIsAnArrowInTheirColour()
        {
            using var p = new Player(_dir);
            Assert.That(p.Markers, Is.Empty, "nobody has been seen yet, and we have the game's own arrow");
            p.Say(p.Walk(7, 10, 30, 1.5f));
            var m = p.Marker("player-7");
            Assert.That(p.Markers, Is.EqualTo("player-7"));
            Assert.That((m.Room, m.Field, m.Marker.Look, m.Marker.Facing), Is.EqualTo((7, new Vector3(10, -2, 30), MarkerKind.OtherPlayer, 1.5f)));
            Assert.That((m.Marker.OverFog, m.Marker.Label, m.Marker.Pinned), Is.EqualTo((true, "Yuna", true)));
            Assert.That(m.Marker.Colour, Is.EqualTo(new Color32(0xBA, 0x68, 0xC8, 0xFF)));
            p.Say(FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Lady Yuna", 0x81C784FF)));
            Assert.That((p.Marker("player-7").Marker.Label, p.Marker("player-7").Marker.Colour), Is.EqualTo(("Lady Yuna", new Color32(0x81, 0xC7, 0x84, 0xFF))));
        }

        /// <summary>Fifteen poses a second, sixty frames: the arrow moves a little on every frame, never back and never far.</summary>
        [Test]
        public void AnArrowGlidesBetweenPoses()
        {
            using var p = new Player(_dir);
            float Pos(int frame) => frame * 57f / 60;
            var seen = new List<float>();
            p.Frames(240, 1000.0 / 60, i =>
            {
                if (i % 4 == 0) p.Dialer.Say(p.Link, p.Walk(7, Pos(i)));
                if (i > 12) seen.Add(p.Marker("player-7").Field.x);
            });
            var steps = seen.Skip(1).Zip(seen, (b, a) => b - a).ToList();
            Assert.That(steps.Min(), Is.GreaterThan(0.3f), "no frame stands still");
            Assert.That(steps.Max(), Is.LessThan(1.7f), "and none leaps: a frame's walk is 0.95");
            Assert.That(Pos(239) - seen[seen.Count - 1], Is.InRange(0f, 9f), "not far behind");
            p.Frames(20);
            Assert.That(p.Marker("player-7").Field.x, Is.EqualTo(Pos(236)), "it ends where the last pose says");
        }

        [Test]
        public void WithSevenOthersEachArrowMovesOnEverySecondFrame()
        {
            using var p = new Player(_dir, join: false);
            uint[] ids = { 7, 20, 21, 22, 23, 24, 25 };
            p.Join(ids.Skip(1).Select(id => new FakeRelay.Member(id, "P" + id)).ToArray());
            var at = ids.ToDictionary(id => id, id => new List<float>());
            p.Frames(120, 1000.0 / 60, i =>
            {
                if (i % 4 == 0) p.Dialer.Say(p.Link, ids.Select(id => p.Walk(id, i, id)).ToArray());
                if (i > 20) foreach (uint id in ids) at[id].Add(p.Marker("player-" + id).Field.x);
            });
            foreach (uint id in ids)
                for (int i = 2; i < at[id].Count; i++) Assert.That(at[id][i], Is.GreaterThan(at[id][i - 2]), $"player {id}, frame {i}");
        }

        [Test]
        public void AnArrowTurnsTheShortWayAndADoorIsNoGlide()
        {
            using var p = new Player(_dir);
            p.Say(p.Walk(7, 0, facing: 3.0f, room: 7));
            p.Frame(70);
            p.Dialer.Say(p.Link, p.Walk(7, 0, facing: -3.0f));
            for (int i = 0; i < 12; i++)
            {
                p.Frame();
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(p.Marker("player-7").Marker.Facing * Mathf.Rad2Deg, 180)), Is.LessThan(8.2f), "past the half turn, not round by 0");
            }
            Assert.That(p.Marker("player-7").Marker.Facing, Is.EqualTo(-3.0f).Within(1e-5f));
            p.Dialer.Say(p.Link, p.Walk(7, 300));
            p.Frame();
            Assert.That(p.Marker("player-7").Field.x, Is.EqualTo(300f), "sixty units at once is a jump");
        }

        [Test]
        public void WhoStandsStillCostsNoMarkerCalls()
        {
            using var p = new Player(_dir);
            p.Say(p.Walk(7, 10));
            p.Frames(20);
            var before = p.Marker("player-7").Marker;
            p.Host.Markers.Find(Id, "player-7").Marker.Size = 2; // anything the mod sets again would put back
            p.Say(p.Walk(7, 10));
            p.Frames(20);
            Assert.That((before.Size, p.Marker("player-7").Marker.Size), Is.EqualTo((1f, 2f)));
        }

        [Test]
        public void OnlyWhoIsToBeSeenHereHasAnArrow()
        {
            using var p = new Player(_dir);
            p.Say(FakeRelay.MemberJoined(Auron), FakeRelay.MemberJoined(new FakeRelay.Member(13, "Maechen", spectator: 1)));
            p.Say(p.Walk(7, 1), p.Walk(12, 2), p.Walk(13, 3), p.Walk(99, 4), p.Walk(9, 5));
            Assert.That(p.Markers, Is.EqualTo("player-12 player-7"), "nobody who only watches, no stranger, not ourselves");
            foreach (var (room, state, seen) in new[] { (8, 0, false), (7, 0, true), (7, 1, false), (7, 2, true), (7, 16, false), (7, 32, false), (7, 0, true) })
            {
                p.Say(p.Walk(12, 2, room: (ushort)room, state: (byte)state));
                Assert.That(p.Markers, Is.EqualTo(seen ? "player-12 player-7" : "player-7"), "room " + room + ", state " + state);
            }
            p.Say(MemberLink(12, 2));
            Assert.That(p.Markers, Is.EqualTo("player-7"), "their link is lost");
            p.Say(MemberLink(12, 0));
            Assert.That(p.Markers, Is.EqualTo("player-12 player-7"));
            p.Say(FakeRelay.MemberLeft(12, 0));
            Assert.That(p.Markers, Is.EqualTo("player-7"), "they left");
            // it is we who go, and come back
            p.State.Map = 8;
            p.Frames(3);
            Assert.That(p.Markers, Is.Empty);
            p.State.Map = 7;
            p.Frames(3);
            Assert.That(p.Markers, Is.EqualTo("player-7"));
            // our own battle
            p.State.SceneBits = 1;
            p.Frames(3);
            Assert.That(p.Markers, Is.Empty);
            p.State.SceneBits = 0;
            p.Frames(3);
            Assert.That(p.Markers, Is.EqualTo("player-7"));
        }

        private static readonly string[] Ends = { "left", "kicked", "closed", "asked to leave", "another mode", "link lost", "disconnected", "mod stopped" };

        private static void End(Player p, string how)
        {
            p.Frame(250);
            switch (how)
            {
                case "left": p.Say(FakeRelay.RoomLeft(0)); break;
                case "kicked": p.Say(FakeRelay.RoomLeft(2)); break;
                case "closed": p.Say(FakeRelay.RoomLeft(4)); break;
                case "asked to leave": p.Click("Leave the room"); p.Frames(2); break;
                case "another mode": p.Say(FakeRelay.RoomUpdated(3, "{}")); break; // (Hunt: one we do not play)
                case "link lost": p.Heard = false; p.Frames(40, 1000); break;
                case "disconnected": p.Click("Disconnect"); p.Frames(3); break;
                case "mod stopped": p.Host.UnloadAll(); break;
            }
        }

        [TestCaseSource(nameof(Ends))]
        public void NoArrowOutlivesTheRoom(string how)
        {
            using var p = new Player(_dir);
            p.Say(FakeRelay.MemberJoined(Auron), p.Walk(7, 1), p.Walk(12, 2));
            Assert.That(p.Host.Markers.Markers.Count, Is.EqualTo(2));
            End(p, how);
            Assert.That(p.Markers, Is.Empty);
        }

        /// <summary>The map holds 128 markers over all mods and refuses the next with an error: that must not end the mod.</summary>
        [Test]
        public void AFullMapIsNoErrorOfTheMod()
        {
            using var p = new Player(_dir);
            for (int i = 0; i < ModMarkerRegistry.MaxMarkers62; i++) p.Host.Markers.Set("another", "m" + i, 7, default);
            p.Say(p.Walk(7, 1));
            p.Frames(5);
            Assert.That((p.Mod.Running, p.Marker("player-7")), Is.EqualTo((true, (ModMapMarker)null)));
            p.Host.Markers.ClearMod("another");
            p.Say(p.Walk(7, 2));
            p.Frames(5);
            Assert.That(p.Marker("player-7"), Is.Not.Null, "there is room again");
        }

        /// <summary>Who stands still sends the same place again and again: the arrow refused before must come all the same.</summary>
        [Test]
        public void AnArrowTheFullMapRefusedComesWhileItsMemberStandsStill()
        {
            using var p = new Player(_dir);
            for (int i = 0; i < ModMarkerRegistry.MaxMarkers62; i++) p.Host.Markers.Set("another", "m" + i, 7, default);
            p.Say(p.Walk(7, 1));
            p.Frames(5);
            for (int i = 0; i < 3; i++) { p.Say(p.Walk(7, 1)); p.Frames(5, 200); }
            Assert.That((p.Mod.Running, p.Markers.Contains("player-7")), Is.EqualTo((true, false)), "still full");
            p.Host.Markers.ClearMod("another");
            p.Say(p.Walk(7, 1));
            p.Frames(5, 250);
            Assert.That(p.Markers, Is.EqualTo("player-7"), "a pose that says the same place");
            p.Host.Markers.Find(Id, "player-7").Marker.Size = 2; // anything the mod sets again would put back
            p.Say(p.Walk(7, 1));
            p.Frames(20, 100);
            Assert.That(p.Marker("player-7").Marker.Size, Is.EqualTo(2f), "and once it is there it is left alone again");
        }

        // ---- pings and waypoints ------------------------------------------------------------------------------------------

        /// <summary>What stands over the field: icon, text and place of each label, in the order they came.</summary>
        private static string Labels(Player p) =>
            string.Join("; ", p.Host.WorldLabels.Labels.Select(l => $"{l.Icon} {l.Text} {l.Room} {l.Field.x:0.##},{l.Field.y:0.##},{l.Field.z:0.##}"));
        private static List<(byte Channel, uint Target, byte Flags, byte[] Payload)> Marks(Player p) => p.Relays().Where(r => r.Channel == 6).ToList();
        private static void Press(Player p, string key) { p.Host.BoundKey(Id, key); p.Frame(); }
        private static ushort Seq(byte[] payload) => BitConverter.ToUInt16(payload, 4);

        [Test]
        public void ThePingKeyMarksWhereWeStandAndTheOthersAreTold()
        {
            using var p = new Player(_dir);
            p.Leader(10, -2, 20, Mathf.PI / 2);
            Press(p, "ping");
            var sent = Marks(p).Single();
            Assert.That((sent.Target, sent.Flags), Is.EqualTo((0u, (byte)0)), "to the others, not kept by the relay");
            var at = new Vector3(BitConverter.ToSingle(sent.Payload, 8), BitConverter.ToSingle(sent.Payload, 12), BitConverter.ToSingle(sent.Payload, 16));
            Assert.That(at, Is.EqualTo(new Vector3(10, -2, 20)), "where we stand, whichever way we face (lane B617)");
            Assert.That(FakeRelay.Hex(sent.Payload), Is.EqualTo(FakeRelay.Hex(Mark(Ping, Seq(sent.Payload), 7, at.x, at.y, at.z))));
            var m = p.Marker("ping-9");
            Assert.That((m.Room, m.Marker.Look, m.Marker.OverFog, m.Marker.Pulses, m.Marker.Label), Is.EqualTo((7, MarkerKind.Ping, true, true, "Your ping")), "we see our own at once");
            Assert.That(m.Marker.Colour, Is.EqualTo(new Color32(0x4F, 0xC3, 0xF7, 0xFF)));
            Assert.That(Labels(p), Is.EqualTo("Ping Your ping 7 10,-2,20"));
            p.Frames(100, 79);
            Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("ping-9", 1)), "7.9 s");
            p.Frames(3, 79);
            Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("", 0)), "over 8 s");
        }

        /// <summary>Lane B617, report 2026-12-31 (omeg00, UI scale 85%): a mark we set lies on our own arrow, on both maps, and its
        /// label over our feet, at any UI scale and whichever way we face.</summary>
        [TestCase("ping", .68f)]
        [TestCase("ping", 1f)]
        [TestCase("waypoint", .68f)]
        [TestCase("waypoint", 1f)]
        public void OurOwnMarkLiesOnOurArrowAndOverOurFeet(string key, float panel)
        {
            using var p = new Player(_dir);
            var leader = new Vector3(-59.36f, -7.71f, -918.84f); // the report's, in field space
            p.Leader(leader.x, leader.y, leader.z, 1.193175f);
            Press(p, key);
            var mark = p.Marker(key + "-9").Marker;
            var player = MapMarker.AtField(MarkerKind.Player, leader);
            float size = panel * 1356 / 720;
            foreach (var (pose, picture) in new[]
                     {
                         (new MapPose(player.Position, 20.9f, 56, MapPose.DistanceForRadius(165, 30), 30), new Vector2(224, 224)),
                         (new MapPose(player.Position + new Vector3(300, 0, 200), -68, 52, 1500, 30), new Vector2(412, 248)),
                     })
            {
                var map = new MapProjector(pose, picture, 900);
                Assert.That(map.Project(player.Position, out var arrow) && map.Project(mark.Position, out _), Is.True);
                map.Project(mark.Position, out var spot);
                float r = MapMarkers.RadiusOf(mark) * size;
                var tip = MapMarkers.Standing(mark, spot, r, false) - new Vector2(0, key == "waypoint" ? r * MapMarkers.PinTip : 0);
                Assert.That(Vector2.Distance(tip, arrow), Is.LessThan(.05f), "on the arrow, in pixels");
            }
            var label = p.Host.WorldLabels.Labels.Single();
            Assert.That(label.World, Is.EqualTo(player.Position), "over our feet");
        }

        [Test]
        public void WePingOnceInTwoSecondsHoweverOftenTheKeyIsPressed()
        {
            using var p = new Player(_dir);
            p.Frames(100, 100, _ => p.Host.BoundKey(Id, "ping"));
            var sent = Marks(p);
            Assert.That(sent.Count, Is.EqualTo(5), "ten seconds of a key held down");
            Assert.That(sent.Select(r => (int)Seq(r.Payload)), Is.EqualTo(Enumerable.Range(Seq(sent[0].Payload), 5)), "each its own number");
        }

        [Test]
        public void TheWaypointKeySetsMovesAndClearsOurWaypoint()
        {
            using var p = new Player(_dir);
            p.Leader(10, -2, 20);
            Press(p, "waypoint");
            var sent = Marks(p).Single();
            Assert.That((sent.Target, sent.Flags), Is.EqualTo((0u, (byte)1)), "kept by the relay for who comes later");
            Assert.That(FakeRelay.Hex(sent.Payload), Is.EqualTo(FakeRelay.Hex(Mark(Set, Seq(sent.Payload), 7, 10, -2, 20))));
            Assert.That((p.Marker("waypoint-9").Marker.Look, Labels(p)), Is.EqualTo((MarkerKind.Waypoint, "Waypoint Your waypoint 7 10,-2,20")));
            p.Frames(100, 1000);
            Assert.That(p.Markers, Is.EqualTo("waypoint-9"), "it stays");
            p.Leader(31, -2, 20);
            Press(p, "waypoint");
            Assert.That(FakeRelay.Hex(Marks(p).Single().Payload.Skip(6).ToArray()), Is.EqualTo(FakeRelay.Hex(Mark(Set, 0, 7, 31, -2, 20).Skip(6).ToArray())), "21 units off: it moves");
            Assert.That((p.Markers, Labels(p)), Is.EqualTo(("waypoint-9", "Waypoint Your waypoint 7 31,-2,20")), "there is one");
            p.Frame(1000);
            p.Leader(45, -2, 20);
            Press(p, "waypoint");
            sent = Marks(p).Single();
            Assert.That((sent.Flags, FakeRelay.Hex(sent.Payload)), Is.EqualTo(((byte)1, FakeRelay.Hex(Mark(Clear, Seq(sent.Payload), 7, 31, -2, 20)))), "14 units off: it is taken away");
            Assert.That((p.Markers, Labels(p)), Is.EqualTo(("", "")));
        }

        [Test]
        public void NothingIsPlacedWhereNobodyWouldSeeItOrWithoutAPlayer()
        {
            using var p = new Player(_dir, join: false);
            void Refused(string why)
            {
                p.Frame(3000);
                Press(p, "ping"); Press(p, "waypoint");
                Assert.That((Marks(p).Count, p.Markers, Labels(p)), Is.EqualTo((0, "", "")), why);
            }
            Refused("in no room");
            p.Say(Player.Room());
            Refused("while the join is replayed");
            p.Say(FakeRelay.ReplayDone(0));
            foreach (int bits in new[] { 1, 2, 4, 8, 16, 32 }) { p.State.SceneBits = bits; Refused("scene " + bits); }
            p.Leader(float.NaN);
            Refused("no place");
            p.Leader(0);
            p.State.HasLeader = false;
            Refused("no player");
            p.Leader(0);
            p.Heard = false;
            p.Frames(12, 1000);
            Press(p, "ping"); Press(p, "waypoint");
            Assert.That((p.Link.State == NetState.Up, Marks(p).Count, p.Markers), Is.EqualTo((false, 0, "")), "the link is being resumed: it would come late");
        }

        [Test]
        public void AMembersPingShowsOnTheMapAndInTheFieldForWhatIsLeftOfItsTime()
        {
            using var p = new Player(_dir);
            p.Say(p.From(7, 6, Mark(x: 1, y: -2, z: 3)));
            var m = p.Marker("ping-7");
            Assert.That((m.Field, m.Marker.Look, m.Marker.Label, m.Marker.Pulses), Is.EqualTo((new Vector3(1, -2, 3), MarkerKind.Ping, "Yuna", true)));
            Assert.That(m.Marker.Colour, Is.EqualTo(new Color32(0xBA, 0x68, 0xC8, 0xFF)));
            Assert.That(Labels(p), Is.EqualTo("Ping Yuna 7 1,-2,3"));
            p.Frames(77, 100);
            Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("ping-7", 1)));
            p.Frames(4, 100);
            Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("", 0)), "eight seconds");
            p.Say(p.From(7, 6, Mark(x: 4), ago: 5000));
            p.Frames(27, 100);
            Assert.That(p.Markers, Is.EqualTo("ping-7"));
            p.Frames(4, 100);
            Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("", 0)), "one that was 5 s on its way has 3 left");
            p.Say(p.From(7, 6, Mark(x: 5), ago: 8100));
            Assert.That(p.Markers, Is.Empty, "and one of 8 s none");
            p.Say(p.From(7, 6, Mark(style: 1)));
            Assert.That(Labels(p), Does.StartWith("Ping Danger! Yuna"));
            p.Frame(2000);
            p.Say(p.From(7, 6, Mark(x: 9), ago: -60000));
            Assert.That(p.Marker("ping-7").Field.x, Is.EqualTo(9f));
            p.Frames(82, 100);
            Assert.That(p.Markers, Is.Empty, "a clock that is off gives nobody more than 8 s");
        }

        [Test]
        public void APingTooManyIsNotShown()
        {
            using var p = new Player(_dir);
            uint[] ids = { 12, 13, 14, 15, 16 };
            p.Say(ids.Select(id => FakeRelay.MemberJoined(new FakeRelay.Member(id, "P" + id))).ToArray());
            p.Say(p.From(7, 6, Mark(x: 1)));
            p.Frame(1000);
            p.Say(p.From(7, 6, Mark(x: 2)));
            Assert.That(p.Marker("ping-7").Field.x, Is.EqualTo(1f), "a second one of a member within 1.5 s");
            p.Frame(600);
            p.Say(p.From(7, 6, Mark(x: 3)));
            Assert.That(p.Marker("ping-7").Field.x, Is.EqualTo(3f), "after that it moves");
            p.Frame(2000);
            p.Say(ids.Select(id => p.From(id, 6, Mark(x: id))).ToArray());
            p.Frames(10);
            Assert.That(p.Markers.Split(' ').Count(x => x != "ping-7"), Is.EqualTo(4), "four a second from all together");
            p.Frame(1000);
            p.Say(p.From(16, 6, Mark(x: 16)));
            Assert.That(p.Marker("ping-16"), Is.Not.Null, "a second later there is room");
        }

        [Test]
        public void AMembersWaypointStandsUntilItIsClearedAndTheNewestCounts()
        {
            using var p = new Player(_dir);
            p.Say(p.From(7, 6, Mark(Set, 65534, x: 1)));
            Assert.That((p.Markers, Labels(p)), Is.EqualTo(("waypoint-7", "Waypoint Yuna 7 1,0,0")));
            p.Frames(100, 1000);
            Assert.That(p.Markers, Is.EqualTo("waypoint-7"));
            p.Say(p.From(7, 6, Mark(Set, 1, x: 2)));
            Assert.That(Labels(p), Is.EqualTo("Waypoint Yuna 7 2,0,0"), "the numbers go round");
            p.Say(p.From(7, 6, Mark(Set, 65535, x: 3)), p.From(7, 6, Mark(Clear, 1)));
            p.Frames(3);
            Assert.That(Labels(p), Is.EqualTo("Waypoint Yuna 7 2,0,0"), "older ones and the same one again change nothing");
            p.Say(p.From(7, 6, Mark(Clear, 2)));
            Assert.That((p.Markers, Labels(p)), Is.EqualTo(("", "")));
            p.Say(p.From(7, 6, Mark(Set, 1, x: 4)));
            Assert.That(p.Markers, Is.Empty, "the clear is remembered");
            // both kinds in one frame: a ping does not take the waypoint's place
            p.Say(p.From(7, 6, Mark(Set, 3, x: 5)), p.From(7, 6, Mark(Ping, 4, x: 6)));
            p.Frames(3);
            Assert.That(p.Markers, Is.EqualTo("ping-7 waypoint-7"));
        }

        [Test]
        public void MarksFollowTheirMembersRecordAndStay()
        {
            using var p = new Player(_dir);
            p.Say(FakeRelay.MemberJoined(Auron), p.From(12, 6, Mark(Set, 1, x: 1)), p.From(12, 6, Mark(Ping, 2, x: 2)));
            p.Frames(3);
            Assert.That(p.Markers, Is.EqualTo("ping-12 waypoint-12"));
            p.Say(FakeRelay.MemberUpdated(new FakeRelay.Member(12, "Sir Auron", 0x81C784FF)));
            p.Frames(3);
            Assert.That((p.Marker("waypoint-12").Marker.Label, p.Marker("waypoint-12").Marker.Colour), Is.EqualTo(("Sir Auron", new Color32(0x81, 0xC7, 0x84, 0xFF))));
            Assert.That(p.Host.WorldLabels.Labels.Select(l => l.Text), Is.All.EqualTo("Sir Auron"));
            p.Say(FakeRelay.MemberLeft(12, 0));
            Assert.That((p.Markers, Labels(p)), Is.EqualTo(("", "")), "they left");
            // back again: what they set before is over, what they set now counts, all of it read in one go
            p.Say(FakeRelay.MemberJoined(Auron), p.From(12, 6, Mark(Set, 1, x: 5)), FakeRelay.MemberLeft(12, 0));
            p.Frames(3);
            Assert.That(p.Markers, Is.Empty);
            p.Say(FakeRelay.MemberJoined(Auron), p.From(12, 6, Mark(Set, 9, x: 6)), FakeRelay.MemberLeft(12, 0), FakeRelay.MemberJoined(Auron),
                p.From(12, 6, Mark(Set, 1, x: 7)));
            p.Frames(3);
            Assert.That(Labels(p), Is.EqualTo("Waypoint Auron 7 7,0,0"));
            p.Say(FakeRelay.MemberUpdated(new FakeRelay.Member(12, "Auron", spectator: 1)));
            p.Frames(3);
            Assert.That(p.Markers, Is.Empty, "who only watches marks nothing");
        }

        /// <summary>
        /// Somebody leaves, comes back and marks a spot while many other messages wait to be read: what they sent is of the new
        /// stay, and must not be read as the old one's (review 1). Their place's name is lost the same way.
        /// </summary>
        [Test]
        public void WhatANewStayBringsIsReadInItHoweverMuchWaitsBefore([Values(0, 12, 30, 60)] int others)
        {
            using var p = new Player(_dir);
            p.Say(FakeRelay.MemberJoined(Auron), p.From(12, 6, Mark(Set, 40, x: 1)), p.Walk(12, 1));
            Assert.That(p.Markers, Is.EqualTo("player-12 waypoint-12"));
            // (each of another member, so that none takes another's place in the queue)
            var all = Enumerable.Range(0, others).Select(i => MemberLink((uint)(2000 + i), 0)).ToList();
            all.AddRange(new[]
            {
                FakeRelay.MemberLeft(12, 0), FakeRelay.MemberJoined(Auron), p.From(12, 6, Mark(Set, 1, x: 5)), p.From(12, 6, Mark(Ping, 2, x: 6)),
                p.Walk(12, 30), p.From(12, 2, new byte[] { 10, 7, 0, 5, 0, (byte)'B', (byte)'e', (byte)'a', (byte)'c', (byte)'h' }),
            });
            p.Say(all.ToArray());
            p.Frames(30);
            Assert.That(p.Markers, Is.EqualTo("ping-12 player-12 waypoint-12"));
            Assert.That(p.Marker("waypoint-12").Field.x, Is.EqualTo(5f));
            p.Frame(1100);
            Assert.That(p.Window.Items.Take(p.Window.Count).Single(x => x.Id == "members").Cards.Single(c => c.Title.StartsWith("Auron")).Sub, Is.EqualTo("Beach"));
        }

        /// <summary>A MemberLeft that does not read ends nobody's stay, so what that member sends is still read.</summary>
        [TestCase(5)]
        [TestCase(7)]
        public void AMemberLeftThatDoesNotReadSilencesNobody(int size)
        {
            using var p = new Player(_dir);
            p.Say(p.Walk(7, 1));
            p.Say(FakeRelay.MemberLeft(7, 0).Concat(new byte[1]).Take(size).ToArray());
            p.Say(p.Walk(7, 100), p.From(7, 6, Mark(Set, 1, x: 5)));
            p.Frames(5);
            Assert.That(p.Markers, Is.EqualTo("player-7 waypoint-7"));
            Assert.That(p.Marker("player-7").Field.x, Is.EqualTo(100f));
        }

        /// <summary>The relay ends our stay with a RoomLeft; one that says it with a MemberLeft is at fault, and no reason to stop.</summary>
        [Test]
        public void OurKeysDoNothingWhenTheRelaySaysWeLeft()
        {
            using var p = new Player(_dir);
            Press(p, "waypoint");
            Assert.That((Marks(p).Count, p.Markers), Is.EqualTo((1, "waypoint-9")));
            p.Say(FakeRelay.MemberLeft(9, 0));
            p.Frame(3000);
            Press(p, "ping"); Press(p, "waypoint");
            Assert.That((p.Mod.Running, Marks(p).Count, p.Markers), Is.EqualTo((true, 0, "")), p.Mod.Error);
            p.Say(FakeRelay.MemberJoined(new FakeRelay.Member(9, "Tidus")));
            Press(p, "ping");
            Assert.That((Marks(p).Count, p.Markers), Is.EqualTo((1, "ping-9")));
        }

        /// <summary>
        /// While we are in a battle many come one after another, mark a spot and leave: the frames of the battle and the first one
        /// after it stay small, and those who are still there are seen at once (review 1: the mod was stopped, or never drew again).
        /// </summary>
        [Test]
        public void ThoseWhoCameMarkedAndLeftInOurBattleCostTheFrameAfterItNothing([Values(60, 100, 200)] int comers, [Values(1, 2)] int marksEach)
        {
            using var p = new Player(_dir);
            p.Say(FakeRelay.MemberJoined(Auron), p.Walk(7, 1), p.From(12, 6, Mark(Set, 1, x: 12)));
            p.Frames(5);
            Assert.That(p.Markers, Is.EqualTo("player-7 waypoint-12"));
            p.State.SceneBits = 1;
            p.MostSteps = 0;
            for (int i = 0; i < comers; i++)
            {
                uint id = (uint)(1000 + i);
                p.Say(FakeRelay.MemberJoined(new FakeRelay.Member(id, "P" + id)), p.From(id, 6, Mark(Set, 1, x: i)));
                if (marksEach == 2) { p.Say(p.From(id, 6, Mark(Ping, 2, x: i))); p.Frame(300); }
                p.Say(FakeRelay.MemberLeft(id, 0));
            }
            Assert.That(p.Markers, Is.Empty);
            long before = p.MostSteps;
            p.State.SceneBits = 0;
            p.MostSteps = 0;
            p.Frame();
            Assert.That(p.Markers, Does.Contain("waypoint-12"), "one that was there before the battle is back with the first frame");
            p.Say(p.Walk(7, 2), p.From(7, 6, Mark(Set, 1, x: 1)));
            Assert.That(p.Markers, Is.EqualTo("player-7 waypoint-12 waypoint-7"), "and a new one shows at once");
            TestContext.Out.WriteLine($"{comers} came in our battle and left, {marksEach} marks each: most {before} steps in it, {p.MostSteps} after it");
            Assert.That(Math.Max(before, p.MostSteps), Is.LessThan(ModBudget.FreeSteps / 2));
        }

        [Test]
        public void HostileMarksChangeNothingAndStopNothing()
        {
            using var p = new Player(_dir);
            p.Say(p.From(7, 6, Mark(Set, 1, x: 1)));
            float nan = float.NaN, inf = float.PositiveInfinity;
            var bad = new List<byte[]>
            {
                Mark(Set, 2, x: nan), Mark(Set, 2, y: inf), Mark(Set, 2, z: -inf), Mark(Set, 2, x: 1e6f), Mark(Set, 2, ttl: 8), Mark(Clear, 2, ttl: 8),
                Mark(Ping, 2, ttl: 255), Mark(Ping, 2, x: nan), Mark(3, 2, ttl: 0), Mark(255, 2), Mark(Set, 2, kind: 2), Mark(Set, 2, size: 1000), new byte[0],
            };
            for (int size = 1; size < 23; size++) bad.Add(Mark(Clear, 2, size: size));
            foreach (byte[] b in bad)
            {
                p.Say(p.From(7, 6, b));
                Assert.That((p.Markers, Labels(p)), Is.EqualTo(("waypoint-7", "Waypoint Yuna 7 1,0,0")), FakeRelay.Hex(b.Take(23).ToArray()));
            }
            p.Say(p.From(99, 6, Mark(Set, 1)), p.From(9, 6, Mark(Set, 1, x: 5)), p.From(0, 6, Mark(Ping, 1)));
            p.Frames(5);
            Assert.That(p.Markers, Is.EqualTo("waypoint-7"), "a stranger's, and what claims to be ours");
            p.Say(p.From(7, 6, Mark(Set, 2, x: 2)));
            Assert.That(Labels(p), Is.EqualTo("Waypoint Yuna 7 2,0,0"), "and none of them used up a number");
        }

        /// <summary>A mark has no text of its own: it carries its member's name, whatever a relay lets through as one.</summary>
        [Test]
        public void AnOversizedNameIsCutOnTheMapAndInTheField()
        {
            using var p = new Player(_dir);
            p.Say(FakeRelay.MemberUpdated(new FakeRelay.Member(7, "<b>\n" + new string('x', 900), 0xBA68C8FF)));
            p.Say(p.Walk(7, 1), p.From(7, 6, Mark(Set, 1, x: 1)), p.From(7, 6, Mark(Ping, 2, x: 2, style: 1)));
            p.Frames(5);
            Assert.That(p.Markers, Is.EqualTo("ping-7 player-7 waypoint-7"));
            Assert.That(p.Host.Markers.Markers.Select(m => m.Marker.Label.Length), Is.All.LessThanOrEqualTo(24));
            Assert.That(p.Host.WorldLabels.Labels.Select(l => l.Text.Length), Is.All.LessThanOrEqualTo(ModHost.WorldLabelMaxLength));
            Assert.That(p.Host.WorldLabels.Labels.Select(l => l.Text), Has.None.Contains("\n"));
        }

        [Test]
        public void AMarkTheFullMapRefusesComesWhenThereIsRoom()
        {
            using var p = new Player(_dir);
            for (int i = 0; i < ModMarkerRegistry.MaxMarkers62; i++) p.Host.Markers.Set("another", "m" + i, 7, default);
            p.Say(p.From(7, 6, Mark(Set, 1, x: 1)));
            p.Frames(5);
            Assert.That((p.Marker("waypoint-7"), Labels(p)), Is.EqualTo(((ModMapMarker)null, "Waypoint Yuna 7 1,0,0")), "in the field it stands");
            p.Host.Markers.ClearMod("another");
            p.Frames(4, 300);
            Assert.That(p.Markers, Is.EqualTo("waypoint-7"));
        }

        [Test]
        public void AWaypointSetBeforeWeCameIsThereWhenWeJoin()
        {
            using var p = new Player(_dir, join: false);
            p.Say(Player.Room(), p.From(7, 6, Mark(Set, 5, x: 1), ago: 600000), FakeRelay.ReplayDone(3));
            p.Frames(5);
            Assert.That(p.Markers, Is.EqualTo("waypoint-7"));
        }

        [Test]
        public void MarksGoWithTheRoomAndInABattleAndComeBack()
        {
            using var p = new Player(_dir);
            p.Say(p.Walk(7, 1), p.From(7, 6, Mark(Set, 1, x: 1)), p.From(7, 6, Mark(Ping, 2, x: 2)), p.From(7, 6, Mark(Ping, 2, x: 2)));
            Press(p, "waypoint");
            p.Frames(5);
            const string all = "ping-7 player-7 waypoint-7 waypoint-9";
            Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo((all, 3)));
            foreach (var (what, change, back) in new (string, Action, Action)[]
                     {
                         ("another room", () => p.State.Map = 8, () => p.State.Map = 7), ("a battle", () => p.State.SceneBits = 1, () => p.State.SceneBits = 0),
                         ("a room change", () => p.State.SceneBits = 16, () => p.State.SceneBits = 0),
                     })
            {
                change();
                p.Frame();
                Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("", 0)), what);
                p.Frames(20);
                Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("", 0)), what);
                back();
                p.Frames(8);
                Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo((all, 3)), "back from " + what);
            }
            p.State.SceneBits = 1;
            p.Frames(90, 100);
            p.State.SceneBits = 0;
            p.Frames(8);
            Assert.That(p.Markers, Is.EqualTo("player-7 waypoint-7 waypoint-9"), "the ping ended during the battle");
            // a mark of another room waits for us there
            p.Say(p.From(7, 6, Mark(Set, 3, room: 8, x: 9)));
            Assert.That((p.Markers, Labels(p)), Is.EqualTo(("player-7 waypoint-9", "Waypoint Your waypoint 7 0,-2,0")));
            p.State.Map = 8;
            p.Frames(5);
            Assert.That(Labels(p), Is.EqualTo("Waypoint Yuna 8 9,0,0"));
        }

        [TestCaseSource(nameof(Ends))]
        public void NoMarkOutlivesTheRoom(string how)
        {
            using var p = new Player(_dir);
            p.Say(p.From(7, 6, Mark(Set, 1, x: 1)), p.From(7, 6, Mark(Ping, 2, x: 2)));
            Press(p, "ping");
            p.Frame(600);
            Press(p, "waypoint");
            p.Frames(4);
            Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("ping-7 ping-9 waypoint-7 waypoint-9", 4)));
            End(p, how);
            Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("", 0)));
            if (how is "mod stopped" or "disconnected" or "link lost" or "asked to leave" or "another mode") return;
            p.Join();
            p.Frames(10);
            Assert.That((p.Markers, p.Host.WorldLabels.Labels.Count), Is.EqualTo(("", 0)), "a new stay starts with none");
        }

        /// <summary>The mod in a host of its own over a real relay, in real time.</summary>
        private sealed class OverARelay : IDisposable
        {
            public readonly ModState State = new ModState { Map = 7, Update = 1, SceneBits = 0, HasLeader = true, LeaderModel = "c001", LeaderKey = 1 };
            public readonly ModHost Host;
            private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
            public OverARelay(string dir, string relay, string name)
            {
                Host = new ModHost(new Services { Automated = true, Flag = relay }, State, id => id == Id, () => Now / 1000)
                { StoreFolder = Path.Combine(dir, "stores"), MonotonicMs = () => Now };
                Host.LoadAll(Path.Combine(dir, "mods"), Bundled);
                Assert.That(Host.RunAction(Id, "window"), Is.Null);
                Until("the window", () => Item("name") != null);
                Type("name", name);
                Click("Connect");
                Until("connect", () => Text.Contains("Row Link Connected"));
            }

            private double Now => 1000 + _clock.Elapsed.TotalMilliseconds;
            private ModWindow Window => Host.Find(Id).OpenWindows.FirstOrDefault();
            private IEnumerable<ModItem> Items => Window == null ? Enumerable.Empty<ModItem>() : Window.Items.Take(Window.Count);
            public string Text => string.Join("\n", Items.Select(x => x.Kind + " " + x.Text + " " + x.Value));
            public ModItem Item(string id) => Items.FirstOrDefault(x => x.Id == id);
            public void Type(string field, string text) => Host.InputChanged(Window, Item(field).Input, text);
            public void Click(string button) => Host.Click(Window, Items.ToList().FindIndex(x => x.Kind == ModItemKind.Button && x.Text == button));
            public string Markers => string.Join(" ", Host.Markers.Markers.Select(m => m.Id.Split('-')[0] + " " + m.Marker.Label).OrderBy(x => x, StringComparer.Ordinal));

            public void Frame()
            {
                Host.BeginFrame();
                Host.PollNet();
                Host.Fire(ModEvent.Frame, 0.016);
                Assert.That(Host.Find(Id).Running, Is.True, Host.Find(Id).Error);
            }

            public void Until(string what, Func<bool> done, params OverARelay[] others)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!done())
                {
                    if (clock.ElapsedMilliseconds > ModNetTestRelay.LimitMs) Assert.Fail($"{what}: '{Markers}' in\n{Text}");
                    Frame();
                    foreach (var other in others) other.Frame();
                    System.Threading.Thread.Sleep(5);
                }
            }

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        /// <summary>A waypoint waits in the relay for who joins later, a ping and a clear reach who is there (tools/tests/net_relay_tests.sh; skipped without it).</summary>
        [Test]
        public void TestRelayBringsMarksToWhoIsThereAndWhoComesLater()
        {
            string relay = "tcp://127.0.0.1:" + ModNetTestRelay.Address("tcp").Port;
            using var yuna = new OverARelay(Path.Combine(_dir, "yuna"), relay, "Yuna");
            yuna.Type("room_name", "Marks");
            yuna.Click("Create");
            yuna.Until("create", () => yuna.Item("members") != null && yuna.Item("members").Cards.Count == 1);
            yuna.Until("her own waypoint", () =>
            {
                if (yuna.Markers.Length == 0) yuna.Host.BoundKey(Id, "waypoint"); // (nothing, while the join is replayed)
                return yuna.Markers == "waypoint Your waypoint";
            });
            using var tidus = new OverARelay(Path.Combine(_dir, "tidus"), relay, "Tidus");
            int Row() => tidus.Item("rooms") == null ? 0 : tidus.Item("rooms").Cards.FindIndex(c => c.Title == "Marks") + 1;
            tidus.Until("list", () => Row() > 0, yuna);
            tidus.Host.ClickCard(tidus.Host.Find(Id).OpenWindows.First(), tidus.Host.Find(Id).OpenWindows.First().Items.FindIndex(x => x.Id == "rooms"), Row());
            tidus.Until("the code", () => tidus.Item("code").Input.Text.Length == 4, yuna);
            tidus.Click("Join");
            tidus.Until("the waypoint set before he came", () => tidus.Markers.Contains("waypoint Yuna"), yuna);
            yuna.Host.BoundKey(Id, "ping");
            tidus.Until("her ping", () => tidus.Markers.Contains("ping Yuna"), yuna);
            var since = System.Diagnostics.Stopwatch.StartNew();
            yuna.Until("half a second", () => since.ElapsedMilliseconds > 600, tidus);
            yuna.Host.BoundKey(Id, "waypoint"); // where it stands: cleared
            tidus.Until("the clear", () => !tidus.Markers.Contains("waypoint"), yuna);
        }

        [Test]
        public void TheKeysAreTakenInARoomOnlyAndGiveWay()
        {
            using (var p = new Player(_dir, join: false))
            {
                Assert.That(p.Services.Bound, Is.EqualTo(new[] { "lobby=Period" }), "who never joins a room keeps every key but the window's");
                p.Join();
                p.Say(FakeRelay.RoomLeft(0));
                p.Join();
                Assert.That(p.Services.Bound, Is.EqualTo(new[] { "lobby=Period", "ping=Comma", "waypoint=Semicolon", "follow=F10", "walk_as=Y" }), "once");
            }
            foreach (string name in new[] { "Comma", "Semicolon", "Digit9", "Digit0" })
                Assert.That(FFXU.Runtime.ModKeys.Parse(name).ToString(), Is.EqualTo(name), "a key by that name");
            var prefs = new FFXU.Runtime.UserSettings();
            foreach (var key in new[] { UnityEngine.InputSystem.Key.Comma, UnityEngine.InputSystem.Key.Semicolon, UnityEngine.InputSystem.Key.Digit9, UnityEngine.InputSystem.Key.Digit0 })
                Assert.That(FFXU.Runtime.FfxuKeys.ModConflict(prefs, key), Is.Null, key + " is nobody's by default");
            using var q = new Player(_dir, true, "Comma", "Semicolon");
            Assert.That(q.Services.Bound, Is.EqualTo(new[] { "lobby=Period", "ping=Digit9", "waypoint=Digit0", "follow=F10", "walk_as=Y" }));
            Assert.That(q.Services.Toasts.Single(), Is.EqualTo("Multiplayer keys: ping [9], waypoint [0]"), "the player is told which");
        }

        // ---- what a frame takes --------------------------------------------------------------------------------------------

        private const string Bench = @"
Marks, Room, proto = require('lib.marks'), require('lib.room'), require('lib.proto')
room = Room.new{ decode = function() end, encode = function() end }
avatars = { figures = {}, last = {}, here = 7, seen = 0 }
marks = Marks.new(room, avatars, function() return true end, function() return clock end)
clock, here, bits, most, counted = 0, 7, 0, 1e9, 0
function members(n)
  local list = {}
  for i = 1, n do list[i] = { id = i, name = 'Player number ' .. i, color = 0x4FC3F7FF, ready = 0, role = 0, spectator = i > 8, ping_ms = 0 } end
  room:take{ type = 'RoomJoined', code = 'BCDF', name = '', mode = 4, max_players = 8, host = 1, you = 1, settings = '{}', members = list }
  avatars.seen = room.version
end
function comes(id)
  room:take{ type = 'MemberJoined', member = { id = id, name = 'Player number ' .. id, color = 0x4FC3F7FF, ready = 0, role = 0, spectator = id > 8 and id < 100, ping_ms = 0 } }
  avatars.seen = room.version
end
function goes(id)
  for _, open in pairs(room.opened) do open.from[id] = nil end
  room:take{ type = 'MemberLeft', id = id, reason = 0 }
  marks:drop(id)
  avatars.figures[id], avatars.last[id], avatars.seen = nil, nil, room.version
end
function hear(body) room:skim(body) end
ffxu.on('frame', function()
  local cost = marks:cost(clock)
  counted = marks:tick(clock, here, bits, 0, most)
end)
";

        /// <summary>Anything that may happen, in any order: no tick takes more steps than it says, or does more than it may.</summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void EveryTickCountsAtLeastTheStepsItTakes(int seed)
        {
            var lua = Libraries(Bench, out var host);
            var random = new System.Random(seed);
            var mod = host.Find(Id);
            void Do(string code) => lua.DoString(code);
            string N(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Do("members(16)");
            double tick = lua.DoString("return marks.TICK").Number;
            long over = long.MinValue, most = 0;
            string what = "", worst = "";
            for (int frame = 0; frame < 6000; frame++)
            {
                what = "";
                Do("clock = clock + 16");
                for (int n = random.Next(4); n > 0; n--)
                {
                    int id = 2 + random.Next(16), x = random.Next(100);
                    switch (random.Next(14))
                    {
                        case 0: case 1: case 2: case 3:
                            Do($"for i = 2, 8 do avatars.last[i] = {{ t = clock, room = 7, x = {x} + i, y = 0, z = clock % 50, facing = {N(random.NextDouble() * 6 - 3)} }} " +
                               "avatars.figures[i] = avatars.figures[i] or { name = 'P' .. i, color = 0xFF00FFFF, visible = true } end");
                            what += "poses "; break;
                        case 4: Do($"if avatars.figures[{id}] then avatars.figures[{id}].visible = {(x < 50 ? "true" : "false")} end"); what += "visible "; break;
                        case 5: case 6: case 7:
                            lua.Call(lua.Globals.Get("hear"), DynValue.NewString(FakeRelay.Text(FakeRelay.Relayed((uint)id, 6, 0, 1,
                                Mark((byte)random.Next(3), (ushort)frame, (ushort)(random.Next(10) == 0 ? 8 : 7), x, 0, x, style: (byte)random.Next(2))))));
                            what += "mark "; break;
                        case 8: Do($"local m = room.members[{id}] if m then m.name = 'Another name {x}' room.version = room.version + 1 avatars.seen = room.version end"); what += "record "; break;
                        case 9: if (random.Next(8) == 0) { Do("here = 15 - here avatars.here = here"); what += "door "; } break;
                        case 10: if (random.Next(8) == 0) { Do("bits = 1 - bits"); what += "battle "; } break;
                        case 11: Do($"if room.members[{id}] then goes({id}) else comes({id}) end"); what += "comes or goes "; break;
                        case 12: if (random.Next(2) == 0) Do($"room.ending[{id}] = not room.ending[{id}] or nil"); what += "a leave waits "; break;
                        case 13:
                            if (random.Next(8) != 0) break;
                            if (host.Markers.CountForMod("another") > 0) host.Markers.ClearMod("another");
                            else while (host.Markers.Markers.Count < ModMarkerRegistry.MaxMarkers62) host.Markers.Set("another", "m" + host.Markers.Markers.Count, 7, default);
                            what += "full map "; break;
                    }
                }
                int may = random.Next(4) == 0 ? random.Next(3000) : 1000000;
                Do("most = " + may);
                host.BeginFrame();
                host.Fire(ModEvent.Frame, 0.016);
                Assert.That(mod.Running, Is.True, mod.Error);
                double counted = lua.Globals.Get("counted").Number;
                long steps = mod.Budget.Steps;
                Assert.That(counted, Is.LessThanOrEqualTo(Math.Max(may, tick)), "it keeps to what it may: " + what);
                Assert.That(host.WorldLabels.Labels.Count, Is.LessThanOrEqualTo(16));
                most = Math.Max(most, steps);
                if (steps - (long)counted > over) { over = steps - (long)counted; worst = $"{steps} for {counted}: {what}"; }
            }
            TestContext.Out.WriteLine($"marks alone, seed {seed}: most {most} steps; nearest to what was counted: {over} over, {worst}");
            Assert.That(over, Is.LessThanOrEqualTo(0), worst);
        }

        /// <summary>
        /// Frames so full that a look at all that stand never fits in one: it goes on where it stopped, those who left are taken
        /// away, and no more stand than there may, in a battle or out of it.
        /// </summary>
        [Test]
        public void ALookThatDoesNotFitIntoOneFrameGoesOnInTheNext([Values(0, 1)] int bits, [Values(1300, 1800, 2500)] int may)
        {
            var lua = Libraries(Bench, out var host);
            var mod = host.Find(Id);
            void Tick() { lua.DoString("clock = clock + 16"); host.BeginFrame(); host.Fire(ModEvent.Frame, 0.016); Assert.That(mod.Running, Is.True, mod.Error); }
            void Hear(uint id, float x) => lua.Call(lua.Globals.Get("hear"), DynValue.NewString(FakeRelay.Text(FakeRelay.Relayed(id, 6, 1, 1, Mark(Set, 1, x: x)))));
            int Standing() => (int)lua.DoString("return #marks.standing").Number;
            lua.DoString($"members(3) bits = {bits} most = {may}");
            Hear(2, 22);
            for (int i = 0; i < 3; i++) Tick();
            // everybody who comes has their mark read, in however many frames that takes, and then leaves
            int most = 0;
            for (int i = 0; i < 200; i++)
            {
                lua.DoString($"comes({100 + i})");
                Hear((uint)(100 + i), i);
                for (int k = 0; k < 2; k++) { Tick(); most = Math.Max(most, Standing()); }
                lua.DoString($"goes({100 + i})");
            }
            Assert.That(most, Is.LessThanOrEqualTo(2 * 4 + 8), "two of each of the four there, and eight of those who left");
            lua.DoString("bits = 0");
            for (int i = 0; i < 40; i++) Tick();
            Assert.That(Standing(), Is.EqualTo(1), "all who left are gone");
            Assert.That(host.Markers.Markers.Select(m => m.Id), Is.EqualTo(new[] { "waypoint-2" }), "and who stayed is seen");
        }

        /// <summary>The others in a full room: seven players, and the eight who watch (the relay's limit).</summary>
        private static readonly uint[] Everybody = new uint[] { 7, 20, 21, 22, 23, 24, 25 }.Concat(Enumerable.Range(40, 8).Select(i => (uint)i)).ToArray();
        private static FakeRelay.Member Of(uint id, int n = 0) =>
            new FakeRelay.Member(id, "Player number " + id, 0x4FC3F7FF, (byte)(id >= 40 ? 1 : 0)) { Ready = (byte)(n % 2) };

        /// <summary>
        /// The host sends settings at the relay's limits while a full room walks: what waits in the link after each half minute, and
        /// at the end, which it must not reach by closing.
        /// </summary>
        private List<int> Flooded(bool battle, int fps, int offset, int seconds)
        {
            using var p = new Player(_dir, join: false);
            p.Join(Everybody.Skip(1).Select(id => Of(id)).ToArray());
            p.Frames(offset);
            byte[] settings = FakeRelay.RoomUpdated(4, "{\"x\":\"" + new string('x', 4080) + "\"}");
            double messages = 600, bytes = 2 << 20, poses = 0;
            var waiting = new List<int>();
            p.MostSteps = 0;
            for (int i = 0, n = 0; i < seconds * fps; i++)
            {
                for (; messages >= 1 && bytes >= settings.Length; messages--, bytes -= settings.Length) p.Dialer.Say(p.Link, settings);
                messages = Math.Min(600, messages + 300.0 / fps);
                bytes = Math.Min(2 << 20, bytes + (double)(1 << 20) / fps);
                for (poses += 15.0 / fps; poses >= 1; poses--) { n++; p.Dialer.Say(p.Link, Everybody.Select(id => p.Walk(id, n, 0, 1)).ToArray()); }
                p.Leader(i * 0.5f);
                p.State.SceneBits = battle ? 1 : 0;
                p.Frame(1000.0 / fps);
                Assert.That(p.Link.Over, Is.False, $"the link closed after {i / fps} s, in a battle: {battle}");
                if (i % (30 * fps) == 5 * fps) waiting.Add(p.Link.Stats().Waiting);
            }
            waiting.Add(p.Link.Stats().Waiting);
            TestContext.Out.WriteLine($"settings at the limits, {(battle ? "in a battle" : "outside one")}, {fps} fps, offset {offset}: most {p.MostSteps} steps, waiting {string.Join(" ", waiting)}");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            return waiting;
        }

        /// <summary>
        /// Nothing is marked in a battle, so the marks may not take anything from the reading there: the inbox empties as it does
        /// outside of one (review 1: it grew until the link closed). The offset turns the window's drawing against the flood.
        /// </summary>
        [TestCase(10, 0)]
        [TestCase(10, 7)]
        [TestCase(10, 14)]
        [TestCase(10, 21)]
        [TestCase(10, 28)]
        [TestCase(10, 35)]
        [TestCase(30, 0)]
        public void SettingsAtTheRelaysLimitsDoNotFillTheInboxInABattleEither(int fps, int offset)
        {
            List<int> outside = Flooded(false, fps, offset, 70), inside = Flooded(true, fps, offset, 70);
            Assert.That(inside[inside.Count - 1], Is.LessThanOrEqualTo(Math.Max(inside[0], 60)), "what waits does not grow");
            for (int i = 0; i < inside.Count; i++) Assert.That(inside[i], Is.LessThanOrEqualTo(outside[i] + 30), "no more waits than outside of a battle, look " + i);
        }

        /// <summary>
        /// One member mixes marks into a flood, within what the relay lets one connection send (300 messages and 1 MiB a second, two
        /// seconds of burst, their own poses among them), while a full room walks and our window is minimised (10 frames a second).
        /// The marks may not take anything from the reading of the link: what waits there drains, and the link never closes (review 2:
        /// it closed after 29 to 142 s). Settings come from the host; "junk", relays on a channel nobody reads, from anybody. Once the
        /// flood is over the marks are right.
        /// </summary>
        [Test]
        public void MarksInAFloodAtTheRelaysLimitsDoNotFillTheInbox([Values("settings", "junk")] string with, [Values(5, 10)] int share)
        {
            const int fps = 10, seconds = 180;
            using var p = new Player(_dir, join: false);
            p.Join(Everybody.Skip(1).Select(id => Of(id)).ToArray());
            uint who = with == "junk" ? 20u : 7u; // 7 is the host
            byte[] flood = with == "junk" ? p.From(who, 3, new byte[3400]) : FakeRelay.RoomUpdated(4, "{\"x\":\"" + new string('x', 4080) + "\"}");
            double messages = 600, bytes = 2 << 20, poses = 0;
            var waiting = new List<int>();
            int k = 0, n = 0, spot = 0;
            void One(byte[] body) { messages--; bytes -= body.Length; p.Dialer.Say(p.Link, body); }
            p.MostSteps = 0;
            for (int i = 0; i < seconds * fps; i++)
            {
                for (poses += 15.0 / fps; poses >= 1; poses--)
                {
                    n++;
                    p.Dialer.Say(p.Link, Everybody.Where(id => id != who).Select(id => p.Walk(id, n, 0, 1)).ToArray());
                    One(p.Walk(who, n, 0, 1));
                }
                while (messages >= 1)
                {
                    bool mark = ++k % share == 0;
                    byte[] one = mark ? p.From(who, 6, Mark(Set, (ushort)(k / share), x: k % 400)) : flood;
                    if (bytes < one.Length) break;
                    if (mark) spot = k % 400;
                    One(one);
                }
                p.Leader(i * 0.5f);
                p.Frame(1000.0 / fps);
                Assert.That(p.Link.Over, Is.False, $"the link closed after {i / fps} s; waiting before: {string.Join(" ", waiting)}");
                messages = Math.Min(600, messages + 300.0 / fps);
                bytes = Math.Min(2 << 20, bytes + (double)(1 << 20) / fps);
                if (i % (30 * fps) == 5 * fps) waiting.Add(p.Link.Stats().Waiting);
            }
            waiting.Add(p.Link.Stats().Waiting);
            TestContext.Out.WriteLine($"{with} at the limits, 1 in {share} a mark, {fps} fps: most {p.MostSteps} steps, waiting {string.Join(" ", waiting)}");
            Assert.That(waiting[waiting.Count - 1], Is.LessThanOrEqualTo(60), "what waited is read: " + string.Join(" ", waiting));
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            p.Frames(30, 1000.0 / fps);
            Assert.That(p.Marker("waypoint-" + who)?.Field.x, Is.EqualTo((float)spot), "the newest waypoint, once there is time for it");
            Assert.That(p.Markers.Split(' ').Count(m => m.StartsWith("player-")), Is.EqualTo(7), "and everybody who plays");
        }

        /// <summary>
        /// Every kind of message in random mixes with the inbox mostly full, members and strangers coming and going, doors, battles,
        /// keys and stalls: what no single flood brings together (review 1 found 18,521 steps with such mixes).
        /// </summary>
        [Test]
        public void RandomMixesWithBattlesNeverStopTheMod([Values(0, 1, 2, 3)] int block)
        {
            const int seeds = 8;
            long worst = 0;
            int worstSeed = 0, over = 0, frames = 0;
            for (int seed = block * seeds; seed < (block + 1) * seeds; seed++)
            {
                var random = new System.Random(seed + 7000);
                string settings = "{\"x\":\"" + new string('x', random.Next(2) == 0 ? 4080 : 900) + "\"}";
                int[] weights = Enumerable.Range(0, 13).Select(_ => random.Next(3) == 0 ? 0 : random.Next(1, 10)).ToArray();
                weights[random.Next(8, 12)] = 9;
                int run = random.Next(1, 6);
                double ms = new[] { 33, 100, 250 }[random.Next(3)];
                RemoteFigures.ResetForTest();
                using var p = new Player(_dir, join: false);
                // (a room holds sixteen: with one who comes and goes there is place for one less)
                bool strangers = seed % 2 == 0;
                if (!strangers) weights[12] = 0;
                uint[] ids = Everybody.Take(seed % 3 == 0 ? 7 : strangers ? 14 : 15).ToArray();
                p.Join(ids.Skip(1).Select(id => Of(id)).ToArray());
                p.Frames(10);
                var inside = new HashSet<uint>(ids);
                int n = 0, visits = 0;
                byte[] One()
                {
                    n++;
                    uint id = ids[n / run % ids.Length], stranger = (uint)(1000 + visits / 3);
                    int at = random.Next(weights.Sum()), kind = 0;
                    while (at >= weights[kind]) at -= weights[kind++];
                    ushort here = (ushort)p.State.Map;
                    switch (kind)
                    {
                        case 0:
                            if (inside.Remove(id)) return FakeRelay.MemberLeft(id, 0);
                            inside.Add(id);
                            return FakeRelay.MemberJoined(Of(id, n));
                        case 1: return FakeRelay.Relayed(id, 0xF0, 1, (ulong)n, new byte[] { 1, 2, 3 });
                        case 2: return FakeRelay.MemberUpdated(Of(id, n));
                        case 3: return MemberLink(id, (byte)(n % 4));
                        case 4: return FakeRelay.RoomUpdated(4, settings);
                        case 5: return p.From(id, 2, new byte[] { 10, 7, 0, 3, 0, 65, 66, 67 });
                        case 6: return FakeRelay.Body(0x94, w => { w.Write((byte)ids.Length); foreach (uint m in ids) { w.Write(m); w.Write((ushort)(20 + n % 100)); w.Write((ushort)1); w.Write((byte)0); } });
                        case 7: return p.From(id, 6, Mark((byte)random.Next(3), (ushort)n, here, x: float.NaN, size: random.Next(2) == 0 ? 23 : 100));
                        case 8: return p.Walk(id, n % 1000, n % 50, n % 3, (ushort)(random.Next(4) == 0 ? 15 - here : here), (byte)(random.Next(6) == 0 ? 1 : 0));
                        case 9: return p.From(id, 6, Mark(Ping, (ushort)n, here, n % 500, 0, n % 300, style: (byte)(n % 2)));
                        case 10: return p.From(id, 6, Mark(Set, (ushort)n, here, n % 500, 0, n % 300));
                        case 11: return p.From(id, 6, Mark((byte)(1 + n % 2), (ushort)n, here, n % 500, 0, n % 300));
                        default: // one who comes, marks and goes, each time another
                            return (visits++ % 3) switch
                            {
                                0 => FakeRelay.MemberJoined(new FakeRelay.Member(stranger, "P" + stranger)),
                                1 => p.From(stranger, 6, Mark(Set, 1, here, n % 500)),
                                _ => FakeRelay.MemberLeft(stranger, 0),
                            };
                    }
                }
                for (int frame = 0; frame < 220; frame++)
                {
                    int fill = random.Next(5) == 0 ? 20 : 200;
                    while (p.Link.Stats().Waiting < fill) p.Dialer.Say(p.Link, One());
                    p.Leader(frame * 0.5f);
                    if (frame % 23 == 22) p.State.Map = 15 - p.State.Map;
                    p.State.SceneBits = frame % 40 > 34 ? 1 : 0;
                    if (frame % 9 == 0) p.Host.BoundKey(Id, frame % 2 == 0 ? "ping" : "waypoint");
                    p.MostSteps = 0;
                    p.Frame(random.Next(30) == 0 ? 1100 : ms);
                    frames++;
                    if (p.MostSteps >= ModBudget.FreeSteps * 9 / 10) over++;
                    if (p.MostSteps > worst) (worst, worstSeed) = (p.MostSteps, seed);
                }
            }
            TestContext.Out.WriteLine($"random mixes, block {block}: most {worst} steps (seed {worstSeed}), {over} of {frames} frames at {ModBudget.FreeSteps * 9 / 10} or over");
            Assert.That(worst, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        /// <summary>
        /// A full room of sixteen, all walking, while everybody sends marks as fast as the relay lets them (300 messages a second
        /// each), at 10 and 30 frames a second: the window open, records changing, us going through doors. With `leaving` all who send
        /// leave and join again several times a second, but for 7: 20 does it for them, and 7's marks must still be read. (What
        /// somebody sends between a leave that waits and the join after it is of the next stay, which here may never come.)
        /// </summary>
        [Test]
        public void AFloodOfMarksNeverStopsTheMod([Values(10, 30)] int fps, [Values(1, 15)] int senders, [Values] bool leaving)
        {
            using var p = new Player(_dir, join: false);
            uint[] ids = Everybody;
            p.Join(ids.Skip(1).Select(id => Of(id)).ToArray());
            p.Frames(20);
            p.MostSteps = 0;
            int markers = 0, labels = 0, seen = 0;
            for (int i = 0, n = 0; i < 20 * fps; i++)
            {
                p.Leader(i * 0.5f);
                if (i % (3 * fps) == 0) p.State.Map = 15 - p.State.Map;
                p.Dialer.Say(p.Link, ids.Select(id => p.Walk(id, i + id, i, i % 3, (ushort)p.State.Map)).ToArray());
                for (int k = 0; k < 300 / fps * senders && p.Link.Stats().Waiting < 300; k++, n++)
                {
                    uint id = ids[n % senders], goes = id == 7 ? 20 : id;
                    p.Dialer.Say(p.Link, (n / senders % (leaving ? 11 : 9)) switch
                    {
                        0 => FakeRelay.MemberUpdated(Of(id, n)),
                        1 => p.From(id, 6, Mark(x: float.NaN)),
                        2 => p.From(id, 6, Mark(size: 100)),
                        3 => p.From(id, 6, Mark(Clear, (ushort)n)),
                        9 => FakeRelay.MemberLeft(goes, 0),
                        10 => FakeRelay.MemberJoined(Of(goes, n)),
                        4 or 5 => p.From(id, 6, Mark(Set, (ushort)n, (ushort)p.State.Map, n % 500, 0, n % 300)),
                        _ => p.From(id, 6, Mark(Ping, (ushort)n, (ushort)p.State.Map, n % 500, 0, n % 300, style: (byte)(n % 3))),
                    });
                }
                if (i % 7 == 0) p.Host.BoundKey(Id, i % 2 == 0 ? "ping" : "waypoint");
                p.Frame(1000.0 / fps);
                Assert.That(p.Link.Over, Is.False);
                markers = Math.Max(markers, p.Host.Markers.CountForMod(Id));
                labels = Math.Max(labels, p.Host.WorldLabels.CountForMod(Id));
                if (p.Markers.Contains("ping-7") || p.Markers.Contains("waypoint-7")) seen++;
            }
            TestContext.Out.WriteLine($"a flood of marks from {senders} of 16, leaving {leaving}, {fps} fps: most {p.MostSteps} steps, {markers} markers, {labels} labels, a mark of 7 seen in {seen} of {20 * fps} frames");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            Assert.That(markers, Is.InRange(1, 23), "seven arrows, eight pings and eight waypoints");
            Assert.That(labels, Is.InRange(1, 16));
            Assert.That(seen, Is.GreaterThan(leaving ? 0 : 5 * fps), "and marks are still read");
        }
    }
}
