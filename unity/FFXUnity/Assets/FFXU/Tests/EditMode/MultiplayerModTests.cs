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
    }
}
