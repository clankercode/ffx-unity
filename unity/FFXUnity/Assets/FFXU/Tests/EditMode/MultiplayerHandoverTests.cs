// FFXU (lane mp-plugin-host): the host's role changes hands. The multiplayer mod's lib/handover.lua against every case of the
// relay's handover-vectors.json (read where the relay's checkout has it, never copied here), and against bytes written here.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime.Field;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerHandoverTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-host-" + Guid.NewGuid().ToString("N"));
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

        /// <summary>The bundled mod in a folder of its own, with another main.lua or one with more at its end.</summary>
        private static string Copy(string dir, string main = null, string more = "")
        {
            string folder = Path.Combine(dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main ?? File.ReadAllText(Path.Combine(Bundled, Id, "main.lua")) + "\n" + more);
            return Path.Combine(dir, "mods");
        }

        // ---- lib/handover.lua over a fake link: the game's side of it (`game`) is the test's ---------------------------

        private const string Main = @"
proto = require('lib.proto')
Room = require('lib.room')
Handover = require('lib.handover')
sent, said, refuse, able, up, hooks, fiends, held, now = {}, {}, nil, true, true, true, true, nil, 0
function send(m)
  local body = assert(proto.encode(m))
  if refuse then return false, refuse end
  sent[#sent + 1] = body
  return true
end
function from_json(b) local text = ffxu.bytes.from_utf8(b) return text and ffxu.json.decode(text) end
room = Room.new{ decode = from_json, encode = ffxu.json.encode, on = function(e, a) said[#said + 1] = e .. ' ' .. (type(a) == 'table' and a.id or tostring(a)) end }
handover = Handover.new(room, send, {
  able = function() return able end, link_up = function() return up end, battle_capable = function() return hooks end,
  fiend_capable = function() return fiends end, in_battle = function() return held end, clock = function() return now end,
})
function feed(body)
  local m = assert(proto.decode(body))
  return handover:take(m) or room:take(m)
end
";

        private Script Library()
        {
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Copy(_dir, Main));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host.Find(Id).Script;
        }

        private static void Feed(Script lua, params byte[][] bodies)
        {
            foreach (byte[] b in bodies) lua.Call(lua.Globals.Get("feed"), DynValue.NewString(FakeRelay.Text(b)));
        }

        private static string[] Sent(Script lua)
        {
            var list = lua.DoString("local s = sent sent = {} return s").Table;
            return Enumerable.Range(1, list.Length).Select(i => FakeRelay.Hex(list.Get(i).String)).ToArray();
        }

        /// <summary>One pass of the game's loop, and what went out in it.</summary>
        private static string[] Answer(Script lua) { lua.DoString("handover:answer()"); return Sent(lua); }
        private static string Lua(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;

        // the handover's messages as the relay's document has them (section 7.3), scope 0 unless said
        private static byte[] Pending(uint epoch, byte reason, uint from = 7, uint to = 0, uint budget = 8000, ushort scope = 0) =>
            FakeRelay.Body(0x9B, w => { w.Write(scope); w.Write(epoch); w.Write(reason); w.Write(from); w.Write(to); w.Write(budget); });
        private static byte[] Offer(uint epoch, ushort offer, string ctx = "", ushort scope = 0) =>
            FakeRelay.Body(0x9C, w => { w.Write(scope); w.Write(epoch); w.Write(offer); w.Write(3000u); FakeRelay.Blob(w, FakeRelay.FromHex(ctx)); });
        private static byte[] Settled(uint epoch, byte outcome, uint host, byte why = 0, string ctx = "", ushort scope = 0) =>
            FakeRelay.Body(0x9D, w => { w.Write(scope); w.Write(epoch); w.Write(outcome); w.Write(host); w.Write(why); FakeRelay.Blob(w, FakeRelay.FromHex(ctx)); });
        private static byte[] Probe(uint nonce, ushort scope = 0) => FakeRelay.Body(0x9E, w => { w.Write(scope); w.Write(nonce); });

        private static string Ctx(string ctx) => FakeRelay.Hex(FakeRelay.Body(0x17, w => { w.Write((ushort)0); FakeRelay.Blob(w, FakeRelay.FromHex(ctx)); }));
        private static string Answered(uint epoch, ushort offer, byte answer, byte why, string ctx = "") => FakeRelay.Hex(FakeRelay.Body(0x18, w =>
        { w.Write((ushort)0); w.Write(epoch); w.Write(offer); w.Write(answer); w.Write(why); FakeRelay.Blob(w, FakeRelay.FromHex(ctx)); }));
        private static string Alive(uint nonce) => FakeRelay.Hex(FakeRelay.Body(0x19, w => { w.Write((ushort)0); w.Write(nonce); }));

        private const byte Transfer = 1, Left = 2, Unresponsive = 3, NoHost = 6, Kept = 0, Handed = 1, Fallback = 2, State = 3;
        private const byte Decline = 0, Accept = 1, NotYet = 2;
        private const string Battle = "0103000700";
        private const string Held = "{ id = 0x00070003, start_applied = true, phase = 'running', seats_replaced = false }";

        /// <summary>A room of Yuna's (7) that this client (9) is in.</summary>
        private static byte[][] InRoom(byte mode = 4, uint host = 7, string settings = "{}", bool replayed = true, bool watching = false, params FakeRelay.Member[] more)
        {
            var joined = FakeRelay.RoomJoined("BCDF", "Besaid", mode, 8, host, 9, settings,
                new[] { new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus", spectator: (byte)(watching ? 1 : 0)) }.Concat(more).ToArray());
            return replayed ? new[] { joined, FakeRelay.ReplayDone(0), Settled(1, State, host) } : new[] { joined };
        }

        // ---- the relay's vectors ----------------------------------------------------------------------------------------

        /// <summary>FFXU_TEST_HANDOVER_VECTORS, or beside the relay's other vectors.</summary>
        private static JObject Vectors()
        {
            string beside = Environment.GetEnvironmentVariable("FFXU_TEST_RELAY_VECTORS");
            string[] places =
            {
                Environment.GetEnvironmentVariable("FFXU_TEST_HANDOVER_VECTORS"),
                string.IsNullOrEmpty(beside) ? null : Path.Combine(Path.GetDirectoryName(beside), "handover-vectors.json"),
            };
            string path = places.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
            if (path == null) Assert.Ignore("no handover-vectors.json: name the relay's docs/handover-vectors.json in FFXU_TEST_HANDOVER_VECTORS");
            var root = JObject.Parse(File.ReadAllText(path));
            Assert.That((int)root["version"], Is.EqualTo(2), "another version of the judge");
            Assert.That(root["cases"].Count(), Is.EqualTo(57));
            return root;
        }

        private static byte Answer(JToken c) => (string)c["answer"] == "accept" ? Accept : (string)c["answer"] == "not_yet" ? NotYet : Decline;
        private static byte Mode(JObject root, JToken c) => (byte)root["modes"].Single(m => (string)m["name"] == (string)c["facts"]["mode"])["value"];

        private static string Literal(JToken v) => v.Type switch
        {
            JTokenType.Null => "nil",
            JTokenType.String => "'" + (string)v + "'",
            JTokenType.Object => "{ " + string.Join(", ", ((JObject)v).Properties().Select(p => p.Name + " = " + Literal(p.Value))) + " }",
            _ => v.ToString().ToLowerInvariant(),
        };

        [Test]
        public void TheJudgeAnswersEveryVectorCaseByItsRow()
        {
            var root = Vectors();
            var lua = Library();
            var rows = new HashSet<int>();
            int passed = 0;
            foreach (var c in root["cases"])
            {
                string name = (string)c["name"];
                var facts = (JObject)c["facts"].DeepClone();
                facts["mode"] = Mode(root, c);
                lua.Globals["ctx"] = FakeRelay.Text(FakeRelay.FromHex((string)c["offer_ctx"]));
                var got = lua.DoString("return Handover.judge(" + Literal(facts) + ", ctx)").Tuple;
                Assert.That((got[0].Number, got[1].Number, FakeRelay.Hex(got[2].String), got[3].Number),
                    Is.EqualTo(((double)Answer(c), (double)c["why"], (string)c["echo"], (double)c["row"])), name);
                rows.Add((int)c["row"]);
                passed++;
            }
            Assert.That(rows, Is.EquivalentTo(root["rows"].Select(r => (int)r["row"])), "every row decides a case");
            TestContext.Out.WriteLine($"judge: {passed} of {root["cases"].Count()} vector cases");
        }

        /// <summary>The same cases from the room's own messages to the bytes of the answer: the facts are found, not given.</summary>
        [Test]
        public void EveryVectorCaseGoesThroughTheRoomToTheWire()
        {
            var root = Vectors();
            int answered = 0, outside = 0;
            var lua = Library();
            foreach (var c in root["cases"])
            {
                var f = c["facts"];
                string name = (string)c["name"];
                bool Is_(string fact) => (bool)f[fact];
                lua.DoString($"room:lost('next') handover:reset() able, up, hooks, fiends, held = {Literal(!Is_("safe_mode"))}, {Literal(f["link_up"])}, " +
                    $"{Literal(f["battle_hooks"])}, {Literal(f["fiend_hook"])}, {Literal(f["battle"])}");
                byte mode = Mode(root, c);
                // Yuna plays or only watches; who watches is never counted
                var others = Enumerable.Range(0, Math.Max(1, (int)f["other_players"])).Select(i =>
                    new FakeRelay.Member(i == 0 ? 7u : 20u + (uint)i, "Yuna", spectator: (byte)((int)f["other_players"] == 0 ? 1 : 0)));
                string settings = "{\"overworld_fiends\":" + Literal(mode == 3 ? false : f["fiends_on"]) + ",\"fiend_master\":" + (Is_("pinned_master") ? 9 : 7) + "}";
                if (Is_("in_room"))
                    Feed(lua, FakeRelay.RoomJoined("BCDF", "Besaid", mode, 8, 7, 9, settings,
                        others.Append(new FakeRelay.Member(9, "Tidus", spectator: (byte)(Is_("spectator") ? 1 : 0))).ToArray()));
                if (!Is_("replaying")) Feed(lua, FakeRelay.ReplayDone(0));
                Feed(lua, Pending(3, Left), Offer(3, 1, (string)c["offer_ctx"]));
                Assert.That(Sent(lua), Is.Empty, name + ": never where the message arrives");
                if (Is_("in_room"))
                {
                    Assert.That(Answer(lua), Is.EqualTo(new[] { Answered(3, 1, Answer(c), (byte)c["why"], (string)c["echo"]) }), name);
                    answered++;
                }
                else
                {
                    Assert.That(Answer(lua), Is.Empty, name + ": the relay has nobody to ask");
                    outside++;
                }
            }
            TestContext.Out.WriteLine($"wire: {answered} vector cases answered, {outside} outside a room");
            Assert.That((answered, outside), Is.EqualTo((51, 6)));
        }

        private static string Literal(bool v) => v ? "true" : "false";

        // ---- which offers are answered, and when ------------------------------------------------------------------------

        [Test]
        public void WhoSaysNothingOfTheirGameCannotHost()
        {
            var lua = Library();
            lua.DoString("handover = Handover.new(room, send)");
            Feed(lua, InRoom());
            Feed(lua, Pending(2, Left), Offer(2, 1));
            Assert.That(Answer(lua), Is.EqualTo(new[] { Answered(2, 1, Decline, 3) }));
        }

        [Test]
        public void OnlyTheNewestOfferOfTheOpenHandoverIsAnsweredAndOnce()
        {
            var lua = Library();
            Feed(lua, InRoom());
            Feed(lua, Offer(2, 1), Pending(2, Left));
            Assert.That(Answer(lua), Is.Empty, "an offer before its handover");
            Feed(lua, Offer(2, 2), Offer(2, 1), Offer(1, 9), Offer(3, 9), Offer(2, 9, scope: 1));
            Assert.That(Answer(lua), Is.EqualTo(new[] { Answered(2, 2, Accept, 0) }), "not an older one, another epoch's or another scope's");
            Feed(lua, Offer(2, 2));
            Assert.That(Answer(lua), Is.Empty, "the same again");
            Feed(lua, Pending(2, Left), Offer(2, 3));
            Assert.That(Answer(lua), Is.EqualTo(new[] { Answered(2, 3, Accept, 0) }), "the numbers go on when the same handover is told again");
            Feed(lua, Offer(2, 4), Settled(2, Handed, 7), Offer(2, 5));
            Assert.That(Answer(lua), Is.Empty, "settled meanwhile");
            Feed(lua, Pending(3, Left), Offer(3, 1));
            Assert.That(Answer(lua), Is.EqualTo(new[] { Answered(3, 1, Accept, 0) }), "another handover counts from 1 again");
        }

        [Test]
        public void ARefusedAnswerGoesOutLaterAsThingsAreThen()
        {
            var lua = Library();
            Feed(lua, InRoom(mode: 1));
            lua.DoString("refuse, held = 'rate', " + Held);
            Feed(lua, Pending(2, Left), Offer(2, 1, Battle));
            Assert.That(Answer(lua), Is.Empty);
            lua.DoString("refuse, held = nil, nil"); // the battle ended meanwhile
            Assert.That(Answer(lua), Is.EqualTo(new[] { Answered(2, 1, Decline, 1) }));
            Assert.That(Answer(lua), Is.Empty);
        }

        [Test]
        public void AnAnswerSaysWhatItTookSoThatTheFrameCanCountIt()
        {
            var lua = Library();
            string settings = "{\"x\":\"" + new string('x', 4000) + "\"}";
            Feed(lua, InRoom(settings: settings));
            Assert.That(Lua(lua, "handover:answer()"), Is.EqualTo("0"));
            Feed(lua, Pending(2, Left), Offer(2, 1));
            Assert.That(Lua(lua, "(function() local unread = room:unread() return handover:answer() - Handover.COST - unread end)()"), Is.EqualTo("0"), "the settings are read for it");
            Assert.That(Sent(lua).Length, Is.EqualTo(1));
            Feed(lua, Offer(2, 2));
            Assert.That(Lua(lua, "handover:answer() - Handover.COST"), Is.EqualTo("0"), "and once");
        }

        [Test]
        public void WhoeverPlaysTheBattlesHearsHowAHandoverEnded()
        {
            var lua = Library();
            lua.DoString("ends = {} local on = room.on room.on = function(e, a) if e == 'settled' then ends[#ends + 1] = " +
                "table.concat({ a.epoch, a.outcome, a.host, a.why, #a.ctx, tostring(a.reason), tostring(a.from) }, ' ') end on(e, a) end");
            Feed(lua, InRoom(mode: 1));
            Feed(lua, Pending(2, Left), Settled(2, Handed, 9, 0, Battle), Pending(3, Unresponsive, 9), Settled(3, Fallback, 0, 11));
            Assert.That(Lua(lua, "table.concat(ends, ', ')"), Is.EqualTo("1 3 7 0 0 nil nil, 2 1 9 0 5 2 7, 3 2 0 11 0 3 9"));
        }

        // ---- the host's side: its context, its probes, handing the role on ----------------------------------------------

        [Test]
        public void TheNewHostSaysItsOwnBattleFirstAndEveryChangeOfIt()
        {
            var lua = Library();
            Feed(lua, InRoom(mode: 1));
            lua.DoString("held = " + Held);
            Assert.That(Answer(lua), Is.Empty, "a guest says nothing");
            Feed(lua, Pending(2, Left), Offer(2, 1, Battle));
            Assert.That(Answer(lua), Is.EqualTo(new[] { Answered(2, 1, Accept, 0, Battle) }));
            // its battle ended between the accept and the settle, and the link refuses the first try
            lua.DoString("held, refuse = nil, 'full'");
            Feed(lua, Settled(2, Handed, 9, 0, Battle), Probe(5));
            Assert.That(Sent(lua), Is.Empty);
            lua.DoString("refuse = nil");
            Assert.That(Answer(lua), Is.EqualTo(new[] { Ctx(""), Alive(5) }), "its context now, before anything else");
            Assert.That(Answer(lua), Is.Empty);
            lua.DoString("held = " + Held);
            Assert.That(Lua(lua, "handover:say_ctx()"), Is.EqualTo("true"), "what a Start is relayed after");
            Assert.That(Sent(lua), Is.EqualTo(new[] { Ctx(Battle) }));
            Feed(lua, Pending(3, Unresponsive, 9));
            lua.DoString("held = nil");
            Assert.That(Answer(lua), Is.EqualTo(new[] { Ctx("") }), "a fact, told while a handover is open too");
            Feed(lua, Settled(3, Handed, 7));
            lua.DoString("held = " + Held);
            Assert.That(Answer(lua), Is.Empty);
            Assert.That(Lua(lua, "handover:say_ctx()"), Is.EqualTo("false"), "no host any more");
        }

        [Test]
        public void ARoomOfOurOwnStartsWithTheContextTheRelayHas()
        {
            var lua = Library();
            Feed(lua, InRoom(mode: 1, host: 9));
            Assert.That(Answer(lua), Is.Empty, "both know that there is no battle");
            lua.DoString("held = " + Held);
            Assert.That(Answer(lua), Is.EqualTo(new[] { Ctx(Battle) }));
        }

        [Test]
        public void AProbeIsAnsweredFromTheLoopByWhoHostsNow()
        {
            var lua = Library();
            Feed(lua, InRoom(host: 9));
            Feed(lua, Probe(1), Probe(2), Probe(3, scope: 1));
            Assert.That(Sent(lua), Is.Empty);
            lua.DoString("refuse = 'rate'");
            Assert.That(Answer(lua), Is.Empty);
            lua.DoString("refuse = nil");
            Assert.That(Answer(lua), Is.EqualTo(new[] { Alive(2) }), "the newest, tried again when the link refuses it");
            Assert.That(Answer(lua), Is.Empty);
            Feed(lua, Pending(2, Unresponsive, 9), Probe(3));
            Assert.That(Answer(lua), Is.EqualTo(new[] { Alive(3) }), "a host that is being replaced says that it is back");
            Feed(lua, Probe(4), Settled(2, Handed, 7));
            Assert.That(Answer(lua), Is.Empty, "no host any more");
        }

        [Test]
        public void AHostThatHandsTheRoleOnStopsActingUntilItIsSettled()
        {
            var lua = Library();
            string Acts() => Lua(lua, "handover:acts_as_host()");
            Feed(lua, InRoom(host: 7));
            Assert.That(Lua(lua, "handover:transfer(7)"), Is.EqualTo("false"), "not the host");
            Feed(lua, InRoom(host: 9));
            Answer(lua);
            Assert.That(Acts(), Is.EqualTo("true"));
            foreach (int nobody in new[] { 9, 12 }) Assert.That(Lua(lua, "handover:transfer(" + nobody + ")"), Is.EqualTo("false"));
            lua.DoString("refuse = 'rate'");
            Assert.That(Lua(lua, "handover:transfer(7)") + Acts(), Is.EqualTo("falsetrue"), "nothing went out");
            lua.DoString("refuse = nil");
            Assert.That(Lua(lua, "handover:transfer(7)") + Acts(), Is.EqualTo("truefalse"));
            Assert.That(Sent(lua), Is.EqualTo(new[] { "0a07000000" }));
            Assert.That(Lua(lua, "handover:transfer(7)"), Is.EqualTo("false"), "once");
            // refused: busy
            Feed(lua, Settled(0, Kept, 9, 10));
            Assert.That(Acts(), Is.EqualTo("true"));
            Assert.That(Lua(lua, "handover:news()"), Does.StartWith("Yuna did not take over: "));
            // taken up, and declined by the other
            lua.DoString("handover:transfer(7)");
            Feed(lua, Pending(2, Transfer, 9, 7));
            Assert.That(Acts() + Lua(lua, "room:is_host()"), Is.EqualTo("falsetrue"));
            Feed(lua, Settled(2, Kept, 9, 1));
            Assert.That(Acts() + Lua(lua, "handover:news()"), Is.EqualTo("trueYuna did not take over: not in this battle."));
            // the relay dropped the request for its rate
            lua.DoString("handover:transfer(7)");
            Feed(lua, FakeRelay.Error(9, "slow down"));
            Assert.That(Acts(), Is.EqualTo("true"));
            // done
            lua.DoString("handover:transfer(7)");
            Feed(lua, Pending(3, Transfer, 9, 7), Settled(3, Handed, 7));
            Assert.That(Acts() + Lua(lua, "room.host") + Lua(lua, "handover:news()"), Is.EqualTo("false7Yuna hosts the room now."));
        }

        [Test]
        public void AGameThatStoodStillTakesNoHostsDecisionBeforeItsNextPass()
        {
            var lua = Library();
            Feed(lua, InRoom(host: 9));
            lua.DoString("now = 1000");
            Answer(lua);
            Assert.That(Lua(lua, "handover:acts_as_host()"), Is.EqualTo("true"));
            lua.DoString("now = 5999");
            Assert.That(Lua(lua, "handover:acts_as_host()"), Is.EqualTo("true"));
            lua.DoString("now = 6000");
            Assert.That(Lua(lua, "handover:acts_as_host()"), Is.EqualTo("false"));
            Answer(lua);
            Assert.That(Lua(lua, "handover:acts_as_host()"), Is.EqualTo("true"));
        }

        [Test]
        public void AFallbackIsOfferedAgainToAnyoneAndTheRoomGoesOn()
        {
            var lua = Library();
            Feed(lua, InRoom(mode: 1, settings: "{\"overworld_fiends\":true}"));
            lua.DoString("fiends = false said = {}");
            Feed(lua, Pending(2, Left), Offer(2, 1));
            Assert.That(Answer(lua), Is.EqualTo(new[] { Answered(2, 1, Decline, 3) }));
            Feed(lua, Settled(2, Fallback, 0, 11), Pending(3, NoHost, 0, budget: 0), FakeRelay.RoomUpdated(1, "{}"), Offer(3, 1));
            Assert.That(Lua(lua, "room.host .. tostring(handover:acts_as_host())"), Is.EqualTo("0false"));
            Assert.That(Answer(lua), Is.EqualTo(new[] { Answered(3, 1, Accept, 0) }), "the settings as they are now");
            Feed(lua, Settled(3, Handed, 9));
            Assert.That(Sent(lua), Is.EqualTo(new[] { Ctx("") }));
            Assert.That(Lua(lua, "handover:news()"), Is.EqualTo("You host the room now."));
        }

        // ---- the bundled mod itself (main.lua), each player with a scripted link ----------------------------------------

        /// <summary>A player's services, with the toasts kept.</summary>
        private sealed class Told : ModNetServices, IModServices
        {
            public readonly List<string> Toasts = new List<string>();
            public new void Toast(string modId, string text, bool error) { if (!text.StartsWith("Multiplayer keys:", StringComparison.Ordinal) && !text.StartsWith("Battles are not shared:", StringComparison.Ordinal)) Toasts.Add(text); }
        }

        /// <summary>The mod switched on and connected, every clock injected. <paramref name="more"/> is Lua at the end of main.lua.</summary>
        private sealed class Player : IDisposable
        {
            public readonly Told Services = new Told();
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public readonly ModHost Host;
            public readonly uint Me;
            public readonly string Name;
            public NetLink Link;
            public double Now = 1000;
            /// <summary>The scripted link's own clock: a test that sends more than a second's 250 messages has to move it.</summary>
            public long LinkMs = 1000;
            /// <summary>The most steps one frame took since it was last set to 0, and the last frame's.</summary>
            public long MostSteps, Steps;
            private readonly bool _live;
            private int _read;

            public Player(string dir, uint me, string name, string more = "", string relay = null)
            {
                (Me, Name, _live) = (me, name, relay != null);
                Services.Automated = _live;
                Services.Flag = relay;
                string mods = Copy(Path.Combine(dir, name), more: more);
                Host = new ModHost(Services, new ModState { Map = 7, Update = 1 }, id => id == Id, () => Now / 1000)
                { StoreFolder = Path.Combine(dir, name, "stores"), MonotonicMs = () => Now };
                // the scripted link's own clock stands still, so that it neither pings nor times out
                if (!_live) Host.NetOpen = (address, hello) => Link = new NetLink(Dialer, hello, () => LinkMs, () => 0.5, false);
                Host.LoadAll(mods);
                Assert.That(Mod.Running, Is.True, Mod.Error);
                Assert.That(Host.RunAction(Id, "window"), Is.Null);
                Frame();
                Host.InputChanged(Window, Item("name").Input, name);
                Click("Connect");
                Frame();
                if (_live) return;
                Dialer.Welcome(Link, me);
                Frame();
            }

            public ModHost.Mod Mod => Host.Find(Id);
            public ModWindow Window => Mod.OpenWindows.First();
            public string Text => string.Join("\n", Window.Items.Take(Window.Count).Select(x => x.Kind + " " + x.Text + " " + x.Value));
            public bool Has(string text) => Text.Contains(text);
            public ModItem Item(string id) => Window.Items[Index(x => x.Id == id, id)];
            public void Click(string button) => Host.Click(Window, Index(x => x.Kind == ModItemKind.Button && x.Text == button, button));
            public string Notice => Item("notice").Text;
            /// <summary>The room as the window shows it, the host with a star; "" outside one.</summary>
            public string Room => Window.Items.Take(Window.Count).Any(x => x.Id == "members")
                ? string.Join(" ", Item("members").Cards.Select(c => c.Title.Split('#')[0] + (c.Mark == "host" ? "*" : ""))) : "";
            public string Lua(string expression) => Mod.Script.DoString("return tostring(" + expression + ")").String;

            private int Index(Func<ModItem, bool> which, string what)
            {
                for (int i = 0; i < Window.Count; i++) if (which(Window.Items[i])) return i;
                Assert.Fail("no " + what + " in:\n" + Text);
                return -1;
            }

            public void Hear(params byte[][] bodies) => Dialer.Say(Link, bodies);

            public void Frame(int times = 1, double ms = 250)
            {
                for (int i = 0; i < times; i++)
                {
                    Now += ms;
                    if (!_live) Link?.Pump();
                    Host.BeginFrame();
                    Host.PollNet();
                    Host.Fire(ModEvent.Frame, 0.016);
                    Steps = Mod.Budget.Steps;
                    MostSteps = Math.Max(MostSteps, Steps);
                    Assert.That(Mod.Running, Is.True, Mod.Error);
                }
            }

            /// <summary>All that went out since the last call.</summary>
            public List<byte[]> Out()
            {
                Link.Pump();
                var all = Dialer.All.SelectMany(c => c.Written).ToList();
                var fresh = all.Skip(_read).ToList();
                _read = all.Count;
                return fresh;
            }

            /// <summary>The same in hex, without the link's own messages and the mod's Poses, Places and announces.</summary>
            public string[] Sent() => Out().Where(b => b[0] == 0x05 || b[0] == 0x09 || b[0] == 0x0A || b[0] == 0x0B || b[0] >= 0x17 && b[0] <= 0x19)
                .Select(FakeRelay.Hex).ToArray();

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        /// <summary>What a frame may take in these tests: the free steps less a tenth.</summary>
        private const long MostInAFrame = ModBudget.FreeSteps * 9 / 10;

        private Player Alone(string more = "", params byte[][] room)
        {
            var p = new Player(_dir, 9, "Tidus", more);
            p.Hear(room.Length > 0 ? room : InRoom());
            p.Frame(2);
            p.Sent();
            return p;
        }

        [Test]
        public void AWanderRoomIsTakenOverFromTheGamesOwnFramesOnly()
        {
            using var p = Alone();
            p.Hear(FakeRelay.MemberLeft(7, 0), Pending(2, Left), Offer(2, 1));
            Assert.That(p.Sent(), Is.Empty, "the link's thread answers nothing");
            p.Frame(2);
            Assert.That(p.Sent(), Is.EqualTo(new[] { Answered(2, 1, Accept, 0) }));
            Assert.That(p.Room, Is.EqualTo("Tidus"), "accepted is not elected");
            Assert.That(p.Services.Toasts, Is.Empty);
            p.Hear(Settled(2, Handed, 9), Probe(8));
            Assert.That(p.Sent(), Is.Empty);
            p.Frame(2);
            Assert.That(p.Sent(), Is.EqualTo(new[] { Ctx(""), Alive(8) }), "first of all which battle it is in");
            Assert.That((p.Room, p.Notice), Is.EqualTo(("Tidus*", "You host the room now.")));
            Assert.That(p.Services.Toasts.Single(), Does.Contain("You host the room now."), "seen without the window too");
            p.Frame(20);
            Assert.That(p.Sent(), Is.Empty);
        }

        [Test]
        public void WhoIsOnTheWayOutDoesNotTakeTheRole()
        {
            using var p = Alone();
            p.Click("Leave the room");
            Assert.That(p.Sent(), Is.EqualTo(new[] { "05" }));
            p.Hear(Pending(2, Left), Offer(2, 1));
            p.Frame(2);
            Assert.That(p.Sent(), Is.EqualTo(new[] { Answered(2, 1, Decline, 3) }));
        }

        [Test]
        public void OffersThatAreStaleMalformedOrTwiceAreLeftAlone()
        {
            using var p = Alone();
            byte[] offer = Offer(3, 2);
            p.Hear(Offer(2, 1), Settled(2, Handed, 9), Pending(3, Left), Offer(2, 7), Offer(4, 7), Offer(3, 7, scope: 1), Settled(2, Handed, 9));
            for (int n = 1; n < offer.Length; n++) p.Hear(offer.Take(n).ToArray());
            p.Hear(offer.Append((byte)0).ToArray(), FakeRelay.FromHex("9c0000030000000700b80b0000ffffffff"));
            p.Frame(40);
            Assert.That(p.Sent(), Is.Empty);
            Assert.That(p.Room, Is.EqualTo("Yuna Tidus"), "nobody hosts while it is open");
            p.Hear(offer, offer, Offer(3, 1));
            p.Frame(3);
            Assert.That(p.Sent(), Is.EqualTo(new[] { Answered(3, 2, Accept, 0) }), "and the one that counts is answered, once");
            p.Hear(Offer(3, 3, "02" + new string('0', 17000))); // over what a room's message may be: dropped unread
            p.Hear(Offer(3, 4, "02" + new string('0', 4000)));
            p.Frame(3);
            Assert.That(p.Sent(), Is.EqualTo(new[] { Answered(3, 4, Decline, 7) }), "a context of another kind, and longer than any");
            Assert.That(p.Services.Logs.Count(l => l.Contains("does not read")), Is.EqualTo(offer.Length + 1), "each cut one, the longer one and the one whose length lies: a line in the log, no more");
        }

        [Test]
        public void ARoomThatIsGoneAnswersNothing()
        {
            using var p = Alone();
            p.Hear(Pending(2, Left), Offer(2, 1), FakeRelay.RoomLeft(4));
            p.Frame(2);
            Assert.That(p.Sent(), Is.Empty);
            p.Hear(Offer(2, 2), Probe(1), Settled(2, Handed, 9));
            p.Frame(3);
            Assert.That(p.Sent(), Is.Empty);
            // the next room starts anew
            p.Hear(InRoom());
            p.Hear(Pending(2, Left), Offer(2, 1));
            p.Frame(3);
            Assert.That(p.Sent(), Is.EqualTo(new[] { Answered(2, 1, Accept, 0) }));
        }

        /// <summary>What lib/handover.lua says an answer costs is what it costs: main.lua counts with it.</summary>
        [Test]
        public void AnAnswerCostsNoMoreThanItIsCountedFor([Values(2, 16)] int count, [Values] bool settings)
        {
            var more = Enumerable.Range(20, Math.Max(0, count - 2)).Select(i => new FakeRelay.Member((uint)i, "Player " + i, spectator: (byte)(i > 25 ? 1 : 0))).ToArray();
            string text = settings ? "{\"x\":[" + string.Join(",", Enumerable.Repeat("1", 2000)) + "]}" : "{}";
            using var p = Alone("", InRoom(settings: text, more: more));
            p.Frame(8);
            p.Host.RunAction(Id, "window"); // shut: a window that is drawn would be in the count
            double counted = 0;
            p.Hear(Pending(2, Left), Offer(2, 1));
            p.Frame();
            long quiet = long.MaxValue;
            p.Frame();
            long steps = p.Steps;
            Assert.That(p.Sent().Length, Is.EqualTo(1));
            for (int i = 0; i < 5; i++) { p.Frame(); quiet = Math.Min(quiet, p.Steps); }
            counted = double.Parse(p.Lua("require('lib.handover').COST")) + 950 + text.Length * 0.85; // (room:unread, for settings that nobody read)
            TestContext.Out.WriteLine($"an answer in a room of {count}, {text.Length} bytes of settings: {steps - quiet} steps, counted as {counted}");
            Assert.That(steps - quiet, Is.InRange(1, counted));
        }

        /// <summary>
        /// One member sends all the relay lets it (300 messages and 1 MiB a second), settings that are new each time among them,
        /// and the host's role is offered in the middle of it: the answer goes out while the offer is open (3 s).
        /// </summary>
        [Test]
        public void AnOfferInAFloodIsAnsweredInTimeAndStaysUnderTheSteps([Values(8, 16)] int count, [Values(10, 30)] int fps, [Values] bool battle)
        {
            using var p = Crowd(count, battle);
            double messages = 600, bytes = 2 << 20;
            int n = 0, waited = 0;
            long answering = 0;
            void Flood()
            {
                (messages, bytes) = (Math.Min(600, messages + 300.0 / fps), Math.Min(2 << 20, bytes + (1 << 20) / (double)fps));
                for (byte[] body = Noise(n, count, battle); messages >= 1 && bytes >= body.Length; body = Noise(++n, count, battle))
                {
                    (messages, bytes) = (messages - 1, bytes - body.Length);
                    p.Hear(body);
                }
                p.Frame(1, 1000.0 / fps);
            }
            for (int i = 0; i < 5 * fps; i++) Flood(); // the burst it saved up is over
            for (uint epoch = 2; epoch < 12; epoch++)
            {
                p.Hear(Pending(epoch, Left), Offer(epoch, 1, battle ? Battle : ""));
                int frames = 0;
                do { Flood(); Assert.That(++frames, Is.LessThan(3 * fps), "the offer is over"); } while (p.Sent().Length == 0);
                answering = Math.Max(answering, p.Steps);
                waited = Math.Max(waited, frames);
                p.Hear(Settled(epoch, Kept, 7));
            }
            TestContext.Out.WriteLine($"offers in one member's flood, room of {count}, {fps} fps, battle {battle}: most {p.MostSteps} steps ({answering} in a frame that answered), answered within {waited} frames");
            Assert.That(p.MostSteps, Is.LessThan(MostInAFrame));
        }

        /// <summary>A whole room at once, more than is read in time: no frame comes near the steps the mod may be stopped after,
        /// and once it is over the open offer is answered.</summary>
        [Test]
        public void AWholeRoomFloodingAroundOffersStaysUnderTheSteps([Values(8, 16)] int count, [Values] bool battle)
        {
            using var p = Crowd(count, battle);
            int n = 0;
            for (uint epoch = 2; epoch < 12; epoch++)
            {
                p.Hear(Pending(epoch, Left));
                for (int frame = 0; frame < 40; frame++)
                {
                    p.Hear(Offer(epoch, (ushort)(frame + 1), battle ? Battle : ""));
                    while (p.Link.Stats().Waiting < 60) p.Hear(Noise(n++, count, battle));
                    p.LinkMs += 100;
                    p.Frame(1, 100);
                }
                if (epoch < 11) p.Hear(Settled(epoch, Kept, 7));
            }
            p.Frame(100, 100);
            Assert.That(p.Sent().Last(), Is.EqualTo(Answered(11, 40, battle ? Decline : Accept, battle ? (byte)3 : (byte)0, battle ? Battle : "")));
            TestContext.Out.WriteLine($"offers in a whole room's flood, room of {count}, battle {battle}: most {p.MostSteps} steps");
            Assert.That(p.MostSteps, Is.LessThan(MostInAFrame));
        }

        /// <summary>A full room; with <paramref name="battle"/> one of shared battles for a mod that has them, but no hooks for hosting.</summary>
        private Player Crowd(int count, bool battle)
        {
            var more = Enumerable.Range(20, count - 2).Select(i => new FakeRelay.Member((uint)i, "Player number " + i, spectator: (byte)(i > 25 ? 1 : 0))).ToArray();
            var p = Alone(battle ? "Announce.FEATURES = { 'coop' } handover.game.battle_capable = nil handover.game.in_battle = function() return " + Held + " end" : "",
                InRoom(mode: battle ? (byte)1 : (byte)4, more: more));
            // (everybody plays FFXU, or the mod would leave a room of shared battles)
            p.Hear(more.Select(m => m.Id).Append(7u).Select(id => FakeRelay.Relayed(id, 0xF0, 1, 1, new byte[] { 0x46, 0x46, 0x58, 0x55, 1, 0, 0 })).ToArray());
            p.Frame(40);
            Assert.That(p.Sent(), Is.Empty, "it stays");
            p.MostSteps = 0;
            return p;
        }

        private static readonly string ManyValues = "{\"x\":[" + string.Join(",", Enumerable.Repeat("1", 2000)) + "]}";

        /// <summary>What a busy member sends: new settings, its record, relays that nothing here reads.</summary>
        private static byte[] Noise(int n, int count, bool battle)
        {
            uint id = (uint)(20 + n % (count - 2));
            return (n % 4) switch
            {
                0 => FakeRelay.RoomUpdated(battle ? (byte)1 : (byte)4, ManyValues),
                1 => FakeRelay.MemberUpdated(new FakeRelay.Member(id, "Player number " + id, spectator: (byte)(id > 25 ? 1 : 0))),
                _ => FakeRelay.Relayed(id, 5, 0, (ulong)n, new byte[2000]),
            };
        }

        // ---- several players' mods in one room --------------------------------------------------------------------------

        /// <summary>For the tests to reach the mod's own handover.</summary>
        private const string Role = "host_role = handover\n";
        /// <summary>A mod that shares battles, as lib/battle.lua puts itself in: it holds `held_battle`.</summary>
        private const string Shares = Role + "Announce.FEATURES = { 'coop' }\nhandover.game.battle_capable = function() return true end\n" +
            "handover.game.in_battle = function() return held_battle end\n";
        /// <summary>The same battle where its Start has not begun: the game is in a cutscene.</summary>
        private const string InAScene = "{ id = 0x00070003, start_applied = false, phase = 'loading', seats_replaced = false }";

        /// <summary>
        /// A handover room as the relay keeps it (its document, 7.5, with its timers), written from there and apart from the
        /// mod: it passes on what the players' mods send each other, and only their answers move the host. Its clock is the players'.
        /// </summary>
        private sealed class HandoverRoom
        {
            public readonly List<Player> Members = new List<Player>();
            private readonly List<Player> _all = new List<Player>();
            private readonly HashSet<Player> _still = new HashSet<Player>();
            private readonly byte _mode;
            private readonly Dictionary<(uint, byte), byte[]> _sticky = new Dictionary<(uint, byte), byte[]>();
            private readonly List<uint> _nonces = new List<uint>();
            private double _now, _alive, _probe = 3000;
            private ulong _seq = 1;
            private uint _nonce;

            public uint Host, Epoch = 1;
            public string Context = "";
            /// <summary>Every answer to an open offer, every context the host told, and the answers no offer was open for.</summary>
            public readonly List<(uint Who, byte Answer, byte Why, string Ctx)> Answers = new List<(uint, byte, byte, string)>();
            public readonly List<(uint Who, string Ctx)> Contexts = new List<(uint, string)>();
            public int Late, Alives;

            private sealed class Change
            {
                public byte Reason, Why;
                public uint From, To, Asked;
                public ushort Number;
                public double Until, AnswerBy;
                public readonly Dictionary<uint, double> Tried = new Dictionary<uint, double>();
            }
            private Change _open;
            public byte Reason => _open?.Reason ?? 0;

            public HandoverRoom(byte mode, params Player[] players)
            {
                _mode = mode;
                foreach (var p in players) Enter(p);
                Run(1000);
            }

            private void All(byte[] body) { foreach (var m in Members) m.Hear(body); }

            public void Enter(Player p)
            {
                p.Out();
                if (!_all.Contains(p)) _all.Add(p);
                if (Members.Count == 0) Host = p.Me;
                foreach (var m in Members) m.Hear(FakeRelay.MemberJoined(new FakeRelay.Member(p.Me, p.Name)));
                Members.Add(p);
                p.Hear(FakeRelay.RoomJoined("BCDF", "Besaid", _mode, 8, Host, p.Me, "{}", Members.Select(m => new FakeRelay.Member(m.Me, m.Name)).ToArray()));
                foreach (var s in _sticky.Values) p.Hear(s);
                p.Hear(FakeRelay.ReplayDone(_seq));
                p.Hear(_open != null ? Told() : Settled(Epoch, State, Host, 0, Context));
                Offers();
            }

            /// <summary>This player's game stands still: its link hears, its loop does not run.</summary>
            public void Still(Player p, bool still) { if (still) _still.Add(p); else _still.Remove(p); }

            public void Run(double ms)
            {
                for (double end = _now + ms; _now < end;)
                {
                    _now += 50;
                    foreach (var p in _all) if (_still.Contains(p)) p.Now += 50; else p.Frame(1, 50);
                    foreach (var p in _all) foreach (byte[] b in p.Out()) if (Members.Contains(p)) Take(p, b);
                    Sweep();
                }
            }

            public void Until(string what, Func<bool> done, double most = 40000)
            {
                double end = _now + most;
                while (!done())
                {
                    if (_now >= end) Assert.Fail(what + " did not come: host " + Host + ", reason " + Reason + ", answers " + string.Join(" ", Answers));
                    Run(50);
                }
                Run(500); // and the windows show it
            }

            private void Take(Player p, byte[] b)
            {
                switch (b[0])
                {
                    case 0x05: Leave(p); break;
                    case 0x06:
                        uint target = BitConverter.ToUInt32(b, 2);
                        byte[] relayed = FakeRelay.Relayed(p.Me, b[1], b[6], _seq++, b.Skip(11).ToArray());
                        if ((b[6] & 1) != 0) _sticky[(p.Me, b[1])] = relayed;
                        foreach (var m in Members) if (target == 0 ? m != p : target == uint.MaxValue || m.Me == target) m.Hear(relayed);
                        break;
                    case 0x0A:
                        uint to = BitConverter.ToUInt32(b, 1);
                        byte refused = p.Me != Host ? (byte)14 : to == Host || Members.All(m => m.Me != to) ? (byte)15 : _open != null ? (byte)10 : (byte)0;
                        if (refused != 0) p.Hear(Settled(0, Kept, Host, refused, Context)); else Begin(Transfer, Host, to, 8000);
                        break;
                    case 0x17:
                        Assert.That(BitConverter.ToUInt16(b, 1), Is.Zero);
                        if (p.Me != Host) break;
                        Contexts.Add((p.Me, Context = FakeRelay.Hex(b.Skip(7).ToArray())));
                        if (_open == null) break;
                        _open.Asked = 0;
                        _open.Tried.Clear();
                        Offers();
                        break;
                    case 0x18: Answered(p, b); break;
                    case 0x19:
                        if (p.Me != Host || !_nonces.Contains(BitConverter.ToUInt32(b, 3))) break;
                        Alives++;
                        _alive = _now;
                        if (Reason == Unresponsive) Keep(12);
                        break;
                }
            }

            private void Answered(Player p, byte[] b)
            {
                Assert.That(BitConverter.ToUInt16(b, 1), Is.Zero);
                if (_open == null || BitConverter.ToUInt32(b, 3) != Epoch || _open.Asked != p.Me || BitConverter.ToUInt16(b, 7) != _open.Number) { Late++; return; }
                byte answer = b[9], why = b[10];
                string ctx = FakeRelay.Hex(b.Skip(15).ToArray());
                Answers.Add((p.Me, answer, why, ctx));
                if (answer == Accept && ctx == Context)
                {
                    (Host, _open, _alive) = (p.Me, null, _now);
                    All(Settled(Epoch, Handed, Host, 0, Context));
                }
                else if (answer == NotYet) { (_open.Asked, _open.Why, _open.Tried[p.Me]) = (0, why, _now + 1000); if (Reason != Transfer) Offers(); }
                else NotThem(p.Me, answer == Accept ? (byte)1 : why);
            }

            private void NotThem(uint who, byte why)
            {
                (_open.Asked, _open.Why, _open.Tried[who]) = (0, why, Reason == NoHost ? _now + 10000 : double.PositiveInfinity);
                if (Reason == Transfer) Keep(why); else Offers();
            }

            private void Leave(Player p)
            {
                p.Hear(FakeRelay.RoomLeft(0));
                Members.Remove(p);
                foreach (var key in _sticky.Keys.Where(k => k.Item1 == p.Me).ToList()) _sticky.Remove(key);
                All(FakeRelay.MemberLeft(p.Me, 0));
                if (_open != null && _open.From == p.Me && p.Me == Host)
                {
                    (_open.Reason, _open.To, Host, _open.Until) = (Left, 0, 0, _now + 20000);
                    All(Told());
                }
                else if (_open != null && _open.Asked == p.Me) NotThem(p.Me, 17);
                else if (_open == null && Host == p.Me) Begin(Left, p.Me, 0, 20000);
            }

            private byte[] Told() => Pending(Epoch, _open.Reason, _open.From, _open.To, double.IsInfinity(_open.Until) ? 0 : (uint)(_open.Until - _now));

            private void Begin(byte reason, uint from, uint to, double budget)
            {
                Epoch++;
                if (reason == Left) Host = 0;
                _open = new Change { Reason = reason, From = from, To = to, Until = _now + budget };
                All(Told());
                Offers();
            }

            private void Offers()
            {
                if (_open == null || _open.Asked != 0) return;
                double Retry(Player m) => _open.Tried.TryGetValue(m.Me, out double at) ? at : 0;
                var able = Members.Where(m => m.Me != _open.From && (Reason != Transfer || m.Me == _open.To)).ToList();
                var next = able.FirstOrDefault(m => Retry(m) <= _now);
                if (next != null)
                {
                    (_open.Asked, _open.AnswerBy) = (next.Me, _now + 3000);
                    next.Hear(Offer(Epoch, ++_open.Number, Context));
                }
                else if (able.Any(m => !double.IsInfinity(Retry(m))) || Reason == NoHost) return;
                else if (Reason == Transfer) Keep(_open.Why);
                else NobodyCan();
            }

            private void Keep(byte why)
            {
                (_open, _alive) = (null, _now);
                All(Settled(Epoch, Kept, Host, why, Context));
            }

            private void NobodyCan()
            {
                All(Settled(Epoch, Fallback, 0, 11));
                (Host, Context) = (0, "");
                Begin(NoHost, 0, 0, double.PositiveInfinity);
            }

            private void Sweep()
            {
                if (_open != null && _open.Asked != 0 && _now >= _open.AnswerBy) NotThem(_open.Asked, 13);
                if (_open != null && _now >= _open.Until) { if (Reason == Transfer) Keep(_open.Why == 0 ? (byte)18 : _open.Why); else NobodyCan(); }
                Offers();
                if (Host == 0) return;
                if (_now >= _probe)
                {
                    _probe = _now + 3000;
                    _nonces.Add(++_nonce);
                    if (_nonces.Count > 4) _nonces.RemoveAt(0);
                    Members.Single(m => m.Me == Host).Hear(Probe(_nonce));
                }
                if (_open == null && _now - _alive >= 12000) Begin(Unresponsive, Host, 0, 8000);
            }

            /// <summary>What every room test ends with: no mod came near the steps it may be stopped after.</summary>
            public void Steps(string what)
            {
                long most = _all.Max(p => p.MostSteps);
                TestContext.Out.WriteLine($"{what}: most {most} steps");
                Assert.That(most, Is.LessThan(MostInAFrame));
            }
        }

        private static void Do(Player p, string lua) => p.Mod.Script.DoString(lua);

        [Test]
        public void TheGuestHostsOnceTheHostHasLeft()
        {
            using var yuna = new Player(_dir, 7, "Yuna", Role);
            using var tidus = new Player(_dir, 9, "Tidus", Role);
            var room = new HandoverRoom(4, yuna, tidus);
            Assert.That((yuna.Room, tidus.Room), Is.EqualTo(("Yuna* Tidus", "Yuna* Tidus")));
            // stale, cut short and lying offers from the wire, with no handover open
            tidus.Hear(Offer(1, 1), Offer(2, 1), Settled(2, Handed, 9), Offer(2, 1).Take(9).ToArray(), FakeRelay.FromHex("9c0000020000000700b80b0000ffffffff"));
            room.Run(500);
            Assert.That((room.Answers.Count, room.Late, tidus.Room), Is.EqualTo((0, 0, "Yuna* Tidus")));

            yuna.Click("Leave the room");
            room.Until("a new host", () => room.Host == 9);
            Assert.That(room.Answers, Is.EqualTo(new[] { (9u, Accept, (byte)0, "") }), "asked once, answered once");
            Assert.That(room.Contexts, Is.EqualTo(new[] { (9u, "") }), "the new host's first word");
            Assert.That((yuna.Room, tidus.Room, tidus.Notice), Is.EqualTo(("", "Tidus*", "You host the room now.")));
            Assert.That((yuna.Services.Toasts.Count, tidus.Services.Toasts.Count), Is.EqualTo((0, 1)));
            // it is a host the relay can rely on, and one that who comes later sees
            int before = room.Alives;
            room.Run(30000);
            Assert.That((room.Host, room.Epoch, room.Alives - before), Is.EqualTo((9u, 2u, 10)), "every probe is answered");
            using var wakka = new Player(_dir, 12, "Wakka", Role);
            room.Enter(wakka);
            room.Run(500);
            Assert.That((tidus.Room, wakka.Room), Is.EqualTo(("Tidus* Wakka", "Tidus* Wakka")));
            Assert.That((wakka.Services.Toasts.Count, room.Late), Is.EqualTo((0, 0)));
            room.Steps("a host that leaves, two players");
        }

        [Test]
        public void AGuestInACutsceneIsPassedOverForOneWhoRunsTheBattle()
        {
            using var yuna = new Player(_dir, 7, "Yuna", Shares);
            using var tidus = new Player(_dir, 9, "Tidus", Shares);
            using var wakka = new Player(_dir, 12, "Wakka", Shares);
            var room = new HandoverRoom(1, yuna, tidus, wakka);
            foreach (var p in new[] { yuna, wakka }) Do(p, "held_battle = " + Held);
            Do(tidus, "held_battle = " + InAScene);
            room.Run(500);
            Assert.That(room.Context, Is.EqualTo(Battle), "the host said which battle it is in");
            yuna.Click("Leave the room");
            room.Until("a new host", () => room.Host == 12);
            Assert.That(room.Answers, Is.EqualTo(new[] { (9u, NotYet, (byte)2, Battle), (12u, Accept, (byte)0, Battle) }));
            Assert.That((tidus.Room, wakka.Room), Is.EqualTo(("Tidus Wakka*", "Tidus Wakka*")));
            Assert.That((tidus.Notice, wakka.Notice), Is.EqualTo(("Wakka hosts the room now.", "You host the room now.")));
            Assert.That(room.Contexts.Last(), Is.EqualTo((12u, Battle)));
            Do(wakka, "held_battle = nil");
            room.Run(500);
            Assert.That(room.Contexts.Last(), Is.EqualTo((12u, "")), "the battle is over");
            room.Steps("a guest in a cutscene, three players");
        }

        [Test]
        public void AGuestInACutsceneIsAskedAgainAndHostsWhenItIsOver()
        {
            using var yuna = new Player(_dir, 7, "Yuna", Shares);
            using var tidus = new Player(_dir, 9, "Tidus", Shares);
            var room = new HandoverRoom(1, yuna, tidus);
            Do(yuna, "held_battle = " + Held);
            Do(tidus, "held_battle = " + InAScene);
            room.Run(500);
            yuna.Click("Leave the room");
            room.Run(3500);
            Assert.That(room.Answers.Count, Is.InRange(3, 5), "about once a second");
            Assert.That(room.Answers, Is.All.EqualTo((9u, NotYet, (byte)2, Battle)));
            Assert.That(tidus.Notice, Is.EqualTo("The host left."));
            Do(tidus, "held_battle = " + Held);
            room.Until("a new host", () => room.Host == 9);
            Assert.That(room.Answers.Last(), Is.EqualTo((9u, Accept, (byte)0, Battle)));
            Assert.That((tidus.Room, room.Late), Is.EqualTo(("Tidus*", 0)));
            room.Steps("a cutscene that ends");
        }

        [Test]
        public void WhoCameTooLateForTheBattleHostsTheRoomWithoutIt()
        {
            using var yuna = new Player(_dir, 7, "Yuna", Shares);
            using var tidus = new Player(_dir, 9, "Tidus", Shares);
            var room = new HandoverRoom(1, yuna, tidus);
            Do(yuna, "held_battle = " + Held);
            room.Run(500);
            yuna.Click("Leave the room");
            room.Until("a new host", () => room.Host == 9);
            Assert.That(room.Answers, Is.EqualTo(new[] { (9u, Decline, (byte)1, ""), (9u, Accept, (byte)0, "") }));
            Assert.That((room.Epoch, tidus.Room), Is.EqualTo((3u, "Tidus*")), "nobody held the battle: it ended, and the room went on");
            room.Steps("a late joiner");
        }

        [Test]
        public void AGameThatCannotHostBattlesDeclinesAndStaysAGuest()
        {
            using var yuna = new Player(_dir, 7, "Yuna", Shares);
            using var tidus = new Player(_dir, 9, "Tidus", Shares + "handover.game.battle_capable = nil\n");
            using var wakka = new Player(_dir, 12, "Wakka", Shares);
            var room = new HandoverRoom(1, yuna, tidus, wakka);
            yuna.Click("Leave the room");
            room.Until("a new host", () => room.Host == 12);
            Assert.That(room.Answers, Is.EqualTo(new[] { (9u, Decline, (byte)3, ""), (12u, Accept, (byte)0, "") }));
            wakka.Click("Leave the room");
            room.Run(25000);
            Assert.That(room.Answers.Skip(2), Is.All.EqualTo((9u, Decline, (byte)3, "")));
            Assert.That((room.Host, room.Reason, tidus.Room, tidus.Notice), Is.EqualTo((0u, NoHost, "Tidus", "The room has no host.")));
            Assert.That(tidus.Services.Toasts, Is.Empty);
            room.Steps("a guest that cannot host");
        }

        [Test]
        public void AHostWhoseGameStandsStillIsReplacedAndComesBackAsAGuest()
        {
            using var yuna = new Player(_dir, 7, "Yuna", Role);
            using var tidus = new Player(_dir, 9, "Tidus", Role);
            var room = new HandoverRoom(4, yuna, tidus);
            room.Run(10000);
            Assert.That(room.Epoch, Is.EqualTo(1u));
            int alives = room.Alives;
            room.Still(yuna, true);
            room.Until("a new host", () => room.Host == 9);
            Assert.That(room.Alives, Is.EqualTo(alives), "a loop that stands still answers no probe");
            Assert.That((tidus.Room, tidus.Notice), Is.EqualTo(("Yuna Tidus*", "You host the room now.")));
            room.Still(yuna, false);
            room.Run(1000);
            Assert.That((yuna.Room, yuna.Notice, room.Host), Is.EqualTo(("Yuna Tidus*", "Tidus hosts the room now.", 9u)));
            Assert.That(yuna.Lua("host_role:acts_as_host()"), Is.EqualTo("false"));
            room.Steps("a host that stands still");
        }

        [Test]
        public void AHostThatComesBackInTimeKeepsTheRole()
        {
            using var yuna = new Player(_dir, 7, "Yuna", Shares);
            using var tidus = new Player(_dir, 9, "Tidus", Shares);
            var room = new HandoverRoom(1, yuna, tidus);
            Do(yuna, "held_battle = " + Held);
            Do(tidus, "held_battle = " + InAScene); // it says "not yet"
            room.Run(500);
            room.Still(yuna, true);
            room.Until("the handover", () => room.Reason == Unresponsive);
            Assert.That((tidus.Notice, tidus.Room), Is.EqualTo(("The host does not answer.", "Yuna* Tidus")));
            room.Still(yuna, false);
            room.Until("its end", () => room.Reason == 0);
            Assert.That((room.Host, yuna.Room, tidus.Room), Is.EqualTo((7u, "Yuna* Tidus", "Yuna* Tidus")));
            Assert.That((yuna.Services.Toasts.Count, tidus.Services.Toasts.Count, yuna.Lua("host_role:acts_as_host()")), Is.EqualTo((0, 0, "true")));
            room.Steps("a host that comes back");
        }

        [Test]
        public void AGuestWhoseGameStandsStillIsNotGivenTheRole()
        {
            using var yuna = new Player(_dir, 7, "Yuna", Role);
            using var tidus = new Player(_dir, 9, "Tidus", Role);
            using var wakka = new Player(_dir, 12, "Wakka", Role);
            var room = new HandoverRoom(4, yuna, tidus, wakka);
            room.Still(tidus, true);
            yuna.Click("Leave the room");
            room.Until("a new host", () => room.Host == 12);
            Assert.That(room.Answers, Is.EqualTo(new[] { (12u, Accept, (byte)0, "") }), "its link heard the offer, its game did not");
            room.Still(tidus, false);
            room.Run(1000);
            Assert.That((room.Host, tidus.Room, wakka.Room), Is.EqualTo((12u, "Tidus Wakka*", "Tidus Wakka*")));
            Assert.That(tidus.Services.Toasts, Is.Empty);
            room.Steps("a guest that stands still");
        }

        [Test]
        public void AHostHandsTheRoleOnToWhoCanTakeIt()
        {
            using var yuna = new Player(_dir, 7, "Yuna", Shares);
            using var tidus = new Player(_dir, 9, "Tidus", Shares);
            using var wakka = new Player(_dir, 12, "Wakka", Shares);
            var room = new HandoverRoom(1, yuna, tidus, wakka);
            foreach (var p in new[] { yuna, wakka }) Do(p, "held_battle = " + Held);
            room.Run(500);
            Assert.That(yuna.Lua("host_role:transfer(9)"), Is.EqualTo("true"));
            room.Until("the refusal", () => room.Answers.Count == 1 && room.Reason == 0);
            Assert.That((room.Answers[0], room.Host), Is.EqualTo(((9u, Decline, (byte)1, ""), 7u)));
            Assert.That((yuna.Notice, yuna.Lua("host_role:acts_as_host()")), Is.EqualTo(("Tidus did not take over: not in this battle.", "true")));
            Assert.That(yuna.Lua("host_role:transfer(12)"), Is.EqualTo("true"));
            room.Until("the new host", () => room.Host == 12);
            Assert.That(room.Answers.Last(), Is.EqualTo((12u, Accept, (byte)0, Battle)));
            foreach (var p in new[] { yuna, tidus, wakka }) Assert.That(p.Room, Is.EqualTo("Yuna Tidus Wakka*"), p.Name);
            Assert.That((yuna.Notice, wakka.Notice), Is.EqualTo(("Wakka hosts the room now.", "You host the room now.")));
            room.Steps("a host that hands the role on");
        }

        /// <summary>Three mods in a room of the real relay (tools/tests/net_relay_tests.sh; skipped without it).</summary>
        [Test]
        public void TestRelayHandsTheRoleFromGameToGame()
        {
            string url = "tcp://127.0.0.1:" + ModNetTestRelay.Address("tcp").Port;
            using var yuna = new Player(_dir, 0, "Yuna", Role, url);
            using var tidus = new Player(_dir, 0, "Tidus", Role, url);
            using var wakka = new Player(_dir, 0, "Wakka", Role, url);
            var all = new[] { yuna, tidus, wakka };
            void Until(string what, Func<bool> done)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!done())
                {
                    if (clock.ElapsedMilliseconds > ModNetTestRelay.LimitMs) Assert.Fail(what + ": " + string.Join("\n---\n", all.Select(p => p.Text + "\n" + string.Join("\n", p.Services.Logs))));
                    foreach (var p in all) p.Frame();
                    System.Threading.Thread.Sleep(5);
                }
            }
            Until("connect", () => all.All(p => p.Has("Row Link Connected")));
            yuna.Click("Create");
            Until("create", () => yuna.Room == "Yuna*");
            string code = System.Text.RegularExpressions.Regex.Match(yuna.Text, "Row Code ([A-Z]{4})").Groups[1].Value;
            void Join(Player p, string members)
            {
                p.Host.InputChanged(p.Window, p.Item("code").Input, code);
                p.Click("Join");
                Until(p.Name + " joins", () => p.Room == members && yuna.Room == members);
            }
            Join(tidus, "Yuna* Tidus");
            Join(wakka, "Yuna* Tidus Wakka");
            Until("the room's kind", () => all.All(p => p.Lua("host_role.room.handover") == "true"));
            Assert.That(yuna.Lua("host_role:transfer(host_role.room.order[2])"), Is.EqualTo("true"));
            Until("a transfer", () => all.All(p => p.Room == "Yuna Tidus* Wakka"));
            tidus.Click("Leave the room");
            Until("the host leaves", () => yuna.Room == "Yuna* Wakka" && wakka.Room == "Yuna* Wakka");
            yuna.Click("Leave the room");
            Until("and the next", () => wakka.Room == "Wakka*");
            Assert.That(string.Join("\n", all.SelectMany(p => p.Services.Logs)), Does.Not.Contain("does not read").And.Not.Contain("refused"));
            TestContext.Out.WriteLine($"three mods over the real relay: most {all.Max(p => p.MostSteps)} steps");
            Assert.That(all.Max(p => p.MostSteps), Is.LessThan(MostInAFrame));
        }
    }
}
