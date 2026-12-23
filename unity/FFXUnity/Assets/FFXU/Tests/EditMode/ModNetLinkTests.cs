// FFXU (lane B595, mp-net): the link the game thread holds: its limits, its inbox and what it says about its state,
// first over a scripted connection with the test's own clock, then over real sockets against the test relay (these skip
// without it), with a proxy in between whose connections the test can cut.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using FFXU.Modding.Net;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>A dialer whose connections are lists: the test answers for the relay.</summary>
    internal sealed class ModNetFakeDialer : INetDialer
    {
        internal sealed class Connection : INetConnection
        {
            public readonly List<byte[]> Written = new List<byte[]>();
            public INetEvents Events;
            public bool Finished, Dropped;
            public void Write(byte[] body) => Written.Add(body);
            public void Finish() => Finished = true;
            public void Drop() => Dropped = true;
            public bool WaitClosed(int ms) => true;
        }

        public readonly List<Connection> All = new List<Connection>();
        public Connection Last => All[All.Count - 1];

        public INetConnection Dial(int timeoutMs, INetEvents events)
        {
            All.Add(new Connection { Events = events });
            return Last;
        }

        /// <summary>The newest connection opens and the relay answers its Hello.</summary>
        public void Welcome(NetLink link, uint id = 7)
        {
            Last.Events.Opened(Last);
            link.Pump();
            Say(link, ModNetSessionTests.Welcome(id));
        }

        public void Say(NetLink link, params byte[][] bodies)
        {
            foreach (var body in bodies) Last.Events.Received(Last, body);
            link.Pump();
        }
    }

    public sealed class ModNetLinkTests
    {
        private readonly List<NetLink> _links = new List<NetLink>();
        private CuttableProxy _proxy;
        private ModNetFakeDialer _dialer;
        private long _now;

        [SetUp]
        public void Reset() { _dialer = new ModNetFakeDialer(); _now = 1000; }

        [TearDown]
        public void CloseAll()
        {
            foreach (var link in _links) { link.Close("test over"); link.WaitEnd(ModNetTestRelay.LimitMs); }
            _links.Clear();
            _proxy?.Dispose();
            _proxy = null;
        }

        private NetLink Fake() => new NetLink(_dialer, new NetHello { Name = "Tidus" }, () => _now, () => 0.5, false);

        private NetLink FakeUp()
        {
            var link = Fake();
            _dialer.Welcome(link);
            while (link.NextChange()) { }
            Assert.That(link.State, Is.EqualTo(NetState.Up));
            return link;
        }

        private static byte[] Mine(int n, int size = 5)
        {
            var body = new byte[size];
            body[0] = 0x02;
            if (size >= 5) BitConverter.GetBytes(n).CopyTo(body, 1);
            return body;
        }

        [Test]
        public void TheModHearsOfEachStateInOrder()
        {
            var link = Fake();
            Assert.That(link.State, Is.EqualTo(NetState.Connecting));
            Assert.That(link.NextChange(), Is.False);
            Assert.That(link.Send(Mine(1)), Is.EqualTo("offline"));
            _dialer.Welcome(link);
            Assert.That(link.State, Is.EqualTo(NetState.Connecting), "until the mod is told");
            Assert.That(link.NextChange(), Is.True);
            Assert.That((link.State, link.Why, link.Info.PlayerId, link.Info.Session), Is.EqualTo((NetState.Up, "connected", 7u, 1)));
            Assert.That(link.NextChange(), Is.False);
        }

        [Test]
        public void SendRefusesWhatIsNotTheModsToSend()
        {
            var link = FakeUp();
            for (int t = 0; t < 256; t++)
                if (!NetType.ClientCounted((byte)t)) Assert.That(link.Send(new[] { (byte)t }), Is.EqualTo("type"), "0x" + t.ToString("x2"));
            Assert.That(link.Send(new byte[0]), Is.EqualTo("type"));
            Assert.That(link.Send(Mine(1, NetLink.MaxBody + 1)), Is.EqualTo("size"));
            link.Pump();
            Assert.That(_dialer.Last.Written.Count(b => b[0] == 0x02), Is.Zero);
            Assert.That(link.Send(Mine(1, NetLink.MaxBody)), Is.Null);
            link.Close("closed");
            Assert.That(link.Send(Mine(1)), Is.EqualTo("closed"));
        }

        [Test]
        public void SendIsHeldToTheRatesPerSecond()
        {
            var link = FakeUp();
            int taken = 0;
            for (int i = 0; i < 1000; i++) if (link.Send(Mine(i)) == null) taken++;
            Assert.That(taken, Is.EqualTo(NetLink.FramesPerSecond));
            Assert.That(link.Send(Mine(0)), Is.EqualTo("rate"));
            _now += 100;
            taken = 0;
            for (int i = 0; i < 1000; i++) if (link.Send(Mine(i)) == null) taken++;
            Assert.That(taken, Is.EqualTo(NetLink.FramesPerSecond / 10));
            _now += 10000;
            Assert.That(link.Send(Mine(0, NetLink.MaxBody)), Is.Null);
            Assert.That(link.Send(Mine(0, 100000)), Is.EqualTo("rate"), "the bytes");
        }

        [Test]
        public void SendIsRefusedWhileTheRelayConfirmsNothing()
        {
            var link = FakeUp();
            int sent = 0;
            string why = null;
            for (int s = 0; s < 40 && why != "full"; s++)
            {
                _now += 1000;
                while ((why = link.Send(Mine(sent))) == null) sent++;
                _dialer.Say(link, new NetWriter(NetType.Pong).U64((ulong)_now).U64(1).Body());
            }
            Assert.That((why, sent), Is.EqualTo(("full", NetSession.RingFrames)));
            Assert.That(link.Stats().Queued, Is.EqualTo(NetSession.RingFrames));
            _dialer.Say(link, new NetWriter(NetType.ServerAck).U64(4000).Body());
            Assert.That(link.Stats().Queued, Is.EqualTo(96));
            Assert.That(link.Send(Mine(0)), Is.Null);
        }

        [Test]
        public void TheInboxGivesTheOldestFirstAndFaultsWhenFull()
        {
            var link = FakeUp();
            for (int i = 0; i < NetLink.InboxFrames; i++) _dialer.Last.Events.Received(_dialer.Last, new byte[] { 0x89, (byte)i, (byte)(i >> 8) });
            link.Pump();
            Assert.That(link.NextChange(), Is.False);
            Assert.That(link.Stats().Waiting, Is.EqualTo(NetLink.InboxFrames));
            _dialer.Say(link, new byte[] { 0x89, 9, 9 });
            Assert.That(link.NextChange(), Is.True);
            Assert.That((link.State, link.Why), Is.EqualTo((NetState.Closed, "inbox full")));
            for (int i = 0; i < NetLink.InboxFrames; i++) Assert.That(link.Take(), Is.EqualTo(new byte[] { 0x89, (byte)i, (byte)(i >> 8) }), "what came before");
            Assert.That(link.Take(), Is.Null);
        }

        [Test]
        public void TheInboxIsBoundedInBytesToo()
        {
            var link = FakeUp();
            for (int i = 0; i < 4; i++) { var b = new byte[NetLink.MaxBody]; b[0] = 0x89; _dialer.Say(link, b); }
            Assert.That(link.NextChange(), Is.False);
            _dialer.Say(link, new byte[] { 0x89 });
            Assert.That(link.NextChange(), Is.True);
            Assert.That(link.Why, Is.EqualTo("inbox full"));
        }

        [Test]
        public void ANewSessionsFramesWaitUntilTheModKnowsOfIt()
        {
            var link = FakeUp();
            _dialer.Say(link, new byte[] { 0x89, 1 });
            _dialer.Last.Events.Lost(_dialer.Last, "cut");
            link.Pump();
            _dialer.Last.Events.Opened(_dialer.Last);
            link.Pump();
            _dialer.Say(link, new byte[] { NetType.ResumeFailed, 1 }, ModNetSessionTests.Welcome(8), new byte[] { 0x89, 2 });
            Assert.That(link.Take(), Is.EqualTo(new byte[] { 0x89, 1 }));
            Assert.That(link.Take(), Is.Null, "session 2 is not told yet");
            Assert.That(link.Send(Mine(1)), Is.Null, "taken, but for a session that is gone");
            link.Pump();
            Assert.That(_dialer.Last.Written.Count(b => b[0] == 0x02), Is.Zero);
            var states = new List<NetState>();
            while (link.NextChange()) states.Add(link.State);
            Assert.That(states, Is.EqualTo(new[] { NetState.Resuming, NetState.Connecting, NetState.Up }));
            Assert.That(link.Take(), Is.EqualTo(new byte[] { 0x89, 2 }));
            Assert.That(link.Stats().Queued, Is.Zero);
        }

        [Test]
        public void EventsOfAnOldConnectionAreIgnored()
        {
            var link = FakeUp();
            var old = _dialer.Last;
            old.Events.Lost(old, "cut");
            link.Pump();
            Assert.That(_dialer.All.Count, Is.EqualTo(2));
            old.Events.Received(old, new byte[] { 0x89, 1 });
            old.Events.Lost(old, "again");
            link.Pump();
            Assert.That(link.Take(), Is.Null);
            Assert.That(_dialer.All.Count, Is.EqualTo(2));
        }

        [Test]
        public void CloseSaysByeAndTheServerClockIsEstimated()
        {
            var link = Fake();
            Assert.That(link.ServerNow(out _), Is.False);
            _dialer.Welcome(link);
            _now += 250;
            Assert.That(link.ServerNow(out double ms), Is.True);
            Assert.That(ms, Is.EqualTo(50250));
            link.Close("closed");
            link.Pump();
            Assert.That(_dialer.Last.Written.Last(), Is.EqualTo(new[] { NetType.Bye }));
            Assert.That(_dialer.Last.Finished, Is.True);
        }

        /// <summary>The whole link, over a real socket: closed while the peer says nothing, its threads and its socket go.</summary>
        [TestCase("ws")]
        [TestCase("wss")]
        public void AClosedLinkLeavesNoSocketAtASilentPeer(string scheme)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var link = Open(NetAddress.Parse(scheme + "://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/ffxmp", out _), "Silent");
                using (var peer = listener.AcceptSocket())
                {
                    peer.ReceiveTimeout = ModNetTestRelay.LimitMs;
                    var data = new byte[4096];
                    Assert.That(peer.Receive(data), Is.GreaterThan(0), "it is inside the handshake");
                    link.Close("closed");
                    Assert.That(link.WaitEnd(ModNetTestRelay.LimitMs), Is.True);
                    try { while (peer.Receive(data) > 0) { } }
                    catch (SocketException e) { Assert.That(e.SocketErrorCode, Is.EqualTo(SocketError.ConnectionReset), "the socket is still open"); }
                }
            }
            finally { listener.Stop(); }
        }

        // ---- the real relay -----------------------------------------------------------------------------------------

        /// <summary>A TCP proxy to the relay on loopback, whose connections can be cut without a goodbye.</summary>
        private sealed class CuttableProxy : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly List<Socket> _open = new List<Socket>();
            private readonly int _to;
            private volatile bool _gone;
            public int Accepted;
            public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

            public CuttableProxy(int to)
            {
                _to = to;
                _listener.Start();
                new Thread(Accept) { IsBackground = true }.Start();
            }

            private void Accept()
            {
                try
                {
                    while (!_gone)
                    {
                        var near = _listener.AcceptSocket();
                        var far = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        far.Connect(IPAddress.Loopback, _to);
                        lock (_open) { _open.Add(near); _open.Add(far); }
                        Interlocked.Increment(ref Accepted);
                        new Thread(() => Copy(near, far)) { IsBackground = true }.Start();
                        new Thread(() => Copy(far, near)) { IsBackground = true }.Start();
                    }
                }
                catch (Exception) { /* the listener stopped */ }
            }

            private static void Copy(Socket from, Socket to)
            {
                var data = new byte[65536];
                try
                {
                    for (int n; (n = from.Receive(data)) > 0;)
                        for (int at = 0; at < n;) at += to.Send(data, at, n - at, SocketFlags.None);
                }
                catch (Exception) { /* cut */ }
                try { to.Shutdown(SocketShutdown.Send); } catch (Exception) { /* cut */ }
            }

            public void Cut()
            {
                lock (_open)
                {
                    foreach (var s in _open) { try { s.LingerState = new LingerOption(true, 0); s.Close(); } catch (Exception) { /* closed */ } }
                    _open.Clear();
                }
            }

            public void Dispose() { _gone = true; _listener.Stop(); Cut(); }
        }

        private NetLink Open(NetAddress address, string name)
        {
            var link = NetLink.Open(address, new NetHello { Name = name, Features = NetHello.Boot | NetHello.Handover });
            _links.Add(link);
            return link;
        }

        private static void WaitFor(NetLink link, NetState state, Func<bool> also = null)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ModNetTestRelay.LimitMs)
            {
                while (link.NextChange()) if (link.State == state && (also == null || also())) return;
                Thread.Sleep(5);
            }
            Assert.Fail($"still {link.State} ({link.Why}), not {state}");
        }

        private static byte[] TakeOf(NetLink link, byte type)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ModNetTestRelay.LimitMs)
            {
                var body = link.Take();
                if (body == null) { Thread.Sleep(2); continue; }
                if (body[0] == type) return body;
            }
            Assert.Fail("no 0x" + type.ToString("x2") + " came; the link is " + link.State);
            return null;
        }

        private static byte[] ToAll(int n) => new NetWriter(0x06).U8(1).U32(uint.MaxValue).U8(0).U32(4).U32((uint)n).Body();
        private static int Number(byte[] relayed) => BitConverter.ToInt32(relayed, relayed.Length - 4);

        [TestCase("tcp")]
        [TestCase("ws")]
        public void TestRelayLinkLosesNoFrameOverCutConnections(string scheme)
        {
            _proxy = new CuttableProxy(ModNetTestRelay.Address("tcp").Port);
            var link = Open(NetAddress.Parse(scheme == "tcp" ? "tcp://127.0.0.1:" + _proxy.Port : "ws://127.0.0.1:" + _proxy.Port + "/ffxmp", out _), "Cut " + scheme);
            WaitFor(link, NetState.Up);
            uint id = link.Info.PlayerId;
            Assert.That(link.Send(new NetWriter(0x03).Str("cut").Str("").U8(4).U8(2).U32(0).Body()), Is.Null);
            TakeOf(link, 0x83);
            int sent = 0, got = 0;
            for (int round = 0; round < 3; round++)
            {
                for (int i = 0; i < 40; i++) Assert.That(link.Send(ToAll(sent++)), Is.Null);
                _proxy.Cut(); // with frames under way in both directions
                WaitFor(link, NetState.Resuming);
                for (int i = 0; i < 10; i++) Assert.That(link.Send(ToAll(sent++)), Is.Null, "written while away");
                WaitFor(link, NetState.Up);
                Assert.That((link.Info.Resumed, link.Info.Session, link.Info.PlayerId), Is.EqualTo((true, 1, id)), link.Why);
                while (got < sent) Assert.That(Number(TakeOf(link, 0x89)), Is.EqualTo(got++), "each once, in order");
            }
            Assert.That(link.Stats().Resumes, Is.EqualTo(3));
            Assert.That(_proxy.Accepted, Is.GreaterThanOrEqualTo(4));
        }

        [TestCase("tcp")]
        [TestCase("ws")]
        public void TestRelayCloseLeavesTheRoomAtOnce(string scheme)
        {
            var host = Open(ModNetTestRelay.Address("tcp"), "Host");
            WaitFor(host, NetState.Up);
            Assert.That(host.Send(new NetWriter(0x03).Str("bye").Str("").U8(4).U8(2).U32(0).Body()), Is.Null);
            byte[] room = TakeOf(host, 0x83);
            string code = System.Text.Encoding.ASCII.GetString(room, 3, room[1] | room[2] << 8);
            var guest = Open(ModNetTestRelay.Address(scheme), "Guest");
            WaitFor(guest, NetState.Up);
            Assert.That(guest.Send(new NetWriter(0x04).Str(code).Str("").U8(0).Body()), Is.Null);
            TakeOf(guest, 0x83);
            TakeOf(host, 0x84);
            guest.Close("closed");
            byte[] left = TakeOf(host, 0x85);
            Assert.That(left[left.Length - 1], Is.Zero, "left, not lost: the relay got the Bye");
            Assert.That(guest.WaitEnd(ModNetTestRelay.LimitMs), Is.True);
            WaitFor(guest, NetState.Closed);
            Assert.That(host.ServerNow(out double ms), Is.True);
            Assert.That(ms, Is.GreaterThan(0));
        }

        [TestCase("tcp")]
        [TestCase("ws")]
        public void TestRelayHearsByeFromALinkClosedWhileItsConnectionIsGone(string scheme)
        {
            var host = Open(ModNetTestRelay.Address("tcp"), "Host");
            WaitFor(host, NetState.Up);
            Assert.That(host.Send(new NetWriter(0x03).Str("bye2").Str("").U8(4).U8(2).U32(0).Body()), Is.Null);
            byte[] room = TakeOf(host, 0x83);
            string code = System.Text.Encoding.ASCII.GetString(room, 3, room[1] | room[2] << 8);
            _proxy = new CuttableProxy(ModNetTestRelay.Address("tcp").Port);
            var guest = Open(NetAddress.Parse(scheme == "tcp" ? "tcp://127.0.0.1:" + _proxy.Port : "ws://127.0.0.1:" + _proxy.Port + "/ffxmp", out _), "Guest");
            WaitFor(guest, NetState.Up);
            Assert.That(guest.Send(new NetWriter(0x04).Str(code).Str("").U8(0).Body()), Is.Null);
            TakeOf(guest, 0x83);
            TakeOf(host, 0x84);
            _proxy.Cut();
            WaitFor(guest, NetState.Resuming);
            guest.Close("closed");
            byte[] left = TakeOf(host, 0x85); // within the test's limit, which is shorter than the grace time
            Assert.That(left[left.Length - 1], Is.Zero, "left, not lost: the relay got the Bye");
            Assert.That(guest.WaitEnd(ModNetTestRelay.LimitMs), Is.True);
        }
    }
}
