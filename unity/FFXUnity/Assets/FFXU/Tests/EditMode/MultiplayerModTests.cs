// FFXU (lane B604, mp-plugin): the bundled multiplayer mod. First of all it is off: its manifest says so, a fresh
// profile does not run it, and even switched on it opens no link without the player's "Allow network mods". Then its
// Lua libraries, each driven with the relay's own bytes.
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
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class MultiplayerModTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b604-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { try { MultiplayerModLoads.Unload(); } finally { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>A network that counts every question about it: a link is never opened without asking for the relay.</summary>
        private sealed class CountingNet : ModNetPlainServices, IModNet
        {
            public bool Allowed;
            public int AllowedAsked, RelayAsked;
            public bool NetworkModsAllowed { get { AllowedAsked++; return Allowed; } }
            public NetAddress NetRelay(out string why)
            {
                RelayAsked++;
                return NetGate.Target("tcp://127.0.0.1:9", "", true, out why);
            }
        }

        /// <summary>The mods as a player's build has them, with nothing but <paramref name="choice"/> decided by the player.</summary>
        private ModHost LoadBundled(IModServices services, bool? choice)
        {
            // only this mod's own default is under test; the other bundled mods stay out of the way
            var host = new ModHost(services, new ModState { Map = 7, Update = 1 }, id => id == Id ? choice : false, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"), Bundled);
            return host;
        }

        [Test]
        public void TheManifestIsOffByDefaultAndAsksForTheNetwork()
        {
            string text = File.ReadAllText(Path.Combine(Bundled, Id, ModManifest.FileName));
            var manifest = ModManifest.Parse(text, Id, out string error);
            Assert.That(manifest, Is.Not.Null, error);
            Assert.That(manifest.Enabled, Is.False, "off by default, in every build");
            Assert.That(manifest.Net, Is.True);
            Assert.That(manifest.SharedBattle, Is.True, "a guest plays on the host's save: the player's switch covers that too");
            Assert.That(manifest.Cheats, Is.False);
            Assert.That(manifest.Api, Is.InRange(69, ModManifest.CurrentApi));
        }

        [Test]
        public void AFreshProfileDoesNotRunItAndOpensNoLink()
        {
            // the network would be allowed: only the mod's own default keeps it quiet
            var services = new CountingNet { Allowed = true };
            var host = LoadBundled(services, null);
            for (int i = 0; i < 10; i++) { host.Fire(ModEvent.Frame, 0.016); host.Fire(ModEvent.Update); }
            var mod = host.Find(Id);
            Assert.That(mod, Is.Not.Null);
            Assert.That((mod.Enabled, mod.Running, mod.Error), Is.EqualTo((false, false, "")));
            Assert.That(mod.HandlerCount, Is.Zero);
            Assert.That((services.AllowedAsked, services.RelayAsked), Is.EqualTo((0, 0)), "nothing asked for the network");
            Assert.That(services.Logs, Is.Empty);
        }

        /// <summary>The other switch: a new player's settings let no mod reach the network, and name no relay.</summary>
        [Test]
        public void NetworkModsAreOffInAFreshProfile()
        {
            var fresh = new FFXU.Runtime.UserSettings();
            Assert.That((fresh.AllowNetworkMods, string.IsNullOrEmpty(fresh.NetworkRelay)), Is.EqualTo((false, true)));
        }

        [Test]
        public void SwitchedOnItRunsWithoutAskingForARelayWhileNetworkModsAreOff()
        {
            var services = new CountingNet { Allowed = false };
            var host = LoadBundled(services, true);
            for (int i = 0; i < 10; i++) host.Fire(ModEvent.Frame, 0.016);
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            Assert.That(services.RelayAsked, Is.Zero, "the switch is asked before any address");
        }

        [Test]
        public void ItsManifestAloneDoesNotOpenALink()
        {
            // the real manifest with a script that tries: the player's switch still decides
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(folder);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName));
            File.WriteAllText(Path.Combine(folder, "main.lua"),
                "local link, why = ffxu.net.connect{ name = 'Tidus' } ffxu.log(tostring(link) .. ' ' .. tostring(why))");
            var services = new CountingNet { Allowed = false };
            LoadBundled(services, true);
            Assert.That(services.Logs, Does.Contain("false " + ModHost.NetOff));
            Assert.That(services.RelayAsked, Is.Zero);
        }

        // ---- lib/proto.lua, run as Lua in the mod's sandbox: against the relay's vectors (their file is read where the
        // relay's checkout has it, never copied here), and against bodies written apart from it (FakeRelay) ----------------

        /// <summary>
        /// The mod's libraries loaded in a mod's sandbox with <paramref name="main"/> in place of its main.lua, and its
        /// script, for a test to call into.
        /// </summary>
        private Script Libraries(string main = "", ModNetPlainServices services = null)
        {
            var host = new ModHost(services ?? new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            MultiplayerModLoads.Load(host, _dir, main);
            return host.Find(Id).Script;
        }

        private static DynValue Decode(Script lua, byte[] body) =>
            lua.Call(lua.DoString("return require('lib.proto').decode"), DynValue.NewString(FakeRelay.Text(body)));

        /// <summary>Decodes and encodes again; the message as Lua has it.</summary>
        private static Table RoundTrip(Script lua, byte[] body, string what)
        {
            var decoded = Decode(lua, body).ToScalar();
            Assert.That(decoded.Type, Is.EqualTo(DataType.Table), what + ": " + Decode(lua, body));
            var again = lua.Call(lua.DoString("return require('lib.proto').encode"), decoded);
            Assert.That(again.ToScalar().Type, Is.EqualTo(DataType.String), what + ": " + again);
            Assert.That(FakeRelay.Hex(again.ToScalar().String), Is.EqualTo(FakeRelay.Hex(body)), what);
            return decoded.Table;
        }

        private static void Same(JToken expected, DynValue actual, string what)
        {
            switch (expected.Type)
            {
                case JTokenType.Integer: Assert.That(actual.Number, Is.EqualTo((double)expected), what); break;
                case JTokenType.String: Assert.That(FakeRelay.Hex(actual.String), Is.EqualTo((string)expected), what); break;
                case JTokenType.Array:
                    Assert.That(actual.Table.Length, Is.EqualTo(expected.Count()), what);
                    for (int i = 0; i < expected.Count(); i++)
                        foreach (var f in (JObject)expected[i]) Same(f.Value, actual.Table.Get(i + 1).Table.Get(f.Key), what + "[" + i + "]." + f.Key);
                    break;
                default: Assert.Fail(what + ": " + expected.Type); break;
            }
        }

        [Test]
        public void TheRelaysVectorsDecodeAndEncodeByteForByte()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_RELAY_VECTORS");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_RELAY_VECTORS is unset (tools/tests/net_relay_tests.sh sets it)");
            var root = JObject.Parse(File.ReadAllText(path));
            var lua = Libraries();
            // FFXU's host has these (ffxu.net): Hello, Ping, ReportPing, Resume, Ack, Bye, ReportLink; Welcome, Pong, Resumed,
            // ResumeDone, ResumeFailed, Ack
            var hosts = new HashSet<byte> { 0x01, 0x07, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x81, 0x8A, 0x8F, 0x90, 0x91, 0x92 };
            var seen = new HashSet<byte>();
            int count = 0;
            foreach (var m in root["messages"].Concat(root["handover"]["messages"]))
            {
                byte[] body = FakeRelay.FromHex((string)m["hex"]);
                string name = (string)m["name"];
                if (hosts.Contains(body[0]))
                {
                    Assert.That(Decode(lua, body).Tuple[1].String, Is.EqualTo("unknown"), name + " is the host's");
                    continue;
                }
                var message = RoundTrip(lua, body, name);
                foreach (var f in (JObject)m["fields"]) if (f.Key != "count") Same(f.Value, message.Get(f.Key), name + "." + f.Key);
                seen.Add(body[0]);
                count++;
            }
            Assert.That(count, Is.EqualTo(31), "every vector that is the mod's");
            Assert.That(seen, Is.EquivalentTo(new byte[] { 0x85, 0x93, 0x94, 0x17, 0x18, 0x19, 0x9B, 0x9C, 0x9D, 0x9E }));
        }

        [Test]
        public void RoomMessagesReadAsTheRelayWritesThem()
        {
            var lua = Libraries();
            var list = RoundTrip(lua, FakeRelay.RoomList(("BCDF", "Yúna's room", 4, 1, 8, false), ("GHJK", "", 1, 3, 4, true)), "RoomList");
            Assert.That(list.Get("rooms").Table.Length, Is.EqualTo(2));
            var first = list.Get("rooms").Table.Get(1).Table;
            Assert.That((first.Get("code").String, first.Get("name").String, first.Get("mode").Number, first.Get("players").Number,
                first.Get("max_players").Number, first.Get("locked").Boolean), Is.EqualTo(("BCDF", "Yúna's room", 4.0, 1.0, 8.0, false)));
            Assert.That(list.Get("rooms").Table.Get(2).Table.Get("locked").Boolean, Is.True);
            Assert.That(RoundTrip(lua, FakeRelay.RoomList(), "an empty list").Get("rooms").Table.Length, Is.Zero);

            var joined = RoundTrip(lua, FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 0xFFFFFFFE, "{\"max_fiends\":4}",
                new FakeRelay.Member(7, "Yúna#2"), new FakeRelay.Member(0xFFFFFFFE, "Tidus", 0xFFB74DFF, 1)), "RoomJoined");
            Assert.That((joined.Get("host").Number, joined.Get("you").Number, joined.Get("settings").String), Is.EqualTo((7.0, 4294967294.0, "{\"max_fiends\":4}")));
            var second = joined.Get("members").Table.Get(2).Table;
            Assert.That((second.Get("id").Number, second.Get("name").String, second.Get("color").Number, second.Get("spectator").Boolean, second.Get("ping_ms").Number),
                Is.EqualTo((4294967294.0, "Tidus", (double)0xFFB74DFF, true, 65535.0)));

            RoundTrip(lua, FakeRelay.MemberJoined(new FakeRelay.Member(9, "Wakka")), "MemberJoined");
            RoundTrip(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(9, "Wakka")), "MemberUpdated");
            RoundTrip(lua, FakeRelay.HostChanged(9), "HostChanged");
            RoundTrip(lua, FakeRelay.RoomUpdated(4, "{}"), "RoomUpdated");
            RoundTrip(lua, FakeRelay.Error(3, "no such room"), "Error");
            RoundTrip(lua, FakeRelay.RoomLeft(4), "RoomLeft");
            Assert.That(RoundTrip(lua, FakeRelay.ReplayDone(ulong.MaxValue), "ReplayDone").Get("seq").String, Is.EqualTo("18446744073709551615"));
            var relayed = RoundTrip(lua, FakeRelay.Relayed(9, 0xF0, 1, 1UL << 60, new byte[] { 0, 0xFF, 0x80, 10 }), "Relayed");
            Assert.That((relayed.Get("channel").Number, relayed.Get("seq").String, FakeRelay.Hex(relayed.Get("payload").String)),
                Is.EqualTo((240.0, "1152921504606846976", "00ff800a")));
        }

        [Test]
        public void WhatTheModSendsIsWhatTheRelayReads()
        {
            var lua = Libraries();
            void Is_(string message, byte[] body)
            {
                var got = lua.DoString("return require('lib.proto').encode(" + message + ")").ToScalar();
                Assert.That(got.Type, Is.EqualTo(DataType.String), message);
                Assert.That(FakeRelay.Hex(got.String), Is.EqualTo(FakeRelay.Hex(body)), message);
                RoundTrip(lua, body, message);
            }
            Is_("{ type = 'ListRooms' }", FakeRelay.Body(0x02));
            Is_("{ type = 'CreateRoom', name = 'Yúna', password = 'x', mode = 4, max_players = 8, settings = '{}' }", FakeRelay.CreateRoom("Yúna", "x", 4, 8, "{}"));
            Is_("{ type = 'JoinRoom', code = 'BCDF', password = '', spectator = false }", FakeRelay.JoinRoom("BCDF", "", false));
            Is_("{ type = 'LeaveRoom' }", FakeRelay.Body(0x05));
            Is_("{ type = 'Relay', channel = 0xF0, target = 0xFFFFFFFF, flags = 1, payload = '\\0\\255' }", FakeRelay.Relay(0xF0, 0xFFFFFFFF, 1, new byte[] { 0, 255 }));
            Is_("{ type = 'SetState', ready = 1, role = 2 }", FakeRelay.Body(0x08, w => { w.Write((byte)1); w.Write((byte)2); }));
            Is_("{ type = 'UpdateRoom', mode = 4, settings = '{}' }", FakeRelay.Body(0x09, w => { w.Write((byte)4); FakeRelay.Blob(w, new byte[] { 123, 125 }); }));
            Is_("{ type = 'TransferHost', to = 9 }", FakeRelay.Body(0x0A, w => w.Write(9u)));
            Is_("{ type = 'Kick', who = 9 }", FakeRelay.Body(0x0B, w => w.Write(9u)));
            Is_("{ type = 'HostAlive', nonce = 42 }", FakeRelay.FromHex("1900002a000000"));
        }

        [TestCase("{ type = 'Nonsense' }", "no message type")]
        [TestCase("{ type = 'Kick' }", "Kick: who is not a u32")]
        [TestCase("{ type = 'Kick', who = -1 }", "who is not a u32")]
        [TestCase("{ type = 'Kick', who = 1.5 }", "who is not a u32")]
        [TestCase("{ type = 'Kick', who = 0/0 }", "who is not a u32")]
        [TestCase("{ type = 'JoinRoom', code = 'BCDF', password = '', spectator = 0 }", "spectator is not true or false")]
        [TestCase("{ type = 'CreateRoom', name = string.rep('ú', 65), password = '', mode = 4, max_players = 2, settings = '' }", "name is over 128 bytes")]
        [TestCase("{ type = 'UpdateRoom', mode = 4, settings = string.rep('x', 4097) }", "settings is over 4096 bytes")]
        [TestCase("{ type = 'UpdateRoom', mode = 4, settings = 'Ā' }", "settings is not a byte string")]
        [TestCase("{ type = 'HostCtx', ctx = string.rep('x', 33) }", "ctx is over 32 bytes")]
        [TestCase("{ type = 'ReplayDone', seq = '18446744073709551616' }", "seq is over 64 bits")]
        [TestCase("{ type = 'ReplayDone', seq = 5 }", "seq is not a u64 in digits")]
        public void WhatDoesNotFitIsRefusedWithAReason(string message, string why)
        {
            var got = Libraries().DoString("return require('lib.proto').encode(" + message + ")");
            Assert.That(got.Tuple[0].IsNil(), Is.True);
            Assert.That(got.Tuple[1].String, Does.Contain(why));
        }

        [Test]
        public void AnyCutOrLongerBodyIsRefusedAndNeverRaises()
        {
            var lua = Libraries();
            foreach (byte[] body in new[]
                     {
                         FakeRelay.RoomList(("BCDF", "a", 4, 1, 8, false), ("GHJK", "b", 1, 3, 4, true)),
                         FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 9, "{}", new FakeRelay.Member(7, "Yúna"), new FakeRelay.Member(9, "Tidus")),
                         FakeRelay.Relayed(9, 0xF0, 1, 5, new byte[] { 1, 2, 3 }),
                         FakeRelay.FromHex("9d000003000000010900000000050000000103000700"),
                     })
            {
                for (int n = 0; n < body.Length; n++)
                    Assert.That(Decode(lua, body.Take(n).ToArray()).Tuple[0].IsNil(), Is.True, FakeRelay.Hex(body) + " cut at " + n);
                Assert.That(Decode(lua, body.Append((byte)0).ToArray()).Tuple[1].String, Does.Contain("1 bytes too many"));
            }
            Assert.That(Decode(lua, FakeRelay.FromHex("82ffff")).Tuple[0].IsNil(), Is.True, "a count that lies");
            Assert.That(Decode(lua, FakeRelay.FromHex("8b0300" + "0100ff")).Tuple[1].String, Does.Contain("UTF-8"));
            Assert.That(Decode(lua, FakeRelay.FromHex("8effff")).Tuple[1].String, Is.EqualTo("unknown"));
            Assert.That(Decode(lua, FakeRelay.FromHex("8effff")).Tuple[2].Number, Is.EqualTo(0x8E));
        }

        // ---- lib/room.lua, over a fake link: FakeRelay's bytes in, the mod's own bytes out -----------------------------

        /// <summary>A room (and what else is on the branch) fed with frame bodies, as main.lua feeds them.</summary>
        private const string FakeLink = @"
