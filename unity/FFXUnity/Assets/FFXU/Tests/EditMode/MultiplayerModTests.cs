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
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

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
            Assert.That(manifest.Cheats, Is.False);
            Assert.That(manifest.Api, Is.InRange(56, ModManifest.CurrentApi));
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
            string folder = Path.Combine(_dir, "mods", Id);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)));
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName));
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(services ?? new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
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
            string Value(string key) => Lua(lua, "room.settings.values." + key);
            // no JSON, a list, wrong types and values out of range all give the defaults
            foreach (string bad in new[] { "", "not json", "[1,2]", "7", "{\"max_fiends\":\"9\",\"follow_host\":0,\"turn_timeout_s\":4}", "{\"max_fiends\":13,\"turn_timeout_s\":601}" })
            {
                Feed(lua, Joined(settings: bad));
                Assert.That((Value("max_fiends"), Value("follow_host"), Value("turn_timeout_s"), Value("guest_encounters_off"), Value("take_turns"), Value("rally_call"), Value("fiend_master")),
                    Is.EqualTo(("4", "true", "45", "true", "false", "true", "0")), bad);
            }
            Feed(lua, Joined(settings: "{\"max_fiends\":12,\"turn_timeout_s\":0,\"rally_call\":null,\"minimap_prey\":true,\"Zukunft\":{\"é\":[1,[]]},\"none\":[]}"));
            Assert.That((Value("max_fiends"), Value("turn_timeout_s"), Value("rally_call"), Value("minimap_prey")), Is.EqualTo(("12", "0", "true", "true")));
            string sent = lua.DoString("return ffxu.bytes.from_utf8(assert(Room.write_settings(room.settings, { max_fiends = 6 }, to_json)))").String;
            var json = JObject.Parse(sent);
            Assert.That((int)json["max_fiends"], Is.EqualTo(6));
            Assert.That((bool)json["minimap_prey"], Is.True);
            Assert.That(json["none"].ToString(), Is.EqualTo("[]"), "an empty list stays a list");
            Assert.That((int)json["Zukunft"]["é"][0], Is.EqualTo(1), sent);
            Assert.That(json["follow_host"], Is.Null, "a default nobody wrote is not written");
            // ffxu.json reads a null in a list as a gap, which it will not write: refused, never sent as something else
            Feed(lua, Joined(settings: "{\"Zukunft\":[1,null,2]}"));
            Assert.That(Lua(lua, "Room.write_settings(room.settings, {}, to_json)"), Is.EqualTo("nil"));
            Assert.That(Lua(lua, "select(2, Room.write_settings(room.settings, {}, to_json))"), Does.Contain("without a gap"));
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

        // ---- lib/ffxu_announce.lua: channel 0xF0, and the wait for it, with the test's own clock ------------------------

        private const string WithAnnounce = FakeLink + @"
Announce = require('lib.ffxu_announce')
left = {}
announce = Announce.new(room, send, function() return now end, function(why) left[#left + 1] = why end)
function hear(id, payload) return announce:heard(room.members[id], payload) end
";
        private static string[] Left(Script lua) =>
            lua.DoString("return take(left)").String.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);

        private static void Tick(Script lua, long now) => lua.DoString("now = " + now + " announce:tick()");

        [Test]
        public void TheAnnounceIsOneStickyRelayToTheOthers()
        {
            var lua = Libraries(WithAnnounce);
            lua.DoString("announce:say()");
            Assert.That(Sent(lua), Is.Empty, "not in a room");
            Feed(lua, Joined());
            lua.DoString("announce:say()");
            // Relay, channel 0xF0, to the others, sticky; "FFXU", version 1, no features, no data hash
            Assert.That(Sent(lua), Is.EqualTo(new[] { "06" + "f0" + "00000000" + "01" + "07000000" + "46465855" + "01" + "00" + "00" }));
        }

        [Test]
        public void AnAnnounceMarksItsMemberAndALaterVersionIsRead()
        {
            var lua = Libraries(WithAnnounce);
            Feed(lua, Joined());
            foreach (string bad in new[] { "''", "'FFX'", "'FFXU'", "'XFFU\\1\\0\\0'", "'FFXU\\0\\0\\0'", "'FFXU\\1\\1\\0'", "'FFXU\\1\\1\\1\\0\\255\\0'", "'FFXU\\1\\0\\4abc'", "'FFXU\\1\\255\\0\\0'" })
                Assert.That(Lua(lua, "hear(7, " + bad + ") or room.members[7].ffxu ~= nil"), Is.EqualTo("false"), bad);
            Assert.That(Lua(lua, "hear(7, Announce.encode({ 'coop', 'jagd-ü' }, '\\0\\255') .. 'more')"), Is.EqualTo("true"));
            Assert.That(Lua(lua, "room.members[7].ffxu.version .. tostring(room.members[7].ffxu.features['jagd-ü']) .. #room.members[7].ffxu.data_hash"), Is.EqualTo("1true2"));
            Assert.That(Lua(lua, "room.members[9].ffxu"), Is.EqualTo("nil"));
            Feed(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(7, "Yuna")));
            Assert.That(Lua(lua, "room.members[7].ffxu ~= nil"), Is.EqualTo("true"), "an update keeps the mark");
        }

        [Test]
        public void ABattleRoomIsLeftAfterFiveSecondsWithoutAnAnnounce()
        {
            var lua = Libraries(WithAnnounce);
            Feed(lua, FakeRelay.RoomJoined("BCDF", "", 1, 4, 7, 9, "", new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(8, "Rikku"), new FakeRelay.Member(9, "Tidus")));
            lua.DoString("now = 1000 announce:expect() hear(7, Announce.encode({}, ''))");
            // who joins later does not hold up this wait: the host's client judges them
            Feed(lua, FakeRelay.MemberJoined(new FakeRelay.Member(12, "Lulu")));
            Tick(lua, 5999);
            Assert.That(Left(lua), Is.Empty);
            Tick(lua, 6000);
            Assert.That(Left(lua), Is.EqualTo(new[] { "Rikku does not play FFXU: shared battles need FFXU on every side for now." }));
            Tick(lua, 60000);
            Assert.That(Left(lua), Is.Empty, "once");
        }

        [Test]
        public void TheWaitEndsWhenAllHaveAnnouncedOrGone()
        {
            var lua = Libraries(WithAnnounce);
            Feed(lua, Joined(mode: 2));
            lua.DoString("announce:expect() hear(7, Announce.encode({}, ''))");
            Tick(lua, 9000);
            Assert.That(Left(lua), Is.Empty);
            Feed(lua, Joined(mode: 3));
            lua.DoString("announce:expect()");
            Feed(lua, FakeRelay.MemberLeft(7, 0));
            Tick(lua, 99000);
            Assert.That(Left(lua), Is.Empty, "who left keeps nobody waiting");
            Feed(lua, Joined(mode: 1));
            lua.DoString("announce:expect() announce:reset()");
            Tick(lua, 200000);
            Assert.That(Left(lua), Is.Empty);
        }

        [Test]
        public void AWanderRoomIsAnyonesAndNobodyIsWaitedFor()
        {
            var lua = Libraries(WithAnnounce);
            Feed(lua, Joined(mode: 4));
            lua.DoString("announce:expect()");
            Tick(lua, 1000000);
            Assert.That(Left(lua), Is.Empty);
        }
    }
}
