// FFXU (lane B595, mp-net): the protocol-2 session without a socket: a scripted relay, a clock the test moves. The bodies
// come from the relay's own vectors (proto2-vectors.json, read from FFXU_TEST_RELAY_VECTORS; the ones the host reads or
// writes are repeated here so that the check never depends on another checkout).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding.Net;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>A relay in the test's hands: it records what the session writes and answers by hand.</summary>
    internal sealed class ModNetFakeHost : INetSessionHost
    {
        public readonly List<byte[]> Written = new List<byte[]>();
        public readonly List<byte[]> Inbox = new List<byte[]>();
        public readonly List<(NetState State, string Why, NetInfo Info)> Changes = new List<(NetState, string, NetInfo)>();
        public readonly List<string> Logs = new List<string>();
        public int Dials, Drops, Finishes, InboxLimit = int.MaxValue, ReleasedFrames, ReleasedBytes, LastDialMs;

        public void Dial(int timeoutMs) { Dials++; LastDialMs = timeoutMs; }
        public void Write(byte[] body) => Written.Add(body);
        public void Finish() => Finishes++;
        public void Drop() => Drops++;
        public bool Deliver(int session, byte[] body) { if (Inbox.Count >= InboxLimit) return false; Inbox.Add(body); return true; }
        public void Released(int frames, int bytes) { ReleasedFrames += frames; ReleasedBytes += bytes; }
        public void Changed(NetState state, string why, NetInfo info) => Changes.Add((state, why, info));
        public void Log(string text) => Logs.Add(text);

        public List<byte[]> TakeWritten() { var w = new List<byte[]>(Written); Written.Clear(); return w; }
        public NetState State => Changes[Changes.Count - 1].State;
        public string Why => Changes[Changes.Count - 1].Why;
    }

    public sealed class ModNetSessionTests
    {
        private static readonly byte[] Token = { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF };
        private ModNetFakeHost _host;
        private NetSession _session;
        private long _now;

        [SetUp]
        public void Start()
        {
            _host = new ModNetFakeHost();
            _now = 1000;
            _session = new NetSession(new NetHello { Name = "Tidus", Features = NetHello.Boot | NetHello.Handover }, _host, () => 0.5, _now);
            _session.Start(_now);
        }

        internal static byte[] Welcome(uint id = 7, ulong serverMs = 50000, uint graceMs = 30000, ulong boot = 99) =>
            new NetWriter(NetType.Welcome).U16(2).U32(id).U64(serverMs).Str("hi").Raw(Token).U32(graceMs)
                .U32(NetHello.Boot | NetHello.Handover).Str("Tidus#2").U64(boot).Body();
        private static byte[] Pong(ulong client, ulong server) => new NetWriter(NetType.Pong).U64(client).U64(server).Body();
        private static byte[] Resumed(ulong rx, ulong from, uint count, uint id = 7) =>
            new NetWriter(NetType.Resumed).U32(id).U64(0).U64(rx).U64(from).U32(count).Body();
        private static byte[] ResumeDone(ulong tx) => new NetWriter(NetType.ResumeDone).U64(tx).Body();
        private static byte[] ServerAck(ulong rx) => new NetWriter(NetType.ServerAck).U64(rx).Body();
        private static byte[] Error(ushort code, string text) => new NetWriter(NetType.Error).U16(code).Str(text).Body();
        private static byte[] Relayed(byte n) => new byte[] { 0x89, n };
        private static byte[] Mine(byte n) => new byte[] { 0x02, n };

        private void Up()
        {
            _session.Opened(_now);
            _session.Received(Welcome(), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Up));
        }

        private void Tick(long ms) { _now += ms; _session.Tick(_now); }

        /// <summary>Loses the link and brings a new connection up to the Resume it sends.</summary>
        private byte[] Reconnect()
        {
            _session.Lost("cut", _now);
            int dials = _host.Dials;
            _session.Tick(_now);
            Assert.That(_host.Dials, Is.EqualTo(dials + 1), "the first try is at once");
            _host.TakeWritten();
            _session.Opened(_now);
            return _host.TakeWritten().Single();
        }

        private static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        internal static byte[] Bytes(string hex) => Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
        private static byte[] ResumeBody(ulong rx) => NetBodies.Resume(7, Token, rx);

        // ---- the vectors --------------------------------------------------------------------------------------------

        [Test]
        public void TheHostsBodiesMatchTheProtocolsVectors()
        {
            byte[] token = Bytes("000102030405060708090a0b0c0d0e0f");
            Assert.That(Hex(NetBodies.Hello(new NetHello { Name = "Yúna", Color = 1942814719, Client = "ffxmp-test", Features = 2147483649 })),
                Is.EqualTo("010200050059c3ba6e61ffffcc730a006666786d702d7465737401000080"));
            Assert.That(Hex(NetBodies.Resume(305419896, token, 11)), Is.EqualTo("0e020078563412000102030405060708090a0b0c0d0e0f0b00000000000000"));
            Assert.That(Hex(NetBodies.Ack(11)), Is.EqualTo("0f0b00000000000000"));
            Assert.That(Hex(NetBodies.Bye()), Is.EqualTo("10"));
            Assert.That(Hex(NetBodies.ReportLink(101, 18, 0)), Is.EqualTo("116500120000"));
            var w = NetBodies.ReadWelcome(Bytes("810200785634120807060504030201080057656c636f6d6521000102030405060708090a0b0c0d0e0f3075000001000000070059c3ba6e612332"));
            Assert.That((w.PlayerId, w.ServerMs, w.Motd, w.GraceMs, w.Features, w.Handle, w.Boot),
                Is.EqualTo((305419896u, 72623859790382856ul, "Welcome!", 30000u, 1u, "Yúna#2", 0ul)));
            Assert.That(w.Token, Is.EqualTo(token));
            Assert.That(NetBodies.ReadResumed(Bytes("8f78563412080706050403020111000000000000000c0000000000000004000000")),
                Is.EqualTo((305419896u, 72623859790382856ul, 17ul, 12ul, 4u)));
            Assert.That(NetBodies.ReadCount(Bytes("900f00000000000000")), Is.EqualTo(15));
            Assert.That(NetBodies.ReadCount(Bytes("921100000000000000")), Is.EqualTo(17));
            for (byte reason = 1; reason <= 5; reason++) Assert.That(NetBodies.ReadResumeFailed(new byte[] { 0x91, reason }), Is.EqualTo(reason));
        }

        [Test]
        public void EveryVectorOfTheRelaysFileThatIsTheClientsHolds()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_RELAY_VECTORS");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_RELAY_VECTORS is unset (tools/tests/net_relay_tests.sh sets it)");
            var root = JObject.Parse(File.ReadAllText(path));
            int bodies = 0, types = 0;
            foreach (var part in new[] { root, (JObject)root["handover"] })
            {
                foreach (bool counted in new[] { true, false })
                {
                    foreach (int t in part[counted ? "counted" : "not_counted"]["c2s"])
                    { Assert.That(NetType.ClientCounted((byte)t), Is.EqualTo(counted), "client 0x" + t.ToString("x2")); types++; }
                    foreach (int t in part[counted ? "counted" : "not_counted"]["s2c"])
                    { Assert.That(NetType.ServerCounted((byte)t), Is.EqualTo(counted), "server 0x" + t.ToString("x2")); types++; }
                }
                foreach (var m in part["messages"])
                {
                    byte[] body = Bytes((string)m["hex"]);
                    var f = m["fields"];
                    string name = (string)m["name"];
                    byte[] again = null;
                    bool own = true;
                    if ((string)m["dir"] == "c2s")
                        switch (body[0])
                        {
                            case NetType.Hello when (int)f["proto"] == 2:
                                again = NetBodies.Hello(new NetHello { Name = (string)f["name"], Color = (uint)f["color"], Client = (string)f["client"], Features = (uint)f["features"] });
                                break;
                            case NetType.Resume: again = NetBodies.Resume((uint)f["player_id"], Bytes((string)f["token"]), (ulong)f["rx"]); break;
                            case NetType.Ack: again = NetBodies.Ack((ulong)f["rx"]); break;
                            case NetType.Bye: again = NetBodies.Bye(); break;
                            case NetType.ReportLink: again = NetBodies.ReportLink((ushort)f["ping_ms"], (ushort)f["jitter_ms"], (byte)f["flags"]); break;
                            default: own = false; break;
                        }
                    else
                        switch (body[0])
                        {
                            case NetType.Welcome when (int)f["proto"] == 2:
                                var w = NetBodies.ReadWelcome(body);
                                Assert.That((w.PlayerId, w.ServerMs, w.Motd, w.GraceMs, w.Features, w.Handle, Hex(w.Token)), Is.EqualTo(((uint)f["player_id"],
                                    (ulong)f["server_ms"], (string)f["motd"], (uint)f["grace_ms"], (uint)f["features"], (string)f["handle"], (string)f["token"])), name);
                                break;
                            case NetType.Welcome: Assert.Throws<NetFormatException>(() => NetBodies.ReadWelcome(body), name); break;
                            case NetType.Resumed:
                                Assert.That(NetBodies.ReadResumed(body), Is.EqualTo(((uint)f["player_id"], (ulong)f["server_ms"], (ulong)f["rx"], (ulong)f["from"], (uint)f["count"])), name);
                                break;
                            case NetType.ResumeDone: Assert.That(NetBodies.ReadCount(body), Is.EqualTo((ulong)f["tx"]), name); break;
                            case NetType.ServerAck: Assert.That(NetBodies.ReadCount(body), Is.EqualTo((ulong)f["rx"]), name); break;
                            case NetType.ResumeFailed: Assert.That(NetBodies.ReadResumeFailed(body), Is.EqualTo((byte)f["reason"]), name); break;
                            default: own = false; break;
                        }
                    if (again != null) Assert.That(Hex(again), Is.EqualTo((string)m["hex"]), name);
                    if (own) bodies++;
                }
            }
            TestContext.WriteLine($"{bodies} bodies, {types} types");
            Assert.That(bodies, Is.GreaterThanOrEqualTo(16));
            Assert.That(types, Is.EqualTo(17 + 20 + 7));
        }

        [Test]
        public void EveryClientTypeIsTheModsOrTheHosts()
        {
            var mods = new List<int>();
            for (int t = 0; t < 256; t++) if (NetType.ClientCounted((byte)t)) mods.Add(t);
            Assert.That(mods, Is.EqualTo(new[] { 2, 3, 4, 5, 6, 8, 9, 0xA, 0xB, 0xC, 0x12, 0x13, 0x14, 0x15, 0x17, 0x18, 0x19 }));
            for (int t = 0; t < 256; t++)
            {
                Assert.That(NetType.ServerCounted((byte)t) && NetType.ServerUncounted((byte)t), Is.False);
                if (t < 0x80) Assert.That(NetType.ServerCounted((byte)t) || NetType.ServerUncounted((byte)t), Is.False);
            }
        }

        [TestCase("81")]
        [TestCase("8102")]
        public void ShortBodiesAreRefused(string hex) => Assert.Throws<NetFormatException>(() => NetBodies.ReadWelcome(Bytes(hex)));

        [Test]
        public void AWelcomeIsReadStrictly()
        {
            byte[] good = Welcome();
            Assert.That(NetBodies.ReadWelcome(good).Boot, Is.EqualTo(99));
            for (int n = 1; n < good.Length; n++)
            {
                var cut = new byte[n];
                Array.Copy(good, cut, n);
                Assert.Throws<NetFormatException>(() => NetBodies.ReadWelcome(cut), n + " bytes");
            }
            Assert.Throws<NetFormatException>(() => NetBodies.ReadWelcome(good.Concat(new byte[] { 0 }).ToArray()), "trailing");
            Assert.Throws<NetFormatException>(() => NetBodies.ReadWelcome(Welcome(boot: 0)), "a boot of 0");
            Assert.Throws<NetFormatException>(() => NetBodies.ReadWelcome(Welcome(id: 0)), "a player id of 0");
        }

        [TestCase("Tidus", null)]
        [TestCase("", "the name is empty")]
        [TestCase("a\nb", "the name has a control character")]
        [TestCase("a\u0085b", "the name has a control character")]
        [TestCase("123456789012345678901234", null)]
        [TestCase("1234567890123456789012345", "the name is over 24 characters")]
        public void NamesFollowTheRelaysRule(string name, string why) => Assert.That(NetHello.BadName(name), Is.EqualTo(why));

        [Test]
        public void ANameCountsWholeCharacters()
        {
            string face = char.ConvertFromUtf32(0x1F600);
            Assert.That(NetHello.BadName(string.Concat(Enumerable.Repeat(face, 24))), Is.Null);
            Assert.That(NetHello.BadName(face.Substring(0, 1)), Is.EqualTo("the name has half a character"));
            Assert.That(NetHello.BadName(face.Substring(1, 1)), Is.EqualTo("the name has half a character"));
        }

        // ---- coming up ----------------------------------------------------------------------------------------------

        [Test]
        public void HelloWelcomeUp()
        {
            Assert.That(_host.Dials, Is.EqualTo(1));
            Assert.That(_host.Changes, Is.Empty);
            _session.Opened(_now);
            Assert.That(_host.TakeWritten().Single()[0], Is.EqualTo(NetType.Hello));
            _session.Received(Welcome(), _now);
            var info = _host.Changes.Single().Info;
            Assert.That((info.PlayerId, info.Handle, info.Motd, info.Features, info.Boot, info.Resumed, info.Session),
                Is.EqualTo((7u, "Tidus#2", "hi", 6u, "0000000000000063", false, 1)));
            Assert.That(_host.Written.Select(b => b[0]), Is.EqualTo(new[] { NetType.Ping }));
            Assert.That(_session.ServerOffset, Is.EqualTo(49000), "from the Welcome until the first Pong");
        }

        [Test]
        public void ARefusedHelloClosesWithTheRelaysReasonAndDoesNotRetry()
        {
            _session.Opened(_now);
            _session.Received(Error(2, "bad name"), _now);
            Assert.That((_host.State, _host.Why), Is.EqualTo((NetState.Closed, "the relay refused: bad name")));
            _session.Lost("closed", _now);
            Tick(60000);
            Assert.That(_host.Dials, Is.EqualTo(1));
        }

        [Test]
        public void AFailedDialIsTriedAgainThreeTimesThenCloses()
        {
            foreach (int wait in new[] { 250, 500, 1000 })
            {
                int dials = _host.Dials;
                _session.Lost("the relay refused the connection", _now);
                Tick(wait - 1);
                Assert.That(_host.Dials, Is.EqualTo(dials));
                Tick(1);
                Assert.That(_host.Dials, Is.EqualTo(dials + 1));
            }
            _session.Lost("the relay refused the connection", _now);
            Assert.That((_host.State, _host.Why), Is.EqualTo((NetState.Closed, "could not connect: the relay refused the connection")));
        }

        [Test]
        public void ARelayThatNeverAnswersHelloIsGivenUp()
        {
            _session.Opened(_now);
            Tick(NetSession.AnswerWithinMs - 1);
            Assert.That(_host.Drops, Is.Zero);
            Tick(1);
            Assert.That(_host.Drops, Is.EqualTo(1));
        }

        // ---- alive --------------------------------------------------------------------------------------------------

        [Test]
        public void PingsEverySecondAndAcksWhatArrived()
        {
            Up();
            _host.TakeWritten();
            Tick(999);
            Assert.That(_host.Written, Is.Empty);
            Tick(1);
            Assert.That(_host.TakeWritten().Select(b => b[0]), Is.EqualTo(new[] { NetType.Ping }), "nothing new to acknowledge");
            _session.Received(Relayed(1), _now);
            _session.Received(Relayed(2), _now);
            Tick(1000);
            var w = _host.TakeWritten();
            Assert.That(w.Select(b => b[0]), Is.EqualTo(new[] { NetType.Ping, NetType.Ack }));
            Assert.That(w[1], Is.EqualTo(NetBodies.Ack(2)));
        }

        [Test]
        public void APongGivesPingJitterAndTheRelaysClock()
        {
            Up();
            long sent = _now;
            _now += 40;
            _host.TakeWritten();
            _session.Received(Pong((ulong)sent, 90000), _now);
            Assert.That((_session.PingMs, _session.JitterMs), Is.EqualTo((40, 0)));
            Assert.That(_session.ServerOffset, Is.EqualTo(90000 - (sent + 20)));
            Assert.That(_host.TakeWritten().Single(), Is.EqualTo(NetBodies.ReportLink(40, 0, 0)));
            // one slow answer moves neither the clock nor much else
            for (int i = 0; i < 6; i++) { long at = _now; _now += 40; _session.Received(Pong((ulong)at, (ulong)(at + 20 + 88980)), _now); }
            long offset = _session.ServerOffset;
            long slow = _now;
            _now += 900;
            _session.Received(Pong((ulong)slow, (ulong)(slow + 890 + 88980)), _now);
            Assert.That(_session.ServerOffset, Is.EqualTo(offset), "the median");
            Assert.That(_session.JitterMs, Is.EqualTo(860));
        }

        [Test]
        public void QuietAfterFiveSecondsAndUpAgain()
        {
            Up();
            Tick(4999);
            Assert.That(_host.State, Is.EqualTo(NetState.Up));
            Tick(1);
            Assert.That(_host.State, Is.EqualTo(NetState.Quiet));
            _session.Heard(_now);
            Assert.That(_host.State, Is.EqualTo(NetState.Up), "a part of a long message counts");
            Tick(5000);
            Assert.That(_host.State, Is.EqualTo(NetState.Quiet));
            _session.Received(Relayed(1), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Up));
            Tick(NetSession.DeadAfterMs);
            Assert.That(_host.State, Is.EqualTo(NetState.Resuming));
            Assert.That(_host.Drops, Is.EqualTo(1));
        }

        // ---- resuming -----------------------------------------------------------------------------------------------

        [Test]
        public void AResumeResendsWhatTheRelayLacksAndTakesWhatWasMissed()
        {
            Up();
            for (byte i = 1; i <= 5; i++) _session.Submit(1, Mine(i), _now);
            _session.Received(Relayed(1), _now);
            _session.Received(Relayed(2), _now);
            _session.Received(ServerAck(2), _now);
            Assert.That((_host.ReleasedFrames, _host.ReleasedBytes), Is.EqualTo((2, 4)));
            byte[] resume = Reconnect();
            Assert.That(_host.State, Is.EqualTo(NetState.Resuming));
            Assert.That(resume, Is.EqualTo(ResumeBody(2)));
            _session.Submit(1, Mine(6), _now); // written while away: after the others
            Assert.That(_host.Written, Is.Empty);
            _session.Received(Resumed(4, 3, 1), _now);
            Assert.That(_host.TakeWritten().Where(b => b[0] == 2), Is.EqualTo(new[] { Mine(5), Mine(6) }));
            Assert.That(_host.State, Is.EqualTo(NetState.Resuming), "not before the backlog is in");
            _session.Received(Relayed(3), _now);
            _session.Received(ResumeDone(3), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Up));
            var info = _host.Changes.Last().Info;
            Assert.That((info.Resumed, info.Session, info.PlayerId), Is.EqualTo((true, 1, 7u)));
            Assert.That(_host.Inbox, Is.EqualTo(new[] { Relayed(1), Relayed(2), Relayed(3) }), "each once, in order");
        }

        [Test]
        public void ADropDuringTheResumeResumesAgainFromTheLastFrame()
        {
            Up();
            _session.Submit(1, Mine(1), _now);
            Reconnect();
            _session.Received(Resumed(0, 1, 2), _now);
            _session.Received(Relayed(1), _now);
            _session.Lost("cut again", _now);
            Tick(250);
            _host.TakeWritten();
            _session.Opened(_now);
            Assert.That(_host.TakeWritten().Single(), Is.EqualTo(ResumeBody(1)));
            _session.Received(Resumed(0, 2, 1), _now);
            Assert.That(_host.TakeWritten().Count(b => b[0] == 2), Is.EqualTo(1), "the unconfirmed frame goes out again");
            _session.Received(Relayed(2), _now);
            _session.Received(ResumeDone(2), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Up));
            Assert.That(_host.Changes.Count(c => c.State == NetState.Resuming), Is.EqualTo(1), "one resume, as the mod sees it");
        }

        [Test]
        public void AFailedResumeSaysHelloOnTheSameConnection()
        {
            Up();
            _session.Submit(1, Mine(1), _now);
            Reconnect();
            _session.Received(new byte[] { NetType.ResumeFailed, 2 }, _now);
            Assert.That((_host.State, _host.Why), Is.EqualTo((NetState.Connecting, "the session could not be resumed: it took too long")));
            Assert.That(_host.TakeWritten().Single()[0], Is.EqualTo(NetType.Hello));
            Assert.That(_host.ReleasedFrames, Is.EqualTo(1), "the old session's frames are dropped, not sent into the new one");
            _session.Received(Welcome(8), _now);
            var info = _host.Changes.Last().Info;
            Assert.That((info.PlayerId, info.Session, info.Resumed), Is.EqualTo((8u, 2, false)));
            _session.Submit(1, Mine(2), _now);
            Assert.That(_host.Written.Count(b => b[0] == 2), Is.Zero, "a frame written for the old session");
            Assert.That(_host.ReleasedFrames, Is.EqualTo(2));
        }

        [Test]
        public void TheResumeEndsWithTheGraceTime()
        {
            Up();
            _session.Lost("cut", _now);
            long from = _now;
            while (_host.State == NetState.Resuming && _now < from + 100000)
            {
                Tick(50);
                _session.Lost("the relay refused the connection", _now);
            }
            Assert.That(_host.State, Is.EqualTo(NetState.Closed));
            Assert.That(_now - from, Is.GreaterThanOrEqualTo(30000).And.LessThan(32500));
            Assert.That(_host.Dials, Is.InRange(12, 25), "backed off to one in 2 s");
        }

        /// <summary>The relay closes the link; how long the session waits before it dials again (looked at every 10 ms).</summary>
        private long WaitAfterAClose()
        {
            _session.Lost("the relay closed the connection", _now, NetEnd.Closed);
            int dials = _host.Dials;
            long from = _now;
            _session.Tick(_now);
            while (_host.Dials == dials && _now - from < 60000) Tick(10);
            Assert.That(_host.Dials, Is.EqualTo(dials + 1));
            return _now - from;
        }

        private void ResumeWell()
        {
            _session.Opened(_now);
            _session.Received(Resumed(0, 1, 0), _now);
            _session.Received(ResumeDone(0), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Up));
        }

        /// <summary>A relay (or a proxy before it) that takes every resume and closes at once: 583 connections in 2 s once.</summary>
        [Test]
        public void ARelayThatResumesAndClosesAtOnceIsDialledMoreAndMoreSlowly()
        {
            Up();
            var waits = new List<long>();
            for (int i = 0; i < 8; i++) { waits.Add(WaitAfterAClose()); ResumeWell(); }
            Assert.That(waits, Is.EqualTo(new long[] { 0, 250, 500, 1000, 2000, 2000, 2000, 2000 }));
        }

        /// <summary>The same with a relay that has forgotten the session each time and starts a new one.</summary>
        [Test]
        public void ARelayThatStartsASessionAndClosesAtOnceIsDialledMoreAndMoreSlowly()
        {
            Up();
            var waits = new List<long>();
            for (int i = 0; i < 6; i++)
            {
                waits.Add(WaitAfterAClose());
                _session.Opened(_now);
                _session.Received(new byte[] { NetType.ResumeFailed, 1 }, _now);
                _session.Received(Welcome(), _now);
                Assert.That(_host.State, Is.EqualTo(NetState.Up));
            }
            Assert.That(waits, Is.EqualTo(new long[] { 0, 250, 500, 1000, 2000, 2000 }));
        }

        [Test]
        public void WithoutAGraceTimeTheWaitsGrowToo()
        {
            _session.Opened(_now);
            _session.Received(Welcome(graceMs: 0), _now);
            var waits = new List<long>();
            for (int i = 0; i < 6; i++)
            {
                waits.Add(WaitAfterAClose());
                _session.Opened(_now);
                _session.Received(Welcome(graceMs: 0), _now);
            }
            Assert.That(waits, Is.EqualTo(new long[] { 1000, 1000, 1000, 1000, 2000, 2000 }));
        }

        [Test]
        public void OnlyALinkThatStayedUpStartsTheWaitsAgain()
        {
            Up();
            for (int i = 0; i < 4; i++) { WaitAfterAClose(); ResumeWell(); }
            _now += NetSession.StableMs - 1;
            Assert.That(WaitAfterAClose(), Is.EqualTo(2000), "up for a moment too short");
            ResumeWell();
            _now += NetSession.StableMs;
            Assert.That(WaitAfterAClose(), Is.Zero, "a link that held comes back at once, as after any cut");
            ResumeWell();
            Assert.That(WaitAfterAClose(), Is.EqualTo(250));
        }

        [Test]
        public void WithoutAGraceTimeALossStartsANewSession()
        {
            _session.Opened(_now);
            _session.Received(Welcome(graceMs: 0), _now);
            _session.Lost("cut", _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Connecting));
            Tick(1000);
            Assert.That(_host.Dials, Is.EqualTo(2));
        }

        [TestCase(9ul, 1ul)] // the relay claims frames never sent
        [TestCase(0ul, 5ul)] // it would skip frames
        public void AResumeWhoseCountsDoNotMatchStartsOver(ulong rx, ulong from)
        {
            Up();
            _session.Submit(1, Mine(1), _now);
            Reconnect();
            _session.Received(Resumed(rx, from, 0), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Connecting));
            Assert.That(_host.TakeWritten().Last()[0], Is.EqualTo(NetType.Bye), "so the relay does not hold the player's place");
        }

        [Test]
        public void AResumeBelowTheReleasedFramesStartsOver()
        {
            Up();
            _session.Submit(1, Mine(1), _now);
            _session.Submit(1, Mine(2), _now);
            _session.Received(ServerAck(2), _now);
            Reconnect();
            _session.Received(Resumed(1, 1, 0), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Connecting));
        }

        [Test]
        public void AMissingBacklogFrameStartsOver()
        {
            Up();
            Reconnect();
            _session.Received(Resumed(0, 1, 2), _now);
            _session.Received(Relayed(1), _now);
            _session.Received(ResumeDone(2), _now);
            Assert.That((_host.State, _host.Why), Is.EqualTo((NetState.Connecting, "frames went missing in the resume")));
        }

        [Test]
        public void AnAckBeyondWhatWasSentStartsOverAndAnOldOneIsHarmless()
        {
            Up();
            _session.Submit(1, Mine(1), _now);
            _session.Submit(1, Mine(2), _now);
            _session.Received(ServerAck(2), _now);
            _session.Received(ServerAck(1), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Up));
            _session.Received(ServerAck(3), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Connecting));
        }

        /// <summary>What the relay must keep: over 280 frames a second it would drop some and count them all the same.</summary>
        [Test]
        public void ALongResendIsPacedUnderTheRelaysRate()
        {
            Up();
            for (int i = 0; i < 2000; i++) { if (i % 200 == 0) Tick(1000); _session.Submit(1, new byte[] { 2, (byte)i, (byte)(i >> 8) }, _now); }
            Reconnect();
            _session.Received(Resumed(0, 1, 0), _now);
            _session.Received(ResumeDone(0), _now);
            var sent = _host.TakeWritten().Where(b => b[0] == 2).ToList();
            Assert.That(sent.Count, Is.InRange(400, 600), "the burst");
            Assert.That(_session.Pacing, Is.True);
            long from = _now;
            while (_session.Pacing && _now < from + 60000)
            {
                Tick(5);
                sent.AddRange(_host.TakeWritten().Where(b => b[0] == 2));
                _session.Heard(_now);
                Assert.That(sent.Count, Is.LessThanOrEqualTo(600 + (_now - from) * 300 / 1000));
            }
            Assert.That(sent.Select(b => b[1] | b[2] << 8), Is.EqualTo(Enumerable.Range(0, 2000)), "all, once, in order");
        }

        // ---- what reaches the mod, and the end -----------------------------------------------------------------------

        [Test]
        public void HostFramesStayWithTheHostAndUnknownOnesAreLoggedOnce()
        {
            Up();
            _session.Received(new byte[] { 0xF0, 1 }, _now);
            _session.Received(new byte[] { 0xF0, 2 }, _now);
            _session.Received(ServerAck(0), _now);
            _session.Received(Pong((ulong)_now, 1), _now);
            Assert.That(_host.Inbox, Is.Empty);
            Assert.That(_host.Logs.Count, Is.EqualTo(1));
            byte[] offer = Bytes("9c0000030000000100b80b0000050000000103000700"), probe = Bytes("9e00002a000000"), list = { 0x82, 0, 0 };
            foreach (var b in new[] { offer, probe, list }) _session.Received(b, _now);
            Assert.That(_host.Inbox, Is.EqualTo(new[] { offer, probe, list }));
            _host.TakeWritten();
            Tick(1000);
            Assert.That(_host.TakeWritten()[1], Is.EqualTo(NetBodies.Ack(2)), "the offer and the probe are counted, the list is not");
        }

        [Test]
        public void AFullInboxFaultsTheLink()
        {
            Up();
            _host.InboxLimit = 2;
            for (byte i = 1; i <= 3; i++) _session.Received(Relayed(i), _now);
            Assert.That((_host.State, _host.Why), Is.EqualTo((NetState.Closed, "inbox full")));
            Assert.That(_host.Inbox.Count, Is.EqualTo(2));
            Assert.That(_host.Written.Last()[0], Is.EqualTo(NetType.Bye));
            _session.Received(Relayed(4), _now);
            Tick(60000);
            Assert.That(_host.Dials, Is.EqualTo(1));
        }

        [Test]
        public void ANonFatalErrorGoesToTheModAndABadMessageEndsTheLink()
        {
            Up();
            _session.Received(Error(3, "no such room"), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Up));
            _session.Received(Error(11, "Relay: trailing bytes"), _now);
            Assert.That((_host.State, _host.Why), Is.EqualTo((NetState.Closed, "the relay ended the link: Relay: trailing bytes")));
            Assert.That(_host.Inbox.Count, Is.EqualTo(2));
        }

        [Test]
        public void CloseWritesWhatWaitsThenBye()
        {
            Up();
            _session.Submit(1, Mine(1), _now);
            _session.Close("closed", _now);
            var w = _host.TakeWritten();
            Assert.That(w[w.Count - 2], Is.EqualTo(Mine(1)));
            Assert.That(w[w.Count - 1], Is.EqualTo(new[] { NetType.Bye }));
            Assert.That((_host.State, _host.Why, _host.Finishes, _host.Drops), Is.EqualTo((NetState.Closed, "closed", 1, 0)));
            _session.Close("again", _now);
            Assert.That(_host.Changes.Count(c => c.State == NetState.Closed), Is.EqualTo(1));
        }

        // ---- closed while the connection is gone: the relay still holds the player's place ------------------------------

        [Test]
        public void ACloseWhileResumingSaysByeOnTheNextConnection()
        {
            Up();
            _session.Submit(1, Mine(1), _now);
            _session.Lost("the relay refused the connection", _now);
            Tick(0);
            _session.Lost("the relay refused the connection", _now); // the next try would wait 250 ms
            int dials = _host.Dials;
            _host.TakeWritten();
            _session.Close("closed by the mod", _now);
            Assert.That((_host.State, _host.Why), Is.EqualTo((NetState.Closed, "closed by the mod")), "the mod is told at once");
            Assert.That(_session.Over, Is.False);
            Assert.That(_host.Dials, Is.EqualTo(dials + 1), "at once");
            _session.Opened(_now);
            Assert.That(_host.TakeWritten().Single(), Is.EqualTo(ResumeBody(0)));
            _session.Received(Resumed(0, 1, 0), _now);
            var w = _host.TakeWritten();
            Assert.That(w, Does.Contain(Mine(1)), "what was queued");
            Assert.That(w.Last(), Is.EqualTo(new[] { NetType.Bye }));
            Assert.That((_host.Finishes, _session.Over), Is.EqualTo((1, true)));
            Tick(60000);
            Assert.That(_host.Dials, Is.EqualTo(dials + 1));
            Assert.That(_host.Changes.Count(c => c.State == NetState.Closed), Is.EqualTo(1), "and told once");
            Assert.That(_host.State, Is.EqualTo(NetState.Closed));
        }

        [Test]
        public void ACloseDuringTheResumesAnswerSaysByeToo()
        {
            Up();
            Reconnect();
            _session.Close("closed", _now);
            Assert.That(_host.Written, Is.Empty);
            _session.Received(Resumed(9, 1, 0), _now); // counts that do not match end nothing here: Bye does
            Assert.That(_host.TakeWritten().Last(), Is.EqualTo(new[] { NetType.Bye }));
            Assert.That((_host.Finishes, _session.Over), Is.EqualTo((1, true)));
            Assert.That(_host.Changes.Last().State, Is.EqualTo(NetState.Closed));
        }

        [TestCase("failed")]
        [TestCase("error")]
        [TestCase("silent")]
        [TestCase("refused")]
        public void ALastTryThatFailsIsGivenUpInAShortTime(string how)
        {
            Up();
            Reconnect();
            _session.Close("closed", _now);
            int dials = _host.Dials;
            if (how == "failed") _session.Received(new byte[] { NetType.ResumeFailed, 1 }, _now);
            if (how == "error") _session.Received(Error(12, "this address is banned"), _now);
            if (how == "failed" || how == "error") Assert.That(_session.Over, Is.True);
            for (int i = 0; i < NetSession.LeaveWithinMs / 50 && !_session.Over; i++)
            {
                if (how == "refused") _session.Lost("the relay refused the connection", _now);
                Tick(50);
            }
            Assert.That(_session.Over, Is.True);
            Assert.That(_host.Written, Is.Empty, "no Hello: nobody wants a new session");
            Assert.That(_host.Dials - dials, Is.LessThanOrEqualTo(5));
            Assert.That(_host.Changes.Last().State, Is.EqualTo(NetState.Closed));
            dials = _host.Dials;
            Tick(60000);
            Assert.That(_host.Dials, Is.EqualTo(dials));
        }

        [Test]
        public void ACloseThatMayNotDialAgainDropsTheSession()
        {
            Up();
            _session.Lost("cut", _now);
            int dials = _host.Dials;
            _session.Close("network mods are off", _now, false);
            Assert.That((_session.Over, _host.State), Is.EqualTo((true, NetState.Closed)));
            Tick(1000);
            Assert.That(_host.Dials, Is.EqualTo(dials));
        }

        // ---- put out by the relay -------------------------------------------------------------------------------------

        [TestCase(NetEnd.Closed)]
        [TestCase(NetEnd.Refused)]
        public void AnOperatorsKickClosesTheLink(NetEnd end)
        {
            Up();
            _session.Received(Error(12, "removed by the server operator"), _now);
            Assert.That(_host.State, Is.EqualTo(NetState.Up), "the same code comes on a connection that stays open");
            _session.Lost("the relay closed the connection", _now, end);
            Assert.That((_host.State, _host.Why), Is.EqualTo((NetState.Closed, "the relay ended the link: removed by the server operator")));
            Tick(60000);
            Assert.That(_host.Dials, Is.EqualTo(1));
        }

        [Test]
        public void ANotAllowedThatEndedNothingDoesNotStopALaterResume()
        {
            Up();
            _session.Received(Error(12, "you cannot kick yourself"), _now);
            _session.Lost("the connection broke", _now); // a cut is not the relay's doing
            Assert.That(_host.State, Is.EqualTo(NetState.Resuming));
            Tick(0);
            _session.Opened(_now);
            _session.Received(Resumed(0, 1, 0), _now);
            _session.Received(ResumeDone(0), _now);
            _session.Received(Error(12, "you cannot kick yourself"), _now);
            _session.Received(Pong((ulong)_now, 1), _now); // it went on after the error
            _session.Lost("the relay closed the connection", _now, NetEnd.Closed);
            Assert.That(_host.State, Is.EqualTo(NetState.Resuming));
        }

        [Test]
        public void APolicyCloseClosesTheLinkWithoutAnError()
        {
            Up();
            _session.Lost("the relay closed the connection (1008)", _now, NetEnd.Refused);
            Assert.That((_host.State, _host.Why), Is.EqualTo((NetState.Closed, "the relay closed the connection (1008)")));
        }

        [Test]
        public void CloseBeforeTheLinkIsUpDropsIt()
        {
            _session.Close("closed", _now);
            Assert.That((_host.State, _host.Drops), Is.EqualTo((NetState.Closed, 1)));
            Assert.That(_host.Written, Is.Empty);
        }

        /// <summary>The token is in nothing a mod or a log sees, on every path that ends or restarts a session.</summary>
        [Test]
        public void TheTokenIsNeverSaid()
        {
            Up();
            Reconnect();
            _session.Received(Resumed(9, 1, 0), _now);
            Tick(1000);
            _session.Opened(_now);
            byte[] bad = Welcome().Concat(new byte[] { 1 }).ToArray();
            _session.Received(bad, _now); // a Welcome that does not decode holds a token too
            Assert.That(_host.State, Is.EqualTo(NetState.Closed));
            var said = new List<string>(_host.Logs);
            foreach (var (_, why, info) in _host.Changes)
            {
                said.Add(why);
                foreach (var field in typeof(NetInfo).GetFields()) said.Add(Convert.ToString(field.GetValue(info)));
            }
            string all = string.Join("\n", said).ToLowerInvariant().Replace("-", "").Replace(" ", "");
            Assert.That(all, Does.Not.Contain("a0a1a2").And.Not.Contain("160161162").And.Not.Contain("160,161"));
            Assert.That(all, Does.Not.Contain(Convert.ToBase64String(Token).ToLowerInvariant().Substring(0, 8)));
            Assert.That(typeof(NetInfo).GetFields().Select(f => f.FieldType), Has.None.EqualTo(typeof(byte[])));
        }
    }
}
