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
                Host.Fire(ModEvent.Frame, 0.016);
                MostSteps = Math.Max(MostSteps, Mod.Budget.Steps);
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
                case "another mode": p.Say(FakeRelay.RoomUpdated(1, "{}")); break;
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
    }
}