proto = require('lib.proto')
Room = require('lib.room')
said, sent, now = {}, {}, 0
function say(...) local t = { ... } for i = 1, select('#', ...) do t[i] = tostring(t[i]) end said[#said + 1] = table.concat(t, ' ') end
function send(m) sent[#sent + 1] = assert(proto.encode(m)) return true end
function from_json(b) local text = ffxu.bytes.from_utf8(b) return text and ffxu.json.decode(text) end
function to_json(t) local text, why = ffxu.json.encode(t) if not text then return nil, why end return ffxu.bytes.to_utf8(text) end
room = Room.new{ decode = from_json, encode = to_json, on = function(e, a, b)
  if type(a) == 'table' then a = a.id end
  if e == 'announce' then b = #b end
  say(e, a == nil and '' or a, b == nil and '' or b)
end }
takers = { room }
function feed(body)
  local m = assert(proto.decode(body))
  for _, t in ipairs(takers) do if t:take(m) then return true end end
  return false
end
function take(list, n) local s = table.concat(list, '\n', 1, #list) for i = #list, 1, -1 do list[i] = nil end return s end
function ids() local t = {} for i, m in ipairs(room:list()) do t[i] = m.id end return table.concat(t, ',') end
";

        private static bool Feed(Script lua, params byte[][] bodies)
        {
            bool all = true;
            foreach (byte[] b in bodies) all &= lua.Call(lua.Globals.Get("feed"), DynValue.NewString(FakeRelay.Text(b))).Boolean;
            return all;
        }

        /// <summary>The room's events since the last call, one a line, trailing blanks off.</summary>
        private static string[] Said(Script lua) =>
            lua.DoString("return take(said)").String.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.TrimEnd()).ToArray();

        /// <summary>The frame bodies sent since the last call, in hex.</summary>
        private static string[] Sent(Script lua)
        {
            var list = lua.DoString("local s = sent sent = {} return s").Table;
            return Enumerable.Range(1, list.Length).Select(i => FakeRelay.Hex(list.Get(i).String)).ToArray();
        }

        private static string Lua(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;

        /// <summary>A Wander room of Yuna's (7, the host) that this client (9) has just joined.</summary>
        private static byte[] Joined(byte mode = 4, uint host = 7, string settings = "{}") =>
            FakeRelay.RoomJoined("BCDF", "Besaid", mode, 8, host, 9, settings, new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus"));

        [Test]
        public void ARoomFollowsItsMembersInJoinOrder()
        {
            var lua = Libraries(FakeLink);
            Assert.That(Feed(lua, FakeRelay.MemberJoined(new FakeRelay.Member(5, "early")), FakeRelay.HostChanged(5)), Is.True);
            Assert.That(Said(lua), Is.Empty, "nothing of a room before it is joined");
            Feed(lua, Joined(), FakeRelay.FromHex("930700000001c05d0000"), FakeRelay.ReplayDone(0));
            Assert.That(Said(lua), Is.EqualTo(new[] { "joined", "member 7", "ready" }));
            Assert.That(Lua(lua, "room.code .. room.name .. room.mode .. room.max_players .. ' ' .. room.host .. ' ' .. room.me"), Is.EqualTo("BCDFBesaid48 7 9"));
            Assert.That(Lua(lua, "Room.LINKS[room.members[7].link] .. room.members[7].grace_left_ms"), Is.EqualTo("quiet24000"));

            Feed(lua, FakeRelay.MemberJoined(new FakeRelay.Member(3, "Wakka", spectator: 1)), FakeRelay.MemberJoined(new FakeRelay.Member(12, "Lulu")));
            Assert.That(Lua(lua, "ids()"), Is.EqualTo("7,9,3,12"), "the order they came in, not their ids'");
            Assert.That(Lua(lua, "room:players()"), Is.EqualTo("3"), "a spectator is no player");
            Feed(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Yuna R")), FakeRelay.MemberUpdated(new FakeRelay.Member(99, "nobody")));
            Assert.That(Lua(lua, "room.members[7].name .. room.members[7].link .. ' ' .. ids()"), Is.EqualTo("Yuna R1 7,9,3,12"), "an update keeps the link state and the place");
            Feed(lua, FakeRelay.MemberLeft(7, 1), FakeRelay.HostChanged(9), FakeRelay.MemberLeft(7, 1));
            Assert.That(Lua(lua, "ids() .. ' ' .. tostring(room:is_host())"), Is.EqualTo("9,3,12 true"));
            Assert.That(Said(lua), Is.EqualTo(new[] { "member_joined 3", "member_joined 12", "member 7", "member_left 7 disconnected", "host 9" }));

            Feed(lua, FakeRelay.RoomLeft(2));
            Assert.That(Said(lua), Is.EqualTo(new[] { "left The host removed you from the room." }));
            Assert.That(Lua(lua, "room:joined() or room:is_host() or #room:list()"), Is.EqualTo("0"));
        }

        [Test]
        public void ALostSessionEndsTheRoomOnceAndTheNextJoinStartsClean()
        {
            var lua = Libraries(FakeLink);
            lua.DoString("room:lost('gone')");
            Assert.That(Said(lua), Is.Empty);
            Feed(lua, Joined());
            lua.DoString("room:lost('gone') room:lost('gone')");
            Assert.That(Said(lua), Is.EqualTo(new[] { "joined", "left gone" }));
            Feed(lua, FakeRelay.RoomJoined("GHJK", "", 4, 2, 21, 21, "", new FakeRelay.Member(21, "Tidus")));
            Assert.That(Lua(lua, "room.code .. ' ' .. ids() .. ' ' .. tostring(room:is_host())"), Is.EqualTo("GHJK 21 true"));
        }

        [Test]
        public void SettingsHaveTheirDefaultsAndKeepWhatIsUnknown()
        {
            var lua = Libraries(FakeLink);
            string Value(string key) => Lua(lua, "room:settings().values." + key);
            // no JSON, a list, wrong types and values out of range all give the defaults
            foreach (string bad in new[] { "", "not json", "[1,2]", "7", "{\"max_fiends\":\"9\",\"follow_host\":0,\"turn_timeout_s\":4}", "{\"max_fiends\":13,\"turn_timeout_s\":601}" })
            {
                Feed(lua, Joined(settings: bad));
                Assert.That((Value("max_fiends"), Value("follow_host"), Value("turn_timeout_s"), Value("guest_encounters_off"), Value("take_turns"), Value("rally_call"), Value("fiend_master")),
                    Is.EqualTo(("4", "true", "45", "true", "false", "true", "0")), bad);
            }
            Feed(lua, Joined(settings: "{\"max_fiends\":12,\"turn_timeout_s\":0,\"rally_call\":null,\"minimap_prey\":true,\"Zukunft\":{\"é\":[1,[]]},\"none\":[]}"));
            Assert.That((Value("max_fiends"), Value("turn_timeout_s"), Value("rally_call"), Value("minimap_prey")), Is.EqualTo(("12", "0", "true", "true")));
            string sent = lua.DoString("return ffxu.bytes.from_utf8(assert(Room.write_settings(room:settings(), { max_fiends = 6 }, to_json)))").String;
            var json = JObject.Parse(sent);
            Assert.That((int)json["max_fiends"], Is.EqualTo(6));
            Assert.That((bool)json["minimap_prey"], Is.True);
            Assert.That(json["none"].ToString(), Is.EqualTo("[]"), "an empty list stays a list");
            Assert.That((int)json["Zukunft"]["é"][0], Is.EqualTo(1), sent);
            Assert.That(json["follow_host"], Is.Null, "a default nobody wrote is not written");
            // ffxu.json reads a null in a list as a gap, which it will not write: refused, never sent as something else
            Feed(lua, Joined(settings: "{\"Zukunft\":[1,null,2]}"));
            Assert.That(Lua(lua, "Room.write_settings(room:settings(), {}, to_json)"), Is.EqualTo("nil"));
            Assert.That(Lua(lua, "select(2, Room.write_settings(room:settings(), {}, to_json))"), Does.Contain("without a gap"));
            Feed(lua, FakeRelay.RoomUpdated(1, "{\"max_fiends\":2}"));
            Assert.That(Value("max_fiends") + " " + Lua(lua, "room.mode"), Is.EqualTo("2 1"));
            Assert.That(Lua(lua, "Room.write_settings(nil, {}, to_json)"), Is.EqualTo("{}"));
        }

        [Test]
        public void OnlyTheAnnounceChannelIsHeardAndSpokenOn()
        {
            var lua = Libraries(FakeLink);
            Assert.That(Lua(lua, "select(2, room:relay(0xF0, 0, 1, 'x'))"), Is.EqualTo("not in a room"));
            Feed(lua, Joined());
            Said(lua);
            foreach (byte channel in new byte[] { 3, 9, 10 }) Feed(lua, FakeRelay.Relayed(7, channel, 0, 1, new byte[] { 1 }));
            foreach (byte channel in new byte[] { 0, 1, 2, 4, 5, 6, 7, 8, 11, 0xEF, 0xFF }) Feed(lua, FakeRelay.Relayed(7, channel, 0, 1, new byte[] { 1 }));
            Assert.That(Said(lua), Is.Empty);
            Assert.That(Lua(lua, "room.dropped .. ' ' .. room.ignored"), Is.EqualTo("3 11"));
            Feed(lua, FakeRelay.Relayed(7, 0xF0, 1, 2, new byte[] { 0, 255 }), FakeRelay.Relayed(99, 0xF0, 1, 3, new byte[] { 1 }));
            Assert.That(Said(lua), Is.EqualTo(new[] { "announce 7 2" }), "and a stranger's is no member's");
            for (int channel = 0; channel < 256; channel++)
                Assert.That(Lua(lua, "room:relay(" + channel + ", 0, 0, 'x') ~= nil"), Is.EqualTo(channel == 0xF0 ? "true" : "false"), "channel " + channel);
        }

        [Test]
        public void ErrorsAreHeardInAndOutOfARoomAndOtherMessagesAreNotTheRooms()
        {
            var lua = Libraries(FakeLink);
            Feed(lua, FakeRelay.Error(3, "no such room"));
            Assert.That(Said(lua), Is.EqualTo(new[] { "error 3 no such room" }));
            Assert.That(Feed(lua, FakeRelay.RoomList()), Is.False, "the lobby's");
        }

        // ---- lib/handover.lua: the relay's own vectors as the messages -------------------------------------------------

        private const string WithHandover = FakeLink + @"
Handover = require('lib.handover')
handover = Handover.new(room, send)
takers = { handover, room }
";
        private const string PendingLeft = "9b000003000000020700000000000000204e0000", PendingTransfer = "9b000004000000010700000009000000401f0000",
            OfferBattle = "9c0000030000000100b80b0000050000000103000700", OfferEmpty = "9c0000040000000100b80b000000000000",
            Handed = "9d000003000000010900000000050000000103000700", Fallback = "9d00000300000002000000000b00000000",
            KeptDeclined = "9d000004000000000700000001050000000103000700", RefusedBusy = "9d00000000000000070000000a050000000103000700",
            State = "9d00000100000003070000000000000000", Probe = "9e00002a000000";

        private static void FeedHex(Script lua, params string[] bodies)
        {
            foreach (string b in bodies) Assert.That(Feed(lua, FakeRelay.FromHex(b)), Is.True, b);
        }

        private static string[] Answer(Script lua) { lua.DoString("handover:answer()"); return Sent(lua); }

        [Test]
        public void EveryOfferIsDeclinedAsUnableOnceFromTheFrame()
        {
            var lua = Libraries(WithHandover);
            Feed(lua, Joined());
            FeedHex(lua, State, PendingLeft, OfferBattle);
            Assert.That(Sent(lua), Is.Empty, "never where the message arrives: a stuck game must look silent");
            Assert.That(Answer(lua), Is.EqualTo(new[] { "18" + "0000" + "03000000" + "0100" + "00" + "03" + "00000000" }), "decline, why 3, no context");
            Assert.That(Answer(lua), Is.Empty, "once");

            // only the latest offer is answered
            FeedHex(lua, OfferBattle, "9c0000030000000200b80b000000000000");
            Assert.That(Answer(lua), Is.EqualTo(new[] { "180000030000000200000300000000" }));
            // an offer of another epoch, one that was settled meanwhile, and one with nothing pending are not
            FeedHex(lua, OfferEmpty);
            Assert.That(Answer(lua), Is.Empty);
            FeedHex(lua, OfferBattle, Fallback);
            Assert.That(Answer(lua), Is.Empty);
            FeedHex(lua, OfferBattle);
            Assert.That(Answer(lua), Is.Empty);
        }

        [Test]
        public void AProbeIsAnsweredOnlyByTheHost()
        {
            var lua = Libraries(WithHandover);
            FeedHex(lua, Probe);
            Assert.That(Answer(lua), Is.Empty, "not in a room");
            Feed(lua, Joined(host: 7));
            FeedHex(lua, Probe);
            Assert.That(Answer(lua), Is.Empty, "not the host");
            Feed(lua, Joined(host: 9));
            FeedHex(lua, "9e000001000000", Probe);
            Assert.That(Answer(lua), Is.EqualTo(new[] { "1900002a000000" }), "scope 0 and the latest nonce");
            Assert.That(Answer(lua), Is.Empty);
        }

        [Test]
        public void PendingAndSettledMoveTheHost()
        {
            var lua = Libraries(WithHandover);
            string Host() => Lua(lua, "room.host .. ' ' .. tostring(room.handover) .. ' ' .. tostring(room.pending and room.pending.epoch) .. ' ' .. tostring(handover:acts_as_host())");
            Feed(lua, Joined());
            Assert.That(Host(), Is.EqualTo("7 false nil false"), "a room is an old one until the relay says more");
            FeedHex(lua, State);
            Assert.That(Host(), Is.EqualTo("7 true nil false"));
            Said(lua);

            FeedHex(lua, PendingTransfer);
            Assert.That(Host(), Is.EqualTo("7 true 4 false"), "a transfer leaves the host in place");
            FeedHex(lua, KeptDeclined);
            Assert.That(Host(), Is.EqualTo("7 true nil false"));
            Assert.That(Said(lua), Is.EqualTo(new[] { "pending The host is handing the room over.", "settled" }), "the host did not change");

            FeedHex(lua, PendingLeft);
            Assert.That(Host(), Is.EqualTo("0 true 3 false"), "who left hosts no more");
            FeedHex(lua, KeptDeclined, RefusedBusy);
            Assert.That(Host(), Is.EqualTo("0 true 3 false"), "another epoch's end, and a refusal, change nothing");
            Assert.That(Sent(lua), Is.Empty);
            FeedHex(lua, Handed);
            Assert.That(Host(), Is.EqualTo("9 true nil true"));
            Assert.That(Sent(lua), Is.EqualTo(new[] { "17000000000000" }), "the new host's context: no battle");
            Assert.That(Said(lua), Is.EqualTo(new[] { "host 0", "pending The host left.", "host 9", "settled" }));
        }

        [Test]
        public void AFallbackLeavesNoHostAndAnUpdateKeepsTheOffer()
        {
            var lua = Libraries(WithHandover);
            Feed(lua, Joined());
            FeedHex(lua, PendingLeft, OfferBattle, PendingLeft);
            Assert.That(Answer(lua).Length, Is.EqualTo(1), "the same epoch again keeps an open offer");
            FeedHex(lua, Fallback, "9b00000400000006000000000000000000000000");
            Assert.That(Lua(lua, "room.host .. ' ' .. room.pending.reason .. ' ' .. tostring(room:is_host())"), Is.EqualTo("0 6 false"));
            Feed(lua, FakeRelay.RoomLeft(0));
            lua.DoString("handover:reset()");
            FeedHex(lua, OfferEmpty, Probe, Handed);
            Assert.That(Answer(lua), Is.Empty);
            // a scope that is not 0 is another version's: heard, not acted on
            Feed(lua, Joined(host: 9));
            FeedHex(lua, "9e01002a000000");
            Assert.That(Answer(lua), Is.Empty);
        }

        // ---- lib/ffxu_announce.lua: channel 0xF0, with the test's own clock ---------------------------------------------

        private const string WithAnnounce = FakeLink + @"
Announce = require('lib.ffxu_announce')
announce = Announce.new(room, send, function() return now end)
function hear(id, payload) return announce:heard(room.members[id], payload) end
";

        private static void Tick(Script lua, long now) => lua.DoString("now = " + now + " announce:tick()");

        [Test]
        public void TheAnnounceIsOneStickyRelayToTheOthers()
        {
            var lua = Libraries(WithAnnounce);
            lua.DoString("announce:say()");
            Assert.That(Sent(lua), Is.Empty, "not in a room");
            Feed(lua, Joined());
            lua.DoString("announce:say()");
            // Relay, channel 0xF0, to the others, sticky; "FFXU", version 2, no features, no data hash
            Assert.That(Sent(lua), Is.EqualTo(new[] { "06" + "f0" + "00000000" + "01" + "07000000" + "46465855" + "02" + "00" + "00" }));
        }

        [Test]
        public void AnAnnounceMarksItsMemberAndALaterVersionIsRead()
        {
            var lua = Libraries(WithAnnounce);
            Feed(lua, Joined());
            foreach (string bad in new[] { "''", "'FFX'", "'FFXU'", "'XFFU\\1\\0\\0'", "'FFXU\\0\\0\\0'", "'FFXU\\1\\1\\0'", "'FFXU\\1\\1\\1\\0\\255\\0'", "'FFXU\\1\\0\\4abc'", "'FFXU\\1\\255\\0\\0'" })
                Assert.That(Lua(lua, "hear(7, " + bad + ") or room.members[7].ffxu ~= nil"), Is.EqualTo("false"), bad);
            Assert.That(Lua(lua, "hear(7, Announce.encode({ 'coop', 'jagd-ü' }, '\\0\\255') .. 'more')"), Is.EqualTo("true"));
            Assert.That(Lua(lua, "room.members[7].ffxu.version .. tostring(room.members[7].ffxu.features['jagd-ü']) .. #room.members[7].ffxu.data_hash"), Is.EqualTo("2true2"));
            Assert.That(Lua(lua, "room.members[9].ffxu"), Is.EqualTo("nil"));
            Feed(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Yuna")));
            Assert.That(Lua(lua, "room.members[7].ffxu ~= nil"), Is.EqualTo("true"), "an update keeps the mark");
        }

        /// <summary>Who sends none plays another game, and that is all it means: nobody is waited for and no room is left, whatever its
        /// mode. The announce itself goes out from the frame when the link refused it before.</summary>
        [Test]
        public void WithoutAnAnnounceOfOthersNothingIsSentButOurOwn([Values(1, 2, 4)] int mode)
        {
            var lua = Libraries(WithAnnounce);
            Feed(lua, FakeRelay.RoomJoined("BCDF", "", (byte)mode, 4, 7, 9, "", new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus")));
            lua.DoString("now = 1000 announce:say()");
            Assert.That(Sent(lua).Length, Is.EqualTo(1));
            foreach (long at in new[] { 5999, 6000, 60000, 1000000 }) Tick(lua, at);
            Assert.That(Sent(lua), Is.Empty);
            Assert.That(Lua(lua, "room.members[7].ffxu == nil and room:joined()"), Is.EqualTo("true"));
        }

        // ---- main.lua and lib/lobby.lua: the bundled mod itself, its window clicked and a scripted relay behind it ------

        /// <summary>The mod switched on in a host of its own, as a player has it, with a scripted relay or a real one.</summary>
        private sealed class Lobby : IDisposable
        {
            public readonly ModNetServices Services;
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public readonly List<NetLink> Links = new List<NetLink>();
            public readonly ModState State = new ModState { Map = 7, Update = 1 };
            public readonly ModHost Host;
            public NetHello Hello;
            public double Now = 1000;
            public long LinkMs = 1000;
            private int _read;
            /// <summary>The most steps one frame handler took since it was last set to 0: a count, not a time.</summary>
            public long MostSteps;

            public Lobby(string dir, string relay = null, ModNetServices services = null)
            {
                Services = services ?? new ModNetServices { Automated = relay != null, Flag = relay };
                Host = new ModHost(Services, State, id => id == Id, () => Now / 1000)
                { StoreFolder = Path.Combine(dir, "stores"), MonotonicMs = () => Now };
                // the scripted link's own clock stands still, so that it neither pings nor times out
                if (relay == null)
                    Host.NetOpen = (address, hello) =>
                    {
                        Hello = hello;
                        Links.Add(new NetLink(Dialer, hello, () => LinkMs, () => 0.5, false));
                        return Links[Links.Count - 1];
                    };
                MultiplayerModLoads.Load(Host, dir);
            }

            public ModHost.Mod Mod => Host.Find(Id);
            public NetLink Link => Links[Links.Count - 1];
            public ModWindow Window => Mod.OpenWindows.FirstOrDefault();
            public string Said => string.Join("\n", Services.Logs);

            /// <summary>The scripted link has no thread of its own: what the mod asked for is written here.</summary>
            private void Pump() { foreach (var link in Links) link.Pump(); }

            /// <summary>One frame, long enough after the last for the window to be drawn again.</summary>
            public void Frame(int times = 1, double ms = 250)
            {
                for (int i = 0; i < times; i++)
                {
                    Now += ms;
                    Pump();
                    Host.PollNet();
                    MostSteps = Math.Max(MostSteps, ModFrames.Fire(Host, Mod));
                    Host.ResumeTasks();
                    Assert.That(Mod.Running, Is.True, Mod.Error);
                }
            }

            public void Open() { Assert.That(Host.RunAction(Id, "window"), Is.Null); Frame(); }

            public void Connect(uint me = 9)
            {
                Click("Connect");
                Frame();
                Dialer.Welcome(Link, me);
                Frame();
            }

            public void Relay(params byte[][] bodies) { Dialer.Say(Link, bodies); Frame(2); }

            private int Index(Func<ModItem, bool> which, string what)
            {
                for (int i = 0; i < Window.Count; i++) if (which(Window.Items[i])) return i;
                Assert.Fail("no " + what + " in:\n" + Text);
                return -1;
            }

            public ModItem Item(string id) => Window.Items[Index(x => x.Id == id, id)];
            public void Click(string button) =>
                Host.Click(Window, Index(x => x.Kind == ModItemKind.Button && x.Text == button, "button " + button));
            public void Pick(string tabs, string tab) => Host.ClickTab(Window, Index(x => x.Id == tabs, tabs), tab);
            public void Card(string cards, int row) => Host.ClickCard(Window, Index(x => x.Id == cards, cards), row);
            public void Type(string field, string text) => Host.InputChanged(Window, Item(field).Input, text);
            public string Field(string field) => Item(field).Input.Text;
            public bool Has(string text) => Text.Contains(text);
            public string Text => string.Join("\n", Enumerable.Range(0, Window.Count).Select(i => Window.Items[i]).Select(x => x.Kind + " " + x.Text + " " + x.Value));

            public static string Show(ModCardRow c) =>
                $"{c.Badge}|{c.Title}|{c.Mark}|{c.Sub}|{string.Join(",", c.Chips.Select(x => x.Text))}|{(c.Muted ? "muted" : "")}";

            /// <summary>The mod's own messages since the last call, in hex (the link's Hello, Ping and Ack are not the mod's).</summary>
            public string[] Sent()
            {
                Pump();
                var all = Dialer.All.SelectMany(c => c.Written).Where(b => b[0] >= 2 && b[0] <= 0x0B && b[0] != 7 || b[0] >= 0x17 && b[0] <= 0x19).ToList();
                var fresh = all.Skip(_read).Select(FakeRelay.Hex).ToArray();
                _read = all.Count;
                return fresh;
            }

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        private static readonly (string, string, byte, byte, byte, bool)[] SomeRooms =
        {
            ("BCDF", "Besaid", 4, 2, 8, false), ("GHJK", "Kilika", 1, 1, 4, false), ("LMNP", "", 4, 1, 2, true), ("QRST", "Luca", 3, 1, 8, false),
        };

        private static readonly string ListRooms = "02";
        /// <summary>This version's announce: "FFXU", version 2, what this FFXU can share (API 61) and no hash (the tests' game
        /// has not read its battle data); sticky, to the others.</summary>
        private static string Announce
        {
            get
            {
                var b = new List<byte> { 0x46, 0x46, 0x58, 0x55, 2, 7 };
                foreach (string name in new[] { "coop2", "parity1", "parity2", "hash_no_cues", "fiend_seats", "overdrives", "duel_auto_life" })
                {
                    b.Add((byte)name.Length); b.Add(0);
                    b.AddRange(System.Text.Encoding.ASCII.GetBytes(name));
                }
                b.Add(0);
                return FakeRelay.Hex(FakeRelay.Relay(0xF0, 0, 1, b.ToArray()));
            }
        }

        [Test]
        public void TheWindowOpensFromTheModsPageAndConnectsOnlyWhenAsked()
        {
            using var l = new Lobby(_dir);
            l.Frame(5);
            Assert.That(l.Window, Is.Null, "nothing opens by itself");
            l.Open();
            l.Frame(5);
            Assert.That(l.Links, Is.Empty);
            Assert.That(l.Has("Not connected") && l.Has("Row Server the relay set in FFXU"), l.Text);
            l.Type("name", "Yúna");
            l.Pick("color", "3");
            l.Connect();
            Assert.That((l.Hello.Name, l.Hello.Color, l.Hello.Features), Is.EqualTo(("Yúna", 0xBA68C8FFu, 6u)), "no Pose capability among the features");
            Assert.That(l.Has("Connected") && l.Has("Tidus#2"), l.Text);
            Assert.That(l.Has("Row Server"), Is.False, "it cannot say which one: nothing to check once connected");
            Assert.That(l.Sent(), Is.EqualTo(new[] { ListRooms }));
            Assert.That(l.Text, Does.Not.Contain("127.0.0.1"));
            l.Click("Disconnect");
            l.Frame(3);
            Assert.That(l.Has("Not connected") && l.Has("Disconnected."), l.Text);
            Assert.That(l.Host.RunAction(Id, "window"), Is.Null);
            Assert.That(l.Window, Is.Null);
        }

        // ---- the window's key ---------------------------------------------------------------------------------------

        /// <summary>The mod's keys; those in <see cref="Taken"/> are somebody else's.</summary>
        private sealed class KeysTaken : ModNetServices, IModServices
        {
            public readonly List<string> Bound = new List<string>(), Taken = new List<string>();
            string IModServices.BindKey(string modId, string modName, string name, string key, string label)
            {
                if (Taken.Contains(key)) return key + " is held by another mod";
                Bound.Add(name + "=" + key);
                return null;
            }
        }

        /// <summary>The mod's keys through FFXU's own table, as the player's game binds them.</summary>
        private sealed class RealKeys : ModNetServices, IModServices
        {
            public readonly FFXU.Runtime.UserSettings Prefs = new FFXU.Runtime.UserSettings();
            string IModServices.BindKey(string modId, string modName, string name, string key, string label) =>
                FFXU.Runtime.ModKeys.Bind(Prefs, modId, modName, name, key, label);
            void IModServices.ReleaseKeys(string modId) => FFXU.Runtime.ModKeys.Release(modId);
        }

        private static ModMenuAction WindowRow(Lobby l) => l.Mod.Actions.Single(a => a.Id == "window");

        [TestCase("", "lobby=Period", "[.]")]
        [TestCase("Period", "lobby=Digit6", "[6]")]
        [TestCase("Period Digit6", "lobby=NumpadDivide", "[numpad /]")]
        [TestCase("Period Digit6 NumpadDivide", "", null)]
        public void TheWindowsKeyIsTheFirstFreeOneAndTheRowNamesIt(string taken, string bound, string shown)
        {
            var keys = new KeysTaken();
            keys.Taken.AddRange(taken.Split(' '));
            using var l = new Lobby(_dir, services: keys);
            Assert.That(string.Join(" ", keys.Bound), Is.EqualTo(bound), "taken as the mod loads, and no other key");
            if (shown != null) Assert.That(WindowRow(l).Description, Does.EndWith("Key: " + shown));
            else Assert.That(WindowRow(l).Description, Does.Not.Contain("Key:"));
            l.Open();
            Assert.That(l.Window, Is.Not.Null, "the row works whoever has the keys");
        }

        /// <summary>In the player's game . steps the battle's cameras and FFXU gives it to no mod: there has to be another.</summary>
        [Test]
        public void WithFfxusOwnKeysTheWindowStillHasOne()
        {
            FFXU.Runtime.ModKeys.ClearForTest();
            try
            {
                string Held() => string.Join(" ", FFXU.Runtime.ModKeys.Entries.Select(e => e.Name + "=" + e.Key));
                var keys = new RealKeys();
                using (var l = new Lobby(_dir, services: keys))
                {
                    Assert.That(Held(), Is.EqualTo("lobby=Digit6"));
                    Assert.That(WindowRow(l).Description, Does.EndWith("Key: [6]"));
                }
                foreach (string key in new[] { "Digit6", "NumpadDivide" })
                    Assert.That(FFXU.Runtime.FfxuKeys.ModConflict(keys.Prefs, FFXU.Runtime.ModKeys.Parse(key)), Is.Null, key + " is nobody's by default");
                // the player gave the cameras another key
                FFXU.Runtime.ModKeys.ClearForTest();
                keys.Prefs.FfxuKeyBindings = new[] { new FFXU.Runtime.FfxuKeyBinding { Id = "camera-next", Key = "Numpad9" } };
                using (new Lobby(_dir, services: keys)) Assert.That(Held(), Is.EqualTo("lobby=Period"));
            }
            finally { FFXU.Runtime.ModKeys.ClearForTest(); }
        }

        [Test]
        public void TheKeyOpensAndClosesTheWindowAndTheRowFollows()
        {
            using var l = new Lobby(_dir);
            void Key() { l.Host.BoundKey(Id, "lobby"); l.Frame(); }
            void Is_(bool open, string when) =>
                Assert.That((l.Window != null, WindowRow(l).Checked), Is.EqualTo((open, open)), when);
            Is_(false, "loaded");
            Key();
            Is_(true, "the key opens it");
            Assert.That(l.Links, Is.Empty, "and connects nothing");
            Key();
            Is_(false, "the key closes it");
            l.Open();
            Is_(true, "the row opens it");
            Key();
            Is_(false, "and the key closes that");
            Key();
            Assert.That(l.Host.RunAction(Id, "window"), Is.Null);
            l.Frame();
            Is_(false, "the row closes what the key opened");
            Key();
            l.Host.CloseByPlayer(l.Window);
            l.Frame();
            Is_(false, "its own [x]");
            Key();
            Is_(true, "opened again after that");
            l.Host.BoundKey(Id, "ping");
            l.Frame();
            Is_(true, "another key of the mod's does nothing to it");
        }

        /// <summary>The window is not drawn in a battle or a menu of the game: a press there would change it unseen.</summary>
        [TestCase(1)]
        [TestCase(2)]
        public void WhereTheWindowIsAwayTheKeyDoesNothing(int bits)
        {
            using var l = new Lobby(_dir);
            l.State.SceneBits = bits;
            l.Host.BoundKey(Id, "lobby");
            l.Frame();
            Assert.That((l.Window != null, WindowRow(l).Checked), Is.EqualTo((false, false)));
            l.State.SceneBits = 0;
            l.Host.BoundKey(Id, "lobby");
            l.Frame();
            Assert.That((l.Window != null, WindowRow(l).Checked), Is.EqualTo((true, true)));
        }

        /// <summary>Over the Esc menu the window stays up, and the Mods-page row is the control. The key must not close it
        /// and untick that row (the scene bits do not say menu there).</summary>
        [Test]
        public void OverTheEscMenuTheKeyDoesNothingAndTheRowStays()
        {
            using var l = new Lobby(_dir);
            l.Host.BoundKey(Id, "lobby");
            l.Frame();
            Assert.That((l.Window != null, WindowRow(l).Checked), Is.EqualTo((true, true)), "opened in the field");
            l.State.Menu = true;
            l.Host.BoundKey(Id, "lobby");
            l.Frame();
            Assert.That((l.Window != null, WindowRow(l).Checked), Is.EqualTo((true, true)), "the key does nothing over Esc");
            Assert.That(l.Host.RunAction(Id, "window"), Is.Null);
            l.Frame();
            Assert.That((l.Window != null, WindowRow(l).Checked), Is.EqualTo((false, false)), "the row still closes it");
            l.Host.BoundKey(Id, "lobby");
            l.Frame();
            Assert.That((l.Window != null, WindowRow(l).Checked), Is.EqualTo((false, false)), "nor does the key open it there");
            l.State.Menu = false;
            l.Host.BoundKey(Id, "lobby");
            l.Frame();
            Assert.That((l.Window != null, WindowRow(l).Checked), Is.EqualTo((true, true)), "in the field the key works again");
        }

        [Test]
        public void TheNameAndColourOutliveARestart()
        {
            using (var l = new Lobby(_dir))
            {
                l.Open();
                l.Type("name", "Rikku");
                l.Pick("color", "4");
                l.Connect();
            }
            using var again = new Lobby(_dir);
            again.Open();
            Assert.That(again.Field("name"), Is.EqualTo("Rikku"));
            Assert.That(again.Item("color").Tabs.Single(t => t.Active).Label, Is.EqualTo("Green"));
            Assert.That((again.Item("color").Tabs.Count, again.Item("color_2").Tabs.Count), Is.EqualTo((4, 4)), "two full rows at every size");
            again.Pick("color_2", "8");
            again.Frame();
            Assert.That(again.Item("color_2").Tabs.Single(t => t.Active).Label, Is.EqualTo("Red"));
            Assert.That(again.Item("color").Tabs.Any(t => t.Active), Is.False);
        }

        [Test]
        public void WithoutThePlayersLeaveTheWindowSaysWhy()
        {
            using var l = new Lobby(_dir);
            l.Services.Allowed = false;
            l.Open();
            Assert.That(l.Has("Off: " + ModHost.NetOff) && !l.Has("Row Server"), l.Text);
            l.Click("Connect");
            l.Frame();
            Assert.That(l.Links, Is.Empty);
            Assert.That(l.Has("Not connected: "), l.Text);
            l.Services.Allowed = true;
            l.Frame(5);
            Assert.That(l.Has("Off: "), Is.False, "the switch is looked at again");
        }

        [Test]
        public void TheRoomListGreysWhatThisVersionCannotPlay()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            Assert.That(l.Has("No open rooms."), l.Text);
            l.Relay(FakeRelay.RoomList(SomeRooms));
            Assert.That(l.Item("rooms").Cards.Select(Lobby.Show), Is.EqualTo(new[]
            {
                "LMNP|(no name)|Wander||1/2,password|", "BCDF|Besaid|Wander||2/8|",
                "GHJK|Kilika|Co-op||1/4|", "QRST|Luca|Hunt||1/8|muted",
            }));
            Assert.That(l.Has("Grey rooms need a later version of this mod."), l.Text);
            l.Sent();
            l.Card("rooms", 4);
            l.Frame();
            Assert.That(l.Field("code"), Is.Empty);
            Assert.That(l.Item("rooms").Selected, Is.Zero, "a grey card cannot be picked: the line under the list says why");
            l.Type("code", "qrst");
            l.Click("Join");
            l.Frame();
            Assert.That(l.Sent(), Is.Empty, "nor by its code");
            l.Card("rooms", 1);
            l.Frame();
            Assert.That(l.Field("code"), Is.EqualTo("LMNP"));
            l.Click("Refresh");
            Assert.That(l.Sent(), Is.EqualTo(new[] { ListRooms }));
        }

        [Test]
        public void JoinByCodeInAnyCaseAndTheRelaysRefusals()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Sent();
            foreach (string bad in new[] { "", "BCD", "BCDFG", "B1DF" })
            {
                l.Type("code", bad);
                l.Click("Join");
                l.Frame();
                Assert.That(l.Has("A room code is four letters."), bad);
            }
            Assert.That(l.Sent(), Is.Empty);
            l.Type("code", " bcdf ");
            l.Type("password", "pässword");
            l.Click("Join");
            l.Click("Join");
            Assert.That(l.Sent(), Is.EqualTo(new[] { FakeRelay.Hex(FakeRelay.JoinRoom("BCDF", "pässword", false)) }), "one press is one join");
            l.Frame();
            Assert.That(l.Field("password"), Is.Empty);
            foreach (var (code, text) in new[] { (3, "No room has that code."), (4, "Wrong password."), (5, "The room is full."), (12, "The relay says: words") })
            {
                l.Relay(FakeRelay.Error((ushort)code, "words"));
                Assert.That(l.Has(text), l.Text);
            }
            l.Click("Join");
            Assert.That(l.Sent().Length, Is.EqualTo(1), "a refusal lets the player try again");
        }

        [Test]
        public void CreateMakesAWanderRoomAndPasswordsAreKeptNowhere()
        {
            using (var l = new Lobby(_dir))
            {
                l.Open();
                l.Connect();
                l.Sent();
                l.Pick("max", "3");
                l.Type("room_name", "Bevelle");
                l.Type("room_password", "s3cret-1");
                l.Click("Create");
                Assert.That(l.Sent(), Is.EqualTo(new[] { FakeRelay.Hex(FakeRelay.CreateRoom("Bevelle", "s3cret-1", 4, 3, "{}")) }));
                l.Frame();
                Assert.That(l.Field("room_password"), Is.Empty);
                l.Relay(FakeRelay.Error(9, "slow down"));
                l.Type("room_name", "");
                l.Click("Create");
                Assert.That(l.Sent(), Is.EqualTo(new[] { FakeRelay.Hex(FakeRelay.CreateRoom("Player's room", "", 4, 3, "{}")) }));
                l.Type("password", "s3cret-2");
                l.Type("code", "BCDF");
                Assert.That(l.Said, Does.Not.Contain("s3cret"));
            }
            foreach (string file in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories))
                Assert.That(File.ReadAllText(file), Does.Not.Contain("s3cret"), file);
        }

        [Test]
        public void TheRoomShowsItsMembersAndLeavingGoesBackToTheList()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Type("code", "BCDF");
            l.Click("Join");
            l.Sent();
            l.Relay(Joined());
            Assert.That(l.Sent(), Is.Empty, "the announce waits for the end of the replay");
            l.Relay(FakeRelay.Relayed(7, 0xF0, 1, 1, new byte[] { 0x46, 0x46, 0x58, 0x55, 1, 0, 0 }), FakeRelay.ReplayDone(1));
            Assert.That(l.Sent(), Is.EqualTo(new[] { Announce }));
            l.Relay(FakeRelay.MemberJoined(new FakeRelay.Member(12, "Wakka", 0xFFB74DFF)), FakeRelay.FromHex("930c00000001c05d0000"));
            Assert.That(l.Item("members").Cards.Select(Lobby.Show), Is.EqualTo(new[]
                { "1|Yuna|host|Unknown|FFXU|", "2|Tidus|||FFXU,you|", "3|Wakka||Unknown|quiet|" }));
            Assert.That(l.Item("members").Cards[2].BadgeColor, Is.EqualTo(0xFFB74DFFu));
            l.Relay(LinkTable(12, 1));
            Assert.That(l.Item("members").Cards[2].Chips.Select(c => c.Text), Is.EqualTo(new[] { "quiet", "21 ms" }));
            Assert.That(l.Item("members").Cards[2].Chips[1].Muted, Is.False, "as readable as the chips beside it");
            Assert.That(l.Has("Row Code BCDF") && l.Has("Row Players 3 of 8") && l.Has("Row Mode Wander"), l.Text);
            l.Frame(20);
            Assert.That(l.Sent(), Is.Empty, "one announce, and nothing else by itself");
            l.Click("Leave the room");
            Assert.That(l.Sent(), Is.EqualTo(new[] { "05" }));
            l.Relay(FakeRelay.RoomLeft(0));
            Assert.That(l.Sent(), Is.EqualTo(new[] { ListRooms }));
            Assert.That(l.Has("You left the room.") && l.Has("Join by code"), l.Text);
        }

        /// <summary>A LeaveRoom that crosses the room's end is answered "not in a room" (Error 6): no news, and nothing about a join
        /// asked for since. The window goes on saying how the room ended (review 4).</summary>
        [TestCase((byte)2)]
        [TestCase((byte)4)]
        public void ALeaveThatCrossesTheRoomsEndKeepsItsReason(byte reason)
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            l.Click("Leave the room");
            l.Relay(FakeRelay.RoomLeft(reason));
            string ended = l.Item("notice").Text;
            Assert.That(ended, Is.Not.Empty);
            l.Relay(FakeRelay.Error(6, "not in a room"));
            Assert.That(l.Item("notice").Text, Is.EqualTo(ended));
            Assert.That(l.Said, Does.Contain("not in a room"), "the log has it");

            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            l.Click("Leave the room");
            l.Relay(FakeRelay.RoomLeft(reason));
            l.Type("code", "LMNP");
            l.Click("Join");
            l.Relay(FakeRelay.Error(6, "not in a room"));
            Assert.That(l.Item("notice").Text, Is.EqualTo("Joining LMNP..."), "the join is still on its way");
            l.Sent();
            l.Click("Join");
            Assert.That(l.Sent(), Is.Empty, "and is not asked for twice");
        }

        /// <summary>The relay lists its rooms in any order: the window shows those that can be joined first, each kind by name and
        /// then code, so a refresh moves nothing (visual review 5).</summary>
        [Test]
        public void TheRoomListKeepsItsOrderWhateverTheRelaysIs()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            var rooms = SomeRooms.Concat(Enumerable.Range(0, 20).Select(i =>
                ("Z" + (char)('B' + i) + "BB", i % 3 == 0 ? "Besaid" : "Room " + (char)('a' + i), (byte)(i % 4 == 0 ? 1 : i % 2 == 0 ? 4 : 3), (byte)1, (byte)4, false))).ToArray();
            var expected = rooms.OrderBy(r => r.Item3 == 3 ? 1 : 0).ThenBy(r => r.Item2, StringComparer.Ordinal)
                .ThenBy(r => r.Item1, StringComparer.Ordinal).Select(r => r.Item1).ToArray();
            var random = new System.Random(5);
            for (int round = 0; round < 6; round++)
            {
                l.Relay(FakeRelay.RoomList(round == 0 ? rooms : rooms.OrderBy(_ => random.Next()).ToArray()));
                l.Frame(4);
                Assert.That(l.Item("rooms").Cards.Select(c => c.Badge), Is.EqualTo(expected), "round " + round);
            }
            int last = expected.ToList().FindLastIndex(code => rooms.Single(r => r.Item1 == code).Item3 != 3);
            l.Card("rooms", last + 1);
            l.Frame();
            Assert.That(l.Field("code"), Is.EqualTo(expected[last]), "a card picks its own room");
        }

        /// <summary>On a real panel of the player's size (1600 by 900 at 1280x720 and 1920x1080): the list with a notice fits
        /// whole, no scrollbar comes, nothing moves when the notice does, and it is in sight (visual review 5). So it is whichever
        /// kind of room is picked to be made: rooms of shared battles have more to choose (review 1 of mp-plugin-integrate).</summary>
        [Test]
        public void ANoticeIsSeenAndMovesNothing([Values(0, 2, 3, 64)] int rooms, [Values("wander", "coop", "fiends")] string kind)
        {
            using var l = new Lobby(_dir);
            using var panel = new BattleMenuListFitTests.LayoutHost();
            var layer = new VisualElement();
            layer.style.width = 1600; layer.style.height = 900;
            panel.Root.Add(layer);
            var views = new ModWindows(l.Host);
            using var end = new Ending(views.Dispose);
            views.AttachForTest(layer);
            void Draw()
            {
                for (int i = 0; i < 6; i++)
                {
                    l.Frame();
                    views.TickAnchored(new FFXU.Api.Snapshot(), hidden: false, battle: false, gameMenu: false, now: l.Now / 1000, paused: false);
                    panel.LayoutAt(1600, 900, 1f);
                }
            }
            Label Line(string text) => views.RootOfForTest(l.Window).Query<Label>().Where(x => x.text == text).First();
            // where every button and field is, and the window's own box
            string Places()
            {
                var root = views.RootOfForTest(l.Window);
                var at = root.Query<VisualElement>().Where(x => x is Button || x is TextField).ToList().Select(x => x.worldBound).Append(root.worldBound);
                return string.Join("\n", at.Select(r => $"{r.x:F0} {r.y:F0} {r.width:F0} {r.height:F0}"));
            }
            void Fits(string what)
            {
                var body = views.RootOfForTest(l.Window).Q<ScrollView>("mod-body-scroll");
                TestContext.Out.WriteLine($"{rooms} rooms, {kind}, {what}: {body.contentContainer.layout.height:F0} of {body.contentViewport.layout.height:F0}, window {body.parent.layout.height:F0}");
                Assert.That(body.contentContainer.layout.height, Is.LessThanOrEqualTo(body.contentViewport.layout.height + 0.5f), what);
                Assert.That(body.verticalScroller.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), what);
            }
            l.Open();
            l.Connect();
            l.Relay(FakeRelay.RoomList(Enumerable.Range(0, rooms).Select(i =>
                ("B" + (char)('B' + i / 20) + (char)('B' + i % 20) + "B", "Room " + i, (byte)(i % 2 == 0 ? 4 : 3), (byte)1, (byte)4, i == 0)).ToArray()));
            Draw();
            Draw(); // the long list is read over several frames
            if (rooms > 0) Assert.That(l.Item("rooms").Cards.Count, Is.EqualTo(rooms));
            l.Pick("mode", kind);
            Draw();
            Assert.That(l.Item("mode").Tabs.Single(x => x.Active).Id, Is.EqualTo(kind));
            Fits("no notice");
            string before = Places();
            l.Type("code", "B1");
            Draw();
            l.Click("Join");
            Draw();
            Fits("a bad code");
            Assert.That(Places(), Is.EqualTo(before), "nothing moves");
            var line = Line("A room code is four letters.").worldBound;
            var disconnect = views.RootOfForTest(l.Window).Query<Button>().Where(b => b.text == "Disconnect").First().worldBound;
            Assert.That(line.height, Is.GreaterThan(10f));
            Assert.That(line.yMin, Is.InRange(disconnect.yMax, disconnect.yMax + 12f), "under the link, at the top, where it is always in sight");
            foreach (ushort code in new ushort[] { 3, 4, 5, 9 })
            {
                l.Relay(FakeRelay.Error(code, "words"));
                Draw();
                Fits("error " + code);
                Assert.That(Places(), Is.EqualTo(before), "error " + code);
            }
            if (rooms == 0) return;
            l.Type("code", "BBCB");
            Draw();
            l.Click("Join");
            Draw();
            Assert.That(l.Item("notice").Text, Does.Contain("needs a later version"));
            Fits("a Co-op room's code");
            Assert.That(Places(), Is.EqualTo(before), "a Co-op room's code");
        }

        /// <summary>FFXU logs each field of a window that it does not know: the kinds of rooms had one (lane B621, the owner's log).</summary>
        [Test]
        public void TheWindowHasNoFieldThatFfxuDoesNotKnow()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(FakeRelay.RoomList(SomeRooms));
            foreach (string kind in new[] { "wander", "coop", "fiends" })
            {
                l.Pick("mode", kind);
                l.Frame(2);
                Assert.That(l.Item("mode").Tabs.Single(x => x.Active).Id, Is.EqualTo(kind));
                if (kind == "wander") continue;
                foreach (string turns in new[] { "turns", "own" })
                {
                    l.Pick("turns", turns);
                    l.Frame(2);
                    Assert.That(l.Item("turns").Tabs.Single(x => x.Active).Id, Is.EqualTo(turns));
                }
            }
            foreach (byte mode in new byte[] { 4, 1, 2 })
            {
                l.Relay(FakeRelay.RoomJoined("BCDF", "Besaid", mode, 8, 7, 9, "{}",
                    new[] { new FakeRelay.Member(7, "Yuna", 0xBA68C8FF), new FakeRelay.Member(9, "Tidus") }), FakeRelay.ReplayDone(0));
                l.Frame(2);
            }
            Assert.That(l.Services.Logs.Where(x => x.Contains("unknown field")), Is.Empty);
        }

        /// <summary>Lane B618: the avatars are three lines of buttons, whichever is picked, not connected and in a room; and with a
        /// full room of each kind the window shows all it has (review sizes: 1600 by 900 at 1280x720).</summary>
        [Test]
        public void TheAvatarsStayOnTheirThreeLines([Values("off", "wander", "coop", "fiends")] string where)
        {
            using var l = new Lobby(_dir);
            using var panel = new BattleMenuListFitTests.LayoutHost();
            var layer = new VisualElement();
            layer.style.width = 1600; layer.style.height = 900;
            panel.Root.Add(layer);
            var views = new ModWindows(l.Host);
            using var end = new Ending(views.Dispose);
            views.AttachForTest(layer);
            void Draw()
            {
                for (int i = 0; i < 4; i++)
                {
                    l.Frame();
                    views.TickAnchored(new FFXU.Api.Snapshot(), hidden: false, battle: false, gameMenu: false, now: l.Now / 1000, paused: false);
                    panel.LayoutAt(1600, 900, 1f);
                }
            }
            l.Open();
            if (where != "off")
            {
                l.Connect();
                byte mode = (byte)(where == "wander" ? 4 : where == "coop" ? 1 : 2);
                var all = Enumerable.Range(20, 6).Select(i => new FakeRelay.Member((uint)i, "Player " + i))
                    .Concat(new[] { new FakeRelay.Member(7, "Yuna", 0xBA68C8FF), new FakeRelay.Member(9, "Tidus") }).ToArray();
                l.Relay(FakeRelay.RoomJoined("BCDF", "Besaid", mode, 8, 7, 9, "{}", all), FakeRelay.ReplayDone(0));
            }
            Draw();
            string[] rows = { "avatar", "avatar_2", "avatar_3" };
            Assert.That(rows.Sum(r => l.Item(r).Tabs.Count), Is.EqualTo(16), "Auto, the ring, the seven, and seven of the story's people");
            foreach (string row in rows)
            {
                foreach (string id in l.Item(row).Tabs.Select(t => t.Id).ToArray())
                {
                    l.Pick(row, id);
                    Draw();
                    var root = views.RootOfForTest(l.Window);
                    foreach (string line in rows)
                    {
                        var labels = l.Item(line).Tabs.Select(t => t.Label).ToList();
                        var shown = root.Query<Button>().Where(b => labels.Contains(b.text)).ToList();
                        Assert.That(shown.Count, Is.EqualTo(labels.Count), line);
                        Assert.That(shown.Select(b => Mathf.Round(b.worldBound.yMin)).Distinct().Count(), Is.EqualTo(1), line + " wraps with " + id);
                        Assert.That(shown.Max(b => b.worldBound.xMax), Is.LessThanOrEqualTo(shown[0].parent.worldBound.xMax + 0.5f), line);
                    }
                    Assert.That(root.worldBound.yMax, Is.LessThanOrEqualTo(900f));
                }
            }
            var body = views.RootOfForTest(l.Window).Q<ScrollView>("mod-body-scroll");
            TestContext.Out.WriteLine($"{where}: {body.contentContainer.layout.height:F0} of {body.contentViewport.layout.height:F0}");
            Assert.That(body.contentContainer.layout.height, Is.LessThanOrEqualTo(body.contentViewport.layout.height + 0.5f), "nothing to scroll");
        }

        /// <summary>Every heading stands off what is above it, in all of the window's states (visual review 4).</summary>
        [Test]
        public void EveryHeadingHasTheSameSpaceAboveIt()
        {
            using var l = new Lobby(_dir);
            void Check(params string[] headings)
            {
                var items = l.Window.Items.Take(l.Window.Count).ToList();
                var at = Enumerable.Range(0, items.Count).Where(i => items[i].Kind == ModItemKind.Text && items[i].Bold).ToList();
                Assert.That(at.Select(i => items[i].Text), Is.EqualTo(headings));
                foreach (int i in at) Assert.That((items[i - 1].Kind, items[i - 1].Number), Is.EqualTo((ModItemKind.Space, 8.0)), items[i].Text);
            }
            l.Open();
            Check("Your name and colour", "Avatar");
            l.Connect();
            Check("Rooms", "Join by code", "Create a room");
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            Check("Besaid", "Avatar");
        }

        private sealed class Ending : IDisposable
        {
            private readonly Action _end;
            public Ending(Action end) => _end = end;
            public void Dispose() => _end();
        }

        /// <summary>On a real panel: what is in a field is bright, whoever put it there, and the hint of an empty one is dim
        /// (visual reviews 1 to 4).</summary>
        [Test]
        public void AFilledFieldNeverLooksLikeAHint()
        {
            using var l = new Lobby(_dir);
            using var panel = new BattleMenuListFitTests.LayoutHost();
            var layer = new VisualElement();
            layer.style.width = 1280; layer.style.height = 720;
            panel.Root.Add(layer);
            var views = new ModWindows(l.Host);
            using var end = new Ending(views.Dispose);
            views.AttachForTest(layer);
            void Draw(int frames = 3)
            {
                for (int i = 0; i < frames; i++)
                {
                    l.Frame();
                    views.TickAnchored(new FFXU.Api.Snapshot(), hidden: false, battle: false, gameMenu: false, now: l.Now / 1000, paused: false);
                    panel.LayoutAt(1280, 720, 1f);
                }
            }
            TextField Box(string id) => views.TextsForTest.BoxOf(l.Item(id).Input);
            // the look of a field: its text or hint as drawn, and how bright
            (string, bool) Look(string id)
            {
                var text = Box(id).Q<TextElement>();
                var hint = Box(id).textEdition.placeholder;
                return (Box(id).value.Length > 0 ? Box(id).value : hint, text.resolvedStyle.color.r > 0.9f);
            }
            l.Open();
            Draw();
            Assert.That(Look("name"), Is.EqualTo(("Player", true)), "the default name");
            l.Connect();
            l.Relay(FakeRelay.RoomList(SomeRooms));
            Draw();
            Assert.That(Look("code"), Is.EqualTo(("Four letters", false)));
            Assert.That(Look("password"), Is.EqualTo(("Password, if it has one", false)));
            l.Card("rooms", 2);
            Draw();
            Assert.That(Look("code"), Is.EqualTo(("BCDF", true)), "filled in by choosing a room");
            // typed by the player: the hint goes while the field has the keys, and neither they nor the caret move
            var at = Box("password").Q<TextElement>();
            using (var press = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = at.worldBound.center }))
            {
                press.target = at;
                at.SendEvent(press);
            }
            Draw(1);
            foreach (char c in "s3cret")
            {
                using (var key = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, character = c }))
                {
                    key.target = at;
                    at.SendEvent(key);
                }
                Draw(2);
                Assert.That(Box("password").cursorIndex, Is.EqualTo(Box("password").value.Length), "after " + c);
            }
            Assert.That(Look("password"), Is.EqualTo(("s3cret", true)));
            Assert.That((views.TextsForTest.Focused?.Id, Box("password").cursorIndex), Is.EqualTo(("password", 6)));
            l.Click("Join");
            Draw();
            Assert.That(Look("password"), Is.EqualTo(("Password, if it has one", false)), "emptied by the mod: the hint is back, dim");
            Assert.That(Look("code"), Is.EqualTo(("BCDF", true)));
            Box("code").value = "";
            Draw();
            Assert.That(Look("code"), Is.EqualTo(("Four letters", false)), "emptied by the player");
        }

        [Test]
        public void DesktopChannelsAreDroppedAndAWanderRoomsOfferIsTaken()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            l.Sent();
            // more than a frame takes, of every channel but FFXU's: a body that would not even decode is not looked into
            l.Dialer.Say(l.Link, Enumerable.Range(0, 510).Select(i => FakeRelay.Relayed(7, (byte)(i % 240), 0, (ulong)i, new byte[] { 1 }).Take(12).ToArray()).ToArray());
            // MemberUpdated behind them: it still arrives
            l.Dialer.Say(l.Link, FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Lulu")));
            l.Frame(16);
            Assert.That(l.Item("members").Cards[0].Title, Is.EqualTo("Lulu"));
            Assert.That(l.Sent(), Is.Empty);
            // HostPending 1 {left, 7 -> 9}, HostOffer 1.2: accepted, no context
            l.Relay(FakeRelay.FromHex("9b0000010000000207000000" + "09000000" + "88130000"), FakeRelay.FromHex("9c00000100000002008813000000000000"));
            Assert.That(l.Sent(), Is.EqualTo(new[] { "180000" + "01000000" + "0200" + "01" + "00" + "00000000" }));
        }

        /// <summary>An announce with <paramref name="count"/> features of <paramref name="length"/> letters.</summary>
        private static byte[] Features(int count, int length = 4)
        {
            var b = new List<byte> { 0x46, 0x46, 0x58, 0x55, 1, (byte)count };
            for (int i = 0; i < count; i++)
            {
                b.Add((byte)length); b.Add(0);
                b.AddRange(Enumerable.Repeat((byte)('a' + i % 26), length));
            }
            b.Add(0);
            return b.ToArray();
        }

        /// <summary>FFXU's own shared battles are played in Co-op and Fiend Master rooms: we stay, say what we can share, and the
        /// window says why no battle is shared yet (nobody's game has read its battle data in these tests).</summary>
        [TestCase(1, "Co-op")]
        [TestCase(2, "Fiend Master")]
        public void ARoomOfSharedBattlesIsJoinedAndAnnounced(byte mode, string name)
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Type("code", "GHJK");
            l.Click("Join");
            l.Sent();
            l.Relay(Joined(mode: mode), FakeRelay.Relayed(7, 0xF0, 1, 1, Features(0)), FakeRelay.ReplayDone(1));
            Assert.That(l.Sent(), Is.EqualTo(new[] { Announce }));
            l.Frame(30);
            Assert.That(l.Sent(), Is.Empty, "and nobody leaves: its member plays FFXU");
            Assert.That(l.Has("Row Mode " + name) && l.Has("Yuna's FFXU cannot share battles"), l.Text);
        }

        [TestCase(3, "Hunt")]
        [TestCase(9, "That mode")]
        public void ARoomThisVersionCannotPlayIsLeftAtOnceAndUnannounced(byte mode, string name)
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            // a code the list does not have: nothing says what it is before the join
            l.Type("code", "GHJK");
            l.Click("Join");
            l.Sent();
            // its member plays FFXU, but this version cannot play such a room with anybody
            l.Relay(Joined(mode: mode), FakeRelay.Relayed(7, 0xF0, 1, 1, Features(0)), FakeRelay.ReplayDone(1));
            Assert.That(l.Sent(), Is.EqualTo(new[] { "05" }), "LeaveRoom within the two frames, once, and no announce");
            l.Frame(30);
            Assert.That(l.Sent(), Is.Empty);
            l.Relay(FakeRelay.RoomLeft(0));
            Assert.That(l.Has(name + " needs a later version: only Wander, Co-op and Fiend Master rooms for now."), l.Text);
            // a Wander room whose host turns it into one, seen from inside
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            l.Frame(30);
            Assert.That(l.Sent(), Is.EqualTo(new[] { ListRooms, Announce }));
            l.Relay(FakeRelay.RoomUpdated(mode, "{}"));
            Assert.That(l.Sent(), Is.EqualTo(new[] { "05" }));
        }

        /// <summary>Uses up what the link may send in one second of its clock, which stands still here.</summary>
        private static void SpendTheRate(Lobby l)
        {
            var body = new byte[] { 0x02 };
            while (l.Link.Send(body) == null) { }
            Assert.That(l.Link.Send(body), Is.EqualTo("rate"));
            l.Sent();
        }

        [Test]
        public void ARefusedAnnounceGoesOutLater()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            SpendTheRate(l);
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            Assert.That(l.Sent(), Is.Empty);
            l.LinkMs += 1000;
            l.Frame(20);
            Assert.That(l.Sent(), Is.EqualTo(new[] { Announce }), "once");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ARefusedLeaveGoesOutLater(bool pressed)
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            SpendTheRate(l);
            if (pressed) { l.Click("Leave the room"); l.Click("Leave the room"); } else l.Relay(FakeRelay.RoomUpdated(3, "{}"));
            l.Frame(3);
            Assert.That(l.Sent(), Is.Empty);
            l.LinkMs += 1000;
            l.Frame(20);
            Assert.That(l.Sent(), Is.EqualTo(new[] { "05" }), "once");
            // the relay's own limit drops it unread
            l.Relay(FakeRelay.Error(9, "slow down"));
            Assert.That(l.Sent(), Is.EqualTo(new[] { "05" }));
            l.Relay(FakeRelay.Error(12, "words"));
            Assert.That(l.Sent(), Is.Empty);
            l.Click("Leave the room");
            Assert.That(l.Sent(), Is.EqualTo(new[] { "05" }), "the player may press again");
        }

        /// <summary>What one member, or the host, may send within the relay's limits must not stop the mod (review 1).</summary>
        [TestCase("255 features")]
        [TestCase("announces of 16 KiB")]
        [TestCase("announces of 64 KiB")]
        [TestCase("announces that do not read")]
        [TestCase("settings of 4 KiB")]
        [TestCase("relays of 16 KiB")]
        public void AFloodFromAMemberStaysUnderTheFreeSteps(string what)
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            string settings = "{\"x\":[" + string.Join(",", Enumerable.Repeat("1", 2000)) + "]}";
            byte[] One(int i) => what switch
            {
                "255 features" => FakeRelay.Relayed(7, 0xF0, 1, (ulong)i, Features(255)),
                "announces of 16 KiB" => FakeRelay.Relayed(7, 0xF0, 1, (ulong)i, new byte[16384]),
                "announces of 64 KiB" => FakeRelay.Relayed(7, 0xF0, 1, (ulong)i, new byte[65536 - 64]),
                "announces that do not read" => FakeRelay.Relayed(7, 0xF0, 1, (ulong)i, Features(17)),
                "settings of 4 KiB" => FakeRelay.RoomUpdated(4, settings),
                _ => FakeRelay.Relayed(7, 2, 0, (ulong)i, new byte[16300]),
            };
            int burst = what == "relays of 16 KiB" ? 64 : 8;
            l.MostSteps = 0;
            for (int round = 0; round < 10; round++)
            {
                l.Dialer.Say(l.Link, Enumerable.Range(0, burst).Select(One).ToArray());
                l.Frame(burst, 16); // the 64 make 1 MiB in a second: what the relay lets one member send
            }
            TestContext.Out.WriteLine(what + ": most " + l.MostSteps + " steps");
            Assert.That(l.MostSteps, Is.LessThan(ModBudget.FreeSteps), "a call under these is never stopped for its time");
            // and the mod still hears the room
            l.Relay(FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Lulu")));
            Assert.That(l.Item("members").Cards[0].Title, Is.EqualTo("Lulu"));
        }

        /// <summary>The pings of members 1 to `count`, as the relay sends them every 2 s.</summary>
        private static byte[] LinkTable(int count, int n) => FakeRelay.Body(0x94, w =>
        {
            w.Write((byte)count);
            for (uint id = 1; id <= count; id++) { w.Write(id); w.Write((ushort)(20 + n)); w.Write((ushort)1); w.Write((byte)0); }
        });

        /// <summary>Eight players at most, and eight who watch.</summary>
        private static FakeRelay.Member InRoom(uint id, string name) => new FakeRelay.Member(id, name + id, 0x4FC3F7FF, (byte)(id > 8 ? 1 : 0));

        /// <summary>
        /// The relay tells the pings every 2 s, and the link takes them while the game's main thread stands still: the first
        /// frames after a stall must not read them all (review 3). Only the newest counts.
        /// </summary>
        [Test]
        public void LinkTablesThatPiledUpInAStallDoNotStopTheMod([Values(8, 16)] int count, [Values(5, 15, 60)] int tables)
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect(8);
            l.Relay(FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 8, "{}", Enumerable.Range(1, count).Select(i => InRoom((uint)i, "Player number ")).ToArray()), FakeRelay.ReplayDone(0));
            l.Frame(8);
            l.MostSteps = 0;
            l.Dialer.Say(l.Link, Enumerable.Range(1, tables).Select(i => LinkTable(count, i)).ToArray());
            l.Frame(60, 16);
            TestContext.Out.WriteLine($"stall, room of {count}, {tables} LinkTables: most {l.MostSteps} steps");
            Assert.That(l.MostSteps, Is.LessThan(MostInAFlood));
            l.Frame(5);
            Assert.That(l.Item("members").Cards.Select(c => c.Chips.Last().Text), Is.All.EqualTo(20 + tables + " ms"));
        }

        /// <summary>What a flood may take of the steps a call is never stopped under: a tenth stays for what no test thought of.</summary>
        private const long MostInAFlood = ModBudget.FreeSteps * 9 / 10;

        private static readonly string[] SenderFloods =
        {
            "SetState", "SetState and relays of 3 KiB", "SetState and UpdateRoom", "7 SetState an UpdateRoom", "UpdateRoom",
            "leaving and joining", "links that go and come", "relays of 45 KiB", "relays of 14 KiB", "small relays and one of 64 KiB",
        };

        /// <summary>
        /// One member (or the host) sends all the relay lets it: 300 messages and 1 MiB a second, with 2 s of burst, while
        /// the others send their poses. With the window open, a frame never takes the steps a call may be stopped after, and what waits in the
        /// link does not grow, so that the link never closes with "inbox full" (review 2). 30 fps is FFXU's default for a
        /// window without the focus, 10 fps a minimized one.
        /// </summary>
        [Test, Pairwise]
        public void OneSenderAtTheRelaysLimitsNeitherStopsTheModNorClosesTheLink(
            [ValueSource(nameof(SenderFloods))] string what, [Values(10, 30)] int fps, [Values(8, 16)] int count)
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect(8);
            var members = Enumerable.Range(1, count).Select(i => InRoom((uint)i, "Player number ")).ToArray();
            l.Relay(FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 8, "{}", members), FakeRelay.ReplayDone(0));
            string settings = "{\"x\":\"" + new string('x', 4000) + "\"}";
            byte[] State(int i) => FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Player number 7") { Ready = (byte)(i % 2) });
            byte[] Of(int i, int bytes) => FakeRelay.Relayed(7, 1, 0, (ulong)i, new byte[bytes]);
            byte[] One(int i) => what switch
            {
                "SetState" => State(i),
                "SetState and relays of 3 KiB" => i % 2 == 0 ? State(i) : Of(i, 3072),
                "SetState and UpdateRoom" => i % 2 == 0 ? State(i) : FakeRelay.RoomUpdated(4, settings),
                "7 SetState an UpdateRoom" => i % 8 != 0 ? State(i) : FakeRelay.RoomUpdated(4, settings),
                "UpdateRoom" => FakeRelay.RoomUpdated(4, settings),
                "leaving and joining" => (i % 3) switch
                {
                    0 => FakeRelay.MemberLeft(7, 0),
                    1 => FakeRelay.MemberJoined(members[6]),
                    _ => FakeRelay.Relayed(7, 0xF0, 1, (ulong)i, Features(16)),
                },
                "links that go and come" => FakeRelay.Body(0x93, w => { w.Write(7u); w.Write((byte)(i % 2 * 3)); w.Write(0u); }),
                "relays of 45 KiB" => Of(i, 45 * 1024),
                "relays of 14 KiB" => Of(i, 14570), // the size that fits worst into a frame's bytes
                _ => i % 40 == 0 ? Of(i, 65000) : i % 2 == 0 ? State(i) : Of(i, 2700),
            };
            double messages = 600, bytes = 2 << 20, poses = 0, tables = 0;
            int next = 0, early = 0;
            byte[] waiting = One(0);
            l.MostSteps = 0;
            for (int frame = 0; frame < 15 * fps; frame++)
            {
                while (messages >= 1 && bytes >= waiting.Length)
                {
                    messages--;
                    bytes -= waiting.Length;
                    l.Dialer.Say(l.Link, waiting);
                    waiting = One(++next);
                }
                messages = Math.Min(600, messages + 300.0 / fps);
                bytes = Math.Min(2 << 20, bytes + (double)(1 << 20) / fps);
                // and the others walk about: 20 poses a second each
                for (poses += 120.0 / fps; poses >= 1; poses--) l.Dialer.Say(l.Link, FakeRelay.Relayed(1 + (uint)poses % 6, 1, 0, 1, new byte[60]));
                for (tables += 0.5 / fps; tables >= 1; tables--) l.Dialer.Say(l.Link, LinkTable(count, frame));
                l.Frame(1, 1000.0 / fps);
                Assert.That(l.Links.Count == 1 && !l.Link.Over, Is.True, "frame " + frame + ": the link closed\n" + l.Said);
                if (frame == 5 * fps) early = l.Link.Stats().Waiting;
            }
            int late = l.Link.Stats().Waiting;
            TestContext.Out.WriteLine($"{what}, {fps} fps, room of {count}: {next} messages, most {l.MostSteps} steps, waiting {early} after 5 s, {late} after 15 s");
            Assert.That(l.MostSteps, Is.LessThan(MostInAFlood), "a call under the free steps is never stopped for its time");
            Assert.That(late, Is.LessThanOrEqualTo(Math.Max(early, 45)), "what waits grows until the link closes");
            // the flood over, the room is right
            l.Frame(40, 100);
            l.Relay(FakeRelay.MemberLeft(7, 0), FakeRelay.MemberJoined(new FakeRelay.Member(7, "Lulu")), FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Lulu", 0x4DB6ACFF)));
            Assert.That(l.Item("members").Cards.Select(c => c.Title), Does.Contain("Lulu").And.Not.Contain("Player number 7"));
            Assert.That(l.Item("members").Cards.Count, Is.EqualTo(count));
        }

        /// <summary>
        /// All of a room at once, of every kind that is read and as large as it gets: the link may well close (they send more than
        /// a slow frame rate can take), but no frame takes the steps the mod may be stopped after.
        /// </summary>
        [Test, Pairwise]
        public void AWholeRoomFloodingNeverStopsTheMod([Values(0, 1, 3, 9)] int settingsBetween, [Values(8, 16)] int count, [Values(0, 7)] int tablesBetween)
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect(8);
            FakeRelay.Member Of(uint id, int i) => new FakeRelay.Member(id, new string('ú', 23) + id, 0x4FC3F7FF, (byte)(id > 8 ? 1 : 0)) { Ready = (byte)(i % 2) };
            l.Relay(FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 8, "{}", Enumerable.Range(1, count).Select(i => Of((uint)i, 0)).ToArray()), FakeRelay.ReplayDone(0));
            string settings = "{\"x\":\"" + new string('x', 4080) + "\"}";
            int next = 0, n = 0;
            byte[] One()
            {
                next++;
                if (tablesBetween > 0 && next % (tablesBetween + 1) == 0) return LinkTable(count, next % 1000);
                if (settingsBetween > 0 && next % (settingsBetween + 1) != 0) return FakeRelay.RoomUpdated(4, settings);
                n++;
                uint id = (uint)(1 + n / 5 % (count - 1));
                if (id >= 8) id++; // not this player
                return (n % 5) switch
                {
                    0 => FakeRelay.MemberLeft(id, 0),
                    1 => FakeRelay.MemberJoined(Of(id, n)),
                    2 => FakeRelay.Relayed(id, 0xF0, 1, (ulong)n, Features(16, 26)),
                    3 => FakeRelay.MemberUpdated(Of(id, n)),
                    _ => FakeRelay.Body(0x93, w => { w.Write(id); w.Write((byte)(n % 4)); w.Write(0u); }),
                };
            }
            l.MostSteps = 0;
            for (int frame = 0; frame < 150; frame++)
            {
                while (l.Link.Stats().Waiting < 200) l.Dialer.Say(l.Link, One());
                l.Frame(1, 100);
            }
            TestContext.Out.WriteLine($"whole room, of {count}, {settingsBetween} settings and {tablesBetween} between LinkTables, 10 fps: {next} messages, most {l.MostSteps} steps");
            Assert.That(l.MostSteps, Is.LessThan(MostInAFlood));
        }

        /// <summary>
        /// The link's inbox always full of a random mix, the worst of 1,231 tried in review 3's harness: everyone comes and
        /// goes, with updates, announces, settings and LinkTables between. (The mix is the seed's, the steps are counted.)
        /// </summary>
        [TestCase(987)]
        [TestCase(498)]
        [TestCase(266)]
        [TestCase(1056)]
        [TestCase(1094)]
        public void ARandomMixNeverStopsTheMod(int seed)
        {
            var random = new System.Random(seed);
            int count = seed % 3 == 0 ? 8 : 16;
            string name = new string('ú', random.Next(2) == 0 ? 5 : 23), settings = "{\"x\":\"" + new string('x', 4080) + "\"}";
            int[] weights = Enumerable.Range(0, 7).Select(_ => random.Next(3) == 0 ? 0 : random.Next(1, 10)).ToArray();
            int run = random.Next(1, 6);
            double ms = random.Next(2) == 0 ? 100 : 250;
            var announce = random.Next(3) == 0 ? Features(0) : Features(16, 26);
            FakeRelay.Member Of(uint id, int i) => new FakeRelay.Member(id, name + id, 0x4FC3F7FF, (byte)(id > 8 ? 1 : 0)) { Ready = (byte)(i % 2) };
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect(8);
            l.Relay(FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 8, "{}", Enumerable.Range(1, count).Select(i => Of((uint)i, 0)).ToArray()), FakeRelay.ReplayDone(0));
            l.Frame(6);
            var inside = new HashSet<uint>(Enumerable.Range(1, count).Select(i => (uint)i));
            int n = 0;
            byte[] One()
            {
                n++;
                uint id = (uint)(1 + n / run % (count - 1));
                if (id >= 8) id++; // not this player
                int at = random.Next(weights.Sum()), kind = 0;
                while (at >= weights[kind]) at -= weights[kind++];
                switch (kind)
                {
                    case 0:
                        if (inside.Remove(id)) return FakeRelay.MemberLeft(id, 0);
                        inside.Add(id);
                        return FakeRelay.MemberJoined(Of(id, n));
                    case 1: return FakeRelay.Relayed(id, 0xF0, 1, (ulong)n, announce);
                    case 2: return FakeRelay.MemberUpdated(Of(id, n));
                    case 3: return FakeRelay.Body(0x93, w => { w.Write(id); w.Write((byte)(n % 4)); w.Write(0u); });
                    case 4: return FakeRelay.RoomUpdated(4, settings);
                    case 5: return FakeRelay.Relayed(id, 1, 0, (ulong)n, new byte[80]);
                    default: return LinkTable(count, n % 1000);
                }
            }
            l.MostSteps = 0;
            for (int frame = 0; frame < 150; frame++)
            {
                while (l.Link.Stats().Waiting < 200) l.Dialer.Say(l.Link, One());
                l.Frame(1, ms);
            }
            TestContext.Out.WriteLine($"mix {seed}, room of {count}, {string.Join("/", weights)}: most {l.MostSteps} steps");
            Assert.That(l.MostSteps, Is.LessThan(MostInAFlood));
        }

        [Test]
        public void OfAMembersQueuedMessagesOnlyWhatStillCountsIsRead()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            FakeRelay.Member Yuna(string name, byte ready = 0) => new FakeRelay.Member(7, name) { Ready = ready };
            byte[] Heard = FakeRelay.Relayed(7, 0xF0, 1, 1, Features(0));
            // (a window is drawn once a second only while there is much to read)
            string[] Cards() { l.Frame(5); return l.Item("members").Cards.Select(Lobby.Show).ToArray(); }
            // all in one frame: the newest update counts, and an announce outlives it
            l.Relay(Joined(), Heard, FakeRelay.ReplayDone(1), FakeRelay.MemberUpdated(Yuna("A")), FakeRelay.MemberUpdated(new FakeRelay.Member(9, "Me")), FakeRelay.MemberUpdated(Yuna("B")));
            Assert.That(Cards(), Is.EqualTo(new[] { "1|B|host|Unknown|FFXU|", "2|Me|||FFXU,you|" }));
            // out and in: the update from before it is not the new stay's, and nor is the announce
            l.Relay(FakeRelay.MemberUpdated(Yuna("C")), FakeRelay.MemberLeft(7, 0), FakeRelay.MemberJoined(Yuna("D")));
            Assert.That(Cards(), Is.EqualTo(new[] { "1|Me|||FFXU,you|", "2|D|host|Unknown||" }));
            // out, in, out: gone; in, out, in: there, once, with the last stay's announce
            l.Relay(FakeRelay.MemberLeft(7, 0), FakeRelay.MemberJoined(Yuna("E")), Heard, FakeRelay.MemberLeft(7, 0));
            Assert.That(Cards(), Is.EqualTo(new[] { "1|Me|||FFXU,you|" }));
            l.Relay(FakeRelay.MemberJoined(Yuna("F")), FakeRelay.MemberLeft(7, 0), FakeRelay.MemberJoined(Yuna("G")), Heard, FakeRelay.MemberUpdated(Yuna("H")));
            Assert.That(Cards(), Is.EqualTo(new[] { "1|Me|||FFXU,you|", "2|H|host|Unknown|FFXU|" }));
            // an update waits, the member is told of anew, and is updated: the last word counts
            l.Relay(FakeRelay.MemberUpdated(Yuna("old")), FakeRelay.MemberJoined(Yuna("newer")), FakeRelay.MemberUpdated(Yuna("newest")));
            Assert.That(Cards()[1], Is.EqualTo("2|newest|host|Unknown|FFXU|"));
            // another room in the same frame: the old one's updates do not reach into it, nor its into the old
            l.Relay(FakeRelay.MemberUpdated(Yuna("I")), FakeRelay.RoomUpdated(4, "{}"), FakeRelay.RoomLeft(0), Joined(), FakeRelay.ReplayDone(0), FakeRelay.MemberUpdated(Yuna("J")), FakeRelay.RoomUpdated(4, "{}"));
            Assert.That(Cards(), Is.EqualTo(new[] { "1|J|host|Unknown||", "2|Tidus|||FFXU,you|" }));
        }

        [Test]
        public void BodiesCutShortAnywhereAreSkippedAndTheModRunsOn()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            var whole = new[]
            {
                FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Yuna")), FakeRelay.MemberJoined(new FakeRelay.Member(7, "Yuna")), FakeRelay.MemberLeft(7, 0),
                FakeRelay.Body(0x93, w => { w.Write(7u); w.Write((byte)1); w.Write(0u); }), FakeRelay.Relayed(7, 0xF0, 1, 1, Features(0)), FakeRelay.RoomUpdated(4, "{}"),
            };
            foreach (var body in whole)
                for (int n = 1; n < Math.Min(body.Length, 12); n++) l.Dialer.Say(l.Link, body.Take(n).ToArray());
            l.Frame(30);
            Assert.That(l.Item("members").Cards.Select(c => c.Title), Is.EqualTo(new[] { "Yuna", "Tidus" }));
        }

        [Test]
        public void AnAnnounceTheRelayDroppedGoesOutAgain()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            Assert.That(l.Sent(), Does.Contain(Announce));
            // Error 9: a message of ours was dropped unread, and only the announce can have been it
            l.Relay(FakeRelay.Error(9, "slow down"));
            Assert.That(l.Sent(), Is.Empty, "not at once: the relay has just said it is too much");
            Assert.That(l.Has("Too fast"), Is.False, "the player did nothing");
            l.Frame(8);
            Assert.That(l.Sent(), Is.EqualTo(new[] { Announce }), "again, once");
            l.Frame(40);
            Assert.That(l.Sent(), Is.Empty);
            // long after the announce an Error 9 is about something else
            l.Relay(FakeRelay.Error(9, "slow down"));
            l.Frame(20);
            Assert.That(l.Sent(), Is.Empty);
            Assert.That(l.Has("Too fast for the relay"), l.Text);
        }

        [Test]
        public void AMembersAnnounceIsReadOnceAStay()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            for (int i = 0; i < 40; i++) l.Dialer.Say(l.Link, FakeRelay.Relayed(7, 0xF0, 1, (ulong)i, Features(0)));
            l.Frame(3);
            int Lines() => l.Services.Logs.Count(x => x.Contains("plays FFXU"));
            Assert.That(Lines(), Is.EqualTo(1));
            // out and in again, all in one frame: the new stay's announce counts
            l.Relay(FakeRelay.MemberLeft(7, 0), FakeRelay.MemberJoined(new FakeRelay.Member(7, "Yuna")), FakeRelay.Relayed(7, 0xF0, 1, 99, Features(16)));
            Assert.That(Lines(), Is.EqualTo(2));
            Assert.That(l.Item("members").Cards.Select(Lobby.Show), Does.Contain("2|Yuna|host|Unknown|FFXU|"));
        }

        [Test]
        public void ANewSessionHasNoRoom()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            l.Sent();
            l.Dialer.Last.Events.Lost(l.Dialer.Last, "cut");
            l.Link.Pump();
            l.Frame();
            Assert.That(l.Has("Connection lost, trying again...") && l.Has("Row Code BCDF") && l.Item("notice").Text == "Disconnect to stop trying.", l.Text);
            l.Dialer.Last.Events.Opened(l.Dialer.Last);
            l.Link.Pump();
            l.Dialer.Say(l.Link, new byte[] { NetType.ResumeFailed, 2 });
            l.Dialer.Say(l.Link, ModNetSessionTests.Welcome(21));
            l.Frame(2);
            Assert.That(l.Has("Join by code") && l.Has("the room with it"), l.Text);
            Assert.That(l.Sent(), Does.Contain(ListRooms));
        }

        [Test]
        public void ARelayThatGoesAwayIsNotARoomThatWasClosed()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(FakeRelay.RoomList(SomeRooms));
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            // a relay that is stopped closes its rooms, then its connections
            l.Dialer.Say(l.Link, FakeRelay.RoomLeft(4));
            l.Dialer.Last.Events.Lost(l.Dialer.Last, "cut");
            l.Link.Pump();
            l.Frame(3);
            Assert.That(l.Item("notice").Text, Is.EqualTo("You are out of Besaid. Disconnect to stop trying."), "what comes of it: the Link row says the rest");
            foreach (string gone in new[] { "Refresh", "Button Join", "Create", "Join by code" }) Assert.That(l.Has(gone), Is.False, gone + " cannot work now");
            Assert.That(l.Has("Button Disconnect"), l.Text);
            // back in a new session: the old list is not shown again
            l.Dialer.Last.Events.Opened(l.Dialer.Last);
            l.Link.Pump();
            l.Dialer.Say(l.Link, new byte[] { NetType.ResumeFailed, 2 });
            l.Dialer.Say(l.Link, ModNetSessionTests.Welcome(21));
            l.Frame(2);
            Assert.That(l.Has("Button Refresh") && l.Has("No open rooms.") && !l.Has("econnecting") && !l.Has("Besaid"), l.Text);
        }

        /// <summary>The room is named only when it went with the relay: closed, and within a second of the link (visual review 3).</summary>
        [TestCase((byte)4, 250, true)]
        [TestCase((byte)4, 1500, false)]
        [TestCase((byte)2, 250, false)]
        [TestCase((byte)0, 250, false)]
        public void OnlyARoomThatWentWithTheRelayIsNamed(byte reason, int msBetween, bool named)
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Relay(Joined(), FakeRelay.ReplayDone(0));
            if (reason == 0) l.Click("Leave the room");
            // the room's end is read a frame or more before the link's is known, as in a player's log
            l.Dialer.Say(l.Link, FakeRelay.RoomLeft(reason));
            l.Frame(1, 16);
            l.Frame(1, msBetween);
            l.Dialer.Last.Events.Lost(l.Dialer.Last, "cut");
            l.Link.Pump();
            l.Frame(3);
            Assert.That(l.Item("notice").Text, Is.EqualTo((named ? "You are out of Besaid. " : "") + "Disconnect to stop trying."));
            Assert.That(l.Has("Row Link Connection lost, trying again..."), l.Text);
        }

        [Test]
        public void AJoinLostWithItsSessionSaysSo()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            l.Type("code", "BCDF");
            l.Click("Join");
            l.Frame();
            Assert.That(l.Has("Joining BCDF..."), l.Text);
            l.Dialer.Last.Events.Lost(l.Dialer.Last, "cut");
            l.Link.Pump();
            l.Frame();
            l.Dialer.Last.Events.Opened(l.Dialer.Last);
            l.Link.Pump();
            l.Dialer.Say(l.Link, new byte[] { NetType.ResumeFailed, 2 });
            l.Dialer.Say(l.Link, ModNetSessionTests.Welcome(21));
            l.Frame(2);
            Assert.That(l.Has("The connection was lost: try again.") && !l.Has("Joining"), l.Text);
            l.Sent();
            l.Click("Join");
            Assert.That(l.Sent(), Has.Length.EqualTo(1));
        }

        [Test]
        public void ARoomListNeedsNoCoroutine()
        {
            // MoonSharp gives each one 2 MiB of stacks: a hitch in the frame the list comes (review 1)
            string main = File.ReadAllText(Path.Combine(Bundled, Id, "main.lua"));
            Assert.That(main, Does.Not.Contain("ffxu.task(").And.Not.Contain("coroutine"));
        }

        [Test]
        public void AFullRoomAndALongListStayFarUnderTheFramesBudget()
        {
            using var l = new Lobby(_dir);
            l.Open();
            l.Connect();
            var clock = new System.Diagnostics.Stopwatch();
            long most = 0;
            var times = new List<double>();
            void Run(string what, int n)
            {
                most = 0; times.Clear();
                for (int i = 0; i < n; i++)
                {
                    l.Now += 16;
                    l.Host.PollNet();
                    clock.Restart();
                    long steps = ModFrames.Fire(l.Host, l.Mod);
                    double ms = clock.Elapsed.TotalMilliseconds;
                    most = Math.Max(most, steps);
                    times.Add(ms);
                    l.Host.ResumeTasks();
                    Assert.That(l.Mod.Running, Is.True, l.Mod.Error);
                    if (i % 4 == 0 && what == "room")
                        for (uint id = 1; id <= 8; id++) l.Dialer.Say(l.Link, FakeRelay.Relayed(id, 1, 0, 1, new byte[80]));
                    if (i % 125 == 0 && what == "room")
                        l.Dialer.Say(l.Link, FakeRelay.Body(0x94, w => { w.Write((byte)8); for (uint id = 1; id <= 8; id++) { w.Write(id); w.Write((ushort)(20 + i)); w.Write((ushort)1); w.Write((byte)0); } }));
                }
                int over = times.Count(x => x > 1), at = times.IndexOf(times.Max());
                double mean = times.Average(), worst = times[at];
                times.Sort();
                TestContext.Out.WriteLine($"{what}: most {most} steps, mean {mean:0.000} ms, p99 {times[times.Count * 99 / 100]:0.000} ms, worst {worst:0.000} ms (frame {at}), {over} over 1 ms, {times.Count} frames");
                Assert.That(most, Is.LessThan(ModBudget.FreeSteps / 2), what + ": steps, a count, not a time");
            }
            l.Dialer.Say(l.Link, FakeRelay.RoomList(Enumerable.Range(0, 300).Select(i => ("BCDF", "Room number " + i, (byte)(1 + i % 4), (byte)1, (byte)8, i % 2 == 0)).ToArray()));
            Run("list", 200);
            l.Frame();
            Assert.That(l.Item("rooms").Cards.Count, Is.EqualTo(64));
            Assert.That(l.Has("and 236 more"), l.Text);
            l.Relay(FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 1, 8, "{}", Enumerable.Range(1, 8).Select(i => new FakeRelay.Member((uint)i, "Player " + i)).ToArray()), FakeRelay.ReplayDone(0));
            Run("room", 1000);
            Assert.That(l.Item("members").Cards.Count, Is.EqualTo(8));
        }

        /// <summary>Two players with the mod in a room of the real relay (tools/tests/net_relay_tests.sh; skipped without it).</summary>
        [TestCase("tcp")]
        [TestCase("ws")]
        public void TestRelayBringsTwoLobbiesTogether(string scheme)
        {
            var address = ModNetTestRelay.Address(scheme);
            string relay = scheme == "tcp" ? "tcp://127.0.0.1:" + address.Port : "ws://127.0.0.1:" + address.Port + "/ffxmp";
            using var yuna = new Lobby(Path.Combine(_dir, "yuna"), relay);
            using var tidus = new Lobby(Path.Combine(_dir, "tidus"), relay);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            void Until(string what, Func<bool> done)
            {
                clock.Restart();
                while (!done())
                {
                    if (clock.ElapsedMilliseconds > ModNetTestRelay.LimitMs) Assert.Fail($"{what}: Yuna's\n{yuna.Text}\n{yuna.Said}\nTidus's\n{tidus.Text}\n{tidus.Said}");
                    yuna.Frame();
                    tidus.Frame();
                    System.Threading.Thread.Sleep(5);
                }
            }
            string Members(Lobby l) => l.Window.Items.Take(l.Window.Count).Any(x => x.Id == "members")
                ? string.Join(" ", l.Item("members").Cards.Select(c => c.Title.Split('#')[0] + (c.Mark == "host" ? "*" : "") + (c.Chips.Any(x => x.Text == "FFXU") ? "+" : ""))) : "";
            foreach (var (l, name) in new[] { (yuna, "Yuna"), (tidus, "Tidus") })
            {
                l.Open();
                l.Type("name", name);
                l.Click("Connect");
            }
            Until("connect", () => yuna.Has("Row Link Connected") && tidus.Has("Row Link Connected"));
            yuna.Type("room_name", "Besaid " + scheme);
            yuna.Type("room_password", "aurochs");
            yuna.Click("Create");
            Until("create", () => Members(yuna) == "Yuna*+");
            tidus.Click("Refresh");
            int Row() => tidus.Item("rooms").Cards.FindIndex(c => c.Title == "Besaid " + scheme) + 1;
            Until("list", () => tidus.Window.Items.Take(tidus.Window.Count).Any(x => x.Id == "rooms") && Row() > 0);
            tidus.Card("rooms", Row());
            tidus.Type("password", "wrong");
            tidus.Click("Join");
            Until("a wrong password", () => tidus.Has("Wrong password."));
            tidus.Type("password", "aurochs");
            tidus.Click("Join");
            Until("join", () => Members(tidus) == "Yuna*+ Tidus+" && Members(yuna) == "Yuna*+ Tidus+");
            yuna.Click("Leave the room");
            // the relay offers the room to Tidus, who declines; it settles without him being asked again
            Until("leave", () => yuna.Has("Join by code") && Members(tidus).StartsWith("Tidus"));
            tidus.Click("Leave the room");
            Until("the last leaves", () => tidus.Has("Join by code"));
            Assert.That(tidus.Said + yuna.Said, Does.Not.Contain("does not read").And.Not.Contain("aurochs").And.Not.Contain("127.0.0.1"));
        }

        [Test]
        public void ARoomListIsReadInSlicesAndNeverPastItsEnd()
        {
            var lua = Libraries("proto = require('lib.proto')");
            var list = FakeRelay.RoomList(SomeRooms);
            lua.DoString("function read(max, n) local l, why = proto.rooms(list, max) if not l then return why end " +
                "local turns = 0 while true do turns = turns + 1 local done, bad = l:read(n) if done == nil then return bad end " +
                "if done then return #l.rooms .. ' of ' .. l.total .. ' in ' .. turns .. ' ' .. l.rooms[#l.rooms].code end end end");
            lua.Globals["list"] = FakeRelay.Text(list);
            Assert.That(Lua(lua, "read(3, 2)"), Is.EqualTo("3 of 4 in 2 LMNP"));
            Assert.That(Lua(lua, "read(64, 4)"), Is.EqualTo("4 of 4 in 1 QRST"));
            for (int cut = 0; cut < list.Length; cut++)
            {
                lua.Globals["list"] = FakeRelay.Text(list.Take(cut).ToArray());
                Assert.That(Lua(lua, "read(64, 1)"), Does.Contain("cut short").Or.Contain("no room list"), "cut at " + cut);
            }
        }
    }
}
